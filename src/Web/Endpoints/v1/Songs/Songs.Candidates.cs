using System.Security.Claims;
using CuMusicClub.Application.Common.Auth;
using CuMusicClub.Application.Services.Song;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CuMusicClub.Web.Endpoints.v1.Songs;

public static partial class Songs
{
    /// <summary>
    /// Кандидаты для роли песни. Режимы:
    /// <c>assign</c> (по умолчанию) — кого можно назначить на роль (первым — сам пользователь,
    /// дальше люди с совпадающими ролями), <c>remove</c> — кого можно снять с ролей в песне.
    /// Учитываются права и приватность. Отдаётся страницами: <c>page</c> (с 1), <c>pageSize</c> (по умолчанию 20, максимум 50),
    /// <c>query</c> — поиск по имени.
    /// </summary>
    [EndpointSummary("Get assignable/removable users for a song role")]
    private static async Task<Ok<RoleCandidatesDto>> GetCandidates(ISongService service,
        ClaimsPrincipal claimsPrincipal,
        Guid songId,
        Guid roleId,
        string? query,
        string? mode,
        int? page,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        var result = await service.GetRoleCandidatesAsync(songId,
            roleId,
            query,
            mode,
            page ?? 1,
            pageSize ?? 0,
            claimsPrincipal,
            cancellationToken);

        return TypedResults.Ok(result);
    }
}
