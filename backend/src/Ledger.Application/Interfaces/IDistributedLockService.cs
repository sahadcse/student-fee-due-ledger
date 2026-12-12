namespace Ledger.Application.Interfaces;

public interface IDistributedLockService
{
    /// <summary>
    /// Tries to acquire a lock. Returns null when another holder owns it.
    /// Fails open (returns a no-op handle) when the lock backend is unavailable; the
    /// database row lock remains the ultimate correctness guard.
    /// </summary>
    Task<IAsyncDisposable?> TryAcquireLockAsync(string resourceKey, TimeSpan expiry, CancellationToken ct = default);
}
