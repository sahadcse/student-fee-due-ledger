using System.Net.Sockets;
using Ledger.Api.Middleware;
using Ledger.Infrastructure;
using Ledger.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

// Fall back to port 8080 when ASPNETCORE_URLS is not provided.
if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")))
{
    builder.WebHost.UseUrls("http://localhost:8080");
}

builder.Services.AddInfrastructure(builder.Configuration);

builder.Services
    .AddControllers()
    .ConfigureApiBehaviorOptions(o =>
    {
        // Model binding / validation errors -> 422 with the standard error shape.
        o.InvalidModelStateResponseFactory = ctx =>
        {
            var message = string.Join("; ", ctx.ModelState.Values
                .SelectMany(v => v.Errors)
                .Select(e => string.IsNullOrWhiteSpace(e.ErrorMessage) ? "Invalid value." : e.ErrorMessage));
            return new ObjectResult(new { error = message.Length == 0 ? "Invalid request." : message, code = "INVALID_REQUEST" })
            {
                StatusCode = StatusCodes.Status422UnprocessableEntity
            };
        };
    });

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.AllowAnyOrigin().AllowAnyMethod().AllowAnyHeader()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

app.UseMiddleware<ExceptionHandlingMiddleware>();
app.UseCors();

if (app.Configuration.GetValue("Swagger:Enabled", true))
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<LedgerDbContext>();
    var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger("DatabaseMigration");
    const int maxAttempts = 8;

    for (var attempt = 1; ; attempt++)
    {
        try
        {
            await db.Database.MigrateAsync();
            break;
        }
        catch (Exception ex) when (
            attempt < maxAttempts &&
            (ex is NpgsqlException or TimeoutException or SocketException ||
             ex.InnerException is NpgsqlException or TimeoutException or SocketException))
        {
            var delayMs = Math.Min(500 * (1 << (attempt - 1)), 3000);
            logger.LogWarning(
                ex,
                "Database migration attempt {Attempt}/{MaxAttempts} hit a transient startup fault; retrying in {DelayMs}ms...",
                attempt,
                maxAttempts,
                delayMs);
            await Task.Delay(delayMs);
        }
    }
}

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapControllers();

app.Run();

// Exposed for WebApplicationFactory in integration tests.
public partial class Program;
