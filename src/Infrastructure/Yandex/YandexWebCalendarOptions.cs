namespace CuMusicClub.Infrastructure.Yandex;

/// <summary>
///     Провайдер календаря, реализующий <c>ICalDavOperations</c>.
/// </summary>
public enum YandexCalendarProvider
{
    /// <summary>
    ///     Веб-API Яндекс.Календаря (calendar.yandex.ru/api/models) от имени пользователя по cookies.
    ///     Перенос реверс-инжиниринга из musicscheduler/yandex_api.py.
    /// </summary>
    Web,

    /// <summary>
    ///     Честный CalDAV (caldav.yandex.ru) по логину/паролю приложения сервисного аккаунта.
    /// </summary>
    CalDav
}

/// <summary>
///     Чем продлевать cookies Яндекс.Календаря.
/// </summary>
public enum YandexCookieRefreshMode
{
    /// <summary>
    ///     Только HTTP: GET passport.yandex.ru/auth/update. Умирает сессия — пишем об этом в лог, браузер не поднимаем.
    /// </summary>
    Http,

    /// <summary>
    ///     HTTP, а если паспортная сессия умерла — Playwright для входа по логину/паролю (фолбэк).
    /// </summary>
    HttpWithBrowserFallback,

    /// <summary>
    ///     Только Playwright (прежнее поведение). Не продлевает Session_id — оставлено для отладки.
    /// </summary>
    Browser
}

/// <summary>
///     Опции интеграции с Яндекс.Календарём через веб-API (cookies + паспорт; браузер — фолбэк).
/// </summary>
public class YandexWebCalendarOptions
{
    public const string SectionName = "YandexCalendar";

    /// <summary>
    ///     Какую реализацию <c>ICalDavOperations</c> регистрировать.
    /// </summary>
    public YandexCalendarProvider Provider { get; set; } = YandexCalendarProvider.Web;

    /// <summary>
    ///     Как продлевать cookies: <c>Http</c> (по умолчанию, без браузера), <c>HttpWithBrowserFallback</c>
    ///     (браузер только когда сессия умерла и нужен вход) или <c>Browser</c>.
    /// </summary>
    public YandexCookieRefreshMode RefreshMode { get; set; } = YandexCookieRefreshMode.Http;

    /// <summary>
    ///     Писать ли бронирования бота в календарь. false — бронирования только в боте
    ///     (занятость и личное расписание из Яндекса при этом продолжают работать).
    ///     Когда снова включат — CalendarSyncBackfillHostedService догонит пропущенное.
    /// </summary>
    public bool SyncEnabled { get; set; } = true;

    /// <summary>
    ///     ID слоя (календаря) в Яндекс.Календаре, куда бот пишет репетиции.
    ///     Виден в URL при редактировании календаря (layerId=...).
    /// </summary>
    public long? LayerId { get; set; }

    /// <summary>
    ///     private_token ICS-экспорта календаря зала (расписание базы, которое ведут вне бота).
    ///     Берётся из ссылки «Экспорт» в настройках календаря: .../export/ics.xml?private_token=...
    ///     Пусто — /day не показывает занятость зала.
    /// </summary>
    public string? RoomIcsToken { get; set; }

    /// <summary>
    ///     Отображаемое имя календаря (должно содержать «MusicClub» или «Репетиции» — по нему ищет CalendarSyncService).
    /// </summary>
    public string LayerName { get; set; } = "MusicClub — Репетиции";

    /// <summary>
    ///     Часовой пояс, в котором отправляются события.
    /// </summary>
    public string TimeZone { get; set; } = "Europe/Moscow";

    /// <summary>
    ///     Путь к файлу с cookies (формат заголовка Cookie: <c>a=1; b=2</c>).
    /// </summary>
    public string CookiePath { get; set; } = Path.Combine("data", "yandex", "cookie.txt");

    /// <summary>
    ///     Директория persistent-профиля Chromium (Playwright). Должна переживать рестарты контейнера.
    /// </summary>
    public string ProfileDir { get; set; } = Path.Combine("data", "yandex", "profile");

    /// <summary>
    ///     Начальные cookies (строка из DevTools). Используются, только если файла <see cref="CookiePath" /> ещё нет.
    /// </summary>
    public string? Cookie { get; set; }

    /// <summary>
    ///     Логин Яндекса для автоматического входа через Playwright, когда сессия протухла.
    /// </summary>
    public string? Login { get; set; }

    /// <summary>
    ///     Пароль Яндекса для автоматического входа через Playwright.
    /// </summary>
    public string? Password { get; set; }

    /// <summary>
    ///     Разрешить открыть окно браузера для ручного входа (только локально, в контейнере нет дисплея).
    /// </summary>
    public bool AllowInteractiveLogin { get; set; }

    /// <summary>
    ///     Как часто фоново продлевать cookies. HTTP-запрос к паспорту дешёвый и безопасный
    ///     (при живой сессии это no-op), поэтому 3 часа, а не 6. 0 — отключить.
    /// </summary>
    public TimeSpan RefreshInterval { get; set; } = TimeSpan.FromHours(3);

    /// <summary>
    ///     Минимальный интервал между обновлениями cookies, вызванными ошибками API (защита от шторма).
    /// </summary>
    public TimeSpan MinRefreshInterval { get; set; } = TimeSpan.FromMinutes(5);
}
