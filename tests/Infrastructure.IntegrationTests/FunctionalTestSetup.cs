using CuMusicClub.Infrastructure.Data;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace CuMusicClub.Infrastructure.IntegrationTests;

[SetUpFixture]
public class FunctionalTestSetup
{
    /// <summary>
    /// Строка подключения к уже запущенному Postgres. Нужна только в окружениях без Docker
    /// (контейнер поднять нельзя); если не задана — поднимаем Testcontainers, как в CI.
    /// </summary>
    private const string ExternalPostgresVariable = "MUSICCLUB_TEST_POSTGRES";

    internal static IServiceScopeFactory ScopeFactory { get; private set; } = null!;
    internal static DatabaseResetter? DbResetter { get; private set; }

    /// <summary>Строка подключения тестовой БД — нужна тестам, поднимающим своё приложение с другим конфигом.</summary>
    internal static string ConnectionString { get; private set; } = null!;
    internal static WebApiFactory Factory
    {
        get { return _factory!; }
    }

    private static WebApiFactory? _factory;
    private static PostgreSqlContainer? _container;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        var connectionString = Environment.GetEnvironmentVariable(ExternalPostgresVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            // Как в проде (CNPG pg-grm): PostgreSQL 18, initdb с locale C
            _container = new PostgreSqlBuilder("postgres:18-alpine")
                .WithEnvironment("POSTGRES_INITDB_ARGS", "--locale=C --encoding=UTF8")
                .WithDatabase("musicclub_test")
                .WithUsername("postgres")
                .WithPassword("postgres")
                .WithCleanUp(true)
                .Build();

            await _container.StartAsync();
            connectionString = _container.GetConnectionString();
        }

        _factory = new WebApiFactory(connectionString);
        ConnectionString = connectionString;
        ScopeFactory = _factory.Services.GetRequiredService<IServiceScopeFactory>();

        using var scope = ScopeFactory.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await context.Database.EnsureCreatedAsync();
        // Вьюхи рекапа не входят в EnsureCreated — создаём тем же DDL, что и миграция.
        await RecapViews.EnsureAsync(context);

        DbResetter = await DatabaseResetter.CreateAsync(connectionString);
    }

    [OneTimeTearDown]
    public async Task OneTimeTearDown()
    {
        if (DbResetter is not null) await DbResetter.DisposeAsync();
        if (_factory is not null) await _factory.DisposeAsync();
        if (_container is not null) await _container.DisposeAsync();
    }
}
