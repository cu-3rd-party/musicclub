using CuMusicClub.Domain.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace CuMusicClub.Infrastructure.Data.Repositories;

/// <summary>
/// Рекап года поверх вьюх <c>recap_*</c> (см. <see cref="RecapViews"/>).
/// Тяжёлые агрегаты (группировки, count distinct, топы) считает PostgreSQL;
/// в память приходят только готовые строки — топы по 3–6 элементов и по одной строке на участника.
/// </summary>
public sealed class RecapRepository(DbContext dbContext) : IRecapRepository
{
    public async Task<RecapTotals> GetClubTotalsAsync(int year, CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<ClubTotalsRow>($"""
            SELECT COALESCE((SELECT SUM(songs) FROM recap_song_year WHERE year = {year}), 0)::int       AS "SongsInYear",
                   COALESCE((SELECT SUM(songs) FROM recap_song_year), 0)::int                            AS "SongsTotal",
                   (SELECT COUNT(*) FROM app_user WHERE date_part('year', "CreatedAt") = {year})::int     AS "NewMembers",
                   COALESCE((SELECT SUM(assignments) FROM recap_song_year WHERE year = {year}), 0)::int  AS "Assignments",
                   COALESCE((SELECT SUM(created) FROM recap_roadie WHERE year = {year}), 0)::int         AS "RoadieCreated",
                   COALESCE((SELECT SUM(accepted) FROM recap_roadie WHERE year = {year}), 0)::int        AS "RoadieAccepted",
                   COALESCE((SELECT SUM(rehearsals) FROM recap_rehearsal_year WHERE year = {year}), 0)::int AS "Rehearsals",
                   COALESCE((SELECT SUM(bookings) FROM recap_booking WHERE year = {year}), 0)::int       AS "Bookings"
            """).ToListAsync(cancellationToken);

        if (rows.Count == 0) return new RecapTotals(0, 0, 0, 0, 0, 0, 0, 0);

        var row = rows[0];
        return new RecapTotals(row.SongsInYear, row.SongsTotal, row.NewMembers, row.Assignments,
            row.RoadieCreated, row.RoadieAccepted, row.Rehearsals, row.Bookings);
    }

    public async Task<IReadOnlyList<RecapMonth>> GetMonthsAsync(int year,
        CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<MonthRow>($"""
            SELECT month AS "Month", songs AS "Songs", assignments AS "Assignments"
            FROM recap_song_year
            WHERE year = {year}
            ORDER BY month
            """).ToListAsync(cancellationToken);

        return rows
            .Select(r => new RecapMonth(r.Month, r.Songs, r.Assignments))
            .ToList();
    }

    public async Task<IReadOnlyList<RecapArtist>> GetTopArtistsAsync(int year,
        int take,
        CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<ArtistRow>($"""
            SELECT artist AS "Artist", songs AS "Songs"
            FROM recap_artist_year
            WHERE year = {year} AND artist <> ''
            ORDER BY songs DESC, artist
            LIMIT {take}
            """).ToListAsync(cancellationToken);

        return rows
            .Select(r => new RecapArtist(r.Artist, r.Songs))
            .ToList();
    }

    public async Task<IReadOnlyList<RecapLineup>> GetBiggestLineupsAsync(int take,
        CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<LineupRow>($"""
            SELECT l.song_id AS "SongId", s.title AS "Title", s.artist AS "Artist", l.people AS "People"
            FROM recap_lineups l
                     JOIN song s ON s.id = l.song_id
            ORDER BY l.people DESC, s.title
            LIMIT {take}
            """).ToListAsync(cancellationToken);

        return rows
            .Select(r => new RecapLineup(r.SongId, r.Title, r.Artist, r.People))
            .ToList();
    }

    public async Task<IReadOnlyList<RecapLineupMember>> GetLineupMembersAsync(IReadOnlyCollection<Guid> songIds,
        int perSong,
        CancellationToken cancellationToken = default)
    {
        if (songIds.Count == 0) return [];

        var ids = songIds.ToArray();
        var rows = await dbContext.Database.SqlQuery<LineupMemberRow>($"""
            SELECT x.song_id AS "SongId", x."DisplayName" AS "DisplayName"
            FROM (SELECT DISTINCT a.song_id,
                                  u."DisplayName",
                                  row_number() OVER (PARTITION BY a.song_id ORDER BY u."DisplayName") AS rn
                  FROM song_role_assignment a
                           JOIN app_user u ON u."Id" = a.user_id
                  WHERE a.song_id = ANY({ids})) x
            WHERE x.rn <= {perSong}
            ORDER BY x.song_id, x.rn
            """).ToListAsync(cancellationToken);

        return rows
            .Select(r => new RecapLineupMember(r.SongId, r.DisplayName))
            .ToList();
    }

