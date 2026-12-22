<script lang="ts">
    import {LogOut, User} from "@lucide/svelte";
    import * as Avatar from "$lib/components/ui/avatar";
    import {Badge} from "$lib/components/ui/badge";
    import {Button} from "$lib/components/ui/button";
    import * as Command from "$lib/components/ui/command";
    import * as Popover from "$lib/components/ui/popover";
    import {Skeleton} from "$lib/components/ui/skeleton";
    import {getRoleCandidates, joinSongRole, leaveSongRole} from "$lib/api/songs";
    import {imageUrl} from "$lib/images";
    import type {Song, SongRole, SongUser} from "$lib/songs/types";
    import {Permission} from "$lib/permissions/resolve";
    import {tick} from "svelte";
    import type {UUID} from "node:crypto";

    let {
        songId,
        role,
        currentUser,
        removableUserIds,
        onupdated,
    }: {
        songId: UUID;
        role: SongRole;
        currentUser: {id: UUID; permissions: string[]} | null;
        removableUserIds: Set<string>;
        onupdated?: (song: Song) => void;
    } = $props();

    // Размер страницы кандидатов (на сервере ограничен сверху)
    const PAGE_SIZE = 20;
    // Дебаунс поиска и запас автоподгрузки: хвост списка срабатывает чуть раньше его конца
    const SEARCH_DEBOUNCE_MS = 200;
    const PREFETCH_PX = 120;
    const PREFETCH_MARGIN = `${PREFETCH_PX}px 0px`;

    let assignOpen = $state(false);
    let query = $state("");
    let candidates = $state<SongUser[]>([]);
    let loadedPage = $state(0);
    let hasMore = $state(false);
    let loadingCandidates = $state(false);
    let loadingMore = $state(false);
    // Выборка упала и показать нечего — говорим об этом, а не изображаем пустой список
    let loadError = $state(false);
    let acting = $state(false);
    // Скролл-контейнер списка и его хвост — по ним работает автоподгрузка
    let listEl = $state<HTMLElement | null>(null);
    let sentinelEl = $state<HTMLElement | null>(null);
    // Какому поисковому запросу соответствуют показанные кандидаты
    let activeQuery = $state("");
    // Номер последнего запроса: ответы на устаревшие запросы (старый поиск) игнорируем
    let requestId = 0;
    // Запрос уже в пути: скролл-события приходят пачками, дублировать запрос не нужно
    let inFlight = false;

    const isVacant = $derived(role.assignment === null);
    const member = $derived(role.assignment?.user ?? null);
    const isYou = $derived(member?.id === currentUser?.id);
    const canAssign = $derived(
        currentUser !== null &&
        ((currentUser.permissions ?? []).includes(Permission.ParticipationEditOwn) ||
            (currentUser.permissions ?? []).includes(Permission.ParticipationEditAny))
    );
    const canRemoveMember = $derived(
        member !== null && currentUser !== null && removableUserIds.has(member.id)
    );

    // При открытии поповера и при изменении поиска (с дебаунсом) грузим первую страницу.
    $effect(() => {
        if (!assignOpen || !isVacant || !canAssign) return;

        const search = query;
        const handle = setTimeout(() => {
            loadPage(search, true);
        }, SEARCH_DEBOUNCE_MS);

        return () => clearTimeout(handle);
    });

    // reset = true — новая выборка с первой страницы, иначе догружаем следующую
    async function loadPage(search: string, reset: boolean) {
        // Догрузка идёт только вперёд и только когда есть что грузить
        if (!reset && (inFlight || !hasMore)) return;

        const token = ++requestId;
        const nextPage = reset ? 1 : loadedPage + 1;
        inFlight = true;

        if (reset) {
            loadingCandidates = true;
            loadingMore = false;
        } else {
            loadingMore = true;
        }

        try {
            const result = await getRoleCandidates(songId, role.id, {
                query: search.trim() || undefined,
                mode: "assign",
                page: nextPage,
                pageSize: PAGE_SIZE,
            });

            // Пока грузили, поиск успел измениться — этот ответ уже не нужен
            if (token !== requestId) return;

            if (reset) {
                candidates = result.users;
                activeQuery = search.trim();
                loadedPage = result.page;
                hasMore = result.hasMore;
                loadError = false;
                // Новая выборка всегда начинается сверху, а не с места прошлой прокрутки
                await tick();
                listEl?.scrollTo({top: 0});
            } else {
                const known = new Set(candidates.map((u) => u.id));
                const fresh = result.users.filter((u) => !known.has(u.id));
                // Страница без новых людей: сервер говорит «есть ещё», но листать уже
                // нечего — останавливаемся, иначе автоподгрузка зациклится на этом ответе
                if (fresh.length === 0) {
                    hasMore = false;
                } else {
                    candidates = [...candidates, ...fresh];
                    loadedPage = result.page;
                    hasMore = result.hasMore;
                }
            }
        } catch (err) {
            if (token !== requestId) return;
            console.error(err);
            if (reset) {
                // Не показываем результаты прошлого поиска как ответ на новый
                candidates = [];
                loadedPage = 0;
                activeQuery = search.trim();
                hasMore = false;
                loadError = true;
            } else {
                // Ошибку догрузки не повторяем сами: иначе запросы пойдут по кругу
                hasMore = false;
            }
        } finally {
            if (token === requestId) {
                inFlight = false;
                loadingCandidates = false;
                loadingMore = false;
            }
        }
    }

    // Следующая страница по требованию скролла или короткого списка
    function requestMore() {
        if (loadingCandidates || loadingMore || inFlight || !hasMore) return;
        // Пока дебаунс нового поиска не отработал, старые кандидаты не догружаем
        if (activeQuery !== query.trim()) return;
        void loadPage(activeQuery, false);
    }

    // Автоподгрузка: хвост списка в зоне видимости, root — сам скролл-контейнер поповера
    $effect(() => {
        const root = listEl;
        const target = sentinelEl;
        if (!root || !target) return;

        const observer = new IntersectionObserver(
            (entries) => {
                if (entries.some((entry) => entry.isIntersecting)) requestMore();
            },
            {root, rootMargin: PREFETCH_MARGIN},
        );
        observer.observe(target);

        return () => observer.disconnect();
    });

    // Список не прокручивается или до конца осталось меньше запаса — догружаем сами:
    // в этом случае хвост виден сразу и нового пересечения от скролла уже не будет.
    $effect(() => {
        const el = listEl;
        const more = hasMore;
        const count = candidates.length;
        const busy = loadingCandidates || loadingMore;
        if (!assignOpen || !el || !more || busy || count === 0) return;

        const frame = requestAnimationFrame(() => {
            const maxScroll = el.scrollHeight - el.clientHeight;
            if (maxScroll <= 4 || maxScroll - el.scrollTop <= PREFETCH_PX) requestMore();
        });

        return () => cancelAnimationFrame(frame);
    });

    // При закрытии поиск сбрасывается, чтобы следующее открытие начиналось с первой страницы
    function resetSearch() {
        query = "";
        candidates = [];
        loadedPage = 0;
        hasMore = false;
        activeQuery = "";
        loadError = false;
    }

    async function assign(user: SongUser) {
        if (acting) return;
        acting = true;
        try {
            const updated = await joinSongRole(role.id, {actorUserId: user.id});
            onupdated?.(updated);
            assignOpen = false;
        } finally {
            acting = false;
        }
    }

    async function remove() {
        if (!member || acting) return;
        acting = true;
        try {
            const updated = await leaveSongRole(role.id, {actorUserId: member.id});
            onupdated?.(updated);
        } finally {
            acting = false;
        }
    }

    function getInitials(name: string): string {
        return name
            .split(" ")
            .map((part) => part[0])
            .join("")
            .toUpperCase()
            .slice(0, 2);
    }
