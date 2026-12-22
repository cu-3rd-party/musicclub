/// <reference types="@sveltejs/kit" />

import type { TelegramWebApp } from "$lib/telegram/types";

interface ImportMetaEnv {
    readonly API_URL?: string;
}

interface ImportMeta {
    readonly env: ImportMetaEnv;
}

declare global {
    interface Window {
        Telegram?: { WebApp?: TelegramWebApp };
        TelegramWebviewProxy?: unknown;
    }
}
