using System.Security.Claims;
using CuMusicClub.Application.Common.Auth;
using CuMusicClub.Application.Common.Exceptions;
using CuMusicClub.Application.Services.Song;
using CuMusicClub.Domain.Abstractions;
using CuMusicClub.Domain.Entities;

namespace CuMusicClub.Application.Services.Song;

public partial class SongService
{
    public async Task<RoleCandidatesDto> GetRoleCandidatesAsync(
        Guid songId,
        Guid roleId,
        string? query,
        string? mode,
        int page,
        int pageSize,
        ClaimsPrincipal currentUser,
        CancellationToken cancellationToken)
    {
        var requester = await users.FindByIdAsync(currentUser.GetUserId())
                        ?? throw new UnauthorizedAccessException();
        var permissions = await permissionService.GetPermissionValuesAsync(requester, cancellationToken);
        var hasEditOwn = permissions.Contains(Domain.Constants.Permission.ParticipationEditOwn);
        var hasEditAny = permissions.Contains(Domain.Constants.Permission.ParticipationEditAny);

        var pageNumber = page < 1 ? 1 : page;
        var size = pageSize <= 0 || pageSize > MaxCandidatesPageSize ? DefaultCandidatesPageSize : pageSize;
        var skip = (pageNumber - 1) * size;

        if (string.Equals(mode, "remove", StringComparison.OrdinalIgnoreCase))
            return await GetRemovableMembersPageAsync(songId,
                requester,
                query,
                pageNumber,
                size,
                skip,
                hasEditOwn,
                hasEditAny,
                cancellationToken);

        return await GetAssignableUsersPageAsync(songId,
            roleId,
            requester,
            query,
            pageNumber,
            size,
            skip,
            hasEditOwn,
            hasEditAny,
            cancellationToken);
    }

    private async Task<RoleCandidatesDto> GetAssignableUsersPageAsync(
        Guid songId,
        Guid roleId,
        ApplicationUser requester,
        string? query,
        int page,
        int pageSize,
        int skip,
        bool hasEditOwn,
        bool hasEditAny,
        CancellationToken cancellationToken)
    {
        var role = await songRoles.FindByIdWithSongAndAssignmentAsync(roleId, cancellationToken);
        if (role == null || role.SongId != songId)
            throw new NotFoundException(roleId.ToString(), nameof(SongRole));
        if (role.Assignment != null) return EmptyPage(page, pageSize);

        // Без права добавлять никого не вернём.
        if (!hasEditOwn && !hasEditAny) return EmptyPage(page, pageSize);

        var memberIds = (await songRoleAssignments.GetMemberUserIdsBySongIdAsync(songId, cancellationToken))
            .ToHashSet();

        // Себя показываем первым (за себя можно всегда, если есть право), но только пока человек не в песне.
        var includeSelf = hasEditOwn && !memberIds.Contains(requester.Id) && MatchesSearch(requester, query);
        var selfOnThisPage = includeSelf && page == 1;

        var (exactRoleTitles, relatedRoleTitles) = hasEditAny
            ? RoleRelevance.SelectRelevantTitles(role.RoleTitle, await users.GetKnownRoleTitlesAsync(cancellationToken))
            : ([], []);

        var directory = new UserDirectoryPage([], 0);
        if (hasEditAny)
        {
            // Себя исключаем из SQL-выборки: он добавляется в начало страницы отдельно.
            var excludedIds = memberIds.Append(requester.Id).ToList();
            directory = await users.GetUsersPageAsync(new UserDirectoryQuery(
                    query,
                    skip,
                    pageSize,
                    IncludeUserIds: [],
                    ExcludeUserIds: excludedIds,
                    Privacy: UserPrivacyFilter.AllowAdding,
                    ExactRoleTitles: exactRoleTitles,
                    RelatedRoleTitles: relatedRoleTitles,
                    PinFirstUserId: null),
                cancellationToken);
        }

        var result = new List<SongUserDto>();
        if (selfOnThisPage) result.Add(MapUser(requester));
        result.AddRange(directory.Users.Select(MapUser));

        var totalCount = directory.TotalCount + (includeSelf ? 1 : 0);
        var hasMore = skip + directory.Users.Count < directory.TotalCount;

        return new RoleCandidatesDto(result, page, pageSize, totalCount, hasMore);
    }

    private async Task<RoleCandidatesDto> GetRemovableMembersPageAsync(
        Guid songId,
        ApplicationUser requester,
        string? query,
        int page,
        int pageSize,
        int skip,
        bool hasEditOwn,
        bool hasEditAny,
        CancellationToken cancellationToken)
    {
        var memberIds = (await songRoleAssignments.GetMemberUserIdsBySongIdAsync(songId, cancellationToken))
            .ToHashSet();

        // Себя можно снять при edit_own, остальных — при edit_any (и если они не запретили снятие).
        var canRemoveSelf = hasEditOwn && memberIds.Contains(requester.Id);
        if (!hasEditAny && !canRemoveSelf) return EmptyPage(page, pageSize);

        var includeSelf = canRemoveSelf && MatchesSearch(requester, query);

        var includeIds = hasEditAny
            ? memberIds.Where(id => id != requester.Id).ToList()
            : [];
        var privacy = hasEditAny ? UserPrivacyFilter.AllowRemoving : UserPrivacyFilter.Any;

        var directory = includeIds.Count == 0
            ? new UserDirectoryPage([], 0)
            : await users.GetUsersPageAsync(new UserDirectoryQuery(
                    query,
                    skip,
                    pageSize,
                    IncludeUserIds: includeIds,
                    ExcludeUserIds: [],
                    Privacy: privacy,
                    ExactRoleTitles: [],
                    RelatedRoleTitles: [],
                    PinFirstUserId: null),
                cancellationToken);

        var result = new List<SongUserDto>();
        var selfOnThisPage = includeSelf && page == 1;
        if (selfOnThisPage) result.Add(MapUser(requester));
        result.AddRange(directory.Users.Select(MapUser));

        var totalCount = directory.TotalCount + (includeSelf ? 1 : 0);
        var hasMore = skip + directory.Users.Count < directory.TotalCount;

        return new RoleCandidatesDto(result, page, pageSize, totalCount, hasMore);
    }

    private static RoleCandidatesDto EmptyPage(int page, int pageSize)
    {
        return new RoleCandidatesDto([], page, pageSize, 0, false);
    }

    /// <summary>Совпадает ли человек с поисковым запросом (те же поля, что и в SQL-фильтре).</summary>
    private static bool MatchesSearch(ApplicationUser user, string? query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;

        var lowered = query.Trim().ToLowerInvariant();
        return user.DisplayName.ToLowerInvariant().Contains(lowered)
               || (user.UserName?.ToLowerInvariant().Contains(lowered) ?? false)
               || (user.FirstName?.ToLowerInvariant().Contains(lowered) ?? false)
               || (user.LastName?.ToLowerInvariant().Contains(lowered) ?? false);
    }

    private static SongUserDto MapUser(ApplicationUser user)
    {
        return new SongUserDto(user.Id, user.DisplayName, user.UserName, user.AvatarUrl, user.TgUserId);
    }
}
