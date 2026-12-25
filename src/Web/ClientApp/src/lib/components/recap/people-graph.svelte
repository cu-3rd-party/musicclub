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

    type Scene = {
        destroy: () => void;
        pause: () => void;
        resume: () => void;
        select: (id: string | null) => void;
    };
    type Neighbor = { id: string; name: string; weight: number };
    type Selection = { id: string; name: string; songs: number; neighbors: Neighbor[] };

    let host = $state<HTMLDivElement | null>(null);
    // Лениво: чанк графа (three + 3d-force-graph) подтягивается, когда секция появляется во вьюпорте.
    let status = $state<"idle" | "loading" | "ready" | "fallback">("idle");
    let selection = $state<Selection | null>(null);
    // Уровень упрощения из сцены: 0 — полный вид. Пользователю показываем это словом
    // «упрощённый вид», без цифр и слов про производительность.
    let simplified = $state(false);

    let scene: Scene | null = null;
    let started = false;
    /** Компонент сняли с экрана: сцену, которая появится после await, надо сразу убить. */
    let disposed = false;

    const nodes = $derived(graph?.nodes ?? []);
    const links = $derived(graph?.links ?? []);
    const isEmpty = $derived(nodes.length === 0);

    // Пять ближайших соседей в подписи, остальные — счётчиком «ещё N»: список не раскрываем.
    const topNeighbors = $derived((selection?.neighbors ?? []).slice(0, 5));
    const extraNeighbors = $derived(Math.max(0, (selection?.neighbors.length ?? 0) - topNeighbors.length));

    let caption = $state<HTMLDivElement | null>(null);
    let resetButton = $state<HTMLButtonElement | null>(null);

    // Выбор идёт по id: сцена сама двигает камеру и возвращает новый выбор через onSelect,
    // поэтому подпись не хранит своё состояние и не расходится с подсветкой.
    async function pickNeighbor(id: string): Promise<void> {
        scene?.select(id);
        // Старый набор чипов исчезает вместе с выбором — возвращаем фокус в подпись,
        // иначе у клавиатурных пользователей он падает в body.
        await tick();
        resetButton?.focus();
    }

    async function resetSelection(): Promise<void> {
        scene?.select(null);
        await tick();
        caption?.focus();
    }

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
        disposed = true;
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
            // Пока грузился чанк (three и сцена), секцию могли закрыть: контекст,
            // наблюдатели и слушатель visibilitychange остались бы жить навсегда
            // (на iOS после пары переходов это упирается в лимит WebGL-контекстов).
            if (disposed) {
                scene.destroy();
                scene = null;
                return;
            }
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
            {#if status === "fallback"}
                <p class="text-muted-foreground mt-2 text-xs">3d-вид недоступен — связи показаны списком</p>
            {/if}
        {/if}
        <div hidden={flat}>
        <div class="graph-shell mt-3" bind:this={host} role="img" aria-label="Граф участников клуба по общим песням" aria-busy={status !== "ready"}>
            {#if status !== "ready"}
                <p class="graph-placeholder">собираем граф…</p>
            {/if}
        </div>
        </div>
    {/if}

    <!-- Выбор меняется и мышью в сцене, и с клавиатуры в подписи: о нём сообщает aria-live. -->
    <div class="graph-caption" hidden={flat} aria-live="polite" tabindex="-1" bind:this={caption}>
        {#if selection}
            <div class="caption-head">
                <p class="text-sm">
                    {selection.name}
                    <span class="text-muted-foreground">· {selection.songs} в песнях года</span>
                </p>
                <button
                    type="button"
                    class="caption-reset"
                    bind:this={resetButton}
                    onclick={() => void resetSelection()}
                    aria-label="снять выбор"
                >
                    <svg viewBox="0 0 12 12" width="10" height="10" aria-hidden="true" focusable="false">
                        <path d="M1.5 1.5 10.5 10.5M10.5 1.5 1.5 10.5" stroke="currentColor" stroke-width="1.2" stroke-linecap="round"></path>
                    </svg>
                </button>
            </div>
            {#if topNeighbors.length > 0}
                <div class="caption-chips">
                    {#each topNeighbors as neighbor (neighbor.id)}
                        <button
                            type="button"
                            class="caption-chip"
                            onclick={() => void pickNeighbor(neighbor.id)}
                            aria-label="{neighbor.name}, общих песен: {neighbor.weight}"
                        >
                            <span>{neighbor.name}</span>
                            <span class="caption-weight" aria-hidden="true">· {neighbor.weight}</span>
                        </button>
                    {/each}
                    {#if extraNeighbors > 0}
                        <span class="caption-more">ещё {extraNeighbors}</span>
                    {/if}
                </div>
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
        outline: none;
    }

    /* Свойство display перебивает атрибут hidden из браузерных стилей — гасим явно */
    .graph-caption[hidden] {
        display: none;
    }

    .caption-head {
        display: flex;
        align-items: flex-start;
        justify-content: space-between;
        gap: 0.5rem;
    }

    .caption-reset {
        display: inline-flex;
        width: 1.25rem;
        height: 1.25rem;
        flex: none;
        align-items: center;
        justify-content: center;
        margin-left: auto;
        padding: 0;
        border: 1px solid transparent;
        border-radius: 9999px;
        background: none;
        color: var(--muted-foreground);
        cursor: pointer;
    }

    .caption-reset:hover {
        border-color: var(--border);
        color: var(--foreground);
    }

    .caption-reset:focus-visible,
    .caption-chip:focus-visible {
        outline: 2px solid var(--foreground);
        outline-offset: 2px;
    }

    .caption-chips {
        display: flex;
        flex-wrap: wrap;
        align-items: center;
        gap: 0.25rem 0.375rem;
    }

    .caption-chip {
        display: inline-flex;
        align-items: baseline;
        gap: 0.3rem;
        padding: 0.1rem 0.5rem;
        border: 1px solid var(--border);
        border-radius: 9999px;
        background: none;
        color: var(--foreground);
        font-family: inherit;
        font-size: 0.75rem;
        line-height: 1.5;
        cursor: pointer;
    }

    .caption-chip:hover {
        border-color: var(--muted-foreground);
    }

    .caption-weight,
    .caption-more {
        color: var(--muted-foreground);
    }

    .caption-weight {
        font-variant-numeric: tabular-nums;
    }

    .caption-more {
        font-size: 0.75rem;
    }
</style>
