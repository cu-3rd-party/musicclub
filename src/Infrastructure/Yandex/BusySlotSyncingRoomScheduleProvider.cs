using CuMusicClub.Application.Services.Calendar;
using Microsoft.Extensions.Logging;

namespace CuMusicClub.Infrastructure.Yandex;

/// <summary>
/// Декоратор IRoomScheduleProvider: после каждого реального запроса расписания зала
/// обновляет кэш BUSY-слотов (RoomBusySlotService.ReplaceCacheAsync) — Яндекс не дёргается второй раз.
/// </summary>
public class BusySlotSyncingRoomScheduleProvider(
    YandexIcsRoomScheduleProvider inner,
    RoomBusySlotService busySlotService,
    ILogger<BusySlotSyncingRoomScheduleProvider> logger) : IRoomScheduleProvider
{
    public bool IsConfigured => inner.IsConfigured;

    public async Task<IReadOnlyList<ExternalScheduleEvent>> GetRoomEventsAsync(
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken ct = default)
    {
        var events = await inner.GetRoomEventsAsync(from, to, ct);

        try
        {
            await busySlotService.ReplaceCacheAsync(events, ct);
        }
        catch (Exception ex)
        {
            // Кэш не критичен для отображения расписания
            logger.LogWarning(ex, "Не удалось обновить кэш BUSY-слотов после запроса расписания зала");
        }

        return events;
    }
}
