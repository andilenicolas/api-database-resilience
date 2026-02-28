using Microsoft.EntityFrameworkCore;
using ApiSqlDatabaseResilience.Data;
using ApiSqlDatabaseResilience.Entities;

namespace ApiSqlDatabaseResilience.Tests;

[TestFixture]
public class DbContextTests
{
  private DbContextOptions<Db1DbContext> _db1Options = null!;
  private DbContextOptions<Db2DbContext> _db2Options = null!;

  [SetUp]
  public void Setup()
  {
    _db1Options = new DbContextOptionsBuilder<Db1DbContext>()
      .UseInMemoryDatabase($"TestDb1_{Guid.NewGuid()}")
      .Options;

    _db2Options = new DbContextOptionsBuilder<Db2DbContext>()
      .UseInMemoryDatabase($"TestDb2_{Guid.NewGuid()}")
      .Options;
  }

  [Test]
  public async Task Db1Context_CanAddAndRetrieveProducts()
  {
    // Arrange
    using var context = new Db1DbContext(_db1Options);
    var product = new Product
    {
      Id = Guid.NewGuid(),
      Name = "Test Product",
      Description = "Test Description",
      Price = 99.99m,
      StockQuantity = 10,
      CreatedAt = DateTime.UtcNow
    };

    // Act
    await context.Products.AddAsync(product);
    await context.SaveChangesAsync();

    // Assert
    var retrieved = await context.Products.FindAsync(product.Id);
    Assert.Multiple(() =>
    {
      Assert.That(retrieved, Is.Not.Null);
      Assert.That(retrieved!.Name, Is.EqualTo("Test Product"));
      Assert.That(retrieved.Price, Is.EqualTo(99.99m));
    });
  }

  [Test]
  public async Task Db2Context_CanAddAndRetrieveCustomers()
  {
    // Arrange
    using var context = new Db2DbContext(_db2Options);
    var customer = new Customer
    {
      Id = Guid.NewGuid(),
      FirstName = "John",
      LastName = "Doe",
      Email = "john.doe@test.com",
      PhoneNumber = "+1-555-0100",
      CreatedAt = DateTime.UtcNow
    };

    // Act
    await context.Customers.AddAsync(customer);
    await context.SaveChangesAsync();

    // Assert
    var retrieved = await context.Customers.FindAsync(customer.Id);
    Assert.Multiple(() =>
    {
      Assert.That(retrieved, Is.Not.Null);
      Assert.That(retrieved!.FirstName, Is.EqualTo("John"));
      Assert.That(retrieved.Email, Is.EqualTo("john.doe@test.com"));
    });
  }

  [Test]
  public async Task Db1Context_PriceHasCorrectPrecision()
  {
    // Arrange
    using var context = new Db1DbContext(_db1Options);
    var product = new Product
    {
      Id = Guid.NewGuid(),
      Name = "Precision Test",
      Description = "Test",
      Price = 123.45m,
      StockQuantity = 1,
      CreatedAt = DateTime.UtcNow
    };

    // Act
    await context.Products.AddAsync(product);
    await context.SaveChangesAsync();

    // Assert
    var retrieved = await context.Products.FindAsync(product.Id);
    Assert.That(retrieved!.Price, Is.EqualTo(123.45m));
  }
}
