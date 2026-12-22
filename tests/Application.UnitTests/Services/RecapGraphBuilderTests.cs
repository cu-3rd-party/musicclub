using CuMusicClub.Application.Services.Recap;
using CuMusicClub.Domain.Abstractions;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Services;

/// <summary>
/// Граф людей клуба: пары не дублируются, вес — по разным песням, self-loop и люди без песен отсекаются.
/// Числа песен и веса приходят из SQL уже готовыми — здесь проверяем сборку и нормализацию.
/// </summary>
[TestFixture]
public class RecapGraphBuilderTests
{
    private static readonly Guid Anya = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Borya = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Vera = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid Gosha = Guid.Parse("44444444-4444-4444-4444-444444444444");

    [Test]
    public void Build_KeepsOneEdgePerPair()
    {
        // Одна и та же пара пришла дважды (например, из двух полугодий): ребро одно,
        // вес — максимум, иначе общая песня посчиталась бы дважды.
        var graph = RecapGraphBuilder.Build(
            [Node(Anya, "Аня", 3), Node(Borya, "Боря", 2)],
            [Link(Anya, Borya, 2), Link(Borya, Anya, 2)]);

        graph.Links.Count.ShouldBe(1);
        graph.Links.Single().Weight.ShouldBe(2);
    }

    [Test]
    public void Build_WeightIsNumberOfDistinctSharedSongs()
    {
        // Вес приходит из count(DISTINCT song) по SQL и не пересчитывается построчно.
        var graph = RecapGraphBuilder.Build(
            [Node(Anya, "Аня", 3), Node(Borya, "Боря", 3)],
            [Link(Anya, Borya, 3)]);

        graph.Links.Single().Weight.ShouldBe(3);
    }

    [Test]
    public void Build_DropsZeroWeightLinks()
    {
        var graph = RecapGraphBuilder.Build(
            [Node(Anya, "Аня", 1), Node(Borya, "Боря", 1)],
            [Link(Anya, Borya, 0)]);

        graph.Links.ShouldBeEmpty();
    }

    [Test]
    public void Build_SkipsSelfLoops()
    {
        var graph = RecapGraphBuilder.Build(
            [Node(Anya, "Аня", 1), Node(Borya, "Боря", 1)],
            [Link(Anya, Anya, 5), Link(Anya, Borya, 1)]);

        graph.Links.Count.ShouldBe(1);
        graph.Links.Single().Source.ShouldNotBe(graph.Links.Single().Target);
    }

    [Test]
    public void Build_NormalizesPairsSoSourceIsLessThanTarget()
    {
        var graph = RecapGraphBuilder.Build(
            [Node(Anya, "Аня", 1), Node(Borya, "Боря", 1)],
            [Link(Borya, Anya, 1)]);

        var link = graph.Links.Single();
        string.CompareOrdinal(link.Source, link.Target).ShouldBeLessThan(0);
        link.Source.ShouldBe(Anya.ToString());
        link.Target.ShouldBe(Borya.ToString());
    }

    [Test]
    public void Build_EmptyYear_ReturnsEmptyGraph()
    {
        var graph = RecapGraphBuilder.Build([], []);

        graph.Nodes.ShouldBeEmpty();
        graph.Links.ShouldBeEmpty();
    }

    [Test]
    public void Build_KeepsNodeWithoutAvatar()
    {
        var graph = RecapGraphBuilder.Build(
            [Node(Anya, "Аня", 2, avatarUrl: null), Node(Borya, "Боря", 1, avatarUrl: "  "), Node(Vera, "Вера", 1, avatarUrl: "/files/vera.png")],
            []);

        graph.Nodes.Select(n => n.Name).ShouldBe(["Аня", "Боря", "Вера"]);
        graph.Nodes.Single(n => n.Name == "Аня").AvatarUrl.ShouldBeNull();
        graph.Nodes.Single(n => n.Name == "Боря").AvatarUrl.ShouldBeNull();
        graph.Nodes.Single(n => n.Name == "Вера").AvatarUrl.ShouldBe("/files/vera.png");
    }

    [Test]
    public void Build_SkipsPeopleWithoutSongs()
    {
        // Узел без песен года — точка без связей; в граф такие не попадают.
        var graph = RecapGraphBuilder.Build(
            [Node(Anya, "Аня", 2), Node(Gosha, "Гоша", 0)],
            [Link(Anya, Gosha, 1)]);

        graph.Nodes.Select(n => n.Name).ShouldBe(["Аня"]);
        graph.Links.ShouldBeEmpty();
    }

    [Test]
    public void Build_SkipsLinksToNodesOutsideGraph()
    {
        var graph = RecapGraphBuilder.Build(
            [Node(Anya, "Аня", 2), Node(Borya, "Боря", 2)],
            [Link(Anya, Gosha, 1), Link(Anya, Borya, 1)]);

        graph.Links.Count.ShouldBe(1);
        graph.Links.Single().Target.ShouldBe(Borya.ToString());
    }

    [Test]
    public void Build_CapsNodesBySongCount()
    {
        // За потолком остаются люди с большим числом песен, связи на отсечённых не утекают.
        var nodes = Enumerable.Range(0, RecapGraphBuilder.MaxNodes + 10)
            .Select(i => new RecapGraphNode(Guid.Parse($"00000000-0000-0000-0000-{i:x12}"), $"Человек {i}", null, i))
            .ToList();
        var links = new List<RecapGraphLink>
        {
            // связь с отсечённым узлом (песен 0) в граф не попадает
            new(nodes[0].UserId, nodes[^1].UserId, 1),
        };

        var graph = RecapGraphBuilder.Build(nodes, links);

        graph.Nodes.Count.ShouldBe(RecapGraphBuilder.MaxNodes);
        // верхушка — люди с большим числом песен (индексы с конца)
        graph.Nodes.ShouldAllBe(n => n.Songs > 9);
        graph.Links.ShouldBeEmpty();
    }

    private static RecapGraphNode Node(Guid id, string name, int songs, string? avatarUrl = null)
    {
        return new RecapGraphNode(id, name, avatarUrl, songs);
    }

    private static RecapGraphLink Link(Guid a, Guid b, int weight)
    {
        return new RecapGraphLink(a, b, weight);
    }
}
