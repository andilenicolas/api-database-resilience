using Microsoft.AspNetCore.Http;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Logging;
using Moq;
using Polly.CircuitBreaker;
using ApiSqlDatabaseResilience.ExceptionHandlers;

namespace ApiSqlDatabaseResilience.Tests;

[TestFixture]
public class ResilienceExceptionHandlerTests
{
  private Mock<ILogger<ResilienceExceptionHandler>> _mockLogger = null!;
  private ResilienceExceptionHandler _handler = null!;
  private DefaultHttpContext _httpContext = null!;

  [SetUp]
  public void Setup()
  {
    _mockLogger = new Mock<ILogger<ResilienceExceptionHandler>>();
    _handler = new ResilienceExceptionHandler(_mockLogger.Object);
    _httpContext = new DefaultHttpContext
    {
      Response = { Body = new MemoryStream() }
    };
  }

  [Test]
  public async Task TryHandleAsync_WhenBrokenCircuitException_ShouldReturn503()
  {
    // Arrange
    var brokenCircuitException = new BrokenCircuitException("Circuit is open");

    // Act
    var result = await _handler.TryHandleAsync(_httpContext, brokenCircuitException, CancellationToken.None);

    // Assert
    Assert.Multiple(() =>
    {
      Assert.That(result, Is.True, "Handler should handle BrokenCircuitException");
      Assert.That(_httpContext.Response.StatusCode, Is.EqualTo(StatusCodes.Status503ServiceUnavailable));
    });
  }

  [Test]
  public async Task TryHandleAsync_WhenNormalException_ShouldNotHandle()
  {
    // Arrange
    var normalException = new InvalidOperationException("Some error");

    // Act
    var result = await _handler.TryHandleAsync(_httpContext, normalException, CancellationToken.None);

    // Assert
    Assert.That(result, Is.False, "Handler should not handle non-circuit breaker exceptions");
  }

  [Test]
  public async Task TryHandleAsync_WhenBrokenCircuit_ShouldReturnCorrectJson()
  {
    // Arrange
    var brokenCircuitException = new BrokenCircuitException("Circuit is open");

    // Act
    await _handler.TryHandleAsync(_httpContext, brokenCircuitException, CancellationToken.None);

    // Assert
    _httpContext.Response.Body.Seek(0, SeekOrigin.Begin);
    var responseBody = await new StreamReader(_httpContext.Response.Body).ReadToEndAsync();
    Assert.Multiple(() =>
    {
      Assert.That(responseBody, Does.Contain("Service Unavailable"));
      Assert.That(responseBody, Does.Contain("retryAfterSeconds")); // JSON uses camelCase by default
      Assert.That(responseBody, Does.Contain("30"));
    });
  }

  [Test]
  public async Task TryHandleAsync_ShouldLogCriticalMessage()
  {
    // Arrange
    var brokenCircuitException = new BrokenCircuitException("Circuit is open");
    _httpContext.Request.Path = "/api/test";

    // Act
    await _handler.TryHandleAsync(_httpContext, brokenCircuitException, CancellationToken.None);

    // Assert
    _mockLogger.Verify(
      x => x.Log(
        LogLevel.Critical,
        It.IsAny<EventId>(),
        It.Is<It.IsAnyType>((v, t) => v.ToString()!.Contains("Circuit OPEN")),
        It.IsAny<Exception>(),
        It.IsAny<Func<It.IsAnyType, Exception?, string>>()),
      Times.Once);
  }
}
