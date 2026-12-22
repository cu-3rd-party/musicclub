using CuMusicClub.Web.Infrastructure;
using Microsoft.AspNetCore.Http.HttpResults;

namespace CuMusicClub.Web.Endpoints.v1.Recap;

/// <summary>
/// «Рекап года»: личный wrapped участника и клубная сводка.
/// Год принимается параметром <c>?year=YYYY</c> — рекап 2027 заработает без правок кода.
/// </summary>
public static partial class Recap
{
    private const int MinYear = 2000;

    public static void Map(RouteGroupBuilder group)
    {
        group.RequireAuthorization();

        group.MapGet("/me", GetMe);
        group.MapGet("/club", GetClub);
    }

    /// <summary>
    /// Проверяет год: не 4 цифры (например 26) или будущий год — 400 с понятным сообщением.
    /// Без параметра берём текущий год.
    /// </summary>
    private static bool TryResolveYear(int? year, out int resolved, out ProblemHttpResult? problem)
    {
        problem = null;
        var currentYear = DateTimeOffset.UtcNow.Year;

        if (year is null)
        {
            resolved = currentYear;
            return true;
        }

        if (year < MinYear || year > currentYear)
        {
            resolved = currentYear;
            problem = ApiProblems.BadRequest(
                $"Год указывается четырьмя цифрами: от {MinYear} до {currentYear}. Получено: {year}.");
            return false;
        }

        resolved = year.Value;
        return true;
    }
}
