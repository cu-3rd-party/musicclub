namespace CuMusicClub.Web.Infrastructure;

/// <summary>
/// Заголовки кэша и проверка <c>If-None-Match</c> для картинок, адрес которых определяется
/// содержимым (<c>/data/{id}</c> по хешу файла, <c>/avatars/{userId}</c> по хешу аватарки).
/// </summary>
public static class CachedImageResponse
{
    /// <summary>Хеш содержимого в адресе/ETag: год и immutable, как у /data/{id}.</summary>
    public const int ImmutableMaxAgeSeconds = 31_536_000;

    /// <summary>
    /// Ставит ETag, Cache-Control и Vary. Без <paramref name="maxAgeSeconds"/> — год и immutable:
    /// адрес параметризован содержимым, поэтому такая выдача не меняется.
    /// </summary>
    public static void Apply(HttpResponse response, string etag, int maxAgeSeconds = ImmutableMaxAgeSeconds)
    {
        response.Headers.ETag = etag;
        response.Headers.CacheControl = $"public, max-age={maxAgeSeconds}, immutable";
        response.Headers.Vary = "Accept";
    }

    /// <summary>
    /// Совпадает ли <c>If-None-Match</c> с текущим ETag: тогда отдаём 304 без тела.
    /// Слабые валидаторы (<c>W/</c>) сравниваем по значению — выдача детерминированная.
    /// </summary>
    public static bool IsNotModified(string? ifNoneMatch, string etag)
    {
        if (string.IsNullOrWhiteSpace(ifNoneMatch)) return false;

        if (ifNoneMatch.Trim() == "*") return true;

        foreach (var candidate in ifNoneMatch.Split(','))
        {
            var value = candidate.Trim();

            if (value.StartsWith("W/", StringComparison.OrdinalIgnoreCase)) value = value[2..];

            if (string.Equals(value, etag, StringComparison.Ordinal)) return true;
        }

        return false;
    }
}
