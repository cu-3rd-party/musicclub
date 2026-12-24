using System.Globalization;
using System.Net;

namespace CuMusicClub.Infrastructure.Yandex;

/// <summary>
///     Cookie-контейнер сессии Яндекса в формате файла <c>a=1; b=2</c>.
///     Принимает <c>Set-Cookie</c> на каждом хопе редиректа (включая удаление и смену значения) и собирает файл
///     обратно, сохраняя cookies, которых ответ паспорта не касался.
///     Разбор вынесен отдельно от HTTP, чтобы проверяться юнит-тестами без сети.
/// </summary>
public sealed class YandexCookieJar
{
    /// <summary>Домен, которым подписываются cookies из файла: сам формат файла домен не хранит.</summary>
    public const string FileCookieDomain = ".yandex.ru";

    private const string DomainFilter = "yandex";
    private const string DefaultPath = "/";

    // Дефолтный CookieContainer держит всего 20 cookies на домен, а живой набор Яндекса — 25–30
    // (Session_id, sessionid2, sessar, L, yandex_login, _yasc, yandex_expboxes...). С дефолтом
    // контейнер вытеснял авторизационные cookies: файл сохранялся без Session_id, и сессия «умирала»
    // без шанса на продление.
    private const int ContainerCapacity = 300;
    private const int PerDomainCapacity = 200;
    private const int MaxCookieSize = 8192;

    private readonly CookieContainer _container;

    private YandexCookieJar(CookieContainer container)
    {
        _container = container;
    }

    /// <summary>Загружает cookies из строки файла/конфига (формат заголовка <c>Cookie</c>).</summary>
    public static YandexCookieJar FromCookieFile(string? cookieFileContent)
    {
        var container = new CookieContainer(ContainerCapacity, PerDomainCapacity, MaxCookieSize);

        foreach (var (name, value) in ParseCookieHeader(cookieFileContent))
            try
            {
                container.Add(new Cookie(name, value, DefaultPath, FileCookieDomain));
            }
            catch (CookieException)
            {
                // Мусорное имя/значение в файле — пропускаем, остальные cookies важнее
            }

        return new YandexCookieJar(container);
    }

    /// <summary>Разбирает строку формата <c>a=1; b=2</c> на пары. Повтор имени перекрывает предыдущий.</summary>
    public static IEnumerable<(string Name, string Value)> ParseCookieHeader(string? cookieHeader)
    {
        if (string.IsNullOrWhiteSpace(cookieHeader))
            yield break;

        foreach (var item in cookieHeader.Split(';'))
        {
            var parts = item.Split('=', 2);
            if (parts.Length != 2)
                continue;

            var name = parts[0].Trim();
            if (name.Length == 0)
                continue;

            yield return (name, parts[1].Trim());
        }
    }

    /// <summary>Разбирает один заголовок <c>Set-Cookie</c>. <c>null</c> — строку не удалось разобрать.</summary>
    /// <remarks>
    ///     Удаление — это cookie с прошедшим <c>Expires</c>/<c>Max-Age&lt;=0</c>: <see cref="CookieContainer" />
    ///     сам убирает прежнюю запись с тем же именем/доменом/путём.
    /// </remarks>
    public static Cookie? ParseSetCookie(string header, Uri requestUri)
    {
        if (string.IsNullOrWhiteSpace(header))
            return null;

        var segments = header.Split(';');
        var pair = segments[0];
        var separator = pair.IndexOf('=');
        if (separator <= 0)
            return null;

        var name = pair[..separator].Trim();
        var value = pair[(separator + 1)..].Trim();
        if (name.Length == 0 || name.StartsWith('$'))
            return null;

        // Без Domain — host-only cookie того хоста, который её прислал
        var domain = requestUri.Host;
        var path = DefaultPath;
        var secure = false;
        DateTime? expires = null;

        foreach (var rawSegment in segments.Skip(1))
        {
            var segment = rawSegment.Trim();
            if (segment.Length == 0)
                continue;

            var attributeSeparator = segment.IndexOf('=');
            var attribute = (attributeSeparator < 0 ? segment : segment[..attributeSeparator]).Trim().ToLowerInvariant();
            var attributeValue = attributeSeparator < 0 ? string.Empty : segment[(attributeSeparator + 1)..].Trim();

            switch (attribute)
            {
                case "domain" when attributeValue.Length > 0:
                    domain = attributeValue.StartsWith('.') ? attributeValue : "." + attributeValue;
                    break;
                case "path" when attributeValue.StartsWith('/'):
                    path = attributeValue;
                    break;
                case "max-age" when int.TryParse(attributeValue, NumberStyles.Integer, CultureInfo.InvariantCulture,
                    out var seconds):
                    expires = seconds <= 0
                        ? DateTime.UnixEpoch
                        : DateTime.UtcNow.AddSeconds(seconds);
                    break;
                case "expires" when DateTimeOffset.TryParse(attributeValue, CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed):
                    expires = parsed.UtcDateTime;
                    break;
                case "secure":
                    secure = true;
                    break;
            }
        }

        return new Cookie(name, value, path, domain)
        {
            Secure = secure,
            Expires = expires ?? DateTime.MinValue
        };
    }

