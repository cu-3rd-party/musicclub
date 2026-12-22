import type { TelegramThemeParams, TelegramWebApp } from "./types";

/**
 * Переносит тему пользователя Telegram в CSS-переменные приложения (app.css).
 * Переменные ставятся инлайном на <html>, поэтому перебивают и :root, и .dark,
 * а компоненты продолжают работать на обычных токенах (bg-background, text-foreground, …).
 */

type Palette = {
    background: string;
    secondary: string;
    section: string;
    text: string;
    hint: string;
    accent: string;
    button: string;
    buttonText: string;
    separator: string;
    destructive: string;
};

/// Запасные палитры — те же, что в app.css, если клиент не отдал какого-то цвета
const LIGHT_PALETTE: Palette = {
    background: "#ffffff",
    secondary: "#f4f4f5",
    section: "#ffffff",
    text: "#141414",
    hint: "#71717a",
    accent: "#3390ec",
    button: "#3390ec",
    buttonText: "#ffffff",
    separator: "#e4e4e7",
    destructive: "#dc2626",
};

const DARK_PALETTE: Palette = {
    background: "#141414",
    secondary: "#262626",
    section: "#262626",
    text: "#fafafa",
    hint: "#a3a3a3",
    accent: "#3390ec",
    button: "#3390ec",
    buttonText: "#ffffff",
    separator: "#3f3f46",
    destructive: "#f87171",
};

/** Цвет с прозрачностью: Telegram отдаёт hex или rgba(), оба варианта поддерживаем. */
function withAlpha(color: string, alpha: number): string {
    const hex = color.match(/^#[0-9a-f]{3,8}$/i)?.[0];
    if (hex?.length === 7) {
        return `${hex}${Math.round(alpha * 255).toString(16).padStart(2, "0")}`;
    }
    if (hex?.length === 4) {
        const [, r, g, b] = hex;
        return `#${r}${r}${g}${g}${b}${b}${Math.round(alpha * 255).toString(16).padStart(2, "0")}`;
    }

    const rgb = color.match(/^rgba?\(([^)]+)\)$/i);
    if (rgb) {
        const channels = rgb[1].split(",").map((part) => part.trim());
        if (channels.length >= 3) {
            return `rgba(${channels[0]}, ${channels[1]}, ${channels[2]}, ${alpha})`;
        }
    }

    return color;
}

function buildPalette(params: TelegramThemeParams, scheme: TelegramWebApp["colorScheme"]): Palette {
    const fallback = scheme === "dark" ? DARK_PALETTE : LIGHT_PALETTE;

    return {
        background: params.bg_color ?? fallback.background,
        secondary: params.secondary_bg_color ?? fallback.secondary,
        section: params.section_bg_color ?? params.secondary_bg_color ?? fallback.section,
        text: params.text_color ?? fallback.text,
        hint: params.hint_color ?? params.subtitle_text_color ?? fallback.hint,
        accent: params.accent_text_color ?? params.link_color ?? fallback.accent,
        button: params.button_color ?? fallback.button,
        buttonText: params.button_text_color ?? fallback.buttonText,
        separator: params.section_separator_color ?? fallback.separator,
        destructive: params.destructive_text_color ?? fallback.destructive,
    };
}

function buildCssVariables(palette: Palette): Record<string, string> {
    return {
        "--background": palette.background,
        "--foreground": palette.text,
        "--card": palette.section,
        "--card-foreground": palette.text,
        "--popover": palette.section,
        "--popover-foreground": palette.text,
        "--primary": palette.button,
        "--primary-foreground": palette.buttonText,
        "--secondary": palette.secondary,
        "--secondary-foreground": palette.text,
        "--muted": palette.secondary,
        "--muted-foreground": palette.hint,
        "--accent": palette.section,
        "--accent-foreground": palette.text,
        "--destructive": palette.destructive,
        "--border": palette.separator,
        "--input": palette.secondary,
        "--ring": palette.accent,
        // Графики и таймлайн — оттенки текста и акцента темы
        "--chart-1": palette.accent,
        "--chart-2": palette.hint,
        "--chart-3": palette.text,
        "--chart-4": palette.separator,
        "--chart-5": palette.secondary,
        "--sidebar": palette.secondary,
        "--sidebar-foreground": palette.text,
        "--sidebar-primary": palette.button,
        "--sidebar-primary-foreground": palette.buttonText,
        "--sidebar-accent": palette.section,
        "--sidebar-accent-foreground": palette.text,
        "--sidebar-border": withAlpha(palette.separator, 0.5),
        "--sidebar-ring": palette.accent,
    };
}

/** Применяет текущую тему Telegram к странице. */
export function applyTelegramTheme(webApp: TelegramWebApp): void {
    const scheme = webApp.colorScheme === "light" ? "light" : "dark";
    const palette = buildPalette(webApp.themeParams ?? {}, scheme);
    const root = document.documentElement;

    // dark: -варианты tailwind смотрят на класс, а цвета берём из темы пользователя
    root.classList.toggle("dark", scheme === "dark");
    root.style.colorScheme = scheme;

    for (const [name, value] of Object.entries(buildCssVariables(palette))) {
        root.style.setProperty(name, value);
    }
}

let initialized = false;

/**
 * Разовая инициализация внутри Telegram: тема пользователя, полноэкранный режим,
 * цвета нативной шапки и слежение за сменой темы. В браузере ничего не делает.
 */
export function initTelegramWebApp(): void {
    const webApp = window.Telegram?.WebApp;
    if (initialized || !webApp) {
        return;
    }

    initialized = true;

    try {
        webApp.ready();
        // Приложение нарисовано на h-screen — раскрываем его на весь экран
        webApp.expand();
    } catch (error) {
        console.error("Telegram WebApp init failed:", error);
    }

    applyTelegramTheme(webApp);

    // Пользователь может переключить день/ночь или сменить тему, пока приложение открыто
    webApp.onEvent("themeChanged", () => applyTelegramTheme(webApp));

    try {
        webApp.setHeaderColor?.(webApp.themeParams?.bg_color ?? "bg_color");
        webApp.setBackgroundColor?.(webApp.themeParams?.bg_color ?? "bg_color");
        webApp.setBottomBarColor?.("bg_color");
    } catch (error) {
        console.error("Telegram WebApp chrome colors failed:", error);
    }
}
