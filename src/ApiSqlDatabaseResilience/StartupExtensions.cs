using ApiSqlDatabaseResilience.Data;
using ApiSqlDatabaseResilience.Middleware;
using ApiSqlDatabaseResilience.Seed;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.OpenApi;
using Polly;
using Polly.CircuitBreaker;
using Polly.Registry;

namespace ApiSqlDatabaseResilience;

public static class StartupExtensions
{
    public static IServiceCollection AddDatabaseServices(this IServiceCollection services, IConfiguration cfg, IEnumerable<IInterceptor>? interceptors = null)
    {
        services.AddDbContextWithResilience<Db1DbContext>(cfg, "ApiDatabase", interceptors);
        services.AddDbContextWithResilience<Db2DbContext>(cfg, "CustomerDatabase", interceptors);
        return services;
    }

    private static IServiceCollection AddDbContextWithResilience<TContext>(
        this IServiceCollection services,
        IConfiguration cfg,
        string connectionKey,
        IEnumerable<IInterceptor>? interceptors = null)
        where TContext : DbContext
    {
        var res = cfg.GetSection("ResilienceSettings");
        var db = cfg.GetSection("DatabaseConnectionSettings");

        var failureRatio = res.GetValue("FailureRatio", 0.5);
        var samplingDuration = TimeSpan.FromSeconds(res.GetValue("SamplingDurationSeconds", 600));
        var minimumThroughput = res.GetValue("MinimumThroughput", 20);
        var breakDuration = TimeSpan.FromSeconds(res.GetValue("BreakDurationSeconds", 120));

        var commandTimeout = db.GetValue("CommandTimeout", 180);
        var enableRetry = db.GetValue("EnableRetryOnFailure", true);
        var maxRetries = db.GetValue("MaxRetryAttempts", 3);
        var maxRetryDelay = TimeSpan.FromSeconds(db.GetValue("MaxRetryDelaySeconds", 30));
        var minPoolSize = db.GetValue("MinPoolSize", 10);

        var rawConnection = cfg.GetConnectionString(connectionKey)
            ?? throw new InvalidOperationException($"Missing connection string: {connectionKey}");

        var pipelineKey = typeof(TContext).Name;
        services.AddResiliencePipeline(pipelineKey, b =>
            b.AddCircuitBreaker(new CircuitBreakerStrategyOptions
            {
                FailureRatio = failureRatio,
                SamplingDuration = samplingDuration,
                MinimumThroughput = minimumThroughput,
                BreakDuration = breakDuration
            }));

        services.AddDbContext<TContext>((sp, opt) =>
        {
            var pipeline = sp
                .GetRequiredService<ResiliencePipelineProvider<string>>()
                .GetPipeline(pipelineKey);

            var connection = rawConnection.EndsWith(';') ? rawConnection : $"{rawConnection};";
            var connStr = minPoolSize > 0 ? $"{connection}Min Pool Size={minPoolSize};" : connection;

            opt.UseSqlServer(connStr, sql =>
            {
                sql.CommandTimeout(commandTimeout);

                if (enableRetry)
                {
                    sql.ExecutionStrategy(deps =>
                        new ResilientExecutionStrategy(
                            deps,
                            maxRetries,
                            maxRetryDelay,
                            pipeline));
                }
            })
            .AddInterceptors(interceptors is null ?[] : [..interceptors])
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);

        });

        return services;
    }


    public static IServiceCollection AddSwaggerServices(this IServiceCollection services)
    {
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen(c =>
        {
            c.SwaggerDoc("v1", new OpenApiInfo
            {
                Title = "API SQL Database Resilience",
                Version = "v1",
                Description = "API demonstrating SQL database resilience patterns with Polly"
            });
        });
        return services;
    }

    public static async Task<WebApplication> InitializeDatabasesAsync(this WebApplication app)
    {
        // Skip database initialization in test environment
        if (app.Environment.EnvironmentName == "Test")
            return app;

        using var scope = app.Services.CreateScope();
        var sp = scope.ServiceProvider;
        var apiDb = sp.GetRequiredService<Db1DbContext>();
        var customerDb = sp.GetRequiredService<Db2DbContext>();

        await apiDb.Database.EnsureCreatedAsync();
        await customerDb.Database.EnsureCreatedAsync();

        // then seed (also sequential)
        await DatabaseSeeder.SeedAsync(apiDb, DatabaseSeeder.GetProducts());
        await DatabaseSeeder.SeedAsync(customerDb, DatabaseSeeder.GetCustomers());


        return app;
    }
}
