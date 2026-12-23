import {forceCenter, forceLink, forceManyBody, forceSimulation} from "d3-force-3d";
import type {SimulationLinkDatum, SimulationNodeDatum} from "d3-force-3d";
import * as THREE from "three";
import {OrbitControls} from "three/examples/jsm/controls/OrbitControls.js";

import {api} from "$lib/api/client";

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
 * Сцена 3D-графа клуба: люди — точки с аватарками из общего атласа, рёбра — общие песни.
 *
 * Модуль грузится только по требованию (dynamic import из компонента): three и
 * d3-force-3d не попадают в начальный JS маршрута и не грузятся на сервере.
 *
 * Почему не спрайт на человека. Программный растеризатор (SwiftShader, любой браузер
 * без GPU) упирается не в заливку пикселей, а в подготовку каждого объекта: спрайт и
 * каждая линия — отдельный draw call и отдельный обход. Замеры на 4x CPU-троттлинге:
 * 80 узлов и 83 draw call — 24 fps, 40 узлов и 43 draw call — 39 fps при почти той же
 * площади канваса. Поэтому вся сцена сводится к трём объектам: один `THREE.Points`
 * (все люди, атлас аватарок в одной текстуре), один `THREE.LineSegments` (все связи,
 * цвет по весу через vertex colors) и сама камера.
 *
 * Раскладку считает d3-force-3d — тот же движок, что был внутри 3d-force-graph, но
 * без прослойки: тик вызываем сами в своём кадре, поэтому цикл рендера полностью под
 * контролем (пауза вне вьюпорта, остановка после оборотa камеры).
 *
 * Прочее:
 * - DPR ровно 1: точки и линии мягкие, а пикселей вчетверо меньше;
 * - постоянного rAF-цикла нет: камера обходит граф 4.5 с после раскладки, дальше кадры
 *   рисуются только на взаимодействие и через 900 мс замирают;
 * - один замер fps после старта, при нехватке — уровень упрощения (см. `quality.ts`);
 * - рендер останавливается, когда секция вне вьюпорта или вкладка скрыта.
 */

export type SceneNode = GraphNode;
export type SceneLink = GraphLink;
export type SceneData = GraphData;

export type SceneNeighbor = { name: string; weight: number };
export type SceneSelection = { name: string; songs: number; neighbors: SceneNeighbor[] };

