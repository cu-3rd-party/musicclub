using System.Security.Claims;
using CuMusicClub.Application.Common.Auth;
using CuMusicClub.Application.Services.Recap;
using CuMusicClub.Domain.Abstractions;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CuMusicClub.Web.Endpoints.v1.Recap;

public static partial class Recap
{
    [EndpointSummary("Get your personal year recap")]
    private static async Task<Results<Ok<RecapMeDto>, ProblemHttpResult>> GetMe(
        IRecapService service,
        IApplicationUserRepository users,
        ClaimsPrincipal claimsPrincipal,
        int? year,
        CancellationToken cancellationToken)
    {
        if (!TryResolveYear(year, out var resolved, out var problem)) return problem!;

        var user = await users.FindByIdAsync(claimsPrincipal.GetUserId()) ??
                   throw new UnauthorizedAccessException();

        return TypedResults.Ok(await service.GetMeAsync(user, resolved, cancellationToken));
    }
}
