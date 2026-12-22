using CuMusicClub.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CuMusicClub.Infrastructure.IntegrationTests.Recap;

/// <summary>
/// Страховка от ловушки репозитория: миграция без правильного Designer-файла молча не применяется.
/// Проверяем, что EF видит миграцию вьюх и что DDL рекапа не пустой.
/// </summary>
public class RecapMigrationTests : TestBase
{
    [Test]
    public void Migration_IsDiscoveredByEf()
    {
        using var scope = FunctionalTestSetup.ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        db.Database.GetMigrations().ShouldContain("20261222120000_AddRecapViews");
    }

    [Test]
    public async Task Views_ExistAfterInitialisation()
    {
        using var scope = FunctionalTestSetup.ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var count = await db.Database
            .SqlQuery<int>($"""SELECT count(*)::int AS "Value" FROM pg_views WHERE schemaname = 'public' AND viewname LIKE 'recap\\_%'""")
            .SingleAsync();

        count.ShouldBe(10);
        RecapViews.Statements.Count.ShouldBe(11);
    }
}
