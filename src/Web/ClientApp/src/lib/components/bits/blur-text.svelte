<!--
  blur-text из sveltebits.xyz/r/blur-text, переписан под бюджет телефона:
  без `motion` и без filter: blur() — слова едут по transform/opacity (CSS transition),
  запуск один раз через IntersectionObserver; слабые устройства и reduced motion видят текст сразу.
-->
<script lang="ts">
    import {onMount} from "svelte";

    type Props = {
        text: string;
        class?: string;
        // задержка между словами, мс
        stagger?: number;
        trigger?: "view" | "immediate";
    };

    let {text, class: className = "", stagger = 55, trigger = "view"}: Props = $props();

    let rootEl = $state<HTMLElement | null>(null);
    let shown = $state(false);

    const words = $derived(text.split(" "));

    onMount(() => {
        if (trigger === "immediate" || !rootEl || !("IntersectionObserver" in window)) {
            shown = true;
            return;
        }

        const observer = new IntersectionObserver(
            (entries) => {
                for (const entry of entries) {
                    if (!entry.isIntersecting) continue;
                    observer.disconnect();
                    shown = true;
                    break;
                }
            },
            {threshold: 0.3},
        );
        observer.observe(rootEl);
        return () => observer.disconnect();
    });
</script>

<p bind:this={rootEl} class={className}>
    {#each words as word, index (index)}
        <span class="blur-text-word" class:is-shown={shown}
              style={`transition-delay:${index * stagger}ms`}>{word}{index < words.length - 1 ? "\u00A0" : ""}</span>
    {/each}
</p>

<style>
    .blur-text-word {
        display: inline-block;
        opacity: 0;
        transform: translate3d(0, 0.35em, 0);
        transition: opacity 0.5s ease, transform 0.5s ease;
    }

    .blur-text-word.is-shown {
        opacity: 1;
        transform: none;
    }

    @media (prefers-reduced-motion: reduce) {
        .blur-text-word {
            opacity: 1;
            transform: none;
            transition: none;
        }
    }
</style>