    public async Task<IReadOnlyList<RecapRoleCount>> GetClubRolesAsync(int year,
        int take,
        CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<RoleRow>($"""
            SELECT role AS "Role", assignments AS "Assignments", songs AS "Songs"
            FROM recap_role_stats
            WHERE year = {year}
            ORDER BY assignments DESC, role
            LIMIT {take}
            """).ToListAsync(cancellationToken);

        return rows
            .Select(r => new RecapRoleCount(r.Role, r.Assignments, r.Songs))
            .ToList();
    }

    public async Task<IReadOnlyList<RecapBookingDay>> GetBookingDaysAsync(int year,
        CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<BookingDayRow>($"""
            SELECT weekday AS "Weekday", bookings AS "Bookings"
            FROM recap_booking
            WHERE year = {year}
            ORDER BY weekday
            """).ToListAsync(cancellationToken);

        return rows
            .Select(r => new RecapBookingDay(r.Weekday, r.Bookings))
            .ToList();
    }

    public async Task<RecapPerson?> GetOrchestraPersonAsync(int year,
        CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<PersonRow>($"""
            SELECT u."Id" AS "UserId", u."DisplayName" AS "DisplayName", u."AvatarUrl" AS "AvatarUrl",
                   r.roles AS "Roles", r.songs AS "Songs"
            FROM recap_user_roles r
                     JOIN app_user u ON u."Id" = r.user_id
            WHERE r.year = {year} AND r.roles > 0
            ORDER BY r.roles DESC, r.songs DESC, u."DisplayName"
            LIMIT 1
            """).ToListAsync(cancellationToken);

        return rows.Count == 0 ? null : ToPerson(rows[0]);
    }

    public async Task<RecapRoadiePerson?> GetRoadieOfYearAsync(int year,
        CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<RoadiePersonRow>($"""
            SELECT u."Id" AS "UserId", u."DisplayName" AS "DisplayName", u."AvatarUrl" AS "AvatarUrl",
                   r.created AS "Created", r.accepted AS "Accepted"
            FROM recap_roadie r
                     JOIN app_user u ON u."Id" = r.user_id
            WHERE r.year = {year} AND r.accepted > 0
            ORDER BY r.accepted DESC, r.created DESC, u."DisplayName"
            LIMIT 1
            """).ToListAsync(cancellationToken);

        if (rows.Count == 0) return null;

        var row = rows[0];
        return new RecapRoadiePerson(row.UserId, row.DisplayName, row.AvatarUrl, row.Created, row.Accepted);
    }

    public async Task<IReadOnlyList<RecapGraphNode>> GetGraphNodesAsync(int year,
        int take,
        CancellationToken cancellationToken = default)
    {
        // Узлы — участники с назначениями года. Число песен считает SQL (count distinct),
        // отдаём только верхушку по песням: граф на сотни узлов не читается, а рендерится дорого.
        var rows = await dbContext.Database.SqlQuery<GraphNodeRow>($"""
            SELECT u."Id" AS "UserId", u."DisplayName" AS "DisplayName", u."AvatarUrl" AS "AvatarUrl",
                   g.songs AS "Songs"
            FROM (SELECT a.user_id, count(DISTINCT a.song_id)::int AS songs
                  FROM song_role_assignment a
                  WHERE date_part('year', a.joined_at) = {year}
                  GROUP BY a.user_id) g
                     JOIN app_user u ON u."Id" = g.user_id
            ORDER BY g.songs DESC, u."DisplayName", u."Id"
            LIMIT {take}
            """).ToListAsync(cancellationToken);

        return rows
            .Select(r => new RecapGraphNode(r.UserId, r.DisplayName, r.AvatarUrl, r.Songs))
            .ToList();
    }

    public async Task<IReadOnlyList<RecapGraphLink>> GetGraphLinksAsync(int year,
        IReadOnlyCollection<Guid> userIds,
        CancellationToken cancellationToken = default)
    {
        if (userIds.Count == 0) return [];

        // Ребро — пара участников, назначенных на роли в одних и тех же песнях года.
        // Пара считается один раз (a.user_id < b.user_id), вес — count distinct песен,
        // поэтому в память приходят только готовые рёбра: в C# нет ни одного O(n²).
        var ids = userIds.ToArray();
        var rows = await dbContext.Database.SqlQuery<GraphLinkRow>($"""
            SELECT a.user_id AS "UserA", b.user_id AS "UserB", count(DISTINCT a.song_id)::int AS "Weight"
            FROM song_role_assignment a
                     JOIN song_role_assignment b
                          ON b.song_id = a.song_id
                              AND a.user_id < b.user_id
            WHERE date_part('year', a.joined_at) = {year}
              AND date_part('year', b.joined_at) = {year}
              AND a.user_id = ANY({ids})
              AND b.user_id = ANY({ids})
            GROUP BY a.user_id, b.user_id
            ORDER BY "Weight" DESC, "UserA", "UserB"
            """).ToListAsync(cancellationToken);

        return rows
            .Select(r => new RecapGraphLink(r.UserA, r.UserB, r.Weight))
            .ToList();
    }

