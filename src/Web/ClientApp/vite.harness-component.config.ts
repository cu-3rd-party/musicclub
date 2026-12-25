import { defineConfig } from "vite";
import { globSync } from "node:fs";
import { pathToFileURL, fileURLToPath } from "node:url";

/**
 * Харнесс компонента (`people-graph.svelte`): сцена подмонтирована через настоящий
 * Svelte-компонент, чтобы проверять подпись, чипы соседей и переключатель вида.
 * Отдельный порт и отдельный конфиг — сцена и компонент не мешают друг другу.
 *
 *   pnpm exec vite --config vite.harness-component.config.ts
 *
 * Плагин Svelte приходит в проект транзитивно (через @sveltejs/kit) и в pnpm-раскладке
 * не виден из корня пакета, поэтому путь ищем по node_modules/.pnpm, а не импортом.
 */
const here = fileURLToPath(new URL(".", import.meta.url));
const svelteEntry = globSync("node_modules/.pnpm/@sveltejs+vite-plugin-svelte@*/node_modules/@sveltejs/vite-plugin-svelte/src/index.js")[0];
if (!svelteEntry) throw new Error("vite-plugin-svelte не найден: pnpm install");
const {svelte, vitePreprocess} = await import(pathToFileURL(`${here}${svelteEntry}`).href);

export default defineConfig({
    root: `${here}harness`,
    plugins: [svelte({preprocess: vitePreprocess(), compilerOptions: {dev: true}})],
    resolve: {
        alias: [
            { find: /^\$lib\/api\/client$/, replacement: `${here}harness/stub-client.ts` },
            { find: /^\$lib\//, replacement: `${here}src/lib/` },
        ],
    },
    // Компонент, а не сцену: открываем сразу его страницу.
    server: { port: 5198, host: "127.0.0.1", strictPort: true, open: "/component.html" },
});
