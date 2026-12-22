using CuMusicClub.Domain.Abstractions;
using CuMusicClub.Domain.Entities;
using Microsoft.Extensions.Caching.Memory;

namespace CuMusicClub.Application.Services.Recap;

/// <summary>
/// Сборка рекапа: числа считает SQL (вьюхи <c>recap_*</c>), сервис только раскладывает их по DTO,
/// склеивает имена в составы и округляет перцентиль.
/// </summary>
public class RecapService(IRecapRepository repository, IMemoryCache cache) : IRecapService
{
    private const int TopRoles = 3;
    private const int TopCopilots = 3;
    private const int TopArtists = 5;
    private const int TopLineups = 5;
    private const int TopClubRoles = 6;
    private const int MembersPerLineup = 5;
    private const int AllUserRoles = 100;
    private const int TopRehearsedSongs = 5;

    private static readonly TimeSpan ClubCacheDuration = TimeSpan.FromMinutes(5);

    public async Task<RecapMeDto> GetMeAsync(ApplicationUser user, int year,
        CancellationToken cancellationToken = default)
    {
        var songs = await repository.GetUserSongsAsync(user.Id, cancellationToken);
        var roleCounts = await repository.GetUserRolesAsync(user.Id, year, AllUserRoles, cancellationToken);
        var copilots = await repository.GetUserCopilotsAsync(user.Id, TopCopilots, cancellationToken);
        var roadie = await repository.GetUserRoadieAsync(user.Id, year, cancellationToken);
        var songCounts = await repository.GetUserSongCountsAsync(cancellationToken);
        var debut = await repository.GetDebutSongAsync(user.Id, year, cancellationToken);
        var rehearsals = await repository.GetUserRehearsalsAsync(user.Id, year, cancellationToken);
        // Гистограмма по часам нужна только когда репетиции вообще есть (один SQL-запрос, ≤ 24 строки).
        var rehearsalHours = rehearsals.Rehearsals == 0
            ? (IReadOnlyList<RecapUserRehearsalHour>)[]
            : await repository.GetUserRehearsalHoursAsync(user.Id, year, cancellationToken);
        var hourStats = RecapHours.Build(rehearsalHours);

        var songsTotal = songs
            .Select(s => s.SongId)
            .Distinct()
            .Count();
        var songsNewThisYear = songs
            .Where(s => s.SongCreatedAt.Year == year)
            .Select(s => s.SongId)
            .Distinct()
            .Count();

        var firstYear = songs.Count == 0
            ? (int?)null
            : songs.Min(s => s.JoinedAt).Year;

        return new RecapMeDto(
            year,
            user.DisplayName,
            user.AvatarUrl,
            songsTotal,
            songsNewThisYear,
            roleCounts
                .Take(TopRoles)
                .Select(r => new RecapRoleSongsDto(RecapRoles.DisplayName(r.Role), r.Songs))
                .ToList(),
            roleCounts.Count,
            copilots.Top
                .Select(c => new RecapCopilotDto(c.UserId, c.DisplayName, c.AvatarUrl, c.SharedSongs))
                .ToList(),
            copilots.Total,
            roadie.Accepted,
            roadie.Created,
            rehearsals.Rehearsals == 0
                ? null
                : new RecapMyRehearsalsDto(rehearsals.Rehearsals, rehearsals.Songs, rehearsals.TopSongTitle,
                    rehearsals.TopSongArtist, rehearsals.TopSongRehearsals, hourStats.ByHour, hourStats.PeakHour),
            debut is null
                ? null
                : new RecapDebutSongDto(debut.Title, debut.Artist, debut.People, debut.CreatedAt),
            RecapRank.TopPercent(songsTotal, songCounts.Select(c => c.Songs)),
            firstYear);
    }

