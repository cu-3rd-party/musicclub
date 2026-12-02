using CuMusicClub.Application.Services.Calendar;
using CuMusicClub.Domain.Abstractions;
using CuMusicClub.Domain.Entities;
using CuMusicClub.Domain.Enums;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;
using Shouldly;

namespace CuMusicClub.Application.UnitTests.Services.Calendar;

[TestFixture]
[TestOf(typeof(RoomBusySlotService))]
public class RoomBusySlotServiceTests
{
    // берём реальное «сейчас»: сервис фильтрует по своему UtcNow
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    private Mock<IRoomBusySlotRepository> _slots = null!;
    private RoomBusySlotService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _slots = new Mock<IRoomBusySlotRepository>();
        _slots.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _service = new RoomBusySlotService(_slots.Object, NullLogger<RoomBusySlotService>.Instance);
    }

    [Test]
    public void IsBusyTitle_MatchesSchedulerBusyMarkers()
    {
        RoomBusySlotService.IsBusyTitle("BUSY").ShouldBeTrue();
        RoomBusySlotService.IsBusyTitle(" busy ").ShouldBeTrue();
        RoomBusySlotService.IsBusyTitle("СОБЫТИЕ СКРЫТО").ShouldBeTrue();
        RoomBusySlotService.IsBusyTitle(null).ShouldBeFalse();
        RoomBusySlotService.IsBusyTitle("SLOT с Ильёй").ShouldBeFalse();
        RoomBusySlotService.IsBusyTitle("Репетиция: Песня").ShouldBeFalse();
    }

    [Test]
    public async Task ReplaceCacheAsync_KeepsOnlyFutureBusySlots()
    {
        var events = new List<ExternalScheduleEvent>
        {
            new("BUSY", Now.AddHours(2), Now.AddHours(4)),
            new("СОБЫТИЕ СКРЫТО", Now.AddDays(1), Now.AddDays(1).AddHours(1)),
            new("busy", Now.AddDays(-1), Now.AddHours(-1)), // прошлое — не в кэш
            new("SLOT с Ильёй", Now.AddHours(5), Now.AddHours(6)), // слот роуди — не занятость
            new(null, Now.AddHours(7), Now.AddHours(8)) // не BUSY
        };

        await _service.ReplaceCacheAsync(events);

        _slots.Verify(r => r.AddAsync(
            It.Is<RoomBusySlot>(s => s.StartAt == Now.AddHours(2) && s.EndAt == Now.AddHours(4)),
            It.IsAny<CancellationToken>()), Times.Once);
        _slots.Verify(r => r.AddAsync(
            It.Is<RoomBusySlot>(s => s.StartAt == Now.AddDays(1)),
            It.IsAny<CancellationToken>()), Times.Once);
        _slots.Verify(r => r.AddAsync(It.Is<RoomBusySlot>(s => s.Title == "SLOT с Ильёй"),
            It.IsAny<CancellationToken>()), Times.Never);
        _slots.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Test]
    public async Task ReplaceCacheAsync_RemovesStaleFutureSlots()
    {
        var old = new RoomBusySlot { Id = Guid.NewGuid(), StartAt = Now.AddHours(1), EndAt = Now.AddHours(2) };
        _slots.Setup(r => r.GetAllAsync(It.IsAny<CancellationToken>())).ReturnsAsync([old]);

        await _service.ReplaceCacheAsync([]);

        _slots.Verify(r => r.Remove(old), Times.Once);
    }

    [Test]
    public async Task GetOverlappingAsync_QueriesRepositoryWithInterval()
    {
        IReadOnlyList<RoomBusySlot> expected = [new RoomBusySlot { StartAt = Now, EndAt = Now.AddHours(1) }];
        _slots.Setup(r => r.GetOverlappingAsync(Now, Now.AddHours(2), It.IsAny<CancellationToken>()))
            .ReturnsAsync(expected);

        var result = await _service.GetOverlappingAsync(Now, Now.AddHours(2));

        result.ShouldBeSameAs(expected);
    }
}

[TestFixture]
[TestOf(typeof(RehearsalConflictMessageBuilder))]
public class RehearsalConflictMessageTests
{
    [Test]
    public void BuildConflictMessage_MatchesExpectedFormat()
    {
        // 16:00 UTC 3.12.2026 (чт) = 19:00 МСК
        var booking = new RehearsalBooking
        {
            Id = Guid.NewGuid(),
            ScheduledAt = new DateTimeOffset(2026, 12, 3, 16, 0, 0, TimeSpan.Zero),
            DurationMinutes = 80,
            Status = BookingStatus.Confirmed
        };

        var message = RehearsalConflictMessageBuilder.Build(booking, [42]);

        message.ShouldContain(
            $"{RehearsalConflictMessageBuilder.SurprisedEmojiHtml}{RehearsalConflictMessageBuilder.SurprisedEmojiHtml}" +
            " Во время репетиции 3.12.2026 (чт) 19:00-20:20 кинозвал будет занят!! " +
            $"{RehearsalConflictMessageBuilder.SurprisedEmojiHtml}{RehearsalConflictMessageBuilder.SurprisedEmojiHtml}");
        message.ShouldContain("<a href=\"tg://user?id=42\">");
    }
}
