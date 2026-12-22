using System.Text.Json;
using CuMusicClub.Application.Services.Song;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Services.Song;

[TestFixture]
[TestOf(typeof(UpdateSongRequest))]
public class UpdateSongRequestJsonTests
{
    // Минимальные API читают тело в camelCase (JsonSerializerDefaults.Web)
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private const string BodyWithoutFlag = """
        {
          "title": "Song",
          "artist": "Artist",
          "description": null,
          "url": "https://youtube.com/watch?v=abc",
          "thumbnailDataEntryId": null,
          "featured": false,
          "availableRoles": ["Vocal"]
        }
        """;

    private const string BodyWithFlag = """
        {
          "title": "Song",
          "artist": "Artist",
          "description": null,
          "url": "https://youtube.com/watch?v=abc",
          "thumbnailDataEntryId": null,
          "removeThumbnail": true,
          "featured": false,
          "availableRoles": ["Vocal"]
        }
        """;

    [Test]
    public void WithoutFlag_RemoveThumbnailIsFalse()
    {
        var request = JsonSerializer.Deserialize<UpdateSongRequest>(BodyWithoutFlag, Options);

        request.ShouldNotBeNull();
        request.RemoveThumbnail.ShouldBeFalse();
    }

    [Test]
    public void WithFlag_RemoveThumbnailIsTrue()
    {
        var request = JsonSerializer.Deserialize<UpdateSongRequest>(BodyWithFlag, Options);

        request.ShouldNotBeNull();
        request.RemoveThumbnail.ShouldBeTrue();
    }

    [Test]
    public void WithThumbnailId_KeepsId()
    {
        var body = """
            {
              "title": "Song",
              "artist": "Artist",
              "description": null,
              "url": "https://youtube.com/watch?v=abc",
              "thumbnailDataEntryId": "9f1c0a1f-2c6b-4c0f-8d3e-1a2b3c4d5e6f",
              "featured": false,
              "availableRoles": null
            }
            """;
        var request = JsonSerializer.Deserialize<UpdateSongRequest>(body, Options);

        request.ShouldNotBeNull();
        request.ThumbnailDataEntryId.ShouldBe(Guid.Parse("9f1c0a1f-2c6b-4c0f-8d3e-1a2b3c4d5e6f"));
        request.RemoveThumbnail.ShouldBeFalse();
    }
}
