using System.Reflection;
using System.Data.Common;
using Polly.CircuitBreaker;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using ApiSqlDatabaseResilience.Data;
using Microsoft.Extensions.Configuration;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ApiSqlDatabaseResilience.Tests;

[TestFixture]
public class DatabaseResilienceTests
{
    private IConfiguration _configuration = null!;
    private readonly string _baseConnectionStr = "Server=(localdb)\\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=True;";
    private string _apiDbConn = null!;
    private string _customerDbConn = null!;
    private ServiceProvider _serviceProvider = null!;
    private IServiceScope _serviceScope = null!;
    private UniversalSqlChaosInterceptor _interceptor = null!;

    [OneTimeSetUp]
    public async Task GlobalSetup()
    {
        _apiDbConn = $"{_baseConnectionStr}Database=TestProductDb{Guid.NewGuid()};";
        _customerDbConn = $"{_baseConnectionStr}Database=TestCustomerDb{Guid.NewGuid()};";

        await EnsureCreated<Db1DbContext>(_apiDbConn);
        await EnsureCreated<Db2DbContext>(_customerDbConn);

        var settings = new Dictionary<string, string> {
            {"ConnectionStrings:ApiDatabase", _apiDbConn},
            {"ConnectionStrings:CustomerDatabase", _customerDbConn},
            {"DatabaseConnectionSettings:EnableRetryOnFailure", "true"},
            {"DatabaseConnectionSettings:MinPoolSize", "1"},
            {"DatabaseConnectionSettings:MaxRetryAttempts", "2"},
            {"DatabaseConnectionSettings:MaxRetryDelaySeconds", "1"},
            {"ResilienceSettings:FailureRatio", "0.5"},
            {"ResilienceSettings:MinimumThroughput", "2"},
            {"ResilienceSettings:SamplingDurationSeconds", "30"},
            {"ResilienceSettings:BreakDurationSeconds", "2"}
        };

        _configuration = new ConfigurationBuilder().AddInMemoryCollection(settings!).Build();
    }

    [TearDown]
    public void TestTearDown()
    {
        _interceptor = null!;
        _serviceScope.Dispose();
        _serviceScope = null!;
        _serviceProvider?.Dispose();
        _serviceProvider = null!;
    }

    [OneTimeTearDown]
    public async Task GlobalTearDown()
    {
        await EnsureDeleted<Db1DbContext>(_apiDbConn);
        await EnsureDeleted<Db2DbContext>(_customerDbConn);
    }

    private static async Task EnsureCreated<TContext>(string conn) where TContext : DbContext
    {
        var options = new DbContextOptionsBuilder<TContext>().UseSqlServer(conn).Options;
        using var context = (TContext)Activator.CreateInstance(typeof(TContext), options)!;
        await context.Database.EnsureDeletedAsync();
        await context.Database.EnsureCreatedAsync();
    }

    private static async Task EnsureDeleted<TContext>(string conn) where TContext : DbContext
    {
        var options = new DbContextOptionsBuilder<TContext>().UseSqlServer(conn).Options;
        using var context = (TContext)Activator.CreateInstance(typeof(TContext), options)!;
        await context.Database.EnsureDeletedAsync();
    }

    private (TContext DbContext, UniversalSqlChaosInterceptor Interceptor) CreateServiceProviderWithChaos<TContext>(bool startWithChaos = false, int? errorCode = null, int? failureThreshold = null) where TContext : DbContext
    {
        var (provider, interceptor) = CreateServiceProviderWithChaos(startWithChaos, errorCode, failureThreshold);
        var dbContext = provider.GetRequiredService<TContext>();
        return (dbContext, interceptor);
    }

    private (IServiceProvider Provider, UniversalSqlChaosInterceptor Interceptor) CreateServiceProviderWithChaos(bool startWithChaos = false, int? errorCode = null, int? failureThreshold = null)
    {
        if (_serviceProvider is not null)
        {
            throw new InvalidOperationException("Service provider is already created.");
        }
        var interceptorInstance = new UniversalSqlChaosInterceptor(startWithChaos, errorCode, failureThreshold);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(interceptorInstance);
        services.AddDatabaseServices(_configuration, [interceptorInstance]);

        var sp = services.BuildServiceProvider();
        var resolvedInterceptor = sp.GetRequiredService<UniversalSqlChaosInterceptor>();
        var scope = sp.CreateScope();
        _serviceProvider = sp;
        _serviceScope = scope;
        _interceptor = resolvedInterceptor;
        return (_serviceProvider, resolvedInterceptor);
    }

