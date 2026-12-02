using CuMusicClub.Domain.Abstractions;
using CuMusicClub.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CuMusicClub.Infrastructure.Data.Repositories;

public class RoomBusySlotRepository : Repository<RoomBusySlot>, IRoomBusySlotRepository
{
    public RoomBusySlotRepository(ApplicationDbContext dbContext) : base(dbContext)
    {
    }

    public async Task<IReadOnlyList<RoomBusySlot>> GetAllAsync(CancellationToken ct = default)
    {
        return await Query()
            .OrderBy(s => s.StartAt)
            .ToListAsync(ct);
    }

    public async Task<IReadOnlyList<RoomBusySlot>> GetOverlappingAsync(
        DateTimeOffset start,
        DateTimeOffset end,
        CancellationToken ct = default)
    {
        return await Query()
            .Where(s => s.StartAt < end && s.EndAt > start)
            .OrderBy(s => s.StartAt)
            .ToListAsync(ct);
    }
}
