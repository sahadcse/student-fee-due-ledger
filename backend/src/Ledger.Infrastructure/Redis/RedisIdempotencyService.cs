using System.Text.Json;
using Ledger.Application.Interfaces;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Ledger.Infrastructure.Redis;

public sealed class RedisIdempotencyService(
    IConnectionMultiplexer redis,
    ILogger<RedisIdempotencyService> logger) : IIdempotencyService
{
    private static readonly TimeSpan Ttl = TimeSpan.FromHours(24);

    private sealed record Stored(int StatusCode, string JsonBody);

    private static string Key(string scope, string idempotencyKey) => $"idemp:{scope}:{idempotencyKey}";

    public async Task<IdempotentResponse?> GetAsync(string scope, string idempotencyKey, CancellationToken ct = default)
    {
        try
        {
            var raw = await redis.GetDatabase().StringGetAsync(Key(scope, idempotencyKey));
            if (raw.IsNullOrEmpty) return null;
            var stored = JsonSerializer.Deserialize<Stored>((string)raw!);
            return stored is null ? null : new IdempotentResponse(stored.StatusCode, stored.JsonBody);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException or JsonException)
        {
            logger.LogWarning(ex, "Idempotency lookup failed; DB unique indexes still prevent duplicates.");
            return null;
        }
    }

    public async Task SetAsync(string scope, string idempotencyKey, int statusCode, string jsonBody, CancellationToken ct = default)
    {
        try
        {
            var payload = JsonSerializer.Serialize(new Stored(statusCode, jsonBody));
            await redis.GetDatabase().StringSetAsync(Key(scope, idempotencyKey), payload, Ttl);
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            logger.LogWarning(ex, "Idempotency store failed; continuing.");
        }
    }
}
