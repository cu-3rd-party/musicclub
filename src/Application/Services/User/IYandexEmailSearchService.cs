namespace CuMusicClub.Application.Services.User;

/// <summary>
/// Searches for Yandex emails by user name/surname using Yandex Calendar's suggest-contacts API.
/// Mirrors musicscheduler's search_email_by_name functionality.
/// </summary>
public interface IYandexEmailSearchService
{
    /// <summary>
    /// Whether the search can be performed at all (web calendar provider with configured auth, mail API not
    /// tripped by the cooldown circuit).
    /// </summary>
    bool IsAvailable { get; }

    /// <summary>
    /// Searches for a Yandex email by "Фамилия Имя" format.
    /// Returns email if found unambiguously, null otherwise (including when the mail API is unavailable —
    /// search never throws because of it).
    /// </summary>
    Task<string?> SearchEmailByNameAsync(string query, CancellationToken ct = default);
}
