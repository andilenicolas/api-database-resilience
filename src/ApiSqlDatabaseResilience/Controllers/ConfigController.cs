using ApiSqlDatabaseResilience.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ApiSqlDatabaseResilience.Controllers;

[ApiController]
[Route("api/config")]
public class ConfigController : ControllerBase
{
    private readonly Db1DbContext _db;

    public ConfigController(Db1DbContext db) => _db = db;

    [HttpGet("timeout")]
    public int GetTimeout() => _db.Database.GetCommandTimeout() ?? 0;
}