    [Test]
    public async Task ExecutionStrategy_ShouldSucceedImmediately_WhenChaosIsDisabled()
    {
        // Arrange
        var (db, interceptor) = CreateServiceProviderWithChaos<Db1DbContext>(startWithChaos: false);

        // Act
        var result = await db.Products.AnyAsync();

        // Assert
        Assert.That(result, Is.False.Or.True);
        Assert.That(interceptor.ActualFailures, Is.EqualTo(0));
    }

    [Test]
    public async Task ExecutionStrategy_ShouldIgnoreNonTransientErrors()
    {
        // Arrange
        var (dbContext, interceptor) = CreateServiceProviderWithChaos<Db1DbContext>(startWithChaos: true, errorCode: (int)PermanentSqlError.PrimaryKeyViolation);
        // Act & Assert
        Assert.ThrowsAsync<SqlException>(async () => await dbContext.Products.AnyAsync());
        Assert.That(interceptor.ActualFailures, Is.EqualTo(1));
    }

    [Test]
    public async Task ExecutionStrategy_ExhaustsRetries_ThrowsException()
    {
        // Arrange
        var (dbContext, interceptor) = CreateServiceProviderWithChaos<Db1DbContext>(startWithChaos: true);

        // Act & Assert
        Assert.ThrowsAsync<RetryLimitExceededException>(async () => await dbContext.Products.AnyAsync());
        Assert.That(interceptor.ActualFailures, Is.EqualTo(3));
    }

    [Test]
    public async Task ExecutionStrategy_ShouldRetryThenSucceed_WhenTransientErrorOccurs()
    {
        // Arrange
        var (dbContext, interceptor) = CreateServiceProviderWithChaos<Db1DbContext>(startWithChaos: true, failureThreshold: 2);

        // Act & Assert
        await dbContext.Products.AnyAsync();
        Assert.That(interceptor.TotalChaosFailures, Is.EqualTo(2));
    }

    [Test]
    public async Task CircuitBreaker_ShouldOpen_WhenFailuresExceedThreshold()
    {
        // Arrange
        var (dbContext, interceptor) = CreateServiceProviderWithChaos<Db1DbContext>(startWithChaos: true);

        // Act & Assert
        Assert.ThrowsAsync<RetryLimitExceededException>(async () => await dbContext.Products.AnyAsync());
        Assert.ThrowsAsync<RetryLimitExceededException>(async () => await dbContext.Products.AnyAsync());
        Assert.ThrowsAsync<BrokenCircuitException>(async () => await dbContext.Products.AnyAsync());
        Assert.That(interceptor.ActualFailures, Is.EqualTo(6), "Circuit should be open now.");
    }

    [Test]
    public async Task CircuitBreaker_ShouldReset_AfterBreakDuration()
    {
        // Arrange
        var (dbContext, interceptor) = CreateServiceProviderWithChaos<Db1DbContext>(startWithChaos: true);

        Assert.ThrowsAsync<RetryLimitExceededException>(async () => await dbContext.Products.AnyAsync());
        Assert.ThrowsAsync<RetryLimitExceededException>(async () => await dbContext.Products.AnyAsync());
        Assert.ThrowsAsync<BrokenCircuitException>(async () => await dbContext.Products.AnyAsync());

        // Act & Assert
        interceptor.DisableChaos();
        await Task.Delay(2200);
        Assert.DoesNotThrowAsync(async () => await dbContext.Products.AnyAsync());
    }

    [Test]
    public async Task CircuitBreaker_ShouldEnterHalfOpen_AndCloseOnSuccess()
    {
        // Arrange
        var (dbContext, interceptor) = CreateServiceProviderWithChaos<Db1DbContext>(startWithChaos: true);

        Assert.ThrowsAsync<RetryLimitExceededException>(async () => await dbContext.Products.AnyAsync());
        Assert.ThrowsAsync<RetryLimitExceededException>(async () => await dbContext.Products.AnyAsync());
        Assert.ThrowsAsync<BrokenCircuitException>(async () => await dbContext.Products.AnyAsync());

        interceptor.DisableChaos();
        await Task.Delay(2100);
        Assert.DoesNotThrowAsync(async () => await dbContext.Products.AnyAsync());
        interceptor.EnableChaos();

        // Act & Assert
        Assert.ThrowsAsync<RetryLimitExceededException>(async () => await dbContext.Products.AnyAsync());
        Assert.That(interceptor.ActualFailures, Is.EqualTo(3));
    }

