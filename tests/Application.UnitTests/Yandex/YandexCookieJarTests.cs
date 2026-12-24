using CuMusicClub.Infrastructure.Yandex;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Yandex;

[TestFixture]
[TestOf(typeof(YandexCookieJar))]
public class YandexCookieJarTests
{
    private static readonly Uri Passport = new("https://passport.yandex.ru/auth/update?retpath=x");
    private static readonly Uri Calendar = new("https://calendar.yandex.ru/");

    [Test]
    public void ParseSetCookie_ReadsAttributes()
    {
        // Дата в будущем с запасом: раньше здесь стояло 2026-12-23, и тест начал падать в тот же день
        var cookie = YandexCookieJar.ParseSetCookie(
            "Session_id=abc; Domain=.yandex.ru; Path=/; Expires=Tue, 01 Jan 2030 10:00:00 GMT; Secure; HttpOnly",
            Passport);

        cookie.ShouldNotBeNull();
        cookie.Name.ShouldBe("Session_id");
        cookie.Value.ShouldBe("abc");
        cookie.Domain.ShouldBe(".yandex.ru");
        cookie.Path.ShouldBe("/");
        cookie.Secure.ShouldBeTrue();
        cookie.Expires.ShouldBe(new DateTime(2030, 1, 1, 10, 0, 0, DateTimeKind.Utc));
        cookie.Expired.ShouldBeFalse();
    }

    [Test]
    public void ParseSetCookie_WithoutDomain_StaysOnRequestHost()
    {
        var cookie = YandexCookieJar.ParseSetCookie("lah=1; Path=/", Passport);

        cookie.ShouldNotBeNull();
        cookie!.Domain.ShouldBe("passport.yandex.ru");
    }

    [Test]
    public void ParseSetCookie_ExpiresInPast_IsExpired()
    {
        var cookie = YandexCookieJar.ParseSetCookie(
            "crookie=; Domain=.yandex.ru; Path=/; Expires=Thu, 01 Jan 1970 00:00:01 GMT", Passport);

        cookie.ShouldNotBeNull();
        cookie!.Expired.ShouldBeTrue();
    }

    [TestCase("")]
    [TestCase("no-equals-sign")]
    [TestCase("=value")]
    [TestCase("$Version=1")]
    public void ParseSetCookie_Garbage_ReturnsNull(string header)
    {
        YandexCookieJar.ParseSetCookie(header, Passport).ShouldBeNull();
    }

    [Test]
    public void ApplySetCookies_AcrossHops_AddsAndReplacesEveryCookie()
    {
        var jar = YandexCookieJar.FromCookieFile("yandexuid=u1; Session_id=old");

        // Первый хоп: паспорт отдаёт session-cookies
        jar.ApplySetCookies(Passport, [
            "Session_id=new; Domain=.yandex.ru; Path=/; Secure",
            "sessionid2=s2; Domain=.yandex.ru; Path=/"
        ]);
        // Второй хоп: календарь/паспорт докидывают антибот-куку
        jar.ApplySetCookies(Calendar, ["_yasc=y1; Domain=.yandex.ru; Path=/"]);

        jar.GetValue("Session_id").ShouldBe("new");
        jar.GetValue("sessionid2").ShouldBe("s2");
        jar.HasCookie("_yasc").ShouldBeTrue();
        jar.HasCookie("yandexuid").ShouldBeTrue();

        var header = jar.GetCookieHeader(Calendar);
        header.ShouldContain("Session_id=new");
        header.ShouldContain("sessionid2=s2");
        header.ShouldContain("_yasc=y1");
        header.ShouldContain("yandexuid=u1");
        header.ShouldNotContain("Session_id=old");
    }

    [Test]
    public void ApplySetCookies_ExpiredCookie_RemovesItFromContainer()
    {
        var jar = YandexCookieJar.FromCookieFile("yandexuid=u1; crookie=1; Session_id=old");

        jar.ApplySetCookies(Passport, ["crookie=; Domain=.yandex.ru; Path=/; Expires=Thu, 01 Jan 1970 00:00:01 GMT"]);

        jar.HasCookie("crookie").ShouldBeFalse();
        jar.ToCookieFile().ShouldNotContain("crookie");
        jar.HasCookie("yandexuid").ShouldBeTrue();
    }

    [Test]
    public void ApplySetCookies_MaxAgeZero_RemovesItFromContainer()
    {
        var jar = YandexCookieJar.FromCookieFile("crookie=1");

        jar.ApplySetCookies(Passport, ["crookie=; Max-Age=0; Path=/"]);

        jar.HasCookie("crookie").ShouldBeFalse();
    }

