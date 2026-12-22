using System.Globalization;
using System.Text;

namespace CuMusicClub.Application.Services.Recap.Rehearsals;

/// <summary>
/// Разбор заголовков событий зала из ICS. Заголовки пишут руками, поэтому вариантов много:
/// <c>🎸 Репетиция: &lt;title&gt; — &lt;artist&gt;</c>, <c>Репетиция &lt;title&gt; — &lt;artist&gt;</c>,
/// <c>Репетиция фрирен — op2</c>, <c>Репетиции Мероприятий МузКлуба</c> (это не песня),
/// <c>BUSY</c>/<c>SLOT</c> (занятость зала), мусор вроде <c>(Илья)</c>.
/// </summary>
public static class RehearsalSummaryParser
{
    private const string RehearsalWord = "репетици";
    private const string ClubEventWord = "мероприяти";

    private static readonly string[] TitleSeparators = [" — ", " – ", " - ", "—", "–", "-"];

    public static ParsedRehearsal Parse(string? summary)
    {
        if (string.IsNullOrWhiteSpace(summary))
            return ParsedRehearsal.NotARehearsal;

        var cleaned = Clean(summary);
        if (cleaned.Length == 0)
            return ParsedRehearsal.NotARehearsal;

        var folded = Fold(cleaned);
        if (folded is "busy" or "slot")
            return ParsedRehearsal.NotARehearsal;

        if (!folded.StartsWith(RehearsalWord, StringComparison.Ordinal))
            return ParsedRehearsal.NotARehearsal;

        // обрезаем всё первое слово («Репетиция»/«Репетиции»), а не только корень
        var wordEnd = RehearsalWord.Length;
        while (wordEnd < cleaned.Length && char.IsLetter(cleaned[wordEnd]))
            wordEnd++;

        var tail = cleaned[wordEnd..].TrimStart(':', ' ', '\u00A0', '!', '-', '—', '–').Trim();

        // «Репетиция мероприятий МузКлуба» — сборная репетиция, а не работа над песней
        if (Fold(tail).Contains(ClubEventWord, StringComparison.Ordinal))
            return new ParsedRehearsal(true, true, null, null);

        var (title, artist) = SplitTitleArtist(tail);

        return new ParsedRehearsal(true, false, title, artist);
    }

    /// <summary>Нормализация для сопоставления: NFKC, нижний регистр, ё→е, без кавычек, пробелы схлопнуты.</summary>
    public static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var builder = new StringBuilder(value.Length);
        foreach (var c in Unescape(value).Normalize(NormalizationForm.FormKC))
        {
            var mapped = c switch
            {
                '\u0451' or '\u0401' => 'е', // ё, Ё
                '\'' or '\u2019' or '\u2018' or '\u02BC' => '\0', // апостроф просто выкидываем: there's → theres
                '«' or '»' or '"' or '\u201C' or '\u201D' or '„' => ' ',
                _ => c,
            };

            if (mapped != '\0')
                builder.Append(mapped);
        }

        var text = builder.ToString().ToLower(CultureInfo.InvariantCulture);
        text = CollapseSpaces(text);

        return text.Trim(' ', '.', ',', ';', ':', '!', '?', '-', '—', '–', ')', '(');
    }

    private static (string? Title, string? Artist) SplitTitleArtist(string tail)
    {
        if (tail.Length == 0)
            return (null, null);

        foreach (var separator in TitleSeparators)
        {
            var index = tail.IndexOf(separator, StringComparison.Ordinal);
            if (index <= 0)
                continue;

            var title = tail[..index].Trim();
            var artist = tail[(index + separator.Length)..].Trim();

            return (AcceptTitle(title), AcceptArtist(artist));
        }

        return (AcceptTitle(tail), null);
    }

    private static string? AcceptTitle(string? raw)
    {
        var title = Unescape(raw);
        if (string.IsNullOrWhiteSpace(title))
            return null;

        title = title.Trim().Trim('"', '«', '»', '\u201C', '\u201D');

        // «(Илья)», «(оп2)» — пометка человека/варианта, а не название песни
        if (title.Length > 2 && title[0] == '(' && title[^1] == ')')
            return null;

        if (title is "-" or "—" or "–" || title.Length == 0)
            return null;

        return title;
    }

    private static string? AcceptArtist(string? raw)
    {
        var artist = Unescape(raw);
        if (string.IsNullOrWhiteSpace(artist))
            return null;

        artist = artist.Trim().Trim('"', '«', '»', '\u201C', '\u201D').Trim('-', '—', '–', ',', ';', ' ').Trim();

        // «-» (и «-, -») в заголовке значит «артист неизвестен»
        if (artist.Length == 0)
            return null;

        return artist;
    }

    /// <summary>В ICS запятые и точки с запятой экранированы обратным слешем.</summary>
    private static string Unescape(string? raw)
    {
        return raw?.Replace("\\,", ",").Replace("\\;", ";").Replace("\\n", " ").Replace("\\N", " ");
    }

    private static string Clean(string summary)
    {
        var trimmed = Unescape(summary)!.Replace('\u00A0', ' ').Trim();

        // эмодзи и прочие символы в начале («🎸 Репетиция: …») — не часть заголовка,
        // а скобки и пунктуация остаются: по ним отличаем мусорные заголовки вроде «(Илья)».
        // Идём по текстовым элементам: 🎸 — суррогатная пара, по одному char её категорию не взять.
        var elements = StringInfo.GetTextElementEnumerator(trimmed);
        var start = 0;

        while (elements.MoveNext())
        {
            var element = (string)elements.Current;
            if (!IsDecoration(Rune.GetRuneAt(element, 0)))
                break;

            start = elements.ElementIndex + element.Length;
        }

        return trimmed[start..].Trim();
    }

    private static bool IsDecoration(Rune rune)
    {
        if (Rune.IsWhiteSpace(rune))
            return true;

        return Rune.GetUnicodeCategory(rune) is UnicodeCategory.OtherSymbol
            or UnicodeCategory.ModifierSymbol
            or UnicodeCategory.Format
            or UnicodeCategory.OtherNotAssigned;
    }

    private static string Fold(string value)
    {
        return Normalize(value).Replace(" ", string.Empty);
    }

    private static string CollapseSpaces(string value)
    {
        var builder = new StringBuilder(value.Length);
        var previousSpace = false;

        foreach (var c in value)
        {
            if (char.IsWhiteSpace(c))
            {
                if (!previousSpace)
                    builder.Append(' ');

                previousSpace = true;
                continue;
            }

            builder.Append(c);
            previousSpace = false;
        }

        return builder.ToString();
    }
}

/// <summary>Результат разбора заголовка события.</summary>
public sealed record ParsedRehearsal(bool IsRehearsal, bool IsClubEvent, string? Title, string? Artist)
{
    public static ParsedRehearsal NotARehearsal { get; } = new(false, false, null, null);

    /// <summary>Есть ли что сопоставлять с песней.</summary>
    public bool HasSong => IsRehearsal && !IsClubEvent && !string.IsNullOrWhiteSpace(Title);
}
