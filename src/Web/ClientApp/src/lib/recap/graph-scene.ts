import {forceCenter, forceCollide, forceLink, forceManyBody, forceSimulation} from "d3-force-3d";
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
 * Сцена 3D-графа клуба: люди — кружки с аватарками из общего атласа, рёбра — общие песни.
 *
 * Модуль грузится только по требованию (dynamic import из компонента): three и
 * d3-force-3d не попадают в начальный JS маршрута и не грузятся на сервере.
 *
 * Порядок слоёв и глубина. В three прозрачные объекты рисуются отдельным проходом после
 * непрозрачных, поэтому линии с `transparent: true` ложились ПОВЕРХ кружков, игнорируя
 * глубину, — связь прошивала лица. Теперь у линий включён depth-тест: кружок пишет
 * глубину и закрывает связь, проходящую за ним. Кольцо выбора — третий объект, его
 * вершины сдвинуты на пару единиц к камере, чтобы кольцо не спорило за глубину с
 * собственной аватаркой, но всё ещё пряталось за кружками, которые ближе.
 *
 * Почему не спрайт на человека. Программный растеризатор (SwiftShader, любой браузер
 * без GPU) упирается не в заливку пикселей, а в подготовку каждого объекта: спрайт и
 * каждая линия — отдельный draw call и отдельный обход. Замеры на 4x CPU-троттлинге:
 * 80 узлов и 83 draw call — 24 fps, 40 узлов и 43 draw call — 39 fps при почти той же
 * площади канваса. Поэтому вся сцена сводится к трём объектам: `THREE.Points` (все люди,
 * атлас аватарок в одной текстуре), `THREE.LineSegments` (все связи, цвет по весу через
 * vertex colors) и `THREE.Points` на два кольца (выбранный и под курсором).
 *
 * Раскладку считает d3-force-3d — тот же движок, что был внутри 3d-force-graph, но
 * без прослойки: тик вызываем сами в своём кадре, поэтому цикл рендера полностью под
 * контролем (пауза вне вьюпорта, остановка после оборота камеры).
 *
 * Прочее:
 * - DPR ровно 1: точки и линии мягкие, а пикселей вчетверо меньше;
 * - точки пишут глубину (alpha-тест вместо блендинга), поэтому ближний человек
 *   закрывает дальнего — порядок вершин в буфере на картинку не влияет;
 * - дальние кружки и связи гаснут к фону (свой туманный фактор от глубины), поэтому
 *   облако читается как объём, а не как плоская каша;
 * - постоянного rAF-цикла нет: камера обходит граф 4.5 с после раскладки, дальше кадры
 *   рисуются только на взаимодействие и через 900 мс замирают;
 * - один замер fps после старта, при нехватке — уровень упрощения (см. `quality.ts`);
 * - рендер останавливается, когда секция вне вьюпорта или вкладка скрыта.
 */

export type SceneNode = GraphNode;
export type SceneLink = GraphLink;
export type SceneData = GraphData;

export type SceneNeighbor = { id: string; name: string; weight: number };
export type SceneSelection = { id: string; name: string; songs: number; neighbors: SceneNeighbor[] };

export type SceneOptions = {
    /** prefers-reduced-motion: без авто-оборота камеры, без анимации раскладки и фокуса. */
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
    /** Выбрать человека по id (null — снять выбор); камера мягко переезжает на него. */
    select: (id: string | null) => void;
    /** Метрики раскладки и кадра — для харнесса и замеров, на вид не влияют. */
    stats: () => SceneStats;
};

export type SceneStats = {
    /** Минимальный зазор между краями кружков на экране в пикселях; < 0 — перекрытие. */
    minScreenGap: number;
    nodes: number;
    links: number;
    /** Радиус облака от центра. */
    radius: number;
    /** Минимальный зазор между центрами кружков в мировых единицах. */
    minGap: number;
    /** Дистанция камеры до цели и доля кадра, занятая облаком (1 — впритык). */
    distance: number;
    extent: { x: number; y: number };
    drawCalls: number;
};

const DEFAULT_DPR = 1;
const IDLE_RENDER_MS = 900;
const ORBIT_MS = 4500;
const PROBE_MS = 1800;
const PROBE_PAUSE_MS = 1200;
const AUTO_ORBIT_SPEED = 0.4;
/**
 * Потолок тиков раскладки: страховка от бесконечного «дрожания» на плотных графах.
 * Тиков нужно много: слабое притяжение и медленное остывание (см. alphaDecay) дают
 * раскладку, где люди стоят реже, но садятся они дольше.
 */
const MAX_TICKS = 900;
/** Тиков за кадр: медленное остывание при этом не удлиняет анимацию раскладки. */
const TICKS_PER_FRAME = 4;
/**
 * При reduced motion анимация не нужна, но и один синхронный `tick(900)` нельзя:
 * это long task на секунды. Считаем крупными порциями, между кадрами приложение живёт.
 */
const TICKS_PER_FRAME_REDUCED = 60;
/**
 * Размер кружка задаётся в экранных пикселях, а не в мировых единицах: тогда он
 * одинаков на любом канвасе, а стоимость кадра ограничена сверху (N × px²) — в
 * программном растеризаторе именно площадь спрайтов съедает бюджет кадра.
 */
const NODE_BASE_PX = 14;
const NODE_PX_PER_SONG = 0.8;
/**
 * Дальше размер не растёт: в программном растеризаторе стоимость спрайта — это его
 * площадь, а крупный кружок ещё и съедает зазор до соседей — на 80 людях полотно
 * превращается в кашу.
 */
const NODE_MAX_SONGS = 12;
const NODE_MAX_PX = NODE_BASE_PX + NODE_MAX_SONGS * NODE_PX_PER_SONG;
/** Порог попадания курсора: точка стала мельче, но палец остаётся той же ширины. */
const PICK_MIN_PX = 11;
/**
 * Доля длины ребра, которую срезаем у каждого конца: связь начинается не в центре
 * кружка, а у его края — так заливка ребра не лезет под аватарку и не мерцает
 * с ней за глубину.
 */
const LINK_TRIM = 0.14;
/**
 * Раскладка: длинное ребро и слабое притяжение при заметном расталкивании. При 78 людях
 * и 500 связях это единственный способ получить зазоры между кружками — иначе
 * притяжение стягивает всех в плотный клубок в центре кадра.
 */
const LINK_BASE_DISTANCE = 58;
const LINK_WEIGHT_DISTANCE = 120;
const LINK_STRENGTH = 0.16;
const CHARGE_STRENGTH = -230;
const CHARGE_DISTANCE_MAX = 1800;
/**
 * Отталкивание вплотную: без него в плотном графе остаются пары, севшие друг на друга
 * (связь стягивает сильнее, чем расталкивает заряд), и на экране это читается как
 * «кружки налипли». Радиус в мировых единицах — примерно 2,5 диаметра аватарки.
 */
const COLLIDE_RADIUS = 52;
/**
 * Мягкая сфера вокруг центра. Без неё одинокий человек с одной песней уезжает далеко
 * от остальных, камера вписывает кадр по нему и весь клуб сжимается в мелкое пятно
 * в углу. Слабая сила держит облако компактным, не мешая раскладке.
 *
 * Сфера вытянута по ширине полотна (см. `containForce`): кадр в секции рекапа широкий
 * и низкий, а шар в нём занимает треть ширины и оставляет пустые поля. Эллипсоид,
 * повторяющий пропорции кадра, отдаёт людям всю площадь.
 */