export type SceneOptions = {
    /** prefers-reduced-motion: без авто-оборота камеры и без анимации раскладки. */
    reducedMotion: boolean;
    /** слабое устройство (мало памяти/ядер): сразу упрощённый уровень и без оборота. */
    lowPower: boolean;
    /** Клик по узлу или по пустому месту (null) — компонент показывает имя и связи. */
    onSelect: (selection: SceneSelection | null) => void;
    /** Уровень упрощения изменился: 0 — полный вид, дальше — «упрощённый вид». */
    onQuality?: (level: QualityLevel) => void;
    /** Переопределение DPR (по умолчанию 1) — нужно только для замеров. */
    pixelRatio?: number;
    /** Адаптивное упрощение по замеру fps (по умолчанию включено). */
    adaptive?: boolean;
    /** Сколько миллисекунд крутить камеру после раскладки (по умолчанию 4.5 с). */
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
const IDLE_RENDER_MS = 900;
const ORBIT_MS = 4500;
const PROBE_MS = 1800;
const PROBE_PAUSE_MS = 1200;
const AUTO_ORBIT_SPEED = 0.45;
/** Потолок тиков раскладки: страховка от бесконечного «дрожания» на плотных графах. */
const MAX_TICKS = 260;
/**
 * Размер аватарки задаётся в экранных пикселях, а не в мировых единицах: тогда он
 * одинаков на любом канвасе, а стоимость кадра ограничена сверху (N × px²) — в
 * программном растеризаторе именно площадь спрайтов съедает бюджет кадра.
 */
const NODE_BASE_PX = 14;
const NODE_PX_PER_SONG = 1;
/**
 * Дальше размер не растёт: в программном растеризаторе стоимость спрайта — это его
 * площадь, и «самый активный» кружок в 28 px съедал больше fps, чем остальные вместе.
 */
const NODE_MAX_SONGS = 10;
const NODE_MAX_PX = NODE_BASE_PX + NODE_MAX_SONGS * NODE_PX_PER_SONG;
const PICK_MIN_PX = 14;
/**
 * Доля длины ребра, которую срезаем у каждого конца. Связь начинается не в центре
 * аватарки, а на её краю: так линии не просвечивают сквозь лица, и заодно исчезает
 * почти половина пикселей заливки — в программном растеризаторе это и есть fps.
 */
const LINK_TRIM = 0.3;
const CLICK_SLOP_PX = 8;
const CLICK_MAX_MS = 500;

/** Сетка атласа: 12×12 ячеек хватает на 120 человек и одну ячейку-заглушку. */
const ATLAS_GRID = 12;
const ATLAS_PLACEHOLDER_CELL = ATLAS_GRID * ATLAS_GRID - 1;

// «Black steel»: графит, сталь и один акцент — светлый металл. Никакого неона.
const COLORS = {
    background: "#0d0f10",
    letter: "#e8e9ea",
    letterBackground: "#1b1e21",
    ring: "#8b9198",
    linkWeak: "#3c4247",
    linkMid: "#565d63",
    linkStrong: "#8b9298",
    linkActive: "#e8e9ea",
};

/** Узел раскладки: d3-force-3d дописывает в него x/y/z/vx/vy/vz, мы — данные человека. */
type SimNode = SimulationNodeDatum & {
    id: string;
    name: string;
    songs: number;
    /** Левый верхний угол ячейки атласа в UV. */
    u: number;
    v: number;
};

type SimLink = SimulationLinkDatum<SimNode> & { weight: number };

type Neighbor = { id: string; name: string; weight: number };

export async function createPeopleScene(
    host: HTMLElement,
    data: SceneData,
    options: SceneOptions,
): Promise<Scene> {
    const pixelRatio = options.pixelRatio ?? DEFAULT_DPR;
    const adaptive = options.adaptive ?? true;
    const orbitMs = options.orbitMs ?? ORBIT_MS;
    const autoOrbitAllowed = !options.reducedMotion && !options.lowPower;

    let destroyed = false;
    let level: QualityLevel = options.lowPower ? 2 : 0;
    let current: SceneData = applyPlan(planFor(level), data);
    let adjacency = buildAdjacency(current);
    let nodeById = new Map<string, SceneNode>(current.nodes.map((node) => [node.id, node]));

    const width = () => Math.max(1, host.clientWidth);
    const height = () => Math.max(1, host.clientHeight);

    const renderer = new THREE.WebGLRenderer({
        antialias: false,
        alpha: false,
        stencil: false,
        // Глубина не нужна: точки и связи не перекрывают друг друга по z,
        // а лишний буфер глубины — это ещё один full-screen clear каждый кадр.
        depth: false,
        powerPreference: "low-power",
    });
    renderer.setPixelRatio(pixelRatio);
    renderer.setSize(width(), height(), false);
    renderer.setClearColor(COLORS.background, 1);
    renderer.domElement.style.display = "block";
    host.appendChild(renderer.domElement);

    const scene = new THREE.Scene();
    const camera = new THREE.PerspectiveCamera(45, width() / height(), 1, 6000);
    camera.position.set(0, 140, 900);

    const controls = new OrbitControls(camera, renderer.domElement);
    controls.enableDamping = false;
    controls.enablePan = false;
    controls.autoRotateSpeed = AUTO_ORBIT_SPEED;
    controls.minDistance = 60;
    controls.maxDistance = 3000;
    controls.target.set(0, 0, 0);
    controls.update();

    // Подсказка — обычный DOM поверх канваса: текст чётче, чем спрайт с текстом,
    // и ничего не стоит по draw call.
    const tooltip = document.createElement("div");
    tooltip.style.cssText = [
        "position:absolute",
        "pointer-events:none",
        "display:none",
        "padding:0.2rem 0.45rem",
        "border-radius:0.35rem",
        "border:1px solid rgba(139,145,152,0.35)",
        "background:rgba(13,15,16,0.92)",
        "color:#e8e9ea",
        "font-size:0.7rem",
        "line-height:1.25",
        "white-space:nowrap",
        "transform:translate(-50%,-140%)",
        "z-index:2",
    ].join(";");
    host.appendChild(tooltip);

    // --- сцена: точки, линии, симуляция ---

    let points: THREE.Points | null = null;
    let pointsGeom: THREE.BufferGeometry | null = null;
    let pointsMat: THREE.ShaderMaterial | null = null;
    let lines: THREE.LineSegments | null = null;
    let linesGeom: THREE.BufferGeometry | null = null;
    let linesMat: THREE.LineBasicMaterial | null = null;
    let atlas: THREE.CanvasTexture | null = null;

    let simNodes: SimNode[] = [];
    let simLinks: SimLink[] = [];
    // Стартовая симуляция сразу остановлена: у d3-force-3d конструктор заводит таймер,
    // а раскладку мы считаем сами, в своём кадре.
    let sim = forceSimulation<SimNode>([], 3).stop();
    let sizes: Float32Array = new Float32Array(0);
    /** Размеры в экранных пикселях: в мировые их переводит applyNodeSizes() после вписывания камеры. */
    let sizesPx: Float32Array = new Float32Array(0);
    let baseColors: Float32Array = new Float32Array(0);

    let highlight = new Set<string>();
    let selectedId: string | null = null;
    let highlightedLinks = new Uint8Array(0);

    const uniforms = {
        uAtlas: {value: null as THREE.Texture | null},
        uCell: {value: 1 / ATLAS_GRID},
        uPixels: {value: 500},
    };

    /** Сколько аватарок качаем одновременно: 80 запросов в один залп — лишние соединения на телефоне. */
    const ATLAS_PARALLEL = 4;

    /**
     * Лица по `id@cell`: пересборка уровня (buildScene зовётся заново под новый план)
     * не должна качать те же аватарки второй раз.
     */
    const avatarImages = new Map<string, CanvasImageSource>();

    // --- цикл рендера ---

    let rafId = 0;
    let simulating = false;
    let ticks = 0;
    let probing = false;
    let orbitActive = false;
    let orbitEnd = 0;
    let idleUntil = 0;
    let userTookOver = false;

    let inViewport = true;
    let hovered = -1;
    let downX = 0;
    let downY = 0;
    let downAt = 0;

    const resizeObserver = new ResizeObserver(() => {
        if (destroyed) return;
        renderer.setSize(width(), height(), false);
        camera.aspect = width() / height();
        camera.updateProjectionMatrix();
        updatePixelUniform();
        // Полотно изменилось — пересчитываем мировые размеры аватарок (камеру не трогаем,
        // чтобы не сбрасывать зум пользователя).
        applyNodeSizes();
        schedule();
    });
    resizeObserver.observe(host);

    const visibility = new IntersectionObserver(
        (entries) => {
            inViewport = entries.some((entry) => entry.isIntersecting);
            if (inViewport) resume();
            else pause();
        },
        {threshold: 0.1},
    );
    visibility.observe(host);

    const onDocumentVisibility = () => {
        if (document.hidden) pause();
        else resume();
    };
    document.addEventListener("visibilitychange", onDocumentVisibility);

    // --- ввод ---

    const canvas = renderer.domElement;

    const takeOver = () => {
        if (!autoOrbitAllowed || userTookOver) return;
        // Пользователь взял камеру: авто-оборот выключаем до конца жизни сцены.
        userTookOver = true;
        orbitActive = false;
        controls.autoRotate = false;
    };

    const onPointerDown = (event: PointerEvent) => {
        if (destroyed) return;
        takeOver();
        holdRender();
        downX = event.clientX;
        downY = event.clientY;
        downAt = performance.now();
    };

    const onPointerMove = (event: PointerEvent) => {
        if (destroyed) return;
        takeOver();
        holdRender();
        updateHover(event.clientX, event.clientY);
    };

    const onPointerUp = (event: PointerEvent) => {
        if (destroyed) return;
        const moved = Math.hypot(event.clientX - downX, event.clientY - downY);
        const elapsed = performance.now() - downAt;
        if (moved > CLICK_SLOP_PX || elapsed > CLICK_MAX_MS) return;
        const hit = pick(event.clientX, event.clientY);
        select(hit ? hit.node.id : null);
    };

    const onPointerLeave = () => {
        hovered = -1;
        tooltip.style.display = "none";
        canvas.style.cursor = "";
    };

    const onWheel = () => {
        if (destroyed) return;
        takeOver();
        holdRender();
    };

    canvas.addEventListener("pointerdown", onPointerDown, {passive: true});
    canvas.addEventListener("pointermove", onPointerMove, {passive: true});
    canvas.addEventListener("pointerup", onPointerUp, {passive: true});
    canvas.addEventListener("pointerleave", onPointerLeave, {passive: true});
    canvas.addEventListener("wheel", onWheel, {passive: true});

    // Первая сборка — только здесь: выше объявлены все поля состояния, которые она трогает
    // (иначе `hovered` и прочие попадают в temporal dead zone).
    buildScene();
    startLayout();

    return {
        destroy,
        pause,
        resume,
    } as Scene;

    // ---------------------------------------------------------------- раскладка

    /** Собирает симуляцию, атлас и оба объекта сцены под текущий уровень качества. */
    function buildScene(): void {
        disposeObjects();

        const plan = planFor(level);
        current = applyPlan(plan, data);
        adjacency = buildAdjacency(current);
        nodeById = new Map(current.nodes.map((node) => [node.id, node]));

        const cell = plan.textureSize;
        const built = buildAtlas(current.nodes, cell);
        atlas = built.texture;
        uniforms.uAtlas.value = atlas;

        simNodes = current.nodes.map((node, index) => {
            const column = index % ATLAS_GRID;
            const row = Math.floor(index / ATLAS_GRID);
            return {
                id: node.id,
                name: node.name,
                songs: node.songs,
                u: column / ATLAS_GRID,
                v: row / ATLAS_GRID,
                index,
                ...startPosition(index),
            };
        });

        simLinks = current.links.map((link) => ({
            source: link.source,
            target: link.target,
            weight: link.weight,
        }));

        sizes = new Float32Array(simNodes.length);
        sizesPx = new Float32Array(simNodes.length);
        const positions = new Float32Array(simNodes.length * 3);
        const uvs = new Float32Array(simNodes.length * 2);
        const alphas = new Float32Array(simNodes.length).fill(1);
        for (let i = 0; i < simNodes.length; i++) {
            const node = simNodes[i];
            sizesPx[i] = NODE_BASE_PX + Math.min(node.songs, NODE_MAX_SONGS) * NODE_PX_PER_SONG;
            sizes[i] = sizesPx[i];
            positions[i * 3] = node.x ?? 0;
            positions[i * 3 + 1] = node.y ?? 0;
            positions[i * 3 + 2] = node.z ?? 0;
            uvs[i * 2] = node.u;
            uvs[i * 2 + 1] = node.v;
        }

        pointsGeom = new THREE.BufferGeometry();
        pointsGeom.setAttribute("position", new THREE.BufferAttribute(positions, 3));
        pointsGeom.setAttribute("aUv", new THREE.BufferAttribute(uvs, 2));
        pointsGeom.setAttribute("aSize", new THREE.BufferAttribute(sizes, 1));
        pointsGeom.setAttribute("aAlpha", new THREE.BufferAttribute(alphas, 1));

        pointsMat = new THREE.ShaderMaterial({
            uniforms,
            vertexShader: POINTS_VERTEX,
            fragmentShader: POINTS_FRAGMENT,
            transparent: true,
            depthWrite: false,
            depthTest: false,
        });

        points = new THREE.Points(pointsGeom, pointsMat);
        points.frustumCulled = false;
        points.renderOrder = 1;
        scene.add(points);

        if (simLinks.length > 0) {
            const count = simLinks.length;
            baseColors = new Float32Array(count * 6);
            const colors = new Float32Array(count * 6);
            for (let i = 0; i < count; i++) {
                const color = new THREE.Color(linkColorOf(simLinks[i].weight));
                for (let end = 0; end < 2; end++) {
                    const at = i * 6 + end * 3;
                    baseColors[at] = color.r;
                    baseColors[at + 1] = color.g;
                    baseColors[at + 2] = color.b;
                    colors[at] = color.r;
                    colors[at + 1] = color.g;
                    colors[at + 2] = color.b;
                }
            }

            linesGeom = new THREE.BufferGeometry();
            linesGeom.setAttribute("position", new THREE.BufferAttribute(new Float32Array(count * 6), 3));
            linesGeom.setAttribute("color", new THREE.BufferAttribute(colors, 3));

            linesMat = new THREE.LineBasicMaterial({
                vertexColors: true,
                transparent: true,
                opacity: 0.62,
                depthWrite: false,
                depthTest: false,
            });

            lines = new THREE.LineSegments(linesGeom, linesMat);
            lines.frustumCulled = false;
            lines.renderOrder = 0;
            scene.add(lines);
        } else {
            baseColors = new Float32Array(0);
        }

        highlightedLinks = new Uint8Array(simLinks.length);
        highlight = new Set();
        selectedId = null;
        hovered = -1;
        tooltip.style.display = "none";

        updatePixelUniform();
    }

    /** Симуляция создаётся заново на каждую раскладку: у d3 нет дешёвого «сброса». */
    function createSimulation(): void {
        sim.stop();
        sim = forceSimulation<SimNode>(simNodes, 3)
            .force(
                "link",
                forceLink<SimNode, SimLink>(simLinks)
                    .id((node) => node.id)
                    .distance((link) => 26 + 60 / Math.max(1, link.weight))
                    .strength(0.35),
            )
            .force("charge", forceManyBody<SimNode>().strength(-42).distanceMax(700))
            .force("center", forceCenter<SimNode>(0, 0, 0))
            .stop();
        sim.alpha(1).alphaDecay(0.055).alphaMin(0.001);
        ticks = 0;
    }

    function startLayout(): void {
        createSimulation();

        if (options.reducedMotion) {
            // Без анимации: считаем всю раскладку сразу и показываем готовый кадр.
            sim.tick(MAX_TICKS);
            simulating = false;
            writePositions();
            fitCamera();
            onSettled(true);
        } else {
            simulating = true;
            writePositions();
            schedule();
        }
    }

    function onSettled(instant: boolean): void {
        if (destroyed) return;
        fitCamera();
        if (instant) {
            idleUntil = 0;
            schedule();
            return;
        }
        if (autoOrbitAllowed && !userTookOver) startOrbit();
        else holdRender();
        void adapt();
    }

    function startOrbit(): void {
        if (destroyed || !inViewport || document.hidden || userTookOver) return;
        orbitActive = true;
        controls.autoRotate = true;
        orbitEnd = performance.now() + orbitMs;
        schedule();
    }

    /**
     * Один замер после старта: пока идёт авто-оборот, считаем кадры и при нехватке
     * fps спускаемся по уровням упрощения. Повторные замеры — уже на упрощённых данных.
     */
    async function adapt(): Promise<void> {
        if (!adaptive) return;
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
    }

    /** Кадры считаем по rAF: пока сцена рендерится, это честная частота кадров. */
    function measureFps(ms: number): Promise<number> {
        probing = true;
        schedule();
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
        return new Promise((resolve) => window.setTimeout(resolve, ms));
    }

    /** Пересборка под новый уровень: старые объекты и атлас освобождаем, данные фильтруем заново. */
    function rebuild(next: QualityLevel): void {
        level = next;
        buildScene();
        startLayout();
        options.onQuality?.(next);
    }

    function schedule(): void {
        if (destroyed || rafId !== 0) return;
        rafId = requestAnimationFrame(frame);
    }

    function frame(now: number): void {
        rafId = 0;
        if (destroyed) return;

        let keep = false;

        if (simulating) {
            sim.tick();
            ticks++;
            writePositions();
            if (ticks >= MAX_TICKS || sim.alpha() <= sim.alphaMin()) {
                simulating = false;
                onSettled(false);
            } else {
                keep = true;
            }
        }

        if (orbitActive) {
            if (now >= orbitEnd) {
                orbitActive = false;
                controls.autoRotate = false;
            } else {
                keep = true;
            }
        }

        if (probing) keep = true;

        controls.update();
        renderer.render(scene, camera);

        if (keep || now < idleUntil) schedule();
    }

    /** Короткое окно рендера: пользователь крутит — рисуем; отпустил — пауза. */
    function holdRender(): void {
        if (destroyed || !inViewport || document.hidden) return;
        idleUntil = performance.now() + IDLE_RENDER_MS;
        schedule();
    }

    function pause(): void {
        orbitActive = false;
        controls.autoRotate = false;
        idleUntil = 0;
        if (rafId !== 0) {
            cancelAnimationFrame(rafId);
            rafId = 0;
        }
    }

    function resume(): void {
        if (destroyed || !inViewport || document.hidden) return;
        if (simulating || orbitActive || probing) schedule();
        else holdRender();
    }

    // ---------------------------------------------------------------- геометрия

    /** Переливает позиции симуляции в буферы: 80 вершин и 700 отрезков — доли миллисекунды. */
    function writePositions(): void {
        if (pointsGeom) {
            const attribute = pointsGeom.getAttribute("position") as THREE.BufferAttribute;
            const array = attribute.array as Float32Array;
            for (let i = 0; i < simNodes.length; i++) {
                const node = simNodes[i];
                array[i * 3] = node.x ?? 0;
                array[i * 3 + 1] = node.y ?? 0;
                array[i * 3 + 2] = node.z ?? 0;
            }
            attribute.needsUpdate = true;
        }

        if (linesGeom) {
            const attribute = linesGeom.getAttribute("position") as THREE.BufferAttribute;
            const array = attribute.array as Float32Array;
            for (let i = 0; i < simLinks.length; i++) {
                const link = simLinks[i];
                const source = link.source as SimNode;
                const target = link.target as SimNode;
                if (!source || !target || typeof source !== "object" || typeof target !== "object") continue;
                const sx = source.x ?? 0;
                const sy = source.y ?? 0;
                const sz = source.z ?? 0;
                const dx = (target.x ?? 0) - sx;
                const dy = (target.y ?? 0) - sy;
                const dz = (target.z ?? 0) - sz;
                array[i * 6] = sx + dx * LINK_TRIM;
                array[i * 6 + 1] = sy + dy * LINK_TRIM;
                array[i * 6 + 2] = sz + dz * LINK_TRIM;
                array[i * 6 + 3] = sx + dx * (1 - LINK_TRIM);
                array[i * 6 + 4] = sy + dy * (1 - LINK_TRIM);
                array[i * 6 + 5] = sz + dz * (1 - LINK_TRIM);
            }
            attribute.needsUpdate = true;
        }
    }

    /** Вписывает осевшую раскладку в кадр: камера смотрит в центр с небольшим наклоном. */
    function fitCamera(): void {
        let radius = 1;
        for (const node of simNodes) {
            radius = Math.max(radius, Math.hypot(node.x ?? 0, node.y ?? 0, node.z ?? 0));
        }
        const fov = (camera.fov * Math.PI) / 180;
        // Отступ под аватарки считается в пикселях: половина самой крупной не должна
        // вылезать за кадр, а её мировые размеры зависят от получившейся дистанции.
        const pad = Math.max(0.5, 1 - NODE_MAX_PX / Math.max(1, height() * pixelRatio));
        const distance = radius / Math.tan(fov / 2) / pad;
        camera.position.set(0, distance * 0.18, distance);
        controls.target.set(0, 0, 0);
        controls.update();
        applyNodeSizes();
    }

    /** Переводит пиксельные размеры аватарок в мировые под текущую камеру и полотно. */
    function applyNodeSizes(): void {
        if (!pointsGeom || sizes.length === 0) return;
        const distance = Math.max(1, camera.position.length());
        const scale = distance / Math.max(1, uniforms.uPixels.value);
        for (let i = 0; i < sizes.length; i++) sizes[i] = sizesPx[i] * scale;
        (pointsGeom.getAttribute("aSize") as THREE.BufferAttribute).needsUpdate = true;
    }

    function updatePixelUniform(): void {
        // gl_PointSize задаётся в физических пикселях буфера, поэтому DPR входит множителем.
        const fov = (camera.fov * Math.PI) / 180;
        uniforms.uPixels.value = (height() * pixelRatio) / (2 * Math.tan(fov / 2));
    }

    // ---------------------------------------------------------------- выбор

    /**
     * Попадание считаем в экранных координатах, а не рейкастером по точкам: у `THREE.Points`
     * порог задаётся в мировых единицах, а размер точки у нас в пикселях, поэтому рейкаст
     * «плывёт» при зуме. Проекция 120 узлов на pointermove стоит копейки.
     */
    function pick(clientX: number, clientY: number): {index: number; node: SimNode} | null {
        if (simNodes.length === 0) return null;
        const rect = canvas.getBoundingClientRect();
        if (rect.width <= 0 || rect.height <= 0) return null;
        const px = clientX - rect.left;
        const py = clientY - rect.top;
        const halfWidth = rect.width / 2;
        const halfHeight = rect.height / 2;

        const projected = new THREE.Vector3();
        const world = new THREE.Vector3();
        let bestIndex = -1;
        let bestDistance = Infinity;

        for (let i = 0; i < simNodes.length; i++) {
            const node = simNodes[i];
            const x = node.x ?? 0;
            const y = node.y ?? 0;
            const z = node.z ?? 0;
            projected.set(x, y, z).project(camera);
            if (projected.z > 1) continue;
            const screenX = (projected.x + 1) * halfWidth;
            const screenY = (1 - projected.y) * halfHeight;
            const distance = Math.hypot(screenX - px, screenY - py);
            if (distance >= bestDistance) continue;

            world.set(x, y, z);
            const depth = Math.max(1, world.distanceTo(camera.position));
            const radius = Math.max(PICK_MIN_PX, (sizes[i] * uniforms.uPixels.value) / depth / 2);
            if (distance <= radius) {
                bestIndex = i;
                bestDistance = distance;
            }
        }

        return bestIndex < 0 ? null : {index: bestIndex, node: simNodes[bestIndex]};
    }

    function updateHover(clientX: number, clientY: number): void {
        const hit = pick(clientX, clientY);
        if (!hit) {
            if (hovered !== -1) {
                hovered = -1;
                tooltip.style.display = "none";
                canvas.style.cursor = "";
            }
            return;
        }

        hovered = hit.index;
        const rect = canvas.getBoundingClientRect();
        tooltip.textContent = `${hit.node.name} · ${hit.node.songs}`;
        tooltip.style.left = `${clientX - rect.left}px`;
        tooltip.style.top = `${clientY - rect.top}px`;
        tooltip.style.display = "block";
        canvas.style.cursor = "pointer";
    }

    function select(id: string | null): void {
        selectedId = id;
        highlight.clear();
        highlightedLinks.fill(0);

        if (id !== null) {
            highlight.add(id);
            for (const neighbor of adjacency.get(id) ?? []) highlight.add(neighbor.id);
            for (let i = 0; i < simLinks.length; i++) {
                const link = simLinks[i];
                const source = (link.source as SimNode).id;
                const target = (link.target as SimNode).id;
                if (source === id || target === id) highlightedLinks[i] = 1;
            }
        }

        applyHighlight();

        const node = id === null ? undefined : nodeById.get(id);
        options.onSelect(
            node
                ? {
                      name: node.name,
                      songs: node.songs,
                      neighbors: (adjacency.get(node.id) ?? [])
                          .slice()
                          .sort((a, b) => b.weight - a.weight || a.name.localeCompare(b.name, "ru"))
                          .map((neighbor) => ({name: neighbor.name, weight: neighbor.weight})),
                  }
                : null,
        );

        holdRender();
    }

    /** Перекраска при выборе: прозрачность людей и цвет связей — обновление двух буферов. */
    function applyHighlight(): void {
        if (pointsGeom) {
            const attribute = pointsGeom.getAttribute("aAlpha") as THREE.BufferAttribute;
            const array = attribute.array as Float32Array;
            const dim = highlight.size > 0;
            for (let i = 0; i < simNodes.length; i++) {
                array[i] = !dim || highlight.has(simNodes[i].id) ? 1 : 0.25;
            }
            attribute.needsUpdate = true;
        }

        if (linesGeom) {
            const attribute = linesGeom.getAttribute("color") as THREE.BufferAttribute;
            const array = attribute.array as Float32Array;
            const dim = highlight.size > 0;
            for (let i = 0; i < simLinks.length; i++) {
                const factor = !dim ? 1 : highlightedLinks[i] === 1 ? 1 : 0.22;
                for (let end = 0; end < 2; end++) {
                    const at = i * 6 + end * 3;
                    array[at] = baseColors[at] * factor;
                    array[at + 1] = baseColors[at + 1] * factor;
                    array[at + 2] = baseColors[at + 2] * factor;
                }
            }
            attribute.needsUpdate = true;
        }
    }

    // ---------------------------------------------------------------- атлас

    /**
     * Атлас аватарок: одна текстура на всех, сетка 12×12.
     *
     * Каждый человек получает свою ячейку (при отсутствии аватарки — буква имени),
     * а последняя ячейка — общая заглушка: её показываем, пока картинка грузится, и
     * оставляем навсегда, если она не загрузилась. Так битые URL не плодят текстуры
     * и не тянут по объекту на человека.
     */
    function buildAtlas(nodes: SceneNode[], cell: number): {texture: THREE.CanvasTexture} {
        const canvas = document.createElement("canvas");
        canvas.width = cell * ATLAS_GRID;
        canvas.height = cell * ATLAS_GRID;
        const context = canvas.getContext("2d")!;

        const texture = new THREE.CanvasTexture(canvas);
        // Без декодирования в линейное пространство и без мипмапов: шейдер отдаёт байты
        // как есть, поэтому картинка совпадает с тем, что нарисовано на canvas.
        texture.colorSpace = THREE.NoColorSpace;
        texture.flipY = false;
        texture.generateMipmaps = false;
        texture.minFilter = THREE.LinearFilter;
        texture.magFilter = THREE.LinearFilter;

        paintPlaceholder(context, ATLAS_PLACEHOLDER_CELL, cell);

        const cells = new Map<string, number>();
        nodes.forEach((node, index) => {
            if (index >= ATLAS_PLACEHOLDER_CELL) return;
            cells.set(node.id, index);
            paintLetter(context, index, cell, node.name);
        });

        texture.needsUpdate = true;

        // Аватарки грузим только когда URL реально есть: пустой AvatarUrl — сразу буква,
        // без запросов. Сама картинка идёт через наш /api/v1/avatars/{id}: t.me отдаёт
        // 302 без Access-Control-Allow-Origin, и в CORS-режиме браузер до CDN не доходит.
        const tasks: Array<() => Promise<void>> = [];
        nodes.forEach((node, index) => {
            if (!node.avatarUrl || index >= ATLAS_PLACEHOLDER_CELL) return;
            tasks.push(() => paintCellFromProxy(context, texture, cell, node.id, index));
        });
        void drain(tasks);

        return {texture};
    }

    async function paintCellFromProxy(
        context: CanvasRenderingContext2D,
        texture: THREE.CanvasTexture,
        cell: number,
        id: string,
        index: number,
    ): Promise<void> {
        const key = `${id}@${cell}`;
        let image = avatarImages.get(key);

        if (!image) {
            const loaded = await loadAvatar(id, cell);
            // Нет картинки (404, битая ссылка, нет прав) — в ячейке уже нарисована буква
            if (!loaded) return;
            avatarImages.set(key, loaded);
            image = loaded;
        }

        // Сцена пересобралась или умерла: текстура уже не на экране и её не жалко
        if (destroyed || atlas !== texture) return;

        paintImage(context, index, cell, image);
        texture.needsUpdate = true;
        schedule();
    }

    /** Аватарка через прокси: same-origin и с той же авторизацией, что у остальных запросов. */
    async function loadAvatar(id: string, cell: number): Promise<CanvasImageSource | null> {
        try {
            const response = await api.get(`/api/v1/avatars/${id}`, {
                params: {w: cell, h: cell, fit: "cover"},
                responseType: "blob",
            });
            const blob = response.data as Blob;
            return blob && blob.size > 0 ? await createImageBitmap(blob) : null;
        } catch {
            // 404 (аватарки нет) и сетевые ошибки — просто буква в кружке, без повторов
            return null;
        }
    }

    async function drain(tasks: Array<() => Promise<void>>): Promise<void> {
        for (let at = 0; at < tasks.length; at += ATLAS_PARALLEL) {
            await Promise.all(tasks.slice(at, at + ATLAS_PARALLEL).map((task) => task()));
        }
    }

    function cellOrigin(cell: number): {x: number; y: number} {
        return {
            x: (cell % ATLAS_GRID) * cellSize(),
            y: Math.floor(cell / ATLAS_GRID) * cellSize(),
        };
    }

    function cellSize(): number {
        return planFor(level).textureSize;
    }

    function clipCircle(context: CanvasRenderingContext2D, cell: number, size: number): {center: number; radius: number} {
        const origin = cellOrigin(cell);
        const center = size / 2;
        const radius = center - Math.max(1, Math.round(size / 32));
        context.save();
        context.beginPath();
        context.arc(origin.x + center, origin.y + center, radius, 0, Math.PI * 2);
        context.closePath();
        context.clip();
        return {center, radius};
    }

    function strokeRing(context: CanvasRenderingContext2D, cell: number, size: number): void {
        const origin = cellOrigin(cell);
        const center = size / 2;
        const radius = center - Math.max(1, Math.round(size / 32));
        context.beginPath();
        context.arc(origin.x + center, origin.y + center, radius, 0, Math.PI * 2);
        context.strokeStyle = COLORS.ring;
        context.lineWidth = Math.max(1, size / 40);
        context.stroke();
    }

    function paintLetter(context: CanvasRenderingContext2D, cell: number, size: number, name: string): void {
        const origin = cellOrigin(cell);
        const {center, radius} = clipCircle(context, cell, size);
        context.fillStyle = COLORS.letterBackground;
        context.fillRect(origin.x, origin.y, size, size);
        context.fillStyle = COLORS.letter;
        context.font = `500 ${Math.round(size * 0.44)}px system-ui, -apple-system, 'Segoe UI', sans-serif`;
        context.textAlign = "center";
        context.textBaseline = "middle";
        context.fillText((name.trim().slice(0, 1) || "?").toUpperCase(), origin.x + center, origin.y + center + 1);
        context.restore();
        strokeRing(context, cell, size);
    }

    function paintImage(context: CanvasRenderingContext2D, cell: number, size: number, image: CanvasImageSource): void {
        const origin = cellOrigin(cell);
        clipCircle(context, cell, size);
        context.clearRect(origin.x, origin.y, size, size);
        context.drawImage(image, origin.x, origin.y, size, size);
        context.restore();
        strokeRing(context, cell, size);
    }

    function paintPlaceholder(context: CanvasRenderingContext2D, cell: number, size: number): void {
        const origin = cellOrigin(cell);
        const {center, radius} = clipCircle(context, cell, size);
        context.clearRect(origin.x, origin.y, size, size);
        context.fillStyle = COLORS.letterBackground;
        context.fillRect(origin.x, origin.y, size, size);
        // Нейтральный круг в круге — одинаковый для всех, у кого нет картинки.
        context.beginPath();
        context.arc(origin.x + center, origin.y + center, radius * 0.42, 0, Math.PI * 2);
        context.fillStyle = COLORS.ring;
        context.globalAlpha = 0.5;
        context.fill();
        context.globalAlpha = 1;
        context.restore();
        strokeRing(context, cell, size);
    }

    // ---------------------------------------------------------------- уборка

    function disposeObjects(): void {
        if (points) {
            scene.remove(points);
            pointsGeom?.dispose();
            pointsMat?.dispose();
            points = null;
            pointsGeom = null;
            pointsMat = null;
        }
        if (lines) {
            scene.remove(lines);
            linesGeom?.dispose();
            linesMat?.dispose();
            lines = null;
            linesGeom = null;
            linesMat = null;
        }
        if (atlas) {
            atlas.dispose();
            atlas = null;
            uniforms.uAtlas.value = null;
        }
    }

    function destroy(): void {
        if (destroyed) return;
        destroyed = true;
        pause();
        resizeObserver.disconnect();
        visibility.disconnect();
        document.removeEventListener("visibilitychange", onDocumentVisibility);
        canvas.removeEventListener("pointerdown", onPointerDown);
        canvas.removeEventListener("pointermove", onPointerMove);
        canvas.removeEventListener("pointerup", onPointerUp);
        canvas.removeEventListener("pointerleave", onPointerLeave);
        canvas.removeEventListener("wheel", onWheel);

        sim.stop();
        controls.dispose();
        disposeObjects();
        renderer.dispose();
        tooltip.remove();
        canvas.remove();
    }
}

/**
 * Точки рисуются одним шейдером: gl_PointCoord задаёт координату внутри спрайта,
 * а `aUv` — левый верхний угол ячейки в атласе. Поэтому все аватарки — один draw call,
 * и они всегда развёрнуты к камере (у Points другой ориентации не бывает).
 */
const POINTS_VERTEX = /* glsl */ `
uniform float uPixels;
attribute vec2 aUv;
attribute float aSize;
attribute float aAlpha;
varying vec2 vOrigin;
varying float vAlpha;

void main() {
    vec4 view = modelViewMatrix * vec4(position, 1.0);
    gl_Position = projectionMatrix * view;
    gl_PointSize = aSize * uPixels / max(0.001, -view.z);
    vOrigin = aUv;
    vAlpha = aAlpha;
}
`;

// gl_PointCoord есть только во фрагментном шейдере: угол ячейки атласа передаём из
// вершины, а координату внутри спрайта берём здесь.
const POINTS_FRAGMENT = /* glsl */ `
uniform sampler2D uAtlas;
uniform float uCell;
varying vec2 vOrigin;
varying float vAlpha;

void main() {
    // Без discard: фон непрозрачный, поэтому прозрачные пиксели и так не видно,
    // а ветвление в программном растеризаторе стоит дороже обычного блендинга.
    vec4 color = texture2D(uAtlas, vOrigin + gl_PointCoord * uCell);
    gl_FragColor = vec4(color.rgb, color.a * vAlpha);
}
`;


/** Позиция старта: точка на сфере — так раскладка не начинается из вырожденного центра. */
function startPosition(index: number): {x: number; y: number; z: number} {
    const golden = Math.PI * (3 - Math.sqrt(5));
    const y = 1 - (index / Math.max(1, 120)) * 2;
    const radius = Math.sqrt(Math.max(0, 1 - y * y));
    const theta = golden * index;
    const spread = 140;
    return {
        x: Math.cos(theta) * radius * spread,
        y: y * spread,
        z: Math.sin(theta) * radius * spread,
    };
}

function linkColorOf(weight: number): string {
    if (weight >= 3) return COLORS.linkStrong;
    return weight === 2 ? COLORS.linkMid : COLORS.linkWeak;
}

function buildAdjacency(data: SceneData): Map<string, Neighbor[]> {
    const names = new Map<string, string>(data.nodes.map((node) => [node.id, node.name]));
    const adjacency = new Map<string, Neighbor[]>(data.nodes.map((node) => [node.id, []]));

    for (const link of data.links) {
        const sourceName = names.get(link.source);
        const targetName = names.get(link.target);
        if (sourceName === undefined || targetName === undefined) continue;
        adjacency.get(link.source)?.push({id: link.target, name: targetName, weight: link.weight});
        adjacency.get(link.target)?.push({id: link.source, name: sourceName, weight: link.weight});
    }

    return adjacency;
}
