using ApiSqlDatabaseResilience;
using ApiSqlDatabaseResilience.ExceptionHandlers;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddExceptionHandler<ResilienceExceptionHandler>();
builder.Services.AddProblemDetails();
builder.Services.AddDatabaseServices(builder.Configuration);
builder.Services.AddSwaggerServices();
builder.Services.AddControllers();

var app = builder.Build();

await app.InitializeDatabasesAsync();

if (app.Environment.IsDevelopment())
{
  app.UseSwagger();
  app.UseSwaggerUI(c =>
  {
    c.SwaggerEndpoint("/swagger/v1/swagger.json", "API SQL Database Resilience v1");
    c.RoutePrefix = string.Empty;
  });
}

app.UseExceptionHandler();
if (!app.Environment.IsProduction()) app.UseHttpsRedirection();
app.UseAuthorization();
app.MapControllers();

app.Run();

// Make Program accessible to test project
public partial class Program { }