const CONTAIN_BASE = 96;
const CONTAIN_PER_NODE = 9;
const CONTAIN_STRENGTH = 0.06;
const CONTAIN_MIN_ASPECT = 1.2;
const CONTAIN_MAX_ASPECT = 2.1;
/** Медленное остывание: раскладке нужно больше тиков, зато она садится ровнее. */
const ALPHA_DECAY = 0.012;
const ALPHA_MIN = 0.0005;
/** Радиус стартовой сферы: раскладка начинается не из вырожденного центра. */
const START_SPREAD = 260;
const CLICK_SLOP_PX = 8;
const CLICK_MAX_MS = 500;
/** Кольцо выбора: зазор от края аватарки и толщина штриха в экранных пикселях. */
const RING_GAP_PX = 2;
const RING_STROKE_PX = 2.5;
const RING_PAD_PX = 2;
/** Мягкий переезд камеры на выбранного: длительность и доля дистанции. */
const FOCUS_MS = 620;
const FOCUS_ZOOM = 0.86;

/** Сетка атласа: 12×12 ячеек хватает на 120 человек и одну ячейку-заглушку. */
const ATLAS_GRID = 12;

// «Black steel»: графит, сталь и один акцент — светлый металл. Никакого неона.
/**
 * Прозрачность связи по весу. Связи «одна общая песня» в обзоре не рисуем совсем:
 * их больше половины (266 из 504), и именно они превращают центр в паутину. Они
 * появляются, когда человек выбран, — тогда видно всю его сетку, включая слабые.
 */
function linkAlphaOf(weight: number): number {
    if (weight >= 4) return 0.85;
    if (weight >= 3) return 0.68;
    if (weight >= 2) return 0.5;
    return 0;
}

const COLORS = {
    background: "#0d0f10",
    letter: "#e8e9ea",
    letterBackground: "#1b1e21",
    ring: "#8b9198",
    ringActive: "#e8e9ea",
    ringHover: "#aab1b8",
    linkWeak: "#343a3f",
    linkMid: "#51585f",
    linkStrong: "#868d94",
    linkActive: "#dfe2e5",
};

/** Стиль узла в выборе: яркость, доля ч/б и «не гасить глубиной». */
type NodeStyle = { brightness: number; gray: number; flat: number };

/** Цвет константы как сырые sRGB-доли (0..1).
 *
 *  В three r155+ `new THREE.Color(hex)` переводит sRGB в линейное пространство,
 *  а `ShaderMaterial` пишет результат в буфер как есть — константа получалась темнее
 *  на гамму (обводка `#8b9198` рисовалась как ≈`#42474c`, темнее штатного обода аватарки).
 *  Атлас аватарок при этом идёт сырыми байтами, поэтому берём те же байты и здесь.
 */
function rgbOf(hex: string): [number, number, number] {
    const value = Number.parseInt(hex.replace("#", ""), 16);
    return [((value >> 16) & 255) / 255, ((value >> 8) & 255) / 255, (value & 255) / 255];
}

