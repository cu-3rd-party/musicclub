using Ardalis.GuardClauses;
using CuMusicClub.Application.Services.Song;
using CuMusicClub.Domain.Abstractions;
using CuMusicClub.Domain.Entities;
using SongRoleAssignmentEntity = CuMusicClub.Domain.Entities.SongRoleAssignment;
using Moq;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Services.Song;

[TestFixture]
public class GetRoleCandidatesAsyncTests : SongServiceTests
{
    private const int DefaultPageSize = 20;

    private static SongRole BuildRole(Guid songId, SongRoleAssignmentEntity? assignment = null, string title = "Vocal")
    {
        return new SongRole
        {
            Id = Guid.NewGuid(),
            SongId = songId,
            RoleTitle = title,
            Assignment = assignment,
        };
    }

    private static ApplicationUser OtherUser(bool? allowAdding = null, bool? allowRemoving = null, string? displayName = null)
    {
        var user = new ApplicationUser
        {
            Id = Guid.NewGuid(),
            UserName = "other",
            DisplayName = displayName ?? "Other User",
        };
        if (allowAdding.HasValue || allowRemoving.HasValue)
            user.Preferences = new UserPreferences
            {
                UserId = user.Id,
                AllowAdding = allowAdding ?? true,
                AllowRemoving = allowRemoving ?? true,
            };
        return user;
    }

    private void SetupDirectory(IReadOnlyList<ApplicationUser> users, int totalCount, List<UserDirectoryQuery>? captured = null)
    {
        _users
            .Setup(u => u.GetUsersPageAsync(It.IsAny<UserDirectoryQuery>(), It.IsAny<CancellationToken>()))
            .Callback<UserDirectoryQuery, CancellationToken>((query, _) => captured?.Add(query))
            .ReturnsAsync(new UserDirectoryPage(users, totalCount));
    }

