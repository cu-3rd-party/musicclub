using CuMusicClub.Domain.Entities;

namespace CuMusicClub.Domain.Abstractions;

public interface IRehearsalConflictNotificationRepository : IRepository<RehearsalConflictNotification>
{
    /// <summary>
    /// ID бронирований, по которым уведомление уже отправлялось.
    /// </summary>
    Task<IReadOnlyCollection<Guid>> GetBookingIdsAsync(IReadOnlyCollection<Guid> bookingIds, CancellationToken ct = default);
}
