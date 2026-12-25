<script lang="ts">
    import {circle} from "$lib/recap/stories";
    import {imageUrl} from "$lib/images";
    import {onDestroy, onMount, tick} from "svelte";
    import type {RecapPeopleGraph} from "$lib/api/recap";
    import {isLowPowerDevice, prefersReducedMotion} from "$lib/recap/motion";

    let {graph, viewerId}: { graph: RecapPeopleGraph; viewerId?: string } = $props();
    let flat = $state(true);
    async function showScene() {
        flat = false;
        await tick();
        if (flat) return;
        if (host && !started) void start();
        scene?.resume();
    }
    function showCircle() {
        flat = true;
        scene?.pause();
    }

    type Scene = { destroy: () => void; pause: () => void; resume: () => void };
    type Selection = { name: string; songs: number; neighbors: { name: string; weight: number }[] };

    let host = $state<HTMLDivElement | null>(null);
    // Лениво: чанк графа (three + 3d-force-graph) подтягивается, когда секция появляется во вьюпорте.
    let status = $state<"idle" | "loading" | "ready" | "fallback">("idle");
    let selection = $state<Selection | null>(null);
    // Уровень упрощения из сцены: 0 — полный вид. Пользователю показываем это словом
    // «упрощённый вид», без цифр и слов про производительность.
    let simplified = $state(false);

    let scene: Scene | null = null;
    let started = false;

    const nodes = $derived(graph?.nodes ?? []);
    const links = $derived(graph?.links ?? []);
    const isEmpty = $derived(nodes.length === 0);

    const topNeighbors = $derived((selection?.neighbors ?? []).slice(0, 5));

    onMount(() => {
        if (isEmpty || !host || window.matchMedia("(max-width: 760px), (pointer: coarse)").matches) return;
        flat = false;
        if (!("IntersectionObserver" in window)) {
            void start();
            return;
        }
        const observer = new IntersectionObserver(entries => {
            if (flat || !entries.some(entry => entry.isIntersecting)) return;
            observer.disconnect();
            void start();
        }, {rootMargin: "200px 0px"});
        observer.observe(host);
        return () => observer.disconnect();
    });

    onDestroy(() => {
        scene?.destroy();
        scene = null;
    });

    async function start(): Promise<void> {
        if (started || !host || isEmpty) return;
        started = true;
        status = "loading";

        try {
            // WebGL нет — не грузим библиотеку вовсе и показываем текст.
            if (!hasWebgl()) {
                status = "fallback";
                flat = true;
                return;
            }

            // Только внутри onMount: SSR и верхний уровень модуля window не трогают.
            const {createPeopleScene} = await import("$lib/recap/graph-scene");
            scene = await createPeopleScene(
                host,
                {nodes, links},
                {
                    reducedMotion: prefersReducedMotion(),
                    lowPower: isLowPowerDevice(),
                    onSelect: (value) => {
                        selection = value;
                    },
                    onQuality: (level) => {
                        simplified = level > 0;
                    },
                },
            );
            if (flat) scene.pause();
            status = "ready";
        } catch {
            status = "fallback";
            flat = true;
        }
    }

    function hasWebgl(): boolean {
        try {
            const canvas = document.createElement("canvas");
            const context = canvas.getContext("webgl2") ?? canvas.getContext("webgl");
            if (!context) return false;
            const lost = context.getExtension("WEBGL_lose_context");
            lost?.loseContext();
            return true;
        } catch {
            return false;
        }
    }
</script>

<div class="recap-card mt-8">
    <div class="flex items-baseline justify-between gap-3">
        <p class="text-muted-foreground text-xs">граф клуба</p>
        {#if simplified}
            <p class="text-muted-foreground text-[0.6rem]">упрощённый вид</p>
        {:else}
            <p class="text-muted-foreground text-[0.6rem] tabular-nums">
                {nodes.length} человек · {links.length} связей
            </p>
        {/if}
    </div>

    {#if isEmpty}
        <p class="text-muted-foreground mt-3 text-sm">В этом году ещё никто не играл — граф пуст.</p>
    {:else}
        {#if status !== "fallback"}
            <div class="mc-mode">
                <button type="button" aria-pressed={flat} onclick={showCircle}>Связи</button>
                <button type="button" aria-pressed={!flat} onclick={showScene}>3D</button>
            </div>
        {/if}
        {#if flat}
            <div class="mc-flat" use:circle={{graph, viewerId, avatar: imageUrl}}></div>
        {/if}
        <div hidden={flat}>
        <div class="graph-shell mt-3" bind:this={host} role="img" aria-label="Граф участников клуба по общим песням">
            {#if status !== "ready"}
                <p class="graph-placeholder">собираем граф…</p>
            {/if}
        </div>
        </div>
    {/if}

    <div class="graph-caption" hidden={flat}>
        {#if selection}
            <p class="text-sm">
                {selection.name}
                <span class="text-muted-foreground">· {selection.songs} в песнях года</span>
            </p>
            {#if topNeighbors.length > 0}
                <p class="text-muted-foreground text-xs">
                    {topNeighbors.map((neighbor) => `${neighbor.name} ${neighbor.weight}`).join(" · ")}
                </p>
            {:else}
                <p class="text-muted-foreground text-xs">в этом графе нет общих песен</p>
            {/if}
        {:else if !flat && !isEmpty && status !== "fallback"}
            <p class="text-muted-foreground text-xs">тяни мышью — вращение, колесо — зум; клик по человеку — его связи</p>
        {/if}
    </div>
</div>

<style>
    /* Высота секции 360–420px: на телефоне ниже, на десктопе повыше */
    .graph-shell {
        position: relative;
        height: clamp(360px, 52vw, 420px);
        overflow: hidden;
        border-radius: 0.5rem;
        background: #0d0f10;
        touch-action: pan-y;
    }

    .graph-shell :global(canvas) {
        display: block;
        border-radius: 0.5rem;
    }

    .graph-placeholder {
        position: absolute;
        inset: 0;
        display: flex;
        align-items: center;
        justify-content: center;
        color: var(--muted-foreground);
        font-size: 0.75rem;
    }

    /* Подпись держит свою высоту, чтобы выбор узла не двигал вёрстку */
    .graph-caption {
        display: flex;
        min-height: 2.5rem;
        flex-direction: column;
        gap: 0.25rem;
        padding-top: 0.5rem;
    }
</style>
