using CuMusicClub.Application.Common.Options;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Common;

[TestFixture]
[TestOf(typeof(RecapOptions))]
public class RecapOptionsTests
{
    [Test]
    public void ParseAllowedUserNames_SplitsCsvAndTrimsEntries()
    {
        RecapOptions.ParseAllowedUserNames(" a, b ").ShouldBe(["a", "b"]);
    }

    [Test]
    public void ParseAllowedUserNames_DropsEmptyEntries()
    {
        RecapOptions.ParseAllowedUserNames("a,, b,").ShouldBe(["a", "b"]);
    }

    [Test]
    public void ParseAllowedUserNames_EmptyString_MeansNoRestrictions()
    {
        RecapOptions.ParseAllowedUserNames("").ShouldBeEmpty();
        RecapOptions.ParseAllowedUserNames(null).ShouldBeEmpty();
    }

    [Test]
    public void IsAllowed_DefaultOptions_AllowsOnlyOwner()
    {
        var options = new RecapOptions();

        options.AllowedUserNames.ShouldBe([RecapOptions.DefaultAllowedUserName]);
        options.IsAllowed("igamamaev").ShouldBeTrue();
        options.IsAllowed("IGAMAMAEV").ShouldBeTrue();
        options.IsAllowed("newbie").ShouldBeFalse();
        options.IsAllowed(null).ShouldBeFalse();
    }

    [Test]
    public void IsAllowed_EmptyList_AllowsEveryone()
    {
        var options = new RecapOptions { AllowedUserNames = [] };

        options.IsAllowed("newbie").ShouldBeTrue();
        options.IsAllowed(null).ShouldBeTrue();
    }
}
