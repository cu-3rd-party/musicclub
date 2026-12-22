using System.Text.Json;
using CuMusicClub.Application.Services.Recap;
using CuMusicClub.Domain.Abstractions;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Services;

/// <summary>
/// Гистограмма «когда я репетировал»: раскладка строк «час → репетиции» по 24 столбикам,
/// пиковый час и camelCase-сериализация личного DTO (как её читает фронт).
/// </summary>
[TestFixture]
public class RecapHoursTests
{
    // Минимальные API и фронт читают DTO в camelCase (JsonSerializerDefaults.Web)
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    [Test]
    public void Build_SpreadsRehearsalsAcrossHours()
    {
        var stats = RecapHours.Build([
            new RecapUserRehearsalHour(18, 3),
            new RecapUserRehearsalHour(19, 5),
            new RecapUserRehearsalHour(23, 1),
        ]);

        stats.ByHour.Count.ShouldBe(RecapHours.HoursInDay);
        stats.ByHour[0].ShouldBe(0);
        stats.ByHour[18].ShouldBe(3);
        stats.ByHour[19].ShouldBe(5);
        stats.ByHour[23].ShouldBe(1);
        stats.ByHour.Sum().ShouldBe(9);
        // 19:00 — самый частый час начала
        stats.PeakHour.ShouldBe(19);
    }

    [Test]
    public void Build_WithSingleHour_KeepsItAsPeakAndZeroesTheRest()
    {
        var stats = RecapHours.Build([new RecapUserRehearsalHour(12, 4)]);

        stats.ByHour.Count.ShouldBe(RecapHours.HoursInDay);
        stats.ByHour[12].ShouldBe(4);
        stats.ByHour.Count(hour => hour == 0).ShouldBe(RecapHours.HoursInDay - 1);
        stats.PeakHour.ShouldBe(12);
    }

    [Test]
    public void Build_ForUserWithoutRehearsals_ReturnsZeroesAndNoPeak()
    {
        var stats = RecapHours.Build([]);

        stats.ByHour.Count.ShouldBe(RecapHours.HoursInDay);
        stats.ByHour.ShouldAllBe(count => count == 0);
        stats.PeakHour.ShouldBeNull();
    }

    [Test]
    public void Build_OnTie_PicksEarliestHour()
    {
        // «чаще всего» при равенстве — ранний час, как и в клубной сводке
        var stats = RecapHours.Build([
            new RecapUserRehearsalHour(21, 2),
            new RecapUserRehearsalHour(9, 2),
        ]);

        stats.PeakHour.ShouldBe(9);
    }

    [Test]
    public void Build_IgnoresHoursOutsideTheDay()
    {
        // Защита от мусора в данных: час вне 0–23 не должен ронять массив
        var stats = RecapHours.Build([
            new RecapUserRehearsalHour(-1, 7),
            new RecapUserRehearsalHour(24, 9),
            new RecapUserRehearsalHour(19, 1),
        ]);

        stats.ByHour.Sum().ShouldBe(1);
        stats.PeakHour.ShouldBe(19);
    }

    [Test]
    public void MyRehearsalsDto_SerializesInCamelCaseForFrontend()
    {
        var byHour = new int[RecapHours.HoursInDay];
        byHour[19] = 5;

        var dto = new RecapMyRehearsalsDto(5, 2, "Гимн", "Нервы", 3, byHour, 19);

        var json = JsonSerializer.Serialize(dto, Options);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        root.GetProperty("rehearsals").GetInt32().ShouldBe(5);
        root.GetProperty("byHour").GetArrayLength().ShouldBe(RecapHours.HoursInDay);
        root.GetProperty("byHour")[19].GetInt32().ShouldBe(5);
        root.GetProperty("peakHour").GetInt32().ShouldBe(19);
        json.ShouldContain("\"byHour\"");
        // PascalCase-дублей быть не должно (Shouldly сравнивает без регистра — проверяем Ordinal)
        json.Contains("\"ByHour\"", StringComparison.Ordinal).ShouldBeFalse();
    }

    [Test]
    public void MyRehearsalsDto_ReadsCamelCasePayloadFromApi()
    {
        var byHour = string.Join(',', Enumerable.Repeat(0, 19).Append(4).Concat(Enumerable.Repeat(0, 4)));
        var json = $$"""
            {
              "rehearsals": 4,
              "songs": 1,
              "topSongTitle": "Гимн",
              "topSongArtist": "Нервы",
              "topSongRehearsals": 4,
              "byHour": [{{byHour}}],
              "peakHour": 19
            }
            """;

        var dto = JsonSerializer.Deserialize<RecapMyRehearsalsDto>(json, Options);

        dto.ShouldNotBeNull();
        dto!.ByHour.Count.ShouldBe(RecapHours.HoursInDay);
        dto.ByHour[19].ShouldBe(4);
        dto.PeakHour.ShouldBe(19);
        dto.Rehearsals.ShouldBe(4);
    }
}
