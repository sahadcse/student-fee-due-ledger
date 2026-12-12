using System.Text.Json;
using Ledger.Domain.Exceptions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Ledger.Api.Middleware;

public sealed class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex) when (!context.Response.HasStarted)
        {
            var (status, code, message) = Map(ex);
            if (status >= 500) logger.LogError(ex, "Unhandled exception");
            else logger.LogInformation("Handled {Code}: {Message}", code, message);

            context.Response.Clear();
            context.Response.StatusCode = status;
            context.Response.ContentType = "application/json";
            await context.Response.WriteAsync(JsonSerializer.Serialize(new { error = message, code }));
        }
    }

    private static (int Status, string Code, string Message) Map(Exception ex) => ex switch
    {
        DomainValidationException e => (StatusCodes.Status422UnprocessableEntity, "VALIDATION_ERROR", e.Message),
        DomainConflictException e => (StatusCodes.Status409Conflict, "CONFLICT", e.Message),
        EntityNotFoundException e => (StatusCodes.Status404NotFound, "NOT_FOUND", e.Message),
        DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } } =>
            (StatusCodes.Status409Conflict, "DUPLICATE", "A record with the same unique value already exists."),
        BadHttpRequestException or JsonException =>
            (StatusCodes.Status422UnprocessableEntity, "INVALID_REQUEST", "The request body is invalid or malformed."),
        _ => (StatusCodes.Status500InternalServerError, "INTERNAL_ERROR", "An unexpected error occurred.")
    };
}
