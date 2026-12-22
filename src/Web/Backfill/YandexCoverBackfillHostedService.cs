using CuMusicClub.Application.Services.Song;
using CuMusicClub.Domain.Abstractions;

namespace CuMusicClub.Web.Backfill;

/// <summary>
/// Находит обложку для песен со ссылкой на Яндекс Музыку: спрашивает api.music.yandex.net и кладёт
/// абсолютную ссылку в <c>ThumbnailUrl</c>. Дальше её скачивает и превращает в превью
/// <see cref="ThumbnailBackfillHostedService"/> — так у обеих платформ один путь до <c>data_entry</c>.
/// </summary>
public sealed class YandexCoverBackfillHostedService(
    IServiceScopeFactory scopeFactory,
    ILogger<YandexCoverBackfillHostedService> logger) : BackgroundService
{
    private const int BatchSize = 20;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(15);

    // Одна попытка на песню за жизнь процесса: без прокси Яндекс отвечает 451, и долбить его бесконечно незачем
    private readonly HashSet<Guid> _attempted = [];

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await RunBatchAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Yandex cover discovery run failed");
            }

            try
            {
                await Task.Delay(Interval, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task RunBatchAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var songs = scope.ServiceProvider.GetRequiredService<ISongRepository>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
        var coverService = scope.ServiceProvider.GetRequiredService<IYandexMusicCoverService>();

        var batch = await songs.GetSongsForYandexCoverDiscoveryAsync(BatchSize, cancellationToken);
        batch = batch.Where(s => !_attempted.Contains(s.Id)).ToList();

        if (batch.Count == 0) return;

        var found = 0;

        foreach (var song in batch)
        {
            if (cancellationToken.IsCancellationRequested) break;

            _attempted.Add(song.Id);

            try
            {
                var coverUrl = await coverService.FindCoverUrlAsync(song.LinkUrl, cancellationToken);
                if (coverUrl is null) continue;

                song.ThumbnailUrl = coverUrl;
                found++;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Failed to find Yandex cover for song {SongId} ({Url})", song.Id, song.LinkUrl);
            }
        }

        if (found == 0) return;

        await unitOfWork.SaveChangesAsync(cancellationToken);
        unitOfWork.ClearChangeTracker();

        logger.LogInformation("Yandex cover discovery finished. Found: {Found}, Tried: {Tried}", found, batch.Count);
    }
}
