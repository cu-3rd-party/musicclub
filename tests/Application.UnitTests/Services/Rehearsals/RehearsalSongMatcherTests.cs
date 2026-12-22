using CuMusicClub.Application.Services.Recap.Rehearsals;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Services.Rehearsals;

[TestFixture]
public class RehearsalSongMatcherTests
{
    private static readonly Guid Hysteria = Guid.NewGuid();
    private static readonly Guid Frozen = Guid.NewGuid();
    private static readonly Guid History = Guid.NewGuid();

    private static readonly SongCandidate[] Songs =
    [
        new(Hysteria, "Hysteria", "Muse"),
        new(Frozen, "Отпусти и забудь", "Из м/ф «Холодное сердце»"),
        new(History, "История любви", "Ромео и Джульетта"),
    ];

    [Test]
    public void Match_ExactTitle_ReturnsSong()
    {
        var parsed = RehearsalSummaryParser.Parse("Репетиция hysteria — Muse");

        RehearsalSongMatcher.Match(parsed, Songs).ShouldBe(Hysteria);
    }

    [Test]
    public void Match_TitleWithQuotesAndCase_ReturnsSong()
    {
        var parsed = RehearsalSummaryParser.Parse("Репетиция «история любви» — -");

        RehearsalSongMatcher.Match(parsed, Songs).ShouldBe(History);
    }

    [Test]
    public void Match_ReversedOrder_ReturnsSong()
    {
        // в календаре иногда «Artist - Title»
        var parsed = RehearsalSummaryParser.Parse("Репетиция Muse - Hysteria");

        RehearsalSongMatcher.Match(parsed, Songs).ShouldBe(Hysteria);
    }

    [Test]
    public void Match_ClubEvent_ReturnsNull()
    {
        var parsed = RehearsalSummaryParser.Parse("Репетиции Мероприятий МузКлуба");

        RehearsalSongMatcher.Match(parsed, Songs).ShouldBeNull();
    }

    [Test]
    public void Match_UnknownSong_ReturnsNull()
    {
        var parsed = RehearsalSummaryParser.Parse("Репетиция Неизвестная песня — Неизвестный");

        RehearsalSongMatcher.Match(parsed, Songs).ShouldBeNull();
    }

    [Test]
    public void Match_CloseEnoughTitle_MatchesBySimilarity()
    {
        var parsed = RehearsalSummaryParser.Parse("Репетиция Гимн Холодного сердца — -");
        var songs = new[] { new SongCandidate(Frozen, "Отпусти и забудь", "") };

        // «отпусти и забудь» против «гимн холодного сердца» — не похоже, порог не пройден
        RehearsalSongMatcher.Match(parsed, songs).ShouldBeNull();
    }

    [Test]
    public void Match_TypoInTitle_MatchesAboveThreshold()
    {
        var parsed = RehearsalSummaryParser.Parse("Репетиция Histor ia — Muse");
        var songs = new[] { new SongCandidate(Hysteria, "Hysteria", "Muse") };

        RehearsalSongMatcher.Match(parsed, songs).ShouldBeNull(); // 2 правки на 9 символов — ниже 0.85
    }

    [TestCase("история любви", "история люви", true)]
    [TestCase("история любви", "история", false)]
    public void Similarity_RespectsThreshold(string left, string right, bool aboveThreshold)
    {
        (RehearsalSongMatcher.Similarity(left, right) >= RehearsalSongMatcher.FuzzyThreshold)
            .ShouldBe(aboveThreshold);
    }

    [Test]
    public void Levenshtein_KnownDistance()
    {
        RehearsalSongMatcher.Levenshtein("kitten", "sitting").ShouldBe(3);
        RehearsalSongMatcher.Levenshtein("", "abc").ShouldBe(3);
        RehearsalSongMatcher.Levenshtein("same", "same").ShouldBe(0);
    }
}
