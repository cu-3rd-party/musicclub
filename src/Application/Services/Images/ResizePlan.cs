namespace CuMusicClub.Application.Services.Images;

/// <summary>
/// План ресайза: до какого размера масштабировать источник и какой прямоугольник из него вырезать.
/// Считается на метаданных (без пикселей), поэтому проверяется юнит-тестами.
/// </summary>
public readonly record struct ResizePlan(int ScaledWidth, int ScaledHeight, int CropX, int CropY, int CropWidth,
    int CropHeight)
{
    public bool NeedsCrop => CropX != 0 || CropY != 0 || CropWidth != ScaledWidth || CropHeight != ScaledHeight;

    /// <summary>
    /// w/h — желаемая рамка; null означает «не важно, сохрани пропорции».
    /// Апскейла нет: результат никогда не больше источника.
    /// </summary>
    public static ResizePlan Calculate(int sourceWidth, int sourceHeight, int? width, int? height, ImageFit fit)
    {
        if (sourceWidth <= 0 || sourceHeight <= 0)
            return new ResizePlan(1, 1, 0, 0, 1, 1);

        if (width is null && height is null)
            return new ResizePlan(sourceWidth, sourceHeight, 0, 0, sourceWidth, sourceHeight);

        double scale;
        if (width is int targetWidth && height is int targetHeight)
            scale = fit == ImageFit.Cover
                ? Math.Max((double)targetWidth / sourceWidth, (double)targetHeight / sourceHeight)
                : Math.Min((double)targetWidth / sourceWidth, (double)targetHeight / sourceHeight);
        else if (width is int singleWidth)
            scale = (double)singleWidth / sourceWidth;
        else
            scale = (double)height!.Value / sourceHeight;

        if (scale > 1) scale = 1;

        var scaledWidth = Math.Max(1, (int)Math.Round(sourceWidth * scale));
        var scaledHeight = Math.Max(1, (int)Math.Round(sourceHeight * scale));

        // Одна сторона задана — вторую не трогаем, кропа нет
        if (width is null || height is null)
            return new ResizePlan(scaledWidth, scaledHeight, 0, 0, scaledWidth, scaledHeight);

        if (fit == ImageFit.Contain)
            return new ResizePlan(scaledWidth, scaledHeight, 0, 0, scaledWidth, scaledHeight);

        // Cover: режем по центру до рамки. Если источник мельче рамки (апскейл запрещён) —
        // остаётся то, что есть, без добивки полями
        var cropWidth = Math.Min(scaledWidth, width.Value);
        var cropHeight = Math.Min(scaledHeight, height.Value);
        var cropX = (scaledWidth - cropWidth) / 2;
        var cropY = (scaledHeight - cropHeight) / 2;

        return new ResizePlan(scaledWidth, scaledHeight, cropX, cropY, cropWidth, cropHeight);
    }
}
