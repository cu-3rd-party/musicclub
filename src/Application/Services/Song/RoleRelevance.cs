using System.Text;

namespace CuMusicClub.Application.Services.Song;

/// <summary>
/// Сопоставление названий ролей. Роль песни — свободный текст («Барабаны», «барабаны», «Ударные», «Drums»),
/// а роли человека лежат в профиле (<c>role_title</c>) и в истории участий (<c>song_role</c>).
/// Поэтому сравнение идёт по нормализованным формам: регистр, ё/е, пунктуация, число и синонимы.
/// </summary>
public static class RoleRelevance
{
    /// <summary>
    /// Группы синонимов: внутри группы роли считаются похожими. Порядок групп не важен,
    /// важно лишь то, что каждая группа — это один музыкальный «слот».
    /// </summary>
    private static readonly string[][] SynonymGroups =
    [
        // барабаны и перкуссия
        [
            "барабаны", "барабан", "барабанщик", "ударные", "ударник", "драм", "драмер", "драммер",
            "drum", "drums", "drummer", "перкуссия", "percussion", "кахон", "кайон", "тарелки", "тамбурин",
            "ксилофон", "вибрафон",
        ],
        // бас
        ["бас", "бас-гитара", "басгитара", "басист", "bass", "bassist", "контрабас", "контрабасист"],
        // гитара
        [
            "гитара", "гитарист", "гитаристка", "электрогитара", "акустическая гитара", "ритм-гитара",
            "лид-гитара", "соло-гитара", "guitar", "guitarist", "electric guitar", "acoustic guitar",
            "lead guitar", "rhythm guitar",
        ],
        // вокал
        [
            "вокал", "вокалист", "вокалистка", "голос", "основной вокал", "ведущий вокал", "бэк-вокал",
            "бэквокал", "подпевка", "vocal", "vocals", "vocalist", "singer", "backing vocals",
        ],
        // клавишные
        [
            "клавиши", "клавишные", "клавишник", "синтезатор", "синт", "пианино", "фортепиано", "рояль",
            "piano", "keys", "keyboard", "keyboards", "synth", "synthesizer",
        ],
        // духовые
        ["флейта", "flute", "духовые", "духовой"],
        ["саксофон", "sax", "saxophone", "духовые", "духовой"],
        ["кларнет", "clarinet", "духовые", "духовой"],
        ["труба", "трубач", "trumpet", "духовые", "духовой"],
        ["тромбон", "trombone", "духовые", "духовой"],
        ["валторна", "horn", "духовые", "духовой"],
        ["гобой", "фагот", "oboe", "bassoon", "духовые", "духовой"],
        // струнные
        ["скрипка", "скрипач", "violin", "струнные", "струнный"],
        ["альт", "viola", "струнные", "струнный"],
        ["виолончель", "виолончелист", "cello", "струнные", "струнный"],
        ["арфа", "harp"],
        ["мандолина", "банджо", "укулеле", "mandolin", "banjo", "ukulele"],
        // народные клавишно-духовые
        ["аккордеон", "баян", "гармонь", "accordion"],
        // электроника
        ["dj", "диджей", "сэмплер", "семплер", "sampler", "электроника", "битмейкер", "beatmaker"],
        ["продюсер", "саундпродюсер", "producer", "sound producer"],
    ];

    private static readonly string[] PluralEndings =
    [
        "ами", "ями", "ов", "ев", "ей", "ах", "ях", "ые", "ие", "ой", "ый", "ая", "ое",
        "ы", "и", "а", "я", "е", "у", "ю", "о",
    ];

    private static readonly Lazy<IReadOnlyList<(string[] Tokens, int Group)>> AliasIndex =
        new(BuildAliasIndex, LazyThreadSafetyMode.ExecutionAndPublication);

    /// <summary>
    /// Нормализованная форма названия роли: нижний регистр, ё→е, без пунктуации, в единственном числе.
    /// Пустая строка — роли нет.
    /// </summary>
    public static string Normalize(string? role)
    {
        var tokens = Tokenize(role);
        return tokens.Length == 0 ? string.Empty : string.Join(' ', tokens);
    }

