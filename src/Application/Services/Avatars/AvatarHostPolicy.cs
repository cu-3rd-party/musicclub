namespace CuMusicClub.Application.Services.Avatars;

/// <summary>
/// Какие адреса аватарок разрешено скачивать прокси. URL берётся только из
/// <c>app_user."AvatarUrl"</c>, но и его проверяем: без allowlist эндпоинт стал бы
/// открытым SSRF-прокси, который по запросу сходит на любой адрес.
///
/// <para>Разрешены только https и ровно эти хосты: <c>t.me</c>, <c>telegram.org</c>,
/// <c>telesco.pe</c> и CDN телеграма <c>cdn*.telesco.pe</c> (например <c>cdn4.telesco.pe</c>,
/// куда ведёт 302 с t.me). Всё остальное — отказ.</para>
/// </summary>
public static class AvatarHostPolicy
{
    private static readonly string[] ExactHosts = ["t.me", "telegram.org", "telesco.pe"];

    private const string TelegramCdnSuffix = ".telesco.pe";
    private const string TelegramCdnPrefix = "cdn";

    /// <summary>
    /// Разбирает адрес аватарки и сразу проверяет его по allowlist. Невалидный,
    /// не-https или чужой адрес — <c>false</c> и <c>null</c> в <paramref name="uri"/>.
    /// </summary>
    public static bool TryParse(string? raw, out Uri? uri)
    {
        uri = null;

        if (string.IsNullOrWhiteSpace(raw)) return false;

        if (!Uri.TryCreate(raw.Trim(), UriKind.Absolute, out var parsed)) return false;

        if (!IsAllowed(parsed)) return false;

        uri = parsed;
        return true;
    }

    /// <summary>Адрес целиком: https, разрешённый хост и стандартный порт.</summary>
    public static bool IsAllowed(Uri? uri)
    {
        if (uri is null) return false;
        if (!uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        // Явный порт — это уже не «тот самый» telegram, а произвольный сервис на его имени
        if (!uri.IsDefaultPort) return false;

        return IsAllowedHost(uri.Host);
    }

    /// <summary>Хост без схемы: используется при проверке каждого редиректа.</summary>
    public static bool IsAllowedHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;

        var normalized = host.Trim().TrimEnd('.').ToLowerInvariant();

        if (ExactHosts.Contains(normalized)) return true;

        // cdn4.telesco.pe и подобные: одна метка, начинающаяся с cdn
        if (!normalized.EndsWith(TelegramCdnSuffix, StringComparison.Ordinal)) return false;

        var label = normalized[..^TelegramCdnSuffix.Length];

        return label.StartsWith(TelegramCdnPrefix, StringComparison.Ordinal) && !label.Contains('.');
    }
}
