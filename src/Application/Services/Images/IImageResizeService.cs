namespace CuMusicClub.Application.Services.Images;

public sealed record ImageResizeResult(byte[] Content, string ContentType);

/// <summary>
/// Превью картинок из хранилища данных: ресайз + кроп под запрошенную рамку, кэш закодированных байт.
/// </summary>
public interface IImageResizeService
{
    /// <summary>
    /// Отдаёт превью картинки в запрошенном размере. <paramref name="loadSource"/> вызывается, только
    /// если байт источника нет в кэше (источник — та же картинка, что и в data_entry, хеш — её SHA-256).
    /// Возвращает null, если источник не картинка или не декодируется — тогда эндпоинт отдаёт оригинал.
    /// </summary>
    Task<ImageResizeResult?> GetAsync(string sourceHashHex,
        ImageResizeOptions options,
        ImageOutputFormat format,
        Func<CancellationToken, Task<byte[]?>> loadSource,
        CancellationToken cancellationToken = default);
}
