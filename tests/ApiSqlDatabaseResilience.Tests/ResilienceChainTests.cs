using ApiSqlDatabaseResilience.Data;
using ApiSqlDatabaseResilience.Entities;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using System.Net;
using System.Text.Json;

namespace ApiSqlDatabaseResilience.Tests;

[TestFixture]
public class ResilienceChainTests
{
    private WebApplicationFactory<Program> _factory = null!;
    private HttpClient _client = null!;
    private static string _connectionString => @"Server=(localdb)\MSSQLLocalDB;Integrated Security=true;MultipleActiveResultSets=true;Trusted_Connection=True;";


    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<DbContextOptions<Db1DbContext>>();
                services.RemoveAll<Db1DbContext>();

                services.AddDbContext<Db1DbContext>((sp, opt) => {
                    var databaseName = $"TestDb1_{Guid.NewGuid():N}";
                    var connectionStr = $"{_connectionString}Database={databaseName};";
                    opt.UseSqlServer(connectionStr);
                    opt.UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking);
                });
            });
        });


        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Db1DbContext>();
        await db.Database.EnsureDeletedAsync();
        await db.Database.EnsureCreatedAsync();

        _client = _factory.CreateClient();
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        _client.Dispose();
        _factory.Dispose();
    }

    [Test]
    public async Task Test_Success()
    {
        var response = await _client.GetAsync("/api/Products");

        Assert.That(response.IsSuccessStatusCode, Is.True);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var contentString = await response.Content.ReadAsStringAsync();
        Assert.That(contentString, Is.Not.Null.And.Not.Empty);
         var products = JsonSerializer.Deserialize<IEnumerable<Product>>(contentString);
        Assert.That(products, Is.Not.Null);
        Assert.That(products.Count(), Is.EqualTo(0));
    }
}
