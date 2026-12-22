namespace CuMusicClub.Domain.Abstractions;

/// <summary>Итоги года по клубу (строки <c>recap_*</c>).</summary>
public sealed record RecapTotals(
    int SongsInYear,
    int SongsTotal,
    int NewMembers,
    int Assignments,
    int RoadieCreated,
    int RoadieAccepted,
    int Rehearsals);

/// <summary>Артист и число песен.</summary>
public sealed record RecapArtist(string Artist, int Songs);

/// <summary>Песня с размером состава.</summary>
public sealed record RecapLineup(Guid SongId, string Title, string Artist, int People);

/// <summary>Имя участника состава для конкретной песни.</summary>
public sealed record RecapLineupMember(Guid SongId, string DisplayName);

/// <summary>Нормализованная роль: назначения и разные песни.</summary>
public sealed record RecapRoleCount(string Role, int Assignments, int Songs);

/// <summary>Месяц года: песни и назначения.</summary>
public sealed record RecapMonth(int Month, int Songs, int Assignments);

/// <summary>Брони репетиций по дню недели (0 — воскресенье).</summary>
public sealed record RecapBookingDay(int Weekday, int Bookings);

/// <summary>Участник с числом разных ролей и песен за год.</summary>
public sealed record RecapPerson(Guid UserId, string DisplayName, string? AvatarUrl, int Roles, int Songs);

/// <summary>Роуди с числом созданных и принятых заявок.</summary>
public sealed record RecapRoadiePerson(Guid UserId, string DisplayName, string? AvatarUrl, int Created, int Accepted);

/// <summary>Песня (минимальные поля для рекапа).</summary>
public sealed record RecapSong(Guid Id, string Title, string Artist, DateTimeOffset CreatedAt);

/// <summary>Песня участника с датой вступления.</summary>
public sealed record RecapUserSong(
    Guid SongId,
    string Title,
    string Artist,
    DateTimeOffset SongCreatedAt,
    DateTimeOffset JoinedAt);

/// <summary>Роль участника и число его песен в ней.</summary>
public sealed record RecapUserRole(string Role, int Songs);

/// <summary>Соигрок: сколько общих песен.</summary>
public sealed record RecapCopilot(Guid UserId, string DisplayName, string? AvatarUrl, int SharedSongs);

/// <summary>Топ соигроков и их общее количество.</summary>
public sealed record RecapCopilots(IReadOnlyList<RecapCopilot> Top, int Total);

/// <summary>Роуди-заявки участника за год.</summary>
public sealed record RecapUserRoadie(int Created, int Accepted);

/// <summary>Число песен участника (для перцентиля).</summary>
public sealed record RecapUserSongsCount(Guid UserId, int Songs);

/// <summary>Песня-премьера года, в которой участник в составе.</summary>
public sealed record RecapDebutSong(string Title, string Artist, int People, DateTimeOffset CreatedAt);

/// <summary>
/// Агрегаты рекапа года. Вся статистика считается в SQL по вьюхам <c>recap_*</c>:
/// репозиторий не выгружает таблицы в память и не собирает суммы в C#.
/// </summary>
public interface IRecapRepository
{
    // --- клубная часть ---
    Task<RecapTotals> GetClubTotalsAsync(int year, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecapMonth>> GetMonthsAsync(int year, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecapArtist>> GetTopArtistsAsync(int year, int take, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecapLineup>> GetBiggestLineupsAsync(int take, CancellationToken cancellationToken = default);

    /// <summary>Первые <paramref name="perSong"/> имён состава для указанных песен.</summary>
    Task<IReadOnlyList<RecapLineupMember>> GetLineupMembersAsync(IReadOnlyCollection<Guid> songIds,
        int perSong,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecapRoleCount>> GetClubRolesAsync(int year, int take, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecapBookingDay>> GetBookingDaysAsync(int year, CancellationToken cancellationToken = default);

    Task<RecapPerson?> GetOrchestraPersonAsync(int year, CancellationToken cancellationToken = default);

    Task<RecapRoadiePerson?> GetRoadieOfYearAsync(int year, CancellationToken cancellationToken = default);

    Task<RecapSong?> GetOldestSongAsync(CancellationToken cancellationToken = default);

    // --- личная часть ---
    Task<IReadOnlyList<RecapUserSong>> GetUserSongsAsync(Guid userId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<RecapUserRole>> GetUserRolesAsync(Guid userId,
        int year,
        int take,
        CancellationToken cancellationToken = default);

    Task<RecapCopilots> GetUserCopilotsAsync(Guid userId, int take, CancellationToken cancellationToken = default);

    Task<RecapUserRoadie> GetUserRoadieAsync(Guid userId, int year, CancellationToken cancellationToken = default);

    /// <summary>Число песен каждого участника — для перцентиля «топ N%».</summary>
    Task<IReadOnlyList<RecapUserSongsCount>> GetUserSongCountsAsync(CancellationToken cancellationToken = default);

    Task<RecapDebutSong?> GetDebutSongAsync(Guid userId, int year, CancellationToken cancellationToken = default);
}
