using System.Globalization;
using System.Net;
using System.Text;
using CuMusicClub.Application.Common.Extensions;
using CuMusicClub.Application.Services.Calendar;
using CuMusicClub.Application.Services.Telegram;
using CuMusicClub.Domain.Abstractions;
using CuMusicClub.Domain.Entities;
using CuMusicClub.Domain.Enums;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CuMusicClub.Web.Backfill;

/// <summary>
/// Ежечасный скан пересечений будущих репетиций с BUSY-слотами кинозала
/// (системный календарь зала). По каждой брони уведомление отправляется максимум
/// один раз — гарантируется таблицей rehearsal_conflict_notification (уникальный booking_id).
/// Перед сканом BUSY-слоты синхронизируются из реального календаря.
/// </summary>
public sealed class RehearsalConflictHostedService(
    IServiceScopeFactory scopeFactory,
    ILogger<RehearsalConflictHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromHours(1);
    private static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(2);

    /// <summary>Горизонт скана: брони дальше 60 дней вперёд забронировать нельзя.</summary>
    private const int ScanDays = 62;

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        var infraLocation = typeof(CuMusicClub.Infrastructure.Data.ApplicationDbContext).Assembly.Location;
        logger.LogInformation("Rehearsal conflict scanner started (infra dll: {Dll})", infraLocation);
        await Task.Delay(StartupDelay, cancellationToken);

        logger.LogInformation("Rehearsal conflict scanner: delay done, starting scan loop");
        using var timer = new PeriodicTimer(Interval);
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await RunAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Rehearsal conflict scan failed");
            }

            try { await timer.WaitForNextTickAsync(cancellationToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        logger.LogInformation("Rehearsal conflict scan: scope created");

        var roomScheduleProvider = scope.ServiceProvider.GetRequiredService<IRoomScheduleProvider>();
        var roomBusySlotService = scope.ServiceProvider.GetRequiredService<IRoomBusySlotService>();
        var bookingRepository = scope.ServiceProvider.GetRequiredService<IRehearsalBookingRepository>();
        var notificationRepository = scope.ServiceProvider.GetRequiredService<IRehearsalConflictNotificationRepository>();
        var songRoleAssignmentRepository = scope.ServiceProvider.GetRequiredService<ISongRoleAssignmentRepository>();
        var userRepository = scope.ServiceProvider.GetRequiredService<IApplicationUserRepository>();
        var telegramChatService = scope.ServiceProvider.GetRequiredService<ITelegramChatService>();
        var songTopicRepository = scope.ServiceProvider.GetRequiredService<ISongTopicRepository>();

        // 1. Синхронизация BUSY-слотов из реального календаря
        var now = DateTimeOffset.UtcNow;
        logger.LogInformation("Rehearsal conflict scan: room configured={Configured}", roomScheduleProvider.IsConfigured);
        if (roomScheduleProvider.IsConfigured)
        {
            var events = await roomScheduleProvider.GetRoomEventsAsync(now, now.AddDays(ScanDays), cancellationToken);
            logger.LogInformation("Rehearsal conflict scan: fetched {Count} room events", events.Count);
            await roomBusySlotService.ReplaceCacheAsync(events, cancellationToken);
        }
        else
        {
            logger.LogDebug("Расписание зала не настроено — скан коллизий по последнему кэшу");
        }

        // 2. Будущие активные брони без отправленного уведомления
        var bookings = (await bookingRepository.GetActiveInRangeAsync(now, now.AddDays(ScanDays), cancellationToken))
            .Where(b => b.Status != BookingStatus.Pending) // заявки предупредим после подтверждения
            .ToList();
        if (bookings.Count == 0)
            return;

        var alreadyNotified = await notificationRepository.GetBookingIdsAsync(
            bookings.Select(b => b.Id).ToList(), cancellationToken);
        var candidates = bookings.Where(b => !alreadyNotified.Contains(b.Id)).ToList();
        if (candidates.Count == 0)
            return;

        // 3. Индекс BUSY-слотов — пересечения ищем в памяти, без запросов за каждым слотом
        var slots = (await roomBusySlotService.GetOverlappingAsync(
                now, now.AddDays(ScanDays), cancellationToken))
            .OrderBy(s => s.StartAt)
            .ToList();

        var notified = 0;
        foreach (var booking in candidates)
        {
            var end = booking.ScheduledAt.AddMinutes(booking.DurationMinutes);
            if (!slots.Any(s => s.StartAt < end && s.EndAt > booking.ScheduledAt))
                continue;

            var mentionIds = await CollectMentionIdsAsync(booking, songRoleAssignmentRepository, userRepository, cancellationToken);
            var message = RehearsalConflictMessageBuilder.Build(booking, mentionIds);

            try
            {
                // Уведомляем в топике песни; без топика — в общий чат
                var topic = booking.SongId is { } songId
                    ? await songTopicRepository.FindBySongIdAsync(songId, cancellationToken)
                    : null;
                if (topic != null)
                    await telegramChatService.SendTopicMessage(topic.TopicId, message, cancellationToken);
                else
                    await telegramChatService.SendGeneralMessage(message, cancellationToken);
            }
            catch (Exception ex)
            {
                // Не записываем факт отправки — попробуем в следующий час
                logger.LogWarning(ex, "Не удалось отправить уведомление о пересечении для брони {BookingId}", booking.Id);
                continue;
            }

            await notificationRepository.AddAsync(new RehearsalConflictNotification
            {
                Id = Guid.NewGuid(),
                BookingId = booking.Id,
                NotifiedAt = DateTimeOffset.UtcNow
            }, cancellationToken);
            await notificationRepository.SaveChangesAsync(cancellationToken);
            notified++;
        }

        if (notified > 0)
            logger.LogInformation("Rehearsal conflict scan: отправлено {Notified} уведомлений из {Candidates} кандидатов",
                notified, candidates.Count);
    }

    private static async Task<List<long>> CollectMentionIdsAsync(
        RehearsalBooking booking,
        ISongRoleAssignmentRepository songRoleAssignmentRepository,
        IApplicationUserRepository userRepository,
        CancellationToken ct)
    {
        var users = new List<ApplicationUser>();

        var requester = await userRepository.FindByTgUserIdAsync(booking.RequesterTgUserId, ct);
        if (requester?.TgUserId is { } requesterTgId)
            users.Add(requester);

        if (booking.SongId is { } songId)
        {
            var memberIds = await songRoleAssignmentRepository.GetMemberUserIdsBySongIdAsync(songId, ct);
            foreach (var member in await userRepository.Query()
                         .Where(u => memberIds.Contains(u.Id) && u.TgUserId != null)
                         .ToListAsync(ct))
                users.Add(member);
        }

        return users
            .Where(u => u.TgUserId is { } tgId && tgId != 0)
            .Select(u => u.TgUserId!.Value)
            .Distinct()
            .ToList();
    }
}