    [Test]
    public void ToCookieFile_KeepsCookiesTheResponseDidNotTouch()
    {
        var jar = YandexCookieJar.FromCookieFile("yandexuid=u1; _yasc=old; Session_id=old");

        jar.ApplySetCookies(Passport, [
            "Session_id=new; Domain=.yandex.ru; Path=/",
            "yandex_login=test-user; Domain=.yandex.ru; Path=/"
        ]);

        var file = jar.ToCookieFile();
        file.ShouldContain("yandexuid=u1");
        file.ShouldContain("_yasc=old");
        file.ShouldContain("Session_id=new");
        file.ShouldContain("yandex_login=test-user");
        file.ShouldNotContain("Session_id=old");
    }

    [Test]
    public void ToCookieFile_DuplicateName_KeepsSingleFreshestValue()
    {
        var jar = YandexCookieJar.FromCookieFile("Session_id=old");
        jar.ApplySetCookies(Passport, [
            "Session_id=new; Domain=.passport.yandex.ru; Path=/",
            "_yasc=host; Domain=.passport.yandex.ru; Path=/",
            "_yasc=common; Domain=.yandex.ru; Path=/"
        ]);

        var pairs = jar.ToCookieFile().Split("; ", StringSplitOptions.RemoveEmptyEntries);
        pairs.Count(p => p.StartsWith("Session_id=", StringComparison.Ordinal)).ShouldBe(1);
        jar.ToCookieFile().ShouldContain("Session_id=new");
        pairs.Count(p => p.StartsWith("_yasc=", StringComparison.Ordinal)).ShouldBe(1);
        jar.ToCookieFile().ShouldContain("_yasc=common");
    }

    [Test]
    public void ToCookieFile_RoundTrip_KeepsSamePairs()
    {
        var jar = YandexCookieJar.FromCookieFile("yandexuid=u1; Session_id=s; sessionid2=s2; yandex_login=who");
        var file = jar.ToCookieFile();

        var restored = YandexCookieJar.FromCookieFile(file);

        restored.GetValue("yandexuid").ShouldBe("u1");
        restored.GetValue("Session_id").ShouldBe("s");
        restored.GetValue("sessionid2").ShouldBe("s2");
        restored.GetValue("yandex_login").ShouldBe("who");
        restored.ToCookieFile().ShouldBe(file);
    }

    [Test]
    public void FromCookieFile_LastDuplicateWins_AndGarbageSkipped()
    {
        var jar = YandexCookieJar.FromCookieFile("Session_id=first; broken; =nonsense; Session_id=second");

        jar.GetValue("Session_id").ShouldBe("second");
        jar.ToCookieFile().ShouldBe("Session_id=second");
    }

    [Test]
    public void ToCookieFile_SkipsNonYandexDomains()
    {
        var jar = YandexCookieJar.FromCookieFile("Session_id=s");
        jar.ApplySetCookies(new Uri("https://example.com/"), ["foreign=1; Path=/"]);

        jar.HasCookie("foreign").ShouldBeTrue();
        jar.ToCookieFile().ShouldNotContain("foreign");
    }

    [Test]
    public void FromCookieFile_RealYandexSetKeepsSessionId_DespiteDefaultPerDomainCapacityOf20()
    {
        // Живой набор Яндекса — около 30 cookies на одном домене, дефолтный CookieContainer держит 20
        // и вытесняет Session_id: сессия после сохранения файла «умирала» без возможности продления
        var pairs = Enumerable.Range(0, 29).Select(i => $"extra{i:D2}=v{i}").ToList();
        pairs.Insert(3, "Session_id=3:1798146755.5.0.1765451757152:_zDAVQ:ed7d.1.2:1|1130000069820670.-1");
        pairs.Insert(4, "sessionid2=3:1798146755.5.0.1765451757152:_zDAVQ:ed7d.1.2:1|1130000069820670.-1");
        pairs.Insert(5, "L=YSxIREIAcml4BX5GVFh+YHVkXF9EQVRRPRYQZChTNzA9PnM3JQAZISQFOSgJOA0XGx4gQhkhNypHCAw=.");

        var jar = YandexCookieJar.FromCookieFile(string.Join("; ", pairs));

        jar.HasCookie("Session_id").ShouldBeTrue();
        jar.HasCookie("sessionid2").ShouldBeTrue();
        jar.HasCookie("L").ShouldBeTrue();
        jar.ToCookieFile().Split("; ").Length.ShouldBe(32);
    }
}
