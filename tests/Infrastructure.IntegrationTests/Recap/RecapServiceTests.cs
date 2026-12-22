using CuMusicClub.Application.Services.Recap;
using CuMusicClub.Domain.Entities;
using CuMusicClub.Domain.Enums;
using CuMusicClub.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;

namespace CuMusicClub.Infrastructure.IntegrationTests.Recap;

/// <summary>
/// Агрегаты рекапа считаются в SQL по вьюхам <c>recap_*</c>: здесь проверяем на засеянных данных,
/// что нормализация ролей, соигроки, перцентиль и пустой участник дают ожидаемые числа.
/// </summary>
public class RecapServiceTests : TestBase
{
    private static readonly Guid SongCrowded = Guid.NewGuid();
    private static readonly Guid SongSecond = Guid.NewGuid();
    private static readonly Guid SongSolo = Guid.NewGuid();
    private static readonly Guid SongOld = Guid.NewGuid();

    [Test]
    public async Task Club_ReportsTotalsArtistsAndNormalizedRoles()
    {
        await SeedAsync();
        ResetCache();

        var club = await Recap().GetClubAsync(2026);

        club.Totals.SongsInYear.ShouldBe(3);
        club.Totals.SongsTotal.ShouldBe(4);
        club.Totals.NewMembers.ShouldBe(2);
        club.Totals.Assignments.ShouldBe(6);
        club.Totals.RoadieCreated.ShouldBe(2);
        club.Totals.RoadieAccepted.ShouldBe(1);
        // репетиции — из календаря зала, брони бота — отдельным счётчиком
        club.Totals.Rehearsals.ShouldBe(3);
        club.Totals.Bookings.ShouldBe(2);

        club.TopArtists.Select(a => a.Artist).ShouldBe(["Нервы", "Muse"]);

        // «Барабаны», «барабаны» и «Ударные» — одна роль
        club.RolesYear.Select(r => r.Role).ShouldContain("Барабаны");
        club.RolesYear.Select(r => r.Role).ShouldNotContain("Ударные");
        club.RolesYear.Single(r => r.Role == "Барабаны").Assignments.ShouldBe(3);
        // «Бас-гитара» и «Бас» — тоже одна роль; гитара в 2026 не назначалась
        club.RolesYear.Single(r => r.Role == "Бас-гитара").Assignments.ShouldBe(2);
        club.RolesYear.Select(r => r.Role).ShouldNotContain("Гитара");
    }

    [Test]
    public async Task Club_CountsMonthsAndBiggestLineups()
    {
        await SeedAsync();
        ResetCache();

        var club = await Recap().GetClubAsync(2026);

        club.Months.Count.ShouldBe(12);
        club.Months.First(m => m.Month == 3).Count.ShouldBe(2);
        club.Months.First(m => m.Month == 9).Count.ShouldBe(1);
        club.Months.First(m => m.Month == 1).Count.ShouldBe(0);

        var biggest = club.BiggestLineups.First();
        biggest.People.ShouldBe(2);
        biggest.Members.Count.ShouldBeLessThanOrEqualTo(5);
        biggest.Members.ShouldContain("Боря");

        club.OrchestraPerson!.DisplayName.ShouldBe("Аня");
        club.RoadieOfYear!.DisplayName.ShouldBe("Боря");
        club.BookingsByWeekday.Select(d => d.Weekday).ShouldBe([3, 6], ignoreOrder: false);
    }

    [Test]
    public async Task Club_ReportsRehearsalsFromCalendar()
    {
        await SeedAsync();
        ResetCache();

        var rehearsals = (await Recap().GetClubAsync(2026)).Rehearsals;

        rehearsals.ShouldNotBeNull();
        rehearsals!.Total.ShouldBe(3);
        rehearsals.Hours.ShouldBe(6);
        rehearsals.Songs.ShouldBe(2);
        rehearsals.Matched.ShouldBe(2);
        // «Репетиции Мероприятий МузКлуба» — сборная репетиция, песне не приписывается
        rehearsals.ClubEvents.ShouldBe(1);
        rehearsals.Months.First(m => m.Month == 3).Count.ShouldBe(3);
        rehearsals.Months.First(m => m.Month == 4).Count.ShouldBe(0);

        rehearsals.TopSongs.Select(s => s.Title).ShouldBe(["Гимн", "Тишина"], ignoreOrder: true);
        rehearsals.TopSongs.ShouldAllBe(s => s.Rehearsals == 1);

        // все три репетиции — четверг (dow = 4), обычное время 19:00 по Москве
        rehearsals.Weekdays.Single().Weekday.ShouldBe(4);
        rehearsals.Weekdays.Single().Count.ShouldBe(3);
        rehearsals.TypicalStartHour.ShouldBe(19);
        rehearsals.TypicalStartRehearsals.ShouldBe(2);
    }

