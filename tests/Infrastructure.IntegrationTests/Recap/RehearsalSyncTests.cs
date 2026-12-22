using CuMusicClub.Application.Services.Recap.Rehearsals;
using CuMusicClub.Domain.Abstractions;
using CuMusicClub.Domain.Entities;
using CuMusicClub.Domain.Enums;
using CuMusicClub.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace CuMusicClub.Infrastructure.IntegrationTests.Recap;

/// <summary>Синхронизация календаря зала: разбор, сопоставление, upsert по UID и удаление исчезнувших событий.</summary>
public class RehearsalSyncTests : TestBase
{
    [Test]
    public async Task Sync_ParsesMatchesAndIsIdempotent()
    {
        var songId = await SeedSongAsync("Гимн", "Нервы");

        var source = new FakeSource(new RawRehearsalEvent("uid-1", "🎸 Репетиция: Гимн — Нервы", Moment(3, 12), Moment(3, 12, 2)),
            new RawRehearsalEvent("uid-2", "Репетиция Неизвестная — Кто-то", Moment(3, 13), Moment(3, 13, 1)),
            new RawRehearsalEvent("uid-3", "Репетиции Мероприятий МузКлуба", Moment(3, 14), Moment(3, 14, 3)),
            new RawRehearsalEvent("uid-4", "BUSY", Moment(3, 15), Moment(3, 15, 1)),
            new RawRehearsalEvent("uid-5", "Запись No Surprises", Moment(3, 16), Moment(3, 16, 4)));

        var first = await SyncAsync(source);

        first.Fetched.ShouldBe(5);
        first.Rehearsals.ShouldBe(3);
        first.ClubEvents.ShouldBe(1);
        first.Matched.ShouldBe(1);
        first.Unmatched.ShouldBe(1);
        first.Skipped.ShouldBe(2);
        first.Created.ShouldBe(3);
        first.Updated.ShouldBe(0);
        first.UnmatchedSummaries.ShouldBe(["Репетиция Неизвестная — Кто-то"]);

        var stored = await GetEventsAsync();
        stored.Count.ShouldBe(3);
        stored.Single(e => e.Uid == "uid-1").SongId.ShouldBe(songId);
        stored.Single(e => e.Uid == "uid-2").SongId.ShouldBeNull();
        stored.Single(e => e.Uid == "uid-3").IsClubEvent.ShouldBeTrue();

        // второй прогон по тем же данным не плодит дубли и не считает созданным
        var second = await SyncAsync(source);
        second.Created.ShouldBe(0);
        second.Updated.ShouldBe(3);
        (await GetEventsAsync()).Count.ShouldBe(3);

        // событие пропало из календаря — уходит из статистики
        var third = await SyncAsync(new FakeSource());
        third.Removed.ShouldBe(3);
        (await GetEventsAsync()).ShouldBeEmpty();
    }

    [Test]
    public async Task Sync_MatchesTitleCaseAndQuotes()
    {
        var songId = await SeedSongAsync("Отпусти и забудь", "Из м/ф «Холодное сердце»");

        await SyncAsync(new FakeSource(
            new RawRehearsalEvent("uid-q", "Репетиция «отпУсти и забудь» — -", Moment(5, 5), Moment(5, 5, 1))));

        var stored = (await GetEventsAsync()).Single();
        stored.Title.ShouldBe("отпУсти и забудь");
        stored.SongId.ShouldBe(songId);
    }

    private static DateTimeOffset Moment(int month, int day, int hour = 19)
    {
        return new DateTimeOffset(new DateTime(2026, month, day, hour, 0, 0, DateTimeKind.Utc));
    }

    private static async Task<RehearsalSyncResult> SyncAsync(IRehearsalCalendarSource source)
    {
        using var scope = FunctionalTestSetup.ScopeFactory.CreateScope();
        var service = new RehearsalSyncService(
            source,
            scope.ServiceProvider.GetRequiredService<IRehearsalEventRepository>(),
            scope.ServiceProvider.GetRequiredService<ISongRepository>(),
            NullLogger<RehearsalSyncService>.Instance);

        return await service.SyncAsync();
    }

    private static async Task<IReadOnlyList<RehearsalEvent>> GetEventsAsync()
    {
        using var scope = FunctionalTestSetup.ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.RehearsalEvents.AsNoTracking().OrderBy(e => e.StartsAt).ToListAsync();
    }

    private static async Task<Guid> SeedSongAsync(string title, string artist)
    {
        using var scope = FunctionalTestSetup.ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var song = new Song
        {
            Id = Guid.NewGuid(),
            Title = title,
            Artist = artist,
            LinkKind = SongLinkType.Youtube,
            LinkUrl = "https://youtu.be/sync",
            CreatedAt = new DateTimeOffset(2026, 1, 5, 0, 0, 0, TimeSpan.Zero),
            UpdatedAt = new DateTimeOffset(2026, 1, 5, 0, 0, 0, TimeSpan.Zero),
        };
        db.Songs.Add(song);
        await db.SaveChangesAsync();
        return song.Id;
    }

    /// <summary>Источник без сети: отдаёт заранее заданные события.</summary>
    private sealed class FakeSource(params RawRehearsalEvent[] events) : IRehearsalCalendarSource
    {
        public bool IsConfigured => true;

        public Task<IReadOnlyList<RawRehearsalEvent>> GetEventsAsync(DateTimeOffset from,
            DateTimeOffset to,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<RawRehearsalEvent>>(events);
        }
    }
}