    private void SetupKnownRoleTitles(params string[] titles)
    {
        _users
            .Setup(u => u.GetKnownRoleTitlesAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(titles);
    }

    private void SetupRole(SongRole role)
    {
        _songRoles
            .Setup(r => r.FindByIdWithSongAndAssignmentAsync(role.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(role);
    }

    private void SetupMembers(params Guid[] memberIds)
    {
        _songRoleAssignments
            .Setup(r => r.GetMemberUserIdsBySongIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(memberIds);
    }

    private Task<RoleCandidatesDto> Act(Guid songId,
        Guid roleId,
        string? query = null,
        string? mode = null,
        int page = 1,
        int pageSize = DefaultPageSize)
    {
        return _service.GetRoleCandidatesAsync(songId,
            roleId,
            query,
            mode,
            page,
            pageSize,
            Principal(),
            CancellationToken.None);
    }

    [Test]
    public async Task Assign_VacantRole_WithEditAny_ReturnsSelfFirstThenPage()
    {
        CurrentUser(Domain.Constants.Permission.ParticipationEditOwn,
            Domain.Constants.Permission.ParticipationEditAny);
        var songId = Guid.NewGuid();
        var role = BuildRole(songId);
        var other1 = OtherUser();
        var other2 = OtherUser();
        SetupRole(role);
        SetupMembers();
        SetupKnownRoleTitles("Vocal");
        SetupDirectory([other2, other1], 2);

        var result = await Act(songId, role.Id);

        result.Users.Select(u => u.Id).First().ShouldBe(_userId);
        result.Users.Select(u => u.Id).ShouldContain(other1.Id);
        result.Users.Select(u => u.Id).ShouldContain(other2.Id);
        result.TotalCount.ShouldBe(3);
        result.Page.ShouldBe(1);
        result.HasMore.ShouldBeFalse();
    }

    [Test]
    public async Task Assign_OnlyEditOwn_ReturnsOnlySelf_WithoutDirectoryQuery()
    {
        CurrentUser(Domain.Constants.Permission.ParticipationEditOwn);
        var songId = Guid.NewGuid();
        var role = BuildRole(songId);
        SetupRole(role);
        SetupMembers();

        var result = await Act(songId, role.Id);

        result.Users.Count.ShouldBe(1);
        result.Users.Single().Id.ShouldBe(_userId);
        result.TotalCount.ShouldBe(1);
        _users.Verify(u => u.GetUsersPageAsync(It.IsAny<UserDirectoryQuery>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task Assign_ExcludesSongMembersAndSelfFromDirectoryQuery()
    {
        CurrentUser(Domain.Constants.Permission.ParticipationEditAny);
        var songId = Guid.NewGuid();
        var role = BuildRole(songId);
        var member = OtherUser();
        SetupRole(role);
        SetupMembers(member.Id);
        SetupKnownRoleTitles("Vocal");
        var captured = new List<UserDirectoryQuery>();
        SetupDirectory([], 0, captured);

        await Act(songId, role.Id);

        captured.Count.ShouldBe(1);
        captured[0]
            .ExcludeUserIds.ShouldContain(member.Id);
        captured[0]
            .ExcludeUserIds.ShouldContain(_userId);
        captured[0]
            .Privacy.ShouldBe(UserPrivacyFilter.AllowAdding);
    }

    [Test]
    public async Task Assign_PassesRoleRelevanceTitles()
    {
        CurrentUser(Domain.Constants.Permission.ParticipationEditAny);
        var songId = Guid.NewGuid();
        var role = BuildRole(songId, title: "Барабаны");
        SetupRole(role);
        SetupMembers();
        SetupKnownRoleTitles("Барабаны", "барабаны", "Ударные", "Гитара");
        var captured = new List<UserDirectoryQuery>();
        SetupDirectory([], 0, captured);

        await Act(songId, role.Id);

        captured[0]
            .ExactRoleTitles.ShouldBe(["Барабаны", "барабаны"], ignoreOrder: true);
        captured[0]
            .RelatedRoleTitles.ShouldBe(["Ударные"]);
    }

    [Test]
    public async Task Assign_WithoutRoleTitles_PassesEmptyRelevance()
    {
        CurrentUser(Domain.Constants.Permission.ParticipationEditAny);
        var songId = Guid.NewGuid();
        var role = BuildRole(songId, title: "Свободная роль");
        SetupRole(role);
        SetupMembers();
        SetupKnownRoleTitles("Гитара", "Вокал");
        var captured = new List<UserDirectoryQuery>();
        SetupDirectory([], 0, captured);

        await Act(songId, role.Id);

        captured[0]
            .ExactRoleTitles.ShouldBeEmpty();
        captured[0]
            .RelatedRoleTitles.ShouldBeEmpty();
    }

    [Test]
    public async Task Assign_PageSizeAboveMax_FallsBackToDefault()
    {
        CurrentUser(Domain.Constants.Permission.ParticipationEditAny);
        var songId = Guid.NewGuid();
        var role = BuildRole(songId);
        SetupRole(role);
        SetupMembers();
        SetupKnownRoleTitles("Vocal");
        var captured = new List<UserDirectoryQuery>();
        SetupDirectory([], 0, captured);

        await Act(songId, role.Id, pageSize: 500);

        captured[0]
            .Take.ShouldBe(DefaultPageSize);
    }

    [Test]
    public async Task Assign_PageSizeZero_FallsBackToDefault()
    {
        CurrentUser(Domain.Constants.Permission.ParticipationEditAny);
        var songId = Guid.NewGuid();
        var role = BuildRole(songId);
        SetupRole(role);
        SetupMembers();
        SetupKnownRoleTitles("Vocal");
        var captured = new List<UserDirectoryQuery>();
        SetupDirectory([], 0, captured);

        await Act(songId, role.Id, pageSize: 0);

        captured[0]
            .Take.ShouldBe(DefaultPageSize);
    }

    [Test]
    public async Task Assign_SecondPage_SkipsFirstPageAndHasNoSelf()
    {
        CurrentUser(Domain.Constants.Permission.ParticipationEditOwn,
            Domain.Constants.Permission.ParticipationEditAny);
        var songId = Guid.NewGuid();
        var role = BuildRole(songId);
        var other = OtherUser();
        SetupRole(role);
        SetupMembers();
        SetupKnownRoleTitles("Vocal");
        var captured = new List<UserDirectoryQuery>();
        SetupDirectory([other], 1, captured);

        var result = await Act(songId, role.Id, page: 2, pageSize: 20);

        captured[0]
            .Skip.ShouldBe(20);
        result.Users.ShouldNotContain(u => u.Id == _userId);
        result.Users.Single().Id.ShouldBe(other.Id);
        result.Page.ShouldBe(2);
    }

    [Test]
    public async Task Assign_SelfHidden_WhenSearchDoesNotMatch()
    {
        CurrentUser(Domain.Constants.Permission.ParticipationEditOwn,
            Domain.Constants.Permission.ParticipationEditAny);
        var songId = Guid.NewGuid();
        var role = BuildRole(songId);
        var other = OtherUser(displayName: "Иван Петров");
        SetupRole(role);
        SetupMembers();
        SetupKnownRoleTitles("Vocal");
        SetupDirectory([other], 1);

        var result = await Act(songId, role.Id, query: "zzz");

        result.Users.ShouldNotContain(u => u.Id == _userId);
        result.TotalCount.ShouldBe(1);
    }

    [Test]
    public async Task Assign_HasMore_WhenMorePeopleThanPage()
    {
        CurrentUser(Domain.Constants.Permission.ParticipationEditAny);
        var songId = Guid.NewGuid();
        var role = BuildRole(songId);
        var pageUsers = Enumerable.Range(0, 20).Select(_ => OtherUser()).ToList();
        SetupRole(role);
        SetupMembers();
        SetupKnownRoleTitles("Vocal");
        SetupDirectory(pageUsers, 45);

        var result = await Act(songId, role.Id);

        result.TotalCount.ShouldBe(45);
        result.HasMore.ShouldBeTrue();
    }

    [Test]
    public async Task Assign_OccupiedRole_ReturnsEmpty()
    {
        CurrentUser(Domain.Constants.Permission.ParticipationEditAny);
        var songId = Guid.NewGuid();
        var role = BuildRole(songId,
            new SongRoleAssignmentEntity
            {
                Id = Guid.NewGuid(),
                SongId = songId,
                RoleId = Guid.NewGuid(),
                UserId = Guid.NewGuid(),
            });
        SetupRole(role);

        var result = await Act(songId, role.Id);

        result.Users.ShouldBeEmpty();
        result.TotalCount.ShouldBe(0);
    }

    [Test]
    public async Task Assign_MissingRole_ThrowsNotFound()
    {
        CurrentUser(Domain.Constants.Permission.ParticipationEditAny);
        var songId = Guid.NewGuid();
        var roleId = Guid.NewGuid();
        _songRoles
            .Setup(r => r.FindByIdWithSongAndAssignmentAsync(roleId, It.IsAny<CancellationToken>()))
            .ReturnsAsync((SongRole?)null);

        await Should.ThrowAsync<NotFoundException>(() => Act(songId, roleId));
    }

    [Test]
    public async Task Assign_RoleFromAnotherSong_ThrowsNotFound()
    {
        CurrentUser(Domain.Constants.Permission.ParticipationEditAny);
        var role = BuildRole(Guid.NewGuid());
        SetupRole(role);

        await Should.ThrowAsync<NotFoundException>(() => Act(Guid.NewGuid(), role.Id));
    }

    [Test]
    public async Task Assign_NoPermissions_ReturnsEmpty()
    {
        CurrentUser();
        var songId = Guid.NewGuid();
        var role = BuildRole(songId);
        SetupRole(role);

        var result = await Act(songId, role.Id);

        result.Users.ShouldBeEmpty();
    }

    [Test]
    public async Task Remove_ReturnsRemovableMembers_SelfFirst()
    {
        var me = CurrentUser(Domain.Constants.Permission.ParticipationEditOwn,
            Domain.Constants.Permission.ParticipationEditAny);
        var songId = Guid.NewGuid();
        var other = OtherUser(allowRemoving: true);
        SetupMembers(_userId, other.Id);
        var captured = new List<UserDirectoryQuery>();
        SetupDirectory([other], 1, captured);

        var result = await Act(songId, Guid.NewGuid(), mode: "remove");

        result.Users.Select(u => u.Id).First().ShouldBe(me.Id);
        result.Users.Select(u => u.Id).ShouldContain(other.Id);
        captured[0]
            .IncludeUserIds.ShouldBe([other.Id]);
        captured[0]
            .Privacy.ShouldBe(UserPrivacyFilter.AllowRemoving);
    }

    [Test]
    public async Task Remove_WithoutEditAny_ExcludesOthers()
    {
        var me = CurrentUser(Domain.Constants.Permission.ParticipationEditOwn);
        var songId = Guid.NewGuid();
        var other = OtherUser(allowRemoving: true);
        SetupMembers(_userId, other.Id);

        var result = await Act(songId, Guid.NewGuid(), mode: "remove");

        result.Users.Count.ShouldBe(1);
        result.Users.Single().Id.ShouldBe(me.Id);
        _users.Verify(u => u.GetUsersPageAsync(It.IsAny<UserDirectoryQuery>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task Remove_NotAMember_ReturnsEmpty()
    {
        CurrentUser(Domain.Constants.Permission.ParticipationEditOwn);
        SetupMembers(Guid.NewGuid());

        var result = await Act(Guid.NewGuid(), Guid.NewGuid(), mode: "remove");

        result.Users.ShouldBeEmpty();
        result.TotalCount.ShouldBe(0);
    }
}
