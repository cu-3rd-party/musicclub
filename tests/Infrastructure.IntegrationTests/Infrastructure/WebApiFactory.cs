using CuMusicClub.Infrastructure.IntegrationTests.Bot;
using CuMusicClub.Web.Bot;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Telegram.Bot;

namespace CuMusicClub.Infrastructure.IntegrationTests.Infrastructure;

public class WebApiFactory : WebApplicationFactory<Program>
{
    public const long TestChatId = -100111;
    public const string TestBotUsername = "musicclub_test_bot";

    /// <summary>OAuth 2.0-провайдер без discovery: челлендж собирается без сети.</summary>
    public const string TestOidcProvider = "testidp";
    public const string TestOidcAuthorizationEndpoint = "https://idp.example.com/authorize";

    public const string TestWebhookSecret = "test-webhook-secret";

    private readonly string _connectionString;
    private readonly IReadOnlyDictionary<string, string?> _settings;

    public WebApiFactory(string connectionString, IReadOnlyDictionary<string, string?>? settings = null)
    {
        _connectionString = connectionString;
        _settings = settings ?? new Dictionary<string, string?>();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:CuMusicClubDb", _connectionString);
        builder.UseSetting("Telegram:ChatId", TestChatId.ToString());
        builder.UseSetting("Telegram:BotUsername", TestBotUsername);
        builder.UseSetting("Metrics:Port", "0");
        // Вебхук включён; TelegramBotHostedService в тестах не запускается (см. ниже) — апдейты остаются в очереди
        builder.UseSetting("Telegram:WebhookUrl", "https://musicclub.example.com/api/telegram/webhook");
        builder.UseSetting("Telegram:WebhookSecret", TestWebhookSecret);
        builder.UseSetting("Security:Secret", "integration-tests-secret-that-is-long-enough-for-hs256");

        foreach (var (key, value) in _settings) builder.UseSetting(key, value);

        var oidc = $"Auth:Oidc:{TestOidcProvider}:";
        builder.UseSetting(oidc + "DisplayName", "Test IdP");
        builder.UseSetting(oidc + "Protocol", "oauth2");
        builder.UseSetting(oidc + "AuthorizationEndpoint", TestOidcAuthorizationEndpoint);
        builder.UseSetting(oidc + "TokenEndpoint", "https://idp.example.com/token");
        builder.UseSetting(oidc + "UserInfoEndpoint", "https://idp.example.com/userinfo");
        builder.UseSetting(oidc + "ClientId", "test-client");
        builder.UseSetting(oidc + "ClientSecret", "test-secret");
        builder.UseSetting(oidc + "ClaimKeys:sub", "id");

        // Без Telegram__BotToken настоящий TelegramBotClient не создаётся — подменяем фейком
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ITelegramBotClient>();
            services.AddSingleton<ITelegramBotClient, FakeTelegramBotClient>();

            // В CI токен тестового бота приходит из user secrets: с ним сервис стартовал бы,
            // звал SetWebhook на тестовом боте и забирал апдейты из очереди раньше тестов
            foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService)
                                                  && d.ImplementationType == typeof(TelegramBotHostedService)).ToList())
                services.Remove(d);
        });
    }
}