    public async Task<RecapClubDto> GetClubAsync(int year, CancellationToken cancellationToken = default)
    {
        var cacheKey = $"recap:club:{year}";
        if (cache.TryGetValue(cacheKey, out RecapClubDto? cached) && cached is not null) return cached;

        var totals = await repository.GetClubTotalsAsync(year, cancellationToken);
        var months = await repository.GetMonthsAsync(year, cancellationToken);
        var artists = await repository.GetTopArtistsAsync(year, TopArtists, cancellationToken);
        var lineups = await repository.GetBiggestLineupsAsync(TopLineups, cancellationToken);
        var members = await repository.GetLineupMembersAsync(lineups.Select(l => l.SongId).ToList(), MembersPerLineup,
            cancellationToken);
        var roles = await repository.GetClubRolesAsync(year, TopClubRoles, cancellationToken);
        var weekdays = await repository.GetBookingDaysAsync(year, cancellationToken);
        var orchestra = await repository.GetOrchestraPersonAsync(year, cancellationToken);
        var roadieOfYear = await repository.GetRoadieOfYearAsync(year, cancellationToken);

        var graphNodes = await repository.GetGraphNodesAsync(year, RecapGraphBuilder.MaxNodes, cancellationToken);
        var graphLinks = await repository.GetGraphLinksAsync(year,
            graphNodes.Select(n => n.UserId).ToList(),
            cancellationToken);

        var rehearsalYear = await repository.GetRehearsalYearAsync(year, cancellationToken);
        var rehearsalMonths = await repository.GetRehearsalMonthsAsync(year, cancellationToken);
        var rehearsalSongs = await repository.GetTopRehearsalSongsAsync(year, TopRehearsedSongs, cancellationToken);
        var rehearsalTimes = await repository.GetRehearsalTimesAsync(year, cancellationToken);

        var membersBySong = members
            .GroupBy(m => m.SongId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(m => m.DisplayName).ToList());

        var result = new RecapClubDto(
            year,
            new RecapClubTotalsDto(totals.SongsInYear, totals.SongsTotal, totals.NewMembers, totals.Assignments,
                totals.RoadieAccepted, totals.RoadieCreated, totals.Rehearsals, totals.Bookings),
            artists
                .Select(a => new RecapArtistDto(a.Artist, a.Songs))
                .ToList(),
            lineups
                .Select(l => new RecapLineupDto(l.SongId, l.Title, l.Artist, l.People,
                    membersBySong.GetValueOrDefault(l.SongId) ?? []))
                .ToList(),
            roles
                .Select(r => new RecapClubRoleDto(RecapRoles.DisplayName(r.Role), r.Assignments, r.Songs))
                .ToList(),
            Enumerable.Range(1, 12)
                .Select(month => new RecapMonthDto(month,
                    months.FirstOrDefault(m => m.Month == month)?.Songs ?? 0))
                .ToList(),
            weekdays
                .Where(d => d.Bookings > 0)
                .Select(d => new RecapWeekdayDto(d.Weekday, d.Bookings))
                .ToList(),
            BuildRehearsals(rehearsalYear, rehearsalMonths, rehearsalSongs, rehearsalTimes),
            orchestra is null
                ? null
                : new RecapOrchestraDto(orchestra.UserId, orchestra.DisplayName, orchestra.AvatarUrl, orchestra.Roles,
                    orchestra.Songs),
            roadieOfYear is null
                ? null
                : new RecapRoadieOfYearDto(roadieOfYear.UserId, roadieOfYear.DisplayName, roadieOfYear.AvatarUrl,
                    roadieOfYear.Accepted, roadieOfYear.Created),
            RecapGraphBuilder.Build(graphNodes, graphLinks));

        cache.Set(cacheKey, result, ClubCacheDuration);

        return result;
    }

    private static RecapRehearsalsDto? BuildRehearsals(
        RecapRehearsalYear year,
        IReadOnlyList<RecapRehearsalMonth> months,
        IReadOnlyList<RecapRehearsalSong> songs,
        IReadOnlyList<RecapRehearsalTime> times)
    {
        if (year.Rehearsals == 0)
            return null;

        var weekdays = Enumerable.Range(0, 7)
            .Select(day => new RecapWeekdayDto(day, times.Where(t => t.Weekday == day).Sum(t => t.Rehearsals)))
            .Where(d => d.Count > 0)
            .ToList();

        // «обычное время» — час, в который начиналось больше всего репетиций (при равенстве — ранний)
        var typical = times
            .GroupBy(t => t.StartHour)
            .Select(g => new { Hour = g.Key, Count = g.Sum(t => t.Rehearsals) })
            .OrderByDescending(h => h.Count)
            .ThenBy(h => h.Hour)
            .FirstOrDefault();

        return new RecapRehearsalsDto(
            year.Rehearsals,
            year.Hours,
            year.Songs,
            year.Matched,
            year.ClubEvents,
            Enumerable.Range(1, 12)
                .Select(month => new RecapMonthDto(month,
                    months.FirstOrDefault(m => m.Month == month)?.Rehearsals ?? 0))
                .ToList(),
            songs
                .Select(s => new RecapRehearsalSongDto(s.SongId, s.Title, s.Artist, s.Rehearsals, s.LastAt))
                .ToList(),
            weekdays,
            typical?.Hour,
            typical?.Count ?? 0);
    }
}
