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

export type RecapLongestSong = {
    title: string;
    artist: string;
    joinedAt: string;
    days: number;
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
    longestSong: RecapLongestSong | null;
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
    songs: number;
};

export type RecapWeekday = {
    weekday: number;
    bookings: number;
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

export type RecapOldestSong = {
    title: string;
    artist: string;
    createdAt: string;
};

export type RecapClub = {
    year: number;
    totals: RecapClubTotals;
    topArtists: RecapArtist[];
    biggestLineups: RecapLineup[];
    rolesYear: RecapClubRole[];
    months: RecapMonth[];
    rehearsalWeekdays: RecapWeekday[];
    orchestraPerson: RecapOrchestra | null;
    roadieOfYear: RecapRoadieOfYear | null;
    oldestSong: RecapOldestSong | null;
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
