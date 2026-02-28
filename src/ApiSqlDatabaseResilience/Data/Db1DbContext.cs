using Microsoft.EntityFrameworkCore;
using ApiSqlDatabaseResilience.Entities;

namespace ApiSqlDatabaseResilience.Data;

public class Db1DbContext(DbContextOptions<Db1DbContext> options) : DbContext(options)
{
  public DbSet<Product> Products { get; set; }

  protected override void OnModelCreating(ModelBuilder modelBuilder) =>
    modelBuilder.Entity<Product>().Property(e => e.Price).HasPrecision(18, 2);
}
