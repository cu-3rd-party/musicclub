using CuMusicClub.Application.Common;
using CuMusicClub.Application.Common.Options;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Common;

[TestFixture]
[TestOf(typeof(TelegramMiniAppLinks))]
public class TelegramMiniAppLinksTests
{
    private static TelegramOptions Options(string username, string shortName) => new()
    {
        BotUsername = username,
        MiniAppShortName = shortName,
    };

    [TestCase("cumusicclubbot", "club", null, "https://t.me/cumusicclubbot/club")]
    [TestCase("cumusicclubbot", "club", "song_42", "https://t.me/cumusicclubbot/club?startapp=song_42")]
    [TestCase("@cumusicclubbot", "/club/", "song_42", "https://t.me/cumusicclubbot/club?startapp=song_42")]
    public void BuildsDeepLink(string username, string shortName, string? startParam, string expected)
    {
        TelegramMiniAppLinks
            .Build(Options(username, shortName), startParam)
            .ShouldBe(expected);
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("@")]
    public void NoUsername_ReturnsEmpty(string username)
    {
        TelegramMiniAppLinks
            .Build(Options(username, "club"), "song_42")
            .ShouldBeEmpty();
    }

    // Без короткого имени мини-аппки deep-link не собрать — шлём прежнюю ссылку на сайт
    [TestCase("")]
    [TestCase("  ")]
    [TestCase("/")]
    public void NoShortName_ReturnsEmpty(string shortName)
    {
        TelegramMiniAppLinks
            .Build(Options("cumusicclubbot", shortName), "song_42")
            .ShouldBeEmpty();
    }
}