    public async Task<RecapRehearsalYear> GetRehearsalYearAsync(int year,
        CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<RehearsalYearRow>($"""
            SELECT rehearsals AS "Rehearsals", hours::float8 AS "Hours", songs AS "Songs",
                   matched AS "Matched", club_events AS "ClubEvents"
            FROM recap_rehearsal_year
            WHERE year = {year}
            """).ToListAsync(cancellationToken);

        if (rows.Count == 0) return new RecapRehearsalYear(0, 0, 0, 0, 0);

        var row = rows[0];
        return new RecapRehearsalYear(row.Rehearsals, row.Hours, row.Songs, row.Matched, row.ClubEvents);
    }

    public async Task<IReadOnlyList<RecapRehearsalMonth>> GetRehearsalMonthsAsync(int year,
        CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<RehearsalMonthRow>($"""
            SELECT month AS "Month", rehearsals AS "Rehearsals", hours::float8 AS "Hours"
            FROM recap_rehearsal_month
            WHERE year = {year}
            ORDER BY month
            """).ToListAsync(cancellationToken);

        return rows
            .Select(r => new RecapRehearsalMonth(r.Month, r.Rehearsals, r.Hours))
            .ToList();
    }

    public async Task<IReadOnlyList<RecapRehearsalSong>> GetTopRehearsalSongsAsync(int year,
        int take,
        CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<RehearsalSongRow>($"""
            SELECT r.song_id AS "SongId", s.title AS "Title", s.artist AS "Artist",
                   r.rehearsals AS "Rehearsals", r.last_at AS "LastAt"
            FROM recap_rehearsal_song r
                     JOIN song s ON s.id = r.song_id
            WHERE r.year = {year}
            ORDER BY r.rehearsals DESC, s.title
            LIMIT {take}
            """).ToListAsync(cancellationToken);

        return rows
            .Select(r => new RecapRehearsalSong(r.SongId, r.Title, r.Artist, r.Rehearsals, r.LastAt))
            .ToList();
    }

    public async Task<IReadOnlyList<RecapRehearsalTime>> GetRehearsalTimesAsync(int year,
        CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<RehearsalTimeRow>($"""
            SELECT weekday AS "Weekday", start_hour AS "StartHour", rehearsals AS "Rehearsals"
            FROM recap_rehearsal_time
            WHERE year = {year}
            ORDER BY weekday, start_hour
            """).ToListAsync(cancellationToken);

        return rows
            .Select(r => new RecapRehearsalTime(r.Weekday, r.StartHour, r.Rehearsals))
            .ToList();
    }

    public async Task<RecapUserRehearsal> GetUserRehearsalsAsync(Guid userId,
        int year,
        CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<UserRehearsalRow>($"""
            SELECT COALESCE(SUM(r.rehearsals), 0)::int AS "Rehearsals",
                   COUNT(DISTINCT r.song_id)::int      AS "Songs",
                   (SELECT s.title
                    FROM recap_user_rehearsal r2
                             JOIN song s ON s.id = r2.song_id
                    WHERE r2.user_id = {userId} AND r2.year = {year}
                    ORDER BY r2.rehearsals DESC, s.title
                    LIMIT 1)                           AS "TopSongTitle",
                   (SELECT s.artist
                    FROM recap_user_rehearsal r2
                             JOIN song s ON s.id = r2.song_id
                    WHERE r2.user_id = {userId} AND r2.year = {year}
                    ORDER BY r2.rehearsals DESC, s.title
                    LIMIT 1)                           AS "TopSongArtist",
                   COALESCE(MAX(r.rehearsals), 0)::int AS "TopSongRehearsals"
            FROM recap_user_rehearsal r
            WHERE r.user_id = {userId} AND r.year = {year}
            """).ToListAsync(cancellationToken);

        if (rows.Count == 0) return new RecapUserRehearsal(0, 0, null, null, 0);

        var row = rows[0];
        return new RecapUserRehearsal(row.Rehearsals, row.Songs, row.TopSongTitle, row.TopSongArtist,
            row.TopSongRehearsals);
    }

