using System.Collections.Concurrent;

namespace TufixCp.Services;

/// <summary>
/// Tracks failed login attempts per IP address with 15-minute lockout after 5 consecutive failures.
/// </summary>
public sealed class LoginFailureTracker
{
    private readonly ConcurrentDictionary<string, LoginFailure> _failures = new();
    private const int MaxFailures = 5;
    private readonly TimeSpan _lockoutDuration = TimeSpan.FromMinutes(15);

    public sealed record LoginFailure(int Count, DateTimeOffset LockedUntil);

    public bool IsLocked(string ipAddress)
    {
        if (_failures.TryGetValue(ipAddress, out var failure))
        {
            if (failure.LockedUntil > DateTimeOffset.UtcNow)
            {
                return true;
            }
            // Lockout expired, reset
            _failures.TryRemove(ipAddress, out _);
        }
        return false;
    }

    public void RecordFailure(string ipAddress)
    {
        var now = DateTimeOffset.UtcNow;
        _failures.AddOrUpdate(ipAddress,
            _ => new LoginFailure(1, now.Add(_lockoutDuration)),
            (_, existing) =>
            {
                var newCount = existing.Count + 1;
                if (newCount >= MaxFailures)
                {
                    return new LoginFailure(newCount, now.Add(_lockoutDuration));
                }
                return new LoginFailure(newCount, existing.LockedUntil);
            });
    }

    public void RecordSuccess(string ipAddress) => _failures.TryRemove(ipAddress, out _);

    public TimeSpan? GetRemainingLockout(string ipAddress)
    {
        if (_failures.TryGetValue(ipAddress, out var failure) && failure.LockedUntil > DateTimeOffset.UtcNow)
        {
            return failure.LockedUntil - DateTimeOffset.UtcNow;
        }
        return null;
    }
}