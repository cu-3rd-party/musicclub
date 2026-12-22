using CuMusicClub.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CuMusicClub.Infrastructure.IntegrationTests.Recap;

/// <summary>
/// Страховка от ловушки репозитория: миграция без правильного Designer-файла молча не применяется.
/// Проверяем, что EF видит миграции вьюх и что DDL рекапа не пустой.
/// </summary>
public class RecapMigrationTests : TestBase
{
    [Test]
    public void Migration_IsDiscoveredByEf()
    {
        using var scope = FunctionalTestSetup.ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var migrations = db.Database.GetMigrations().ToList();

        migrations.ShouldContain("20261222120000_AddRecapViews");
        migrations.ShouldContain("20261222180000_AddRehearsalEvent");
        migrations.ShouldContain("20261222181000_AddRecapRehearsalViews");
        migrations.ShouldContain("20261222190000_AddRecapUserRehearsalHourView");
    }

    [Test]
    public async Task Views_ExistAfterInitialisation()
    {
        using var scope = FunctionalTestSetup.ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var count = await db.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_views WHERE schemaname = 'public' AND viewname LIKE 'recap_%'")
            .SingleAsync();

        count.ShouldBe(16);
        RecapViews.AllStatements.Count.ShouldBe(17);
    }

    [Test]
    public async Task RehearsalHourView_IsPresentAndQueryable()
    {
        using var scope = FunctionalTestSetup.ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var count = await db.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM recap_user_rehearsal_hour")
            .SingleAsync();

        count.ShouldBe(0);
    }

    [Test]
    public async Task RehearsalTable_ExistsAfterInitialisation()
    {
        using var scope = FunctionalTestSetup.ScopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();

        var count = await db.Database
            .SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM information_schema.tables WHERE table_name = 'rehearsal_event'")
            .SingleAsync();

        count.ShouldBe(1);
    }
}
