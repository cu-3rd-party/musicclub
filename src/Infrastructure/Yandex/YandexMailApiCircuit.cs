using Microsoft.Extensions.Logging;

namespace CuMusicClub.Infrastructure.Yandex;

/// <summary>
///     Предохранитель почтового web-API Яндекса. Модель <c>abook-contacts</c> (адресная книга) отвечает
///     <c>AUTH_NO_AUTH</c>, когда сессия не авторизует почту, — и от ckey это не зависит (проверено на живом
///     аккаунте: тот же ответ с ckey календаря, с ckey почты и без ckey). Повторять такой запрос на каждого
///     пользователя бессмысленно, поэтому после первой неудачи предохранитель на час закрывает почтовый API:
///     одна понятная строка в лог, дальше — тишина и никаких обращений в сеть.
/// </summary>
public sealed class YandexMailApiCircuit(ILogger<YandexMailApiCircuit> logger)
{
    /// <summary>Сколько не ходим в почтовый API после неудачи.</summary>
    public static readonly TimeSpan Cooldown = TimeSpan.FromHours(1);

    private readonly object _lock = new();
    private DateTimeOffset _retryAt = DateTimeOffset.MinValue;

    /// <summary>Источник времени: в тестах подменяется, чтобы проверить истечение паузы.</summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>Почтовый API закрыт: запросы не выполняются до <see cref="Cooldown" />.</summary>
    public bool IsOpen
    {
        get
        {
            lock (_lock)
                return TimeProvider.GetUtcNow() < _retryAt;
        }
    }

    /// <summary>
    ///     Закрывает почтовый API на час. Строка пишется один раз за паузу — что именно отключилось
    ///     и что календарь при этом работает.
    /// </summary>
    public void Open(string reason)
    {
        DateTimeOffset retryAt;
        lock (_lock)
        {
            var now = TimeProvider.GetUtcNow();
            if (now < _retryAt)
                return;

            retryAt = now + Cooldown;
            _retryAt = retryAt;
        }

        logger.LogWarning(
            "📮 Почтовый web-API Яндекса недоступен ({Reason}): подсказки логинов по адресной книге почты " +
            "отключены до {RetryAt:HH:mm} UTC, повтор — не чаще раза в час. Календарь продолжает работать.",
            reason, retryAt);
    }
}
