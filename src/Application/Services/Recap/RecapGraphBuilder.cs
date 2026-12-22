using CuMusicClub.Domain.Abstractions;

namespace CuMusicClub.Application.Services.Recap;

/// <summary>
/// Сборка графа людей клуба из готовых строк репозитория. Пары и веса считает SQL
/// (count distinct по песням года), здесь — только дедупликация, нормализация пар и отсечение
/// графа до читаемого размера: никаких вложенных циклов по людям.
/// </summary>
public static class RecapGraphBuilder
{
    /// <summary>
    /// Потолок узлов. В клубе около 80 человек — все проходят; на сотнях участников
    /// граф берём по числу песен: он всё равно не читается, а рендерится дорого.
    /// </summary>
    public const int MaxNodes = 120;

    /// <summary>Потолок рёбер на случай, если клуб вырастет: сильнейшие связи остаются первыми.</summary>
    public const int MaxLinks = 4000;

    public static RecapPeopleGraphDto Build(IReadOnlyList<RecapGraphNode> nodes, IReadOnlyList<RecapGraphLink> links)
    {
        // Люди без песен года в графе не нужны: узел без связей — просто точка.
        var kept = nodes
            .Where(n => n.Songs > 0)
            .GroupBy(n => n.UserId)
            .Select(g => g.First())
            .OrderByDescending(n => n.Songs)
            .ThenBy(n => n.DisplayName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(n => n.UserId)
            .Take(MaxNodes)
            .ToList();

        var allowed = kept.Select(n => n.UserId).ToHashSet();

        // Пара хранится один раз и в порядке source < target (порядок строковый, как в JSON).
        // Вес одинаковой пары берём максимумом: повтор строки — это та же песня, а не новая,
        // складывать нельзя, иначе одна общая песня посчиталась бы дважды.
        var edges = new Dictionary<(string Source, string Target), int>();
        foreach (var link in links)
        {
            if (link.UserA == link.UserB) continue;
            if (!allowed.Contains(link.UserA) || !allowed.Contains(link.UserB)) continue;

            var (source, target) = Normalize(link.UserA, link.UserB);
            var key = (source, target);
            edges[key] = edges.TryGetValue(key, out var weight)
                ? Math.Max(weight, link.Weight)
                : link.Weight;
        }

        var nodeDtos = kept
            .Select(n => new RecapPeopleNodeDto(
                n.UserId.ToString(),
                n.DisplayName,
                string.IsNullOrWhiteSpace(n.AvatarUrl) ? null : n.AvatarUrl,
                n.Songs))
            .ToList();

        var linkDtos = edges
            .Where(e => e.Value > 0)
            .Select(e => new RecapPeopleLinkDto(e.Key.Source, e.Key.Target, e.Value))
            .OrderByDescending(l => l.Weight)
            .ThenBy(l => l.Source, StringComparer.Ordinal)
            .ThenBy(l => l.Target, StringComparer.Ordinal)
            .Take(MaxLinks)
            .ToList();

        return new RecapPeopleGraphDto(nodeDtos, linkDtos);
    }

    /// <summary>Пара в каноническом порядке: <c>source &lt; target</c> по строке (порядковое сравнение).</summary>
    private static (string Source, string Target) Normalize(Guid userA, Guid userB)
    {
        var a = userA.ToString();
        var b = userB.ToString();

        return string.CompareOrdinal(a, b) <= 0 ? (a, b) : (b, a);
    }
}