    /// <summary>Заголовок <c>Cookie</c> для запроса: все cookies, подходящие под адрес.</summary>
    public string GetCookieHeader(Uri uri)
    {
        return _container.GetCookieHeader(uri);
    }

    /// <summary>Применяет <c>Set-Cookie</c> одного хопа. Возвращает число разобранных cookies.</summary>
    public int ApplySetCookies(Uri requestUri, IEnumerable<string> setCookieHeaders)
    {
        var applied = 0;
        foreach (var header in setCookieHeaders)
        {
            var cookie = ParseSetCookie(header, requestUri);
            if (cookie == null)
                continue;

            try
            {
                // Свежее (или удаляющее) значение перекрывает прежнее с другого домена:
                // файл хранит одно значение на имя
                DropSuperseded(cookie);
                _container.Add(cookie);
                applied++;
            }
            catch (CookieException)
            {
                // Кривой Set-Cookie не должен ронять продление сессии
            }
        }

        return applied;
    }

    /// <summary>Удаляет одноимённые cookies с других доменов (значение отличается или cookie удаляют).</summary>
    private void DropSuperseded(Cookie incoming)
    {
        var stale = GetCookies()
            .Where(c => c.Name == incoming.Name
                        && !c.Domain.Equals(incoming.Domain, StringComparison.OrdinalIgnoreCase)
                        && c.Value != incoming.Value)
            .ToArray();

        foreach (var cookie in stale)
            try
            {
                // Добавление просроченной cookie убирает прежнюю с тем же именем/доменом/путём
                _container.Add(new Cookie(cookie.Name, string.Empty, cookie.Path, cookie.Domain)
                {
                    Expires = DateTime.UnixEpoch
                });
            }
            catch (CookieException)
            {
            }
    }

    /// <summary>Значение cookie (при дублях на разных доменах — с самым общим доменом).</summary>
    public string? GetValue(string name)
    {
        return GetCookies()
            .Where(c => c.Name == name)
            .OrderBy(c => c.Domain.Length)
            .Select(c => c.Value)
            .FirstOrDefault();
    }

    public bool HasCookie(string name)
    {
        return GetCookies().Any(c => c.Name == name);
    }

    /// <summary>Все живые cookies контейнера.</summary>
    public IReadOnlyList<Cookie> GetCookies()
    {
        return _container.GetAllCookies()
            .Cast<Cookie?>()
            .Where(c => c != null)
            .Select(c => c!)
            .ToArray();
    }

    /// <summary>
    ///     Сериализует cookies в формат файла: <c>a=1; b=2</c>, только яндексовые домены.
    ///     Одинаковые имена на разных поддоменах схлопываются в cookie с самым общим доменом.
    /// </summary>
    public string ToCookieFile()
    {
        var pairs = GetCookies()
            .Where(c => c.Domain.Contains(DomainFilter, StringComparison.OrdinalIgnoreCase))
            .GroupBy(c => c.Name)
            .Select(g => g.OrderBy(c => c.Domain.Length).ThenBy(c => c.Path.Length).First())
            .OrderBy(c => c.Name, StringComparer.Ordinal)
            .Select(c => $"{c.Name}={c.Value}");

        return string.Join("; ", pairs);
    }
}
