using System.Security.Claims;
using CuMusicClub.Application.Common.Auth;
using CuMusicClub.Application.Common.Options;
using CuMusicClub.Application.Services.Recap;
using CuMusicClub.Domain.Abstractions;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace CuMusicClub.Web.Endpoints.v1.Recap;

public static partial class Recap
{
    [EndpointSummary("Get your personal year recap")]
    private static async Task<Results<Ok<RecapMeDto>, StatusCodeHttpResult, ProblemHttpResult>> GetMe(
        IRecapService service,
        IApplicationUserRepository users,
        IOptions<RecapOptions> recapOptions,
        ClaimsPrincipal claimsPrincipal,
        int? year,
        CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(claimsPrincipal.GetUserId()) ??
                   throw new UnauthorizedAccessException();

        // Рекап пока обкатывается: пускаем только логины из Recap:AllowedUserNames (403 без тела).
        if (!recapOptions.Value.IsAllowed(user.UserName))
            return TypedResults.StatusCode(StatusCodes.Status403Forbidden);

        if (!TryResolveYear(year, out var resolved, out var problem)) return problem!;

        return TypedResults.Ok(await service.GetMeAsync(user, resolved, cancellationToken));
    }
}
