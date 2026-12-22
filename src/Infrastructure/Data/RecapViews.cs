using Microsoft.EntityFrameworkCore;

namespace CuMusicClub.Infrastructure.Data;

/// <summary>
/// Вьюхи и функции рекапа года (<c>recap_*</c>). DDL живёт здесь, а не в миграции напрямую,
/// чтобы один и тот же SQL применяли и миграция (prod), и инициализатор БД (dev, тесты):
/// в Development схема создаётся через <c>EnsureCreatedAsync</c>, миграции там не применяются,
/// и без повторного прогона рекап отдавал бы 500.
/// Все объекты создаются через <c>CREATE OR REPLACE</c> — повторный вызов безопасен.
/// </summary>
public static class RecapViews
{
    /// <summary>
    /// Нормализация названия роли: trim, регистр, синонимы.
    /// pg-grm живёт в locale C — <c>lower()</c>/<c>upper()</c> там складывают регистр только у латиницы,
    /// поэтому кириллица приводится к нижнему регистру через <c>translate()</c> с явными алфавитами.
    /// </summary>
    private const string NormalizeRoleFunction = """
                                                 CREATE OR REPLACE FUNCTION recap_normalize_role(raw text)
                                                     RETURNS text
                                                     LANGUAGE sql
                                                     IMMUTABLE
                                                     PARALLEL SAFE
                                                     AS $$
                                                 SELECT CASE
                                                            WHEN folded IS NULL OR folded = '' THEN NULL
                                                            WHEN folded LIKE '%барабан%' OR folded LIKE '%ударн%' THEN 'барабаны'
                                                            WHEN folded LIKE '%бас%' THEN 'бас-гитара'
                                                            WHEN folded LIKE '%вокал%' OR folded LIKE '%вокалист%' THEN 'вокал'
                                                            WHEN folded LIKE '%гитар%' THEN 'гитара'
                                                            WHEN folded LIKE '%клавиш%' THEN 'клавиши'
                                                            ELSE folded
                                                            END
                                                 FROM (SELECT translate(trim(raw),
                                                                       'АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯABCDEFGHIJKLMNOPQRSTUVWXYZ',
                                                                       'абвгдеёжзийклмнопрстуфхцчшщъыьэюяabcdefghijklmnopqrstuvwxyz') AS folded) t;
                                                 $$;
                                                 """;

    /// <summary>Песни и назначения ролей по годам и месяцам — клубные «итоги» и «по месяцам».</summary>
    private const string SongYearView = """
                                        CREATE OR REPLACE VIEW recap_song_year AS
                                        SELECT year,
                                               month,
                                               sum(songs)::int       AS songs,
                                               sum(assignments)::int AS assignments
                                        FROM (SELECT date_part('year', created_at)::int AS year,
                                                     date_part('month', created_at)::int AS month,
                                                     1 AS songs,
                                                     0 AS assignments
                                              FROM song
                                              UNION ALL
                                              SELECT date_part('year', joined_at)::int,
                                                     date_part('month', joined_at)::int,
                                                     0,
                                                     1
                                              FROM song_role_assignment) t
                                        GROUP BY year, month;
                                        """;

    /// <summary>Артист × год — топ-артисты года.</summary>
    private const string ArtistYearView = """
                                          CREATE OR REPLACE VIEW recap_artist_year AS
                                          SELECT trim(artist)                     AS artist,
                                                 date_part('year', created_at)::int AS year,
                                                 count(*)::int                    AS songs
                                          FROM song
                                          GROUP BY 1, 2;
                                          """;

    /// <summary>Нормализованная роль × год: назначения и разные песни.</summary>
    private const string RoleStatsView = """
                                         CREATE OR REPLACE VIEW recap_role_stats AS
                                         SELECT recap_normalize_role(sr.role)        AS role,
                                                date_part('year', a.joined_at)::int AS year,
                                                count(*)::int                       AS assignments,
                                                count(DISTINCT a.song_id)::int      AS songs
                                         FROM song_role_assignment a
                                                  JOIN song_role sr ON sr.id = a.role
                                         WHERE recap_normalize_role(sr.role) IS NOT NULL
                                         GROUP BY 1, 2;
                                         """;

