using CuMusicClub.Application.Services.Song;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Services.Song;

[TestFixture]
public class RoleRelevanceTests
{
    [TestCase("Барабаны", "барабан")]
    [TestCase(" БАРАБАНЫ ", "барабан")]
    [TestCase("Ударные", "ударн")]
    [TestCase("Бас-гитара", "бас гитар")]
    [TestCase("Клавишные!", "клавишн")]
    [TestCase("DJ!", "dj")]
    public void Normalize_IgnoresCaseAndPunctuation(string source, string expected)
    {
        RoleRelevance.Normalize(source).ShouldBe(expected);
    }

    [Test]
    public void Normalize_ReplacesYoWithYe()
    {
        RoleRelevance.Normalize("Актёр").ShouldBe("актер");
    }

    [Test]
    public void Normalize_EmptyRole_ReturnsEmptyString()
    {
        RoleRelevance.Normalize(null).ShouldBeEmpty();
        RoleRelevance.Normalize("   ").ShouldBeEmpty();
    }

    [TestCase("Барабаны", "барабаны")]
    [TestCase("Барабаны", "Ударные")]
    [TestCase("Барабаны", "Drums")]
    [TestCase("Ударные", "Drum")]
    [TestCase("Бас", "Бас-гитара")]
    [TestCase("Гитара", "Электрогитара")]
    [TestCase("Гитара", "Лид-гитара")]
    [TestCase("Вокал", "Вокалистка")]
    [TestCase("Вокал", "Vocals")]
    [TestCase("Клавиши", "Клавишные")]
    [TestCase("Клавиши", "Синтезатор")]
    [TestCase("Синтезатор", "Пианино")]
    public void AreRelated_TrueForSameRoleWrittenDifferently(string left, string right)
    {
        RoleRelevance.AreRelated(left, right).ShouldBeTrue();
    }

    [TestCase("Барабаны", "Гитара")]
    [TestCase("Барабаны", "Бас-гитара")]
    [TestCase("Вокал", "Клавиши")]
    [TestCase("Саксофон", "Труба")]
    [TestCase("Барабаны", null)]
    [TestCase(null, "Гитара")]
    [TestCase("", "Гитара")]
    public void AreRelated_FalseForDifferentRoles(string? left, string? right)
    {
        RoleRelevance.AreRelated(left, right).ShouldBeFalse();
    }

    [Test]
    public void SelectRelevantTitles_SplitsExactAndRelated()
    {
        var (exact, related) = RoleRelevance.SelectRelevantTitles("Барабаны",
            ["Барабаны", "барабаны", "Ударные", "Перкуссия", "Гитара", "Вокал"]);

        exact.ShouldBe(["Барабаны", "барабаны"], ignoreOrder: true);
        related.ShouldBe(["Ударные", "Перкуссия"], ignoreOrder: true);
    }

    [Test]
    public void SelectRelevantTitles_UnknownRole_ReturnsOnlyExactMatches()
    {
        var (exact, related) = RoleRelevance.SelectRelevantTitles("Стихи", ["Стихи", "Гитара", "Вокал"]);

        exact.ShouldBe(["Стихи"]);
        related.ShouldBeEmpty();
    }

    [Test]
    public void SelectRelevantTitles_EmptyTarget_ReturnsNothing()
    {
        var (exact, related) = RoleRelevance.SelectRelevantTitles(null, ["Гитара"]);

        exact.ShouldBeEmpty();
        related.ShouldBeEmpty();
    }

    [Test]
    public void SelectRelevantTitles_KeepsOriginalSpelling()
    {
        var (exact, _) = RoleRelevance.SelectRelevantTitles("барабаны", ["БАРАБАНЫ"]);

        exact.ShouldBe(["БАРАБАНЫ"]);
    }
}
