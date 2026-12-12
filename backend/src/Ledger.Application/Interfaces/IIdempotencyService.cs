namespace Ledger.Application.Interfaces;

public sealed record IdempotentResponse(int StatusCode, string JsonBody);

public interface IIdempotencyService
{
    /// <summary>Returns the stored response for idemp:{scope}:{idempotencyKey}, or null (also when the store is down).</summary>
    Task<IdempotentResponse?> GetAsync(string scope, string idempotencyKey, CancellationToken ct = default);

    /// <summary>Stores the response for 24 hours. Best effort; failures are swallowed.</summary>
    Task SetAsync(string scope, string idempotencyKey, int statusCode, string jsonBody, CancellationToken ct = default);
}
