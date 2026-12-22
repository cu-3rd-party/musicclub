<!--
  Гистограмма «когда я репетировал»: 24 столбика по часу начала репетиции (время зала, Europe/Moscow).
  Только CSS-разметка, без canvas/WebGL и новых зависимостей. Анимации нет вовсе, поэтому
  prefers-reduced-motion соблюдается по умолчанию, а появление блока (transform/opacity) — на родителе.
  Подписи часов разреженные, пик выделен одним акцентом (яркий foreground) и текстом под графиком.
-->
<script lang="ts">
    type Props = {
        /** 24 числа: сколько репетиций начиналось в каждый час суток; пусто — графика нет */
        byHour?: number[];
        peakHour: number | null;
        /** всего репетиций года — по нему решаем, показывать ли график */
        total: number;
    };

    let {byHour = [], peakHour, total}: Props = $props();

    // Меньше трёх репетиций — «чаще всего в 19:00» ещё ни о чём не говорит, а ось из 24 столбиков врёт.
    const MIN_REHEARSALS = 3;
    const HOURS = Array.from({length: 24}, (_, hour) => hour);
    const LABELS = new Set([0, 6, 12, 18, 23]);

    const counts = $derived(HOURS.map((hour) => byHour[hour] ?? 0));
    const max = $derived(Math.max(1, ...counts));
    const shown = $derived(total >= MIN_REHEARSALS && counts.some((count) => count > 0));
    const peakCount = $derived(peakHour === null ? 0 : (byHour[peakHour] ?? 0));
    const peakLabel = $derived(peakHour === null ? "" : `${String(peakHour).padStart(2, "0")}:00`);

    function hourLabel(hour: number): string {
        return String(hour).padStart(2, "0");
    }

    function rehearsalsWord(count: number): string {
        const mod10 = count % 10;
        const mod100 = count % 100;
        if (mod10 === 1 && mod100 !== 11) return "репетиция";
        if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return "репетиции";
        return "репетиций";
    }

    const summary = $derived(
        peakHour === null
            ? "Репетиции по часам: данных нет"
            : `Репетиции по часам: чаще всего в ${peakLabel} — ${peakCount} из ${total}. ` +
                  `Всего ${total} ${rehearsalsWord(total)} по расписанию зала.`,
    );
</script>

{#if shown}
    <div class="hours-wrap">
        <div class="hours" role="img" aria-label={summary}>
            <div class="hours-plot" aria-hidden="true">
                {#each HOURS as hour (hour)}
                    <span class="hours-bar"
                          class:is-peak={hour === peakHour}
                          style={`height:${counts[hour] === 0 ? 0 : Math.max(2, Math.round((counts[hour] / max) * 100))}%`}></span>
                {/each}
            </div>
            <div class="hours-axis" aria-hidden="true">
                {#each HOURS as hour (hour)}
                    <span class="hours-tick">{LABELS.has(hour) ? hourLabel(hour) : ""}</span>
                {/each}
            </div>
        </div>
        {#if peakHour !== null}
            <p class="text-foreground mt-3 text-sm">
                чаще всего в {peakLabel}
                <span class="text-muted-foreground">· {peakCount} из {total}</span>
            </p>
        {/if}
    </div>
{/if}

<style>
    /* Отступ живёт внутри компонента: когда график не нужен, блок не оставляет пустого места */
    .hours-wrap {
        margin-top: 1.25rem;
    }

    .hours-plot {
        display: flex;
        align-items: flex-end;
        gap: 0.125rem;
        height: 5rem;
        /* тонкая базовая линия вместо оси с делениями */
        border-bottom: 1px solid var(--border);
        padding-bottom: 1px;
    }

    .hours-bar {
        flex: 1;
        border-radius: 1px;
        background: color-mix(in oklab, var(--foreground) 30%, transparent);
        transition: none;
    }

    /* один акцент: пиковый час — полный foreground, остальные приглушены */
    .hours-bar.is-peak {
        background: var(--foreground);
    }

    .hours-axis {
        display: flex;
        gap: 0.125rem;
        margin-top: 0.25rem;
    }

    .hours-tick {
        flex: 1;
        min-width: 0;
        text-align: center;
        font-size: 0.6rem;
        color: var(--muted-foreground);
        font-variant-numeric: tabular-nums;
    }

    @media (prefers-reduced-motion: reduce) {
        .hours-bar {
            transition: none;
        }
    }
</style>
