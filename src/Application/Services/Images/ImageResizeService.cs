using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using SkiaSharp;

namespace CuMusicClub.Application.Services.Images;

/// <summary>
/// Ресайз картинок на лету (SkiaSharp уже есть в проекте — им рисуется картинка расписания) с двухуровневым кэшем.
///
/// <para>Уровень 1 — закодированные байты: ключ (hash, w, h, fit, format), бюджет 64 МБ, LRU.
/// Уровень 2 — декодированные пиксели источника, уменьшенные до 1024px по большей стороне:
/// ключ — хеш содержимого, бюджет 32 МБ, LRU. Благодаря нему один и тот же файл,
/// запрошенный в двух размерах (srcset 1x/2x), декодируется один раз, а не дважды.</para>
///
/// <para>Локи: обычный lock только на словаре LRU (микросекунды); декод/ресайз/энкод — вне лока.
/// От «толпы» на один ключ защищает single-flight словарь in-flight задач, а не глобальный лок,
/// поэтому медленная картинка не тормозит остальные.</para>
/// </summary>
public sealed class ImageResizeService(ILogger<ImageResizeService> logger) : IImageResizeService
{
    private const long OutputCacheBudgetBytes = 64L * 1024 * 1024;
    private const long MasterCacheBudgetBytes = 32L * 1024 * 1024;

    /// <summary>Больше этого по большей стороне мастер не делаем: превью всё равно мельче.</summary>
    private const int MasterMaxSide = 1024;

    private const int WebpQuality = 78;
    private const int JpegQuality = 82;

    // Пиксели мастера храним в BGRA с премультиплицированной альфой — формат Skia без конвертаций
    private const SKColorType PixelColorType = SKColorType.Bgra8888;
    private const SKAlphaType PixelAlphaType = SKAlphaType.Premul;

    private static readonly SKSamplingOptions Sampling = new(SKCubicResampler.Mitchell);

    private readonly LruCache<string, byte[]> _outputs = new(OutputCacheBudgetBytes, static bytes => bytes.Length);

    private readonly LruCache<string, SourcePixels> _masters =
        new(MasterCacheBudgetBytes, static pixels => pixels.Data.Length);

    private readonly ConcurrentDictionary<string, Lazy<Task<ImageResizeResult?>>> _inFlight = new();

    public Task<ImageResizeResult?> GetAsync(string sourceHashHex,
        ImageResizeOptions options,
        ImageOutputFormat format,
        Func<CancellationToken, Task<byte[]?>> loadSource,
        CancellationToken cancellationToken = default)
    {
        if (!options.IsResizeRequested)
            return Task.FromResult<ImageResizeResult?>(null);

        var key = ImageCacheKey.For(sourceHashHex, options, format);

        if (_outputs.TryGet(key, out var cached))
            return Task.FromResult<ImageResizeResult?>(new ImageResizeResult(cached, ContentTypeOf(format)));

        var lazy = _inFlight.GetOrAdd(key,
            _ => new Lazy<Task<ImageResizeResult?>>(() => RenderAsync(key, sourceHashHex, options, format, loadSource)));

        return AwaitAndForget(key, lazy);
    }

    private async Task<ImageResizeResult?> AwaitAndForget(string key, Lazy<Task<ImageResizeResult?>> lazy)
    {
        try
        {
            return await lazy.Value;
        }
        finally
        {
            // Только владелец ключа удаляет запись; к этому моменту задача уже завершена
            _inFlight.TryRemove(key, out _);
        }
    }

    private async Task<ImageResizeResult?> RenderAsync(string key,
        string sourceHashHex,
        ImageResizeOptions options,
        ImageOutputFormat format,
        Func<CancellationToken, Task<byte[]?>> loadSource)
    {
        var master = await GetMasterAsync(sourceHashHex, loadSource);
        if (master is null) return null;

        try
        {
            var plan = ResizePlan.Calculate(master.Width, master.Height, options.Width, options.Height, options.Fit);

            var masterInfo = new SKImageInfo(master.Width, master.Height, PixelColorType, PixelAlphaType);
            using var source = SKImage.FromPixelCopy(masterInfo, master.Data);

            var targetInfo = new SKImageInfo(plan.CropWidth, plan.CropHeight, PixelColorType, PixelAlphaType);
            using var target = new SKBitmap(targetInfo);

            // План считался на размерах мастера, поэтому координаты кропа масштабируем из плана в мастера
            var scaleX = (double)master.Width / plan.ScaledWidth;
            var scaleY = (double)master.Height / plan.ScaledHeight;
            var sourceRect = new SKRect(
                (float)(plan.CropX * scaleX),
                (float)(plan.CropY * scaleY),
                (float)((plan.CropX + plan.CropWidth) * scaleX),
                (float)((plan.CropY + plan.CropHeight) * scaleY));
            var targetRect = new SKRect(0, 0, plan.CropWidth, plan.CropHeight);

            using (var canvas = new SKCanvas(target))
            {
                // У JPEG нет альфы — прозрачные пиксели иначе станут чёрными
                if (format == ImageOutputFormat.Jpeg) canvas.Clear(SKColors.White);
                canvas.DrawImage(source, sourceRect, targetRect, Sampling);
            }

            using var encodedImage = SKImage.FromBitmap(target);
            using var data = encodedImage.Encode(
                format == ImageOutputFormat.Webp ? SKEncodedImageFormat.Webp : SKEncodedImageFormat.Jpeg,
                format == ImageOutputFormat.Webp ? WebpQuality : JpegQuality);

            if (data is null)
            {
                logger.LogWarning("Skia не смог закодировать превью {Hash} в {Format}", sourceHashHex, format);
                return null;
            }

            var bytes = data.ToArray();
            _outputs.Set(key, bytes);

            return new ImageResizeResult(bytes, ContentTypeOf(format));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            logger.LogWarning(ex, "Не удалось отрисовать превью {Hash}", sourceHashHex);
            return null;
        }
    }

