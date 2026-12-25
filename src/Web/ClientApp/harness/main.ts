/**
 * Харнесс 3D-графа: монтирует сцену на реальных данных клуба (обезличенных) и даёт
 * управление из URL — по нему снимаются скриншоты для ревью.
 *
 * Запуск: pnpm exec vite --config vite.harness.config.ts
 * Параметры: ?select=u012 — выбрать человека, ?orbit=0 — без авто-оборота,
 * ?w=960&h=420 — размер полотна, ?low=1 — режим слабого устройства, ?reduce=1 — без анимации.
 */
import { createPeopleScene, type Scene } from "../src/lib/recap/graph-scene.ts";
import { graph } from "./data.ts";

const params = new URLSearchParams(location.search);
const host = document.getElementById("host") as HTMLDivElement;
const status = document.getElementById("status") as HTMLSpanElement;
const pick = document.getElementById("pick") as HTMLSelectElement;

if (params.get("w")) host.style.width = `${params.get("w")}px`;
if (params.get("h")) host.style.height = `${params.get("h")}px`;
if (params.get("dpr")) host.dataset.dpr = params.get("dpr")!;

const errors: string[] = [];
window.addEventListener("error", (event) => errors.push(String(event.message)));
window.addEventListener("unhandledrejection", (event) =>
    errors.push(String(event.reason)),
);
const errorBox = document.getElementById("err") as HTMLDivElement;
setInterval(() => (errorBox.textContent = errors.join("\n")), 500);

let scene: Scene | null = null;

pick.replaceChildren(
    ...graph.nodes.map((node) => {
        const option = document.createElement("option");
        option.value = node.id;
        option.textContent = `${node.name} · ${node.songs}`;
        return option;
    }),
);

void (async () => {
    scene = await createPeopleScene(
        host,
        { nodes: [...graph.nodes], links: [...graph.links] },
        {
            reducedMotion: params.get("reduce") === "1",
            lowPower: params.get("low") === "1",
            orbitMs: params.get("orbit") === "0" ? 0 : undefined,
            adaptive: params.get("adaptive") === "1",
            pixelRatio: params.get("dpr")
                ? Number(params.get("dpr"))
                : undefined,
            onSelect: (value) => {
                status.textContent = value
                    ? `${value.name} · ${value.songs} · ${value.neighbors.length} соседей`
                    : "";
            },
            onQuality: (level) => {
                status.textContent = `уровень ${level}`;
            },
        },
    );

    const wanted = params.get("select");
    if (wanted) scene.select(wanted);
    (window as unknown as { __h: unknown }).__h = {
        scene,
        graph,
        select: (id: string | null) => scene?.select(id),
        stats: () => scene?.stats(),
    };
})();

pick.addEventListener("change", () => scene?.select(pick.value || null));
document
    .getElementById("clear")!
    .addEventListener("click", () => scene?.select(null));
