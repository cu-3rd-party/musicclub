namespace CuMusicClub.Application.Services.Recap;

/// <summary>
/// Названия ролей приходят из вьюх нормализованными в нижнем регистре
/// (синонимы сведены SQL-функцией <c>recap_normalize_role</c>) — для экранов поднимаем первую букву.
/// </summary>
public static class RecapRoles
{
    public static string DisplayName(string role)
    {
        if (string.IsNullOrWhiteSpace(role)) return string.Empty;

        var trimmed = role.Trim();
        return char.ToUpperInvariant(trimmed[0]) + trimmed[1..];
    }
}

/// <summary>
/// Перцентиль участника по числу песен. Округляем вверх до 5%: «топ-5%» вместо «топ-1.3%» —
/// ложная точность на 78 участниках только мешает.
/// </summary>
public static class RecapRank
{
    public static int? TopPercent(int songs, IEnumerable<int> allSongCounts)
    {
        var counts = allSongCounts as IReadOnlyCollection<int> ?? allSongCounts.ToList();
        if (counts.Count == 0 || songs <= 0) return null;

        var rank = counts.Count(count => count > songs) + 1;
        var percent = (int)Math.Ceiling(rank * 100.0 / counts.Count);
        var rounded = (int)(Math.Ceiling(percent / 5.0) * 5);

        return Math.Clamp(rounded, 5, 100);
    }
}
