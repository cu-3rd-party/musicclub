using System.Net;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CuMusicClub.Infrastructure.Yandex;

/// <summary>Чем закончилась попытка продлить сессию по HTTP.</summary>
public enum YandexCookieRefreshOutcome
{
    /// <summary>Сессия жива (Session_id при необходимости перевыпущен), календарь отдал ckey.</summary>
    Refreshed,

    /// <summary>Cookies сохранены, но проверка календаря не прошла (сеть/вёрстка).</summary>
    RefreshedUnverified,

    /// <summary>Сессии нет (нечем авторизоваться) или цепочка паспорта закончилась логином: нужен вход.</summary>
    SessionExpired,

    /// <summary>Не удалось выполнить запрос (сеть или ошибка паспорта).</summary>
    Failed
}

/// <summary>
///     Продление cookies Яндекс.Календаря без браузера: один GET на <c>passport.yandex.ru/auth/update</c>
///     с cookie-контейнером. Паспорт при живой серверной сессии выдаёт новый <c>Session_id</c> и полный набор
///     cookies — без пароля, капчи и Playwright (см. <c>docs/yandex-cookie-refresh.md</c>).
///     Playwright остался только фолбэком на случай «сессия умерла — нужен вход»
///     (<see cref="YandexCookieRefreshMode.HttpWithBrowserFallback" />).
/// </summary>
public sealed partial class YandexCookieRefresher(
    IHttpClientFactory httpClientFactory,
    IOptions<YandexWebCalendarOptions> options,
    IYandexBrowserCookieRefresher browser,
    ILogger<YandexCookieRefresher> logger) : IYandexCookieRefresher
{
    /// <summary>Имя HttpClient. Обработчик не должен сам ходить по редиректам и хранить cookies.</summary>
    public const string HttpClientName = "yandex-passport";

    /// <summary>Молчаливый апдейт паспорта: продлевает сессию и перевыпускает Session_id.</summary>
    public const string PassportUpdateUrl =
        "https://passport.yandex.ru/auth/update?retpath=https%3A%2F%2Fcalendar.yandex.ru%2F";

    /// <summary>Проверка результата: страница календаря должна отдать ckey.</summary>
    public const string CalendarUrl = "https://calendar.yandex.ru/";

    private const string UserAgent =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";
    private const int MaxRedirects = 6;

    private readonly YandexWebCalendarOptions _options = options.Value;

    public async Task<bool> RefreshCookiesAsync(bool headless = true, bool forceLogin = false,
        CancellationToken ct = default)
    {
        // Явный запрос входа — это работа для браузера, HTTP-продление тут ни при чём
        if (forceLogin)
        {
            logger.LogInformation("🔑 forceLogin: открываем браузер для входа (режим {Mode})", _options.RefreshMode);
            return await browser.RefreshCookiesAsync(headless, true, ct);
        }

        if (_options.RefreshMode == YandexCookieRefreshMode.Browser)
            return await browser.RefreshCookiesAsync(headless, ct: ct);

        var outcome = await TryRefreshViaHttpAsync(ct);

        switch (outcome)
        {
            case YandexCookieRefreshOutcome.Refreshed:
            case YandexCookieRefreshOutcome.RefreshedUnverified:
                return true;

            case YandexCookieRefreshOutcome.SessionExpired
                when _options.RefreshMode == YandexCookieRefreshMode.HttpWithBrowserFallback
                     && browser.IsAvailable:
                logger.LogWarning("🔑 Сессия Яндекса умерла — пробуем войти через браузер (фолбэк)");
                return await browser.RefreshCookiesAsync(headless, ct: ct);

            case YandexCookieRefreshOutcome.SessionExpired
                when _options.RefreshMode == YandexCookieRefreshMode.HttpWithBrowserFallback:
                // Образ без Chromium: браузерного фолбэка нет, и это штатно — говорим прямо, что делать
                logger.LogError(
                    "❌ Сессия Яндекса умерла, а браузерного входа в этом образе нет (сборка без Chromium). " +
                    "Положите свежие cookies в {CookiePath}, либо соберите образ с --build-arg WITH_BROWSER=true",
                    Path.GetFullPath(_options.CookiePath));
                return false;

            case YandexCookieRefreshOutcome.SessionExpired:
                logger.LogError(
                    "❌ Сессии Яндекса нет или она умерла: продлить её без входа нельзя. " +
                    "Нужны свежие cookies в {CookiePath} или вход через браузер " +
                    "(YandexCalendar__RefreshMode=HttpWithBrowserFallback + логин/пароль)",
                    Path.GetFullPath(_options.CookiePath));
                return false;

            default:
                return false;
        }
    }

    /// <summary>
    ///     HTTP-продление: GET паспорта по всем хопам редиректа с cookie-контейнером, сохранение файла,
    ///     проверка календарём. Сеть наружу только здесь — юнит-тесты подменяют HttpClient.
    /// </summary>
    public async Task<YandexCookieRefreshOutcome> TryRefreshViaHttpAsync(CancellationToken ct = default)
    {
        var cookiePath = Path.GetFullPath(_options.CookiePath);
        if (!File.Exists(cookiePath) && string.IsNullOrWhiteSpace(_options.Cookie))
        {
            logger.LogError("❌ Нет cookie-файла {CookiePath} и пустой YandexCalendar__Cookie — авторизоваться нечем",
                cookiePath);
            return YandexCookieRefreshOutcome.SessionExpired;
        }

        var jar = YandexCookieJar.FromCookieFile(
            File.Exists(cookiePath) ? await File.ReadAllTextAsync(cookiePath, ct) : _options.Cookie);

        if (!jar.HasCookie("Session_id"))
            logger.LogWarning("⚠️ В cookies нет Session_id: апдейт паспорта может не сработать");

        var client = httpClientFactory.CreateClient(HttpClientName);

        // Хопы: паспорт отвечает 302 на цель и раздаёт Set-Cookie по дороге
        using var update = await SendAsync(client, jar, new Uri(PassportUpdateUrl), ct);
        if (update == null)
            return YandexCookieRefreshOutcome.Failed;

        // Признак «сессия умерла» — цепочка закончилась страницей логина на паспорте:
        // 200 без редиректа на целевой сервис. Прочие ответы паспорта — сбой, но не смерть сессии
        if (IsPassport(update.FinalUri))
            return update.Message.StatusCode == HttpStatusCode.OK
                ? YandexCookieRefreshOutcome.SessionExpired
                : YandexCookieRefreshOutcome.Failed;

        if ((int)update.Message.StatusCode is < 200 or >= 300)
            return YandexCookieRefreshOutcome.Failed;

        var rotated = update.SetCookies.Any(pair =>
            (pair.Key is "Session_id" or "sessionid2") && pair.Value.Length > 0);
        var cookies = jar.GetCookies();
        await SaveCookieFileAsync(jar, cookiePath, ct);

        logger.LogInformation(
            "✅ Паспорт ответил (HTTP {Status}, {Hops} запросов): Session_id {Rotation}, cookies: {Count}, логин: {Login}",
            (int)update.Message.StatusCode, update.Hops, rotated ? "обновлён" : "не менялся (сессия жива)",
            cookies.Count, jar.GetValue("yandex_login") ?? "н/д");

        // Приёмка: календарь должен открыться и отдать ckey
        using var calendar = await SendAsync(client, jar, new Uri(CalendarUrl), ct);
        if (calendar == null)
            return YandexCookieRefreshOutcome.RefreshedUnverified;

        var html = await calendar.Message.Content.ReadAsStringAsync(ct);
        var onPassport = IsPassport(calendar.FinalUri);
        if (calendar.Message.StatusCode == HttpStatusCode.OK && !onPassport && CKeyRegex().IsMatch(html))
        {
            logger.LogInformation("✅ Сессия Яндекса рабочая: календарь отдал ckey (HTTP 200)");
            return YandexCookieRefreshOutcome.Refreshed;
        }

        logger.LogWarning(
            "⚠️ Cookies продлены, но проверка календаря не прошла: HTTP {Status}, редирект на паспорт: {OnPassport}, ckey: {HasCKey}",
            (int)calendar.Message.StatusCode, onPassport, CKeyRegex().IsMatch(html));
        return YandexCookieRefreshOutcome.RefreshedUnverified;
    }

    /// <summary>
    ///     GET с ручным проходом по редиректам: на каждом хопе cookie-заголовок собирается из контейнера,
    ///     а <c>Set-Cookie</c> ответа в него добавляется. Так цепочка паспорта не рвётся
    ///     (автоматический редирект с фиксированным заголовком cookies теряет).
    /// </summary>
    private async Task<HopResult?> SendAsync(HttpClient client, YandexCookieJar jar, Uri uri,
        CancellationToken ct)
    {
        var current = uri;
        var setCookies = new Dictionary<string, string>(StringComparer.Ordinal);

        for (var hop = 1; hop <= MaxRedirects + 1; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            var cookieHeader = jar.GetCookieHeader(current);
            if (cookieHeader.Length > 0)
                request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            request.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml");

            HttpResponseMessage response;
            try
            {
                response = await client.SendAsync(request, ct);
            }
            catch (Exception ex) when ((ex is HttpRequestException or TaskCanceledException)
                                       && !ct.IsCancellationRequested)
            {
                logger.LogWarning("🌐 {Host}: запрос не выполнен: {Reason}", current.Host, ex.Message);
                return null;
            }

            var headers = response.Headers.TryGetValues("Set-Cookie", out var values) ? values.ToArray() : [];
            var applied = jar.ApplySetCookies(current, headers);
            foreach (var header in headers)
            {
                var cookie = YandexCookieJar.ParseSetCookie(header, current);
                if (cookie is { Expired: false } && cookie.Value.Length > 0)
                    setCookies[cookie.Name] = cookie.Value;
            }

            logger.LogDebug("🌐 {Url} → HTTP {Status} (cookies: {Applied})", current,
                (int)response.StatusCode, applied);

            var location = response.Headers.Location;
            if ((int)response.StatusCode is >= 300 and < 400 && location != null)
            {
                current = new Uri(current, location);
                response.Dispose();
                continue;
            }

            return new HopResult(response, current, hop, setCookies);
        }

        logger.LogWarning("🌐 {Url}: больше {Max} редиректов — цепочка оборвана", uri, MaxRedirects);
        return null;
    }

    private static bool IsPassport(Uri uri)
    {
        return uri.Host.Contains("passport.yandex", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Атомарная запись, чтобы читатели не увидели полуфайл.</summary>
    private static async Task SaveCookieFileAsync(YandexCookieJar jar, string cookiePath, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(cookiePath)!);
        var tmpPath = cookiePath + ".tmp";
        await File.WriteAllTextAsync(tmpPath, jar.ToCookieFile() + Environment.NewLine, ct);
        File.Move(tmpPath, cookiePath, true);
    }

    [GeneratedRegex("\"ckey\"\\s*:\\s*\"([^\"]+)\"")]
    private static partial Regex CKeyRegex();

    /// <summary>Ответ последнего хопа цепочки редиректов.</summary>
    private sealed class HopResult(
        HttpResponseMessage message,
        Uri finalUri,
        int hops,
        IReadOnlyDictionary<string, string> setCookies) : IDisposable
    {
        public HttpResponseMessage Message { get; } = message;

        public Uri FinalUri { get; } = finalUri;

        /// <summary>Сколько HTTP-запросов потребовалось (включая редиректы).</summary>
        public int Hops { get; } = hops;

        /// <summary>Непустые cookies, которые паспорт выдал на любом хопе (имя → значение).</summary>
        public IReadOnlyDictionary<string, string> SetCookies { get; } = setCookies;

        public void Dispose()
        {
            Message.Dispose();
        }
    }
}
