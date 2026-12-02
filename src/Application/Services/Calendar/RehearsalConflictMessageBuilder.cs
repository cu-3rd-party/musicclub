using System.Globalization;
using System.Text;
using CuMusicClub.Application.Common.Extensions;
using CuMusicClub.Domain.Entities;

namespace CuMusicClub.Application.Services.Calendar;

/// <summary>
/// Текст уведомления о пересечении репетиции с BUSY-слотом кинозала.
/// </summary>
public static class RehearsalConflictMessageBuilder
{
    /// <summary>
    /// Эмодзи предупреждения. Кастомную анимированную (4988169623095476855) пока не отправляем:
    /// бот без Fragment-юзернейма не может слать custom_emoji — остаётся юникодный фолбэк.
    /// </summary>
    public const string SurprisedEmojiHtml = "😳";

    /// <summary>
    /// «😳😳 Во время репетиции 3.12.2026 (чт) 19:00-20:20 кинозвал будет занят!! 😳😳»
    /// плюс невидимые упоминания состава — чтобы пришло уведомление каждому.
    /// </summary>
    public static string Build(RehearsalBooking booking, IReadOnlyCollection<long> mentionIds)
    {
        var msk = booking.ScheduledAt.UtcDateTime.FromUtcToMsk();
        var endMsk = booking.ScheduledAt.AddMinutes(booking.DurationMinutes).UtcDateTime.FromUtcToMsk();
        var ru = CultureInfo.GetCultureInfo("ru-RU");
        var weekday = ru.DateTimeFormat.GetAbbreviatedDayName(msk.DayOfWeek).TrimEnd('.');

        var sb = new StringBuilder();
        sb.Append(SurprisedEmojiHtml).Append(SurprisedEmojiHtml).Append(' ');
        sb.Append($"Во время репетиции {msk:d.M.yyyy} ({weekday}) {msk:HH:mm}-{endMsk:HH:mm} кинозвал будет занят!!");
        sb.Append(' ').Append(SurprisedEmojiHtml).Append(SurprisedEmojiHtml);
        sb.AppendLine();
        sb.Append("<i>Зал можно занять осознанно — тогда репетиция пройдёт в аудиториях.</i>");
        sb.Append(string.Concat(mentionIds.Select(id => $"<a href=\"tg://user?id={id}\">\u2060</a>")));
        return sb.ToString();
    }
}
