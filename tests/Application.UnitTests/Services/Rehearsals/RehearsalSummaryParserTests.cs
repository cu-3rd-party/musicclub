using CuMusicClub.Application.Services.Recap.Rehearsals;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Services.Rehearsals;

[TestFixture]
public class RehearsalSummaryParserTests
{
    [TestCase("🎸 Репетиция: Un poco loco (Spanish Version) — Coco", "Un poco loco (Spanish Version)", "Coco")]
    [TestCase("Репетиция Hysteria — Muse", "Hysteria", "Muse")]
    [TestCase("Репетиция фрирен — op2", "фрирен", "op2")]
    [TestCase("Репетиция: Money\\, Money\\, Money — ABBA", "Money, Money, Money", "ABBA")]
    [TestCase("Репетиция Song 2 — Blur", "Song 2", "Blur")]
    [TestCase("Репетиция «История любви» — -, -", "История любви", null)]
    public void Parse_RehearsalTitle_ReturnsSongAndArtist(string summary, string title, string? artist)
    {
        var parsed = RehearsalSummaryParser.Parse(summary);

        parsed.IsRehearsal.ShouldBeTrue();
        parsed.IsClubEvent.ShouldBeFalse();
        parsed.Title.ShouldBe(title);
        parsed.Artist.ShouldBe(artist);
    }

    [TestCase("Репетиция мероприятий МузКлуба — -")]
    [TestCase("Репетиции Мероприятий МузКлуба")]
    public void Parse_ClubMeeting_IsClubEventWithoutSong(string summary)
    {
        var parsed = RehearsalSummaryParser.Parse(summary);

        parsed.IsRehearsal.ShouldBeTrue();
        parsed.IsClubEvent.ShouldBeTrue();
        parsed.Title.ShouldBeNull();
        parsed.HasSong.ShouldBeFalse();
    }

    [TestCase("BUSY")]
    [TestCase("SLOT")]
    [TestCase("busy")]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase(null)]
    public void Parse_RoomBusyMarkers_AreNotRehearsals(string? summary)
    {
        RehearsalSummaryParser.Parse(summary).IsRehearsal.ShouldBeFalse();
    }

    [TestCase("Запись No Surprises")]
    [TestCase("Концерт клуба")]
    public void Parse_ForeignEvents_AreNotRehearsals(string summary)
    {
        RehearsalSummaryParser.Parse(summary).IsRehearsal.ShouldBeFalse();
    }

    [Test]
    public void Parse_ParenthesisedName_HasNoTitle()
    {
        var parsed = RehearsalSummaryParser.Parse("Репетиция (Илья)");

        parsed.IsRehearsal.ShouldBeTrue();
        parsed.Title.ShouldBeNull();
    }

    [Test]
    public void Parse_JunkTitle_DoesNotThrow()
    {
        var parsed = RehearsalSummaryParser.Parse("Репетиция песн бенгера");

        parsed.IsRehearsal.ShouldBeTrue();
        parsed.Title.ShouldBe("песн бенгера");
    }

    [TestCase("«Money, Money, Money»", "money, money, money")]
    [TestCase("There\u2019s nothing holding me back", "theres nothing holding me back")]
    [TestCase("  Ёлка   Прованс  ", "елка прованс")]
    [TestCase("Money\\, Money", "money, money")]
    [TestCase("ＦＵＬＬ　ＷＩＤＴＨ", "full width")]
    public void Normalize_FoldsCaseQuotesAndSpaces(string raw, string expected)
    {
        RehearsalSummaryParser.Normalize(raw).ShouldBe(expected);
    }
}