const STYLE_NORMAL: NodeStyle = {brightness: 1, gray: 0, flat: 0};
const STYLE_NEIGHBOR: NodeStyle = {brightness: 1, gray: 0, flat: 1};
const STYLE_SELECTED: NodeStyle = {brightness: 1, gray: 0, flat: 1};
/** Невыбранные — обесцвеченные и притушенные: цвет остаётся только у связей выбранного. */
const STYLE_DIMMED: NodeStyle = {brightness: 0.5, gray: 1, flat: 0};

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
    /** id → индекс в текущей (уже отфильтрованной планом) раскладке. */
    let indexById = new Map<string, number>(current.nodes.map((node, index) => [node.id, index]));

    // Размер полотна кэшируем: `clientWidth` в кадре и в pointermove — это чтение layout,
    // а меняется он только в ResizeObserver.
    let boxWidth = 1;
    let boxHeight = 1;
    const measureBox = () => {
        boxWidth = Math.max(1, host.clientWidth);
        boxHeight = Math.max(1, host.clientHeight);
    };
    const width = () => boxWidth;
    const height = () => boxHeight;

    const renderer = new THREE.WebGLRenderer({
        antialias: false,
        alpha: false,
        stencil: false,
        // Буфер глубины обязателен: ближний человек должен закрывать дальнего
        // (см. pointsMat) — без depth-теста порядок решает порядок отрисовки.
        depth: true,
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
    controls.enableDamping = true;
    controls.dampingFactor = 0.12;
    controls.enablePan = false;
    controls.rotateSpeed = 0.75;
    controls.zoomSpeed = 0.8;
    controls.autoRotateSpeed = AUTO_ORBIT_SPEED;
    controls.minDistance = 80;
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
        "transform:translate(-50%,-155%)",
        "z-index:2",
    ].join(";");
    host.appendChild(tooltip);

    // Подпись выбранного человека: держит имя у кружка, пока выбор не снят. Без неё
    // в клубке непонятно, кто именно из ярких кружков — выбранный.
    const label = document.createElement("div");
    label.style.cssText = [
        "position:absolute",
        "pointer-events:none",
        "display:none",
        "padding:0.15rem 0.45rem",
        "border-radius:999px",
        "border:1px solid rgba(232,233,234,0.28)",
        "background:rgba(13,15,16,0.88)",
        "color:#e8e9ea",
        "font-size:0.72rem",
        "line-height:1.3",
        "white-space:nowrap",
        "transform:translate(-50%,-50%)",
        "z-index:2",
    ].join(";");
    host.appendChild(label);

    // --- сцена: точки, линии, кольца, симуляция ---

    let points: THREE.Points | null = null;
    let pointsGeom: THREE.BufferGeometry | null = null;
    let pointsMat: THREE.ShaderMaterial | null = null;
    let lines: THREE.LineSegments | null = null;
    let linesGeom: THREE.BufferGeometry | null = null;
    let linesMat: THREE.ShaderMaterial | null = null;
    let rings: THREE.Points | null = null;
    let ringsGeom: THREE.BufferGeometry | null = null;
    let ringsMat: THREE.ShaderMaterial | null = null;
    let atlas: THREE.CanvasTexture | null = null;

    let simNodes: SimNode[] = [];
    let simLinks: SimLink[] = [];
    // Стартовая симуляция сразу остановлена: у d3-force-3d конструктор заводит таймер,
    // а раскладку мы считаем сами, в своём кадре.
    let sim = forceSimulation<SimNode>([], 3).stop();
    /** Размеры кружков в экранных пикселях (CSS). Шейдер умножает их на DPR и на поправку глубины. */
    let sizesPx: Float32Array = new Float32Array(0);
    let baseColors: Float32Array = new Float32Array(0);
    /** Базовая непрозрачность связи по весу: её же множит выбор. */
    let baseAlphas: Float32Array = new Float32Array(0);
    /** Радиус кольца в пикселях-множителях к размеру кружка: зазор + штрих + запас. */
    let ringScale: Float32Array = new Float32Array(0);

    let highlight = new Set<string>();
    let selectedId: string | null = null;
    let highlightedLinks = new Uint8Array(0);
    /** Индекс узла под курсором и индекс выбранного — слоты кольца. */
    let hovered = -1;
    let selectedIndex = -1;

    const uniforms = {
        uAtlas: {value: null as THREE.Texture | null},
        uCell: {value: 1 / ATLAS_GRID},
        /** Сколько пикселей буфера приходится на CSS-пиксель (DPR рендерера). */
        uPointScale: {value: 1},
        uFogNear: {value: 0},
        uFogFar: {value: 1000},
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
    /** Обход был прерван (секция ушла из вьюпорта) и его надо продолжить. */
    let orbitPaused = false;
    /** Идёт ли уже цикл замера fps: второй поверх первого уводил уровень на шаг вниз дважды. */
    let adapting = false;
    let orbitActive = false;
    let orbitEnd = 0;
    let idleUntil = 0;
    let userTookOver = false;
    let inViewport = true;
    /** Draw call последнего кадра — для метрик харнесса. */
    let lastDrawCalls = 0;
    let downX = 0;
    let downY = 0;
    let downAt = 0;

    /**
     * Дистанция фокуса: вписываем в кадр выбранного и его соседей, а не весь клуб.
     * У человека с десятком связей видна вся его компания, у одиночки камера подъезжает
     * ближе; остальные остаются за кадром притушенными. Камеру после замера возвращаем
     * как была — переезд считает `focusAnim` от исходной позы.
     */
    function focusDistance(target: THREE.Vector3, members: number[]): number {
        const direction = camera.position.clone().sub(controls.target).normalize();
        const savedPosition = camera.position.clone();
        const savedQuaternion = camera.quaternion.clone();
        const savedTarget = controls.target.clone();
        let distance = Math.min(fitDistance, Math.max(controls.minDistance * 2, fitDistance * FOCUS_ZOOM));
        const frame = 1 - (NODE_MAX_PX * 1.5) / Math.max(80, Math.min(width(), height()));

        for (let pass = 0; pass < 6; pass++) {
            camera.position.copy(target).addScaledVector(direction, distance);
            camera.lookAt(target);
            camera.updateMatrixWorld(true);
            const extent = projectedExtent(members);
            const reach = Math.max(extent.x, extent.y);
            if (!(reach > 0.05)) break;
            const next = Math.min(fitDistance, Math.max(controls.minDistance * 2, distance * (reach / frame)));
            if (Math.abs(next - distance) < distance * 0.04) {
                distance = next;
                break;
            }
            distance = next;
        }

        camera.position.copy(savedPosition);
        camera.quaternion.copy(savedQuaternion);
        camera.updateMatrixWorld(true);
        controls.target.copy(savedTarget);
        return distance;
    }

    /** Переезд камеры на выбранного: откуда, куда и когда начали. */
    let focusAnim: { from: THREE.Vector3; to: THREE.Vector3; fromDistance: number; toDistance: number; started: number } | null =
        null;
    /** Дистанция вписывания: к ней возвращаемся, когда выбор снят. */
    let fitDistance = 600;

    measureBox();

    const resizeObserver = new ResizeObserver(() => {
        if (destroyed) return;
        measureBox();
        renderer.setSize(width(), height(), false);
        camera.aspect = width() / height();
        camera.updateProjectionMatrix();
        updatePointScale();
        updateFog();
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
        // Проезд мышью над полотном камеру не отбирает: иначе вступительный обход
        // умирает от случайного движения курсора.
        holdRender();
        updateHover(event.clientX, event.clientY);
    };

    const onPointerUp = (event: PointerEvent) => {
        if (destroyed) return;
        const moved = Math.hypot(event.clientX - downX, event.clientY - downY);
        const elapsed = performance.now() - downAt;
        if (moved > CLICK_SLOP_PX || elapsed > CLICK_MAX_MS) return;
        const hit = pick(event.clientX, event.clientY);
        select(hit ? hit.node.id : null, true);
    };

    const onPointerLeave = () => {
        hovered = -1;
        tooltip.style.display = "none";
        canvas.style.cursor = "";
        writeRings();
        holdRender();
    };

    const onWheel = () => {
        if (destroyed) return;
        takeOver();
        // Зум меняет дистанцию — фокус на выбранном больше не совпадает с кадром,
        // но выбор не снимаем: кольцо и подпись остаются на месте.
        focusAnim = null;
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
        select: (id) => select(id, true),
        stats,
    } as Scene;

    // ---------------------------------------------------------------- раскладка

    /** Собирает симуляцию, атлас и все объекты сцены под текущий уровень качества. */
    function buildScene(): void {
        disposeObjects();

        const plan = planFor(level);
        current = applyPlan(plan, data);
        adjacency = buildAdjacency(current);
        nodeById = new Map(current.nodes.map((node) => [node.id, node]));
        indexById = new Map(current.nodes.map((node, index) => [node.id, index]));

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
                ...startPosition(index, plan.maxNodes),
            };
        });

        simLinks = current.links.map((link) => ({
            source: link.source,
            target: link.target,
            weight: link.weight,
        }));

        sizesPx = new Float32Array(simNodes.length);
        ringScale = new Float32Array(simNodes.length);
        const positions = new Float32Array(simNodes.length * 3);
        const uvs = new Float32Array(simNodes.length * 2);
        // Стиль узла: яркость, ч/б, «не гасить глубиной». Меняется только при выборе.
        const styles = new Float32Array(simNodes.length * 3);
        for (let i = 0; i < simNodes.length; i++) {
            const node = simNodes[i];
            sizesPx[i] = NODE_BASE_PX + Math.min(node.songs, NODE_MAX_SONGS) * NODE_PX_PER_SONG;
            const quad = sizesPx[i] + 2 * (RING_GAP_PX + RING_STROKE_PX + RING_PAD_PX);
            ringScale[i] = quad / sizesPx[i];
            positions[i * 3] = node.x ?? 0;
            positions[i * 3 + 1] = node.y ?? 0;
            positions[i * 3 + 2] = node.z ?? 0;
            uvs[i * 2] = node.u;
            uvs[i * 2 + 1] = node.v;
            styles[i * 3] = STYLE_NORMAL.brightness;
            styles[i * 3 + 1] = STYLE_NORMAL.gray;
            styles[i * 3 + 2] = STYLE_NORMAL.flat;
        }

        pointsGeom = new THREE.BufferGeometry();
        pointsGeom.setAttribute("position", new THREE.BufferAttribute(positions, 3));
        pointsGeom.setAttribute("aUv", new THREE.BufferAttribute(uvs, 2));
        pointsGeom.setAttribute("aSize", new THREE.BufferAttribute(sizesPx.slice(), 1));
        pointsGeom.setAttribute("aStyle", new THREE.BufferAttribute(styles, 3));

        pointsMat = new THREE.ShaderMaterial({
            uniforms,
            vertexShader: POINTS_VERTEX,
            fragmentShader: POINTS_FRAGMENT,
            // Непрозрачный материал с alpha-тестом в шейдере (см. POINTS_FRAGMENT):
            // точки пишут глубину, и ближний человек закрывает дальнего независимо от
            // порядка вершин. `transparent: true` вернул бы прежний баг: прозрачный проход
            // рисуется после непрозрачного, и связи оказались бы поверх лиц.
            transparent: false,
            depthTest: true,
            depthWrite: true,
        });

        points = new THREE.Points(pointsGeom, pointsMat);
        points.frustumCulled = false;
        // renderOrder на непрозрачный проход не влияет: порядок «связи под кружками»
        // держится на depth-буфере, а не на номере отрисовки.
        scene.add(points);

        buildRings();

        if (simLinks.length > 0) {
            const count = simLinks.length;
            baseColors = new Float32Array(count * 6);
            baseAlphas = new Float32Array(count * 2);
            const colors = new Float32Array(count * 6);
            const alphas = new Float32Array(count * 2);
            for (let i = 0; i < count; i++) {
                const [colorR, colorG, colorB] = rgbOf(linkColorOf(simLinks[i].weight));
                const alpha = linkAlphaOf(simLinks[i].weight);
                for (let end = 0; end < 2; end++) {
                    const at = i * 6 + end * 3;
                    baseColors[at] = colorR;
                    baseColors[at + 1] = colorG;
                    baseColors[at + 2] = colorB;
                    colors[at] = colorR;
                    colors[at + 1] = colorG;
                    colors[at + 2] = colorB;
                    baseAlphas[i * 2 + end] = alpha;
                    alphas[i * 2 + end] = alpha;
                }
            }

            linesGeom = new THREE.BufferGeometry();
            linesGeom.setAttribute("position", new THREE.BufferAttribute(new Float32Array(count * 6), 3));
            linesGeom.setAttribute("color", new THREE.BufferAttribute(colors, 3));
            linesGeom.setAttribute("aAlpha", new THREE.BufferAttribute(alphas, 1));

            linesMat = new THREE.ShaderMaterial({
                uniforms,
                vertexShader: LINES_VERTEX,
                fragmentShader: LINES_FRAGMENT,
                transparent: true,
                // depth-тест включён: связь, ушедшая за кружок, за ним и остаётся.
                depthTest: true,
                depthWrite: false,
            });

            lines = new THREE.LineSegments(linesGeom, linesMat);
            lines.frustumCulled = false;
            lines.renderOrder = 1;
            scene.add(lines);
        } else {
            baseColors = new Float32Array(0);
            baseAlphas = new Float32Array(0);
        }

        highlightedLinks = new Uint8Array(simLinks.length);
        highlight = new Set();
        selectedIndex = -1;
        hovered = -1;
        tooltip.style.display = "none";
        label.style.display = "none";

        updatePointScale();
        updateFog();

        // Выбор переживает пересборку. Восстанавливаем его после init симуляции
        // (см. startLayout): до этого `link.source` — строка, и подсветка связей
        // получалась пустой.
        if (selectedId === null || !nodeById.has(selectedId)) selectedId = null;
    }

    /** Кольца выбора и наведения: два квада, которые всегда висят поверх своей аватарки. */
    function buildRings(): void {
        ringsGeom = new THREE.BufferGeometry();
        ringsGeom.setAttribute("position", new THREE.BufferAttribute(new Float32Array(6), 3));
        ringsGeom.setAttribute("aSize", new THREE.BufferAttribute(new Float32Array(2), 1));
        ringsGeom.setAttribute("aRing", new THREE.BufferAttribute(new Float32Array(4), 2));
        ringsGeom.setAttribute("aColor", new THREE.BufferAttribute(new Float32Array(6), 3));
        ringsGeom.setAttribute("aAlpha", new THREE.BufferAttribute(new Float32Array(2), 1));

        ringsMat = new THREE.ShaderMaterial({
            uniforms,
            vertexShader: RINGS_VERTEX,
            fragmentShader: RINGS_FRAGMENT,
            transparent: true,
            // Кольцо прячется за кружками, которые ближе к камере, но не спорит за
            // глубину со своей аватаркой: вершины сдвинуты к камере в шейдере.
            depthTest: true,
            depthWrite: false,
        });

        rings = new THREE.Points(ringsGeom, ringsMat);
        rings.frustumCulled = false;
        rings.renderOrder = 3;
        scene.add(rings);
    }

    /**
     * Сила удержания в эллипсоиде: за его границей тянет к центру, внутри — не трогает.
     * Полуоси берутся из пропорций полотна, поэтому широкий кадр заполняется по ширине,
     * а не оставляет поля по краям.
     */
    function containForce(radius: number): (alpha: number) => void {
        const aspect = Math.min(
            CONTAIN_MAX_ASPECT,
            Math.max(CONTAIN_MIN_ASPECT, width() / height()),
        );
        const radiusX = radius * aspect;
        const radiusY = radius;
        const radiusZ = radius * aspect * 0.85;

        return (alpha: number) => {
            for (const node of simNodes) {
                const nx = (node.x ?? 0) / radiusX;
                const ny = (node.y ?? 0) / radiusY;
                const nz = (node.z ?? 0) / radiusZ;
                const norm = Math.hypot(nx, ny, nz);
                if (norm <= 1) continue;
                // Тянем строго внутрь: чем дальше за границу, тем сильнее, но не жёстко.
                const pull = (norm - 1) * CONTAIN_STRENGTH * alpha;
                node.vx = (node.vx ?? 0) - nx * pull * radiusX;
                node.vy = (node.vy ?? 0) - ny * pull * radiusY;
                node.vz = (node.vz ?? 0) - nz * pull * radiusZ;
            }
        };
    }

    /** Симуляция создаётся заново на каждую раскладку: у d3 нет дешёвого «сброса». */
    function createSimulation(): void {
        sim.stop();
        const count = Math.max(1, simNodes.length);
        sim = forceSimulation<SimNode>(simNodes, 3)
            .force(
                "link",
                // Связь тянет слабо, ребро длинное: у плотного графа сильное притяжение
                // стягивает всех в центр — людей не разобрать.
                forceLink<SimNode, SimLink>(simLinks)
                    .id((node) => node.id)
                    .distance((link) => LINK_BASE_DISTANCE + LINK_WEIGHT_DISTANCE / Math.max(1, link.weight))
                    .strength(LINK_STRENGTH),
            )
            .force("charge", forceManyBody<SimNode>().strength(CHARGE_STRENGTH).distanceMax(CHARGE_DISTANCE_MAX))
            .force("collide", forceCollide<SimNode>(COLLIDE_RADIUS).iterations(2).strength(0.9))
            .force("center", forceCenter<SimNode>(0, 0, 0))
            // Слабое притяжение к эллипсоиду: одиночки не улетают от облака и не
            // растягивают кадр, а само облако принимает пропорции полотна.
            .force("contain", containForce(CONTAIN_BASE + CONTAIN_PER_NODE * Math.sqrt(count)))
            .stop();
        sim.alpha(1).alphaDecay(ALPHA_DECAY).alphaMin(ALPHA_MIN);
        ticks = 0;
    }

    function startLayout(): void {
        createSimulation();
        // Подсветку связей восстанавливаем только после init симуляции: до неё
        // `link.source` — строка id, и связи выбранного не подсвечивались.
        if (selectedId !== null) select(selectedId, false);

        // Даже при reduced motion считаем раскладку порциями по кадрам: синхронный
        // `tick(900)` — это long task на 1-1.5с (на телефоне втрое больше), страница
        // всё это время не отвечает.
        simulating = true;
        writePositions();
        schedule();
    }

    function onSettled(): void {
        if (destroyed) return;
        shapeToFrame();
        fitCamera();
        // Раскладка живёт в 3D, а читаемость — в проекции: два человека на разной
        // глубине могут лечь друг на друга на экране. Разводим их уже в кадре.
        if (relaxOverlaps(8)) fitCamera();

        // Выбор, сделанный пока шла раскладка, доезжает до камеры только сейчас.
        if (selectedId !== null) select(selectedId, true);

        if (selectedId === null && autoOrbitAllowed && !userTookOver) startOrbit();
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
        // Второй замер поверх первого (settle после rebuild) уводил уровень на шаг
        // вниз дважды за проход и мигал раскладкой.
        if (!adaptive || adapting) return;
        adapting = true;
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
        adapting = false;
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
            // Несколько тиков за кадр: медленное остывание (ALPHA_DECAY) требует сотен
            // тиков, но анимация раскладки не должна растягиваться на десять секунд.
            let settled = false;
            const perFrame = options.reducedMotion ? TICKS_PER_FRAME_REDUCED : TICKS_PER_FRAME;
            for (let step = 0; step < perFrame && !settled; step++) {
                sim.tick();
                ticks++;
                settled = ticks >= MAX_TICKS || sim.alpha() <= sim.alphaMin();
            }
            writePositions();
            if (settled) {
                simulating = false;
                onSettled();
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

        // Плавный переезд камеры на выбранного (и обратно на центр при снятии выбора).
        if (focusAnim) {
            const t = Math.min(1, (now - focusAnim.started) / FOCUS_MS);
            const eased = t < 0.5 ? 4 * t * t * t : 1 - Math.pow(-2 * t + 2, 3) / 2;
            const target = controls.target.clone().lerpVectors(focusAnim.from, focusAnim.to, eased);
            const direction = camera.position.clone().sub(controls.target).normalize();
            const distance = focusAnim.fromDistance + (focusAnim.toDistance - focusAnim.fromDistance) * eased;
            controls.target.copy(target);
            camera.position.copy(target).add(direction.multiplyScalar(distance));
            if (t >= 1) focusAnim = null;
            else keep = true;
        }

        updateFog();
        controls.update();
        updateLabel();
        renderer.render(scene, camera);
        lastDrawCalls = renderer.info.render.calls;

        if (keep || now < idleUntil) schedule();
    }

    /** Короткое окно рендера: пользователь крутит — рисуем; отпустил — пауза. */
    function holdRender(): void {
        if (destroyed || !inViewport || document.hidden) return;
        idleUntil = performance.now() + IDLE_RENDER_MS;
        schedule();
    }

    function pause(): void {
        // Оборот не «гасим» насмерть: если секция вернулась, обход продолжается.
        orbitPaused = orbitActive;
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
        if (orbitPaused && !simulating && !userTookOver) {
            orbitPaused = false;
            startOrbit();
            return;
        }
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

        writeRings();
    }

    /** Кольца следуют за своими узлами: два слота, неиспользованный выключен нулевым размером. */
    function writeRings(): void {
        if (!ringsGeom) return;
        const slots: Array<{ index: number; color: string; alpha: number }> = [];
        if (selectedIndex >= 0 && selectedIndex < simNodes.length) {
            slots.push({index: selectedIndex, color: COLORS.ringActive, alpha: 1});
        }
        if (hovered >= 0 && hovered !== selectedIndex && hovered < simNodes.length) {
            slots.push({index: hovered, color: COLORS.ringHover, alpha: 0.9});
        }

        const positions = ringsGeom.getAttribute("position") as THREE.BufferAttribute;
        const sizesAttr = ringsGeom.getAttribute("aSize") as THREE.BufferAttribute;
        const ringAttr = ringsGeom.getAttribute("aRing") as THREE.BufferAttribute;
        const colorAttr = ringsGeom.getAttribute("aColor") as THREE.BufferAttribute;
        const alphaAttr = ringsGeom.getAttribute("aAlpha") as THREE.BufferAttribute;
        const positionArray = positions.array as Float32Array;
        const sizeArray = sizesAttr.array as Float32Array;
        const ringArray = ringAttr.array as Float32Array;
        const colorArray = colorAttr.array as Float32Array;
        const alphaArray = alphaAttr.array as Float32Array;

        for (let slot = 0; slot < 2; slot++) {
            const entry = slots[slot];
            if (!entry) {
                sizeArray[slot] = 0;
                alphaArray[slot] = 0;
                positionArray[slot * 3] = 0;
                positionArray[slot * 3 + 1] = 0;
                positionArray[slot * 3 + 2] = 0;
                continue;
            }

            const node = simNodes[entry.index];
            positionArray[slot * 3] = node.x ?? 0;
            positionArray[slot * 3 + 1] = node.y ?? 0;
            positionArray[slot * 3 + 2] = node.z ?? 0;
            sizeArray[slot] = sizesPx[entry.index] * ringScale[entry.index];

            // В квадре кольца: внутренняя граница — край кружка плюс зазор, внешняя — штрих.
            const avatarPx = sizesPx[entry.index];
            const quadPx = avatarPx * ringScale[entry.index];
            const innerPx = avatarPx / 2 + RING_GAP_PX;
            const outerPx = Math.min(innerPx + RING_STROKE_PX, quadPx / 2 - RING_PAD_PX);
            ringArray[slot * 2] = (innerPx / quadPx) * 2;
            ringArray[slot * 2 + 1] = (outerPx / quadPx) * 2;

            const [colorR, colorG, colorB] = rgbOf(entry.color);
            colorArray[slot * 3] = colorR;
            colorArray[slot * 3 + 1] = colorG;
            colorArray[slot * 3 + 2] = colorB;
            alphaArray[slot] = entry.alpha;
        }

        positions.needsUpdate = true;
        sizesAttr.needsUpdate = true;
        ringAttr.needsUpdate = true;
        colorAttr.needsUpdate = true;
        alphaAttr.needsUpdate = true;
    }

    /**
     * Подтягивает облако под пропорции полотна: секция рекапа широкая и низкая, а
     * force-раскладка даёт примерно шарообразный клубок — в кадре 960×420 он занимает
     * треть ширины и оставляет пустые поля. Растягиваем координату X (кружки — билборды,
     * их форма не меняется, меняются только расстояния), ограничивая растяжение, чтобы
     * связи не превратились в длинные провода.
     */
    function shapeToFrame(): void {
        if (simNodes.length < 3) return;
        const target = Math.min(2.4, Math.max(1, (width() / height()) * 0.82));
        // Оценка размаха по 95-му процентилю: одиночка на краю не должен задавать масштаб.
        const scale = (pick: (node: SimNode) => number) => {
            const values = simNodes.map((node) => Math.abs(pick(node))).sort((a, b) => a - b);
            return values[Math.floor(values.length * 0.95)] || 1;
        };
        const sx = Math.max(1, scale((node) => node.x ?? 0));
        const sy = Math.max(1, scale((node) => node.y ?? 0));
        const k = Math.min(target / (sx / sy), 2.4);
        if (!(k > 1.02)) return;
        for (const node of simNodes) {
            node.x = (node.x ?? 0) * k;
            node.vx = 0;
        }
        writePositions();
    }

    /**
     * Разводит кружки в проекции: сила отталкивания в d3 работает в мировых
     * координатах, поэтому в кадре всё равно остаются пары, которые лежат друг на
     * друге. Двигаем узлы по X/Y (глубину не трогаем), считая допустимый зазор в
     * пикселях и переводя его в мировые единицы по глубине конкретной пары.
     *
     * Возвращает true, если что-то сдвинулось.
     */
    function relaxOverlaps(passes: number): boolean {
        if (simNodes.length < 2) return false;
        const halfWidth = Math.max(1, width() / 2);
        const halfHeight = Math.max(1, height() / 2);
        const worldPerPx = (depth: number) => (2 * Math.tan((camera.fov * Math.PI) / 360) * depth) / Math.max(1, height());
        const forward = camera.getWorldDirection(new THREE.Vector3());
        const toNode = new THREE.Vector3();
        const point = new THREE.Vector3();
        let touched = false;

        for (let pass = 0; pass < passes; pass++) {
            const screen: Array<{ x: number; y: number; r: number; depth: number }> = [];
            for (let i = 0; i < simNodes.length; i++) {
                const node = simNodes[i];
                const x = node.x ?? 0;
                const y = node.y ?? 0;
                const z = node.z ?? 0;
                point.set(x, y, z).project(camera);
                toNode.set(x, y, z).sub(camera.position);
                screen.push({
                    x: (point.x + 1) * halfWidth,
                    y: (1 - point.y) * halfHeight,
                    r: (sizesPx[i] ?? NODE_BASE_PX) / 2,
                    depth: Math.max(1, toNode.dot(forward)),
                });
            }

            let moved = false;
            for (let i = 0; i < simNodes.length; i++) {
                for (let j = i + 1; j < simNodes.length; j++) {
                    const a = screen[i];
                    const b = screen[j];
                    const dx = b.x - a.x;
                    const dy = b.y - a.y;
                    const distance = Math.hypot(dx, dy);
                    const need = a.r + b.r + 3;
                    if (distance >= need) continue;

                    // Совпавшие центры разводим детерминированно: чётность индексов
                    // решает, в какую сторону, — раскладка не должна «прыгать» от запуска к запуску.
                    const angle = distance > 0.01 ? Math.atan2(dy, dx) : (i + j) % 2 === 0 ? 0 : Math.PI;
                    const pushPx = (need - distance) / 2 + 0.5;
                    const dirX = Math.cos(angle);
                    const dirY = -Math.sin(angle);
                    const nodeA = simNodes[i];
                    const nodeB = simNodes[j];
                    const pushA = pushPx * worldPerPx(a.depth);
                    const pushB = pushPx * worldPerPx(b.depth);
                    nodeA.x = (nodeA.x ?? 0) - dirX * pushA;
                    nodeA.y = (nodeA.y ?? 0) - dirY * pushA;
                    nodeB.x = (nodeB.x ?? 0) + dirX * pushB;
                    nodeB.y = (nodeB.y ?? 0) + dirY * pushB;

                    // Позиции изменились — пересчитываем проекцию для этой пары в
                    // следующем проходе, а не внутри текущего.
                    moved = true;
                }
            }
            if (!moved) break;
            touched = true;
            writePositions();
        }
        return touched;
    }

    /**
     * Вписывает осевшую раскладку в кадр: камера смотрит в центр с небольшим наклоном.
     *
     * Радиуса облака мало: облако в 3D — не шар, и по самому дальнему выносу камера
     * отъезжает так, что основная масса людей висит мелким пятном в центре. Поэтому
     * после оценки по радиусу дистанцию подгоняем по фактической проекции — крайние
     * кружки (с учётом их размера) должны попадать в кадр, но не липнуть к рамке.
     */
    function fitCamera(): void {
        let radius = 1;
        for (const node of simNodes) {
            radius = Math.max(radius, Math.hypot(node.x ?? 0, node.y ?? 0, node.z ?? 0));
        }
        const fov = (camera.fov * Math.PI) / 180;
        let distance = Math.max(1, radius / Math.tan(fov / 2));

        const place = () => {
            camera.position.set(0, distance * 0.16, distance);
            controls.target.set(0, 0, 0);
            controls.update();
            camera.updateMatrixWorld(true);
        };
        place();

        // Запас на самый крупный кружок: крайние точки вписываем чуть внутрь рамки.
        const frame = 1 - (NODE_MAX_PX * 1.5) / Math.max(80, Math.min(width(), height()));
        for (let pass = 0; pass < 8; pass++) {
            const extent = projectedExtent();
            const reach = Math.max(extent.x, extent.y);
            if (!(reach > 0.05)) break;
            const next = Math.max(controls.minDistance, distance * (reach / frame));
            if (Math.abs(next - distance) < distance * 0.02) break;
            distance = next;
            place();
        }

        fitDistance = camera.position.distanceTo(controls.target);
        focusAnim = null;
        updateFog();
    }

    /**
     * Насколько облако выходит за кадр: 1 — самая крайняя точка ровно на краю.
     * Считаем по проекции центров плюс половина экранного размера кружка.
     */
    function projectedExtent(members?: number[]): { x: number; y: number } {
        const halfWidth = Math.max(1, width() / 2);
        const halfHeight = Math.max(1, height() / 2);
        const vector = new THREE.Vector3();
        const count = members ? members.length : simNodes.length;
        let x = 0;
        let y = 0;
        for (let at = 0; at < count; at++) {
            const i = members ? members[at] : at;
            const node = simNodes[i];
            vector.set(node.x ?? 0, node.y ?? 0, node.z ?? 0).project(camera);
            const halfPx = (sizesPx[i] ?? NODE_BASE_PX) / 2;
            x = Math.max(x, Math.abs(vector.x) + halfPx / halfWidth);
            y = Math.max(y, Math.abs(vector.y) + halfPx / halfHeight);
        }
        return {x, y};
    }

    /**
     * Размер кружка задан в CSS-пикселях и от камеры не зависит: шейдер умножает его
     * только на DPR буфера и на поправку глубины. Пока размеры пересчитывались под позу
     * камеры (`aSize * uPixels / -view.z`), зум внутрь раздувал аватарку до полуэкрана,
     * а поворот камеры менял её на десятки процентов.
     */
    function updatePointScale(): void {
        // gl_PointSize задаётся в физических пикселях буфера, поэтому DPR входит множителем.
        uniforms.uPointScale.value = Math.max(0.5, pixelRatio);
    }

    /**
     * Дальность тумана от глубины: ближняя часть облака — полная яркость, дальняя
     * уходит к фону, и по этому перепаду читается объём.
     *
     * Границы берём по фактическому разбросу глубин узлов, а не по радиусу облака:
     * облако вытянуто по ширине кадра, и радиус (половина ширины) вдвое больше
     * реального перепада по глубине — туман на таком диапазоне почти незаметен.
     */
    function updateFog(): void {
        if (simNodes.length === 0) return;
        const forward = camera.getWorldDirection(new THREE.Vector3());
        const toNode = new THREE.Vector3();
        let near = Infinity;
        let far = -Infinity;
        for (const node of simNodes) {
            toNode.set(node.x ?? 0, node.y ?? 0, node.z ?? 0).sub(camera.position);
            const depth = toNode.dot(forward);
            // Узел за камерой дал бы отрицательную глубину и раздул диапазон вдвое.
            if (depth <= 0) continue;
            near = Math.min(near, depth);
            far = Math.max(far, depth);
        }
        if (!Number.isFinite(near) || !Number.isFinite(far)) return;
        const range = Math.max(24, far - near);
        uniforms.uFogNear.value = near + range * 0.35;
        uniforms.uFogFar.value = near + range * 1.05;
    }

    // ---------------------------------------------------------------- выбор

    /**
     * Попадание считаем в экранных координатах, а не рейкастером по точкам: у `THREE.Points`
     * порог задаётся в мировых единицах, а размер точки у нас в пикселях, поэтому рейкаст
     * «плывёт» при зуме. Проекция 120 узлов на pointermove стоит копейки.
     */
    function pick(clientX: number, clientY: number): { index: number; node: SimNode } | null {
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

            const radius = Math.max(PICK_MIN_PX, (sizesPx[i] ?? NODE_BASE_PX) / 2);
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
                writeRings();
            }
            return;
        }

        if (hovered !== hit.index) {
            hovered = hit.index;
            writeRings();
        }
        const rect = canvas.getBoundingClientRect();
        tooltip.textContent = `${hit.node.name} · ${hit.node.songs}`;
        tooltip.style.left = `${clientX - rect.left}px`;
        tooltip.style.top = `${clientY - rect.top}px`;
        tooltip.style.display = "block";
        canvas.style.cursor = "pointer";
    }

    function select(id: string | null, moveCamera: boolean): void {
        // Человека могло не остаться в графе после упрощения по fps: выбор по нему
        // снимаем целиком, иначе всё вокруг притухает «в никуда».
        if (id !== null && !nodeById.has(id)) id = null;
        selectedId = id;
        highlight.clear();
        highlightedLinks.fill(0);
        selectedIndex = -1;

        const neighborIndices: number[] = [];
        if (id !== null) {
            const index = simNodes.findIndex((node) => node.id === id);
            selectedIndex = index;
            highlight.add(id);
            for (const neighbor of adjacency.get(id) ?? []) {
                highlight.add(neighbor.id);
                const neighborIndex = indexById.get(neighbor.id);
                if (neighborIndex !== undefined) neighborIndices.push(neighborIndex);
            }
            for (let i = 0; i < simLinks.length; i++) {
                const link = simLinks[i];
                const source = (link.source as SimNode).id;
                const target = (link.target as SimNode).id;
                if (source === id || target === id) highlightedLinks[i] = 1;
            }
        }

        applyHighlight();
        writeRings();

        // Камера переезжает на выбранного: в клубке из 80 человек кольцо само по себе
        // не помогает — нужен ещё и кадр, где видно его окружение. При reduced motion
        // переезда нет совсем: кадр меняется сразу, без движения.
        if (moveCamera && !simulating) {
            const node = selectedIndex >= 0 ? simNodes[selectedIndex] : null;
            const to = node ? new THREE.Vector3(node.x ?? 0, node.y ?? 0, node.z ?? 0) : new THREE.Vector3(0, 0, 0);
            const fromDistance = camera.position.distanceTo(controls.target);
            const members = node ? [selectedIndex, ...neighborIndices] : [];
            const toDistance = node ? focusDistance(to, members) : fitDistance;
            if (options.reducedMotion) {
                focusAnim = null;
                const direction = camera.position.clone().sub(controls.target).normalize();
                controls.target.copy(to);
                camera.position.copy(to).add(direction.multiplyScalar(toDistance));
                controls.update();
                camera.updateMatrixWorld(true);
                updateFog();
            } else {
                focusAnim = {from: controls.target.clone(), to, fromDistance, toDistance, started: performance.now()};
            }
        }

        updateLabel();

        const node = id === null ? undefined : nodeById.get(id);
        options.onSelect(
            node
                ? {
                      id: node.id,
                      name: node.name,
                      songs: node.songs,
                      neighbors: (adjacency.get(node.id) ?? [])
                          .slice()
                          .sort((a, b) => b.weight - a.weight || a.name.localeCompare(b.name, "ru"))
                          .map((neighbor) => ({id: neighbor.id, name: neighbor.name, weight: neighbor.weight})),
                  }
                : null,
        );

        holdRender();
    }

    /** Подпись выбранного: держим под кружком, обновляем только в кадре рендера. */
    function updateLabel(): void {
        if (selectedIndex < 0 || selectedIndex >= simNodes.length || destroyed) {
            label.style.display = "none";
            return;
        }
        const node = simNodes[selectedIndex];
        const projected = new THREE.Vector3(node.x ?? 0, node.y ?? 0, node.z ?? 0).project(camera);
        if (projected.z > 1) {
            label.style.display = "none";
            return;
        }
        const rect = canvas.getBoundingClientRect();
        const x = ((projected.x + 1) / 2) * rect.width;
        const y = ((1 - projected.y) / 2) * rect.height;
        const offset = sizesPx[selectedIndex] / 2 + RING_GAP_PX + RING_STROKE_PX + 8;
        label.textContent = node.name;
        label.style.left = `${x}px`;
        label.style.top = `${y + offset}px`;
        label.style.display = "block";
    }

    /** Перекраска при выборе: стиль людей и цвет связей — обновление двух буферов. */
    function applyHighlight(): void {
        if (pointsGeom) {
            const attribute = pointsGeom.getAttribute("aStyle") as THREE.BufferAttribute;
            const array = attribute.array as Float32Array;
            const dim = highlight.size > 0;
            for (let i = 0; i < simNodes.length; i++) {
                const id = simNodes[i].id;
                // Выбранный и его связи — цветные и без гашения глубиной; остальные
                // уходят в ч/б и притухают. Непрозрачный материал: «погасить» можно
                // только цветом, не альфой.
                const style = !dim
                    ? STYLE_NORMAL
                    : id === selectedId
                      ? STYLE_SELECTED
                      : highlight.has(id)
                        ? STYLE_NEIGHBOR
                        : STYLE_DIMMED;
                array[i * 3] = style.brightness;
                array[i * 3 + 1] = style.gray;
                array[i * 3 + 2] = style.flat;
            }
            attribute.needsUpdate = true;
        }

        if (linesGeom) {
            const colorAttr = linesGeom.getAttribute("color") as THREE.BufferAttribute;
            const alphaAttr = linesGeom.getAttribute("aAlpha") as THREE.BufferAttribute;
            const colorArray = colorAttr.array as Float32Array;
            const alphaArray = alphaAttr.array as Float32Array;
            const dim = highlight.size > 0;
            const active = new THREE.Color(COLORS.linkActive);
            for (let i = 0; i < simLinks.length; i++) {
                const on = highlightedLinks[i] === 1;
                // Гасим связь прозрачностью, а не цветом: цвет веса тогда остаётся
                // узнаваемым и в выбранном состоянии.
                const factor = !dim ? 1 : on ? 1 : 0.25;
                // Связи выбранного человека показываем целиком, даже «одна песня»
                // (в обзоре у них alpha 0).
                const alpha = on && dim ? 0.85 : baseAlphas[i * 2] * factor;
                for (let end = 0; end < 2; end++) {
                    const at = i * 6 + end * 3;
                    alphaArray[i * 2 + end] = Math.min(1, alpha);
                    if (on && dim) {
                        // Связи выбранного — светлый металл, остальные уходят в тень.
                        colorArray[at] = active.r;
                        colorArray[at + 1] = active.g;
                        colorArray[at + 2] = active.b;
                    } else {
                        colorArray[at] = baseColors[at];
                        colorArray[at + 1] = baseColors[at + 1];
                        colorArray[at + 2] = baseColors[at + 2];
                    }
                }
            }
            colorAttr.needsUpdate = true;
            alphaAttr.needsUpdate = true;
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
    function buildAtlas(nodes: SceneNode[], cell: number): { texture: THREE.CanvasTexture } {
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

        nodes.forEach((node, index) => {
            if (index >= ATLAS_GRID * ATLAS_GRID) return;
            paintLetter(context, index, cell, node.name);
        });

        texture.needsUpdate = true;

        // Аватарки грузим только когда URL реально есть: пустой AvatarUrl — сразу буква,
        // без запросов. Сама картинка идёт через наш /api/v1/avatars/{id}: t.me отдаёт
        // 302 без Access-Control-Allow-Origin, и в CORS-режиме браузер до CDN не доходит.
        const tasks: Array<() => Promise<void>> = [];
        nodes.forEach((node, index) => {
            if (!node.avatarUrl || index >= ATLAS_GRID * ATLAS_GRID) return;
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
        for (let at = 0; at < tasks.length && !destroyed; at += ATLAS_PARALLEL) {
            await Promise.all(tasks.slice(at, at + ATLAS_PARALLEL).map((task) => task()));
        }
    }

    function cellOrigin(cell: number): { x: number; y: number } {
        return {
            x: (cell % ATLAS_GRID) * cellSize(),
            y: Math.floor(cell / ATLAS_GRID) * cellSize(),
        };
    }

    function cellSize(): number {
        return planFor(level).textureSize;
    }

    function clipCircle(context: CanvasRenderingContext2D, cell: number, size: number): { center: number; radius: number } {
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
        const {center} = clipCircle(context, cell, size);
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

    // ---------------------------------------------------------------- метрики и уборка

    function stats(): SceneStats {
        let radius = 0;
        let minGap = Infinity;
        for (let i = 0; i < simNodes.length; i++) {
            const a = simNodes[i];
            radius = Math.max(radius, Math.hypot(a.x ?? 0, a.y ?? 0, a.z ?? 0));
            for (let j = i + 1; j < simNodes.length; j++) {
                const b = simNodes[j];
                minGap = Math.min(minGap, Math.hypot((a.x ?? 0) - (b.x ?? 0), (a.y ?? 0) - (b.y ?? 0), (a.z ?? 0) - (b.z ?? 0)));
            }
        }
        const extent = projectedExtent();
        return {
            nodes: simNodes.length,
            links: simLinks.length,
            radius,
            minGap: Number.isFinite(minGap) ? minGap : 0,
            distance: camera.position.distanceTo(controls.target),
            minScreenGap: screenGap(),
            extent,
            drawCalls: lastDrawCalls,
        };
    }

    /** Перекрытия именно на экране: кружки — билборды одного размера, но по глубине
     * они висят на разном удалении, и в проекции дальний заезжает под ближний. */
    function screenGap(): number {
        const halfWidth = Math.max(1, width() / 2);
        const halfHeight = Math.max(1, height() / 2);
        const point = new THREE.Vector3();
        const screen: Array<{ x: number; y: number; r: number }> = [];
        for (let i = 0; i < simNodes.length; i++) {
            const node = simNodes[i];
            point.set(node.x ?? 0, node.y ?? 0, node.z ?? 0).project(camera);
            screen.push({
                x: (point.x + 1) * halfWidth,
                y: (1 - point.y) * halfHeight,
                r: (sizesPx[i] ?? NODE_BASE_PX) / 2,
            });
        }
        let min = Infinity;
        for (let i = 0; i < screen.length; i++) {
            for (let j = i + 1; j < screen.length; j++) {
                const gap = Math.hypot(screen[i].x - screen[j].x, screen[i].y - screen[j].y) - screen[i].r - screen[j].r;
                min = Math.min(min, gap);
            }
        }
        return Number.isFinite(min) ? min : 0;
    }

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
        if (rings) {
            scene.remove(rings);
            ringsGeom?.dispose();
            ringsMat?.dispose();
            rings = null;
            ringsGeom = null;
            ringsMat = null;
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
        // Битмапы аватарок живут вне сцены: без close() они висят до сборки мусора,
        // а на iOS так набирается память после каждого ухода со страницы.
        for (const image of avatarImages.values()) {
            if (typeof ImageBitmap !== "undefined" && image instanceof ImageBitmap) image.close();
        }
        avatarImages.clear();
        disposeObjects();
        renderer.dispose();
        tooltip.remove();
        label.remove();
        canvas.remove();
    }
}

/**
 * Кружки рисуются одним шейдером: gl_PointCoord задаёт координату внутри спрайта,
 * а `aUv` — левый верхний угол ячейки в атласе. Поэтому все аватарки — один draw call,
 * и они всегда развёрнуты к камере (у Points другой ориентации не бывает).
 *
 * `aStyle` — (яркость, ч/б, «не гасить глубиной»); стиль ставит выбор, а туманную
 * поправку по глубине считает сам шейдер.
 */
const POINTS_VERTEX = /* glsl */ `
uniform float uPointScale;
uniform float uFogNear;
uniform float uFogFar;
attribute vec2 aUv;
attribute float aSize;
attribute vec3 aStyle;
varying vec2 vOrigin;
varying vec3 vStyle;
varying float vFog;

void main() {
    vec4 view = modelViewMatrix * vec4(position, 1.0);
    gl_Position = projectionMatrix * view;
    // Глубина: дальний кружок чуть мельче и заметно темнее ближнего. Прибавка размера
    // небольшая — она даёт параллакс, но не ломает попадание курсора (см. pick).
    float t = clamp((-view.z - uFogNear) / max(1.0, uFogFar - uFogNear), 0.0, 1.0);
    // aSize — CSS-пиксели, uPointScale — DPR буфера. На глубину не делим: иначе зум
    // внутрь раздувает кружок пропорционально приближению (до полуэкрана у плоскости).
    gl_PointSize = aSize * uPointScale * (1.0 - 0.16 * t);
    vOrigin = aUv;
    vStyle = aStyle;
    vFog = mix(1.0, 0.55, t);
}
`;

// gl_PointCoord есть только во фрагментном шейдере: угол ячейки атласа передаём из
// вершины, а координату внутри спрайта берём здесь.
const POINTS_FRAGMENT = /* glsl */ `
uniform sampler2D uAtlas;
uniform float uCell;
varying vec2 vOrigin;
varying vec3 vStyle;
varying float vFog;

void main() {
    vec4 texel = texture2D(uAtlas, vOrigin + gl_PointCoord * uCell);
    // alpha-тест вместо блендинга: углы ячейки (вне кружка) отбрасываем, остальное
    // пишем непрозрачным. Так на точку приходится один фрагмент, материал остаётся
    // без блендинга, а значит depth-write работает и ближний узел закрывает дальнего.
    if (texel.a < 0.5) discard;
    float luma = dot(texel.rgb, vec3(0.2126, 0.7152, 0.0722));
    vec3 rgb = mix(texel.rgb, vec3(luma), vStyle.y);
    float fog = mix(vFog, 1.0, vStyle.z);
    gl_FragColor = vec4(rgb * vStyle.x * fog, 1.0);
}
`;

/** Связи: цвет по весу, гашение к фону по глубине, глубина уважается (см. linesMat). */
const LINES_VERTEX = /* glsl */ `
uniform float uFogNear;
uniform float uFogFar;
attribute vec3 color;
attribute float aAlpha;
varying vec3 vColor;
varying float vFog;
varying float vAlpha;

void main() {
    vec4 view = modelViewMatrix * vec4(position, 1.0);
    // Связь слегка утапливаем вглубь: иначе ровная линия, проходящая ближе к камере,
    // ложится поперёк чужого лица. Так кружки всегда выше сетки, а связь всё равно
    // уходит за них по depth-тесту.
    view.z -= 3.0;
    gl_Position = projectionMatrix * view;
    vColor = color;
    vAlpha = aAlpha;
    float t = clamp((-view.z - uFogNear) / max(1.0, uFogFar - uFogNear), 0.0, 1.0);
    vFog = mix(1.0, 0.3, t);
}
`;

const LINES_FRAGMENT = /* glsl */ `
varying vec3 vColor;
varying float vFog;
varying float vAlpha;

void main() {
    gl_FragColor = vec4(vColor * vFog, vAlpha);
}
`;

/**
 * Кольцо: квад чуть больше кружка, в кадре — только тонкая полоса между `aRing.x`
 * и `aRing.y` (в долях радиуса квада). Вершину сдвигаем на пару единиц к камере,
 * иначе кольцо спорит за глубину с собственной аватаркой и мерцает.
 */
const RINGS_VERTEX = /* glsl */ `
uniform float uPointScale;
uniform float uFogNear;
uniform float uFogFar;
attribute float aSize;
attribute vec2 aRing;
attribute vec3 aColor;
attribute float aAlpha;
varying vec2 vRing;
varying vec3 vColor;
varying float vAlpha;

void main() {
    vec4 view = modelViewMatrix * vec4(position, 1.0);
    view.z += 2.0;
    gl_Position = projectionMatrix * view;
    // Тот же коэффициент глубины, что у кружков: кольцо не должно отрываться от аватарки.
    float t = clamp((-view.z - uFogNear) / max(1.0, uFogFar - uFogNear), 0.0, 1.0);
    gl_PointSize = aSize * uPointScale * (1.0 - 0.16 * t);
    vRing = aRing;
    vColor = aColor;
    vAlpha = aAlpha;
}
`;

const RINGS_FRAGMENT = /* glsl */ `
varying vec2 vRing;
varying vec3 vColor;
varying float vAlpha;

void main() {
    vec2 p = gl_PointCoord * 2.0 - 1.0;
    float r = length(p);
    // Сглаживание по производной: толщина кольца в 2 px не должна зависеть от размера квада.
    float aa = max(fwidth(r) * 0.9, 0.002);
    float alpha = smoothstep(vRing.x - aa, vRing.x + aa, r) * (1.0 - smoothstep(vRing.y - aa, vRing.y + aa, r));
    if (alpha <= 0.01) discard;
    gl_FragColor = vec4(vColor, alpha * vAlpha);
}
`;

/** Позиция старта: точка на сфере — так раскладка не начинается из вырожденного центра. */
function startPosition(index: number, count: number): { x: number; y: number; z: number } {
    const golden = Math.PI * (3 - Math.sqrt(5));
    const y = 1 - (index / Math.max(1, count - 1)) * 2;
    const radius = Math.sqrt(Math.max(0, 1 - y * y));
    const theta = golden * index;
    const spread = START_SPREAD;
    return {
        x: Math.cos(theta) * radius * spread,
        y: y * spread,
        z: Math.sin(theta) * radius * spread,
    };
}

function linkColorOf(weight: number): string {
    if (weight >= 4) return COLORS.linkStrong;
    if (weight >= 2) return COLORS.linkMid;
    return COLORS.linkWeak;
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
