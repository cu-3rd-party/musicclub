using CuMusicClub.Domain.Entities;

namespace CuMusicClub.Domain.Abstractions;

/// <summary>Репетиции из календаря зала: чтение для синхронизации и записи обновлений.</summary>
public interface IRehearsalEventRepository
{
    /// <summary>Все сохранённые репетиции (их сотни, поэтому без пагинации).</summary>
    Task<IReadOnlyList<RehearsalEvent>> GetAllAsync(CancellationToken cancellationToken = default);

    Task AddAsync(RehearsalEvent rehearsalEvent, CancellationToken cancellationToken = default);

    void Remove(RehearsalEvent rehearsalEvent);

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