</script>

{#if isVacant}
    {#if canAssign}
        <Popover.Root bind:open={assignOpen} onOpenChange={(open) => !open && resetSearch()}>
            <Popover.Trigger
                class="flex w-full items-center justify-between gap-3 rounded-lg bg-muted/50 p-3 text-left transition-colors hover:bg-muted cursor-pointer disabled:opacity-60"
                disabled={acting}
                aria-label={`Назначить на роль ${role.title}`}
            >
                <span class="flex items-center gap-3">
                    <Avatar.Root class="size-8">
                        <Avatar.Fallback class="text-xs bg-muted">
                            <User class="size-4"/>
                        </Avatar.Fallback>
                    </Avatar.Root>
                    <div>
                        <p class="text-sm font-medium">{role.title}</p>
                        <p class="text-xs text-muted-foreground">Свободно</p>
                    </div>
                </span>
                <Badge variant="ghost">Назначить</Badge>
            </Popover.Trigger>

            <Popover.Content align="end" class="w-72" aria-label={`Назначить на роль ${role.title}`}>
                <Command.Root shouldFilter={false}>
                    <Command.Input bind:value={query} placeholder="Поиск участника..."/>
                    <Command.List bind:ref={listEl}>
                        {#if loadingCandidates && candidates.length === 0}
                            {#each [0, 1, 2, 3] as item (item)}
                                <div class="flex items-center gap-2 px-2 py-1.5">
                                    <Skeleton class="size-6 rounded-full"/>
                                    <Skeleton class="h-4 w-24"/>
                                </div>
                            {/each}
                        {:else if candidates.length === 0}
                            <Command.Empty>
                                {#if loadError}
                                    Не удалось загрузить
                                {:else if query.trim()}
                                    Никого не нашли
                                {:else}
                                    Никого нельзя назначить
                                {/if}
                            </Command.Empty>
                        {:else}
                            {#each candidates as user (user.id)}
                                <Command.Item
                                    value={user.id}
                                    onSelect={() => assign(user)}
                                    disabled={acting}
                                >
                                    <Avatar.Root class="size-6">
                                        <Avatar.Image
                                            src={imageUrl(user.avatarUrl, {w: 64, h: 64, fit: "cover"})}
                                            alt={user.displayName}
                                        />
                                        <Avatar.Fallback class="text-xs">
                                            {getInitials(user.displayName)}
                                        </Avatar.Fallback>
                                    </Avatar.Root>
                                    <span class="truncate">{user.displayName}</span>
                                    {#if user.id === currentUser?.id}
                                        <Badge
                                            variant="ghost"
                                            class="ml-auto shrink-0"
                                        >
                                            вы
                                        </Badge>
                                    {/if}
                                </Command.Item>
                            {/each}
                        {/if}

                        {#if candidates.length > 0}
                            <!-- Хвост списка: цель автоподгрузки и индикатор ожидания.
                                 Высота постоянная, чтобы список не дёргался при подгрузке. -->
                            <div
                                bind:this={sentinelEl}
                                class="flex h-8 items-center justify-center"
                                aria-hidden="true"
                            >
                                {#if loadingMore || loadingCandidates}
                                    <span
                                        class="size-4 animate-spin rounded-full border border-muted-foreground/30 border-t-muted-foreground"
                                    ></span>
                                {/if}
                            </div>
                        {/if}
                    </Command.List>
                </Command.Root>
            </Popover.Content>
        </Popover.Root>
    {:else}
        <div
            class="flex w-full items-center justify-between gap-3 rounded-lg bg-muted/50 p-3 text-left cursor-default"
        >
            <span class="flex items-center gap-3">
                <Avatar.Root class="size-8">
                    <Avatar.Fallback class="text-xs bg-muted">
                        <User class="size-4"/>
                    </Avatar.Fallback>
                </Avatar.Root>
                <div>
                    <p class="text-sm font-medium">{role.title}</p>
                    <p class="text-xs text-muted-foreground">Свободно</p>
                </div>
            </span>
            <Badge variant="ghost">Свободно</Badge>
        </div>
    {/if}
{:else if member}
    {#if canRemoveMember}
        <Popover.Root>
            <Popover.Trigger
                class="flex w-full items-center justify-between gap-3 rounded-lg bg-muted/50 p-3 text-left transition-colors hover:bg-muted cursor-pointer disabled:opacity-60"
                disabled={acting}
                aria-label={`Управление ролью ${role.title}`}
            >
                <span class="flex items-center gap-3">
                    <Avatar.Root class="size-8">
                        <Avatar.Image
                            src={imageUrl(member.avatarUrl, {w: 64, h: 64, fit: "cover"})}
                            alt={member.displayName}
                        />
                        <Avatar.Fallback class="text-xs">
                            {getInitials(member.displayName)}
                        </Avatar.Fallback>
                    </Avatar.Root>
                    <div>
                        <p class="text-sm font-medium">{role.title}</p>
                        <p class="text-xs text-muted-foreground">{member.displayName}</p>
                    </div>
                </span>
                <Badge variant={isYou ? "ghost" : "default"}>
                    {isYou ? "Это вы" : "Занято"}
                </Badge>
            </Popover.Trigger>

            <Popover.Content align="end" class="w-64">
                <Popover.Header class="flex flex-row items-center gap-3">
                    <Avatar.Root class="size-9">
                        <Avatar.Image
                            src={imageUrl(member.avatarUrl, {w: 64, h: 64, fit: "cover"})}
                            alt={member.displayName}
                        />
                        <Avatar.Fallback>
                            {getInitials(member.displayName)}
                        </Avatar.Fallback>
                    </Avatar.Root>
                    <div class="flex flex-col gap-0.5">
                        <Popover.Title>{role.title}</Popover.Title>
                        <Popover.Description>{member.displayName}</Popover.Description>
                    </div>
                </Popover.Header>

                <Button
                    variant="destructive"
                    class="w-full"
                    onclick={remove}
                    disabled={acting}
                >
                    <LogOut/>
                    {isYou ? "Выйти" : "Снять с роли"}
                </Button>
            </Popover.Content>
        </Popover.Root>
    {:else}
        <div
            class="flex w-full items-center justify-between gap-3 rounded-lg bg-muted/50 p-3 text-left cursor-default"
        >
            <span class="flex items-center gap-3">
                <Avatar.Root class="size-8">
                    <Avatar.Image
                        src={imageUrl(member.avatarUrl, {w: 64, h: 64, fit: "cover"})}
                        alt={member.displayName}
                    />
                    <Avatar.Fallback class="text-xs">
                        {getInitials(member.displayName)}
                    </Avatar.Fallback>
                </Avatar.Root>
                <div>
                    <p class="text-sm font-medium">{role.title}</p>
                    <p class="text-xs text-muted-foreground">{member.displayName}</p>
                </div>
            </span>
            <Badge variant="default">Занято</Badge>
        </div>
    {/if}
{/if}
