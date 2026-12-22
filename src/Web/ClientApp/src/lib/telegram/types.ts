/**
 * Минимальный набор полей Telegram WebApp API, который использует фронтенд.
 * Полная спецификация — https://core.telegram.org/bots/webapps#initializing-mini-apps
 */

export type TelegramColorScheme = "light" | "dark";

/// Палитра текущей темы пользователя (hex-цвета, часть полей — с Bot API 7.0/7.6)
export type TelegramThemeParams = {
    bg_color?: string;
    secondary_bg_color?: string;
    header_bg_color?: string;
    text_color?: string;
    hint_color?: string;
    subtitle_text_color?: string;
    link_color?: string;
    accent_text_color?: string;
    button_color?: string;
    button_text_color?: string;
    destructive_text_color?: string;
    section_bg_color?: string;
    section_separator_color?: string;
    bottom_bar_bg_color?: string;
};

export type TelegramBackButton = {
    isVisible: boolean;
    show(): void;
    hide(): void;
    onClick(callback: () => void): void;
    offClick(callback: () => void): void;
};

export type TelegramWebApp = {
    initData: string;
    initDataUnsafe?: {
        start_param?: string;
    };
    colorScheme: TelegramColorScheme;
    themeParams: TelegramThemeParams;
    BackButton?: TelegramBackButton;
    ready(): void;
    expand(): void;
    isVersionAtLeast?(version: string): boolean;
    setHeaderColor?(color: string): void;
    setBackgroundColor?(color: string): void;
    setBottomBarColor?(color: string): void;
    onEvent(event: string, callback: () => void): void;
    offEvent(event: string, callback: () => void): void;
};
