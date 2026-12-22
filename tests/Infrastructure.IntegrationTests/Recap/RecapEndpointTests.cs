using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using CuMusicClub.Application.Services.Auth;
using CuMusicClub.Application.Services.Recap;
using Microsoft.Extensions.DependencyInjection;

namespace CuMusicClub.Infrastructure.IntegrationTests.Recap;

/// <summary>Эндпоинты рекапа: авторизация, алиас /api/recap, проверка года и пустой участник.</summary>
public class RecapEndpointTests : TestBase
{
    private static async Task<HttpClient> AuthorizedClientAsync(string telegramId)
    {
        using var scope = FunctionalTestSetup.ScopeFactory.CreateScope();
        var logins = scope.ServiceProvider.GetRequiredService<IExternalLoginService>();
        var user = await logins.LoginAsync(new ExternalIdentity("telegram", telegramId, "Новичок", "newbie"));
        var code = logins.IssueLoginCode(user.Id);

        var client = FunctionalTestSetup.Factory.CreateClient();
        var response = await client.PostAsJsonAsync("/api/v1/auth/external/exchange", new { code });
        var session = await response.Content.ReadFromJsonAsync<AuthSessionDto>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session!.AccessToken);
        return client;
    }

    [Test]
    public async Task Me_ForUserWithoutSongs_ReturnsCalmEmptyState()
    {
        using var client = await AuthorizedClientAsync("recap-empty");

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
        using var client = await AuthorizedClientAsync("recap-club");

        var response = await client.GetAsync("/api/recap/club?year=2026");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var club = await response.Content.ReadFromJsonAsync<RecapClubDto>();
        club.ShouldNotBeNull();
        club.Year.ShouldBe(2026);
        club.Months.Count.ShouldBe(12);
    }

    [Test]
    public async Task Year_OutOfRange_ExplainsFormat()
    {
        using var client = await AuthorizedClientAsync("recap-year");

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
