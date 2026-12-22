using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using CuMusicClub.Application.Common.Options;
using Microsoft.Extensions.Options;

namespace CuMusicClub.Application.Services.Song;

public interface IYandexMusicCoverService
{
    /// <summary>
    /// Ссылка на обложку трека/альбома Яндекс Музыки или <c>null</c>, если её не достать.
    /// </summary>
    Task<string?> FindCoverUrlAsync(string linkUrl, CancellationToken cancellationToken = default);
}

/// <summary>
/// Обложка Яндекс Музыки по ссылке на трек: <c>api.music.yandex.net/tracks/{id}</c> отдаёт
/// <c>coverUri</c> вида <c>avatars.yandex.net/get-music-content/.../%%</c>, вместо <c>%%</c>
/// подставляем размер. Для ссылки на альбом — то же через <c>/albums/{id}</c>.
/// </summary>
public sealed class YandexMusicCoverService : IYandexMusicCoverService
{
    // Размер, который avatars.yandex.net отдаёт вместо "%%" (оригиналы бывают по 5 МБ)
    private const string CoverSize = "1000x1000";
    private const string ApiBaseUrl = "https://api.music.yandex.net";

    private static readonly Regex TrackRegex =
        new(@"/tracks?/(?<id>\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex AlbumRegex =
        new(@"/albums?/(?<id>\d+)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly HttpClient _httpClient;

    public YandexMusicCoverService(IOptions<YandexMusicOptions> options)
    {
        _httpClient = new HttpClient(CreateHandler(options.Value.ProxyUrl))
        {
            Timeout = TimeSpan.FromSeconds(20),
        };
    }

    public async Task<string?> FindCoverUrlAsync(string linkUrl, CancellationToken cancellationToken = default)
    {
        var endpoint = BuildEndpoint(linkUrl);
        if (endpoint is null) return null;

        using var response = await _httpClient.GetAsync(endpoint, cancellationToken);
        if (!response.IsSuccessStatusCode) return null;

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);

        return ExtractCoverUri(json.RootElement);
    }

    /// <summary>
    /// Обложка из ответа API: у треков <c>result</c> — массив, у альбомов — объект.
    /// </summary>
    public static string? ExtractCoverUri(JsonElement root)
    {
        if (!root.TryGetProperty("result", out var result)) return null;

        JsonElement item;
        switch (result.ValueKind)
        {
            case JsonValueKind.Array:
                if (result.GetArrayLength() == 0) return null;
                item = result[0];
                break;
            case JsonValueKind.Object:
                item = result;
                break;
            default:
                return null;
        }

        var coverUri = item.TryGetProperty("coverUri", out var cover) ? cover.GetString() : null;
        if (string.IsNullOrWhiteSpace(coverUri))
            coverUri = item.TryGetProperty("ogImage", out var ogImage) ? ogImage.GetString() : null;

        return BuildCoverUrl(coverUri);
    }

    /// <summary>
    /// <c>api.music.yandex.net/tracks|albums/{id}</c> для ссылки на Яндекс Музыку (трек приоритетнее).
    /// </summary>
    public static string? BuildEndpoint(string? linkUrl)
    {
        if (!Uri.TryCreate(linkUrl, UriKind.Absolute, out var uri)) return null;
        if (!uri.Host.Contains("music.yandex.", StringComparison.OrdinalIgnoreCase)) return null;

        var trackId = TrackRegex.Match(uri.AbsolutePath);
        if (trackId.Success) return $"{ApiBaseUrl}/tracks/{trackId.Groups["id"].Value}";

        var albumId = AlbumRegex.Match(uri.AbsolutePath);
        if (albumId.Success) return $"{ApiBaseUrl}/albums/{albumId.Groups["id"].Value}";

        return null;
    }

    /// <summary>
    /// <c>coverUri</c> Яндекса — путь на avatars.yandex.net с <c>%%</c> вместо размера.
    /// </summary>
    public static string? BuildCoverUrl(string? coverUri)
    {
        if (string.IsNullOrWhiteSpace(coverUri)) return null;

        var url = coverUri.Trim().Replace("%%", CoverSize, StringComparison.Ordinal);

        if (url.StartsWith("//", StringComparison.Ordinal)) url = "https:" + url;
        else if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = "https://" + url;

        return url;
    }

    /// <summary>HttpClient c опциональным HTTP-прокси (креды берём из URL).</summary>
    public static HttpClientHandler CreateHandler(string? proxyUrl)
    {
        var handler = new HttpClientHandler();

        var trimmed = proxyUrl?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return handler;

        var proxyUri = new Uri(trimmed);
        var proxy = new WebProxy($"{proxyUri.Scheme}://{proxyUri.Authority}");
        if (!string.IsNullOrEmpty(proxyUri.UserInfo))
        {
            var credentials = proxyUri.UserInfo.Split(':', 2);
            if (credentials.Length == 2)
                proxy.Credentials = new NetworkCredential(credentials[0], credentials[1]);
        }

        handler.Proxy = proxy;
        handler.UseProxy = true;

        return handler;
    }
}
