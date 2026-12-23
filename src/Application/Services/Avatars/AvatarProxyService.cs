using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using CuMusicClub.Application.Services.Images;
using Microsoft.Extensions.Logging;

namespace CuMusicClub.Application.Services.Avatars;

/// <summary>
/// Аватарки участников: t.me отдаёт 302 без Access-Control-Allow-Origin, поэтому в браузере
/// с CORS-режимом картинка не открывается вовсе. Здесь тот же путь проходится на сервере,
/// а клиент получает обычный same-origin ответ через <see cref="IImageResizeService"/>.
///
/// <para>Кэши: положительный — LRU по адресу (16 МБ), чтобы пересборка атласа и разные
/// размеры одной картинки не скачивали её снова; плюс кэш ресайза по хешу содержимого;
/// отрицательный — на несколько минут, чтобы битая ссылка не дёргала Telegram на каждый
/// запрос. Ошибки пишем в Debug: 404 по аватарке — норма, а не инцидент.</para>
/// </summary>
public sealed class AvatarProxyService(
    HttpClient httpClient,
    IImageResizeService imageResizeService,
    ILogger<AvatarProxyService> logger) : IAvatarProxyService
{
    /// <summary>Имя HttpClient'а в DI: таймаут 5 с и без авто-редиректа (хопы проверяем сами).</summary>
    public const string HttpClientName = "avatars";

    /// <summary>Телеграм отдаёт 302 → CDN; больше двух-трёх хопов на практике не бывает.</summary>
    private const int MaxRedirects = 4;

    /// <summary>Аватарка 320×320 весит ~10 КБ; мегабайт — уже не аватарка.</summary>
    private const long MaxContentBytes = 1024 * 1024;

    private const long SourceCacheBudgetBytes = 16L * 1024 * 1024;

    /// <summary>Сколько битых адресов держим в отрицательном кэше, прежде чем чистить протухшие.</summary>
    private const int NegativeCacheEntries = 512;

    /// <summary>Минуты, на которые запоминаем битый адрес.</summary>
    private const int NegativeCacheMinutes = 3;

    /// <summary>
    /// Скачанные байты по адресу. Ресайз кэшируется отдельно по хешу содержимого, здесь —
    /// чтобы за одним и тем же адресом не ходить в Telegram на каждый размер.
    /// </summary>
    private readonly LruCache<string, AvatarSource> _sources =
        new(SourceCacheBudgetBytes, static source => source.Content.LongLength);

    /// <summary>Адрес → момент (TickCount64), до которого считаем его битым.</summary>
    private readonly ConcurrentDictionary<string, long> _failures = new();

    public async Task<AvatarImage?> GetAsync(string? avatarUrl,
        ImageResizeOptions options,
        ImageOutputFormat format,
        CancellationToken cancellationToken = default)
    {
        // URL приходит из app_user."AvatarUrl", но проверяем и его: чужой хост — не наш запрос
        if (!AvatarHostPolicy.TryParse(avatarUrl, out var uri)) return null;

        var key = uri!.AbsoluteUri;

        var source = await GetSourceAsync(uri!, key, cancellationToken);
        if (source is null)
        {
            MarkFailed(key);
            return null;
        }

        var hashHex = Convert.ToHexString(SHA256.HashData(source.Content)).ToLowerInvariant();

        if (!options.IsResizeRequested) return new AvatarImage(source.Content, source.ContentType, hashHex);

        var resized = await imageResizeService.GetAsync(hashHex, options, format,
            _ => Task.FromResult<byte[]?>(source.Content), cancellationToken);

        // Не декодируется (SVG, битый файл) — считаем, что картинки нет: фронт покажет букву
        if (resized is null)
        {
            MarkFailed(key);
            return null;
        }

        return new AvatarImage(resized.Content, resized.ContentType, hashHex);
    }

    private async Task<AvatarSource?> GetSourceAsync(Uri uri, string key, CancellationToken cancellationToken)
    {
        if (_sources.TryGet(key, out var cached)) return cached;

        if (IsFailedRecently(key)) return null;

        var fetched = await FetchAsync(uri, cancellationToken);

        if (fetched is null)
        {
            logger.LogDebug("Аватарка {Url} не получена — отдаём 404", uri);
            return null;
        }

        _sources.Set(key, fetched);
        return fetched;
    }

    /// <summary>
    /// Проходит цепочку редиректов сам: авто-редирект HttpClient'а нельзя проверить на
    /// allowlist, а один 302 с t.me — это именно тот хоп, который уводит на CDN.
    /// </summary>
    private async Task<AvatarSource?> FetchAsync(Uri uri, CancellationToken cancellationToken)
    {
        var current = uri;

        for (var hop = 0; hop <= MaxRedirects; hop++)
        {
            using var response = await httpClient.SendAsync(
                new HttpRequestMessage(HttpMethod.Get, current),
                HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);

            if (IsRedirect(response.StatusCode))
            {
                var location = response.Headers.Location;
                var next = location is null
                    ? null
                    : location.IsAbsoluteUri
                        ? location
                        : new Uri(current, location);

                // Проверка ПОСЛЕ каждого редиректа: иначе прокси послушно сходит на чужой адрес
                if (!AvatarHostPolicy.IsAllowed(next))
                {
                    logger.LogDebug("Аватарка {Url}: редирект на неразрешённый адрес {Next}", uri, next);
                    return null;
                }

                current = next!;
                continue;
            }

            if (response.StatusCode != HttpStatusCode.OK) return null;

            var contentType = response.Content.Headers.ContentType?.MediaType;
            if (contentType is null || !contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                return null;

            if (response.Content.Headers.ContentLength is { } length && length > MaxContentBytes) return null;

            var content = await ReadLimitedAsync(response.Content, cancellationToken);

            return content is null ? null : new AvatarSource(content, contentType);
        }

        logger.LogDebug("Аватарка {Url}: больше {Max} редиректов", uri, MaxRedirects);
        return null;
    }

    private static bool IsRedirect(HttpStatusCode status) =>
        status is HttpStatusCode.MovedPermanently or HttpStatusCode.Found
            or HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;

    /// <summary>Читает тело с потолком по размеру: чужой сервер может отдать что угодно.</summary>
    private static async Task<byte[]?> ReadLimitedAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];

        while (true)
        {
            var read = await stream.ReadAsync(chunk, cancellationToken);
            if (read <= 0) break;

            if (buffer.Length + read > MaxContentBytes) return null;

            buffer.Write(chunk, 0, read);
        }

        return buffer.Length == 0 ? null : buffer.ToArray();
    }

    private bool IsFailedRecently(string key)
    {
        if (!_failures.TryGetValue(key, out var until)) return false;

        if (Environment.TickCount64 < until) return true;

        _failures.TryRemove(key, out _);
        return false;
    }

    private void MarkFailed(string key)
    {
        if (_failures.Count >= NegativeCacheEntries) PruneFailures();

        _failures[key] = Environment.TickCount64 + NegativeCacheMinutes * 60_000L;
    }

    private void PruneFailures()
    {
        var now = Environment.TickCount64;

        foreach (var (key, until) in _failures)
            if (until <= now) _failures.TryRemove(key, out _);
    }

    private sealed record AvatarSource(byte[] Content, string ContentType);
}
