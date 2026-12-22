/**
 * URL превью для наших data-файлов.
 *
 * Бэкенд умеет отдавать картинку из /data/{id} (и /api/v1/data/{id}) в нужном размере:
 * `?w=240&h=240&fit=cover|contain`. Внешние URL (YouTube-обложки, телеграм-аватарки) не трогаем —
 * у них своя раздача, и лишние query-параметры могут их сломать.
 */

export type ImageFit = "cover" | "contain";

export interface ImageUrlOptions {
    /** Ширина в CSS-пикселях (сервер клампит в 16…1600 и не апскейлит). */
    w?: number;
    /** Высота в CSS-пикселях. */
    h?: number;
    /** cover — заполнить и обрезать, contain — вписать целиком. По умолчанию сервер делает cover. */
    fit?: ImageFit;
}

const DATA_PATH_PREFIXES = ["/data/", "/api/v1/data/"];
const ABSOLUTE_URL = /^[a-z][a-z0-9+.-]*:/i;
const PARSE_BASE = "http://data.local";

/** Свой ли это data-URL: относительный /data/… или /api/v1/data/…, в том числе абсолютный. */
export function isDataUrl(src: string): boolean {
    const parsed = tryParse(src);

    if (!parsed) {
        return false;
    }

    return DATA_PATH_PREFIXES.some((prefix) => parsed.pathname.startsWith(prefix));
}

/**
 * Добавляет параметры превью к своим data-URL. Чужие URL, пустые значения и неизменяемые
 * (blob:, data:) — возвращаются как есть.
 */
export function imageUrl(
    src: string | null | undefined,
    options: ImageUrlOptions = {},
): string | undefined {
    if (!src) {
        return undefined;
    }

    if (!options.w && !options.h) {
        return src;
    }

    const parsed = tryParse(src);

    if (!parsed || !isDataUrl(src)) {
        return src;
    }

    if (options.w) {
        parsed.searchParams.set("w", String(Math.round(options.w)));
    }

    if (options.h) {
        parsed.searchParams.set("h", String(Math.round(options.h)));
    }

    if (options.fit) {
        parsed.searchParams.set("fit", options.fit);
    }

    // Для абсолютных URL оставляем схему и хост, для относительных — только путь
    return ABSOLUTE_URL.test(src)
        ? parsed.toString()
        : `${parsed.pathname}${parsed.search}${parsed.hash}`;
}

/**
 * Готовый srcset с 1x/2x (или своими плотностями). Внешние URL и отсутствующие размеры
 * дают undefined — тогда в разметке просто не будет srcset.
 */
export function imageSrcset(
    src: string | null | undefined,
    options: ImageUrlOptions = {},
    densities: number[] = [1, 2],
): string | undefined {
    if (!src || (!options.w && !options.h)) {
        return undefined;
    }

    const variants = densities
        .map((density) => {
            const url = imageUrl(src, {
                w: options.w ? options.w * density : undefined,
                h: options.h ? options.h * density : undefined,
                fit: options.fit,
            });

            // Для чужих URL imageUrl вернул исходный адрес — srcset не нужен
            if (!url || url === src) {
                return null;
            }

            return `${url} ${density}x`;
        })
        .filter((variant): variant is string => variant !== null);

    return variants.length > 1 ? variants.join(", ") : undefined;
}

function tryParse(src: string): URL | null {
    try {
        return new URL(src, PARSE_BASE);
    } catch {
        return null;
    }
}