    /// <summary>Роль × участник × год — личный топ ролей.</summary>
    private const string UserRoleStatsView = """
                                             CREATE OR REPLACE VIEW recap_user_role_stats AS
                                             SELECT a.user_id,
                                                    date_part('year', a.joined_at)::int AS year,
                                                    recap_normalize_role(sr.role)       AS role,
                                                    count(DISTINCT a.song_id)::int      AS songs
                                             FROM song_role_assignment a
                                                      JOIN song_role sr ON sr.id = a.role
                                             WHERE recap_normalize_role(sr.role) IS NOT NULL
                                             GROUP BY 1, 2, 3;
                                             """;

    /// <summary>Участник × год: разные песни и разные нормализованные роли («человек-оркестр»).</summary>
    private const string UserRolesView = """
                                         CREATE OR REPLACE VIEW recap_user_roles AS
                                         SELECT a.user_id,
                                                date_part('year', a.joined_at)::int                AS year,
                                                count(DISTINCT a.song_id)::int                    AS songs,
                                                count(DISTINCT recap_normalize_role(sr.role))::int AS roles
                                         FROM song_role_assignment a
                                                  JOIN song_role sr ON sr.id = a.role
                                         GROUP BY 1, 2;
                                         """;

    /// <summary>Плоская история участника: строка на песню, с датой вступления и данными песни.</summary>
    private const string UserSongsView = """
                                         CREATE OR REPLACE VIEW recap_user_songs AS
                                         SELECT a.user_id,
                                                a.song_id,
                                                s.created_at     AS song_created_at,
                                                min(a.joined_at) AS joined_at,
                                                s.title,
                                                s.artist
                                         FROM song_role_assignment a
                                                  JOIN song s ON s.id = a.song_id
                                         GROUP BY a.user_id, a.song_id, s.created_at, s.title, s.artist;
                                         """;

    /// <summary>Соигроки: пара участников и число общих песен (без дублей — только user_a &lt; user_b).</summary>
    private const string CopilotsView = """
                                        CREATE OR REPLACE VIEW recap_copilots AS
                                        SELECT a.user_id                  AS user_a,
                                               b.user_id                  AS user_b,
                                               count(DISTINCT a.song_id)::int AS songs
                                        FROM song_role_assignment a
                                                 JOIN song_role_assignment b
                                                      ON b.song_id = a.song_id AND a.user_id < b.user_id
                                        GROUP BY 1, 2;
                                        """;

    /// <summary>Состав песни: сколько разных людей.</summary>
    private const string LineupsView = """
                                       CREATE OR REPLACE VIEW recap_lineups AS
                                       SELECT song_id,
                                              count(DISTINCT user_id)::int AS people
                                       FROM song_role_assignment
                                       GROUP BY song_id;
                                       """;

    /// <summary>Роуди × год: сколько заявок создал и сколько принял.</summary>
    private const string RoadieView = """
                                      CREATE OR REPLACE VIEW recap_roadie AS
                                      SELECT user_id,
                                             year,
                                             sum(created)::int  AS created,
                                             sum(accepted)::int AS accepted
                                      FROM (SELECT created_by                         AS user_id,
                                                   date_part('year', created_at)::int AS year,
                                                   1                                   AS created,
                                                   0                                   AS accepted
                                            FROM roadie_ticket
                                            UNION ALL
                                            SELECT accepted_by,
                                                   date_part('year', accepted_at)::int,
                                                   0,
                                                   1
                                            FROM roadie_ticket
                                            WHERE accepted_by IS NOT NULL) t
                                      GROUP BY 1, 2;
                                      """;

