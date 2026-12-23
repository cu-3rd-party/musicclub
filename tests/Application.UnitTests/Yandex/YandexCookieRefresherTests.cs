using System.Net;
using CuMusicClub.Infrastructure.Yandex;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Yandex;

/// <summary>
///     Продление cookies без браузера: HTTP-сценарии на мок-обработчике. Настоящая сеть в тестах не нужна
///     и не должна вызываться.
/// </summary>
[TestFixture]
[TestOf(typeof(YandexCookieRefresher))]
public class YandexCookieRefresherTests
{
    private const string CookieFilePath = "cookie.txt";
    private const string InitialCookies = "yandexuid=u1; Session_id=old; crookie=keep";

    private string _dir = null!;
    private string _cookiePath = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "yandex-cookie-refresher", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _cookiePath = Path.Combine(_dir, CookieFilePath);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    private void SeedCookieFile(string cookies = InitialCookies)
    {
        File.WriteAllText(_cookiePath, cookies + Environment.NewLine);
    }

    private (YandexCookieRefresher Refresher, Mock<IYandexBrowserCookieRefresher> Browser) Create(
        StubHttpMessageHandler handler, YandexCookieRefreshMode mode = YandexCookieRefreshMode.Http,
        string? cookie = null, bool browserAvailable = true)
    {
        var browser = new Mock<IYandexBrowserCookieRefresher>();
        browser.SetupGet(b => b.IsAvailable).Returns(browserAvailable);
        browser
            .Setup(b => b.RefreshCookiesAsync(It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var refresher = new YandexCookieRefresher(
            new StubHttpClientFactory(handler),
            Options.Create(new YandexWebCalendarOptions
            {
                CookiePath = _cookiePath,
                Cookie = cookie,
                RefreshMode = mode
            }),
            browser.Object,
            NullLogger<YandexCookieRefresher>.Instance);

        return (refresher, browser);
    }

    /// <summary>Паспорт жив: 302 на календарь и полный набор cookies, календарь отдаёт ckey.</summary>
    private static StubHttpMessageHandler LivePassport()
    {
        return new StubHttpMessageHandler(request =>
        {
            if (request.RequestUri!.Host == "passport.yandex.ru")
                return YandexHttpResponse.Redirect("https://calendar.yandex.ru/",
                    "Session_id=new; Domain=.yandex.ru; Path=/; Secure",
                    "sessionid2=s2; Domain=.yandex.ru; Path=/",
                    "yandex_login=who; Domain=.yandex.ru; Path=/");

            return YandexHttpResponse.Html(YandexHttpResponse.CalendarPageWithCKey,
                HttpStatusCode.OK).WithCookies("_yasc=1; Domain=.yandex.ru; Path=/");
        });
    }

    [Test]
    public async Task RefreshAsync_LiveSession_RotatesSessionId_SavesFileAndVerifiesCalendar()
    {
        SeedCookieFile();
        var (refresher, browser) = Create(LivePassport());

        var result = await refresher.RefreshCookiesAsync();

        result.ShouldBeTrue();

        var file = await File.ReadAllTextAsync(_cookiePath);
        file.ShouldContain("Session_id=new");
        file.ShouldNotContain("Session_id=old");
        file.ShouldContain("yandexuid=u1");
        file.ShouldContain("crookie=keep"); // чужие cookies не потерялись
        file.ShouldContain("yandex_login=who");

        browser.Verify(
            b => b.RefreshCookiesAsync(It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task TryRefreshViaHttpAsync_LiveSession_SendsOldCookieThenRotatedOne()
    {
        SeedCookieFile();
        var handler = LivePassport();
        var (refresher, _) = Create(handler);

        var outcome = await refresher.TryRefreshViaHttpAsync();

        outcome.ShouldBe(YandexCookieRefreshOutcome.Refreshed);

        // Паспорт, хоп редиректа на календарь, отдельная проверка календаря
        handler.Requests.Count.ShouldBe(3);
        handler.Requests[0].Uri.AbsoluteUri.ShouldBe(YandexCookieRefresher.PassportUpdateUrl);
        handler.Requests[0].Cookie.ShouldNotBeNull();
        handler.Requests[0].Cookie!.ShouldContain("Session_id=old");
        handler.Requests[1].Cookie!.ShouldContain("Session_id=new");
        handler.Requests[1].Cookie!.ShouldContain("sessionid2=s2");
        handler.Requests[2].Uri.AbsoluteUri.ShouldBe(YandexCookieRefresher.CalendarUrl);
        handler.Requests[2].Cookie!.ShouldContain("_yasc=1");
    }

    [Test]
    public async Task TryRefreshViaHttpAsync_KeepsSetCookieFromEveryHop()
    {
        SeedCookieFile();
        var handler = new StubHttpMessageHandler(request =>
        {
            var url = request.RequestUri!;
            if (url.AbsolutePath == "/auth/update")
                return YandexHttpResponse.Redirect("https://passport.yandex.ru/auth/update/step",
                    "yandexuid=u2; Domain=.yandex.ru; Path=/");

            if (url.AbsolutePath == "/auth/update/step")
                return YandexHttpResponse.Redirect("https://calendar.yandex.ru/",
                    "Session_id=new; Domain=.yandex.ru; Path=/");

            return YandexHttpResponse.Html(YandexHttpResponse.CalendarPageWithCKey)
                .WithCookies("_yasc=1; Domain=.yandex.ru; Path=/");
        });
        var (refresher, _) = Create(handler);

        var outcome = await refresher.TryRefreshViaHttpAsync();

        outcome.ShouldBe(YandexCookieRefreshOutcome.Refreshed);
        handler.Requests.Count.ShouldBe(4); // три хопа цепочки + проверка календаря
        var file = await File.ReadAllTextAsync(_cookiePath);
        file.ShouldContain("yandexuid=u2"); // cookie с первого хопа
        file.ShouldContain("Session_id=new"); // со второго
        file.ShouldContain("_yasc=1"); // с последнего
    }

    [Test]
    public async Task RefreshAsync_DeadSession_ReturnsFalse_KeepsFileAndDoesNotStartBrowser()
    {
        SeedCookieFile();
        var handler = new StubHttpMessageHandler(_ =>
            YandexHttpResponse.Html(YandexHttpResponse.PassportLoginPage));
        var (refresher, browser) = Create(handler);

        var result = await refresher.RefreshCookiesAsync();

        result.ShouldBeFalse();
        handler.Requests.Count.ShouldBe(1);
        (await File.ReadAllTextAsync(_cookiePath)).Trim().ShouldBe(InitialCookies);
        browser.Verify(
            b => b.RefreshCookiesAsync(It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task TryRefreshViaHttpAsync_DeadSession_IsSessionExpired()
    {
        SeedCookieFile();
        var (refresher, _) = Create(new StubHttpMessageHandler(_ =>
            YandexHttpResponse.Html(YandexHttpResponse.PassportLoginPage)));

        var outcome = await refresher.TryRefreshViaHttpAsync();

        outcome.ShouldBe(YandexCookieRefreshOutcome.SessionExpired);
    }

    [Test]
    public async Task RefreshAsync_DeadSessionWithFallback_CallsBrowserOnce()
    {
        SeedCookieFile();
        var (refresher, browser) = Create(
            new StubHttpMessageHandler(_ => YandexHttpResponse.Html(YandexHttpResponse.PassportLoginPage)),
            YandexCookieRefreshMode.HttpWithBrowserFallback);

        var result = await refresher.RefreshCookiesAsync();

        result.ShouldBeTrue();
        browser.Verify(
            b => b.RefreshCookiesAsync(It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Test]
    public async Task RefreshAsync_DeadSessionWithFallback_NoBrowserInImage_ReturnsFalseWithoutBrowserCall()
    {
        SeedCookieFile();
        var (refresher, browser) = Create(
            new StubHttpMessageHandler(_ => YandexHttpResponse.Html(YandexHttpResponse.PassportLoginPage)),
            YandexCookieRefreshMode.HttpWithBrowserFallback, browserAvailable: false);

        var result = await refresher.RefreshCookiesAsync();

        // Образ без Chromium: сессию не восстановить, но и падать не за что
        result.ShouldBeFalse();
        browser.Verify(
            b => b.RefreshCookiesAsync(It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task RefreshAsync_PassportServiceError_IsFailureAndDoesNotStartBrowser()
    {
        SeedCookieFile();
        var handler = new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.InternalServerError));
        var (refresher, browser) = Create(handler, YandexCookieRefreshMode.HttpWithBrowserFallback);

        var result = await refresher.RefreshCookiesAsync();

        result.ShouldBeFalse();
        browser.Verify(
            b => b.RefreshCookiesAsync(It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task RefreshAsync_BrowserMode_DoesNotTouchHttp()
    {
        SeedCookieFile();
        var handler = new StubHttpMessageHandler(_ =>
            throw new InvalidOperationException("HTTP не должен вызываться в режиме Browser"));
        var (refresher, browser) = Create(handler, YandexCookieRefreshMode.Browser);

        var result = await refresher.RefreshCookiesAsync();

        result.ShouldBeTrue();
        handler.Requests.ShouldBeEmpty();
        browser.Verify(
            b => b.RefreshCookiesAsync(It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Test]
    public async Task RefreshAsync_ForceLogin_GoesToBrowser()
    {
        SeedCookieFile();
        var handler = new StubHttpMessageHandler(_ =>
            throw new InvalidOperationException("HTTP не должен вызываться при forceLogin"));
        var (refresher, browser) = Create(handler);

        var result = await refresher.RefreshCookiesAsync(headless: false, forceLogin: true);

        result.ShouldBeTrue();
        handler.Requests.ShouldBeEmpty();
        browser.Verify(
            b => b.RefreshCookiesAsync(false, true, It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Test]
    public async Task RefreshAsync_TransportError_ReturnsFalseAndKeepsFile()
    {
        SeedCookieFile();
        var handler = new StubHttpMessageHandler(_ => throw new HttpRequestException("no route"));
        var (refresher, browser) = Create(handler, YandexCookieRefreshMode.HttpWithBrowserFallback);

        var result = await refresher.RefreshCookiesAsync();

        result.ShouldBeFalse();
        (await File.ReadAllTextAsync(_cookiePath)).Trim().ShouldBe(InitialCookies);
        browser.Verify(
            b => b.RefreshCookiesAsync(It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task TryRefreshViaHttpAsync_CalendarWithoutCKey_ReturnsUnverifiedButSavesSession()
    {
        SeedCookieFile();
        var handler = new StubHttpMessageHandler(request =>
            request.RequestUri!.Host == "passport.yandex.ru"
                ? YandexHttpResponse.Redirect("https://calendar.yandex.ru/",
                    "Session_id=new; Domain=.yandex.ru; Path=/")
                : YandexHttpResponse.Html("<html>без ckey</html>"));
        var (refresher, _) = Create(handler);

        var outcome = await refresher.TryRefreshViaHttpAsync();

        outcome.ShouldBe(YandexCookieRefreshOutcome.RefreshedUnverified);
        (await File.ReadAllTextAsync(_cookiePath)).ShouldContain("Session_id=new");
    }

    [Test]
    public async Task RefreshAsync_NoCookieFileAndNoConfiguredCookie_NeedsLoginAndKeepsQuiet()
    {
        var handler = new StubHttpMessageHandler(_ =>
            throw new InvalidOperationException("запросов быть не должно"));
        var (refresher, browser) = Create(handler);

        var result = await refresher.RefreshCookiesAsync();

        result.ShouldBeFalse();
        handler.Requests.ShouldBeEmpty();
        browser.Verify(
            b => b.RefreshCookiesAsync(It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task RefreshAsync_NoCookiesAtAll_WithFallback_GoesToBrowser()
    {
        var handler = new StubHttpMessageHandler(_ =>
            throw new InvalidOperationException("запросов быть не должно: авторизоваться нечем"));
        var (refresher, browser) = Create(handler, YandexCookieRefreshMode.HttpWithBrowserFallback);

        var result = await refresher.RefreshCookiesAsync();

        result.ShouldBeTrue();
        handler.Requests.ShouldBeEmpty();
        browser.Verify(
            b => b.RefreshCookiesAsync(It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Test]
    public async Task RefreshAsync_CookieFromConfiguration_SeedsFileWhenMissing()
    {
        var handler = LivePassport();
        var (refresher, _) = Create(handler, cookie: InitialCookies);

        var result = await refresher.RefreshCookiesAsync();

        result.ShouldBeTrue();
        File.Exists(_cookiePath).ShouldBeTrue();
        (await File.ReadAllTextAsync(_cookiePath)).ShouldContain("Session_id=new");
    }
}
