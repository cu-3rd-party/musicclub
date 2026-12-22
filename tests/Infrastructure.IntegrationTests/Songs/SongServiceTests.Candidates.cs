using System.Security.Claims;
using CuMusicClub.Application.Services.Song;
using CuMusicClub.Domain.Abstractions;
using CuMusicClub.Domain.Entities;
using CuMusicClub.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CuMusicClub.Infrastructure.IntegrationTests.Songs;

public partial class SongServiceTests
{
    private static async Task AddPreferredRolesAsync(Guid userId, params string[] titles)
    {
        using var scope = FunctionalTestSetup.ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var user = await db.Users.Include(u => u.PreferredRoles).FirstAsync(u => u.Id == userId);

        foreach (var title in titles)
        {
            var role = await db.Set<RoleTitle>().FirstOrDefaultAsync(r => r.Title == title);
            if (role is null)
            {
                role = new RoleTitle { Title = title };
                db.Set<RoleTitle>().Add(role);
                await db.SaveChangesAsync();
            }

            if (user.PreferredRoles.All(r => r.Id != role.Id)) user.PreferredRoles.Add(role);
        }

        await db.SaveChangesAsync();
    }

    private static async Task<List<Guid>> CollectAllCandidatesAsync(ClaimsPrincipal principal,
        Guid songId,
        Guid roleId,
        string? query = null,
        int pageSize = 10)
    {
        using var scope = new SongScope();
        var ids = new List<Guid>();

        for (var page = 1;; page++)
        {
            var result = await scope.Songs.GetRoleCandidatesAsync(songId,
                roleId,
                query,
                null,
                page,
                pageSize,
                principal,
                CancellationToken.None);

            ids.AddRange(result.Users.Select(u => u.Id));
            if (!result.HasMore) break;
            if (page > 50) throw new InvalidOperationException("Пагинация не завершается");
        }

        return ids;
    }

    [Test]
    public async Task Candidates_ArePaginated_WithTotalCount()
    {
        var (_, principal) = await CreateUserAsync("requester", editAnyParticipation: true);
        var songId = await SeedSongAsync(roles: ["Вокал"]);
        var roleId = await FindRoleIdAsync(songId, "Вокал");

        for (var i = 0; i < 25; i++) await CreateUserAsync($"member{i:D2}");

        using var scope = new SongScope();

        var first = await scope.Songs.GetRoleCandidatesAsync(songId, roleId, null, null, 1, 10, principal,
            CancellationToken.None);
        var last = await scope.Songs.GetRoleCandidatesAsync(songId, roleId, null, null, 3, 10, principal,
            CancellationToken.None);

        first
            .Users.Count.ShouldBe(10);
        first
            .TotalCount.ShouldBe(25);
        first
            .Page.ShouldBe(1);
        first
            .PageSize.ShouldBe(10);
        first
            .HasMore.ShouldBeTrue();

        last
            .Users.Count.ShouldBe(5);
        last
            .HasMore.ShouldBeFalse();
    }

    [Test]
    public async Task Candidates_AllPagesTogether_CoverEveryoneOnce()
    {
        var (_, principal) = await CreateUserAsync("requester", editAnyParticipation: true);
        var songId = await SeedSongAsync(roles: ["Вокал"]);
        var roleId = await FindRoleIdAsync(songId, "Вокал");

        var created = new List<Guid>();
        for (var i = 0; i < 7; i++)
        {
            var (user, _) = await CreateUserAsync($"singer{i}");
            created.Add(user.Id);
        }

        var ids = await CollectAllCandidatesAsync(principal, songId, roleId, pageSize: 3);

        ids.Count.ShouldBe(7);
        ids.Distinct()
            .Count()
            .ShouldBe(7);
        ids.ShouldBe(created, ignoreOrder: true);
    }

    [Test]
    public async Task Candidates_Search_FiltersByName()
    {
        var (_, principal) = await CreateUserAsync("requester", editAnyParticipation: true);
        var songId = await SeedSongAsync(roles: ["Вокал"]);
        var roleId = await FindRoleIdAsync(songId, "Вокал");

        var (alpha, _) = await CreateUserAsync("alpha");
        await CreateUserAsync("beta");

        using var scope = new SongScope();
        var result = await scope.Songs.GetRoleCandidatesAsync(songId, roleId, "alpha", null, 1, 20, principal,
            CancellationToken.None);

        result
            .Users.Count.ShouldBe(1);
        result
            .Users.Single()
            .Id.ShouldBe(alpha.Id);
        result
            .TotalCount.ShouldBe(1);
    }

    [Test]
    public async Task Candidates_SortsPeopleWithMatchingRoleFirst()
    {
        var (_, principal) = await CreateUserAsync("requester", editAnyParticipation: true);
        var songId = await SeedSongAsync(roles: ["Барабаны"]);
        var roleId = await FindRoleIdAsync(songId, "Барабаны");

        var (plain, _) = await CreateUserAsync("plain");
        var (related, _) = await CreateUserAsync("related");
        var (exact, _) = await CreateUserAsync("exact");

        // «Ударные» — синоним барабанов, «Барабаны» — точное совпадение
        await AddPreferredRolesAsync(related.Id, "Ударные");
        await AddPreferredRolesAsync(exact.Id, "Барабаны");

        var ids = await CollectAllCandidatesAsync(principal, songId, roleId, pageSize: 10);

        ids.IndexOf(exact.Id)
            .ShouldBeLessThan(ids.IndexOf(related.Id));
        ids.IndexOf(related.Id)
            .ShouldBeLessThan(ids.IndexOf(plain.Id));
    }

