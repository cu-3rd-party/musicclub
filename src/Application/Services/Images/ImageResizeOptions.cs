namespace CuMusicClub.Application.Services.Images;

/// <summary>Как вписывать картинку в запрошенный прямоугольник.</summary>
public enum ImageFit
{
    /// <summary>Заполнить прямоугольник целиком, лишнее обрезать по центру.</summary>
    Cover = 0,

    /// <summary>Вписать целиком, ничего не обрезая (результат может быть меньше прямоугольника).</summary>
    Contain = 1,
}

/// <summary>Формат отдачи превью. AVIF не умеем — отдаём WebP или JPEG.</summary>
public enum ImageOutputFormat
{
    Webp = 0,
    Jpeg = 1,
}

/// <summary>
/// Разобранные параметры запроса превью: <c>?w=240&amp;h=240&amp;fit=cover&amp;format=webp</c>.
/// Парсинг и кламп живут отдельно от эндпоинта, чтобы их можно было покрыть юнит-тестами.
/// </summary>
public sealed record ImageResizeOptions(int? Width, int? Height, ImageFit Fit, ImageOutputFormat? Format)
{
    public const int MinDimension = 16;
    public const int MaxDimension = 1600;

    public bool IsResizeRequested => Width.HasValue || Height.HasValue;

    /// <summary>
    /// Читает параметры строки запроса. Возвращает false с человекочитаемой причиной,
    /// чтобы эндпоинт отдал 400, а не 500 на мусоре в query.
    /// </summary>
    public static bool TryParse(string? width, string? height, string? fit, string? format,
        out ImageResizeOptions options, out string? error)
    {
        options = new ImageResizeOptions(null, null, ImageFit.Cover, null);
        error = null;

        if (!TryParseDimension(width, "w", out var parsedWidth, out error)) return false;
        if (!TryParseDimension(height, "h", out var parsedHeight, out error)) return false;

        var parsedFit = ImageFit.Cover;
        if (!string.IsNullOrWhiteSpace(fit))
        {
            switch (fit.Trim().ToLowerInvariant())
            {
                case "cover":
                    parsedFit = ImageFit.Cover;
                    break;
                case "contain":
                    parsedFit = ImageFit.Contain;
                    break;
                default:
                    error = $"Параметр fit должен быть cover или contain, а не «{fit}».";
                    return false;
            }
        }

        ImageOutputFormat? parsedFormat = null;
        if (!string.IsNullOrWhiteSpace(format))
        {
            switch (format.Trim().ToLowerInvariant())
            {
                case "webp":
                    parsedFormat = ImageOutputFormat.Webp;
                    break;
                case "jpeg":
                case "jpg":
                    parsedFormat = ImageOutputFormat.Jpeg;
                    break;
                default:
                    error = $"Параметр format должен быть webp или jpeg, а не «{format}».";
                    return false;
            }
        }

        options = new ImageResizeOptions(parsedWidth, parsedHeight, parsedFit, parsedFormat);
        return true;
    }

    /// <summary>Выбирает формат по заголовку Accept, если клиент не попросил формат явно.</summary>
    public static ImageOutputFormat NegotiateFormat(string? accept)
    {
        if (!string.IsNullOrWhiteSpace(accept) &&
            accept.Contains("image/webp", StringComparison.OrdinalIgnoreCase))
            return ImageOutputFormat.Webp;

        return ImageOutputFormat.Jpeg;
    }

    /// <summary>
    /// ETag конкретной выдачи. Хеш содержимого уже делает картинку иммутабельной,
    /// размер/кроп/формат дописываем, чтобы разные варианты не считались одним представлением.
    /// </summary>
    public string BuildETag(string hashHex, ImageOutputFormat format)
    {
        var w = Width?.ToString() ?? "0";
        var h = Height?.ToString() ?? "0";
        var fitName = Fit == ImageFit.Cover ? "cover" : "contain";
        var formatName = format == ImageOutputFormat.Webp ? "webp" : "jpeg";

        return $"\"{hashHex}-{w}-{h}-{fitName}-{formatName}\"";
    }

    private static bool TryParseDimension(string? raw, string name, out int? value, out string? error)
    {
        value = null;
        error = null;

        if (string.IsNullOrWhiteSpace(raw)) return true;

        if (!int.TryParse(raw.Trim(), System.Globalization.NumberStyles.Integer,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed) || parsed <= 0)
        {
            error = $"Параметр {name} должен быть целым положительным числом, а не «{raw}».";
            return false;
        }

        // Клампим вместо ошибки: 2400px превью никому не нужно, но и 400 на «слишком большое» — лишний шум
        value = Math.Clamp(parsed, MinDimension, MaxDimension);
        return true;
    }
}
