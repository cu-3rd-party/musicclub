using CuMusicClub.Application.Services.Images;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Images;

[TestFixture]
public class ImageResizeOptionsTests
{
    [Test]
    public void Parses_both_dimensions_and_fit()
    {
        var parsed = ImageResizeOptions.TryParse("240", "240", "contain", "webp", out var options, out var error);

        parsed.ShouldBeTrue();
        error.ShouldBeNull();
        options.Width.ShouldBe(240);
        options.Height.ShouldBe(240);
        options.Fit.ShouldBe(ImageFit.Contain);
        options.Format.ShouldBe(ImageOutputFormat.Webp);
        options.IsResizeRequested.ShouldBeTrue();
    }

    [Test]
    public void Defaults_are_cover_and_no_explicit_format()
    {
        ImageResizeOptions.TryParse("96", null, null, null, out var options, out _).ShouldBeTrue();

        options.Width.ShouldBe(96);
        options.Height.ShouldBeNull();
        options.Fit.ShouldBe(ImageFit.Cover);
        options.Format.ShouldBeNull();
    }

    [TestCase("5", 16)]
    [TestCase("1", 16)]
    [TestCase("99999", 1600)]
    [TestCase("1600", 1600)]
    public void Clamps_dimensions_instead_of_failing(string raw, int expected)
    {
        ImageResizeOptions.TryParse(raw, null, null, null, out var options, out _).ShouldBeTrue();

        options.Width.ShouldBe(expected);
    }

    [TestCase("abc")]
    [TestCase("1.5")]
    [TestCase("0")]
    [TestCase("-240")]
    public void Invalid_dimension_is_400_with_message(string raw)
    {
        var parsed = ImageResizeOptions.TryParse(raw, null, null, null, out _, out var error);

        parsed.ShouldBeFalse();
        error.ShouldNotBeNullOrWhiteSpace();
    }

    [Test]
    public void Empty_parameter_means_not_requested()
    {
        ImageResizeOptions.TryParse("", " ", null, null, out var options, out var error).ShouldBeTrue();

        error.ShouldBeNull();
        options.Width.ShouldBeNull();
        options.IsResizeRequested.ShouldBeFalse();
    }

    [Test]
    public void Invalid_fit_and_format_are_rejected()
    {
        ImageResizeOptions.TryParse("240", null, "stretch", null, out _, out var fitError).ShouldBeFalse();
        fitError.ShouldNotBeNullOrWhiteSpace();

        ImageResizeOptions.TryParse("240", null, null, "avif", out _, out var formatError).ShouldBeFalse();
        formatError.ShouldNotBeNullOrWhiteSpace();
    }

    [Test]
    public void Jpg_alias_maps_to_jpeg()
    {
        ImageResizeOptions.TryParse("240", null, null, "JPG", out var options, out _).ShouldBeTrue();

        options.Format.ShouldBe(ImageOutputFormat.Jpeg);
    }

    [Test]
    public void Negotiates_format_from_accept_header()
    {
        ImageResizeOptions.NegotiateFormat("image/avif,image/webp,image/apng,*/*;q=0.8")
            .ShouldBe(ImageOutputFormat.Webp);
        ImageResizeOptions.NegotiateFormat("image/png,image/jpeg,*/*")
            .ShouldBe(ImageOutputFormat.Jpeg);
        ImageResizeOptions.NegotiateFormat(null).ShouldBe(ImageOutputFormat.Jpeg);
    }

    [Test]
    public void ETag_includes_size_fit_and_format()
    {
        ImageResizeOptions.TryParse("240", "240", "cover", null, out var options, out _).ShouldBeTrue();

        var etag = options.BuildETag("abc123", ImageOutputFormat.Webp);

        etag.ShouldBe("\"abc123-240-240-cover-webp\"");
    }
}