    [Test]
    public async Task Candidates_MoreMatchingRoles_RankHigher()
    {
        var (_, principal) = await CreateUserAsync("requester", editAnyParticipation: true);
        var songId = await SeedSongAsync(roles: ["Барабаны"]);
        var roleId = await FindRoleIdAsync(songId, "Барабаны");

        var (single, _) = await CreateUserAsync("single");
        var (many, _) = await CreateUserAsync("many");

        await AddPreferredRolesAsync(single.Id, "Барабаны");
        await AddPreferredRolesAsync(many.Id, "Барабаны", "Ударные");

        var ids = await CollectAllCandidatesAsync(principal, songId, roleId, pageSize: 10);

        ids.IndexOf(many.Id)
            .ShouldBeLessThan(ids.IndexOf(single.Id));
    }

    [Test]
    public async Task Candidates_HistoryRoles_CountAsMatching()
    {
        var (_, principal) = await CreateUserAsync("requester", editAnyParticipation: true);
        var songId = await SeedSongAsync(roles: ["Ударные"]);
        var roleId = await FindRoleIdAsync(songId, "Ударные");

        var (drummer, _) = await CreateUserAsync("drummer");
        var (plain, _) = await CreateUserAsync("plain");

        // Человек уже играл на барабанах в другой песне — роль в свободном написании
        var otherSongId = await SeedSongAsync(title: "Other", roles: ["барабаны"]);
        await SeedAssignmentAsync(otherSongId, "барабаны", drummer.Id);

        var ids = await CollectAllCandidatesAsync(principal, songId, roleId, pageSize: 10);

        ids.IndexOf(drummer.Id)
            .ShouldBeLessThan(ids.IndexOf(plain.Id));
    }

    [Test]
    public async Task Candidates_WithoutRoleContext_SortByName()
    {
        var (_, principal) = await CreateUserAsync("requester", editAnyParticipation: true);
        var songId = await SeedSongAsync(roles: ["Стихи"]);
        var roleId = await FindRoleIdAsync(songId, "Стихи");

        var (zulu, _) = await CreateUserAsync("zulu");
        var (alpha, _) = await CreateUserAsync("alpha");

        var ids = await CollectAllCandidatesAsync(principal, songId, roleId, pageSize: 10);

        ids.IndexOf(alpha.Id)
            .ShouldBeLessThan(ids.IndexOf(zulu.Id));
    }

    [Test]
    public async Task Candidates_ExcludeSongMembersAndPeopleWhoDisallowAdding()
    {
        var (_, principal) = await CreateUserAsync("requester", editAnyParticipation: true);
        var songId = await SeedSongAsync(roles: ["Вокал", "Гитара"]);
        var roleId = await FindRoleIdAsync(songId, "Вокал");

        var (member, _) = await CreateUserAsync("member");
        var (hidden, _) = await CreateUserAsync("hidden");
        var (free, _) = await CreateUserAsync("free");

        await SeedAssignmentAsync(songId, "Гитара", member.Id);
        await DisallowAddingAsync(hidden.Id);

        var ids = await CollectAllCandidatesAsync(principal, songId, roleId, pageSize: 10);

        ids.ShouldNotContain(member.Id);
        ids.ShouldNotContain(hidden.Id);
        ids.ShouldContain(free.Id);
    }

    [Test]
    public async Task Candidates_SelfIsFirstOnlyOnFirstPage()
    {
        var (requester, principal) = await CreateUserAsync("requester", true, true);
        var songId = await SeedSongAsync(roles: ["Вокал"]);
        var roleId = await FindRoleIdAsync(songId, "Вокал");

        for (var i = 0; i < 5; i++) await CreateUserAsync($"someone{i}");

        using var scope = new SongScope();

        var first = await scope.Songs.GetRoleCandidatesAsync(songId, roleId, null, null, 1, 3, principal,
            CancellationToken.None);
        var second = await scope.Songs.GetRoleCandidatesAsync(songId, roleId, null, null, 2, 3, principal,
            CancellationToken.None);

        first
            .Users.First()
            .Id.ShouldBe(requester.Id);
        first
            .Users.Count.ShouldBe(4); // сам + страница
        first
            .HasMore.ShouldBeTrue();

        second
            .Users.ShouldNotContain(u => u.Id == requester.Id);
    }

    private static async Task DisallowAddingAsync(Guid userId)
    {
        using var scope = FunctionalTestSetup.ScopeFactory.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<IApplicationUserRepository>();
        await users.SetPreferencesAsync(userId, allowAdding: false, allowRemoving: true);
        await users.SaveChangesAsync();
    }
}
