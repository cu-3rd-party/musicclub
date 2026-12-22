<script lang="ts">
    import {Avatar, AvatarFallback, AvatarImage} from "$lib/components/ui/avatar";
    import {Badge} from "$lib/components/ui/badge";
    import {Button} from "$lib/components/ui/button";
    import {Separator, SeparatorWithLabel} from "$lib/components/ui/separator";
    import {authState} from "$lib/auth/store";
    import {Shield} from "@lucide/svelte";
    import * as Sheet from "$lib/components/ui/sheet";
    import {categorizePermissions, PermissionCategory, Permission} from "$lib/permissions/resolve";
    import * as Alert from "$lib/components/ui/alert";
    import {getMyAssignments, getMyRoadieAssignments} from "$lib/api/users";
    import type {SongRoleAssignment, ShortSongDto} from "$lib/songs/types";
    import {imageUrl} from "$lib/images";
    import SongRow from "$lib/components/songs/song-row.svelte";
    import {Skeleton} from "$lib/components/ui/skeleton";
    import {onMount} from "svelte";
    import {Input} from "$lib/components/ui/input";
    import {Label} from "$lib/components/ui/label";
    import {getYandexLogin, updateYandexLogin, type YandexLoginDto} from "$lib/api/yandex-login";
    import {getApiErrorMessage} from "$lib/api/errors";
    import {Check, X} from "@lucide/svelte";

    let error = $state<string | null>(null);
    let permissionsOpen = $state(false);
    let detailsOpen = $state(false);

    let assignments = $state<SongRoleAssignment[]>([]);
    let assignmentsLoading = $state(true);

    let roadieAssignments = $state<ShortSongDto[]>([]);
    let roadieAssignmentsLoading = $state(true);

    let yandexLogin = $state<YandexLoginDto | null>(null);
    let yandexLoginLoading = $state(true);
    let yandexLoginSaving = $state(false);
    let yandexLoginEdit = $state(false);
    let yandexLoginInput = $state("");
    let yandexLoginError = $state<string | null>(null);

    let user = $derived($authState.user);
    // Неукомплектованные песни показываются отдельно, в группы по составу не попадают
    let assignmentGroups = $derived([
        ...groupByLineup(assignments.filter((a) => a.isFull)),
        ...assignments.filter((a) => !a.isFull).map((a) => [a]),
    ]);

    const LINEUP_SIMILARITY_THRESHOLD = 0.75;

    const lineupOf = (a: SongRoleAssignment) => new Set<string>(a.participants.map((p) => p.id));

    // Общие участники двух составов относительно большего из них, например 4 из 5
    function lineupOverlapOf(a: Set<string>, b: Set<string>): {common: number; size: number} {
        let common = 0;
        for (const id of a) if (b.has(id)) common++;
        return {common, size: Math.max(a.size, b.size)};
    }

    function isSimilar(a: Set<string>, b: Set<string>): boolean {
        const {common, size} = lineupOverlapOf(a, b);
        return size === 0 || common / size >= LINEUP_SIMILARITY_THRESHOLD;
    }

    // Объединяет песни в группы транзитивно: если А похожа на Б, а Б на В, то А, Б и В в одной группе,
    // даже если А и В между собой непохожи
    function groupByLineup(items: SongRoleAssignment[]): SongRoleAssignment[][] {
        const lineups = items.map(lineupOf);
        const parent = items.map((_, i) => i);
        const find = (i: number): number => (parent[i] === i ? i : (parent[i] = find(parent[i])));

        for (let i = 0; i < items.length; i++) {
            for (let j = i + 1; j < items.length; j++) {
                if (isSimilar(lineups[i], lineups[j])) {
                    parent[find(i)] = find(j);
                }
            }
        }

        const groups: Record<number, SongRoleAssignment[]> = {};
        items.forEach((a, i) => {
            (groups[find(i)] ??= []).push(a);
        });
        return Object.values(groups);
    }

    // Наименьшая похожесть в группе: у каждой песни берём самую похожую соседку, из них — худшую.
    // "4/5" значит, что каждая песня делит минимум 4 из 5 участников с какой-то другой песней группы
    function lineupOverlap(group: SongRoleAssignment[]): string {
        const lineups = group.map(lineupOf);
        let worst = {common: 1, size: 1};
        lineups.forEach((l, i) => {
            let best = {common: 0, size: 1};
            lineups.forEach((other, j) => {
                if (i === j) return;
                const o = lineupOverlapOf(l, other);
                if (o.common / o.size > best.common / best.size) best = o;
            });
            if (best.common / best.size < worst.common / worst.size) worst = best;
        });
        return `${worst.common}/${worst.size}`;
    }
    let permissionCategory = $derived($authState.user ? categorizePermissions($authState.user.permissions) : PermissionCategory.None);
    let hasRoadieManage = $derived(user?.permissions?.includes(Permission.RoadieManage) ?? false);

    function formatDate(dateString: string): string {
        if (typeof dateString == "undefined") {
            return "???";
        }
        try {
            return new Date(dateString).toLocaleDateString("ru-RU", {
                year: "numeric",
                month: "long",
                day: "numeric",
            });
        } catch {
            return dateString;
        }
    }

    function formatDateTime(dateString: string): string {
        try {
            return new Date(dateString).toLocaleString("ru-RU", {
                year: "numeric",
                month: "long",
                day: "numeric",
                hour: "2-digit",
                minute: "2-digit",
            });
        } catch {
            return dateString;
        }
    }

    function getInitials(name: string | undefined): string {
        if (!name) return "?";
        const parts = name.trim().split(/\s+/);
        if (parts.length === 1) return parts[0].charAt(0).toUpperCase();
        return (parts[0].charAt(0) + parts[parts.length - 1].charAt(0)).toUpperCase();
    }

    onMount(async () => {
        getMyAssignments()
            .then((data) => { assignments = data; })
            .catch((err) => console.error(err))
            .finally(() => { assignmentsLoading = false; });

        if (hasRoadieManage) {
            getMyRoadieAssignments()
                .then((data) => { roadieAssignments = data; })
                .catch((err) => console.error(err))
                .finally(() => { roadieAssignmentsLoading = false; });
        } else {
            roadieAssignmentsLoading = false;
        }

        loadYandexLogin();
    });

    async function loadYandexLogin() {
        yandexLoginLoading = true;
        try {
            yandexLogin = await getYandexLogin();
        } catch (err) {
            console.error("Failed to load YandexLogin:", err);
            yandexLoginError = "Не удалось загрузить логин";
        } finally {
            yandexLoginLoading = false;
        }
    }

    async function saveYandexLogin() {
        yandexLoginSaving = true;
        yandexLoginError = null;
        try {
            const result = await updateYandexLogin(yandexLoginInput.trim() || null);
            yandexLogin = result;
            yandexLoginEdit = false;
        } catch (err) {
            console.error("Failed to update YandexLogin:", err);
            yandexLoginError = getApiErrorMessage(err, "Не удалось сохранить логин");
        } finally {
            yandexLoginSaving = false;
        }
    }

    function cancelEdit() {
        yandexLoginInput = yandexLogin?.yandexLogin ?? "";
        yandexLoginEdit = false;
        yandexLoginError = null;
    }

    function startEdit() {
        yandexLoginInput = yandexLogin?.yandexLogin ?? "";
        yandexLoginEdit = true;
    }