    [Test]
    public async Task Me_CountsSongsRolesAndCopilots()
    {
        var (user, _) = await SeedAsync();
        ResetCache();

        var me = await Recap().GetMeAsync(user, 2026);

        me.SongsTotal.ShouldBe(3);
        me.SongsNewThisYear.ShouldBe(2);
        me.FirstYear.ShouldBe(2025);
        me.RolesTop.Select(r => r.Role).ShouldBe(["Барабаны", "Вокал"]);
        me.RolesDistinct.ShouldBe(2);
        me.CopilotsTop.Single().DisplayName.ShouldBe("Боря");
        me.CopilotsTop.Single().SharedSongs.ShouldBe(1);
        me.CopilotsTotal.ShouldBe(1);
        me.Rehearsals!.Rehearsals.ShouldBe(1);
        me.Rehearsals.Songs.ShouldBe(1);
        me.Rehearsals.TopSongTitle.ShouldBe("Гимн");
        me.DebutSong!.Title.ShouldBe("Гимн");
        me.RoadieCreated.ShouldBe(1);
        me.RoadieAccepted.ShouldBe(0);
        // 3 песни из 3, 2, 1 → первый из трёх участников, округление вверх до 5%
        me.RankTopPercent.ShouldBe(35);
    }

    [Test]
    public async Task Me_ForUserWithoutSongs_ReturnsEmptyStateWithoutThrowing()
    {
        await SeedAsync();

        Guid userId;
        using (var scope = FunctionalTestSetup.ScopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var user = new ApplicationUser
            {
                Id = Guid.NewGuid(),
                DisplayName = "Новичок",
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-3),
                UpdatedAt = DateTimeOffset.UtcNow.AddDays(-3),
            };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            userId = user.Id;
        }

        ApplicationUser newbie;
        using (var scope = FunctionalTestSetup.ScopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            newbie = (await db.Users.SingleAsync(u => u.Id == userId));
        }

        var me = await Recap().GetMeAsync(newbie, 2026);