    /// <summary>Брони репетиций: год × день недели (0 — воскресенье, как <c>date_part('dow')</c>).</summary>
    private const string BookingView = """
                                       CREATE OR REPLACE VIEW recap_booking AS
                                       SELECT date_part('year', "ScheduledAt")::int AS year,
                                              date_part('dow', "ScheduledAt")::int  AS weekday,
                                              count(*)::int                         AS bookings
                                       FROM rehearsal_booking
                                       GROUP BY 1, 2;
                                       """;

    /// <summary>
    /// Итоги репетиций года. День недели, месяц и час считаются в часовом поясе зала (Europe/Moscow):
    /// в timestamptz лежит UTC, а «репетиция в субботу в 19:00» — это местное время, не UTC.
    /// </summary>
    private const string RehearsalYearView = """
                                            CREATE OR REPLACE VIEW recap_rehearsal_year AS
                                            SELECT date_part('year', starts_at AT TIME ZONE 'Europe/Moscow')::int                          AS year,
                                                   count(*)::int                                              AS rehearsals,
                                                   round((sum(extract(EPOCH FROM ends_at - starts_at)) / 3600.0)::numeric,
                                                         1)                                                   AS hours,
                                                   count(DISTINCT song_id)::int                               AS songs,
                                                   count(song_id)::int                                        AS matched,
                                                   count(*) FILTER (WHERE is_club_event)::int                AS club_events
                                            FROM rehearsal_event
                                            GROUP BY 1;
                                            """;

    /// <summary>Репетиции по месяцам года — столбики «репетиции года».</summary>
    private const string RehearsalMonthView = """
                                              CREATE OR REPLACE VIEW recap_rehearsal_month AS
                                              SELECT date_part('year', starts_at AT TIME ZONE 'Europe/Moscow')::int                           AS year,
                                                     date_part('month', (starts_at AT TIME ZONE 'Europe/Moscow'))::int                          AS month,
                                                     count(*)::int                                               AS rehearsals,
                                                     round((sum(extract(EPOCH FROM ends_at - starts_at)) / 3600.0)::numeric,
                                                           1)                                                    AS hours
                                              FROM rehearsal_event
                                              GROUP BY 1, 2;
                                              """;

    /// <summary>Песня × год: сколько раз репетировали, часы, первая и последняя репетиция.</summary>
    private const string RehearsalSongView = """
                                             CREATE OR REPLACE VIEW recap_rehearsal_song AS
                                             SELECT song_id,
                                                    date_part('year', starts_at AT TIME ZONE 'Europe/Moscow')::int                           AS year,
                                                    count(*)::int                                               AS rehearsals,
                                                    round((sum(extract(EPOCH FROM ends_at - starts_at)) / 3600.0)::numeric,
                                                          1)                                                    AS hours,
                                                    min(starts_at)                                              AS first_at,
                                                    max(starts_at)                                              AS last_at
                                             FROM rehearsal_event
                                             WHERE song_id IS NOT NULL
                                             GROUP BY 1, 2;
                                             """;

    /// <summary>Когда собираемся: год × день недели (0 — воскресенье) × час начала.</summary>
    private const string RehearsalTimeView = """
                                             CREATE OR REPLACE VIEW recap_rehearsal_time AS
                                             SELECT date_part('year', starts_at AT TIME ZONE 'Europe/Moscow')::int  AS year,
                                                    date_part('dow', (starts_at AT TIME ZONE 'Europe/Moscow'))::int   AS weekday,
                                                    date_part('hour', (starts_at AT TIME ZONE 'Europe/Moscow'))::int  AS start_hour,
                                                    count(*)::int                      AS rehearsals
                                             FROM rehearsal_event
                                             GROUP BY 1, 2, 3;
                                             """;

