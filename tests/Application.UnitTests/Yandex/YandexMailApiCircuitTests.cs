using System.Text.Json;
using CuMusicClub.Infrastructure.Yandex;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Yandex;

/// <summary>
///     Почтовый web-API отвечает AUTH_NO_AUTH (сессия не авторизует почту) — и это не лечится ни ckey,
///     ни перечитыванием cookies. Проверяем, что клиент делает ровно один повтор, дальше молчит час:
///     один Warning без исключения, никаких запросов на каждого пользователя.
/// </summary>
[TestFixture]
[TestOf(typeof(YandexMailApiCircuit))]
public class YandexMailApiCircuitTests
{
    private const string CalendarPageWithCKey = "<html>{\"ckey\":\"cal-ck\"}</html>";
    private const string MailPageWithCKey = "<html>{\"ckey\":\"mail-ck\"}</html>";
    private const string AuthNoAuth =
        "{\"models\":[{\"status\":\"error\",\"error\":{\"code\":\"AUTH_NO_AUTH\"}}]}";

    private string _dir = null!;
    private string _cookiePath = null!;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "yandex-mail-circuit", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _cookiePath = Path.Combine(_dir, "cookie.txt");
        File.WriteAllText(_cookiePath, "yandexuid=u1; Session_id=s; yandex_login=who");
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    /// <summary>Почта отвечает ошибкой модели, календарь — ckey (иначе нечем проверять сессию).</summary>
    private static StubHttpMessageHandler MailErrorHandler()
    {
        return new StubHttpMessageHandler(request =>
        {
            var uri = request.RequestUri!;
            if (uri.Host == "calendar.yandex.ru")
                return YandexHttpResponse.Html(CalendarPageWithCKey);
            if (uri.AbsolutePath.StartsWith("/web-api/", StringComparison.Ordinal))
                return YandexHttpResponse.Json(AuthNoAuth);
            return YandexHttpResponse.Html(MailPageWithCKey);
        });
    }

    private YandexWebSession CreateSession(StubHttpMessageHandler handler)
    {
        return new YandexWebSession(
            new StubHttpClientFactory(handler),
            Moq.Mock.Of<IYandexCookieRefresher>(),
            Options.Create(new YandexWebCalendarOptions { CookiePath = _cookiePath }),
            NullLogger<YandexWebSession>.Instance);
    }

    private static int ModelRequests(StubHttpMessageHandler handler)
    {
        return handler.RequestedUrls.Count(url => url.Contains("/web-api/models", StringComparison.Ordinal));
    }

    [Test]
    public async Task CallAsync_OnAuthNoAuth_RetriesOnceThenReturnsEmptyAndOpensCircuit()
    {
        var handler = MailErrorHandler();
        var circuit = new YandexMailApiCircuit(NullLogger<YandexMailApiCircuit>.Instance);
        var client = new YandexMailClient(
            new StubHttpClientFactory(handler), CreateSession(handler), circuit,
            NullLogger<YandexMailClient>.Instance);

        var result = await client.CallAsync("abook-contacts", new { q = "Иванов", pagesize = "5" });

        result.ValueKind.ShouldBe(JsonValueKind.Undefined, "клиент не бросает — возвращает пустоту");
        ModelRequests(handler).ShouldBe(2, "первая попытка + ровно один повтор, не цикл");
        circuit.IsOpen.ShouldBeTrue();
    }

    [Test]
    public async Task CallAsync_WhileCircuitOpen_SendsNothingToMailApi()
    {
        var handler = MailErrorHandler();
        var circuit = new YandexMailApiCircuit(NullLogger<YandexMailApiCircuit>.Instance);
        var client = new YandexMailClient(
            new StubHttpClientFactory(handler), CreateSession(handler), circuit,
            NullLogger<YandexMailClient>.Instance);

        await client.CallAsync("abook-contacts", new { q = "Иванов" });
        var requestsAfterFirstUser = handler.Requests.Count;

        var result = await client.CallAsync("abook-contacts", new { q = "Петров" });

        result.ValueKind.ShouldBe(JsonValueKind.Undefined);
        handler.Requests.Count.ShouldBe(requestsAfterFirstUser, "второй пользователь не должен порождать запросы");
    }

