# API SQL Database Resilience - Test Suite

## Overview
This test suite validates the resilience patterns implemented in the API, including retry logic, circuit breaker functionality, and exception handling.

## Test Structure

### 1. **ResilienceIntegrationTests.cs**
Full-stack integration tests using `Microsoft.AspNetCore.Mvc.Testing`.

#### Tests:
- **GetProducts_WhenDatabaseTimesOut_ShouldEventuallyTripCircuitAndReturn503**
  - Simulates 25 consecutive database failures
  - Validates circuit breaker opens after failure threshold (50% of 20 requests)
  - Confirms HTTP 503 response with custom error payload
  
- **GetCustomers_WhenCircuitOpen_ShouldReturn503Immediately**
  - Verifies fail-fast behavior when circuit is already open
  - No database hit occurs - immediate 503 response

**Key Mechanism:**
- Uses `CustomWebApplicationFactory` to inject broken connection strings
- Forces connection timeouts (1 second) to simulate transient failures
- Validates the full flow: EF Core → ExecutionStrategy → Circuit Breaker → Exception Handler

### 2. **ResilienceExceptionHandlerTests.cs**
Unit tests for the `ResilienceExceptionHandler` component.

#### Tests:
- SQL error code mapping (Deadlock, Database Unavailable, etc.)
- HTTP 503 response generation
- Critical logging verification
- JSON response structure validation

**Tested Error Codes:**
- `1205` → Deadlock Victim
- `40613` → Database Unavailable
- `10054` → Connection Reset
- `10060` → Network Timeout
- `10928` → Resource Limit Reached
- `40197` → Service Throttling
- `99999` → General Transient Failure

### 3. **DbContextTests.cs**
Unit tests for `Db1DbContext` and `Db2DbContext`.

#### Tests:
- Entity CRUD operations
- Decimal precision validation (Price field)
- In-memory database isolation

## Configuration

### Test Settings (appsettings.Test.json)
```json
{
  "DatabaseConnectionSettings": {
    "CommandTimeout": 1,
    "EnableRetryOnFailure": true,
    "MaxRetryAttempts": 2
  },
  "ResilienceSettings": {
    "FailureRatio": 0.5,
    "SamplingDurationSeconds": 60,
    "MinimumThroughput": 10,
    "BreakDurationSeconds": 30
  }
}
```

**Rationale:**
- Short timeouts (1s) for fast test execution
- Lower thresholds (10 throughput vs 20 production) for easier circuit tripping
- Shorter break duration (30s vs 120s production) for faster test cycles

## Running the Tests

```bash
# Run all tests
dotnet test

# Run specific test class
dotnet test --filter "FullyQualifiedName~ResilienceIntegrationTests"

# Run with detailed output
dotnet test --logger "console;verbosity=detailed"

# Run with coverage (requires coverlet)
dotnet test /p:CollectCoverage=true
```

## Expected Behavior

### The Retry Loop
1. Request hits `/api/products`
2. `ResilientExecutionStrategy` attempts connection
3. Connection times out after 1s
4. Strategy retries (up to 2 attempts)
5. All retries fail → Circuit Breaker records failure

### Circuit Breaker Transition
1. First 10 requests: Normal retry behavior
2. Requests 11-20: Circuit still closed, retrying
3. At request 20: FailureRatio (50%) threshold met
4. Circuit **OPENS**
5. Requests 21-25: Immediate 503 (no database hit)

### Exception Handler Flow
1. Circuit throws `BrokenCircuitException`
2. `ResilienceExceptionHandler.TryHandleAsync()` catches it
3. Extracts inner `SqlException` error code
4. Maps to friendly error name
5. Returns HTTP 503 with JSON:
```json
{
  "Status": "Service Unavailable",
  "Reason": "Database Unavailable",
  "Instance": "/api/products",
  "RetryAfterSeconds": 30
}
```

## Architecture Notes

### Why CustomWebApplicationFactory?
- **Isolation**: Tests don't require real SQL Server
- **Repeatability**: Invalid connection strings guarantee failures
- **Speed**: No network latency or database warm-up time

### Why Reflection for SqlException?
`SqlException` has internal constructors. We use reflection to create test instances with specific error codes for unit testing the exception handler's error mapping logic.

### Test vs Production Settings
| Setting | Production | Test | Reason |
|---------|-----------|------|--------|
| CommandTimeout | 180s | 1s | Fast test execution |
| SamplingDuration | 600s | 60s | Faster circuit evaluation |
| MinimumThroughput | 20 | 10 | Easier to trip in tests |
| BreakDuration | 120s | 30s | Shorter wait between test runs |

## Troubleshooting

### Tests Timeout
- Check `CommandTimeout` in test config (should be ≤5s for integration tests)
- Verify `CustomWebApplicationFactory` is using invalid connection strings

### Circuit Doesn't Open
- Ensure you're sending enough requests (≥ MinimumThroughput)
- Check FailureRatio calculation (need 50% failures)
- Review SamplingDuration window (all failures must occur within this window)

### Reflection Errors (SqlException Creation)
- Verify `Microsoft.Data.SqlClient` version matches main project
- Check if internal type names changed in newer SQL Client versions

## Future Enhancements
- [ ] Add performance benchmarks (circuit open vs closed response time)
- [ ] Test circuit half-open state recovery
- [ ] Add chaos engineering tests (random failure injection)
- [ ] Integration with real SQL Server in Docker (optional CI/CD pipeline)
- [ ] Add telemetry/metrics validation tests
