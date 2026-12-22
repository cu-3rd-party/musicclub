using CuMusicClub.Domain.Entities;

namespace CuMusicClub.Domain.Abstractions;

/// <summary>Репозиторий загруженных файлов.</summary>
public interface IDataEntryRepository : IRepository<DataEntry>
{
    Task<DataEntry?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Метаданные без содержимого (Content пустой): превью нужно знать хеш/тип, а байты читать
    /// только при промахе кэша.
    /// </summary>
    Task<DataEntry?> FindMetadataByIdAsync(Guid id, CancellationToken cancellationToken = default);

    Task<DataEntry?> FindByHashAsync(byte[] hash, CancellationToken cancellationToken = default);

    Task<bool> ExistsByIdAsync(Guid id, CancellationToken cancellationToken = default);
}