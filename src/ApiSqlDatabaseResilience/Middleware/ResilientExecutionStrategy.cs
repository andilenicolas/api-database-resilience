using Polly;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ApiSqlDatabaseResilience.Middleware;

/// <summary>
/// A custom SQL Server execution strategy that decorates asynchronous transient 
/// fault handling with a Polly Resilience Pipeline (Circuit Breaker).
/// </summary>
public class ResilientExecutionStrategy : SqlServerRetryingExecutionStrategy
{
  private readonly ResiliencePipeline _pipeline;

  public ResilientExecutionStrategy(
      ExecutionStrategyDependencies dependencies,
      int maxRetryCount,
      TimeSpan maxRetryDelay,
      ResiliencePipeline pipeline)
      : base(dependencies, maxRetryCount, maxRetryDelay, null)
  {
    _pipeline = pipeline;
  }

  public override async Task<TResult> ExecuteAsync<TState, TResult>(
      TState state,
      Func<DbContext, TState, CancellationToken, Task<TResult>> operation,
      Func<DbContext, TState, CancellationToken, Task<ExecutionResult<TResult>>>? verifySucceeded,
      CancellationToken cancellationToken = default)
  {
    // One job: Wrap the base EF retry logic inside our Polly Circuit Breaker
    return await _pipeline.ExecuteAsync(
        async ct => await base.ExecuteAsync(state, operation, verifySucceeded, ct),
        cancellationToken);
  }
}