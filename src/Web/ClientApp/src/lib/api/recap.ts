import { api } from "$lib/api/client";

export type RecapRoleSongs = {
    role: string;
    songs: number;
};

export type RecapCopilot = {
    userId: string;
    displayName: string;
    avatarUrl: string | null;
    sharedSongs: number;
};

export type RecapMyRehearsals = {
    rehearsals: number;
    songs: number;
    topSongTitle: string | null;
    topSongArtist: string | null;
    topSongRehearsals: number;
    /** 24 числа: сколько репетиций начиналось в каждый час суток (время зала, Europe/Moscow) */
    byHour: number[];
    /** самый частый час начала; null — репетиций не было */
    peakHour: number | null;
};

export type RecapDebutSong = {
    title: string;
    artist: string;
    people: number;
    createdAt: string;
};

export type RecapMe = {
    year: number;
    displayName: string;
    avatarUrl: string | null;
    songsTotal: number;
    songsNewThisYear: number;
    rolesTop: RecapRoleSongs[];
    rolesDistinct: number;
    copilotsTop: RecapCopilot[];
    copilotsTotal: number;
    roadieAccepted: number;
    roadieCreated: number;
    rehearsals: RecapMyRehearsals | null;
    debutSong: RecapDebutSong | null;
    rankTopPercent: number | null;
    firstYear: number | null;
};

export type RecapClubTotals = {
    songsInYear: number;
    songsTotal: number;
    newMembers: number;
    assignments: number;
    roadieAccepted: number;
    roadieCreated: number;
    rehearsals: number;
    bookings: number;
};

export type RecapArtist = {
    artist: string;
    songs: number;
};

export type RecapLineup = {
    songId: string;
    title: string;
    artist: string;
    people: number;
    members: string[];
};

export type RecapClubRole = {
    role: string;
    assignments: number;
    songs: number;
};

export type RecapMonth = {
    month: number;
    count: number;
};

export type RecapWeekday = {
    weekday: number;
    count: number;
};

export type RecapRehearsalSong = {
    songId: string;
    title: string;
    artist: string;
    rehearsals: number;
    lastAt: string;
};

export type RecapRehearsals = {
    total: number;
    hours: number;
    songs: number;
    matched: number;
    clubEvents: number;
    months: RecapMonth[];
    topSongs: RecapRehearsalSong[];
    weekdays: RecapWeekday[];
    typicalStartHour: number | null;
    typicalStartRehearsals: number;
};

export type RecapOrchestra = {
    userId: string;
    displayName: string;
    avatarUrl: string | null;
    roles: number;
    songs: number;
};

export type RecapRoadieOfYear = {
    userId: string;
    displayName: string;
    avatarUrl: string | null;
    accepted: number;
    created: number;
};

export type RecapPeopleNode = {
    id: string;
    name: string;
    avatarUrl: string | null;
    songs: number;
};

export type RecapPeopleLink = {
    source: string;
    target: string;
    weight: number;
};

/** Граф клуба: узлы — участники песен года, рёбра — число общих песен. */
export type RecapPeopleGraph = {
    nodes: RecapPeopleNode[];
    links: RecapPeopleLink[];
};

export type RecapClub = {
    year: number;
    totals: RecapClubTotals;
    topArtists: RecapArtist[];
    biggestLineups: RecapLineup[];
    rolesYear: RecapClubRole[];
    months: RecapMonth[];
    bookingsByWeekday: RecapWeekday[];
    rehearsals: RecapRehearsals | null;
    orchestraPerson: RecapOrchestra | null;
    roadieOfYear: RecapRoadieOfYear | null;
    peopleGraph: RecapPeopleGraph;
};

export async function getMyRecap(year: number): Promise<RecapMe> {
    const response = await api.get<RecapMe>("/api/v1/recap/me", {
        params: { year },
    });
    return response.data;
}

export async function getClubRecap(year: number): Promise<RecapClub> {
    const response = await api.get<RecapClub>("/api/v1/recap/club", {
        params: { year },
    });
    return response.data;
}
