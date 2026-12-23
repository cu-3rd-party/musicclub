using System.Net;
using System.Text;

namespace CuMusicClub.Application.UnitTests.Yandex;

/// <summary>HttpClientFactory с подменённым обработчиком: тесты не ходят в интернет.</summary>
internal sealed class StubHttpClientFactory(HttpMessageHandler handler) : IHttpClientFactory
{
    public HttpClient CreateClient(string name)
    {
        return new HttpClient(handler, false);
    }
}

/// <summary>Что тест увидел в запросе (сам <see cref="HttpRequestMessage" /> к моменту проверки уже освобождён).</summary>
internal sealed record RecordedRequest(string Method, Uri Uri, string? Cookie);

/// <summary>Отвечает по сценарию теста и запоминает запросы.</summary>
internal sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder)
    : HttpMessageHandler
{
    public List<RecordedRequest> Requests { get; } = [];

    public IReadOnlyList<string> RequestedUrls
    {
        get { return Requests.Select(r => r.Uri.ToString()).ToArray(); }
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Add(new RecordedRequest(
            request.Method.Method,
            request.RequestUri!,
            request.Headers.TryGetValues("Cookie", out var values) ? string.Join("; ", values) : null));

        return Task.FromResult(responder(request));
    }
}

/// <summary>Короткие конструкторы ответов Яндекса для сценариев тестов.</summary>
internal static class YandexHttpResponse
{
    public const string CalendarPageWithCKey = "<html><script>window.__DATA={\"ckey\":\"ck-123\"}</script></html>";
    public const string PassportLoginPage = "<html><form action=\"/auth\"><input name=\"login\"></form></html>";

    public static HttpResponseMessage Html(string html, HttpStatusCode status = HttpStatusCode.OK)
    {
        return WithCookies(new HttpResponseMessage(status)
        {
            Content = new StringContent(html, Encoding.UTF8, "text/html")
        });
    }

    public static HttpResponseMessage Redirect(string location, params string[] setCookies)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Found);
        response.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
        return WithCookies(response, setCookies);
    }

    public static HttpResponseMessage WithCookies(this HttpResponseMessage response, params string[] setCookies)
    {
        foreach (var cookie in setCookies)
            response.Headers.TryAddWithoutValidation("Set-Cookie", cookie);

        return response;
    }
}
