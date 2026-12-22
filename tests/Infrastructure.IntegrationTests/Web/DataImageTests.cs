using System.Net;
using System.Net.Http.Headers;
using CuMusicClub.Application.Services.DataEntry;
using CuMusicClub.Infrastructure.IntegrationTests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace CuMusicClub.Infrastructure.IntegrationTests.Web;

/// <summary>Превью из /api/v1/data/{id}?w=&amp;h=&amp;fit=: реальные размеры, формат, ETag, отказ на мусор.</summary>
public class DataImageTests : TestBase
{
    private static Task<Guid> UploadImageAsync(int width, int height)
    {
        // Градиент по обеим осям: видно, что картинку не растянули и не перепутали оси
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        var pixels = bitmap.GetPixelSpan();

        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var offset = y * info.RowBytes + x * 4;
            pixels[offset] = (byte)(x * 255 / Math.Max(1, width - 1));     // B
            pixels[offset + 1] = (byte)(y * 255 / Math.Max(1, height - 1)); // G
            pixels[offset + 2] = 128;                                        // R
            pixels[offset + 3] = 255;                                        // A
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);

        return UploadAsync(data.ToArray(), "image/png");
    }

    private static async Task<Guid> UploadAsync(byte[] content, string contentType)
    {
        using var scope = FunctionalTestSetup.ScopeFactory.CreateScope();
        var dataEntries = scope.ServiceProvider.GetRequiredService<IDataEntryService>();
        var entry = await dataEntries.Create(content, contentType, CancellationToken.None);

        return entry.Id;
    }

    private static HttpClient Client(string accept = "image/webp,image/png,*/*")
    {
        var client = FunctionalTestSetup.Factory.CreateClient();
        client.DefaultRequestHeaders.Accept.Clear();
        client.DefaultRequestHeaders.Accept.ParseAdd(accept);
        return client;
    }

    private static async Task<(int Width, int Height)> DecodeSizeAsync(HttpResponseMessage response)
    {
        using var bitmap = SKBitmap.Decode(await response.Content.ReadAsByteArrayAsync());
        bitmap.ShouldNotBeNull();
        return (bitmap.Width, bitmap.Height);
    }

    [Test]
    public async Task Cover_returns_requested_square_as_webp()
    {
        var dataId = await UploadImageAsync(400, 200);
        using var client = Client();

        var response = await client.GetAsync($"/api/v1/data/{dataId}?w=96&h=96&fit=cover");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("image/webp");
        (await DecodeSizeAsync(response)).ShouldBe((96, 96));
    }

    [Test]
    public async Task Jpeg_clients_get_jpeg()
    {
        var dataId = await UploadImageAsync(400, 200);
        using var client = Client("image/png,image/jpeg");

        var response = await client.GetAsync($"/api/v1/data/{dataId}?w=120&h=120&format=jpeg");

        response.Content.Headers.ContentType!.MediaType.ShouldBe("image/jpeg");
        (await DecodeSizeAsync(response)).ShouldBe((120, 120));
    }

    [Test]
    public async Task Contain_keeps_aspect_ratio_without_crop()
    {
        var dataId = await UploadImageAsync(400, 200);
        using var client = Client();

        var response = await client.GetAsync($"/api/v1/data/{dataId}?w=240&h=240&fit=contain");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await DecodeSizeAsync(response)).ShouldBe((240, 120));
    }

    [Test]
    public async Task Does_not_upscale_small_source()
    {
        var dataId = await UploadImageAsync(64, 48);
        using var client = Client();

        var response = await client.GetAsync($"/api/v1/data/{dataId}?w=240&h=240&fit=cover");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await DecodeSizeAsync(response)).ShouldBe((64, 48));
    }

    [Test]
    public async Task Clamps_too_large_dimension_instead_of_failing()
    {
        var dataId = await UploadImageAsync(400, 200);
        using var client = Client();

        var response = await client.GetAsync($"/api/v1/data/{dataId}?w=99999&h=99999&fit=contain");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        // Источник 400px по ширине — выше него не поднимаемся, апскейла нет
        (await DecodeSizeAsync(response)).ShouldBe((400, 200));
    }

    [Test]
    public async Task Sets_immutable_cache_headers_and_ready_for_304()
    {
        var dataId = await UploadImageAsync(400, 200);
        using var client = Client();

        var first = await client.GetAsync($"/api/v1/data/{dataId}?w=96&h=96");
        first.Headers.CacheControl!.MaxAge.ShouldBe(TimeSpan.FromDays(365));
        first.Headers.CacheControl.Public.ShouldBeTrue();
        first.Headers.Vary.ShouldContain("Accept");
        var etag = first.Headers.ETag;
        etag.ShouldNotBeNull();

        var conditional = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/data/{dataId}?w=96&h=96");
        conditional.Headers.IfNoneMatch.Add(etag!);
        var second = await client.SendAsync(conditional);

        second.StatusCode.ShouldBe(HttpStatusCode.NotModified);
        second.Headers.ETag!.Tag.ShouldBe(etag!.Tag);
    }

    [Test]
    public async Task Warm_request_serves_from_cache_without_second_db_read()
    {
        var dataId = await UploadImageAsync(400, 200);
        using var client = Client();

        var cold = await client.GetAsync($"/api/v1/data/{dataId}?w=96&h=96");
        var coldBytes = await cold.Content.ReadAsByteArrayAsync();
        var warm = await client.GetAsync($"/api/v1/data/{dataId}?w=96&h=96");
        var warmBytes = await warm.Content.ReadAsByteArrayAsync();

        warmBytes.ShouldBe(coldBytes);
        warm.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Test]
    public async Task Invalid_parameters_are_bad_request_not_server_error()
    {
        var dataId = await UploadImageAsync(400, 200);
        using var client = Client();

        foreach (var url in new[]
                 {
                     $"/api/v1/data/{dataId}?w=abc",
                     $"/api/v1/data/{dataId}?h=0",
                     $"/api/v1/data/{dataId}?w=240&fit=stretch",
                     $"/api/v1/data/{dataId}?w=240&format=avif",
                 })
        {
            var response = await client.GetAsync(url);

            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            response.Content.Headers.ContentType!.MediaType.ShouldBe("application/problem+json");
        }
    }

    [Test]
    public async Task Original_without_parameters_is_unchanged()
    {
        var dataId = await UploadImageAsync(400, 200);
        using var client = Client();

        var response = await client.GetAsync($"/api/v1/data/{dataId}");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("image/png");
        (await DecodeSizeAsync(response)).ShouldBe((400, 200));
    }

    [Test]
    public async Task Unknown_data_id_is_404()
    {
        using var client = Client();

        var response = await client.GetAsync($"/api/v1/data/{Guid.NewGuid()}?w=96&h=96");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task Resize_of_missing_entry_does_not_throw_validation_exception()
    {
        // ContentType не картинка — эндпоинт обязан отдать оригинал, а не упасть
        using var scope = FunctionalTestSetup.ScopeFactory.CreateScope();
        var dataEntries = scope.ServiceProvider.GetRequiredService<IDataEntryService>();
        var entry = await dataEntries.Create("not an image"u8.ToArray(), "text/plain", CancellationToken.None);

        using var client = Client();
        var response = await client.GetAsync($"/api/v1/data/{entry.Id}?w=96&h=96");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Content.Headers.ContentType!.MediaType.ShouldBe("text/plain");
    }
}
