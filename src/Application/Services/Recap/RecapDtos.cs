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
    RecapLongestSongDto? LongestSong,
    RecapDebutSongDto? DebutSong,
    int? RankTopPercent,
    int? FirstYear);

/// <summary>Роль участника и число его песен в ней.</summary>
public sealed record RecapRoleSongsDto(string Role, int Songs);

/// <summary>Соигрок: имя, аватар и число общих песен.</summary>
public sealed record RecapCopilotDto(Guid UserId, string DisplayName, string? AvatarUrl, int SharedSongs);

/// <summary>Песня, в которой участник дольше всех: когда вступил и сколько дней в составе.</summary>
public sealed record RecapLongestSongDto(string Title, string Artist, DateTimeOffset JoinedAt, int Days);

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
    IReadOnlyList<RecapWeekdayDto> RehearsalWeekdays,
    RecapOrchestraDto? OrchestraPerson,
    RecapRoadieOfYearDto? RoadieOfYear,
    RecapOldestSongDto? OldestSong);

/// <summary>Итоги года: песни, участники, роли, роуди, репетиции.</summary>
public sealed record RecapClubTotalsDto(
    int SongsInYear,
    int SongsTotal,
    int NewMembers,
    int Assignments,
    int RoadieAccepted,
    int RoadieCreated,
    int Rehearsals);

/// <summary>Артист и число его песен года.</summary>
public sealed record RecapArtistDto(string Artist, int Songs);

/// <summary>Песня с размером состава и первыми именами.</summary>
public sealed record RecapLineupDto(Guid SongId, string Title, string Artist, int People, IReadOnlyList<string> Members);

/// <summary>Нормализованная роль года: назначения и разные песни.</summary>
public sealed record RecapClubRoleDto(string Role, int Assignments, int Songs);

/// <summary>Месяц года и число добавленных песен.</summary>
public sealed record RecapMonthDto(int Month, int Songs);

/// <summary>Брони репетиций в этот день недели (0 — воскресенье).</summary>
public sealed record RecapWeekdayDto(int Weekday, int Bookings);

/// <summary>«Человек-оркестр»: больше всех разных ролей за год.</summary>
public sealed record RecapOrchestraDto(Guid UserId, string DisplayName, string? AvatarUrl, int Roles, int Songs);

/// <summary>Роуди года: больше всех принятых заявок.</summary>
public sealed record RecapRoadieOfYearDto(Guid UserId, string DisplayName, string? AvatarUrl, int Accepted, int Created);

/// <summary>Самая старая песня в системе.</summary>
public sealed record RecapOldestSongDto(string Title, string Artist, DateTimeOffset CreatedAt);
