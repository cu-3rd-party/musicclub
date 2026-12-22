<!--
  count-up из sveltebits.xyz/r/count-up, переписан под бюджет телефона:
  вместо `motion` (тянул ~25 КБ gzip на маршрут) — requestAnimationFrame + easing,
  срабатывание один раз через IntersectionObserver, prefers-reduced-motion — сразу конечное число.
  Анимируется только текстовое содержимое: вёрстка не двигается (CLS 0), высоту держит родитель.
-->
<script lang="ts">
    import {onMount} from "svelte";

    type Props = {
        to: number;
        from?: number;
        duration?: number;
        suffix?: string;
        prefix?: string;
        separator?: string;
        className?: string;
        // "view" — стартовать, когда элемент попал в вьюпорт; "immediate" — сразу
        trigger?: "view" | "immediate";
    };

    let {
        to,
        from = 0,
        duration = 1.1,
        suffix = "",
        prefix = "",
        separator = " ",
        className = "",
        trigger = "view",
    }: Props = $props();

    let rootEl = $state<HTMLElement | null>(null);
    // до старта показываем 0: пропс from читается только в анимации (иначе vue-style capture warning)
    let value = $state(0);

    function easeOutCubic(t: number): number {
        return 1 - Math.pow(1 - t, 3);
    }

    function format(n: number): string {
        return Math.round(n)
            .toString()
            .replace(/\B(?=(\d{3})+(?!\d))/g, separator);
    }

    function run(): void {
        if (typeof window === "undefined") return;

        const reduced = window.matchMedia?.("(prefers-reduced-motion: reduce)").matches ?? false;
        if (reduced || duration <= 0) {
            value = to;
            return;
        }

        const start = performance.now();
        const step = (now: number) => {
            const progress = Math.min(1, (now - start) / (duration * 1000));
            value = from + (to - from) * easeOutCubic(progress);
            if (progress < 1) requestAnimationFrame(step);
            else value = to;
        };
        requestAnimationFrame(step);
    }

    onMount(() => {
        if (trigger === "immediate" || !rootEl || !("IntersectionObserver" in window)) {
            run();
            return;
        }

        const observer = new IntersectionObserver(
            (entries) => {
                for (const entry of entries) {
                    if (!entry.isIntersecting) continue;
                    observer.disconnect();
                    run();
                    break;
                }
            },
            {threshold: 0.4},
        );
        observer.observe(rootEl);
        return () => observer.disconnect();
    });
</script>

<span bind:this={rootEl} role="presentation" class={`tabular-nums ${className}`}>
    {prefix}{format(value)}{suffix}
</span>
