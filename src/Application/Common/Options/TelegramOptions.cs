namespace CuMusicClub.Application.Common.Options;

public class TelegramOptions
{
    public const string SectionName = "Telegram";

    public string BotToken { get; set; } = string.Empty;
    public string BotUsername { get; set; } = string.Empty;

    /// <summary>
    /// Короткое имя мини-аппки из BotFather: <c>t.me/{BotUsername}/{MiniAppShortName}</c>.
    /// Пусто — шлём прямые ссылки на сайт (они открываются в браузере).
    /// </summary>
    public string MiniAppShortName { get; set; } = string.Empty;
    public string ChatId { get; set; } = string.Empty;
    public string RoadieChatId { get; set; } = string.Empty;
    /// <summary>
    /// после этого будет добавляться /data/{id}
    /// </summary>
    public string ImageBaseUrl { get; set; } = "https://dev.musicclub.cu3rd.ru/api/v1";
    public bool SkipChatMembershipCheck { get; set; }
}