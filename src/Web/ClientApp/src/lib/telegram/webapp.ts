import { retrieveRawInitData } from "@tma.js/sdk";

import type { TelegramWebApp } from "./types";

/// Место стартового параметра deep-link'а в адресе мини-аппки
const START_PARAM_KEY = "tgWebAppStartParam";
/// Ключ самих данных входа Telegram в адресе
const INIT_DATA_KEY = "tgWebAppData";
const TELEGRAM_SCRIPT_SRC = "https://telegram.org/js/telegram-web-app.js";
/// Сколько ждём данные входа: telegram-web-app.js тянется с внешнего CDN и на медленной
/// сети приходит позже гидратации — без ожидания вход «не замечает» Telegram.
const TELEGRAM_WAIT_MS = 3500;
const POLL_INTERVAL_MS = 50;

let scriptPromise: Promise<void> | null = null;
let cachedInitData: string | null = null;

/** Значения из строки launch-параметров: Telegram кладёт их в query/hash. */
function readLaunchParamFromUrl(url: string | null | undefined, key: string): string | null {
    if (!url) {
        return null;
    }

    const queryStart = url.indexOf("?");
    const hashStart = url.indexOf("#");
    if (queryStart === -1 && hashStart === -1) {
        return null;
    }

    const starts = [queryStart, hashStart].filter((index) => index !== -1);
    const raw = url.slice(Math.min(...starts));
    const params = new URLSearchParams(raw.replace(/#/g, "&").replace(/^\?/, ""));
    const value = params.get(key)?.trim();
    return value ? value : null;
}

/**
 * Launch-параметр из всех доступных источников.
 *
 * После клиентской навигации SvelteKit переписывает адрес и хвост с параметрами Telegram
 * теряется, поэтому смотрим ещё запись performance и sessionStorage (там их кэширует
 * @tma.js/bridge) — иначе вход в мини-аппке «потеряется» на повторном заходе.
 */
function readLaunchParam(key: string): string | null {
    if (typeof window === "undefined") {
        return null;
    }

    const sources: (string | null | undefined)[] = [window.location.href];

    try {
        sources.push(performance.getEntriesByType("navigation")[0]?.name);
    } catch {
        // performance может быть недоступен — не критично
    }

    for (const source of sources) {
        const value = readLaunchParamFromUrl(source, key);
        if (value) {
            return value;
        }
    }

    try {
        const stored = window.sessionStorage.getItem("launchParams");
        if (stored) {
            const value = new URLSearchParams(stored).get(key)?.trim();
            if (value) {
                return value;
            }
        }
    } catch {
        // приватный режим / запрет storage
    }

    return null;
}

/**
 * Объект Telegram WebApp из телеграмного скрипта (app.html грузит его только внутри Telegram).
 * В обычном браузере возвращает null — на этом строится вся «двойная» работа фронтенда.
 */
export function getTelegramWebApp(): TelegramWebApp | null {
    // SSR: window нет, а Telegram-скрипт живёт только в клиенте
    if (typeof window === "undefined") {
        return null;
    }

    return window.Telegram?.WebApp ?? null;
}

export function isTelegramWebApp(): boolean {
    return getTelegramWebApp() !== null;
}

/**
 * Признаки Telegram до загрузки telegram-web-app.js: сам объект WebApp, прокси вебвью,
 * UA клиента или launch-параметры в адресе.
 */
export function looksLikeTelegram(): boolean {
    if (typeof window === "undefined") {
        return false;
    }

    if (getTelegramWebApp() || window.TelegramWebviewProxy) {
        return true;
    }

    if (/Telegram/i.test(window.navigator?.userAgent ?? "")) {
        return true;
    }

    // Мини-аппка в части клиентов живёт в iframe внутри вебвью — ещё один признак,
    // что стоит подождать telegram-web-app.js, а не сразу уводить на ручной вход.
    if (window.parent !== window) {
        return true;
    }

    return Boolean(
        readLaunchParam(INIT_DATA_KEY) ??
            readLaunchParam("tgWebAppVersion") ??
            readLaunchParam("tgWebAppPlatform"),
    );
}

/**
 * Гарантирует, что telegram-web-app.js подключён: в app.html его подключает инлайн-скрипт,
 * но если тот не распознал окружение (или CDN ответил позже), вход внутри Telegram
 * остался бы без данных. Промис всегда резолвится — недоступный CDN не должен блокировать вход.
 */
export function ensureTelegramScript(): Promise<void> {
    if (typeof window === "undefined" || getTelegramWebApp()) {
        return Promise.resolve();
    }

    scriptPromise ??= new Promise<void>((resolve) => {
        const existing = document.querySelector<HTMLScriptElement>(
            `script[src="${TELEGRAM_SCRIPT_SRC}"]`,
        );

        const script = existing ?? document.createElement("script");
        if (!existing) {
            script.src = TELEGRAM_SCRIPT_SRC;
            script.async = true;
            document.head.appendChild(script);
        }

        script.addEventListener("load", () => resolve(), { once: true });
        script.addEventListener("error", () => resolve(), { once: true });
    });

    return scriptPromise;
}

function readSdkInitData(): string | null {
    try {
        // @tma.js/bridge читает launch-параметры из адреса, performance и sessionStorage
        return retrieveRawInitData() ?? null;
    } catch {
        return null;
    }
}

/**
 * Сырые данные входа (`initData`) — то, что реально нужно бэкенду для авторизации.
 * Порядок источников: объект WebApp → адрес/performance/sessionStorage → SDK @tma.js.
 */
export function getRawInitData(): string | null {
    if (typeof window === "undefined") {
        return null;
    }

    if (cachedInitData) {
        return cachedInitData;
    }

    const direct = getTelegramWebApp()?.initData?.trim();
    const value = direct || readLaunchParam(INIT_DATA_KEY) || readSdkInitData();
    if (value) {
        cachedInitData = value;
        return value;
    }

    return null;
}

function sleep(ms: number): Promise<void> {
    return new Promise((resolve) => window.setTimeout(resolve, ms));
}

/**
 * Данные входа с ожиданием: вне Telegram возвращаются сразу, внутри — ждём до `timeoutMs`,
 * пока подгрузятся скрипт Telegram и launch-параметры.
 */
export async function waitForTelegramInitData(
    timeoutMs = TELEGRAM_WAIT_MS,
): Promise<string | null> {
    if (typeof window === "undefined") {
        return null;
    }

    const immediate = getRawInitData();
    if (immediate) {
        return immediate;
    }

    if (!looksLikeTelegram()) {
        return null;
    }

    void ensureTelegramScript();
    const deadline = Date.now() + timeoutMs;

    while (Date.now() < deadline) {
        await sleep(POLL_INTERVAL_MS);
        const initData = getRawInitData();
        if (initData) {
            return initData;
        }
    }

    return null;
}

/**
 * Стартовое значение deep-link'а `https://t.me/<bot>/<app>?startapp=<param>`.
 * Берём из initData (переживает клиентскую навигацию) и из launch-параметров адреса.
 */
export function getStartParam(): string | null {
    if (typeof window === "undefined") {
        return null;
    }

    const fromInitData = getTelegramWebApp()?.initDataUnsafe?.start_param?.trim();
    if (fromInitData) {
        return fromInitData;
    }

    const rawInitData = getRawInitData();
    if (rawInitData) {
        try {
            const fromRaw = new URLSearchParams(rawInitData).get("start_param")?.trim();
            if (fromRaw) {
                return fromRaw;
            }
        } catch {
            // кривой initData не должен ломать навигацию
        }
    }

    const fromUrl = readLaunchParam(START_PARAM_KEY);
    if (fromUrl) {
        try {
            return decodeURIComponent(fromUrl).trim();
        } catch {
            return fromUrl;
        }
    }

    return null;
}
