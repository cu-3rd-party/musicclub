<script lang="ts">
    import * as Card from "$lib/components/ui/card";
    import {Music, Star} from "@lucide/svelte";
    import type {WithElementRef} from "bits-ui";
    import type {HTMLFormAttributes} from "svelte/elements";
    import {Badge} from "$lib/components/ui/badge";
    import {goto} from "$app/navigation";
    import {resolve} from "$app/paths";
    import {imageSrcset, imageUrl as resolveImageUrl} from "$lib/images";

    let {
        class: className,
        songId,
        title,
        artist,
        description,
        featured = false,
        imageUrl = null,
        filledAssignments = 0,
        totalAssignments = 0,
    }: WithElementRef<HTMLFormAttributes> & {
        songId: string,
        title: string,
        artist: string,
        description?: string,
        featured?: boolean,
        imageUrl?: string | null,
        filledAssignments?: number,
        totalAssignments?: number,
    } = $props();

    async function navigateToSong() {
        await goto(resolve(`/app/songs/${songId}`));
    }
</script>

<Card.Root class="relative w-full pt-0 {className}" onclick={navigateToSong} role="link" tabindex={0}>
    <div class="relative aspect-video bg-muted">
        {#if imageUrl}
            <!-- Превью в списке мелкое: 240px (+480 для retina), сервер режет под 16:9 -->
            <img
                src={resolveImageUrl(imageUrl, {w: 240, h: 135, fit: "contain"})}
                srcset={imageSrcset(imageUrl, {w: 240, h: 135, fit: "contain"})}
                sizes="(min-width: 1280px) 18vw, (min-width: 640px) 30vw, 50vw"
                alt={title}
                loading="lazy"
                decoding="async"
                class="h-full w-full object-contain"
            />
        {:else}
            <div class="w-full h-full bg-muted flex items-center justify-center">
                <Music class="size-12 text-muted-foreground"/>
            </div>
        {/if}

        <div class="absolute inset-0">
            {#if featured}
                <Card.Action class="absolute top-2 right-2">
                    <Star class="size-6"/>
                </Card.Action>
            {/if}

            {#if totalAssignments !== 0}
                <Badge class="absolute right-2 bottom-2 bg-black/60 text-white">
                    {filledAssignments}/{totalAssignments}
                </Badge>
            {/if}
        </div>
    </div>
    <Card.Header>
        <div class="flex justify-between">
            <Card.Title>{title}</Card.Title>
            <Card.Title class="text-right">{artist}</Card.Title>
        </div>
        {#if description !== undefined}
            <Card.Description>{description}</Card.Description>
        {/if}
    </Card.Header>
</Card.Root>
