<script lang="ts">
    import "../app.css";
    import {browser} from "$app/environment";
    import {goto} from "$app/navigation";
    import {resolve} from "$app/paths";
    import {page} from "$app/state";
    import { onMount } from "svelte";

    import {ensureAuthenticated, telegramLogin} from "$lib/auth/store";
    import { initTelegramWebApp } from "$lib/telegram/theme";
    import { waitForTelegramInitData } from "$lib/telegram/webapp";

    let {children} = $props();

    let checkingAuth = $state(false);
    let guardRun = 0;
    let hasBeenAuthenticated = $state(false);
    /// Успешный вход через Telegram делаем один раз; неудачную попытку можно повторить
    /// (скрипт Telegram или launch-параметры могли не успеть к первому кадру).
    let telegramLoginSucceeded = false;

    onMount(() => {
        // Внутри Telegram: тема пользователя, нативная шапка, полноэкранный режим.
        // telegram-web-app.js приходит с внешнего CDN асинхронно — ждём данные входа,
        // иначе инициализация темы пройдёт по пустому объекту.
        void waitForTelegramInitData().then(() => initTelegramWebApp());
    });

    function isAuthRoute(pathname: string): boolean {
        return pathname.startsWith("/auth");
    }

    async function guardRoute(pathname: string): Promise<void> {
        if (!browser) {
            return;
        }

        const currentRun = ++guardRun;

        // Only block rendering on the initial auth check.
        // Once authenticated, verify in the background without unmounting children.
        if (!hasBeenAuthenticated) {
            checkingAuth = true;
        }

        try {
            // 1. If there is already a session, just go to "/".
            const isAuthenticated = await ensureAuthenticated();
            if (currentRun !== guardRun) {
                return;
            }

            if (isAuthenticated) {
                hasBeenAuthenticated = true;
                checkingAuth = false;
                if (isAuthRoute(pathname)) {
                    await goto(resolve("/"));
                }
                return;
            }

            // 2. No session but opened through Telegram → request telegramAuth.
            //    waitForTelegramInitData ждёт скрипт Telegram и launch-параметры: раньше
            //    вход проверял только window.Telegram.WebApp и на медленной сети проигрывал
            //    гонку с CDN, уводя пользователя на экран ручного входа.
            if (!telegramLoginSucceeded) {
                const initData = await waitForTelegramInitData();
                if (currentRun !== guardRun) {
                    return;
                }

                if (initData) {
                    const user = await telegramLogin(initData);
                    if (currentRun !== guardRun) {
                        return;
                    }

                    if (user) {
                        telegramLoginSucceeded = true;
                        hasBeenAuthenticated = true;
                        checkingAuth = false;
                        if (pathname !== "/") {
                            await goto(resolve("/"));
                        }
                        return;
                    }
                }
            }

            // 3. Otherwise go to the register page. Auth pages render as-is so
            //    login/register stay reachable for manual navigation.
            checkingAuth = false;
            if (!isAuthRoute(pathname)) {
                await goto(resolve("/auth"));
            }
        } catch (error) {
            // Ошибка охраны не должна оставлять пользователя на пустом экране
            console.error("Route guard failed:", error);
            checkingAuth = false;
        }
    }

    $effect(() => {
        void guardRoute(page.url.pathname);
    });
</script>

{#if checkingAuth}
    <div class="bg-background min-h-screen"></div>
{:else}
    {@render children?.()}
{/if}
