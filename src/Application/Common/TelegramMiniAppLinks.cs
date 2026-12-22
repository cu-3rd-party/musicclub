using CuMusicClub.Application.Common.Options;

namespace CuMusicClub.Application.Common;

/// <summary>
/// Deep-link'и на мини-аппку: <c>https://t.me/{bot}/{app}?startapp={параметр}</c>.
/// Telegram открывает такие ссылки во встроенном webview, а не в браузере,
/// а <c>startapp</c> фронтенд разбирает в маршрут приложения.
/// </summary>
public static class TelegramMiniAppLinks
{
    /// <summary>
    /// Ссылка на мини-аппку. Пустая строка — username бота не настроен,
    /// тогда вызывающая сторона шлёт обычный URL сайта.
    /// </summary>
    /// <param name="options">Telegram-опции: username бота и короткое имя мини-аппки</param>
    /// <param name="startParam">Значение <c>startapp</c> (латиница, цифры, '-', '_')</param>
    public static string Build(TelegramOptions options, string? startParam = null)
    {
        var username = options.BotUsername.Trim().TrimStart('@');
        if (username.Length == 0)
            return string.Empty;

        var shortName = options.MiniAppShortName.Trim().Trim('/');
        var path = shortName.Length > 0 ? $"/{shortName}" : string.Empty;
        var query = string.IsNullOrWhiteSpace(startParam) ? string.Empty : $"?startapp={startParam}";

        return $"https://t.me/{username}{path}{query}";
    }
}
