/**
 * Уровни качества 3D-графа и чистая логика деградации.
 *
 * Вынесено из сцены намеренно: решение «упростить вид» принимается по замеру fps и
 * объёму данных, не трогает three и WebGL, поэтому покрывается обычным юнит-тестом.
 *
 * Уровни:
 *   0 — полный граф (все связи, до 120 узлов, текстуры 96px);
 *   1 — только связи от двух общих песен (вес 1 даёт больше всего рёбер, а читается слабее всех);
 *   2 — плюс обрезка до 60 самых поющих людей;
 *   3 — плюс текстуры 64px без сглаживания.
 */

export type QualityLevel = 0 | 1 | 2 | 3;

export type GraphNode = { id: string; name: string; avatarUrl: string | null; songs: number };
export type GraphLink = { source: string; target: string; weight: number };
export type GraphData = { nodes: GraphNode[]; links: GraphLink[] };

export type QualityPlan = {
    level: QualityLevel;
    /** Минимальный вес связи: 1 — все, 2 — только пары с двумя и более общими песнями. */
    minWeight: number;
    /** Потолок числа людей в кадре. */
    maxNodes: number;
    /** Сторона текстуры аватарки в пикселях. */
    textureSize: number;
};

/** Ниже этого fps включаем следующий уровень упрощения. */
export const TARGET_FPS = 55;

/** Меньше этого числа людей уменьшать текстуры смысла нет. */
export const TEXTURE_DOWNGRADE_MIN_NODES = 40;

const PLANS: Record<QualityLevel, QualityPlan> = {
    0: { level: 0, minWeight: 1, maxNodes: 120, textureSize: 96 },
    1: { level: 1, minWeight: 2, maxNodes: 120, textureSize: 96 },
    2: { level: 2, minWeight: 2, maxNodes: 60, textureSize: 96 },
    3: { level: 3, minWeight: 2, maxNodes: 60, textureSize: 64 },
};

export function planFor(level: QualityLevel): QualityPlan {
    return PLANS[level];
}

/**
 * Применяет план к данным: сначала обрезает людей по числу песен, потом связи —
 * по весу и по наличию обоих концов. Порядок важен: иначе в графе остались бы
 * связи на отброшенных людей и force-layout тянул бы несуществующие узлы.
 */
export function applyPlan(plan: QualityPlan, data: GraphData): GraphData {
    const nodes = data.nodes
        .slice()
        .sort((a, b) => b.songs - a.songs || a.name.localeCompare(b.name, "ru") || a.id.localeCompare(b.id))
        .slice(0, plan.maxNodes);

    const kept = new Set(nodes.map((node) => node.id));
    const links = data.links.filter(
        (link) => link.weight >= plan.minWeight && kept.has(link.source) && kept.has(link.target),
    );

    return { nodes, links };
}

/**
 * Следующий уровень по результату замера. Возвращает текущий, если fps в норме
 * или если очередной уровень ничего не меняет в данных (упрощать нечего —
 * например, в графе нет слабых связей, а людей и так меньше 60).
 *
 * Смена размера текстур считается упрощением только на графе от 40 человек:
 * на десятке спрайтов выигрыша нет, а буквы на 64px читаются заметно хуже.
 */
export function chooseLevel(fps: number, current: QualityLevel, data: GraphData): QualityLevel {
    if (!Number.isFinite(fps) || fps <= 0 || fps >= TARGET_FPS) return current;

    const currentCounts = countsOf(applyPlan(planFor(current), data));
    for (let level = current + 1; level <= 3; level++) {
        const plan = planFor(level as QualityLevel);
        const counts = countsOf(applyPlan(plan, data));
        const fewer = counts.nodes < currentCounts.nodes || counts.links < currentCounts.links;
        const smallerTextures =
            plan.textureSize < planFor(current).textureSize && counts.nodes >= TEXTURE_DOWNGRADE_MIN_NODES;
        if (fewer || smallerTextures) return level as QualityLevel;
    }
    return current;
}

function countsOf(data: GraphData): { nodes: number; links: number } {
    return { nodes: data.nodes.length, links: data.links.length };
}
