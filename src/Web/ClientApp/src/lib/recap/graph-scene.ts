import ForceGraph3D from "3d-force-graph";
import * as THREE from "three";

import {
    applyPlan,
    chooseLevel,
    planFor,
    type GraphData,
    type GraphLink,
    type GraphNode,
    type QualityLevel,
} from "./quality";

/**
 * Сцена 3D-графа клуба: люди — спрайты с аватарками, рёбра — общие песни.
 *
 * Модуль грузится только по требованию (dynamic import из компонента): three и
 * 3d-force-graph не попадают в начальный JS маршрута и не грузятся на сервере.
 *
 * Производительность:
 * - DPR ровно 1: спрайты и линии всё равно мягкие, а пикселей в 4 раза меньше, чем на DPR 2;
 * - antialias, постпроцессинг, тени и блум выключены — только спрайты и линии рёбер;
 * - постоянного rAF-цикла нет: камера обходит граф 4.5 с после появления секции, дальше
 *   кадры рисуются только на взаимодействие (drag/zoom/клик) и через 900 мс замирают;
 * - после старта один раз замеряем fps и при нехватке включаем уровень упрощения
 *   (см. `quality.ts`), чтобы граф оставался отзывчивым на слабом железе;
 * - текстуры аватарок создаются один раз на человека (96 или 64 px), ошибка загрузки
 *   не ретраится — остаётся буква; всё dispose при уничтожении;
 * - рендер останавливается, когда секция вне вьюпорта или вкладка скрыта.
 */

export type SceneNode = GraphNode;
export type SceneLink = GraphLink;
export type SceneData = GraphData;

export type SceneNeighbor = { name: string; weight: number };
export type SceneSelection = { name: string; songs: number; neighbors: SceneNeighbor[] };

export type SceneOptions = {
    /** prefers-reduced-motion: без авто-оборота камеры. */
    reducedMotion: boolean;
    /** слабое устройство (мало памяти/ядер): сразу без оборота и с меньшим числом узлов. */
    lowPower: boolean;
    /** Клик по узлу или по пустому месту (null) — компонент показывает имя и связи. */
    onSelect: (selection: SceneSelection | null) => void;
    /** Уровень упрощения изменился: 0 — полный вид, дальше — «упрощённый вид». */
    onQuality?: (level: QualityLevel) => void;
    /** Переопределение DPR (по умолчанию 1) — нужно только для замеров. */
    pixelRatio?: number;
    /** Адаптивное упрощение по замеру fps (по умолчанию включено). */
    adaptive?: boolean;
    /** Сколько миллисекунд крутить камеру после старта (по умолчанию 4.5 с). */
    orbitMs?: number;
};

export type Scene = {
    destroy: () => void;
    /** Пауза рендера (секция вне вьюпорта / вкладка скрыта). */
    pause: () => void;
    /** Возобновление рендера (секция снова видна). */
    resume: () => void;
};

const DEFAULT_DPR = 1;
const COOLDOWN_TICKS = 130;
const REBUILD_COOLDOWN_TICKS = 70;
const IDLE_RENDER_MS = 900;
const ORBIT_MS = 4500;
const PROBE_MS = 1800;
const PROBE_PAUSE_MS = 1200;
const AUTO_ORBIT_SPEED = 0.45;

// «Black steel»: графит, сталь и один акцент — светлый металл. Никакого неона.
const COLORS = {
    background: "#0d0f10",
    letter: "#e8e9ea",
    letterBackground: "#1b1e21",
    ring: "#8b9198",
    linkWeak: "#3c4247",
    linkMid: "#565d63",
    linkStrong: "#8b9298",
    linkWeakActive: "#8b9298",
    linkActive: "#e8e9ea",
};

/** Конец ребра после того, как force-graph подменил id на объект узла. */
type LinkEnd = string | { id: string };
type Neighbor = { id: string; name: string; weight: number };

function endId(end: LinkEnd): string {
    return typeof end === "string" ? end : end.id;
}

type GraphRenderer = { setPixelRatio: (value: number) => void };

type OrbitControls = {
    autoRotate: boolean;
    autoRotateSpeed: number;
    target: { set: (x: number, y: number, z: number) => void };
};

/** Аксессор 3d-force-graph: вызывает себя в обоих режимах (get/set) и возвращает граф. */
type Setter = (...args: unknown[]) => ForceGraph;

/**
 * Локальный контракт инстанса. Пакетные типы параметризованы типами узла и ребра
 * three-forcegraph; нам нужен только крошечный срез API, поэтому описываем его здесь.
 */
