namespace CuMusicClub.Domain.Entities;

/// <summary>
/// Факт отправленного уведомления о пересечении репетиции с занятостью кинозала.
/// Уникальный BookingId гарантирует максимум одно уведомление на бронь.
/// </summary>
public class RehearsalConflictNotification
{
    public Guid Id { get; set; }

    /// <summary>
    /// Бронирование, по которому отправлено уведомление.
    /// </summary>
    public Guid BookingId { get; set; }

    public RehearsalBooking Booking { get; set; } = null!;

    /// <summary>
    /// Когда отправлено уведомление (UTC).
    /// </summary>
    public DateTimeOffset NotifiedAt { get; set; }
}
