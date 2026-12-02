namespace CuMusicClub.Domain.Entities;

/// <summary>
/// Слот занятости кинозала из системного Яндекс-календаря зала (события BUSY).
/// Кэш синхронизируется из реального календаря (каждый час + при каждом запросе
/// расписания зала), чтобы проверки коллизий не ходили в Яндекс каждый раз.
/// Хранятся только актуальные слоты (конец в будущем).
/// </summary>
public class RoomBusySlot
{
    public Guid Id { get; set; }

    /// <summary>
    /// Начало занятости (UTC).
    /// </summary>
    public DateTimeOffset StartAt { get; set; }

    /// <summary>
    /// Конец занятости (UTC).
    /// </summary>
    public DateTimeOffset EndAt { get; set; }

    /// <summary>
    /// Название события в календаре зала.
    /// </summary>
    public string Title { get; set; } = "BUSY";

    /// <summary>
    /// Когда слот забран из календаря (UTC).
    /// </summary>
    public DateTimeOffset FetchedAt { get; set; }
}
