using Ledger.Application.Interfaces;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Ledger.Infrastructure.Redis;

public sealed class RedisDistributedLockService(
    IConnectionMultiplexer redis,
    ILogger<RedisDistributedLockService> logger) : IDistributedLockService
{
    // Release only if we still own the lock (token matches).
    private const string ReleaseScript =
        "if redis.call('get', KEYS[1]) == ARGV[1] then return redis.call('del', KEYS[1]) else return 0 end";

    public async Task<IAsyncDisposable?> TryAcquireLockAsync(string resourceKey, TimeSpan expiry, CancellationToken ct = default)
    {
        var key = $"lock:{resourceKey}";
        var token = Guid.NewGuid().ToString("N");

        try
        {
            var db = redis.GetDatabase();
            // SET key token NX PX <ms>
            var acquired = await db.StringSetAsync(key, token, expiry, When.NotExists);
            return acquired ? new LockHandle(db, key, token, logger) : null;
        }
        catch (Exception ex) when (ex is RedisException or TimeoutException)
        {
            logger.LogWarning(ex, "Redis unavailable while locking {Key}; failing open (DB row lock is the source of truth).", key);
            return NoOpLock.Instance;
        }
    }

    private sealed class LockHandle(IDatabase db, string key, string token, ILogger logger) : IAsyncDisposable
    {
        private int _released;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) == 1) return;
            try
            {
                await db.ScriptEvaluateAsync(ReleaseScript, [(RedisKey)key], [(RedisValue)token]);
            }
            catch (Exception ex) when (ex is RedisException or TimeoutException)
            {
                logger.LogWarning(ex, "Failed to release lock {Key}; it will expire via TTL.", key);
            }
        }
    }

    private sealed class NoOpLock : IAsyncDisposable
    {
        public static readonly NoOpLock Instance = new();
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