    private async Task<SourcePixels?> GetMasterAsync(string sourceHashHex,
        Func<CancellationToken, Task<byte[]?>> loadSource)
    {
        if (_masters.TryGet(sourceHashHex, out var cached)) return cached;

        var sourceBytes = await loadSource(CancellationToken.None);
        if (sourceBytes is null || sourceBytes.Length == 0) return null;

        SourcePixels master;
        try
        {
            using var decoded = DecodeDownscaled(sourceBytes, MasterMaxSide);

            if (decoded is null) return null;

            // JPEG умеет декодироваться сразу в 1/2, 1/4, 1/8 размера: для 1600px исходника это вчетверо
            // меньше работы, чем декод в полный размер с последующим уменьшением. Если провайдер такого
            // не умеет (PNG/DIB), сюда придёт полный размер и мы уменьшим сами.
            var maxSide = Math.Max(decoded.Width, decoded.Height);
            var scale = maxSide > MasterMaxSide ? (double)MasterMaxSide / maxSide : 1;
            var width = Math.Max(1, (int)Math.Round(decoded.Width * scale));
            var height = Math.Max(1, (int)Math.Round(decoded.Height * scale));

            if (width == decoded.Width && height == decoded.Height && decoded.ColorType == PixelColorType)
            {
                master = new SourcePixels(decoded.GetPixelSpan().ToArray(), width, height);
            }
            else
            {
                var info = new SKImageInfo(width, height, PixelColorType, PixelAlphaType);
                using var resized = new SKBitmap(info);
                using (var canvas = new SKCanvas(resized))
                    canvas.DrawBitmap(decoded, new SKRect(0, 0, decoded.Width, decoded.Height),
                        new SKRect(0, 0, width, height), Sampling);

                master = new SourcePixels(resized.GetPixelSpan().ToArray(), width, height);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // Не картинка или битый файл — эндпоинт отдаст оригинал как раньше
            logger.LogWarning(ex, "Не удалось декодировать картинку {Hash} для превью", sourceHashHex);
            return null;
        }

        _masters.Set(sourceHashHex, master);
        return master;
    }

    /// <summary>
    /// Декод с подвыборкой на стороне кодека: просим ближайший поддерживаемый уменьшенный размер,
    /// а не полный, и только потом (если надо) доуменьшаем сами. На больших JPEG это основная экономия.
    /// </summary>
    private static SKBitmap? DecodeDownscaled(byte[] sourceBytes, int maxSide)
    {
        try
        {
            using var codec = SKCodec.Create(new SKMemoryStream(sourceBytes));

            if (codec is null) return null;

            var sourceMaxSide = Math.Max(codec.Info.Width, codec.Info.Height);
            var desiredScale = sourceMaxSide > maxSide ? (float)maxSide / sourceMaxSide : 1f;
            var scaled = codec.GetScaledDimensions(desiredScale);

            if (scaled.Width <= 0 || scaled.Height <= 0) return SKBitmap.Decode(sourceBytes);

            var info = new SKImageInfo(scaled.Width, scaled.Height, PixelColorType, PixelAlphaType);
            var bitmap = new SKBitmap(info);

            // Обрезанный файл кодек отдаст с частичным результатом — для превью это не хуже оригинала
            var result = codec.GetPixels(info, bitmap.GetPixels());

            if (result is SKCodecResult.Success or SKCodecResult.IncompleteInput) return bitmap;

            bitmap.Dispose();
            return SKBitmap.Decode(sourceBytes);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            return SKBitmap.Decode(sourceBytes);
        }
    }

    private static string ContentTypeOf(ImageOutputFormat format) =>
        format == ImageOutputFormat.Webp ? "image/webp" : "image/jpeg";

    private sealed record SourcePixels(byte[] Data, int Width, int Height);
}
