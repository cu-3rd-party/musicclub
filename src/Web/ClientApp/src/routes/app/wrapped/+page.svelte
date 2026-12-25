<script lang="ts">
    import {onMount} from "svelte";
    import {goto} from "$app/navigation";
    import {resolve} from "$app/paths";
    import {Avatar, AvatarFallback, AvatarImage} from "$lib/components/ui/avatar";
    import CountUp from "$lib/components/bits/count-up.svelte";
    import {stories} from "$lib/recap/stories";
    import "$lib/recap/stories.css";
    import RehearsalHours from "$lib/components/recap/rehearsal-hours.svelte";
    import {getClubRecap, getMyRecap, type RecapClub, type RecapMe} from "$lib/api/recap";
    import {authState} from "$lib/auth/store";
    import {motionMode} from "$lib/recap/motion";
    import {reveal} from "$lib/recap/reveal";
    import {imageUrl} from "$lib/images";
    import {getApiErrorMessage} from "$lib/api/errors";
    import {Skeleton} from "$lib/components/ui/skeleton";
    import PeopleGraph from "$lib/components/recap/people-graph.svelte";

    const WEEKDAYS = ["воскресенье", "понедельник", "вторник", "среда", "четверг", "пятница", "суббота"];
    const MONTHS = ["янв", "фев", "мар", "апр", "май", "июн", "июл", "авг", "сен", "окт", "ноя", "дек"];

    let year = $state(new Date().getUTCFullYear());
    let me = $state<RecapMe | null>(null);
    let club = $state<RecapClub | null>(null);
    let loading = $state(false);
    // Доступ решает профиль (allowlist на бэкенде). До монтирования ничего не рисуем: SSR-разметки
    // нет, поэтому у закрытого пользователя страница не мигает заглушкой перед редиректом.
    let ready = $state(false);
    let recapAllowed = $state(false);
    let error = $state<string | null>(null);
    let counters = $state(false);
    let effects = $state(false);

    const roles = $derived(me?.rolesTop ?? []);
    const copilots = $derived(me?.copilotsTop ?? []);
    const isNewcomer = $derived(me !== null && me.songsTotal === 0);
    const initials = $derived((me?.displayName ?? "?").trim().slice(0, 1).toUpperCase());
    const hasRoadie = $derived((me?.roadieAccepted ?? 0) > 0 || (me?.roadieCreated ?? 0) > 0);
    const topRoleSongs = $derived(roles.length > 0 ? roles[0].songs : 1);
    const monthMax = $derived(Math.max(1, ...(club?.months.map((m) => m.count) ?? [1])));
    const busiestBookingDays = $derived(
        (club?.bookingsByWeekday ?? [])
            .slice()
            .sort((a, b) => b.count - a.count)
            .slice(0, 2),
    );
    const rehearsals = $derived(club?.rehearsals ?? null);
    const rehearsalMonthMax = $derived(Math.max(1, ...(rehearsals?.months.map((m) => m.count) ?? [1])));
    const rehearsalWeekdayMax = $derived(Math.max(1, ...(rehearsals?.weekdays.map((d) => d.count) ?? [1])));

    onMount(() => {
        recapAllowed = $authState.user?.recapAllowed === true;
        ready = true;

        // Рекап закрыт allowlist'ом: ни данных, ни заглушки — сразу на профиль.
        if (!recapAllowed) {
            void goto(resolve("/app/profile"));
            return;
        }

        year = new Date().getUTCFullYear();
        const mode = motionMode();
        counters = mode.counters;
        effects = mode.effects;
        loading = true;
        void load();
    });

    async function load(): Promise<void> {
        loading = true;
        error = null;
        try {
            const [mine, common] = await Promise.all([getMyRecap(year), getClubRecap(year)]);
            if (mine.year !== year || common.year !== year) {
                throw new Error("Сервер вернул итоги за другой год");
            }
            me = mine;
            club = common;
        } catch (err) {
            error = getApiErrorMessage(err, "Не удалось загрузить рекап");
        } finally {
            loading = false;
        }
    }

    function songsWord(count: number): string {
        const mod10 = count % 10;
        const mod100 = count % 100;
        if (mod10 === 1 && mod100 !== 11) return "песня";
        if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return "песни";
        return "песен";
    }

    function hoursWord(count: number): string {
        const value = Math.round(count);
        const mod10 = value % 10;
        const mod100 = value % 100;
        if (mod10 === 1 && mod100 !== 11) return "час";
        if (mod10 >= 2 && mod10 <= 4 && (mod100 < 12 || mod100 > 14)) return "часа";
        return "часов";
    }

    function formatDay(iso: string): string {
        const date = new Date(iso);
        if (Number.isNaN(date.getTime())) return "";
        return new Intl.DateTimeFormat("ru-RU", {day: "numeric", month: "long", year: "numeric"}).format(date);
    }
