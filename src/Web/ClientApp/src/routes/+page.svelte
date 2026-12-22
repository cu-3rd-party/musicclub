<script lang="ts">
    import {browser} from "$app/environment";
    import {goto} from "$app/navigation";
    import {resolve} from "$app/paths";
    import {authState} from "$lib/auth/store";
    import {resolveStartRoute} from "$lib/telegram/launch";

    $effect(() => {
        if (!browser) {
            return;
        }

        return authState.subscribe((state) => {
            if (!state.ready) {
                return;
            }

            if (!state.user) {
                void goto(resolve("/auth"));
                return;
            }

            // eslint-disable-next-line svelte/no-navigation-without-resolve -- маршрут из deep-link'а, известен только в рантайме
            void goto(resolveStartRoute(state.user.recapAllowed === true));
        });
    });
</script>
