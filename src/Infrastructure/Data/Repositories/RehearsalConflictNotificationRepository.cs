using CuMusicClub.Domain.Abstractions;
using CuMusicClub.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CuMusicClub.Infrastructure.Data.Repositories;

public class RehearsalConflictNotificationRepository
    : Repository<RehearsalConflictNotification>, IRehearsalConflictNotificationRepository
{
    public RehearsalConflictNotificationRepository(ApplicationDbContext dbContext) : base(dbContext)
    {
    }

    public async Task<IReadOnlyCollection<Guid>> GetBookingIdsAsync(
        IReadOnlyCollection<Guid> bookingIds,
        CancellationToken ct = default)
    {
        if (bookingIds.Count == 0)
            return [];

        return (await Query()
                .Where(n => bookingIds.Contains(n.BookingId))
                .Select(n => n.BookingId)
                .ToListAsync(ct))
            .Distinct()
            .ToList();
    }
}
