namespace CuMusicClub.Application.Common.Options;

/// <summary>
/// Настройки автонахождения обложек Яндекс Музыки.
/// </summary>
public class YandexMusicOptions
{
    public const string SectionName = "YandexMusic";

    /// <summary>
    /// Необязательный HTTP-прокси для <c>api.music.yandex.net</c>: c IP хостингов Яндекс отвечает
    /// 451 Unavailable For Legal Reasons, поэтому запросы идут через egress с разрешённым адресом.
    /// Пусто — пробуем напрямую.
    /// </summary>
    public string ProxyUrl { get; set; } = string.Empty;
}
