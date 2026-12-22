namespace CuMusicClub.Application.Services.Recap;

/// <summary>
/// Личный рекап участника за год. Пустые блоки (нет ролей, нет соигроков, нет роуди-заявок)
/// приходят пустыми списками/нулями — фронт такие блоки просто не рисует.
/// </summary>
public sealed record RecapMeDto(
    int Year,
    string DisplayName,
    string? AvatarUrl,
    int SongsTotal,
    int SongsNewThisYear,
    IReadOnlyList<RecapRoleSongsDto> RolesTop,
    int RolesDistinct,
    IReadOnlyList<RecapCopilotDto> CopilotsTop,
    int CopilotsTotal,
    int RoadieAccepted,
    int RoadieCreated,
    RecapMyRehearsalsDto? Rehearsals,
    RecapDebutSongDto? DebutSong,
    int? RankTopPercent,
    int? FirstYear);

/// <summary>Роль участника и число его песен в ней.</summary>
public sealed record RecapRoleSongsDto(string Role, int Songs);

/// <summary>Соигрок: имя, аватар и число общих песен.</summary>
public sealed record RecapCopilotDto(Guid UserId, string DisplayName, string? AvatarUrl, int SharedSongs);

/// <summary>
/// Репетиции песен состава участника за год.
/// <c>byHour</c> — 24 числа: сколько репетиций начиналось в каждый час суток по времени зала (Europe/Moscow),
/// <c>peakHour</c> — самый частый час (<c>null</c>, если репетиций нет). Общее число — <c>rehearsals</c>,
/// отдельного счётчика не заводим.
/// </summary>
public sealed record RecapMyRehearsalsDto(
    int Rehearsals,
    int Songs,
    string? TopSongTitle,
    string? TopSongArtist,
    int TopSongRehearsals,
    IReadOnlyList<int> ByHour,
    int? PeakHour);

/// <summary>Песня-премьера года с самым большим составом, где участник в составе.</summary>
public sealed record RecapDebutSongDto(string Title, string Artist, int People, DateTimeOffset CreatedAt);

/// <summary>Клубная сводка года — общая для всех, кэшируется.</summary>
public sealed record RecapClubDto(
    int Year,
    RecapClubTotalsDto Totals,
    IReadOnlyList<RecapArtistDto> TopArtists,
    IReadOnlyList<RecapLineupDto> BiggestLineups,
    IReadOnlyList<RecapClubRoleDto> RolesYear,
    IReadOnlyList<RecapMonthDto> Months,
    IReadOnlyList<RecapWeekdayDto> BookingsByWeekday,
    RecapRehearsalsDto? Rehearsals,
    RecapOrchestraDto? OrchestraPerson,
    RecapRoadieOfYearDto? RoadieOfYear,
    RecapPeopleGraphDto PeopleGraph);

/// <summary>
/// Граф клуба: узлы — участники песен года, рёбра — общие песни.
/// <c>Source</c>/<c>Target</c> — id участников в виде строк, пара всегда <c>source &lt; target</c>.
/// </summary>
public sealed record RecapPeopleGraphDto(
    IReadOnlyList<RecapPeopleNodeDto> Nodes,
    IReadOnlyList<RecapPeopleLinkDto> Links);

/// <summary>Узел графа: участник, аватар (может быть пустым) и число песен года.</summary>
public sealed record RecapPeopleNodeDto(string Id, string Name, string? AvatarUrl, int Songs);

/// <summary>Ребро графа: пара участников и число разных общих песен года.</summary>
public sealed record RecapPeopleLinkDto(string Source, string Target, int Weight);

/// <summary>Итоги года: песни, участники, роли, роуди, репетиции и брони.</summary>
public sealed record RecapClubTotalsDto(
    int SongsInYear,
    int SongsTotal,
    int NewMembers,
    int Assignments,
    int RoadieAccepted,
    int RoadieCreated,
    int Rehearsals,
    int Bookings);

/// <summary>Артист и число его песен года.</summary>
public sealed record RecapArtistDto(string Artist, int Songs);

/// <summary>Песня с размером состава и первыми именами.</summary>
public sealed record RecapLineupDto(Guid SongId, string Title, string Artist, int People, IReadOnlyList<string> Members);

/// <summary>Нормализованная роль года: назначения и разные песни.</summary>
public sealed record RecapClubRoleDto(string Role, int Assignments, int Songs);

/// <summary>Месяц года и число (песен или репетиций).</summary>
public sealed record RecapMonthDto(int Month, int Count);

/// <summary>События в этот день недели (0 — воскресенье).</summary>
public sealed record RecapWeekdayDto(int Weekday, int Count);

/// <summary>«Человек-оркестр»: больше всех разных ролей за год.</summary>
public sealed record RecapOrchestraDto(Guid UserId, string DisplayName, string? AvatarUrl, int Roles, int Songs);

/// <summary>Роуди года: больше всех принятых заявок.</summary>
public sealed record RecapRoadieOfYearDto(Guid UserId, string DisplayName, string? AvatarUrl, int Accepted, int Created);

/// <summary>Репетиции года из календаря зала: итоги, месяцы, топ песен, когда собираемся.</summary>
public sealed record RecapRehearsalsDto(
    int Total,
    double Hours,
    int Songs,
    int Matched,
    int ClubEvents,
    IReadOnlyList<RecapMonthDto> Months,
    IReadOnlyList<RecapRehearsalSongDto> TopSongs,
    IReadOnlyList<RecapWeekdayDto> Weekdays,
    int? TypicalStartHour,
    int TypicalStartRehearsals);

/// <summary>Песня и число её репетиций за год.</summary>
public sealed record RecapRehearsalSongDto(
    Guid SongId,
    string Title,
    string Artist,
    int Rehearsals,
    DateTimeOffset LastAt);
