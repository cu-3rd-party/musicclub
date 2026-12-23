using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace CuMusicClub.Infrastructure.Yandex;

/// <summary>
///     Транспорт к внутреннему API веб-интерфейса Яндекс.Почты: POST /web-api/models/liza1?_m={name}.
///     Как search_email_by_name() в musicscheduler/yandex_api.py — ckey и uid передаются в теле запроса.
/// </summary>
public interface IYandexMailClient
{
    /// <summary>
    ///     Вызывает модель и возвращает её <c>data</c>. При ошибке делает ровно один повтор, затем закрывает
    ///     почтовый API предохранителем на час и возвращает пустой <see cref="JsonElement" /> (не бросает).
    /// </summary>
    Task<JsonElement> CallAsync(string model, object parameters, CancellationToken ct = default);
}

public sealed class YandexMailClient(
    IHttpClientFactory httpClientFactory,
    IYandexWebSession session,
    YandexMailApiCircuit circuit,
    ILogger<YandexMailClient> logger) : IYandexMailClient
{
    private const string ModelsUrl = "https://mail.yandex.ru/web-api/models/liza1?_m=";

    /// <summary>Первая попытка + один повтор после перечитывания cookies. Дальше — предохранитель.</summary>
    private const int MaxAttempts = 2;

    public async Task<JsonElement> CallAsync(string model, object parameters, CancellationToken ct = default)
    {
        if (circuit.IsOpen)
            return default;

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
            try
            {
                var state = await session.GetStateAsync(ct);
                var ckey = await session.GetMailCKeyAsync(ct);
                return await SendAsync(state, ckey, model, parameters, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (attempt < MaxAttempts)
                {
                    // Один повтор: возможно, ckey или cookies устарели. Больше не повторяем —
                    // иначе на каждого пользователя получается цикл, который ничего не лечит
                    logger.LogDebug("📮 Почтовый web-API: {Message}. Один повтор после перечитывания cookies",
                        ex.Message);
                    session.Invalidate();
                    continue;
                }

                circuit.Open(ex.Message);
                return default;
            }

        return default;
    }

    private async Task<JsonElement> SendAsync(YandexWebAuthState state, string ckey, string model,
        object parameters, CancellationToken ct)
    {
        var client = httpClientFactory.CreateClient(YandexWebSession.HttpClientName);

        using var request = new HttpRequestMessage(HttpMethod.Post, ModelsUrl + model);
        request.Content = JsonContent.Create(new Dictionary<string, object>
        {
            ["models"] = new[]
            {
                new { name = model, @params = parameters, meta = new { requestAttempt = 1 } }
            },
            ["_ckey"] = ckey,
            ["_uid"] = state.Uid
        });
        request.Headers.TryAddWithoutValidation("Cookie", state.CookieHeader);

        using var response = await client.SendAsync(request, ct);

        if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            || (int)response.StatusCode is >= 300 and < 400)
            throw new YandexWebAuthException($"HTTP {(int)response.StatusCode}");

        var body = await response.Content.ReadAsStringAsync(ct);
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(body);
        }
        catch (JsonException)
        {
            // Вместо JSON пришла HTML-страница (капча/логин) — сессия невалидна
            throw new YandexWebAuthException($"Ответ не JSON (HTTP {(int)response.StatusCode})");
        }

        using var _ = doc;
        var root = doc.RootElement;

        if (!root.TryGetProperty("models", out var models) || models.GetArrayLength() == 0)
            throw new YandexWebAuthException("В ответе нет models");

        var result = models[0];
        var status = result.TryGetProperty("status", out var s) ? s.GetString() : null;
        if (status == "error")
        {
            var error = result.TryGetProperty("error", out var e) ? e.GetRawText() : "unknown";
            throw new YandexMayaException(model, error);
        }

        return result.TryGetProperty("data", out var data) ? data.Clone() : default;
    }
}
