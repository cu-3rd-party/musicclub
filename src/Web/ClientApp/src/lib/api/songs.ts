import { api } from "$lib/api/client";

import type {
    CreateSongPayload,
    ListSongsParams,
    ListSongsResult,
    RoleCandidates,
    RoleCandidatesList,
    RolePayload,
    Song,
    UpdateSongPayload,
} from "$lib/songs/types";
import type { UUID } from "node:crypto";

export async function getSongs(
    params?: ListSongsParams,
): Promise<ListSongsResult> {
    const response = await api.get<ListSongsResult>("/api/v1/songs", {
        params,
    });

    return response.data;
}

export async function createSong(payload: CreateSongPayload): Promise<Song> {
    const response = await api.post<Song>("/api/v1/songs", payload);

    return response.data;
}

export async function getSong(songId: UUID): Promise<Song> {
    const response = await api.get<Song>(`/api/v1/songs/${songId}`);

    return response.data;
}

export async function updateSong(
    songId: UUID,
    payload: UpdateSongPayload,
): Promise<Song> {
    const response = await api.put<Song>(`/api/v1/songs/${songId}`, payload);

    return response.data;
}

export async function deleteSong(songId: UUID): Promise<void> {
    await api.delete(`/api/v1/songs/${songId}`);
}

export async function callRoadie(songId: UUID): Promise<void> {
    await api.post(`/api/v1/songs/${songId}/roadie-ticket`);
}

export async function joinSongRole(
    roleId: UUID,
    payload?: RolePayload,
): Promise<Song> {
    const response = await api.post<Song>(
        `/api/v1/songs/roles/${roleId}/join`,
        payload,
    );

    return response.data;
}

export async function leaveSongRole(
    roleId: UUID,
    payload?: RolePayload,
): Promise<Song> {
    const response = await api.post<Song>(
        `/api/v1/songs/roles/${roleId}/leave`,
        payload,
    );

    return response.data;
}

export type RoleCandidatesParams = {
    query?: string;
    mode?: "assign" | "remove";
    page?: number;
    pageSize?: number;
};

/**
 * Страница кандидатов на роль. Серверная пагинация и поиск: в режиме assign
 * люди с ролями, совпадающими с ролью песни, идут первыми.
 */
export async function getRoleCandidates(
    songId: UUID,
    roleId: UUID,
    params: RoleCandidatesParams = {},
): Promise<RoleCandidates> {
    const response = await api.get<RoleCandidates>(
        `/api/v1/songs/${songId}/roles/${roleId}/candidates`,
        { params },
    );

    return response.data;
}

export async function getRoadieCandidates(
    songId: UUID,
    query?: string,
): Promise<RoleCandidatesList> {
    const response = await api.get<RoleCandidatesList>(
        `/api/v1/songs/${songId}/roadie/candidates`,
        { params: { query } },
    );

    return response.data;
}

export async function assignRoadie(
    songId: UUID,
    payload: RolePayload,
): Promise<Song> {
    const response = await api.post<Song>(
        `/api/v1/songs/${songId}/roadie`,
        payload,
    );

    return response.data;
}

export async function removeRoadie(songId: UUID): Promise<Song> {
    const response = await api.delete<Song>(`/api/v1/songs/${songId}/roadie`);

    return response.data;
}
