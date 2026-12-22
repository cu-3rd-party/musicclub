namespace CuMusicClub.Application.Services.Images;

/// <summary>Ключ кэша превью. Хеш содержимого + все параметры, влияющие на байты выдачи.</summary>
public static class ImageCacheKey
{
    public static string For(string hashHex, ImageResizeOptions options, ImageOutputFormat format) =>
        $"{hashHex}|{options.Width?.ToString() ?? "0"}|{options.Height?.ToString() ?? "0"}|{(int)options.Fit}|{(int)format}";
}
