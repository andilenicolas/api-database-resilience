using System.Net;

namespace ApiSqlDatabaseResilience.Tests;

using ApiSqlDatabaseResilience.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

public class SampleFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((context, config) =>
        {
            // Adds an in-memory source so we can override settings per-test
            config.AddInMemoryCollection();
        });

        builder.ConfigureServices(services =>
        {
            // Remove the existing DB registration to avoid collisions
            var descriptor = services.SingleOrDefault(d =>
                d.ServiceType == typeof(DbContextOptions<Db1DbContext>));

            if (descriptor != null) services.Remove(descriptor);

            // Use the real LocalDB
            services.AddDbContext<Db1DbContext>(options =>
            {
                options.UseSqlServer("Server=(localdb)\\MSSQLLocalDB;Integrated Security=true;MultipleActiveResultSets=true;Trusted_Connection=True;");
            });
        });
    }
}

[TestFixture]
public class FeatureToggleTests
{
    private SampleFactory _factory;

    [OneTimeSetUp]
    public void Setup() => _factory = new SampleFactory();

    [Test]
    public async Task GetEndpoint_WhenFeatureTrue_ReturnsOk()
    {
        // Arrange
        var client = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("FeatureEnabled", "true");
        }).CreateClient();

        // Act
        var response = await client.GetAsync("/api/Products");

        // Assert
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task GetEndpoint_WhenFeatureFalse_ReturnsNotFound()
    {
        // Arrange
        var client = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("FeatureEnabled", "false");
        }).CreateClient();

        // Act
        var response = await client.GetAsync("/api/Products");

        // Assert
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.NotFound));
    }

    [OneTimeTearDown]
    public void TearDown() => _factory.Dispose();
}