        me.SongsTotal.ShouldBe(0);
        me.SongsNewThisYear.ShouldBe(0);
        me.RolesTop.ShouldBeEmpty();
        me.RolesDistinct.ShouldBe(0);
        me.CopilotsTop.ShouldBeEmpty();
        me.CopilotsTotal.ShouldBe(0);
        me.Rehearsals.ShouldBeNull();
        me.DebutSong.ShouldBeNull();
        me.RankTopPercent.ShouldBeNull();
        me.FirstYear.ShouldBeNull();
        me.RoadieCreated.ShouldBe(0);
        me.RoadieAccepted.ShouldBe(0);
    }

    [Test]
    public async Task Me_ReportsRehearsalsByHourInVenueTime()
    {
        var (user, _) = await SeedAsync();

        // Ещё две репетиции «Гимна»: 16:00 и 15:00 UTC — это 19:00 и 18:00 по Москве
        using (var scope = FunctionalTestSetup.ScopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var song = await db.Songs.SingleAsync(s => s.Id == SongCrowded);
            db.RehearsalEvents.AddRange(
                Rehearsal(song,
                    "Репетиция Гимн — Нервы",
                    new DateTimeOffset(2026, 5, 14, 16, 0, 0, TimeSpan.Zero),
                    TimeSpan.FromHours(2),
                    "Гимн",
                    "Нервы"),
                Rehearsal(song,
                    "Репетиция Гимн — Нервы",
                    new DateTimeOffset(2026, 5, 21, 15, 0, 0, TimeSpan.Zero),
                    TimeSpan.FromHours(2),
                    "Гимн",
                    "Нервы"));
            await db.SaveChangesAsync();
        }

        var me = await Recap().GetMeAsync(user, 2026);

        me.Rehearsals.ShouldNotBeNull();
        var rehearsals = me.Rehearsals!;
        rehearsals.ByHour.Count.ShouldBe(RecapHours.HoursInDay);
        // час — локальный для зала: 19:00 и 18:00 по Москве, а не 16:00 и 15:00 UTC
        rehearsals.ByHour[19].ShouldBe(2);
        rehearsals.ByHour[18].ShouldBe(1);
        rehearsals.ByHour[16].ShouldBe(0);
        rehearsals.ByHour[15].ShouldBe(0);
        // сумма столбиков сходится с общим числом репетиций в блоке
        rehearsals.ByHour.Sum().ShouldBe(rehearsals.Rehearsals);
        rehearsals.PeakHour.ShouldBe(19);
    }

    [Test]
    public async Task Me_ForUserWithoutAssignments_HasNoRehearsalHours()
    {
        await SeedAsync();

        ApplicationUser outsider;
        using (var scope = FunctionalTestSetup.ScopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            outsider = User("Безролевой", new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero));
            db.Users.Add(outsider);
            await db.SaveChangesAsync();
        }

        var me = await Recap().GetMeAsync(outsider, 2026);

        // Песен нет → ролей нет → и репетиции чужих песен ему не принадлежат.
        // Блок репетиций не приходит вовсе, поэтому «нулевой» оси на 24 столбика фронт не нарисует.
        me.SongsTotal.ShouldBe(0);
        me.Rehearsals.ShouldBeNull();
    }

    [Test]
    public async Task Club_CachesResultWithinFiveMinutes()
    {
        await SeedAsync();
        ResetCache();

        var club = await Recap().GetClubAsync(2026);

        // Добавили песню в обход кэша — цифры должны остаться прежними
        using (var scope = FunctionalTestSetup.ScopeFactory.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Songs.Add(SongEntity(Guid.NewGuid(), "Новая", "Нервы", new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero)));
            await db.SaveChangesAsync();
        }

        var cached = await Recap().GetClubAsync(2026);
        cached.Totals.SongsInYear.ShouldBe(club.Totals.SongsInYear);
    }

    private static void ResetCache()
    {
        using var scope = FunctionalTestSetup.ScopeFactory.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMemoryCache>().Remove("recap:club:2026");
    }

    private static IRecapService Recap()
    {
        var scope = FunctionalTestSetup.ScopeFactory.CreateScope();
        return scope.ServiceProvider.GetRequiredService<IRecapService>();
    }

    private static async Task<(ApplicationUser User, Guid Id)> SeedAsync()
    {
        using var scope = FunctionalTestSetup.ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var anya = User("Аня", new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero));
        var boris = User("Боря", new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero));
        var vera = User("Вера", new DateTimeOffset(2025, 3, 1, 0, 0, 0, TimeSpan.Zero));
        db.Users.AddRange(anya, boris, vera);

        var crowded = SongEntity(SongCrowded, "Гимн", "Нервы", new DateTimeOffset(2026, 3, 10, 0, 0, 0, TimeSpan.Zero));
        var second = SongEntity(SongSecond, "Тишина", "Нервы", new DateTimeOffset(2026, 3, 20, 0, 0, 0, TimeSpan.Zero));
        var solo = SongEntity(SongSolo, "Свет", "Muse", new DateTimeOffset(2026, 9, 5, 0, 0, 0, TimeSpan.Zero));
        var old = SongEntity(SongOld, "Старое", "Muse", new DateTimeOffset(2025, 12, 1, 0, 0, 0, TimeSpan.Zero));
        db.Songs.AddRange(crowded, second, solo, old);

        Assign(db, crowded, "Барабаны", anya, new DateTimeOffset(2026, 3, 11, 0, 0, 0, TimeSpan.Zero));
        Assign(db, crowded, "Бас-гитара", boris, new DateTimeOffset(2026, 3, 12, 0, 0, 0, TimeSpan.Zero));
        Assign(db, second, "барабаны", boris, new DateTimeOffset(2026, 3, 21, 0, 0, 0, TimeSpan.Zero));
        Assign(db, second, "Бас", vera, new DateTimeOffset(2026, 3, 22, 0, 0, 0, TimeSpan.Zero));
        Assign(db, solo, "Вокал", anya, new DateTimeOffset(2026, 9, 6, 0, 0, 0, TimeSpan.Zero));
        Assign(db, solo, "Ударные", anya, new DateTimeOffset(2026, 9, 7, 0, 0, 0, TimeSpan.Zero));
        Assign(db, old, "Гитара", anya, new DateTimeOffset(2025, 12, 5, 0, 0, 0, TimeSpan.Zero));

        db.RoadieTickets.AddRange(
            Ticket(crowded, anya, null, new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero)),
            Ticket(second, vera, boris, new DateTimeOffset(2026, 4, 2, 0, 0, 0, TimeSpan.Zero)));

        // Среда (dow = 3) и суббота (dow = 6)
        db.RehearsalBookings.AddRange(
            Booking(new DateTimeOffset(2026, 10, 14, 18, 0, 0, TimeSpan.Zero), anya.TgUserId ?? 1),
            Booking(new DateTimeOffset(2026, 10, 17, 12, 0, 0, TimeSpan.Zero), boris.TgUserId ?? 2));

        db.RehearsalEvents.AddRange(
            Rehearsal(crowded,
                "Репетиция Гимн — Нервы",
                new DateTimeOffset(2026, 3, 12, 16, 0, 0, TimeSpan.Zero),
                TimeSpan.FromHours(2),
                "Гимн",
                "Нервы"),
            Rehearsal(second,
                "🎸 Репетиция: Тишина — Нервы",
                new DateTimeOffset(2026, 3, 19, 16, 0, 0, TimeSpan.Zero),
                TimeSpan.FromHours(1),
                "Тишина",
                "Нервы"),
            Rehearsal(null,
                "Репетиции Мероприятий МузКлуба",
                new DateTimeOffset(2026, 3, 26, 15, 0, 0, TimeSpan.Zero),
                TimeSpan.FromHours(3),
                null,
                null,
                isClubEvent: true));

        await db.SaveChangesAsync();
        return (anya, anya.Id);
    }

    private static ApplicationUser User(string name, DateTimeOffset createdAt)
    {
        return new ApplicationUser
        {
            Id = Guid.NewGuid(),
            DisplayName = name,
            TgUserId = Random.Shared.NextInt64(1, long.MaxValue / 2),
            CreatedAt = createdAt,
            UpdatedAt = createdAt,
        };
    }

    private static CuMusicClub.Domain.Entities.Song SongEntity(Guid id,
        string title,
        string artist,
        DateTimeOffset createdAt)
    {
        return new CuMusicClub.Domain.Entities.Song
        {
            Id = id,
            Title = title,
            Artist = artist,
            LinkKind = SongLinkType.Youtube,
            LinkUrl = "https://youtu.be/recap",
            CreatedAt = createdAt,
            UpdatedAt = createdAt,
        };
    }

    private static void Assign(ApplicationDbContext db,
        CuMusicClub.Domain.Entities.Song song,
        string roleTitle,
        ApplicationUser user,
        DateTimeOffset joinedAt)
    {
        var id = Guid.NewGuid();
        db.SongRoles.Add(new SongRole
        {
            Id = id,
            SongId = song.Id,
            RoleTitle = roleTitle,
        });
        db.SongRoleAssignments.Add(new SongRoleAssignment
        {
            Id = Guid.NewGuid(),
            SongId = song.Id,
            RoleId = id,
            UserId = user.Id,
            JoinedAt = joinedAt,
        });
    }

    private static RoadieTicket Ticket(CuMusicClub.Domain.Entities.Song song,
        ApplicationUser createdBy,
        ApplicationUser? acceptedBy,
        DateTimeOffset createdAt)
    {
        return new RoadieTicket
        {
            Id = Guid.NewGuid(),
            SongId = song.Id,
            CreatedById = createdBy.Id,
            AcceptedById = acceptedBy?.Id,
            AcceptedAt = acceptedBy is null ? null : createdAt.AddHours(1),
            RoadieTicketType = RoadieTicketType.Help,
            CreatedAt = createdAt,
        };
    }

    private static RehearsalEvent Rehearsal(
        CuMusicClub.Domain.Entities.Song? song,
        string summary,
        DateTimeOffset startsAt,
        TimeSpan duration,
        string? title,
        string? artist,
        bool isClubEvent = false)
    {
        return new RehearsalEvent
        {
            Id = Guid.NewGuid(),
            Uid = Guid.NewGuid().ToString("N"),
            Summary = summary,
            StartsAt = startsAt,
            EndsAt = startsAt + duration,
            Title = title,
            Artist = artist,
            SongId = song?.Id,
            IsClubEvent = isClubEvent,
            CreatedAt = startsAt.AddDays(-30),
        };
    }

    private static RehearsalBooking Booking(DateTimeOffset scheduledAt, long requesterTgUserId)
    {
        return new RehearsalBooking
        {
            Id = Guid.NewGuid(),
            ScheduledAt = scheduledAt,
            DurationMinutes = 80,
            Status = BookingStatus.Approved,
            RequesterTgUserId = requesterTgUserId,
            CreatedAt = scheduledAt.AddDays(-3),
            UpdatedAt = scheduledAt.AddDays(-3),
        };
    }
}