    public async Task<IReadOnlyList<RecapUserRehearsalHour>> GetUserRehearsalHoursAsync(Guid userId,
        int year,
        CancellationToken cancellationToken = default)
    {
        // Гистограмма «когда я репетировал»: группировка по часу уже в вьюхе, в память приходят ≤ 24 строки.
        var rows = await dbContext.Database.SqlQuery<RehearsalHourRow>($"""
            SELECT start_hour AS "StartHour", rehearsals AS "Rehearsals"
            FROM recap_user_rehearsal_hour
            WHERE user_id = {userId} AND year = {year}
            ORDER BY start_hour
            """).ToListAsync(cancellationToken);

        return rows
            .Select(r => new RecapUserRehearsalHour(r.StartHour, r.Rehearsals))
            .ToList();
    }

    public async Task<IReadOnlyList<RecapUserSong>> GetUserSongsAsync(Guid userId,
        CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<UserSongRow>($"""
            SELECT song_id AS "SongId", title AS "Title", artist AS "Artist",
                   song_created_at AS "SongCreatedAt", joined_at AS "JoinedAt"
            FROM recap_user_songs
            WHERE user_id = {userId}
            ORDER BY joined_at
            """).ToListAsync(cancellationToken);

        return rows
            .Select(r => new RecapUserSong(r.SongId, r.Title, r.Artist, r.SongCreatedAt, r.JoinedAt))
            .ToList();
    }

    public async Task<IReadOnlyList<RecapUserRole>> GetUserRolesAsync(Guid userId,
        int year,
        int take,
        CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<UserRoleRow>($"""
            SELECT role AS "Role", songs AS "Songs"
            FROM recap_user_role_stats
            WHERE user_id = {userId} AND year = {year}
            ORDER BY songs DESC, role
            LIMIT {take}
            """).ToListAsync(cancellationToken);

        return rows
            .Select(r => new RecapUserRole(r.Role, r.Songs))
            .ToList();
    }

    public async Task<RecapCopilots> GetUserCopilotsAsync(Guid userId,
        int take,
        CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<CopilotRow>($"""
            SELECT u."Id" AS "UserId", u."DisplayName" AS "DisplayName", u."AvatarUrl" AS "AvatarUrl",
                   x.songs AS "SharedSongs", x.total AS "Total"
            FROM (SELECT CASE WHEN user_a = {userId} THEN user_b ELSE user_a END AS other,
                         songs,
                         count(*) OVER ()::int                                 AS total
                  FROM recap_copilots
                  WHERE user_a = {userId} OR user_b = {userId}) x
                     JOIN app_user u ON u."Id" = x.other
            ORDER BY x.songs DESC, u."DisplayName"
            LIMIT {take}
            """).ToListAsync(cancellationToken);

        if (rows.Count == 0) return new RecapCopilots([], 0);

        var top = rows
            .Select(r => new RecapCopilot(r.UserId, r.DisplayName, r.AvatarUrl, r.SharedSongs))
            .ToList();
        return new RecapCopilots(top, rows[0].Total);
    }

    public async Task<RecapUserRoadie> GetUserRoadieAsync(Guid userId,
        int year,
        CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<RoadieCountsRow>($"""
            SELECT created AS "Created", accepted AS "Accepted"
            FROM recap_roadie
            WHERE user_id = {userId} AND year = {year}
            """).ToListAsync(cancellationToken);

        return rows.Count == 0
            ? new RecapUserRoadie(0, 0)
            : new RecapUserRoadie(rows[0].Created, rows[0].Accepted);
    }

    public async Task<IReadOnlyList<RecapUserSongsCount>> GetUserSongCountsAsync(
        CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<UserSongsCountRow>($"""
            SELECT user_id AS "UserId", count(*)::int AS "Songs"
            FROM recap_user_songs
            GROUP BY user_id
            """).ToListAsync(cancellationToken);

        return rows
            .Select(r => new RecapUserSongsCount(r.UserId, r.Songs))
            .ToList();
    }

    public async Task<RecapDebutSong?> GetDebutSongAsync(Guid userId,
        int year,
        CancellationToken cancellationToken = default)
    {
        var rows = await dbContext.Database.SqlQuery<DebutSongRow>($"""
            SELECT s.title AS "Title", s.artist AS "Artist", l.people AS "People", s.created_at AS "CreatedAt"
            FROM recap_user_songs us
                     JOIN recap_lineups l ON l.song_id = us.song_id
                     JOIN song s ON s.id = us.song_id
            WHERE us.user_id = {userId} AND date_part('year', us.song_created_at) = {year}
            ORDER BY l.people DESC, us.song_created_at, s.title
            LIMIT 1
            """).ToListAsync(cancellationToken);

        return rows.Count == 0 ? null : new RecapDebutSong(rows[0].Title, rows[0].Artist, rows[0].People, rows[0].CreatedAt);
    }

