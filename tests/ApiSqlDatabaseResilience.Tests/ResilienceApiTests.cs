// ResilienceApiTests.cs
using ApiSqlDatabaseResilience.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Data.Common;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace ApiSqlDatabaseResilience.Tests;

public sealed class SqlServerTestSetup
{
    private const string BaseLocalDb =
        @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;MultipleActiveResultSets=true;Trusted_Connection=True;";

    public string ApiDbConnectionString { get; private set; } = "";
    public string CustomerDbConnectionString { get; private set; } = "";

    public Task SpinUpDatabase()
    {
        var runId = Guid.NewGuid().ToString("N");
        ApiDbConnectionString = $"{BaseLocalDb}Database=ApiResilienceTests_Api_{runId};";
        CustomerDbConnectionString = $"{BaseLocalDb}Database=ApiResilienceTests_Customer_{runId};";
        return Task.CompletedTask;
    }
}

public sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string _apiDbConnectionString;
    private readonly string _customerDbConnectionString;
    private readonly Dictionary<string, string?> _overrides;
    private readonly DbCommandInterceptor? _interceptor;

    public ApiFactory(
        string apiDbConnectionString,
        string customerDbConnectionString,
        Dictionary<string, string?>? overrides = null,
        DbCommandInterceptor? interceptor = null)
    {
        _apiDbConnectionString = apiDbConnectionString;
        _customerDbConnectionString = customerDbConnectionString;
        _overrides = overrides ?? new();
        _interceptor = interceptor;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, cfg) =>
        {
            cfg.AddInMemoryCollection(DefaultValues());
            if (_overrides.Count > 0)
                cfg.AddInMemoryCollection(_overrides);
        });

        builder.ConfigureServices((context, services) =>
        {
            services.RemoveAll<DbContextOptions<Db1DbContext>>();
            services.RemoveAll<Db1DbContext>();
            services.RemoveAll<DbContextOptions<Db2DbContext>>();
            services.RemoveAll<Db2DbContext>();
            services.AddDatabaseServices(context.Configuration, _interceptor is not null ? new[] { _interceptor } : null);
        });
    }

    private Dictionary<string, string?> DefaultValues() => new()
    {
        ["ConnectionStrings:ApiDatabase"] = _apiDbConnectionString,
        ["ConnectionStrings:CustomerDatabase"] = _customerDbConnectionString,
        ["DatabaseConnectionSettings:CommandTimeout"] = "30",
        ["DatabaseConnectionSettings:EnableRetryOnFailure"] = "true",
        ["DatabaseConnectionSettings:MaxRetryAttempts"] = "3",
        ["DatabaseConnectionSettings:MaxRetryDelaySeconds"] = "1",
        ["DatabaseConnectionSettings:MinPoolSize"] = "0",
        ["ResilienceSettings:FailureRatio"] = "0.5",
        ["ResilienceSettings:SamplingDurationSeconds"] = "60",
        ["ResilienceSettings:MinimumThroughput"] = "2",
        ["ResilienceSettings:BreakDurationSeconds"] = "30"
    };
}

[TestFixture]
public class ResilienceApiTests
{
    private SqlServerTestSetup _sqlSetup = null!;
    private ApiFactory _factory = null!;
    private HttpClient _client = null!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _sqlSetup = new SqlServerTestSetup();
        await _sqlSetup.SpinUpDatabase();

        _factory = new ApiFactory(
            _sqlSetup.ApiDbConnectionString,
            _sqlSetup.CustomerDbConnectionString,
            overrides: new Dictionary<string, string?> { ["DatabaseConnectionSettings:CommandTimeout"] = "30" });

        using var scope = _factory.Services.CreateScope();
        await EnsureFreshDbAsync<Db1DbContext>(scope);
        await EnsureFreshDbAsync<Db2DbContext>(scope);

