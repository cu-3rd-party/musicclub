using CuMusicClub.Domain.Abstractions;
using CuMusicClub.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace CuMusicClub.Application.Services.Calendar;

/// <summary>
/// Кэш BUSY-слотов кинозала из системного Яндекс-календаря зала (события BUSY).
/// Наполняется декоратором BusySlotSyncingRoomScheduleProvider — при каждом запросе
/// расписания зала, — и ежечасно фоновым сканом коллизий (RehearsalConflictHostedService).
/// Проверки коллизий (/take, ежечасный скан) идут по проиндексированной таблице,
/// а не запросом в Яндекс на каждую бронь.
/// </summary>
public interface IRoomBusySlotService
{
    /// <summary>
    /// Перезаливает кэш из полученных событий календаря зала.
    /// </summary>
    Task ReplaceCacheAsync(IReadOnlyList<ExternalScheduleEvent> events, CancellationToken ct = default);

    /// <summary>
    /// Пересечения интервала [start, end) с закэшированными BUSY-слотами.
    /// </summary>
    Task<IReadOnlyList<RoomBusySlot>> GetOverlappingAsync(
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken ct = default);
}

public class RoomBusySlotService(
    IRoomBusySlotRepository slotRepository,
    ILogger<RoomBusySlotService> logger) : IRoomBusySlotService
{
    /// <summary>
    /// Заголовки событий календаря зала, означающие занятость (как в musicscheduler и DayScheduleImageRenderer).
    /// </summary>
    public static readonly string[] BusyTitles = ["BUSY", "СОБЫТИЕ СКРЫТО"];

    public async Task ReplaceCacheAsync(IReadOnlyList<ExternalScheduleEvent> events, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        var fetchedAt = now;

        var busy = events
            .Where(e => e.End > now && IsBusyTitle(e.Title))
            .Select(e => new RoomBusySlot
            {
                Id = Guid.NewGuid(),
                StartAt = e.Start,
                EndAt = e.End,
                Title = string.IsNullOrWhiteSpace(e.Title) ? "BUSY" : e.Title.Trim(),
                FetchedAt = fetchedAt
            })
            .ToList();

        var stale = (await slotRepository.GetAllAsync(ct))
            .Where(s => s.EndAt > now) // прошлые слоты не нужны: коллизии ищем только по будущим броням
            .ToList();

        foreach (var slot in stale)
            slotRepository.Remove(slot);

        foreach (var slot in busy)
            await slotRepository.AddAsync(slot, ct);

        await slotRepository.SaveChangesAsync(ct);
        logger.LogDebug("Кэш BUSY-слотов обновлён: убрано {Removed}, записано {Count}", stale.Count, busy.Count);
    }

    public async Task<IReadOnlyList<RoomBusySlot>> GetOverlappingAsync(
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken ct = default)
    {
        return await slotRepository.GetOverlappingAsync(start, end, ct);
    }

    public static bool IsBusyTitle(string? title)
    {
        var trimmed = title?.Trim() ?? "";
        return BusyTitles.Any(t => trimmed.Contains(t, StringComparison.OrdinalIgnoreCase));
    }
}
