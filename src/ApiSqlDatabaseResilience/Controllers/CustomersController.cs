using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ApiSqlDatabaseResilience.Data;
using ApiSqlDatabaseResilience.Entities;

namespace ApiSqlDatabaseResilience.Controllers;

[ApiController]
[Route("api/[controller]")]
public class CustomersController(Db2DbContext dbContext) : ControllerBase
{
  [HttpGet]
  public async Task<ActionResult<IEnumerable<Customer>>> GetCustomers(CancellationToken ct) =>
    Ok(await dbContext.Customers.ToListAsync(ct));

  [HttpGet("{id}")]
  public async Task<ActionResult<Customer>> GetCustomer(Guid id, CancellationToken ct)
  {
    var customer = await dbContext.Customers.FindAsync(new object[] { id }, ct);
    return customer == null ? NotFound() : Ok(customer);
  }

  [HttpGet("search")]
  public async Task<ActionResult<IEnumerable<Customer>>> SearchCustomers([FromQuery] string? email, CancellationToken ct) =>
    Ok(await dbContext.Customers
      .Where(c => string.IsNullOrWhiteSpace(email) || c.Email.Contains(email))
      .OrderBy(c => c.LastName)
      .ThenBy(c => c.FirstName)
      .ToListAsync(ct));
}
