using CommissionCalc.Application.Abstractions;
using CommissionCalc.Domain.Clawbacks;
using CommissionCalc.Domain.Periods;
using CommissionCalc.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace CommissionCalc.IntegrationTests.Infrastructure;

/// <summary>Runs the API against its own SQLite file, migrated on start-up, with a controllable clock.</summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    /// <summary>Monday 16 March 2026, 09:00 UTC. February 2026 is the latest month that can be locked.</summary>
    public static readonly DateTimeOffset StartTime = new(2026, 3, 16, 9, 0, 0, TimeSpan.Zero);

    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"commissioncalc-tests-{Guid.NewGuid():N}.db");

    public FakeTimeProvider Time { get; } = new(StartTime);

    public RecordingEventHandler Events { get; } = new();

    protected virtual bool SeedSampleData => false;

    public TestApi Api(string actor = "user1") => new(this, actor);

    public HttpClient ClientFor(string actor)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Actor", actor);
        return client;
    }

    public async Task<T> WithDbContextAsync<T>(Func<AppDbContext, Task<T>> action)
    {
        await using var scope = Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (File.Exists(_databasePath))
        {
            File.Delete(_databasePath);
        }

        GC.SuppressFinalize(this);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("ConnectionStrings:CommissionCalc", $"Data Source={_databasePath}");
        builder.UseSetting("Database:SeedSampleData", SeedSampleData ? "true" : "false");
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);
            services.AddSingleton<IDomainEventHandler<PeriodCalculated>>(Events);
            services.AddSingleton<IDomainEventHandler<PeriodLocked>>(Events);
            services.AddSingleton<IDomainEventHandler<ClawbackCreated>>(Events);
        });
    }
}

public sealed class SeededApiFactory : ApiFactory
{
    protected override bool SeedSampleData => true;
}

/// <summary>
/// Gives each test a database of its own. Months are locked in order across the whole database, so tests that
/// run and lock months cannot share one.
/// </summary>
public abstract class IsolatedApiTests<TFactory> : IAsyncLifetime
    where TFactory : ApiFactory, new()
{
    protected IsolatedApiTests()
    {
        Api = Factory.Api();
    }

    protected TFactory Factory { get; } = new();

    protected TestApi Api { get; }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync() => await Factory.DisposeAsync();
}
