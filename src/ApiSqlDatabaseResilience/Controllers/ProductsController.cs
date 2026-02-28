using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using ApiSqlDatabaseResilience.Entities;
using ApiSqlDatabaseResilience.Data;

namespace ApiSqlDatabaseResilience.Controllers;

[ApiController]
[Route("api/[controller]")]
public class ProductsController(Db1DbContext dbContext) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IEnumerable<Product>>> GetProducts(CancellationToken ct)
    {
        var result = await dbContext.Products.ToListAsync(ct);
        return Ok(result);
    }

    [HttpGet("{id}")]
    public async Task<ActionResult<Product>> GetProduct(Guid id, CancellationToken ct)
    {
        var product = await dbContext.Products.FindAsync([id], ct);
        return product == null ? NotFound() : Ok(product);
    }

    [HttpGet("in-stock")]
    public async Task<ActionResult<IEnumerable<Product>>> GetInStockProducts(CancellationToken ct) =>
      Ok(await dbContext.Products.Where(p => p.StockQuantity > 0).OrderBy(p => p.Name).ToListAsync(ct));
}
