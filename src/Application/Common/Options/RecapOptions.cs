namespace CuMusicClub.Application.Common.Options;

/// <summary>
/// Доступ к «рекапу года» (личный wrapped и клубная сводка). Пока рекап обкатывается,
/// его видит только владелец; список логинов — <c>app_user."UserName"</c>.
/// </summary>
public class RecapOptions
{
    public const string SectionName = "Recap";

    /// <summary>Значение по умолчанию: рекап закрыт для всех, кроме владельца.</summary>
    public const string DefaultAllowedUserName = "igamamaev";

    /// <summary>
    /// Логины (<c>app_user."UserName"</c>), которым доступен рекап. В конфиге задаётся CSV:
    /// <c>Recap__AllowedUserNames="igamamaev,someone"</c>. Пустой список — рекап открыт всем.
    /// </summary>
    public string[] AllowedUserNames { get; set; } = [DefaultAllowedUserName];

    /// <summary>Доступен ли рекап пользователю с таким логином. Пустой список — доступен всем.</summary>
    public bool IsAllowed(string? userName)
    {
        if (AllowedUserNames.Length == 0) return true;
        if (string.IsNullOrWhiteSpace(userName)) return false;

        return AllowedUserNames.Any(allowed =>
            string.Equals(allowed, userName.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Разбирает CSV из конфига: <c>" a, b "</c> → <c>["a", "b"]</c>. Пустая строка — пустой массив
    /// (рекап открыт всем).
    /// </summary>
    public static string[] ParseAllowedUserNames(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) return [];

        return csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }
}