</script>

<div class="space-y-8 p-4">
    {#if error}
        <Alert.Root variant="destructive">
            <Alert.Description>{error}</Alert.Description>
        </Alert.Root>
    {/if}
    <section class="flex items-start justify-between gap-4">
        <div class="flex min-w-0 items-center gap-4">
            <Avatar class="size-16">
                {#if user?.avatarUrl}
                    <AvatarImage
                        src={imageUrl(user?.avatarUrl, {w: 192, h: 192, fit: "cover"})}
                        alt={user?.displayName}
                    />
                {/if}

                <AvatarFallback class="text-lg">
                    {getInitials(user?.displayName)}
                </AvatarFallback>
            </Avatar>

            <div class="min-w-0">
                <h1 class="truncate text-2xl font-semibold tracking-tight">
                    {user?.displayName ?? "Без имени"}
                </h1>

                <p class="truncate text-sm text-muted-foreground">
                    @{user?.username}
                </p>
            </div>
        </div>
    </section>

    <Separator />

    <section class="space-y-1">
        <h2 class="text-sm font-medium text-muted-foreground">
            Аккаунт
        </h2>

        <Button
            variant="ghost"
            onclick={() => (permissionsOpen = true)}
            disabled={!user?.permissions?.length}
        >
            <span class="flex items-center gap-3">
                <Shield class="size-5 text-muted-foreground" />
                <span class="text-sm font-medium">{permissionCategory} доступы</span>
            </span>
        </Button>
    </section>

    <SeparatorWithLabel>Яндекс.Почта</SeparatorWithLabel>

    <section class="space-y-3">
        {#if yandexLoginLoading}
            <div class="flex items-center gap-3 py-2">
                <Skeleton class="h-10 w-full" />
            </div>
        {:else}
            <div class="rounded-lg border bg-card p-4">
                {#if yandexLoginEdit}
                    <div class="space-y-3">
                        <div>
                            <Label for="yandex-login-input">
                                Логин Яндекса (без @edu.centraluniversity.ru)
                            </Label>
                            <p class="text-xs text-muted-foreground mt-1">
                                Укажите ваш логин из корпоративной почты @edu.centraluniversity.ru
                            </p>
                        </div>
                        <div class="flex gap-2">
                            <Input
                                id="yandex-login-input"
                                bind:value={yandexLoginInput}
                                placeholder="ivan.ivanov"
                                class="flex-1"
                                onkeydown={(e) => {
                                    if (e.key === "Enter") saveYandexLogin();
                                    if (e.key === "Escape") cancelEdit();
                                }}
                            />
                            <Button
                                size="sm"
                                onclick={saveYandexLogin}
                                disabled={yandexLoginSaving}
                            >
                                {#if yandexLoginSaving}
                                    <span class="animate-spin mr-2">⏳</span>
                                {:else}
                                    <Check class="size-4 mr-2" />
                                {/if}
                                Сохранить
                            </Button>
                            <Button
                                size="sm"
                                variant="outline"
                                onclick={cancelEdit}
                                disabled={yandexLoginSaving}
                            >
                                <X class="size-4 mr-2" />
                                Отмена
                            </Button>
                        </div>
                        {#if yandexLoginError}
                            <p class="text-sm text-destructive">{yandexLoginError}</p>
                        {/if}
                    </div>
                {:else}
                    <div class="flex items-center justify-between">
                        <div class="space-y-1">
                            {#if yandexLogin?.hasYandexLogin}
                                <p class="text-sm font-medium">
                                    {yandexLogin.yandexLogin}@edu.centraluniversity.ru
                                </p>
                                <p class="text-xs text-muted-foreground">
                                    Яндекс.Почта для календаря
                                </p>
                            {:else}
                                <p class="text-sm font-medium text-muted-foreground">
                                    Не указана
                                </p>
                                <p class="text-xs text-muted-foreground">
                                    Укажите почту для проверки доступности
                                </p>
                            {/if}
                        </div>
                        <Button
                            size="sm"
                            variant={yandexLogin?.hasYandexLogin ? "outline" : "default"}
                            onclick={startEdit}
                        >
                            {yandexLogin?.hasYandexLogin ? "Изменить" : "Указать"}
                        </Button>
                    </div>
                {/if}
            </div>
        {/if}
    </section>

    <SeparatorWithLabel>Мои роли</SeparatorWithLabel>

    <section class="space-y-3">

        {#if assignmentsLoading}
            <div class="space-y-3">
                {#each Array.from({length: 3}, (_, i) => i) as i (i)}
                    <div class="flex items-center gap-3 py-2">
                        <Skeleton class="size-10 shrink-0 rounded-full" />
                        <div class="flex-1 space-y-2">
                            <Skeleton class="h-4 w-1/3" />
                            <Skeleton class="h-3 w-1/4" />
                        </div>
                    </div>
                {/each}
            </div>
        {:else if assignments.length === 0}
            <p class="text-sm text-muted-foreground py-2">Нет назначенных ролей</p>
        {:else}
            <div class="flex flex-col gap-3">
                {#each assignmentGroups as group (group[0].roleAssignmentId)}
                    <div class={group.length > 1 ? "rounded-lg border bg-card px-3 py-2" : ""}>
                        {#if group.length > 1}
                            <p class="text-xs text-muted-foreground pb-1">
                                Схожесть состава: {lineupOverlap(group)}
                            </p>
                        {/if}
                        <div class="flex flex-col">
                            {#each group as assignment (assignment.roleAssignmentId)}
                                <SongRow
                                    songId={assignment.song.id}
                                    title={assignment.song.title}
                                    artist={assignment.song.artist}
                                    imageUrl={assignment.song.thumbnailUrl}
                                    roleTitle={assignment.title}
                                />
                            {/each}
                        </div>
                    </div>
                {/each}
            </div>
        {/if}
    </section>

    {#if hasRoadieManage}
    <SeparatorWithLabel>Роуди</SeparatorWithLabel>

    <section class="space-y-3">

        {#if roadieAssignmentsLoading}
            <div class="space-y-3">
                {#each Array.from({length: 3}, (_, i) => i) as i (i)}
                    <div class="flex items-center gap-3 py-2">
                        <Skeleton class="size-10 shrink-0 rounded-full" />
                        <div class="flex-1 space-y-2">
                            <Skeleton class="h-4 w-1/3" />
                            <Skeleton class="h-3 w-1/4" />
                        </div>
                    </div>
                {/each}
            </div>
        {:else if roadieAssignments.length === 0}
            <p class="text-sm text-muted-foreground py-2">Вы пока не роуди ни одной песни</p>
        {:else}
            <div class="flex flex-col">
                {#each roadieAssignments as song (song.id)}
                    <SongRow
                        songId={song.id}
                        title={song.title}
                        artist={song.artist}
                        imageUrl={song.thumbnailUrl}
                    />
                {/each}
            </div>
        {/if}
    </section>
    {/if}

<!--    <section class="space-y-4">-->
<!--        <h2 class="text-sm font-medium text-muted-foreground">-->
<!--            Приватность-->
<!--        </h2>-->

<!--        <div class="flex items-center justify-between gap-4">-->
<!--            <div class="space-y-0.5">-->
<!--                <p class="text-sm font-medium">Разрешить добавлять меня на роли</p>-->
<!--                <p class="text-xs text-muted-foreground">-->
<!--                    Другие участники смогут назначать вас на роли в песнях без вашего участия-->
<!--                </p>-->
<!--            </div>-->
<!--            <Switch-->
<!--                checked={preferences.allowAdding}-->
<!--                disabled={preferencesLoading}-->
<!--                onCheckedChange={(checked) => togglePreference("allowAdding", checked)}-->
<!--            />-->
<!--        </div>-->

<!--        <div class="flex items-center justify-between gap-4">-->
<!--            <div class="space-y-0.5">-->
<!--                <p class="text-sm font-medium">Разрешить снимать меня с ролей</p>-->
<!--                <p class="text-xs text-muted-foreground">-->
<!--                    Другие участники смогут убирать вас с ролей в песнях без вашего участия-->
<!--                </p>-->
<!--            </div>-->
<!--            <Switch-->
<!--                checked={preferences.allowRemoving}-->
<!--                disabled={preferencesLoading}-->
<!--                onCheckedChange={(checked) => togglePreference("allowRemoving", checked)}-->
<!--            />-->
<!--        </div>-->
<!--    </section>-->

<!--    <Separator />-->

<!--    <section>-->
<!--        <Button-->
<!--            variant="destructive"-->
<!--            class="w-full sm:w-auto"-->
<!--            onclick={handleLogout}-->
<!--            disabled={loggingOut}-->
<!--        >-->
<!--            <LogOut class="mr-2 size-4" />-->
<!--            {loggingOut ? "Выход..." : "Выйти из аккаунта"}-->
<!--        </Button>-->
<!--    </section>-->
</div>

<!-- Метаданные аккаунта — в шторке, не на основной странице -->
<Sheet.Root bind:open={detailsOpen}>
    <Sheet.Content side="right" class="w-full sm:max-w-md">
        <Sheet.Header>
            <Sheet.Title>Данные аккаунта</Sheet.Title>
            <Sheet.Description>
                Техническая информация об аккаунте.
            </Sheet.Description>
        </Sheet.Header>

        <div class="mt-6 space-y-5">
            <div class="space-y-1">
                <p class="text-sm text-muted-foreground">Имя пользователя</p>
                <p class="font-medium">@{user?.username}</p>
            </div>

            <Separator />

            <div class="space-y-1">
                <p class="text-sm text-muted-foreground">Регистрация</p>
                <p class="font-medium">{user?.createdAt ? formatDate(user?.createdAt) : "???"}</p>
            </div>

            {#if user?.lastLoginAt}
                <Separator />

                <div class="space-y-1">
                    <p class="text-sm text-muted-foreground">Последний вход</p>
                    <p class="font-medium">{formatDateTime(user?.lastLoginAt)}</p>
                </div>
            {/if}

            <Separator />

            <div class="space-y-1">
                <p class="text-sm text-muted-foreground">Последнее обновление</p>
                <p class="font-medium">{user?.updatedAt ? formatDateTime(user?.updatedAt) : "???"}</p>
            </div>
        </div>
    </Sheet.Content>
</Sheet.Root>

<!-- Права — второстепенная информация -->
<Sheet.Root bind:open={permissionsOpen}>
    <Sheet.Content side="right" class="w-full sm:max-w-md">
        <Sheet.Header>
            <Sheet.Title>Права доступа</Sheet.Title>
            <Sheet.Description>
                Права, выданные этому аккаунту.
            </Sheet.Description>
        </Sheet.Header>

        <div class="mt-6 flex flex-wrap gap-2">
            {#each user?.permissions ?? [] as permission (permission)}
                <Badge variant="outline" class="font-mono text-xs">
                    {permission}
                </Badge>
            {/each}
        </div>
    </Sheet.Content>
</Sheet.Root>