    private static RecapPerson ToPerson(PersonRow row)
    {
        return new RecapPerson(row.UserId, row.DisplayName, row.AvatarUrl, row.Roles, row.Songs);
    }

    // Строки вьюх: EF материализует их по именам колонок (алиасы в SQL — PascalCase в кавычках).
    private sealed class ClubTotalsRow
    {
        public int SongsInYear { get; set; }
        public int SongsTotal { get; set; }
        public int NewMembers { get; set; }
        public int Assignments { get; set; }
        public int RoadieCreated { get; set; }
        public int RoadieAccepted { get; set; }
        public int Rehearsals { get; set; }
        public int Bookings { get; set; }
    }

    private sealed class RehearsalYearRow
    {
        public int Rehearsals { get; set; }
        public double Hours { get; set; }
        public int Songs { get; set; }
        public int Matched { get; set; }
        public int ClubEvents { get; set; }
    }

    private sealed class RehearsalMonthRow
    {
        public int Month { get; set; }
        public int Rehearsals { get; set; }
        public double Hours { get; set; }
    }

    private sealed class RehearsalSongRow
    {
        public Guid SongId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public int Rehearsals { get; set; }
        public DateTimeOffset LastAt { get; set; }
    }

    private sealed class RehearsalTimeRow
    {
        public int Weekday { get; set; }
        public int StartHour { get; set; }
        public int Rehearsals { get; set; }
    }

    private sealed class UserRehearsalRow
    {
        public int Rehearsals { get; set; }
        public int Songs { get; set; }
        public string? TopSongTitle { get; set; }
        public string? TopSongArtist { get; set; }
        public int TopSongRehearsals { get; set; }
    }

    private sealed class RehearsalHourRow
    {
        public int StartHour { get; set; }
        public int Rehearsals { get; set; }
    }

    private sealed class MonthRow
    {
        public int Month { get; set; }
        public int Songs { get; set; }
        public int Assignments { get; set; }
    }

    private sealed class ArtistRow
    {
        public string Artist { get; set; } = string.Empty;
        public int Songs { get; set; }
    }

    private sealed class LineupRow
    {
        public Guid SongId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public int People { get; set; }
    }

    private sealed class LineupMemberRow
    {
        public Guid SongId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
    }

    private sealed class RoleRow
    {
        public string Role { get; set; } = string.Empty;
        public int Assignments { get; set; }
        public int Songs { get; set; }
    }

    private sealed class BookingDayRow
    {
        public int Weekday { get; set; }
        public int Bookings { get; set; }
    }

    private sealed class PersonRow
    {
        public Guid UserId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public string? AvatarUrl { get; set; }
        public int Roles { get; set; }
        public int Songs { get; set; }
    }

    private sealed class RoadiePersonRow
    {
        public Guid UserId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public string? AvatarUrl { get; set; }
        public int Created { get; set; }
        public int Accepted { get; set; }
    }

    private sealed class GraphNodeRow
    {
        public Guid UserId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public string? AvatarUrl { get; set; }
        public int Songs { get; set; }
    }

    private sealed class GraphLinkRow
    {
        public Guid UserA { get; set; }
        public Guid UserB { get; set; }
        public int Weight { get; set; }
    }

    private sealed class UserSongRow
    {
        public Guid SongId { get; set; }
        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public DateTimeOffset SongCreatedAt { get; set; }
        public DateTimeOffset JoinedAt { get; set; }
    }

    private sealed class UserRoleRow
    {
        public string Role { get; set; } = string.Empty;
        public int Songs { get; set; }
    }

    private sealed class CopilotRow
    {
        public Guid UserId { get; set; }
        public string DisplayName { get; set; } = string.Empty;
        public string? AvatarUrl { get; set; }
        public int SharedSongs { get; set; }
        public int Total { get; set; }
    }

    private sealed class RoadieCountsRow
    {
        public int Created { get; set; }
        public int Accepted { get; set; }
    }

    private sealed class UserSongsCountRow
    {
        public Guid UserId { get; set; }
        public int Songs { get; set; }
    }

    private sealed class DebutSongRow
    {
        public string Title { get; set; } = string.Empty;
        public string Artist { get; set; } = string.Empty;
        public int People { get; set; }
        public DateTimeOffset CreatedAt { get; set; }
    }
}
