using CuMusicClub.Application.Services.Images;

namespace CuMusicClub.Application.Services.Avatars;

/// <summary>Готовая выдача аватарки: байты, тип содержимого и хеш источника для ETag.</summary>
public sealed record AvatarImage(byte[] Content, string ContentType, string SourceHashHex);

/// <summary>
/// Прокси аватарок: забирает картинку из Telegram по адресу из профиля пользователя и
/// отдаёт её в запрошенном размере через <see cref="IImageResizeService"/>.
/// </summary>
public interface IAvatarProxyService
{
    /// <summary>
    /// Возвращает аватарку по адресу из БД. <paramref name="avatarUrl"/> пустой, чужой хост,
    /// 404, не картинка или превышен лимит размера — <c>null</c> (эндпоинт отдаёт 404).
    /// </summary>
    Task<AvatarImage?> GetAsync(string? avatarUrl,
        ImageResizeOptions options,
        ImageOutputFormat format,
        CancellationToken cancellationToken = default);
}
