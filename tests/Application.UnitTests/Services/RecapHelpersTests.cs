using CuMusicClub.Application.Services.Recap;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Services;

/// <summary>Чистые функции рекапа: название роли и округление перцентиля.</summary>
[TestFixture]
public class RecapHelpersTests
{
    [TestCase("вокал", "Вокал")]
    [TestCase("бас-гитара", "Бас-гитара")]
    [TestCase("  гитара ", "Гитара")]
    [TestCase("", "")]
    public void DisplayName_CapitalizesFirstLetter(string role, string expected)
    {
        RecapRoles.DisplayName(role).ShouldBe(expected);
    }

    [Test]
    public void TopPercent_RoundsUpToFivePercent()
    {
        // 1 из 78 участников → топ-5%, а не «топ-1.3%»
        RecapRank.TopPercent(30, Enumerable.Repeat(1, 77).Append(30)).ShouldBe(5);
        // 3 песни из 3, 2, 1 → первый из трёх → 35%
        RecapRank.TopPercent(3, [3, 2, 1]).ShouldBe(35);
        // последний из трёх → 100%
        RecapRank.TopPercent(1, [3, 2, 1]).ShouldBe(100);
        // нет песен или нет участников — перцентиля нет
        RecapRank.TopPercent(0, [3, 2, 1]).ShouldBeNull();
        RecapRank.TopPercent(5, []).ShouldBeNull();
    }
}
