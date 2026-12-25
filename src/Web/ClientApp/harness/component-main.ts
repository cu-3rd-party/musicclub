/**
 * Харнесс компонента графа: монтирует настоящий `people-graph.svelte` на тех же
 * обезличенных данных, что и харнесс сцены. Нужен, чтобы видеть подпись выбранного,
 * чипы соседей и переключатель «Связи / 3D» без входа в приложение.
 *
 * Запуск: pnpm exec vite --config vite.harness-component.config.ts  (:5198)
 * Tailwind-утилиты здесь не подключены — проверяем поведение и собственные стили
 * компонента, а не типографику страницы.
 */
import { mount } from "svelte";
import PeopleGraph from "../src/lib/components/recap/people-graph.svelte";
import { graph } from "./data.ts";

const host = document.getElementById("root") as HTMLDivElement;
const errors: string[] = [];
window.addEventListener("error", (event) => errors.push(String(event.message)));
window.addEventListener("unhandledrejection", (event) => errors.push(String(event.reason)));

mount(PeopleGraph, {
    target: host,
    props: { graph: graph as never, viewerId: graph.nodes[0]?.id },
});

const box = document.getElementById("err") as HTMLPreElement;
setInterval(() => {
    box.textContent = errors.join("\n");
}, 500);

Object.assign(window, { __errors: errors });
