namespace CuMusicClub.Domain.Entities;

/// <summary>
/// Репетиция из календаря зала (ICS-экспорт Яндекс.Календаря), а не бронь бота.
/// Заголовок события разобран на песню и артиста, песня по возможности сопоставлена
/// с <see cref="Song"/>; сборные репетиции мероприятий клуба помечаются <see cref="IsClubEvent"/>
/// и песне не приписываются.
/// </summary>
public class RehearsalEvent
{
    public Guid Id { get; set; }

    /// <summary>UID события из ICS — по нему делается upsert при синхронизации.</summary>
    public string Uid { get; set; } = string.Empty;

    public DateTimeOffset StartsAt { get; set; }

    public DateTimeOffset EndsAt { get; set; }

    /// <summary>Исходный заголовок события — как пришёл из календаря.</summary>
    public string Summary { get; set; } = string.Empty;

    /// <summary>Название песни из заголовка (null у сборных репетиций и мусорных заголовков).</summary>
    public string? Title { get; set; }

    /// <summary>Артист из заголовка, если он там был.</summary>
    public string? Artist { get; set; }

    /// <summary>Сопоставленная песня; null — сопоставить не удалось (в статистику песен не идёт).</summary>
    public Guid? SongId { get; set; }

    public Song? Song { get; set; }

    /// <summary>Репетиция мероприятий МузКлуба — общий сбор, а не работа над конкретной песней.</summary>
    public bool IsClubEvent { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