</script>

<svelte:head>
    <title>Рекап {year} · Музклуб</title>
</svelte:head>

<div use:stories class="mc26 recap-root bg-background text-foreground snap-y snap-proximity h-full overflow-y-auto">
    <div class="mc-track">
        {#if !ready || !recapAllowed}
            <!-- Рекап недоступен (или страница ещё не смонтирована): ничего не показываем -->
        {:else if loading}
            <section class="recap-screen snap-start">
                <div class="w-full space-y-4">
                    <h1 class="text-4xl font-semibold tracking-tight">Рекап {year}</h1>
                    <Skeleton class="h-4 w-24"/>
                    <Skeleton class="h-12 w-40"/>
                    <Skeleton class="h-4 w-56"/>
                </div>
            </section>
        {:else if error}
            <section class="recap-screen snap-start">
                <div class="space-y-3 text-center">
                    <p class="text-muted-foreground text-sm">{error}</p>
                    <button class="border-border hover:bg-secondary rounded-lg border px-4 py-2 text-sm"
                            onclick={() => void load()}>
                        Повторить
                    </button>
                </div>
            </section>
        {:else if me && club}
            <!-- Личные экраны -->
            <section class="recap-screen snap-start mc-cover">
                    <div class="mc-art" aria-hidden="true"><div class="mc-year"><b>{String(year).slice(0,2)}</b><b>{String(year).slice(2)}</b><i></i></div></div>
                <div class="flex w-full flex-col items-start gap-6">
                    <p class="mc-brand">МузКлуб <i></i> Итоги {year}</p>
                    <div class="flex items-center gap-3">
                        <Avatar class="size-11">
                            <AvatarImage src={imageUrl(me.avatarUrl, {w: 96, h: 96, fit: "cover"})} alt=""/>
                            <AvatarFallback>{initials}</AvatarFallback>
                        </Avatar>
                        <div>
                            <p class="text-sm font-medium">{me.displayName}</p>
                            {#if me.firstYear}
                                <p class="text-muted-foreground text-xs">в клубе с {me.firstYear}</p>
                            {/if}
                        </div>
                    </div>
                    <div class="recap-hero">
                        <h1>Твой год</h1>
                    </div>
                    <p class="text-muted-foreground max-w-[22rem] text-sm">
                        Твои песни, люди и репетиции.
                    </p>
                    <p class="text-muted-foreground text-xs">Листай вниз ↓</p>
                </div>
            </section>

            {#if isNewcomer}
                <section class="recap-screen snap-start mc-new">
                    <div class="mc-art" aria-hidden="true"></div>
                    <div class="recap-reveal space-y-4" use:reveal={{disabled: !effects}}>
                        <h2 class="text-2xl font-semibold tracking-tight">Ты пока не в составе</h2>
                        <p class="text-muted-foreground text-sm">
                            Возьми первую песню — и следующий рекап будет твоим.
                        </p>
                        <button class="bg-primary text-primary-foreground rounded-lg px-4 py-2 text-sm"
                                onclick={() => void goto("/app/songs")}>
                            Выбрать песню
                        </button>
                    </div>
                </section>
            {:else}
                <section class="recap-screen snap-start mc-songs">
                    <div class="mc-art" aria-hidden="true"><div class="mc-album"><i></i><b>МузКлуб ЦУ</b></div></div>
                    <div class="recap-reveal space-y-3" use:reveal={{disabled: !effects}}>
                        <p class="text-muted-foreground text-xs tracking-[0.2em] uppercase">песни</p>
                        <div class="recap-hero items-end gap-3">
                            {#if counters}
                                <CountUp to={me.songsTotal} duration={1.1} className="recap-number"/>
                            {:else}
                                <span class="recap-number">{me.songsTotal}</span>
                            {/if}
                            <span class="text-muted-foreground pb-2 text-sm">
                                {songsWord(me.songsTotal)} в твоём репертуаре
                            </span>
                        </div>
                        {#if me.songsNewThisYear > 0}
                            <p class="text-muted-foreground text-sm">+{me.songsNewThisYear} появились в {year}</p>
                        {/if}
                    </div>
                </section>

                {#if roles.length > 0}
                    <section class="recap-screen snap-start mc-roles">
                    <div class="mc-art" aria-hidden="true"><div class="mc-wave"></div></div>
                        <div class="recap-reveal w-full space-y-5" use:reveal={{disabled: !effects}}>
                            <p class="text-muted-foreground text-xs tracking-[0.2em] uppercase">твои роли</p>
                            <ul class="space-y-3">
                                {#each roles as role (role.role)}
                                    <li class="space-y-1.5">
                                        <div class="flex items-baseline justify-between text-sm">
                                            <span>{role.role}</span>
                                            <span class="text-muted-foreground tabular-nums">{role.songs}</span>
                                        </div>
                                        <div class="bg-border h-px w-full">
                                            <div class="bg-foreground/70 h-px"
                                                 style={`width:${Math.round((role.songs / topRoleSongs) * 100)}%`}></div>
                                        </div>
                                    </li>
                                {/each}
                            </ul>
                            {#if me.rolesDistinct > roles.length}
                                <p class="text-muted-foreground text-xs">всего разных ролей: {me.rolesDistinct}</p>
                            {/if}
                        </div>
                    </section>
                {/if}

                {#if copilots.length > 0}
                    <section class="recap-screen snap-start mc-people">
                    <div class="mc-art" aria-hidden="true"><div class="mc-pic"><i></i></div></div>
                        <div class="recap-reveal w-full space-y-5" use:reveal={{disabled: !effects}}>
                            <p class="text-muted-foreground text-xs tracking-[0.2em] uppercase">с кем играешь</p>
                            <ul class="space-y-3">
                                {#each copilots as copilot (copilot.userId)}
                                    <li class="flex items-center gap-3">
                                        <Avatar class="size-9">
                                            <AvatarImage src={imageUrl(copilot.avatarUrl, {w: 96, h: 96, fit: "cover"})} alt=""/>
                                            <AvatarFallback>{copilot.displayName.slice(0, 1).toUpperCase()}</AvatarFallback>
                                        </Avatar>
                                        <span class="flex-1 text-sm">{copilot.displayName}</span>
                                        <span class="text-muted-foreground text-sm tabular-nums">{copilot.sharedSongs}</span>
                                    </li>
                                {/each}
                            </ul>
                            <p class="text-muted-foreground text-xs">всего соигроков: {me.copilotsTotal}</p>
                        </div>
                    </section>
                {/if}

                {#if hasRoadie}
                    <section class="recap-screen snap-start mc-roadie">
                    <div class="mc-art" aria-hidden="true"><div class="mc-tickets"><b>ROADIE</b><i></i></div></div>
                        <div class="recap-reveal w-full space-y-4" use:reveal={{disabled: !effects}}>
                            <p class="text-muted-foreground text-xs tracking-[0.2em] uppercase">роуди</p>
                            <div class="flex gap-10">
                                <div>
                                    <p class="recap-number-sm">{me.roadieAccepted}</p>
                                    <p class="text-muted-foreground text-xs">принял заявок</p>
                                </div>
                                <div>
                                    <p class="recap-number-sm">{me.roadieCreated}</p>
                                    <p class="text-muted-foreground text-xs">попросил помощи</p>
                                </div>
                            </div>
                        </div>
                    </section>
                {/if}

                {#if me.rehearsals}
                    <section class="recap-screen snap-start mc-practice">
                    <div class="mc-art" aria-hidden="true"><div class="mc-tape"><b>REC ● {year}</b></div></div>
                        <div class="recap-reveal w-full space-y-3" use:reveal={{disabled: !effects}}>
                            <p class="text-muted-foreground text-xs tracking-[0.2em] uppercase">репетиции твоих песен</p>
                            <div class="recap-hero items-end gap-3">
                                {#if counters}
                                    <CountUp to={me.rehearsals.rehearsals} duration={1.1} className="recap-number"/>
                                {:else}
                                    <span class="recap-number">{me.rehearsals.rehearsals}</span>
                                {/if}
                                <span class="text-muted-foreground pb-2 text-sm">раз в зале</span>
                            </div>
                            <p class="text-muted-foreground text-sm">
                                {me.rehearsals.songs} {songsWord(me.rehearsals.songs)} твоего состава репетировали
                            </p>
                            {#if me.rehearsals.topSongTitle}
                                <p class="text-sm">
                                    чаще всех — {me.rehearsals.topSongTitle}
                                    <span class="text-muted-foreground">· {me.rehearsals.topSongRehearsals} раз</span>
                                </p>
                            {/if}
                            <RehearsalHours byHour={me.rehearsals.byHour}
                                            peakHour={me.rehearsals.peakHour}
                                            total={me.rehearsals.rehearsals}/>
                        </div>
                    </section>
                {/if}

                {#if me.debutSong}
                    <section class="recap-screen snap-start mc-debut">
                    <div class="mc-art" aria-hidden="true"><div class="mc-pic"><i></i></div></div>
                        <div class="recap-reveal w-full space-y-2" use:reveal={{disabled: !effects}}>
                            <p class="text-muted-foreground text-xs tracking-[0.2em] uppercase">премьера года</p>
                            <p class="text-xl font-medium">{me.debutSong.title}</p>
                            <p class="text-muted-foreground text-sm">{me.debutSong.artist}</p>
                            <p class="text-muted-foreground text-xs">состав из {me.debutSong.people} человек</p>
                        </div>
                    </section>
                {/if}

                {#if me.rankTopPercent}
                    <section class="recap-screen snap-start mc-rank">
                    <div class="mc-art" aria-hidden="true"><div class="mc-star"></div></div>
                        <div class="recap-reveal space-y-3" use:reveal={{disabled: !effects}}>
                            <p class="text-muted-foreground text-xs tracking-[0.2em] uppercase">место в клубе</p>
                            <div class="recap-hero items-end gap-2">
                                <span class="text-muted-foreground pb-2 text-sm">топ-</span>
                                {#if counters}
                                    <CountUp to={me.rankTopPercent} duration={0.9} suffix="%"
                                             className="recap-number"/>
                                {:else}
                                    <span class="recap-number">{me.rankTopPercent}%</span>
                                {/if}
                            </div>
                            <p class="text-muted-foreground text-sm">по числу песен среди всех участников</p>
                        </div>
                    </section>
                {/if}
            {/if}

            <!-- Клубная сводка -->
            <div class="mc-club">
                <div class="recap-reveal mb-8 space-y-2" use:reveal={{disabled: !effects}}>
                    <p class="text-muted-foreground text-xs tracking-[0.2em] uppercase">МузКлуб ✳ {year}</p>
                    <h2 class="text-2xl font-semibold tracking-tight">Год клуба</h2>
                </div>

                <dl class="recap-card recap-reveal grid grid-cols-2 gap-4" use:reveal={{disabled: !effects}}>
                    <div>
                        <dt class="text-muted-foreground text-xs">песен за год</dt>
                        <dd class="recap-number-sm">{club.totals.songsInYear}</dd>
                    </div>
                    <div>
                        <dt class="text-muted-foreground text-xs">песен всего</dt>
                        <dd class="recap-number-sm">{club.totals.songsTotal}</dd>
                    </div>
                    <div>
                        <dt class="text-muted-foreground text-xs">новых участников</dt>
                        <dd class="recap-number-sm">{club.totals.newMembers}</dd>
                    </div>
                    <div>
                        <dt class="text-muted-foreground text-xs">назначений ролей</dt>
                        <dd class="recap-number-sm">{club.totals.assignments}</dd>
                    </div>
                    <div>
                        <dt class="text-muted-foreground text-xs">роуди-заявок</dt>
                        <dd class="recap-number-sm">{club.totals.roadieAccepted}/{club.totals.roadieCreated}</dd>
                    </div>
                    <div>
                        <dt class="text-muted-foreground text-xs">репетиций в зале</dt>
                        <dd class="recap-number-sm">{club.totals.rehearsals}</dd>
                    </div>
                    <div>
                        <dt class="text-muted-foreground text-xs">броней через бота</dt>
                        <dd class="recap-number-sm">{club.totals.bookings}</dd>
                    </div>
                </dl>

                {#if busiestBookingDays.length > 0}
                    <p class="text-muted-foreground recap-reveal mt-3 text-xs" use:reveal={{disabled: !effects}}>
                        чаще всего бронировали: {busiestBookingDays.map((d) => `${WEEKDAYS[d.weekday]} ${d.count}`).join(" · ")}
                    </p>
                {/if}

                <PeopleGraph graph={club.peopleGraph} viewerId={$authState.user?.id}/>

                <div class="recap-card recap-reveal mt-8" use:reveal={{disabled: !effects}}>
                    <p class="text-muted-foreground mb-3 text-xs">песни по месяцам</p>
                    <ol class="mc-months" aria-label="Количество песен по месяцам">
                        {#each club.months as month (month.month)}
                            <li>
                                <span>{MONTHS[month.month - 1]}</span>
                                <div style={`height:${(month.count / monthMax) * 100}%`}>
                                    <b>{month.count}</b>
                                </div>
                            </li>
                        {/each}
                    </ol>
                </div>

                {#if club.topArtists.length > 0}
                    <div class="recap-card recap-reveal mt-8" use:reveal={{disabled: !effects}}>
                        <p class="text-muted-foreground mb-3 text-xs">топ-артисты</p>
                        <ol class="space-y-2">
                            {#each club.topArtists as artist, index (artist.artist)}
                                <li class="flex items-baseline justify-between text-sm">
                                    <span><span class="text-muted-foreground mr-2 tabular-nums">{index + 1}</span>{artist.artist}</span>
                                    <span class="text-muted-foreground tabular-nums">{artist.songs}</span>
                                </li>
                            {/each}
                        </ol>
                    </div>
                {/if}

                {#if club.biggestLineups.length > 0}
                    <div class="recap-card recap-reveal mt-8" use:reveal={{disabled: !effects}}>
                        <p class="text-muted-foreground mb-3 text-xs">самые большие составы</p>
                        <ol class="space-y-4">
                            {#each club.biggestLineups as lineup (lineup.songId)}
                                <li class="space-y-1">
                                    <div class="flex items-baseline justify-between gap-3 text-sm">
                                        <span class="truncate">{lineup.title}</span>
                                        <span class="text-muted-foreground shrink-0 tabular-nums">{lineup.people}</span>
                                    </div>
                                    <p class="text-muted-foreground text-xs">{lineup.artist}</p>
                                    {#if lineup.members.length > 0}
                                        <p class="text-muted-foreground/80 text-xs">{lineup.members.join(" · ")}</p>
                                    {/if}
                                </li>
                            {/each}
                        </ol>
                    </div>
                {/if}

                {#if club.rolesYear.length > 0}
                    <div class="recap-card recap-reveal mt-8" use:reveal={{disabled: !effects}}>
                        <p class="text-muted-foreground mb-3 text-xs">роли года</p>
                        <ul class="space-y-2">
                            {#each club.rolesYear as role (role.role)}
                                <li class="flex items-baseline justify-between text-sm">
                                    <span>{role.role}</span>
                                    <span class="text-muted-foreground tabular-nums">{role.assignments}</span>
                                </li>
                            {/each}
                        </ul>
                    </div>
                {/if}

                {#if club.orchestraPerson}
                    <div class="recap-card recap-reveal mt-8" use:reveal={{disabled: !effects}}>
                        <p class="text-muted-foreground mb-2 text-xs">человек-оркестр</p>
                        <p class="text-sm">{club.orchestraPerson.displayName}</p>
                        <p class="text-muted-foreground text-xs">
                            {club.orchestraPerson.roles} ролей в {club.orchestraPerson.songs} песнях
                        </p>
                    </div>
                {/if}

                {#if club.roadieOfYear}
                    <div class="recap-card recap-reveal mt-8" use:reveal={{disabled: !effects}}>
                        <p class="text-muted-foreground mb-2 text-xs">роуди года</p>
                        <p class="text-sm">{club.roadieOfYear.displayName}</p>
                        <p class="text-muted-foreground text-xs">принял {club.roadieOfYear.accepted} заявок</p>
                    </div>
                {/if}

                {#if rehearsals}
                    <div class="recap-card recap-reveal mt-8" use:reveal={{disabled: !effects}}>
                        <p class="text-muted-foreground text-xs">репетиции года</p>
                        <div class="mt-3 flex items-end gap-7">
                            <div>
                                <p class="recap-number-sm">{rehearsals.total}</p>
                                <p class="text-muted-foreground text-xs">репетиций</p>
                            </div>
                            <div>
                                <p class="recap-number-sm">{Math.round(rehearsals.hours)}</p>
                                <p class="text-muted-foreground text-xs">{hoursWord(rehearsals.hours)} в зале</p>
                            </div>
                            <div>
                                <p class="recap-number-sm">{rehearsals.songs}</p>
                                <p class="text-muted-foreground text-xs">{songsWord(rehearsals.songs)} в работе</p>
                            </div>
                        </div>
                        <div class="mt-5 flex h-20 items-end gap-1.5">
                            {#each rehearsals.months as month (month.month)}
                                <div class="bg-foreground/70 flex-1"
                                     style={`height:${Math.max(1, Math.round((month.count / rehearsalMonthMax) * 100))}%`}></div>
                            {/each}
                        </div>
                        <div class="mt-1 flex gap-1.5">
                            {#each rehearsals.months as month (month.month)}
                                <span class="text-muted-foreground flex-1 text-center text-[0.6rem]">{MONTHS[month.month - 1]}</span>
                            {/each}
                        </div>
                    </div>

                    {#if rehearsals.topSongs.length > 0}
                        <div class="recap-card recap-reveal mt-8" use:reveal={{disabled: !effects}}>
                            <p class="text-muted-foreground mb-3 text-xs">песни в работе</p>
                            <ol class="space-y-3">
                                {#each rehearsals.topSongs as song (song.songId)}
                                    <li class="space-y-1">
                                        <div class="flex items-baseline justify-between gap-3 text-sm">
                                            <span class="truncate">{song.title}</span>
                                            <span class="text-muted-foreground shrink-0 tabular-nums">{song.rehearsals}</span>
                                        </div>
                                        <p class="text-muted-foreground text-xs">
                                            {song.artist} · последняя репетиция {formatDay(song.lastAt)}
                                        </p>
                                    </li>
                                {/each}
                            </ol>
                        </div>
                    {/if}

                    {#if rehearsals.weekdays.length > 0}
                        <div class="recap-card recap-reveal mt-8" use:reveal={{disabled: !effects}}>
                            <p class="text-muted-foreground mb-3 text-xs">когда собираемся</p>
                            <ul class="space-y-2">
                                {#each rehearsals.weekdays as day (day.weekday)}
                                    <li class="space-y-1">
                                        <div class="flex items-baseline justify-between text-sm">
                                            <span>{WEEKDAYS[day.weekday]}</span>
                                            <span class="text-muted-foreground tabular-nums">{day.count}</span>
                                        </div>
                                        <div class="bg-border h-px w-full">
                                            <div class="bg-foreground/70 h-px"
                                                 style={`width:${Math.round((day.count / rehearsalWeekdayMax) * 100)}%`}></div>
                                        </div>
                                    </li>
                                {/each}
                            </ul>
                            {#if rehearsals.typicalStartHour !== null}
                                <p class="text-muted-foreground mt-4 text-xs">
                                    обычное время — {String(rehearsals.typicalStartHour).padStart(2, "0")}:00
                                </p>
                            {/if}
                        </div>
                    {/if}
                {/if}
            </div>
        {/if}
    </div>
</div>

<style>
    .recap-screen {
        display: flex;
        align-items: center;
        min-height: 78dvh;
        padding: 2.5rem 1.5rem;
    }

    /* Числа-герои держим одной высотой, чтобы появление не двигало вёрстку (CLS 0) */
    .recap-hero {
        display: flex;
        align-items: baseline;
        min-height: 3.5rem;
    }

    .recap-number {
        font-size: 3.5rem;
        line-height: 1;
        font-weight: 600;
        font-variant-numeric: tabular-nums;
    }

    .recap-number-sm {
        font-size: 1.5rem;
        line-height: 1.2;
        font-weight: 500;
        font-variant-numeric: tabular-nums;
    }

    .recap-card {
        border: 1px solid var(--border);
        border-radius: 0.75rem;
        background: color-mix(in oklab, var(--card) 70%, transparent);
        padding: 1rem 1.25rem;
    }

    /* Появление блока: только transform и opacity, один раз (IntersectionObserver в reveal.ts) */
    .recap-reveal {
        opacity: 0;
        transform: translateY(10px);
        transition: opacity 0.4s ease, transform 0.4s ease;
    }

    .recap-reveal:global(.is-revealed) {
        opacity: 1;
        transform: none;
    }

    @media (prefers-reduced-motion: reduce) {
        .recap-reveal,
        .recap-reveal:global(.is-revealed) {
            opacity: 1;
            transform: none;
            transition: none;
        }
    }
</style>