type ForceGraph = {
    width: (value?: number) => ForceGraph;
    height: (value?: number) => ForceGraph;
    graphData: (data: unknown) => ForceGraph;
    backgroundColor: Setter;
    showNavInfo: Setter;
    enableNodeDrag: Setter;
    warmupTicks: Setter;
    cooldownTicks: Setter;
    cooldownTime: Setter;
    nodeThreeObject: Setter;
    nodeThreeObjectExtend: Setter;
    nodeLabel: Setter;
    linkColor: Setter;
    linkWidth: Setter;
    linkOpacity: Setter;
    optimizeLinkRendering: Setter;
    onNodeClick: Setter;
    onBackgroundClick: Setter;
    onEngineStop: Setter;
    refresh: () => ForceGraph;
    cameraPosition: (position: { x?: number; y?: number; z?: number }, lookAt?: unknown, ms?: number) => ForceGraph;
    zoomToFit?: (ms?: number, padding?: number) => ForceGraph;
    pauseAnimation: () => ForceGraph;
    resumeAnimation: () => ForceGraph;
    renderer?: () => GraphRenderer;
    controls?: () => OrbitControls;
    _destructor?: () => void;
};

export async function createPeopleScene(
    host: HTMLElement,
    data: SceneData,
    options: SceneOptions,
): Promise<Scene> {
    const textures: THREE.Texture[] = [];
    const sprites = new Map<string, THREE.Sprite>();

    let level: QualityLevel = options.lowPower ? 2 : 0;
    let textureSize = planFor(level).textureSize;
    let current: SceneData = applyPlan(planFor(level), data);
    let adjacency = buildAdjacency(current);
    let nodeById = new Map<string, SceneNode>(current.nodes.map((node) => [node.id, node]));

    const highlightNodes = new Set<string>();
    const highlightLinks = new Set<unknown>();

    const linkColor = (link: { weight: number }): string => {
        if (highlightLinks.size > 0) return highlightLinks.has(link) ? COLORS.linkActive : COLORS.linkWeakActive;
        return link.weight >= 3 ? COLORS.linkStrong : link.weight === 2 ? COLORS.linkMid : COLORS.linkWeak;
    };
    const linkWidth = (link: { weight: number }): number => {
        // Толщину получают только сильные связи (3+ общих песни): каждая толстая связь —
        // отдельный instanced-меш, и на клубе в 80 человек их сотни. Слабые связи рисуем
        // линиями (один draw call на все) — на глаз вес всё равно читается по цвету.
        const strong = link.weight >= 3;
        if (highlightLinks.size > 0 && highlightLinks.has(link)) return strong ? 1.6 : 0.8;
        return strong ? 0.5 + Math.min(link.weight, 6) * 0.22 : 0;
    };
    const linkOpacity = (link: { weight: number }): number => {
        // При bundled-рендеринге материал общий на группу цветов, поэтому прозрачность
        // задаём состоянием (обычное/подсветка), а вес читается по цвету.
        if (highlightLinks.size === 0) return 0.62;
        return highlightLinks.has(link) ? 0.95 : 0.12;
    };

    // В конструктор 3d-force-graph принимает только controlType/rendererConfig —
    // остальное настраивается цепочкой аксессоров.
    const graph = new ForceGraph3D(host, {
        controlType: "orbit",
        rendererConfig: { antialias: false, alpha: false, stencil: false, powerPreference: "low-power" },
    }) as unknown as ForceGraph;

    graph
        .backgroundColor(COLORS.background)
        .showNavInfo(false)
        .enableNodeDrag(false)
        .warmupTicks(12)
        .cooldownTicks(COOLDOWN_TICKS)
        .cooldownTime(6000)
        .nodeThreeObject(spriteFor)
        .nodeThreeObjectExtend(false)
        .nodeLabel((node: SceneNode) => labelOf(node))
        .linkColor(linkColor)
        .linkWidth(linkWidth)
        .linkOpacity(linkOpacity)
        // По умолчанию каждая связь — отдельный объект: 700 связей = 700 draw call на кадр.
        // В режиме оптимизации линии пакуются в один LineSegments, а толстые связи — в
        // InstancedMesh по цвету, то есть 3–4 draw call на все рёбра.
        .optimizeLinkRendering(true)
        .onNodeClick((node: SceneNode) => select(node.id))
        .onBackgroundClick(() => select(null));

    // DPR ровно 1: граф из мягких спрайтов и линий на DPR 2 не выглядит лучше,
    // а растеризация дорожает вчетверо. Переопределение — только для замеров.
    graph.renderer?.().setPixelRatio(options.pixelRatio ?? DEFAULT_DPR);

    let graphLinks: SceneLink[] = [];
    setGraphData(current);
    graph.cameraPosition({ x: 0, y: 90, z: 460 });

    let destroyed = false;
    let inViewport = true;
    let engineStopped = false;
    let started = false;
    let userTookOver = false;
    let probing = false;
    let idleTimer = 0;
    let orbitTimer = 0;
    let rebuildTimer = 0;
    let orbitActive = false;
    const autoOrbitAllowed = !options.reducedMotion && !options.lowPower;
    const adaptive = options.adaptive ?? true;
    const orbitMs = options.orbitMs ?? ORBIT_MS;

    graph.onEngineStop(() => {
        engineStopped = true;
        if (started) return;
        started = true;
        // Layout замёрз. Вписываем граф в кадр, даём камере короткий обход и сразу
        // переводим сцену в режим «кадры только по взаимодействию».
        graph.zoomToFit?.(600, 48);
        window.setTimeout(() => {
            if (destroyed || !inViewport) return;
            if (autoOrbitAllowed && !userTookOver) startAutoOrbit();
            else holdRender();
            void adapt();
        }, 700);
    });

    /**
     * Один замер после старта: пока идёт авто-оборот, считаем кадры и при нехватке
     * fps спускаемся по уровням упрощения. Повторные замеры — уже на упрощённых данных.
     */
    async function adapt(): Promise<void> {
        if (!adaptive) return;
        probing = true;
        graph.resumeAnimation();
        for (let step = 0; step < 3 && !destroyed; step++) {
            // Окно обхода закрылось — не продлеваем рендер ради следующих замеров.
            if (step > 0 && !orbitActive) break;
            const fps = await measureFps(PROBE_MS);
            if (destroyed || fps <= 0) break;
            const next = chooseLevel(fps, level, data);
            if (next === level) break;
            rebuild(next);
            if (step < 2) await delay(PROBE_PAUSE_MS);
        }
        probing = false;
        if (destroyed) return;
        // Окно обхода уже закрылось, пока шёл замер: гасим цикл, иначе он будет крутиться вхолостую.
        if (!orbitActive) stopRendering();
    }

    /** Кадры считаем по rAF: пока сцена рендерится, это честная частота кадров. */
    function measureFps(ms: number): Promise<number> {
        return new Promise((resolve) => {
            let frames = 0;
            const start = performance.now();
            const tick = (now: number) => {
                if (destroyed) {
                    resolve(0);
                    return;
                }
                // Секция ушла из кадра или вкладка скрыта — кадры не про наш рендер,
                // замер недействителен: 0 означает «данных нет», уровень не меняем.
                if (!inViewport || document.hidden) {
                    resolve(0);
                    return;
                }
                frames++;
                const elapsed = now - start;
                if (elapsed >= ms) {
                    resolve(frames / (elapsed / 1000));
                    return;
                }
                requestAnimationFrame(tick);
            };
            requestAnimationFrame(tick);
        });
    }

    function delay(ms: number): Promise<void> {
        return new Promise((resolve) => {
            window.clearTimeout(rebuildTimer);
            rebuildTimer = window.setTimeout(resolve, ms);
        });
    }

    /**
     * Пересборка графа на новом уровне: старые спрайты и текстуры освобождаем,
     * данные фильтруем заново от исходных (деградация только вниз, без накопления).
     */
    function rebuild(next: QualityLevel): void {
        level = next;
        const plan = planFor(next);
        textureSize = plan.textureSize;
        current = applyPlan(plan, data);
        adjacency = buildAdjacency(current);
        nodeById = new Map(current.nodes.map((node) => [node.id, node]));

        for (const [, sprite] of sprites) (sprite.material as THREE.SpriteMaterial).dispose();
        sprites.clear();
        for (const texture of textures) texture.dispose();
        textures.length = 0;
        highlightNodes.clear();
        highlightLinks.clear();

        graph.cooldownTicks(REBUILD_COOLDOWN_TICKS).cooldownTime(3000);
        // Новая раскладка ещё не осела: до engineStop пауза запрещена, иначе layout замрёт.
        engineStopped = false;
        setGraphData(current);
        graph.resumeAnimation();
        options.onQuality?.(next);
    }

    /** Клоны обязательны: force-graph мутирует узлы и концы рёбер в процессе раскладки. */
    function setGraphData(value: SceneData): void {
        graphLinks = value.links.map((link) => ({ ...link }));
        graph.graphData({
            nodes: value.nodes.map((node) => ({ ...node })),
            links: graphLinks,
        });
    }

    const onPointer = () => {
        if (destroyed) return;
        // Пользователь взял камеру: авто-оборот выключаем до конца жизни сцены.
        if (autoOrbitAllowed && !userTookOver) {
            userTookOver = true;
            setAutoOrbit(false);
            orbitActive = false;
            window.clearTimeout(orbitTimer);
        }
        holdRender();
    };
    host.addEventListener("pointerdown", onPointer, { passive: true });
    host.addEventListener("pointermove", onPointer, { passive: true });
    host.addEventListener("wheel", onPointer, { passive: true });

    const resize = new ResizeObserver(() => {
        if (destroyed) return;
        graph.width(host.clientWidth).height(host.clientHeight);
    });
    resize.observe(host);

    const visibility = new IntersectionObserver(
        (entries) => {
            inViewport = entries.some((entry) => entry.isIntersecting);
            if (inViewport) resume();
            else pause();
        },
        { threshold: 0.1 },
    );
    visibility.observe(host);

    const onDocumentVisibility = () => {
        if (document.hidden) pause();
        else resume();
    };
    document.addEventListener("visibilitychange", onDocumentVisibility);

    function setAutoOrbit(on: boolean): void {
        const controls = graph.controls?.();
        if (!controls) return;
        controls.autoRotate = on;
        controls.autoRotateSpeed = AUTO_ORBIT_SPEED;
    }

    /** Короткий обход камеры после появления секции: дальше сцена статична до жеста. */
    function startAutoOrbit(): void {
        if (destroyed || !inViewport || document.hidden || userTookOver) return;
        setAutoOrbit(true);
        orbitActive = true;
        graph.resumeAnimation();
        window.clearTimeout(orbitTimer);
        orbitTimer = window.setTimeout(() => {
            if (destroyed) return;
            orbitActive = false;
            setAutoOrbit(false);
            stopRendering();
        }, orbitMs);
    }

    /** Короткое окно рендера: пользователь крутит — рисуем; отпустил — пауза. */
    function holdRender(): void {
        if (destroyed || !inViewport || document.hidden) return;
        graph.resumeAnimation();
        window.clearTimeout(idleTimer);
        // Пока симуляция не осела, пауза недопустима: pauseAnimation останавливает и тики
        // раскладки, layout замёрз бы на полпути. Симуляция сама уложится в cooldownTime.
        if (!engineStopped) return;
        idleTimer = window.setTimeout(() => {
            if (destroyed || probing) return;
            stopRendering();
        }, IDLE_RENDER_MS);
    }

    function stopRendering(): void {
        if (destroyed || probing) return;
        setAutoOrbit(false);
        graph.pauseAnimation();
    }

    function pause(): void {
        orbitActive = false;
        window.clearTimeout(orbitTimer);
        window.clearTimeout(idleTimer);
        if (!destroyed) graph.pauseAnimation();
    }

    function resume(): void {
        if (destroyed || !inViewport || document.hidden) return;
        holdRender();
    }

    function select(id: string | null): void {
        highlightNodes.clear();
        highlightLinks.clear();

        if (id !== null) {
            highlightNodes.add(id);
            for (const neighbor of adjacency.get(id) ?? []) highlightNodes.add(neighbor.id);

            const links = graphLinks as unknown as Array<{ source: LinkEnd; target: LinkEnd }>;
            for (const link of links) {
                if (endId(link.source) === id || endId(link.target) === id) highlightLinks.add(link);
            }
        }

        // Спрайтам меняем только прозрачность — объекты, текстуры и материалы уже созданы.
        for (const [nodeId, sprite] of sprites) {
            const material = sprite.material as THREE.SpriteMaterial;
            material.opacity = highlightNodes.size === 0 || highlightNodes.has(nodeId) ? 1 : 0.22;
        }

        // Переустановка аксессоров заставляет пересобрать материалы рёбер (как в примере highlight).
        graph.linkColor(linkColor).linkWidth(linkWidth).linkOpacity(linkOpacity);
        graph.refresh();

        const node = id === null ? undefined : nodeById.get(id);
        options.onSelect(
            node
                ? {
                      name: node.name,
                      songs: node.songs,
                      neighbors: (adjacency.get(node.id) ?? [])
                          .slice()
                          .sort((a, b) => b.weight - a.weight || a.name.localeCompare(b.name, "ru"))
                          .map((neighbor) => ({ name: neighbor.name, weight: neighbor.weight })),
                  }
                : null,
        );

        holdRender();
    }

    function labelOf(node: SceneNode): string {
        const escaped = node.name.replace(/[<>&"']/g, (char) => `&#${char.charCodeAt(0)};`);
        return `<span>${escaped}</span> <span style="opacity:.6">· ${node.songs}</span>`;
    }

    function spriteFor(node: SceneNode): THREE.Sprite {
        const cached = sprites.get(node.id);
        if (cached) return cached;

        const texture = createAvatarTexture(node);
        textures.push(texture);

        const material = new THREE.SpriteMaterial({
            map: texture,
            transparent: true,
            depthWrite: false,
            toneMapped: false,
        });
        const sprite = new THREE.Sprite(material);
        const size = 26 + Math.min(node.songs, 12) * 1.9;
        sprite.scale.set(size, size, 1);
        sprites.set(node.id, sprite);
        if (highlightNodes.size > 0 && !highlightNodes.has(node.id)) material.opacity = 0.22;
        return sprite;
    }

    function createAvatarTexture(node: SceneNode): THREE.CanvasTexture {
        const size = textureSize;
        const canvas = document.createElement("canvas");
        canvas.width = size;
        canvas.height = size;
        const context = canvas.getContext("2d")!;

        const texture = new THREE.CanvasTexture(canvas);
        texture.colorSpace = THREE.SRGBColorSpace;
        // Без мипмапов и сглаживания: спрайты и так мелкие, а память и фильтрация дешёвые.
        texture.generateMipmaps = false;
        texture.minFilter = THREE.LinearFilter;
        texture.magFilter = size <= 64 ? THREE.NearestFilter : THREE.LinearFilter;

        const paint = (image?: HTMLImageElement) => {
            paintAvatar(context, node.name, size, image);
            texture.needsUpdate = true;
        };
        paint();

        // Аватарки грузим только когда URL реально есть: пустой AvatarUrl — сразу буква,
        // без 404-запросов. Ошибку загрузки не ретраим — остаётся буква.
        if (node.avatarUrl) {
            const image = new Image();
            image.crossOrigin = "anonymous";
            image.decoding = "async";
            image.onload = () => {
                if (destroyed) return;
                paint(image);
            };
            image.src = node.avatarUrl;
        }

        return texture;
    }

    function destroy(): void {
        if (destroyed) return;
        destroyed = true;
        window.clearTimeout(idleTimer);
        window.clearTimeout(orbitTimer);
        window.clearTimeout(rebuildTimer);
        resize.disconnect();
        visibility.disconnect();
        document.removeEventListener("visibilitychange", onDocumentVisibility);
        host.removeEventListener("pointerdown", onPointer);
        host.removeEventListener("pointermove", onPointer);
        host.removeEventListener("wheel", onPointer);

        for (const [, sprite] of sprites) {
            (sprite.material as THREE.SpriteMaterial).dispose();
        }
        sprites.clear();
        for (const texture of textures) texture.dispose();
        textures.length = 0;

        graph.pauseAnimation();
        graph._destructor?.();
    }

    return { destroy, pause, resume };
}

function paintAvatar(
    context: CanvasRenderingContext2D,
    name: string,
    size: number,
    image?: HTMLImageElement,
): void {
    const center = size / 2;
    const radius = center - Math.max(2, Math.round(size / 32));

    context.clearRect(0, 0, size, size);
    context.save();
    context.beginPath();
    context.arc(center, center, radius, 0, Math.PI * 2);
    context.closePath();
    context.clip();

    if (image) {
        context.drawImage(image, 0, 0, size, size);
    } else {
        context.fillStyle = COLORS.letterBackground;
        context.fillRect(0, 0, size, size);
        context.fillStyle = COLORS.letter;
        context.font = `500 ${Math.round(size * 0.44)}px system-ui, -apple-system, 'Segoe UI', sans-serif`;
        context.textAlign = "center";
        context.textBaseline = "middle";
        context.fillText((name.trim().slice(0, 1) || "?").toUpperCase(), center, center + 1);
    }
    context.restore();

    context.beginPath();
    context.arc(center, center, radius, 0, Math.PI * 2);
    context.strokeStyle = COLORS.ring;
    context.lineWidth = Math.max(1, size / 48);
    context.stroke();
}

function buildAdjacency(data: SceneData): Map<string, Neighbor[]> {
    const names = new Map<string, string>(data.nodes.map((node) => [node.id, node.name]));
    const adjacency = new Map<string, Neighbor[]>(data.nodes.map((node) => [node.id, []]));

    for (const link of data.links) {
        const sourceName = names.get(link.source);
        const targetName = names.get(link.target);
        if (sourceName === undefined || targetName === undefined) continue;
        adjacency.get(link.source)?.push({ id: link.target, name: targetName, weight: link.weight });
        adjacency.get(link.target)?.push({ id: link.source, name: sourceName, weight: link.weight });
    }

    return adjacency;
}
