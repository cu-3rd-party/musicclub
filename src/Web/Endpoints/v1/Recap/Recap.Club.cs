using CuMusicClub.Application.Services.Recap;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CuMusicClub.Web.Endpoints.v1.Recap;

public static partial class Recap
{
    [EndpointSummary("Get the club year recap")]
    private static async Task<Results<Ok<RecapClubDto>, ProblemHttpResult>> GetClub(
        IRecapService service,
        int? year,
        CancellationToken cancellationToken)
    {
        if (!TryResolveYear(year, out var resolved, out var problem)) return problem!;

        return TypedResults.Ok(await service.GetClubAsync(resolved, cancellationToken));
    }
}
