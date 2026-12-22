namespace CuMusicClub.Application.Services.Recap.Rehearsals;

/// <summary>Событие календаря зала до разбора — как его отдал ICS.</summary>
public sealed record RawRehearsalEvent(string Uid, string Summary, DateTimeOffset StartsAt, DateTimeOffset EndsAt);

/// <summary>Источник событий зала для статистики репетиций (ICS-экспорт Яндекс.Календаря).</summary>
public interface IRehearsalCalendarSource
{
    bool IsConfigured { get; }

    Task<IReadOnlyList<RawRehearsalEvent>> GetEventsAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken = default);
}
