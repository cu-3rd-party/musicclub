using CuMusicClub.Domain.Abstractions;
using CuMusicClub.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CuMusicClub.Infrastructure.Data.Repositories;

public sealed class ApplicationUserRepository(ApplicationDbContext dbContext)
    : Repository<ApplicationUser>(dbContext), IApplicationUserRepository
{
    /// <summary>Вес точного совпадения названия роли относительно похожего.</summary>
    private const int ExactRoleMatchWeight = 2;

    public async Task<ApplicationUser?> FindByTgUserIdAsync(long tgUserId, CancellationToken cancellationToken = default)
    {
        return await DbSet.FirstOrDefaultAsync(u => u.TgUserId == tgUserId, cancellationToken);
    }

    public async Task<IReadOnlyList<ApplicationUser>> GetUsersWithoutPermissionsAsync(int limit,
        CancellationToken cancellationToken = default)
    {
        return await dbContext.Users
            .Where(u => !dbContext.UserPermissions.Any(p => p.UserId == u.Id))
            .OrderBy(u => u.Id)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<string>> GetPermissionsAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        return await dbContext.UserPermissions
            .Where(p => p.UserId == userId)
            .Select(p => p.Permission)
            .ToListAsync(cancellationToken);
    }

    public async Task GrantPermissionsAsync(Guid userId,
        IEnumerable<string> permissions,
        CancellationToken cancellationToken = default)
    {
        var distinct = permissions.Distinct(StringComparer.Ordinal).ToList();
        if (distinct.Count == 0) return;

        var existing = await dbContext.UserPermissions
            .Where(p => p.UserId == userId)
            .Select(p => p.Permission)
            .ToListAsync(cancellationToken);
        var existingSet = existing.ToHashSet(StringComparer.Ordinal);

        foreach (var permission in distinct)
        {
            if (existingSet.Contains(permission)) continue;
            await dbContext.UserPermissions.AddAsync(new UserPermission
            {
                UserId = userId,
                Permission = permission,
            }, cancellationToken);
        }
    }

    public async Task<IReadOnlyList<ApplicationUser>> GetUsersByPermissionAsync(string permission,
        CancellationToken cancellationToken = default)
    {
        var permissionUserIds = dbContext.UserPermissions
            .Where(up => up.Permission == permission)
            .Select(up => up.UserId);

        return await dbContext.Users
            .Where(u => permissionUserIds.Contains(u.Id))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ApplicationUser>> GetUsersAsync(string? query,
        CancellationToken cancellationToken = default)
    {
        var users = dbContext.Users.Include(u => u.Preferences).AsQueryable();

        if (!string.IsNullOrWhiteSpace(query))
        {
            var lowered = query.Trim().ToLowerInvariant();
            users = users.Where(u =>
                u.DisplayName.ToLower().Contains(lowered) ||
                (u.UserName != null && u.UserName.ToLower().Contains(lowered)));
        }

        return await users.OrderBy(u => u.DisplayName).ToListAsync(cancellationToken);
    }

    public async Task<UserDirectoryPage> GetUsersPageAsync(UserDirectoryQuery query,
        CancellationToken cancellationToken = default)
    {
        var users = dbContext.Users.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var lowered = query.Search.Trim().ToLowerInvariant();
            users = users.Where(u =>
                u.DisplayName.ToLower().Contains(lowered) ||
                (u.FirstName != null && u.FirstName.ToLower().Contains(lowered)) ||
                (u.LastName != null && u.LastName.ToLower().Contains(lowered)) ||
                (u.UserName != null && u.UserName.ToLower().Contains(lowered)));
        }

        var includeIds = query.IncludeUserIds.ToArray();
        if (includeIds.Length > 0) users = users.Where(u => includeIds.Contains(u.Id));

        var excludeIds = query.ExcludeUserIds.ToArray();
        if (excludeIds.Length > 0) users = users.Where(u => !excludeIds.Contains(u.Id));

        switch (query.Privacy)
        {
            case UserPrivacyFilter.AllowAdding:
                users = users.Where(u => u.Preferences == null || u.Preferences.AllowAdding);
                break;
            case UserPrivacyFilter.AllowRemoving:
                users = users.Where(u => u.Preferences == null || u.Preferences.AllowRemoving);
                break;
        }

        var totalCount = await users.CountAsync(cancellationToken);

        var exactTitles = query.ExactRoleTitles.Distinct(StringComparer.Ordinal).ToArray();
        var relatedTitles = query.RelatedRoleTitles.Distinct(StringComparer.Ordinal).ToArray();

        // Счёт совпадений ролей — коррелированные подзапросы в SQL: предпочтения из профиля
        // (users_preferred_roles) плюс роли, которые человек уже играл (song_role_assignment -> song_role).
        var scored = users.Select(u => new ScoredUser
        {
            User = u,
            ExactScore = u.PreferredRoles.Count(r => exactTitles.Contains(r.Title)) * ExactRoleMatchWeight
                         + dbContext.SongRoleAssignments
                             .Where(a => a.UserId == u.Id && exactTitles.Contains(a.SongRole.RoleTitle))
                             .Select(a => a.SongRole.RoleTitle)
                             .Distinct()
                             .Count() * ExactRoleMatchWeight,
            RelatedScore = u.PreferredRoles.Count(r => relatedTitles.Contains(r.Title))
                           + dbContext.SongRoleAssignments
                               .Where(a => a.UserId == u.Id && relatedTitles.Contains(a.SongRole.RoleTitle))
                               .Select(a => a.SongRole.RoleTitle)
                               .Distinct()
                               .Count(),
        });

        var ordered = query.PinFirstUserId is { } pinUserId
            ? scored
                .OrderByDescending(x => x.User.Id == pinUserId)
                .ThenByDescending(x => x.ExactScore)
                .ThenByDescending(x => x.RelatedScore)
            : scored
                .OrderByDescending(x => x.ExactScore)
                .ThenByDescending(x => x.RelatedScore);

        var page = await ordered
            .ThenBy(x => x.User.DisplayName)
            .ThenBy(x => x.User.Id)
            .Skip(query.Skip)
            .Take(query.Take)
            .ToListAsync(cancellationToken);

        return new UserDirectoryPage(page.Select(x => x.User).ToList(), totalCount);
    }

    public async Task<IReadOnlyList<string>> GetKnownRoleTitlesAsync(CancellationToken cancellationToken = default)
    {
        var baseTitles = dbContext.Set<RoleTitle>().AsNoTracking().Select(r => r.Title);
        var songRoleTitles = dbContext.SongRoles.AsNoTracking().Select(r => r.RoleTitle);

        return await baseTitles
            .Concat(songRoleTitles)
            .Where(title => title != null && title != "")
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    public async Task<UserPreferences?> GetPreferencesAsync(Guid userId,
        CancellationToken cancellationToken = default)
    {
        return await dbContext.UserPreferencesEnumerable
            .FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);
    }

    public async Task SetPreferencesAsync(Guid userId,
        bool allowAdding,
        bool allowRemoving,
        CancellationToken cancellationToken = default)
    {
        var prefs = await dbContext.UserPreferencesEnumerable
            .FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);

        if (prefs == null)
        {
            prefs = new UserPreferences
            {
                UserId = userId,
                AllowAdding = allowAdding,
                AllowRemoving = allowRemoving,
            };
            await dbContext.UserPreferencesEnumerable.AddAsync(prefs, cancellationToken);
        }
        else
        {
            prefs.AllowAdding = allowAdding;
            prefs.AllowRemoving = allowRemoving;
        }
    }
    
    public async Task<ApplicationUser?> FindByYandexLoginAsync(string yandexLogin, CancellationToken cancellationToken = default)
    {
        return await DbSet.FirstOrDefaultAsync(u => u.YandexLogin == yandexLogin, cancellationToken);
    }

    /// <summary>Проекция для сортировки: человек и его совпадения по ролям.</summary>
    private sealed class ScoredUser
    {
        public ApplicationUser User { get; set; } = null!;
        public int ExactScore { get; set; }
        public int RelatedScore { get; set; }
    }
}