    [Test]
    public async Task CircuitBreaker_Isolation_FailureInDb1_ShouldNotAffectDb2()
    {
        // Arrange
        var (provider, interceptor) = CreateServiceProviderWithChaos();
        var dbContext1 = provider.GetRequiredService<Db1DbContext>();
        var dbContext2 = provider.GetRequiredService<Db2DbContext>();

        // Act & Assert: Trip the circuit for Db1
        interceptor.EnableChaos();
        Assert.ThrowsAsync<RetryLimitExceededException>(async () => await dbContext1.Products.AnyAsync());
        Assert.ThrowsAsync<RetryLimitExceededException>(async () => await dbContext1.Products.AnyAsync());
        Assert.ThrowsAsync<BrokenCircuitException>(async () => await dbContext1.Products.AnyAsync());

        // Act & Assert: Db2 should still be healthy because it has its own Pipeline instance
        interceptor.DisableChaos();
        Assert.DoesNotThrowAsync(async () => await dbContext2.Customers.AnyAsync());

        // Assert: Db1 should still be in open state
        interceptor.EnableChaos();
        Assert.ThrowsAsync<BrokenCircuitException>(async () => await dbContext1.Products.AnyAsync());
    }
}

public class UniversalSqlChaosInterceptor(bool isChaosEnabled, int? errorCode = null, int? failureThreshold = null) : DbCommandInterceptor
{
    private bool _isChaosEnabled = isChaosEnabled;
    private readonly int? _failureThreshold = failureThreshold;
    private readonly int? _errorCode = errorCode;
    public int ActualFailures { get; private set; } = 0;
    public int TotalChaosFailures { get; private set; } = 0;

    public void ResetFailures() => ActualFailures = 0;
    public void EnableChaos() => _isChaosEnabled = true;
    public void DisableChaos() { ResetFailures(); _isChaosEnabled = false; }

    private void TriggerChaos()
    {
        if (_isChaosEnabled)
        {
            if (_failureThreshold.HasValue && ActualFailures >= _failureThreshold)
            {
                DisableChaos();
                return;
            }
            ActualFailures++;
            TotalChaosFailures++;
            throw SqlExceptionHelper.CreateTransientException(_errorCode);
        }
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand c, CommandEventData d, InterceptionResult<int> r) { TriggerChaos(); return r; }
    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand c, CommandEventData d, InterceptionResult<DbDataReader> r) { TriggerChaos(); return r; }
    public override InterceptionResult<object> ScalarExecuting(DbCommand c, CommandEventData d, InterceptionResult<object> r) { TriggerChaos(); return r; }
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand c, CommandEventData d, InterceptionResult<int> r, CancellationToken t = default) { TriggerChaos(); return new(r); }
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand c, CommandEventData d, InterceptionResult<DbDataReader> r, CancellationToken t = default) { TriggerChaos(); return new(r); }
    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand c, CommandEventData d, InterceptionResult<object> r, CancellationToken t = default) { TriggerChaos(); return new(r); }
}

public static class SqlExceptionHelper
{
    public static SqlException CreateTransientException(int? number = null)
    {
        number ??= (int)TransientSqlError.DatabaseUnavailable;
        var collection = (SqlErrorCollection)Activator.CreateInstance(typeof(SqlErrorCollection), true)!;
        var error = (SqlError)Activator.CreateInstance(typeof(SqlError), BindingFlags.NonPublic | BindingFlags.Instance, null,
            new object[] { number, (byte)0, (byte)0, "", "", "", 0, null! }, null)!;
        typeof(SqlErrorCollection).GetMethod("Add", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(collection, new[] { error });
        return (SqlException)Activator.CreateInstance(typeof(SqlException), BindingFlags.NonPublic | BindingFlags.Instance, null,
            new object[] { "Chaos Error", collection, null, Guid.NewGuid() }, null)!;
    }
}

enum TransientSqlError
{
    DatabaseUnavailable = 40613,
    ConnectionTimeout = -2,
    NetworkError = 121,
    Deadlock = 1205
}

enum PermanentSqlError
{
    PrimaryKeyViolation = 2627,
    ForeignKeyViolation = 547,
    InvalidObjectName = 208,
    PermissionDenied = 229
}