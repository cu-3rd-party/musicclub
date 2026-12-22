using CuMusicClub.Domain.Abstractions;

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

/// <summary>
/// Гистограмма «когда я репетировал»: 24 столбика по часу начала репетиции (0–23, Europe/Moscow).
/// SQL отдаёт только непустые часы — нули и пиковый час добираем здесь, чтобы фронт получал готовый массив.
/// </summary>
public static class RecapHours
{
    public const int HoursInDay = 24;

    /// <summary>Раскладывает строки «час → число репетиций» по массиву из 24 столбиков и находит пик.</summary>
    public static RecapHourStats Build(IEnumerable<RecapUserRehearsalHour> rows)
    {
        Guard.Against.Null(rows);

        var byHour = new int[HoursInDay];
        foreach (var row in rows)
        {
            if (row.StartHour is < 0 or >= HoursInDay) continue;
            byHour[row.StartHour] += row.Rehearsals;
        }

        return new RecapHourStats(byHour, PeakHour(byHour));
    }

    /// <summary>Час с максимумом репетиций; при равенстве — ранний. Нет репетиций — <c>null</c>.</summary>
    public static int? PeakHour(IReadOnlyList<int> byHour)
    {
        Guard.Against.Null(byHour);

        var peak = 0;
        for (var hour = 1; hour < byHour.Count; hour++)
            if (byHour[hour] > byHour[peak])
                peak = hour;

        return byHour.Count > 0 && byHour[peak] > 0 ? peak : null;
    }
}

/// <summary>24 столбика «час → репетиции» и пиковый час (<c>null</c>, если репетиций нет).</summary>
public sealed record RecapHourStats(IReadOnlyList<int> ByHour, int? PeakHour);

