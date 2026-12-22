namespace CuMusicClub.Application.Services.Recap.Rehearsals;

/// <summary>Кандидат на сопоставление — песня из БД.</summary>
public sealed record SongCandidate(Guid Id, string Title, string Artist);

/// <summary>
/// Сопоставление заголовка репетиции с песней из БД. Порядок шагов:
/// точное название → обратный порядок («Artist - Title») → нечёткое сравнение
/// по названию (Левенштейн, порог 0.85). Ничего похожего — null: наугад не приклеиваем.
/// </summary>
public static class RehearsalSongMatcher
{
    public const double FuzzyThreshold = 0.85;

    private sealed record Entry(Guid Id, string Title, string Artist);

    public static Guid? Match(ParsedRehearsal parsed, IReadOnlyList<SongCandidate> songs)
    {
        if (!parsed.HasSong || songs.Count == 0)
            return null;

        var title = RehearsalSummaryParser.Normalize(parsed.Title);
        if (title.Length == 0)
            return null;

        var artist = RehearsalSummaryParser.Normalize(parsed.Artist);

        var index = songs
            .Select(s => new Entry(s.Id, RehearsalSummaryParser.Normalize(s.Title), RehearsalSummaryParser.Normalize(s.Artist)))
            .ToList();

        // 1. точное название: если песен с таким названием несколько — решает артист
        var byTitle = PickExact(index.Where(s => s.Title == title), artist);
        if (byTitle is not null)
            return byTitle;

        // 2. обратный порядок: в календаре иногда «Artist - Title»
        if (artist.Length > 0)
        {
            var byReversed = PickExact(index.Where(s => s.Title == artist && s.Artist == title), artist);
            if (byReversed is not null)
                return byReversed;

            // 2б. название песни в БД уже содержит артиста: «Title - Artist»
            var combined = $"{title} - {artist}";
            var byCombined = PickExact(index.Where(s => s.Title == combined || s.Title == $"{title} {artist}"), artist);
            if (byCombined is not null)
                return byCombined;
        }

        // 3. нечёткое сравнение по названию
        Guid? best = null;
        var bestScore = 0d;

        foreach (var song in index)
        {
            var score = Similarity(title, song.Title);
            if (score < FuzzyThreshold || score <= bestScore)
                continue;

            bestScore = score;
            best = song.Id;
        }

        return best;
    }

    /// <summary>Отношение похожести строк: 1 − расстояние Левенштейна / длина большей строки.</summary>
    public static double Similarity(string left, string right)
    {
        if (left.Length == 0 && right.Length == 0)
            return 1;

        if (left.Length == 0 || right.Length == 0)
            return 0;

        var distance = Levenshtein(left, right);
        return 1d - (double)distance / Math.Max(left.Length, right.Length);
    }

    public static int Levenshtein(string left, string right)
    {
        var previous = new int[right.Length + 1];
        var current = new int[right.Length + 1];

        for (var j = 0; j <= right.Length; j++)
            previous[j] = j;

        for (var i = 1; i <= left.Length; i++)
        {
            current[0] = i;

            for (var j = 1; j <= right.Length; j++)
            {
                var cost = left[i - 1] == right[j - 1] ? 0 : 1;
                current[j] = Math.Min(
                    Math.Min(current[j - 1] + 1, previous[j] + 1),
                    previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[right.Length];
    }

    private static Guid? PickExact(IEnumerable<Entry> candidates, string artist)
    {
        var list = candidates.ToList();
        if (list.Count == 0)
            return null;

        if (list.Count == 1)
            return list[0].Id;

        if (artist.Length > 0)
        {
            var withArtist = list.Where(c => c.Artist == artist).ToList();
            if (withArtist.Count == 1)
                return withArtist[0].Id;
        }

        // несколько песен с одинаковым названием и без подсказки по артисту — не угадываем
        return null;
    }
}
