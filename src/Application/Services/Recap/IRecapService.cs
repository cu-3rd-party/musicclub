using CuMusicClub.Domain.Entities;

namespace CuMusicClub.Application.Services.Recap;

/// <summary>
/// «Рекап 2026»: личная статистика участника и клубная сводка года.
/// </summary>
public interface IRecapService
{
    /// <summary>Личная часть. Для участника без единой песни возвращает пустые блоки (не падает).</summary>
    Task<RecapMeDto> GetMeAsync(ApplicationUser user, int year, CancellationToken cancellationToken = default);

    /// <summary>Клубная сводка года (кэш в памяти 5 минут).</summary>
    Task<RecapClubDto> GetClubAsync(int year, CancellationToken cancellationToken = default);
}
