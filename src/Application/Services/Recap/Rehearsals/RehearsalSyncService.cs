using CuMusicClub.Domain.Abstractions;
using CuMusicClub.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CuMusicClub.Application.Services.Recap.Rehearsals;

/// <summary>Итог одного прогона синхронизации репетиций — для лога и отчёта.</summary>
public sealed record RehearsalSyncResult(
    int Fetched,
    int Rehearsals,
    int ClubEvents,
    int Matched,
    int Unmatched,
    int Skipped,
    int Created,
    int Updated,
    int Removed,
    IReadOnlyList<string> UnmatchedSummaries)
{
    public static RehearsalSyncResult SkippedBecauseNotConfigured { get; } =
        new(0, 0, 0, 0, 0, 0, 0, 0, 0, []);
}

public interface IRehearsalSyncService
{
    Task<RehearsalSyncResult> SyncAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Синхронизация календаря зала в <c>rehearsal_event</c>: окно «1 января прошлого года — +30 дней»,
/// upsert по UID события, разбор заголовка и сопоставление с песнями.
/// </summary>
public sealed class RehearsalSyncService(
    IRehearsalCalendarSource source,
    IRehearsalEventRepository repository,
    ISongRepository songs,
    ILogger<RehearsalSyncService> logger) : IRehearsalSyncService
{
    public async Task<RehearsalSyncResult> SyncAsync(CancellationToken cancellationToken = default)
    {
        if (!source.IsConfigured)
        {
            logger.LogDebug("Синхронизация репетиций пропущена: не задан YandexCalendar:RoomIcsToken");
            return RehearsalSyncResult.SkippedBecauseNotConfigured;
        }

        var now = DateTimeOffset.UtcNow;
        var from = new DateTimeOffset(new DateTime(now.Year - 1, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        var to = now.AddDays(30);

        var raw = await source.GetEventsAsync(from, to, cancellationToken);
        var catalog = await songs.Query()
            .Select(s => new SongCandidate(s.Id, s.Title, s.Artist))
            .ToListAsync(cancellationToken);

        var existing = (await repository.GetAllAsync(cancellationToken))
            .ToDictionary(e => e.Uid, StringComparer.Ordinal);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var unmatched = new List<string>();
        var rehearsals = 0;
        var clubEvents = 0;
        var matched = 0;
        var skipped = 0;
        var created = 0;
        var updated = 0;

        foreach (var rawEvent in raw)
        {
            var parsed = RehearsalSummaryParser.Parse(rawEvent.Summary);

            // BUSY/SLOT — занятость зала, «Запись …» и прочие события: не репетиции, в статистику не идут
            if (!parsed.IsRehearsal)
            {
                skipped++;
                continue;
            }

            rehearsals++;
            if (parsed.IsClubEvent)
                clubEvents++;

            var songId = RehearsalSongMatcher.Match(parsed, catalog);
            if (songId is not null)
                matched++;
            else if (parsed.HasSong)
                unmatched.Add(rawEvent.Summary);

            if (!existing.TryGetValue(rawEvent.Uid, out var entity))
            {
                entity = new RehearsalEvent
                {
                    Id = Guid.NewGuid(),
                    Uid = rawEvent.Uid,
                    CreatedAt = now,
                };

                await repository.AddAsync(entity, cancellationToken);
                existing[rawEvent.Uid] = entity;
                created++;
            }
            else
            {
                updated++;
            }

            entity.StartsAt = rawEvent.StartsAt;
            entity.EndsAt = rawEvent.EndsAt;
            entity.Summary = Trim(rawEvent.Summary, 1024);
            entity.Title = Trim(parsed.Title, 512);
            entity.Artist = Trim(parsed.Artist, 512);
            entity.SongId = songId;
            entity.IsClubEvent = parsed.IsClubEvent;

            seen.Add(rawEvent.Uid);
        }

        // события, исчезнувшие из календаря (перенос/удаление), убираем из статистики
        var removed = 0;
        foreach (var stale in existing.Values.Where(e => !seen.Contains(e.Uid)))
        {
            repository.Remove(stale);
            removed++;
        }

        await repository.SaveChangesAsync(cancellationToken);

        var result = new RehearsalSyncResult(
            raw.Count,
            rehearsals,
            clubEvents,
            matched,
            unmatched.Count,
            skipped,
            created,
            updated,
            removed,
            unmatched.Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal).ToList());

        logger.LogInformation(
            "Репетиции из календаря: получено {Fetched}, репетиций {Rehearsals} (сборных {ClubEvents}), "
            + "сопоставлено с песнями {Matched}, не сопоставлено {Unmatched}, пропущено {Skipped}; "
            + "создано {Created}, обновлено {Updated}, удалено {Removed}",
            result.Fetched, result.Rehearsals, result.ClubEvents, result.Matched,
            result.Unmatched, result.Skipped, result.Created, result.Updated, result.Removed);

        return result;
    }

    private static string? Trim(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