    /// <summary>
    /// Похожи ли две роли: либо совпадают нормализованные формы, либо они попадают в одну группу синонимов.
    /// </summary>
    public static bool AreRelated(string? left, string? right)
    {
        var normalizedLeft = Normalize(left);
        var normalizedRight = Normalize(right);
        if (normalizedLeft.Length == 0 || normalizedRight.Length == 0) return false;
        if (string.Equals(normalizedLeft, normalizedRight, StringComparison.Ordinal)) return true;

        var leftCategories = CategoriesOf(left);
        if (leftCategories.Count == 0) return false;

        return CategoriesOf(right).Overlaps(leftCategories);
    }

    /// <summary>
    /// Разбивает известные названия ролей на точные совпадения с целевой ролью и похожие.
    /// Возвращаются исходные строки — по ним потом идёт подсчёт в SQL.
    /// </summary>
    public static (IReadOnlyList<string> Exact, IReadOnlyList<string> Related) SelectRelevantTitles(
        string? targetRole,
        IEnumerable<string> knownTitles)
    {
        var exact = new List<string>();
        var related = new List<string>();

        var normalizedTarget = Normalize(targetRole);
        if (normalizedTarget.Length == 0) return (exact, related);

        var targetCategories = CategoriesOf(targetRole);

        foreach (var title in knownTitles)
        {
            var normalizedTitle = Normalize(title);
            if (normalizedTitle.Length == 0) continue;

            if (string.Equals(normalizedTitle, normalizedTarget, StringComparison.Ordinal))
            {
                exact.Add(title);
                continue;
            }

            if (targetCategories.Count > 0 && CategoriesOf(title).Overlaps(targetCategories)) related.Add(title);
        }

        return (exact, related);
    }

    /// <summary>Номера групп синонимов, к которым относится роль.</summary>
    private static HashSet<int> CategoriesOf(string? role)
    {
        var categories = new HashSet<int>();
        var tokens = Tokenize(role);
        if (tokens.Length == 0) return categories;

        foreach (var (aliasTokens, group) in AliasIndex.Value)
            if (ContainsSequence(tokens, aliasTokens))
                categories.Add(group);

        return categories;
    }

    private static string[] Tokenize(string? role)
    {
        if (string.IsNullOrWhiteSpace(role)) return [];

        var builder = new StringBuilder(role.Length);
        foreach (var ch in role.Trim().ToLowerInvariant().Replace('ё', 'е'))
            builder.Append(char.IsLetterOrDigit(ch) ? ch : ' ');

        return builder
            .ToString()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(Singularize)
            .Where(token => token.Length > 0)
            .ToArray();
    }

    /// <summary>Грубое приведение к единственному числу: «барабаны» → «барабан», «ударные» → «ударн».</summary>
    private static string Singularize(string token)
    {
        if (token.Length < 4) return token;

        foreach (var ending in PluralEndings)
        {
            if (token.Length - ending.Length < 3) continue;
            if (!token.EndsWith(ending, StringComparison.Ordinal)) continue;
            return token[..^ending.Length];
        }

        return token;
    }

    /// <summary>Встречается ли последовательность токенов алиаса в токенах роли целиком.</summary>
    private static bool ContainsSequence(string[] tokens, string[] sequence)
    {
        if (sequence.Length == 0 || sequence.Length > tokens.Length) return false;

        for (var start = 0; start <= tokens.Length - sequence.Length; start++)
        {
            var matched = true;
            for (var offset = 0; offset < sequence.Length; offset++)
            {
                if (tokens[start + offset] == sequence[offset]) continue;
                matched = false;
                break;
            }

            if (matched) return true;
        }

        return false;
    }

    private static IReadOnlyList<(string[] Tokens, int Group)> BuildAliasIndex()
    {
        var index = new List<(string[] Tokens, int Group)>();
        for (var group = 0; group < SynonymGroups.Length; group++)
            foreach (var alias in SynonymGroups[group])
            {
                var tokens = Tokenize(alias);
                if (tokens.Length > 0) index.Add((tokens, group));
            }

        return index;
    }
}
