using CuMusicClub.Application.Services.Avatars;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Avatars;

[TestFixture]
public class AvatarHostPolicyTests
{
    [TestCase("https://t.me/i/userpic/320/hash.svg")]
    [TestCase("https://telegram.org/img/t_logo.png")]
    [TestCase("https://telesco.pe/file/x.jpg")]
    [TestCase("https://cdn4.telesco.pe/file/x.jpg")]
    [TestCase("https://cdn.telesco.pe/file/x.jpg")]
    [TestCase("HTTPS://T.ME/i/userpic/320/hash.svg")]
    public void Allows_only_telegram_hosts(string raw)
    {
        AvatarHostPolicy.TryParse(raw, out var uri).ShouldBeTrue();

        uri.ShouldNotBeNull();
        uri!.Host.ShouldNotBe("example.com");
    }

    [TestCase("https://example.com/avatar.jpg")]
    [TestCase("https://cdn4.telesco.pe.example.com/file/x.jpg")]
    [TestCase("https://notme.telesco.pe/file/x.jpg")]
    [TestCase("https://evil.cdn4.telesco.pe/file/x.jpg")]
    [TestCase("https://t.me.evil.com/file/x.jpg")]
    [TestCase("https://cdn4.telesco.pe@evil.com/file/x.jpg")]
    [TestCase("http://cdn4.telesco.pe/file/x.jpg")]
    [TestCase("https://t.me:8443/file/x.jpg")]
    [TestCase("//t.me/i/userpic/320/hash.svg")]
    [TestCase("/data/abc")]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase(null)]
    public void Rejects_foreign_addresses(string? raw)
    {
        AvatarHostPolicy.TryParse(raw, out var uri).ShouldBeFalse();
        uri.ShouldBeNull();
    }

    [TestCase("t.me", true)]
    [TestCase("telegram.org", true)]
    [TestCase("cdn4.telesco.pe", true)]
    [TestCase("telesco.pe", true)]
    [TestCase("notme.telesco.pe", false)]
    [TestCase("cdn4.telesco.pe.evil.ru", false)]
    [TestCase("example.com", false)]
    public void Checks_host_allowlist(string host, bool allowed)
    {
        AvatarHostPolicy.IsAllowedHost(host).ShouldBe(allowed);
    }
}
