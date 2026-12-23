using CuMusicClub.Infrastructure.Yandex;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Yandex;

/// <summary>
///     Прод-образ собирается без Chromium (<c>WITH_BROWSER=false</c>): браузерный путь должен спокойно
///     отказываться с предупреждением, а не бросать исключение — иначе упадёт старт приложения.
/// </summary>
[TestFixture]
[TestOf(typeof(YandexBrowserCookieRefresher))]
public class YandexBrowserCookieRefresherTests
{
    private string _dir = null!;
    private string? _previousBrowsersPath;

    [SetUp]
    public void SetUp()
    {
        _dir = Path.Combine(Path.GetTempPath(), "yandex-browser-refresher", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
        _previousBrowsersPath = Environment.GetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH");
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH", _previousBrowsersPath);

        if (Directory.Exists(_dir))
            Directory.Delete(_dir, true);
    }

    private YandexBrowserCookieRefresher Create()
    {
        return new YandexBrowserCookieRefresher(
            Options.Create(new YandexWebCalendarOptions
            {
                ProfileDir = Path.Combine(_dir, "profile"),
                CookiePath = Path.Combine(_dir, "cookie.txt")
            }),
            NullLogger<YandexBrowserCookieRefresher>.Instance);
    }

    [Test]
    public async Task RefreshCookiesAsync_NoChromiumBinaries_ReturnsFalseInsteadOfThrowing()
    {
        // Пустой каталог браузеров — ровно то, что видит приложение в образе без Chromium
        var emptyBrowsers = Path.Combine(_dir, "ms-playwright");
        Directory.CreateDirectory(emptyBrowsers);
        Environment.SetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH", emptyBrowsers);

        var refresher = Create();

        refresher.IsAvailable.ShouldBeFalse();
        (await refresher.RefreshCookiesAsync()).ShouldBeFalse();
    }

    [Test]
    public async Task RefreshCookiesAsync_MissingBrowsersDir_ReturnsFalseInsteadOfThrowing()
    {
        // Каталога браузеров вообще нет — тоже штатный отказ
        Environment.SetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH", Path.Combine(_dir, "missing"));

        var refresher = Create();

        refresher.IsAvailable.ShouldBeFalse();
        (await refresher.RefreshCookiesAsync(headless: false, forceLogin: true)).ShouldBeFalse();
    }
}
