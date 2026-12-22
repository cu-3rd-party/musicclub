using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CuMusicClub.Application.Services.Auth;
using CuMusicClub.Application.Services.Recap;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace CuMusicClub.Infrastructure.IntegrationTests.Recap;

/// <summary>
/// Эндпоинты рекапа: авторизация, allowlist доступа (<c>Recap:AllowedUserNames</c>), алиас /api/recap,
/// проверка года и пустой участник.
/// </summary>
public class RecapEndpointTests : TestBase
{
    /// <summary>Логин из дефолтного allowlist'а (<c>RecapOptions.DefaultAllowedUserName</c>).</summary>
    private const string AllowedUserName = "igamamaev";

    /// <summary>Логин обычного участника: рекап ему закрыт.</summary>
    private const string RegularUserName = "newbie";

    private static async Task<HttpClient> AuthorizedClientAsync(string telegramId, string? userName = null)
    {
        using var scope = FunctionalTestSetup.ScopeFactory.CreateScope();
        var logins = scope.ServiceProvider.GetRequiredService<IExternalLoginService>();
        var user = await logins.LoginAsync(new ExternalIdentity("telegram", telegramId, "Новичок", userName));
        var code = logins.IssueLoginCode(user.Id);

        var client = FunctionalTestSetup.Factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/auth/external/exchange", new { code });
        var session = await response.Content.ReadFromJsonAsync<AuthSessionDto>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session!.AccessToken);
        return client;
    }

    [Test]
    public async Task Me_ForAllowedUser_ReturnsCalmEmptyState()
    {
        using var client = await AuthorizedClientAsync("recap-empty", AllowedUserName);

        var me = await client.GetFromJsonAsync<RecapMeDto>("/api/v1/recap/me?year=2026");

        me.ShouldNotBeNull();
        me.SongsTotal.ShouldBe(0);
        me.RolesTop.ShouldBeEmpty();
        me.CopilotsTop.ShouldBeEmpty();
        me.RankTopPercent.ShouldBeNull();
        me.FirstYear.ShouldBeNull();
    }

    [Test]
    public async Task Club_IsAvailableOnShortAliasPath()
    {
        using var client = await AuthorizedClientAsync("recap-club", AllowedUserName);

        var response = await client.GetAsync("/api/recap/club?year=2026");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var club = await response.Content.ReadFromJsonAsync<RecapClubDto>();
        club.ShouldNotBeNull();
        club.Year.ShouldBe(2026);
        club.Months.Count.ShouldBe(12);
    }

    [Test]
    public async Task Recap_ForRegularUser_ReturnsForbiddenWithoutBody()
    {
        using var client = await AuthorizedClientAsync("recap-outsider", RegularUserName);

        foreach (var path in new[] {"/api/v1/recap/me", "/api/v1/recap/club", "/api/recap/me", "/api/recap/club"})
        {
            var response = await client.GetAsync($"{path}?year=2026");

            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, path);
            (await response.Content.ReadAsStringAsync()).ShouldBeEmpty(path);
        }
    }

    [Test]
    public async Task Profile_TellsWhetherRecapIsAvailable()
    {
        using var allowed = await AuthorizedClientAsync("recap-profile-allowed", AllowedUserName);
        using var outsider = await AuthorizedClientAsync("recap-profile-outsider", RegularUserName);

        var allowedProfile = await allowed.GetFromJsonAsync<UserProfileDto>("/api/v1/auth/me");
        var outsiderProfile = await outsider.GetFromJsonAsync<UserProfileDto>("/api/v1/auth/me");

        allowedProfile!.RecapAllowed.ShouldBeTrue();
        outsiderProfile!.RecapAllowed.ShouldBeFalse();
    }

    [Test]
    public async Task Recap_WithEmptyAllowList_IsOpenToEveryone()
    {
        // Отдельное приложение со своей БД: у него другой конфиг (пустой allowlist) и Development-инициализатор
        // пересоздаёт только свою базу — основную БД тестового прогона он не трогает.
        var connectionString = new NpgsqlConnectionStringBuilder(FunctionalTestSetup.ConnectionString)
        {
            Database = "musicclub_test_recap_open",
        }.ConnectionString;

        await using var openFactory = new WebApiFactory(connectionString,
            new Dictionary<string, string?> {["Recap:AllowedUserNames"] = ""});

        using var scope = openFactory.Services.CreateScope();
        var logins = scope.ServiceProvider.GetRequiredService<IExternalLoginService>();
        var user = await logins.LoginAsync(new ExternalIdentity("telegram", "recap-open", "Новичок", RegularUserName));
        var code = logins.IssueLoginCode(user.Id);

        using var client = openFactory.CreateClient();
        var exchange = await client.PostAsJsonAsync("/api/v1/auth/external/exchange", new { code });
        var session = await exchange.Content.ReadFromJsonAsync<AuthSessionDto>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session!.AccessToken);

        var me = await client.GetAsync("/api/v1/recap/me?year=2026");
        var club = await client.GetAsync("/api/v1/recap/club?year=2026");

        me.StatusCode.ShouldBe(HttpStatusCode.OK);
        club.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task Year_OutOfRange_ExplainsFormat()
    {
        using var client = await AuthorizedClientAsync("recap-year", AllowedUserName);

        var shortYear = await client.GetAsync("/api/v1/recap/me?year=26");
        shortYear.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var shortProblem = await shortYear.Content.ReadAsStringAsync();
        shortProblem.ShouldContain("четырьмя цифрами");

        var future = await client.GetAsync("/api/v1/recap/club?year=2100");
        future.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var notANumber = await client.GetAsync("/api/v1/recap/me?year=abc");
        notANumber.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
