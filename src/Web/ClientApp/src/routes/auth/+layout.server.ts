import { existsSync } from "node:fs";
import { readdir } from "node:fs/promises";
import { join, extname } from "node:path";
import type { LayoutServerLoad } from "./$types";

// В dev статика лежит в static/, в проде adapter-node кладёт её в build/client/ —
// поэтому каталог фонов ищем по обоим путям, а не хардкодим относительный "static/bg".
const BG_DIR_CANDIDATES = ["static/bg", "build/client/bg"];
const IMAGE_EXTENSIONS = new Set([".jpg", ".jpeg", ".png", ".webp", ".avif"]);

async function* walk(dir: string): AsyncGenerator<string> {
    for (const entry of await readdir(dir, { withFileTypes: true })) {
        const path = join(dir, entry.name);
        if (entry.isDirectory()) {
            yield* walk(path);
        } else if (IMAGE_EXTENSIONS.has(extname(entry.name).toLowerCase())) {
            yield path;
        }
    }
}

const toPublicPath = (path: string) =>
    "/" + path.replace(/\\/g, "/").replace(/^static\//, "").replace(/^build\/client\//, "");

let bgImagesCache: Promise<string[]> | undefined;

async function collectBgImages(): Promise<string[]> {
    const dir = BG_DIR_CANDIDATES.find((candidate) => existsSync(candidate));
    if (!dir) {
        // Фон — украшение страницы входа: без него логин обязан работать.
        console.warn(`[auth] каталог фонов не найден (искали: ${BG_DIR_CANDIDATES.join(", ")})`);
        return [];
    }

    const images: string[] = [];
    for await (const path of walk(dir)) {
        images.push(toPublicPath(path));
    }
    return images;
}

function getBgImages(): Promise<string[]> {
    return (bgImagesCache ??= collectBgImages().catch((error) => {
        console.error("[auth] не удалось прочитать каталог фонов", error);
        return [];
    }));
}

export const load: LayoutServerLoad = async () => {
    const bgImages = await getBgImages();
    return {
        bgImage: bgImages.length > 0 ? bgImages[Math.floor(Math.random() * bgImages.length)] : undefined,
    };
};
