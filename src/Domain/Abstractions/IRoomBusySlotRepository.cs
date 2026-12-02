using CuMusicClub.Domain.Entities;

namespace CuMusicClub.Domain.Abstractions;

public interface IRoomBusySlotRepository : IRepository<RoomBusySlot>
{
    /// <summary>
    /// Все закэшированные слоты (таблица маленькая: только будущие слоты).
    /// </summary>
    Task<IReadOnlyList<RoomBusySlot>> GetAllAsync(CancellationToken ct = default);

    /// <summary>
    /// Слоты, пересекающиеся с интервалом [start, end).
    /// </summary>
    Task<IReadOnlyList<RoomBusySlot>> GetOverlappingAsync(
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken ct = default);
}
