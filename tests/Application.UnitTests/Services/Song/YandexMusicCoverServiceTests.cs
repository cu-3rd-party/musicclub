using System.Text.Json;
using CuMusicClub.Application.Services.Song;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Services.Song;

[TestFixture]
[TestOf(typeof(YandexMusicCoverService))]
public class YandexMusicCoverServiceTests
{
    [TestFixture]
    public class BuildEndpointTests
    {
        [TestCase("https://music.yandex.ru/album/29678799/track/81581652",
            "https://api.music.yandex.net/tracks/81581652")]
        [TestCase("https://music.yandex.com/album/19477294/track/95511375?utm_medium=copy_link",
            "https://api.music.yandex.net/tracks/95511375")]
        [TestCase("https://music.yandex.ru/track/81581652", "https://api.music.yandex.net/tracks/81581652")]
        [TestCase("https://music.yandex.kz/tracks/81581652", "https://api.music.yandex.net/tracks/81581652")]
        [TestCase("https://music.yandex.ru/album/29678799", "https://api.music.yandex.net/albums/29678799")]
        [TestCase("https://music.yandex.by/albums/1/", "https://api.music.yandex.net/albums/1")]
        public void YandexLink_BuildsApiEndpoint(string link, string expected)
        {
            YandexMusicCoverService.BuildEndpoint(link).ShouldBe(expected);
        }

        [TestCase("https://www.youtube.com/watch?v=abc", Description = "чужая площадка")]
        [TestCase("https://soundcloud.com/artist/track")]
        [TestCase("https://music.yandex.ru/artist/1234")]
        [TestCase("")]
        [TestCase(null)]
        [TestCase("not a url")]
        public void NotYandexLink_ReturnsNull(string? link)
        {
            YandexMusicCoverService.BuildEndpoint(link).ShouldBeNull();
        }
    }

    [TestFixture]
    public class ExtractCoverUriTests
    {
        [Test]
        public void TrackResponse_ArrayResult()
        {
            using var json = JsonDocument.Parse("""
                {"result": [{"id": "81581652", "coverUri": "avatars.yandex.net/get-music-content/1/a/%%"}]}
                """);

            YandexMusicCoverService.ExtractCoverUri(json.RootElement)
                .ShouldBe("https://avatars.yandex.net/get-music-content/1/a/1000x1000");
        }

        [Test]
        public void AlbumResponse_ObjectResult()
        {
            using var json = JsonDocument.Parse("""
                {"result": {"id": 4050961, "coverUri": "avatars.yandex.net/get-music-content/97284/200b5e62.a.4050961-1/%%"}}
                """);

            YandexMusicCoverService.ExtractCoverUri(json.RootElement)
                .ShouldBe("https://avatars.yandex.net/get-music-content/97284/200b5e62.a.4050961-1/1000x1000");
        }

        [Test]
        public void WithoutCoverUri_UsesOgImage()
        {
            using var json = JsonDocument.Parse("""
                {"result": [{"id": "1", "coverUri": null, "ogImage": "//avatars.yandex.net/get-music-content/1/b/%%"}]}
                """);

            YandexMusicCoverService.ExtractCoverUri(json.RootElement)
                .ShouldBe("https://avatars.yandex.net/get-music-content/1/b/1000x1000");
        }

        [TestCase("""{"result": []}""", Description = "трек не найден")]
        [TestCase("""{"result": null}""")]
        [TestCase("""{"error": {"name": "Unavailable For Legal Reasons"}}""")]
        [TestCase("""{"result": {"coverUri": null}}""")]
        public void NothingToTake_ReturnsNull(string body)
        {
            using var json = JsonDocument.Parse(body);

            YandexMusicCoverService.ExtractCoverUri(json.RootElement).ShouldBeNull();
        }
    }

    [TestFixture]
    public class BuildCoverUrlTests
    {
        [Test]
        public void CoverUriWithoutScheme_Gets1000x1000()
        {
            YandexMusicCoverService
                .BuildCoverUrl("avatars.yandex.net/get-music-content/10641165/788bd384.a.29678799-1/%%")
                .ShouldBe("https://avatars.yandex.net/get-music-content/10641165/788bd384.a.29678799-1/1000x1000");
        }

        [Test]
        public void CoverUriWithDoubleSlash_GetsHttps()
        {
            YandexMusicCoverService.BuildCoverUrl("//avatars.yandex.net/get-music-content/1/a/%%")
                .ShouldBe("https://avatars.yandex.net/get-music-content/1/a/1000x1000");
        }

        [Test]
        public void CoverUriWithScheme_IsKept()
        {
            YandexMusicCoverService.BuildCoverUrl("https://avatars.yandex.net/get-music-content/1/a/%%")
                .ShouldBe("https://avatars.yandex.net/get-music-content/1/a/1000x1000");
        }

        [TestCase("")]
        [TestCase("   ")]
        [TestCase(null)]
        public void EmptyCoverUri_ReturnsNull(string? coverUri)
        {
            YandexMusicCoverService.BuildCoverUrl(coverUri).ShouldBeNull();
        }
    }
}
