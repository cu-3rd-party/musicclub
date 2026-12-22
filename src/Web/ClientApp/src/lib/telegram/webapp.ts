import type { TelegramWebApp } from "./types";

/// Место стартового параметра deep-link'а в адресе мини-аппки
const START_PARAM_KEY = "tgWebAppStartParam";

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
 * Стартовое значение deep-link'а `https://t.me/<bot>/<app>?startapp=<param>`.
 * Telegram кладёт его в initData.start_param и в GET-параметр tgWebAppStartParam.
 */
export function getStartParam(): string | null {
    if (typeof window === "undefined") {
        return null;
    }

    const fromInitData = getTelegramWebApp()?.initDataUnsafe?.start_param?.trim();
    if (fromInitData) {
        return fromInitData;
    }

    for (const part of [window.location.search, window.location.hash]) {
        const match = part.match(new RegExp(`[?&#]${START_PARAM_KEY}=([^&]+)`));
        if (match?.[1]) {
            return decodeURIComponent(match[1]).trim();
        }
    }

    return null;
}