    [Test]
    public void Open_LogsSingleWarningWithoutException()
    {
        var logger = new RecordingLogger<YandexMailApiCircuit>();
        var circuit = new YandexMailApiCircuit(logger);

        circuit.Open("Яндекс: ошибка модели abook-contacts: {\"code\":\"AUTH_NO_AUTH\"}");
        circuit.Open("Яндекс: ошибка модели abook-contacts: {\"code\":\"AUTH_NO_AUTH\"}");

        var warnings = logger.Entries.Where(entry => entry.Level == LogLevel.Warning).ToArray();
        warnings.Length.ShouldBe(1, "одна строка за паузу, а не на каждого пользователя");
        warnings[0].Exception.ShouldBeNull("обычный отказ почты — не исключение");
        warnings[0].Message.ShouldContain("адресной книге почты");
        warnings[0].Message.ShouldContain("Календарь");
    }

    [Test]
    public async Task Circuit_AfterCooldown_AllowsOneMoreAttempt()
    {
        var handler = MailErrorHandler();
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 23, 2, 0, 0, TimeSpan.Zero));
        var circuit = new YandexMailApiCircuit(NullLogger<YandexMailApiCircuit>.Instance) { TimeProvider = time };
        var client = new YandexMailClient(
            new StubHttpClientFactory(handler), CreateSession(handler), circuit,
            NullLogger<YandexMailClient>.Instance);

        await client.CallAsync("abook-contacts", new { q = "Иванов" });
        circuit.IsOpen.ShouldBeTrue();

        time.Advance(YandexMailApiCircuit.Cooldown + TimeSpan.FromSeconds(1));
        circuit.IsOpen.ShouldBeFalse("через час можно попробовать снова");

        await client.CallAsync("abook-contacts", new { q = "Петров" });
        ModelRequests(handler).ShouldBe(4, "после паузы — снова два запроса, затем снова тишина");
    }

    [Test]
    public async Task EmailSearch_WhenMailApiRejectsSession_ReturnsNullWithoutThrowing()
    {
        var handler = MailErrorHandler();
        var circuit = new YandexMailApiCircuit(NullLogger<YandexMailApiCircuit>.Instance);
        var session = CreateSession(handler);
        var client = new YandexMailClient(
            new StubHttpClientFactory(handler), session, circuit, NullLogger<YandexMailClient>.Instance);
        var service = new YandexEmailSearchService(
            client, session, circuit, NullLogger<YandexEmailSearchService>.Instance);

        var email = await service.SearchEmailByNameAsync("Столяров Тимофей");

        email.ShouldBeNull("нечего подсказать — но и падать незачем");
        ModelRequests(handler).ShouldBe(2, "повтор внутри одного поиска, а не два поиска по кругу");
        service.IsAvailable.ShouldBeFalse("на время паузы поиск по почте выключен");
    }

    [Test]
    public async Task EmailSearch_WhileCircuitOpen_DoesNotQueryMailAtAll()
    {
        var handler = MailErrorHandler();
        var circuit = new YandexMailApiCircuit(NullLogger<YandexMailApiCircuit>.Instance);
        var session = CreateSession(handler);
        var client = new YandexMailClient(
            new StubHttpClientFactory(handler), session, circuit, NullLogger<YandexMailClient>.Instance);
        var service = new YandexEmailSearchService(
            client, session, circuit, NullLogger<YandexEmailSearchService>.Instance);

        circuit.Open("тестовый отказ");
        var requestsBefore = handler.Requests.Count;

        var email = await service.SearchEmailByNameAsync("Столяров Тимофей");

        email.ShouldBeNull();
        handler.Requests.Count.ShouldBe(requestsBefore);
    }
}
