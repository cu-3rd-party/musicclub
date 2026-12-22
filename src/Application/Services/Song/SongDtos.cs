namespace CuMusicClub.Application.Services.Song;

public sealed record SongDto(
    Guid Id,
    string Title,
    string Artist,
    string? Description,
    string Url,
    string? ThumbnailUrl,
    bool Featured,
    SongUserDto CreatedBy,
    IReadOnlyList<RoleDto> Roles,
    SongUserDto? Roadie,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public bool IsFull
    {
        get
        {
            return Roles.All(r => r.Assignment != null);
        }
    }
}

public sealed record SongUserDto(Guid Id, string DisplayName, string? UserName, string? AvatarUrl, long? TgUserId = null);

public sealed record RoleAssignmentDto(Guid Id, SongUserDto User, DateTimeOffset JoinedAt);

/// <summary>
/// Оч используется в эндпоинте /users/me/assignments ибо там инфу о текущем юзере возвращать не надо, а вернуть инфу
/// о песне надо ибо их много разных
/// </summary>
/// <param name="Id"></param>
/// <param name="Song"></param>
/// <param name="Title"></param>
/// <param name="JoinedAt"></param>
/// <param name="Participants">Все участники песни (состав), нужен для группировки похожих составов в профиле</param>
/// <param name="IsFull">Все роли песни заняты</param>
public sealed record SongRoleAssignment(Guid RoleAssignmentId, ShortSongDto Song, string Title, DateTimeOffset JoinedAt,
    IReadOnlyList<SongUserDto> Participants, bool IsFull);

/// <summary>
/// тоже самое, используется по сути только в /users/me/assignments ибо там полная инфа о песне не нужна совсем
/// </summary>
/// <param name="Id"></param>
/// <param name="Title"></param>
/// <param name="Artist"></param>
public sealed record ShortSongDto(Guid Id, string Title, string Artist, string? ThumbnailUrl);

public sealed record RoleDto(Guid Id, string Title, RoleAssignmentDto? Assignment);

public sealed record PermissionsDto(
    bool EditOwnParticipation,
    bool EditAnyParticipation,
    bool EditOwnSongs,
    bool EditAnySongs,
    bool EditFeaturedSongs,
    bool EditEvents,
    bool EditTracklists);

/// <summary>
/// Страница кандидатов для роли песни. <see cref="Users"/> — сама страница (в режиме assign первым
/// идёт сам пользователь), <see cref="TotalCount"/> — сколько всего подходящих людей,
/// <see cref="HasMore"/> — есть ли ещё страницы.
/// </summary>
public sealed record RoleCandidatesDto(
    IReadOnlyList<SongUserDto> Users,
    int Page = 1,
    int PageSize = 0,
    int TotalCount = 0,
    bool HasMore = false);

public sealed record ListSongsResultDto(IReadOnlyList<SongDto> Songs, string? NextPageToken);

public sealed record CreateSongRequest(
    string Title,
    string Artist,
    string? Description,
    string Url,
    Guid? ThumbnailDataEntryId,
    bool Featured,
    IReadOnlyList<string>? AvailableRoles);

public sealed record UpdateSongRequest(
    string Title,
    string Artist,
    string? Description,
    string Url,
    Guid? ThumbnailDataEntryId,
    bool Featured,
    IReadOnlyList<string>? AvailableRoles,
    // Явное удаление обложки: ThumbnailDataEntryId = null без флага — это «оставить прежнюю»
    bool RemoveThumbnail = false);
