import { defineConfig } from "vite";
import { fileURLToPath } from "node:url";

/**
 * Отдельный конфиг для харнесса 3D-графа — не часть приложения и не попадает в сборку.
 * Подменяет `$lib/api/client` заглушкой (аватарки рисуются на канвасе) и разводит `$lib`
 * на настоящие исходники, поэтому сцена в харнессе — ровно тот же код, что и в приложении.
 *
 *   pnpm exec vite --config vite.harness.config.ts
 */
const here = fileURLToPath(new URL(".", import.meta.url));

export default defineConfig({
    root: `${here}harness`,
    resolve: {
        alias: [
            {
                find: /^\$lib\/api\/client$/,
                replacement: `${here}harness/stub-client.ts`,
            },
            { find: /^\$lib\//, replacement: `${here}src/lib/` },
        ],
    },
    server: { port: 5199, host: "127.0.0.1", strictPort: true },
});
