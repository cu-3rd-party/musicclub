import { onDestroy, onMount } from "svelte";

import { getTelegramWebApp } from "./webapp";

/**
 * Подменяет собственную кнопку «назад» нативным BackButton из шапки Telegram.
 * Возвращает true, если нативная кнопка доступна, — тогда in-app кнопку рисовать не нужно.
 * Вызывать только при инициализации компонента (так же, как onMount).
 */
export function useTelegramBackButton(onBack: () => void): boolean {
    const backButton = getTelegramWebApp()?.BackButton;
    if (!backButton) {
        return false;
    }

    // Prefix и onClick — без своего пользователя, поэтому работаем на общем контексте
    onMount(() => {
        backButton.onClick(onBack);
        backButton.show();
    });

    onDestroy(() => {
        backButton.offClick(onBack);
        backButton.hide();
    });

    return true;
}
