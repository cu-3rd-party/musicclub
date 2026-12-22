using CuMusicClub.Application.Services.Recap.Rehearsals;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CuMusicClub.Web.Backfill;

/// <summary>
/// Тянет репетиции из календаря зала в <c>rehearsal_event</c> — источник статистики «рекапа года».
/// Запуск при старте (с задержкой, чтобы приложение поднялось) и раз в сутки.
/// Ошибка синка не валит приложение: пишем в лог и ждём следующего тика.
/// </summary>
public class RehearsalCalendarSyncHostedService(
    IServiceScopeFactory scopeFactory,
    ILogger<RehearsalCalendarSyncHostedService> logger) : BackgroundService
{
    private static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(StartupDelay, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(Interval);
        do
        {
            await RunAsync(stoppingToken);
        } while (await WaitAsync(timer, stoppingToken));
    }

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var sync = scope.ServiceProvider.GetRequiredService<IRehearsalSyncService>();

            await sync.SyncAsync(stoppingToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "❌ Синхронизация репетиций из календаря зала не удалась — повторим позже");
        }
    }

    private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken stoppingToken)
    {
        try
        {
            return await timer.WaitForNextTickAsync(stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }
}
