import { DEFAULT_APP_PAGE } from "$lib/config";
import { getStartParam } from "./webapp";

/// Коды стартового параметра deep-link'а, которые ведут на конкретную вкладку
const PAGE_BY_START_PARAM: Record<string, string> = {
    songs: "/app/songs",
    calendar: "/app/calendar",
    profile: "/app/profile",
    wrapped: "/app/wrapped",
};

const SONG_START_PARAM_PREFIX = "song_";
const SONG_ID_PATTERN = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

let consumed = false;

/**
 * Маршрут, на который ведёт deep-link `t.me/<bot>/<app>?startapp=<param>`
 * (бот кидает такие ссылки в чат). Deep-link одноразовый: дальше — обычный старт.
 *
 * `recapAllowed` — доступен ли текущему пользователю рекап: пока фича закрыта,
 * `startapp=wrapped` уводит на профиль, а не на закрытую страницу.
 */
export function resolveStartRoute(recapAllowed = false): string {
    const param = getStartParam()?.toLowerCase();

    if (!consumed) {
        consumed = true;

        if (param === "wrapped" && !recapAllowed) {
            return "/app/profile";
        }

        if (param && param in PAGE_BY_START_PARAM) {
            return PAGE_BY_START_PARAM[param];
        }

        if (param?.startsWith(SONG_START_PARAM_PREFIX)) {
            const songId = param.slice(SONG_START_PARAM_PREFIX.length);
            if (SONG_ID_PATTERN.test(songId)) {
                return `/app/songs/${songId}`;
            }
        }
    }

    return DEFAULT_APP_PAGE;
}
