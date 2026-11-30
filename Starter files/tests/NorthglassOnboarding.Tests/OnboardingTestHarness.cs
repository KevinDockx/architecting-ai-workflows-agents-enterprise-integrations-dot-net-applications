using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using NorthglassOnboarding.Application.Onboarding;
using NorthglassOnboarding.Infrastructure.Persistence;

namespace NorthglassOnboarding.Tests;

/// <summary>
/// A throwaway SQLite database that lives only as long as its connection, so
/// every
/// test runs against the real EF Core mapping without touching a file on disk.
/// </summary>
internal sealed class OnboardingTestHarness : IAsyncDisposable
{
    private readonly SqliteConnection _connection;
    private readonly DbContextOptions<OnboardingDbContext> _options;

    private OnboardingTestHarness(SqliteConnection connection,
        DbContextOptions<OnboardingDbContext> options)
    {
        _connection = connection;
        _options = options;
        Time = new TestTimeProvider(new DateTimeOffset(2026,
            10,
            2,
            9,
            0,
            0,
            TimeSpan.Zero));
    }

    public TestTimeProvider Time { get; }

    public static async Task<OnboardingTestHarness> CreateAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();

        var options = new DbContextOptionsBuilder<OnboardingDbContext>()
            .UseSqlite(connection)
            .Options;

        var harness = new OnboardingTestHarness(connection,
            options);

        await using var context = harness.CreateContext();
        await OnboardingDatabaseInitializer.InitializeAsync(context);

        return harness;
    }

    public OnboardingDbContext CreateContext() => new(_options);

    public OnboardingCaseService CreateService(OnboardingDbContext context) =>
        new(new OnboardingCaseRepository(context),
            new EngagementRepository(context),
            Time);

    public async ValueTask DisposeAsync()
    {
        await _connection.DisposeAsync();
    }
}
