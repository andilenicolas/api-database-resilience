using Microsoft.EntityFrameworkCore;
using ApiSqlDatabaseResilience.Entities;

namespace ApiSqlDatabaseResilience.Seed;

public static class DatabaseSeeder
{
  public static async Task SeedAsync<T>(DbContext context, IEnumerable<T> data) where T : class
  {
    if (!await context.Set<T>().AnyAsync())
    {
      await context.Set<T>().AddRangeAsync(data);
      await context.SaveChangesAsync();
    }
  }

  public static Product[] GetProducts() =>
  [
    new() { Id = Guid.NewGuid(), Name = "Laptop", Description = "High-performance laptop", Price = 1299.99m, StockQuantity = 50, CreatedAt = DateTime.UtcNow },
    new() { Id = Guid.NewGuid(), Name = "Wireless Mouse", Description = "Ergonomic wireless mouse", Price = 29.99m, StockQuantity = 200, CreatedAt = DateTime.UtcNow },
    new() { Id = Guid.NewGuid(), Name = "Mechanical Keyboard", Description = "RGB mechanical keyboard", Price = 89.99m, StockQuantity = 75, CreatedAt = DateTime.UtcNow },
    new() { Id = Guid.NewGuid(), Name = "USB-C Hub", Description = "7-in-1 USB-C hub", Price = 49.99m, StockQuantity = 120, CreatedAt = DateTime.UtcNow },
    new() { Id = Guid.NewGuid(), Name = "Webcam HD", Description = "1080p HD webcam", Price = 79.99m, StockQuantity = 90, CreatedAt = DateTime.UtcNow }
  ];

  public static Customer[] GetCustomers() =>
  [
    new() { Id = Guid.NewGuid(), FirstName = "John", LastName = "Doe", Email = "john.doe@example.com", PhoneNumber = "+1-555-0101", CreatedAt = DateTime.UtcNow },
    new() { Id = Guid.NewGuid(), FirstName = "Jane", LastName = "Smith", Email = "jane.smith@example.com", PhoneNumber = "+1-555-0102", CreatedAt = DateTime.UtcNow },
    new() { Id = Guid.NewGuid(), FirstName = "Robert", LastName = "Johnson", Email = "robert.johnson@example.com", PhoneNumber = "+1-555-0103", CreatedAt = DateTime.UtcNow },
    new() { Id = Guid.NewGuid(), FirstName = "Emily", LastName = "Williams", Email = "emily.williams@example.com", PhoneNumber = "+1-555-0104", CreatedAt = DateTime.UtcNow },
    new() { Id = Guid.NewGuid(), FirstName = "Michael", LastName = "Brown", Email = "michael.brown@example.com", PhoneNumber = "+1-555-0105", CreatedAt = DateTime.UtcNow }
  ];
}
