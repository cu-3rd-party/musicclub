using CuMusicClub.Infrastructure.Yandex;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Yandex;

/// <summary>
///     ckey Яндекс.Почты: почта отдаёт 301, поэтому путь должен идти по редиректам сам —
///     и ни в коем случае не поднимать браузер, если ckey не нашёлся.
/// </summary>
[TestFixture]
[TestOf(typeof(YandexWebSession))]
public class YandexWebSessionCKeyTests
{
    private const string CalendarPageWithCKey = "<html>{\"ckey\":\"cal-ck\"}</html>";
    private const string MailPageWithCKey = "<html>{\"ckey\":\"mail-ck\"}</html>";

    private string _dir = null!;
    private string _cookiePath = null!;
    private Mock<IYandexCookieRefresher> _refresher = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "yandex-ckey", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _cookiePath = Path.Combine(_dir, "cookie.txt");
        File.WriteAllText(_cookiePath, "yandexuid=u1; Session_id=s; yandex_login=who");

        _refresher = new Mock<IYandexCookieRefresher>();
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    private YandexWebSession Create(StubHttpMessageHandler handler)
    {
        return new YandexWebSession(
            new StubHttpClientFactory(handler),
            _refresher.Object,
            Options.Create(new YandexWebCalendarOptions { CookiePath = _cookiePath }),
            NullLogger<YandexWebSession>.Instance);
    }

    [Test]
    public async Task GetMailCKeyAsync_FollowsMailRedirectAndReadsCKey()
    {
        var handler = new StubHttpMessageHandler(request =>
        {
            var url = request.RequestUri!;
            if (url.Host == "calendar.yandex.ru")
                return YandexHttpResponse.Html(CalendarPageWithCKey);
            if (url.AbsolutePath == "/")
                return YandexHttpResponse.Redirect("https://mail.yandex.ru/neo/");
            return YandexHttpResponse.Html(MailPageWithCKey);
        });

        var session = Create(handler);
        var ckey = await session.GetMailCKeyAsync();

        ckey.ShouldBe("mail-ck");
        handler.RequestedUrls.ShouldContain("https://mail.yandex.ru/neo/");
        _refresher.Verify(
            r => r.RefreshCookiesAsync(It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task GetMailCKeyAsync_WithoutCKey_ThrowsCKeyUnavailable_NotAuth()
    {
        var handler = new StubHttpMessageHandler(request =>
            request.RequestUri!.Host == "calendar.yandex.ru"
                ? YandexHttpResponse.Html(CalendarPageWithCKey)
                : YandexHttpResponse.Redirect("https://mail.yandex.ru/neo/"));

        var session = Create(handler);

        await Should.ThrowAsync<YandexCKeyUnavailableException>(() => session.GetMailCKeyAsync());
    }

    [Test]
    public async Task GetMailCKeyAsync_RedirectToPassport_IsAuthException()
    {
        var handler = new StubHttpMessageHandler(request =>
            request.RequestUri!.Host == "calendar.yandex.ru"
                ? YandexHttpResponse.Html(CalendarPageWithCKey)
                : YandexHttpResponse.Redirect("https://passport.yandex.ru/auth?retpath=mail"));

        var session = Create(handler);

        await Should.ThrowAsync<YandexWebAuthException>(() => session.GetMailCKeyAsync());
    }

    [Test]
    public async Task MailClient_WhenCKeyMissing_DoesNotRefreshSessionWithBrowser()
    {
        var handler = new StubHttpMessageHandler(request =>
            request.RequestUri!.Host == "calendar.yandex.ru"
                ? YandexHttpResponse.Html(CalendarPageWithCKey)
                : YandexHttpResponse.Html("<html>страница без ckey</html>"));

        var session = Create(handler);
        var circuit = new YandexMailApiCircuit(NullLogger<YandexMailApiCircuit>.Instance);
        var client = new YandexMailClient(
            new StubHttpClientFactory(handler), session, circuit, NullLogger<YandexMailClient>.Instance);

        // Не ошибка наружу и не цикл: пустой ответ, предохранитель закрывает почту на час
        var result = await client.CallAsync("abook-contacts", new { q = "Иванов" });

        result.ValueKind.ShouldBe(System.Text.Json.JsonValueKind.Undefined);
        circuit.IsOpen.ShouldBeTrue();

        // Главное: неудача с ckey почты больше не тянет за собой Playwright
        _refresher.Verify(
            r => r.RefreshCookiesAsync(It.IsAny<bool>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Test]
    public async Task GetStateAsync_CalendarCKey_IsReadWithoutRedirects()
    {
        var handler = new StubHttpMessageHandler(_ => YandexHttpResponse.Html(CalendarPageWithCKey));
        var session = Create(handler);

        var state = await session.GetStateAsync();

        state.CKey.ShouldBe("cal-ck");
        state.Uid.ShouldBe("u1");
    }
}
