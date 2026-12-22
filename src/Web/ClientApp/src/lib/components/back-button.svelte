<script lang="ts">
    import { ArrowLeft } from "@lucide/svelte";
    import { Button } from "$lib/components/ui/button";
    import { useTelegramBackButton } from "$lib/telegram/back-button";

    let {
        label = "Назад",
        onBack = () => history.back(),
    }: {
        label?: string;
        onBack?: () => void;
    } = $props();

    // Внутри Telegram шапка рисует нативную кнопку «назад» — своя тогда лишняя
    const nativeBackButton = useTelegramBackButton(() => onBack());
</script>

{#if !nativeBackButton}
    <Button
        variant="ghost"
        size="icon"
        onclick={onBack}
        aria-label={label}
    >
        <ArrowLeft class="size-5"/>
    </Button>
{/if}