        _client = _factory.CreateClient();
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        _client?.Dispose();
        _factory?.Dispose();
    }

    private static async Task EnsureFreshDbAsync<TDb>(IServiceScope scope) where TDb : DbContext
    {
        var db = scope.ServiceProvider.GetRequiredService<TDb>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.EnsureCreatedAsync();
    }

    private static Dictionary<string, string?> BuildOverrides(params (string Key, string? Value)[] pairs)
    {
        var d = new Dictionary<string, string?>();
        foreach (var (k, v) in pairs) d[k] = v;
        return d;
    }

    private async Task<(ApiFactory factory, AsyncServiceScope scope, TDb db)> CreateDbAsync<TDb>(
        Dictionary<string, string?>? overrides = null,
        DbCommandInterceptor? interceptor = null) where TDb : DbContext
    {
        var factory = new ApiFactory(
            _sqlSetup.ApiDbConnectionString,
            _sqlSetup.CustomerDbConnectionString,
            overrides: overrides,
            interceptor: interceptor);

        var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TDb>();
      
        await db.Database.EnsureCreatedAsync();
        return (factory, scope, db);
    }

    #region Smoke
    [Test]
    public async Task Given_SwaggerEndpoint_When_Requested_Then_Returns200()
    {
        var resp = await _client.GetAsync("/swagger/v1/swagger.json");
        Assert.That(resp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task Given_ProductsEndpoint_When_Called_Then_Returns200AndJsonArray()
    {
        var response = await _client.GetAsync("/api/Products");
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var products = await response.Content.ReadFromJsonAsync<List<object>>(
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        Assert.That(products, Is.Not.Null);
        Assert.That(products, Is.InstanceOf<List<object>>());
    }
    #endregion

    #region CommandTimeout
    [Test]
    public void Given_TimeoutOverride_When_DbContextResolved_Then_CommandTimeoutMatches()
    {
        using var factory = new ApiFactory(
            _sqlSetup.ApiDbConnectionString,
            _sqlSetup.CustomerDbConnectionString,
            overrides: BuildOverrides(("DatabaseConnectionSettings:CommandTimeout", "1")));

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Db1DbContext>();

        Assert.That(db.Database.GetCommandTimeout(), Is.EqualTo(1));
    }

    [Test]
    public async Task Given_CommandTimeout_When_QueryCompletesWithinLimit_Then_Succeeds()
    {
        var overrides = BuildOverrides(
            ("DatabaseConnectionSettings:CommandTimeout", "2"),
            ("DatabaseConnectionSettings:EnableRetryOnFailure", "false"),
            ("DatabaseConnectionSettings:MaxRetryAttempts", "0"));

        var (factory, scope, db) = await CreateDbAsync<Db1DbContext>(overrides);

        try
        {
            await db.Database.ExecuteSqlRawAsync("WAITFOR DELAY '00:00:01';");
            Assert.Pass();
        }
        finally
        {
            await scope.DisposeAsync();
            factory.Dispose();
        }
    }

    [Test]
    public async Task Given_CommandTimeout_When_QueryExceedsLimit_Then_ThrowsTimeout()
    {
        var overrides = BuildOverrides(
            ("DatabaseConnectionSettings:CommandTimeout", "1"),
            ("DatabaseConnectionSettings:EnableRetryOnFailure", "false"),
            ("DatabaseConnectionSettings:MaxRetryAttempts", "0"));

        var (factory, scope, db) = await CreateDbAsync<Db1DbContext>(overrides);

        try
        {
            var ex = Assert.ThrowsAsync<SqlException>(async () =>
                await db.Database.ExecuteSqlRawAsync("WAITFOR DELAY '00:00:05';"));

            Assert.That(ex, Is.Not.Null);

            var msg = (ex!.InnerException?.Message ?? ex.Message).ToLowerInvariant();
            Assert.That(msg, Does.Contain("timeout").Or.Contain("timed out"));
        }
        finally
        {
            await scope.DisposeAsync();
            factory.Dispose();
        }
    }
    #endregion

    #region ResiliencePipeline
    private sealed class FlipFlopDelayInterceptor : DbCommandInterceptor
    {
        private int _attempts;
        public int Attempts => _attempts;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            var attempt = Interlocked.Increment(ref _attempts);
            command.CommandText = attempt == 1
                ? "WAITFOR DELAY '00:00:05'; SELECT 1;"
                : "SELECT 1;";
            return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
        }


    }

    //[Test]
    //public async Task Given_TransientTimeout_When_RetryEnabled_Then_EventuallySucceeds()
    //{
    //    var interceptor = new FlipFlopDelayInterceptor();

    //    var overrides = BuildOverrides(
    //        ("DatabaseConnectionSettings:CommandTimeout", "1"),
    //        ("DatabaseConnectionSettings:EnableRetryOnFailure", "true"),
    //        ("DatabaseConnectionSettings:MaxRetryAttempts", "3"),
    //        ("DatabaseConnectionSettings:MaxRetryDelaySeconds", "1"));

    //    var (factory, scope, db) = await CreateDbAsync<Db1DbContext>(overrides, interceptor);

    //    try
    //    {
    //        await db.Database.ExecuteSqlRawAsync("SELECT 1;");
    //        Assert.That(interceptor.Attempts, Is.GreaterThanOrEqualTo(2));
    //    }
    //    finally
    //    {
    //        await scope.DisposeAsync();
    //        factory.Dispose();
    //    }
    //}

    //[Test]
    //public async Task Given_TransientTimeout_When_RetryDisabled_Then_ThrowsOnFirstAttempt()
    //{
    //    var interceptor = new FlipFlopDelayInterceptor();

    //    var overrides = BuildOverrides(
    //        ("DatabaseConnectionSettings:CommandTimeout", "1"),
    //        ("DatabaseConnectionSettings:EnableRetryOnFailure", "false"),
    //        ("DatabaseConnectionSettings:MaxRetryAttempts", "0"));

    //    var (factory, scope, db) = await CreateDbAsync<Db1DbContext>(overrides, interceptor);

    //    try
    //    {
    //        var ex = Assert.ThrowsAsync<SqlException>(async () =>
    //            await db.Database.ExecuteSqlRawAsync("SELECT 1;"));

    //        Assert.That(ex, Is.Not.Null);
    //        Assert.That(interceptor.Attempts, Is.EqualTo(1));
    //    }
    //    finally
    //    {
    //        await scope.DisposeAsync();
    //        factory.Dispose();
    //    }
    //}


    [Test]
    public async Task Given_NonTransientSqlFailure_When_Executed_Then_ItEscapesResiliencePipeline()
    {
        var overrides = BuildOverrides(
            ("DatabaseConnectionSettings:EnableRetryOnFailure", "true"),
            ("DatabaseConnectionSettings:MaxRetryAttempts", "3"),
            ("DatabaseConnectionSettings:MaxRetryDelaySeconds", "1"));

        var (factory, scope, db) = await CreateDbAsync<Db1DbContext>(overrides);

        try
        {
            var ex = Assert.ThrowsAsync<SqlException>(async () =>
                await db.Database.ExecuteSqlRawAsync("SELECT * FROM dbo.__TableDoesNotExist__"));

            Assert.That(ex, Is.Not.Null);
            Assert.That(ex!.Number, Is.EqualTo(208)); // invalid object name
        }
        finally
        {
            await scope.DisposeAsync();
            factory.Dispose();
        }
    }
    #endregion

    [Test]
    public async Task Should_Retry_When_Transient_Delay_Occurs()
    {
        // 1. Create the state. No global toggle needed here.
        var chaosState = new ChaosState();

        // 2. Subscribe once. (In a real project, do this once in a [OneTimeSetUp])
        using var subscription = DiagnosticListener.AllListeners.Subscribe(new ChaosSubscriber(chaosState));

        var overrides = BuildOverrides(
            ("DatabaseConnectionSettings:CommandTimeout", "1"),
            ("DatabaseConnectionSettings:EnableRetryOnFailure", "true"),
            ("DatabaseConnectionSettings:MaxRetryAttempts", "3"),
            ("DatabaseConnectionSettings:MaxRetryDelaySeconds", "1"));

        var (factory, scope, db) = await CreateDbAsync<Db1DbContext>(overrides);

        try
        {
            // 3. Set the flow-local variable to TRUE
            ChaosState.LocalIsActive.Value = true;

            await db.Database.ExecuteSqlRawAsync("SELECT 1;");

            Assert.That(chaosState.Attempts, Is.EqualTo(2));
        }
        finally
        {
            ChaosState.LocalIsActive.Value = false;
            await scope.DisposeAsync();
            factory.Dispose();
        }
    }

    private class ChaosState
    {
        // This value is unique to the current "thread" or async flow
        public static readonly AsyncLocal<bool> LocalIsActive = new();
        public int Attempts;
    }

    private class ChaosObserver(ChaosState state) : IObserver<KeyValuePair<string, object>>
    {
        public void OnNext(KeyValuePair<string, object> pair)
        {
            // Rule: Only fire if THIS specific async flow has the toggle ON
            if (ChaosState.LocalIsActive.Value != true) return;

            if (pair.Key == "Microsoft.EntityFrameworkCore.Database.Command.CommandExecuting")
            {
                var data = (dynamic)pair.Value;
                var current = Interlocked.Increment(ref state.Attempts);

                if (current == 1)
                {
                    data.Command.CommandText = $"WAITFOR DELAY '00:00:05'; {data.Command.CommandText}";
                }
            }
        }
        public void OnError(Exception _) { }
        public void OnCompleted() { }
    }

    private class ChaosSubscriber(ChaosState state) : IObserver<DiagnosticListener>
    {
        public void OnNext(DiagnosticListener value)
        {
            if (value.Name == "Microsoft.EntityFrameworkCore")
                value.Subscribe(new ChaosObserver(state));
        }
        public void OnError(Exception _) { }
        public void OnCompleted() { }
    }

}
