using CuMusicClub.Domain.Abstractions;
using CuMusicClub.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace CuMusicClub.Infrastructure.Data.Repositories;

public sealed class RehearsalEventRepository(ApplicationDbContext db) : IRehearsalEventRepository
{
    public async Task<IReadOnlyList<RehearsalEvent>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await db.RehearsalEvents.AsTracking().ToListAsync(cancellationToken);
    }

    public async Task AddAsync(RehearsalEvent rehearsalEvent, CancellationToken cancellationToken = default)
    {
        await db.RehearsalEvents.AddAsync(rehearsalEvent, cancellationToken);
    }

    public void Remove(RehearsalEvent rehearsalEvent)
    {
        db.RehearsalEvents.Remove(rehearsalEvent);
    }

    public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        return db.SaveChangesAsync(cancellationToken);
    }
}