    /// <summary>Участник × песня × год: сколько репетиций было у песен его состава.</summary>
    private const string UserRehearsalView = """
                                             CREATE OR REPLACE VIEW recap_user_rehearsal AS
                                             SELECT a.user_id,
                                                    e.song_id,
                                                    date_part('year', e.starts_at AT TIME ZONE 'Europe/Moscow')::int AS year,
                                                    count(*)::int                       AS rehearsals
                                             FROM rehearsal_event e
                                                      JOIN song_role_assignment a ON a.song_id = e.song_id
                                             WHERE e.song_id IS NOT NULL
                                             GROUP BY 1, 2, 3;
                                             """;

    /// <summary>
    /// Участник × час начала репетиции × год: «когда я чаще всего репетировал».
    /// Берём только репетиции, привязанные к песне (<c>song_id is not null</c>) и к составу участника;
    /// час — локальный для зала (Europe/Moscow), в timestamptz лежит UTC.
    /// Строки повторяют семантику <c>recap_user_rehearsal</c> (одна строка на пару «назначение × событие»),
    /// чтобы сумма столбиков сходилась с общим числом репетиций в личном рекапе.
    /// </summary>
    private const string UserRehearsalHourView = """
                                             CREATE OR REPLACE VIEW recap_user_rehearsal_hour AS
                                             SELECT a.user_id,
                                                    date_part('year', e.starts_at AT TIME ZONE 'Europe/Moscow')::int AS year,
                                                    date_part('hour', (e.starts_at AT TIME ZONE 'Europe/Moscow'))::int AS start_hour,
                                                    count(*)::int                      AS rehearsals
                                             FROM rehearsal_event e
                                                      JOIN song_role_assignment a ON a.song_id = e.song_id
                                             WHERE e.song_id IS NOT NULL
                                             GROUP BY 1, 2, 3;
                                             """;

    /// <summary>
    /// Первая волна DDL (сущности клуба и участников). Список фиксированный:
    /// его применяет уже выпущенная миграция <c>AddRecapViews</c>, поэтому новые вьюхи сюда не добавляются.
    /// </summary>
    public static IReadOnlyList<string> Statements { get; } =
    [
        NormalizeRoleFunction,
        SongYearView,
        ArtistYearView,
        RoleStatsView,
        UserRoleStatsView,
        UserRolesView,
        UserSongsView,
        CopilotsView,
        LineupsView,
        RoadieView,
        BookingView,
    ];

    /// <summary>
    /// Вьюхи репетиций — отдельная миграция: им нужна таблица <c>rehearsal_event</c>,
    /// а первая волна применяется до создания таблиц.
    /// </summary>
    public static IReadOnlyList<string> RehearsalStatements { get; } =
    [
        RehearsalYearView,
        RehearsalMonthView,
        RehearsalSongView,
        RehearsalTimeView,
        UserRehearsalView,
    ];

    /// <summary>
    /// Вьюха часов репетиций — отдельной миграцией <c>AddRecapUserRehearsalHourView</c>:
    /// список <see cref="RehearsalStatements"/> уже применён выпущенной миграцией, поэтому новые
    /// вьюхи добавляются только сюда.
    /// </summary>
    public static IReadOnlyList<string> HourStatements { get; } =
    [
        UserRehearsalHourView,
    ];

    /// <summary>Полный DDL рекапа — для инициализатора и тестовых setup'ов.</summary>
    public static IReadOnlyList<string> AllStatements { get; } =
        [.. Statements, .. RehearsalStatements, .. HourStatements];

    /// <summary>
    /// Создаёт (или пересоздаёт) функцию и вьюхи рекапа. Идемпотентно: можно звать на каждом старте.
    /// Нужно и в Development (EnsureCreated схему вьюх не создаёт), и после миграций в prod.
    /// </summary>
    public static async Task EnsureAsync(DbContext db, CancellationToken cancellationToken = default)
    {
        foreach (var statement in AllStatements)
            await db.Database.ExecuteSqlRawAsync(statement, cancellationToken);
    }
}
