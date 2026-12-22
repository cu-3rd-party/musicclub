using CuMusicClub.Application.Services.Images;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Images;

[TestFixture]
public class ResizePlanTests
{
    [Test]
    public void Cover_scales_to_fill_and_crops_center()
    {
        // 1000x500 -> 240x240: масштабируем по высоте до 480x240 и режем по центру
        var plan = ResizePlan.Calculate(1000, 500, 240, 240, ImageFit.Cover);

        plan.ScaledWidth.ShouldBe(480);
        plan.ScaledHeight.ShouldBe(240);
        plan.CropWidth.ShouldBe(240);
        plan.CropHeight.ShouldBe(240);
        plan.CropX.ShouldBe(120);
        plan.CropY.ShouldBe(0);
    }

    [Test]
    public void Contain_fits_inside_box_without_crop()
    {
        var plan = ResizePlan.Calculate(1000, 500, 240, 240, ImageFit.Contain);

        plan.ScaledWidth.ShouldBe(240);
        plan.ScaledHeight.ShouldBe(120);
        plan.NeedsCrop.ShouldBeFalse();
    }

    [Test]
    public void Cover_preserves_16_by_9_when_matching_box()
    {
        var plan = ResizePlan.Calculate(1920, 1080, 480, 270, ImageFit.Cover);

        plan.ScaledWidth.ShouldBe(480);
        plan.ScaledHeight.ShouldBe(270);
        plan.NeedsCrop.ShouldBeFalse();
    }

    [Test]
    public void Single_dimension_keeps_aspect_ratio()
    {
        var plan = ResizePlan.Calculate(1000, 500, 240, null, ImageFit.Cover);

        plan.ScaledWidth.ShouldBe(240);
        plan.ScaledHeight.ShouldBe(120);
        plan.NeedsCrop.ShouldBeFalse();
    }

    [Test]
    public void Single_height_is_supported()
    {
        var plan = ResizePlan.Calculate(1000, 500, null, 100, ImageFit.Cover);

        plan.ScaledWidth.ShouldBe(200);
        plan.ScaledHeight.ShouldBe(100);
    }

    [Test]
    public void Never_upscales()
    {
        var plan = ResizePlan.Calculate(100, 80, 240, 240, ImageFit.Cover);

        plan.ScaledWidth.ShouldBe(100);
        plan.ScaledHeight.ShouldBe(80);
        // Рамка больше источника — отдаём как есть, полей не добавляем
        plan.CropWidth.ShouldBe(100);
        plan.CropHeight.ShouldBe(80);
    }

    [Test]
    public void No_dimensions_returns_source_size()
    {
        var plan = ResizePlan.Calculate(300, 200, null, null, ImageFit.Cover);

        plan.ScaledWidth.ShouldBe(300);
        plan.ScaledHeight.ShouldBe(200);
        plan.NeedsCrop.ShouldBeFalse();
    }
}
