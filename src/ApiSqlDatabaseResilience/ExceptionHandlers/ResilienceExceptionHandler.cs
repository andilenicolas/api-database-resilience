using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Storage;
using Polly.CircuitBreaker;

namespace ApiSqlDatabaseResilience.ExceptionHandlers;

public class ResilienceExceptionHandler(ILogger<ResilienceExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext ctx, Exception ex, CancellationToken ct)
    {
        if (ex is RetryLimitExceededException rlee)
        {
            var root = rlee.InnerException ?? rlee;
            var sqlEx = root as SqlException;

            var (code, reason) = Classify(root, sqlEx);

            logger.LogError(rlee,
                "Retries exhausted for {Path}. Reason: {SqlCode} ({Reason}). Msg: {Msg}",
                ctx.Request.Path, code, reason, root.Message);

            ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await ctx.Response.WriteAsJsonAsync(new
            {
                Status = "Service Unavailable",
                Reason = "Retries Exhausted",
                Detail = reason,
                Instance = ctx.Request.Path.ToString(),
                RetryAfterSeconds = 5
            }, ct);

            return true;
        }

        if (ex is not BrokenCircuitException bce) return false;

        var root2 = bce.InnerException ?? bce;
        var sqlEx2 = root2 as SqlException;

        var (code2, reason2) = Classify(root2, sqlEx2);

        logger.LogError(bce,
            "Circuit OPEN for {Path}. Reason: {SqlCode} ({Reason}). Msg: {Msg}",
            ctx.Request.Path, code2, reason2, root2.Message);

        ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await ctx.Response.WriteAsJsonAsync(new
        {
            Status = "Service Unavailable",
            Reason = reason2,
            Instance = ctx.Request.Path.ToString(),
            RetryAfterSeconds = 30
        }, ct);

        return true;
    }

    private static (int Code, string Reason) Classify(Exception root, SqlException? sqlEx)
    {
        if (root is TimeoutException) return (0, "Timeout");

        var code = sqlEx?.Number ?? 0;
        var reason = code switch
        {
            -2 => "Query Timeout",
            1205 => "Deadlock Victim",
            40613 => "Database Unavailable",
            10054 => "Connection Reset",
            10060 => "Network Timeout",
            10928 => "Resource Limit Reached",
            40197 => "Service Throttling",
            _ => code == 0 ? "Unknown Failure" : "General Transient Failure"
        };

        return (code, reason);
    }
}
