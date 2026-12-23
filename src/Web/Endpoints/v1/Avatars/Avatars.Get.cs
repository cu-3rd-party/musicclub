using CuMusicClub.Application.Services.Avatars;
using CuMusicClub.Application.Services.Images;
using CuMusicClub.Domain.Abstractions;
using CuMusicClub.Web.Infrastructure;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CuMusicClub.Web.Endpoints.v1.Avatars;

public static partial class Avatars
{
    /// <summary>
    /// Аватарка участника по id. Сам URL берём из <c>app_user."AvatarUrl"</c> — параметра
    /// с адресом нет, поэтому эндпоинт не может сходить на произвольный сервер.
    ///
    /// <para>Нужен потому, что t.me отдаёт 302 без Access-Control-Allow-Origin: браузер в
    /// CORS-режиме не доходит до CDN и показывает битую картинку. Здесь редирект проходит
    /// сервер, а клиент получает обычный same-origin ответ.</para>
    /// </summary>
    [EndpointSummary("Get a member avatar by user id")]
    private static async Task<IResult> Get(IApplicationUserRepository users,
        IAvatarProxyService avatarProxyService,
        HttpContext httpContext,
        Guid userId,
        CancellationToken cancellationToken)
    {
        var query = httpContext.Request.Query;

        // ?w=64&h=64&fit=cover — мусор в параметрах это 400, а не 500
        if (!ImageResizeOptions.TryParse(query["w"], query["h"], query["fit"], query["format"],
                out var options, out var error))
            return ApiProblems.BadRequest(error!);

        var user = await users.FindByIdAsync(userId, cancellationToken);

        // Пустой AvatarUrl — сразу 404: сеть не дёргаем и лог не засоряем
        if (user is null || string.IsNullOrWhiteSpace(user.AvatarUrl)) return TypedResults.NotFound();

        var format = options.Format ?? ImageResizeOptions.NegotiateFormat(httpContext.Request.Headers.Accept.ToString());

        var avatar = await avatarProxyService.GetAsync(user.AvatarUrl, options, format, cancellationToken);

        if (avatar is null) return TypedResults.NotFound();

        var etag = options.BuildETag(avatar.SourceHashHex, format);

        // Аватарку человек может сменить, поэтому immutable на сутки, а не на год: дальше
        // браузер перезапросит, а ETag по хешу содержимого даст 304, если та же картинка.
        CachedImageResponse.Apply(httpContext.Response, etag, maxAgeSeconds: 86_400);

        if (CachedImageResponse.IsNotModified(httpContext.Request.Headers.IfNoneMatch.ToString(), etag))
            return TypedResults.StatusCode(StatusCodes.Status304NotModified);

        return TypedResults.Bytes(avatar.Content, avatar.ContentType);
    }
}
