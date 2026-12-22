using CuMusicClub.Application.Services.Recap.Rehearsals;
using Ical.Net;
using Ical.Net.CalendarComponents;
using Microsoft.Extensions.Options;

namespace CuMusicClub.Infrastructure.Yandex;

/// <summary>
/// События зала для статистики репетиций из того же приватного ICS-экспорта,
/// что и расписание (<see cref="YandexIcsRoomScheduleProvider"/>), но с UID события:
/// по нему синхронизация делает upsert, иначе повторный разбор дублировал бы репетиции.
/// </summary>
public sealed class YandexIcsRehearsalCalendarSource(
    IHttpClientFactory httpClientFactory,
    IOptions<YandexWebCalendarOptions> options) : IRehearsalCalendarSource
{
    public const string HttpClientName = YandexIcsRoomScheduleProvider.HttpClientName;

    private readonly YandexWebCalendarOptions _options = options.Value;

    public bool IsConfigured
    {
        get
        {
            return !string.IsNullOrWhiteSpace(_options.RoomIcsToken);
        }
    }

    public async Task<IReadOnlyList<RawRehearsalEvent>> GetEventsAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken = default)
    {
        if (!IsConfigured)
            return [];

        var url = "https://calendar.yandex.ru/export/ics.xml?private_token="
                  + Uri.EscapeDataString(_options.RoomIcsToken!.Trim());

        var client = httpClientFactory.CreateClient(HttpClientName);
        var ics = await client.GetStringAsync(url, cancellationToken);

        return Parse(ics, from, to);
    }

    /// <summary>Разбор ICS: события окна [from, to), отменённые и «прозрачные» пропускаются.</summary>
    public static List<RawRehearsalEvent> Parse(string ics, DateTimeOffset from, DateTimeOffset to)
    {
        var calendar = Calendar.Load(ics);
        var result = new List<RawRehearsalEvent>();

        foreach (var calendarEvent in calendar.Events)
        {
            // Прозрачные (TRANSPARENT) репетиции не пропускаем: прозрачность влияет на брони,
            // а не на факт того, что репетиция была. Пропускаем только отменённые.
            if (string.Equals(calendarEvent.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase))
                continue;

            if (calendarEvent.Start == null)
                continue;

            var start = new DateTimeOffset(calendarEvent.Start.AsUtc, TimeSpan.Zero);
            var end = calendarEvent.End != null
                ? new DateTimeOffset(calendarEvent.End.AsUtc, TimeSpan.Zero)
                : start + (calendarEvent.Duration > TimeSpan.Zero ? calendarEvent.Duration : TimeSpan.FromHours(1));

            if (end <= from || start >= to)
                continue;

            var summary = calendarEvent.Summary ?? string.Empty;
            var uid = string.IsNullOrWhiteSpace(calendarEvent.Uid)
                ? $"{summary}|{start:O}"
                : calendarEvent.Uid;

            result.Add(new RawRehearsalEvent(uid, summary, start, end));
        }

        return result;
    }
}
