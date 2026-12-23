using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using CuMusicClub.Application.Services.Avatars;
using CuMusicClub.Application.Services.Images;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Avatars;

[TestFixture]
public class AvatarProxyServiceTests
{
    private static readonly ImageResizeOptions NoResize = new(null, null, ImageFit.Cover, null);

    /// <summary>t.me → 302 без CORS, CDN → картинка: этот путь и проходит прокси.</summary>
    [Test]
    public async Task Follows_redirect_chain_to_telegram_cdn()
    {
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3 };
        var calls = new List<Uri>();

        using var httpClient = new HttpClient(Stub((request) =>
        {
            calls.Add(request.RequestUri!);

            if (request.RequestUri!.Host == "t.me")
                return Redirect(HttpStatusCode.Found, "https://cdn4.telesco.pe/file/avatar.jpg");

            return Image(HttpStatusCode.OK, "image/jpeg", jpeg);
        }));

        var service = new AvatarProxyService(httpClient, Mock.Of<IImageResizeService>(),
            NullLogger<AvatarProxyService>.Instance);

        var avatar = await service.GetAsync("https://t.me/i/userpic/320/hash.svg", NoResize, ImageOutputFormat.Jpeg);

        avatar.ShouldNotBeNull();
        avatar!.Content.ShouldBe(jpeg);
        avatar.ContentType.ShouldBe("image/jpeg");
        avatar.SourceHashHex.ShouldBe(Convert.ToHexString(SHA256.HashData(jpeg)).ToLowerInvariant());
        calls.ShouldBe(
        [
            new Uri("https://t.me/i/userpic/320/hash.svg"),
            new Uri("https://cdn4.telesco.pe/file/avatar.jpg"),
        ]);
    }

    /// <summary>Негативный кейс: редирект на чужой домен не выполняется вовсе.</summary>
    [Test]
    public async Task Refuses_redirect_outside_allowlist()
    {
        var calls = new List<Uri>();

        using var httpClient = new HttpClient(Stub((request) =>
        {
            calls.Add(request.RequestUri!);
            return Redirect(HttpStatusCode.Found, "https://evil.example.com/steal");
        }));

        var service = new AvatarProxyService(httpClient, Mock.Of<IImageResizeService>(),
            NullLogger<AvatarProxyService>.Instance);

        var avatar = await service.GetAsync("https://t.me/i/userpic/320/hash.svg", NoResize, ImageOutputFormat.Jpeg);

        avatar.ShouldBeNull();
        calls.Count.ShouldBe(1);
        calls.ShouldNotContain(new Uri("https://evil.example.com/steal"));
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("https://example.com/avatar.jpg")]
    [TestCase("/data/abc")]
    public async Task Returns_null_for_empty_or_foreign_url(string url)
    {
        var calls = 0;
        using var httpClient = new HttpClient(Stub((_) =>
        {
            calls++;
            return Image(HttpStatusCode.OK, "image/jpeg", [1, 2, 3]);
        }));

        var service = new AvatarProxyService(httpClient, Mock.Of<IImageResizeService>(),
            NullLogger<AvatarProxyService>.Instance);

        (await service.GetAsync(url, NoResize, ImageOutputFormat.Jpeg)).ShouldBeNull();
        calls.ShouldBe(0);
    }

    [Test]
    public async Task Returns_null_for_404_and_for_non_image_content()
    {
        using var httpClient = new HttpClient(Stub((request) =>
            request.RequestUri!.Host == "t.me"
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : Image(HttpStatusCode.OK, "text/html", [1, 2, 3])));

        var service = new AvatarProxyService(httpClient, Mock.Of<IImageResizeService>(),
            NullLogger<AvatarProxyService>.Instance);

        // t.me отдал 404 — прокси отвечает «нет картинки»
        (await service.GetAsync("https://t.me/missing.svg", NoResize, ImageOutputFormat.Jpeg)).ShouldBeNull();
        // хост telegram.org отдал html под видом аватарки — тоже отказ
        (await service.GetAsync("https://telegram.org/x", NoResize, ImageOutputFormat.Jpeg)).ShouldBeNull();
    }

    [Test]
    public async Task Returns_null_when_body_is_larger_than_one_megabyte()
    {
        using var httpClient = new HttpClient(Stub((_) =>
            Image(HttpStatusCode.OK, "image/jpeg", new byte[1024 * 1024 + 1])));

        var service = new AvatarProxyService(httpClient, Mock.Of<IImageResizeService>(),
            NullLogger<AvatarProxyService>.Instance);

        (await service.GetAsync("https://cdn4.telesco.pe/big.jpg", NoResize, ImageOutputFormat.Jpeg)).ShouldBeNull();
    }

    [Test]
    public async Task Stops_after_too_many_redirects()
    {
        using var httpClient = new HttpClient(Stub((_) =>
            Redirect(HttpStatusCode.Redirect, "https://cdn4.telesco.pe/file/loop.jpg")));

        var service = new AvatarProxyService(httpClient, Mock.Of<IImageResizeService>(),
            NullLogger<AvatarProxyService>.Instance);

        (await service.GetAsync("https://cdn4.telesco.pe/file/loop.jpg", NoResize, ImageOutputFormat.Jpeg)).ShouldBeNull();
    }

    /// <summary>Запрошенный размер отдаёт ImageResizeService, байты источника не дублируются.</summary>
    [Test]
    public async Task Serves_requested_size_through_resize_service()
    {
        var source = new byte[] { 0xFF, 0xD8, 1, 2, 3, 4 };
        var resized = new byte[] { 82, 73, 70, 70 };

        using var httpClient = new HttpClient(Stub((_) =>
            Image(HttpStatusCode.OK, "image/jpeg", source)));

        var resize = new Mock<IImageResizeService>();
        resize
            .Setup(service => service.GetAsync(
                Convert.ToHexString(SHA256.HashData(source)).ToLowerInvariant(),
                It.IsAny<ImageResizeOptions>(),
                ImageOutputFormat.Webp,
                It.IsAny<Func<CancellationToken, Task<byte[]?>>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ImageResizeResult(resized, "image/webp"));

        var service = new AvatarProxyService(httpClient, resize.Object,
            NullLogger<AvatarProxyService>.Instance);

        ImageResizeOptions.TryParse("64", "64", "cover", null, out var options, out _).ShouldBeTrue();

        var avatar = await service.GetAsync("https://cdn4.telesco.pe/file/avatar.jpg", options, ImageOutputFormat.Webp);

        avatar.ShouldNotBeNull();
        avatar!.Content.ShouldBe(resized);
        avatar.ContentType.ShouldBe("image/webp");
    }

    private static HttpResponseMessage Redirect(HttpStatusCode status, string location)
    {
        var response = new HttpResponseMessage(status);
        response.Headers.Location = new Uri(location);
        return response;
    }

    private static HttpResponseMessage Image(HttpStatusCode status, string contentType, byte[] content)
    {
        var response = new HttpResponseMessage(status)
        {
            Content = new ByteArrayContent(content),
        };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return response;
    }

    private static HttpMessageHandler Stub(Func<HttpRequestMessage, HttpResponseMessage> respond) =>
        new StubHandler(respond);

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
