using Microsoft.EntityFrameworkCore;
using ApiSqlDatabaseResilience.Entities;

namespace ApiSqlDatabaseResilience.Data;

public class Db2DbContext(DbContextOptions<Db2DbContext> options) : DbContext(options)
{
  public DbSet<Customer> Customers { get; set; }
}
