using CuMusicClub.Application.Services.Images;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Images;

[TestFixture]
public class ImageCacheTests
{
    [Test]
    public void Cache_key_changes_with_every_parameter_that_changes_bytes()
    {
        ImageResizeOptions.TryParse("240", "240", "cover", null, out var baseOptions, out _).ShouldBeTrue();
        ImageResizeOptions.TryParse("240", "240", "contain", null, out var contain, out _).ShouldBeTrue();
        ImageResizeOptions.TryParse("480", "240", "cover", null, out var wider, out _).ShouldBeTrue();

        var baseKey = ImageCacheKey.For("hash", baseOptions, ImageOutputFormat.Webp);

        baseKey.ShouldNotBe(ImageCacheKey.For("hash", contain, ImageOutputFormat.Webp));
        baseKey.ShouldNotBe(ImageCacheKey.For("hash", wider, ImageOutputFormat.Webp));
        baseKey.ShouldNotBe(ImageCacheKey.For("hash", baseOptions, ImageOutputFormat.Jpeg));
        baseKey.ShouldNotBe(ImageCacheKey.For("other-hash", baseOptions, ImageOutputFormat.Webp));
    }

    [Test]
    public void Cache_key_is_stable_for_same_request()
    {
        ImageResizeOptions.TryParse("96", "96", "cover", null, out var options, out _).ShouldBeTrue();

        ImageCacheKey.For("hash", options, ImageOutputFormat.Webp)
            .ShouldBe(ImageCacheKey.For("hash", options, ImageOutputFormat.Webp));
    }

    [Test]
    public void Lru_evicts_least_recently_used_entry_when_over_budget()
    {
        var cache = new LruCache<string, byte[]>(100, static bytes => bytes.Length);

        cache.Set("a", new byte[40]);
        cache.Set("b", new byte[40]);
        cache.Set("c", new byte[40]); // 120 > 100 -> вытесняется самый старый (a)

        cache.TryGet("a", out _).ShouldBeFalse();
        cache.TryGet("b", out _).ShouldBeTrue();
        cache.TryGet("c", out _).ShouldBeTrue();
        cache.SizeBytes.ShouldBe(80);
    }

    [Test]
    public void Lru_keeps_recently_read_entry()
    {
        var cache = new LruCache<string, byte[]>(100, static bytes => bytes.Length);

        cache.Set("a", new byte[40]);
        cache.Set("b", new byte[40]);
        cache.TryGet("a", out _).ShouldBeTrue(); // a становится свежим
        cache.Set("c", new byte[40]);           // вытесняется b

        cache.TryGet("a", out _).ShouldBeTrue();
        cache.TryGet("b", out _).ShouldBeFalse();
        cache.TryGet("c", out _).ShouldBeTrue();
    }

    [Test]
    public void Lru_does_not_cache_single_entry_larger_than_budget()
    {
        var cache = new LruCache<string, byte[]>(100, static bytes => bytes.Length);

        cache.Set("big", new byte[200]);

        cache.TryGet("big", out _).ShouldBeFalse();
        cache.SizeBytes.ShouldBe(0);
    }
}
