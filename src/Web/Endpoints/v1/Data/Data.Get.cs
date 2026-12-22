using CuMusicClub.Application.Services.Images;
using CuMusicClub.Domain.Abstractions;

namespace CuMusicClub.Web.Endpoints.v1.Data;

public static partial class Data
{
    /// <summary>
    /// URL параметризован размером/кропом/форматом и адресуется хешем содержимого — можно кэшировать навсегда.
    /// </summary>
    private const string ImmutableCacheControl = "public, max-age=31536000, immutable";

    private static async Task<IResult> Get(IDataEntryRepository dataEntries,
        IImageResizeService imageResizeService,
        HttpContext httpContext,
        Guid dataId,
        CancellationToken cancellationToken)
    {
        var query = httpContext.Request.Query;

        // ?w=240&h=240&fit=cover&format=webp — мусор в параметрах это 400, а не 500
        if (!ImageResizeOptions.TryParse(query["w"], query["h"], query["fit"], query["format"],
                out var options, out var error))
            return ApiProblems.BadRequest(error!);

        if (!options.IsResizeRequested)
        {
            var entry = await dataEntries.FindByIdAsync(dataId, cancellationToken);

            if (entry == null) return TypedResults.NotFound();

            return TypedResults.File(entry.Content, entry.ContentType, enableRangeProcessing: true);
        }

        // Метаданные без байтов: на попадании в кэш само содержимое из базы не нужно
        var metadata = await dataEntries.FindMetadataByIdAsync(dataId, cancellationToken);

        if (metadata == null) return TypedResults.NotFound();

        if (!IsResizableImage(metadata.ContentType))
            return await ServeOriginalAsync(dataEntries, dataId, cancellationToken);

        var format = options.Format ?? ImageResizeOptions.NegotiateFormat(httpContext.Request.Headers.Accept.ToString());
        var hashHex = Convert.ToHexString(metadata.Hash).ToLowerInvariant();
        var etag = options.BuildETag(hashHex, format);

        var response = httpContext.Response;
        response.Headers.ETag = etag;
        response.Headers.CacheControl = ImmutableCacheControl;
        response.Headers.Vary = "Accept";

        if (IsNotModified(httpContext.Request.Headers.IfNoneMatch.ToString(), etag))
            return TypedResults.StatusCode(StatusCodes.Status304NotModified);

        var resized = await imageResizeService.GetAsync(hashHex,
            options,
            format,
            async ct => (await dataEntries.FindByIdAsync(dataId, ct))?.Content,
            cancellationToken);

        // Не картинка по факту (битый файл) — отдаём оригинал, как до появления превью
        if (resized == null) return await ServeOriginalAsync(dataEntries, dataId, cancellationToken);

        return TypedResults.Bytes(resized.Content, resized.ContentType);
    }

    private static async Task<IResult> ServeOriginalAsync(IDataEntryRepository dataEntries, Guid dataId,
        CancellationToken cancellationToken)
    {
        var entry = await dataEntries.FindByIdAsync(dataId, cancellationToken);

        return entry == null
            ? TypedResults.NotFound()
            : TypedResults.File(entry.Content, entry.ContentType, enableRangeProcessing: true);
    }

    private static bool IsResizableImage(string? contentType) =>
        contentType != null &&
        contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase) &&
        // SVG растеризатор не трогает — такой файл отдаётся как есть
        !contentType.Contains("svg", StringComparison.OrdinalIgnoreCase);

    private static bool IsNotModified(string? ifNoneMatch, string etag)
    {
        if (string.IsNullOrWhiteSpace(ifNoneMatch)) return false;
        if (ifNoneMatch.Trim() == "*") return true;

        foreach (var candidate in ifNoneMatch.Split(','))
        {
            var value = candidate.Trim();

            // Слабые валидаторы сравниваем по значению: превью детерминированно, кодировка одна и та же
            if (value.StartsWith("W/", StringComparison.OrdinalIgnoreCase)) value = value[2..];

            if (string.Equals(value, etag, StringComparison.Ordinal)) return true;
        }

        return false;
    }
}
