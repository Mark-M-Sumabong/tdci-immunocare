using System.Threading.RateLimiting;

namespace ImmunoCare.Api.Hosting;

/// <summary>
/// How often one user may try a number and verification code (crew-medical-records.md, E6). Per user, not per address: the
/// rate limiter in the pipeline runs before anyone is signed in. Counted in this process, like the sign-in limits.
/// </summary>
public sealed class VerifyAttempts : IDisposable
{
    public const int PerMinute = 10;

    private readonly PartitionedRateLimiter<int> limiter = PartitionedRateLimiter.Create<int, int>(userId => RateLimitPartition.GetFixedWindowLimiter(
        userId, _ => new FixedWindowRateLimiterOptions { PermitLimit = PerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));

    /// <returns>False when the user used up this minute's tries.</returns>
    public bool TryUse(int userId)
    {
        using var lease = limiter.AttemptAcquire(userId);
        return lease.IsAcquired;
    }

    public void Dispose() => limiter.Dispose();
}
