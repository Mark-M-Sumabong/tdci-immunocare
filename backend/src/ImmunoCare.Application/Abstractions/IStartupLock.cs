namespace ImmunoCare.Application.Abstractions;

/// <summary>
/// One lock across every instance of the API, held while the start-up tasks run (platform-hardening.md, section 2.1).
/// A second instance waits for it, so two instances never run the tasks at the same time. Implemented in Infrastructure
/// as a PostgreSQL advisory lock: no table, and the lock is released when its connection closes, even after a crash.
/// </summary>
public interface IStartupLock
{
    /// <summary>Waits until the lock is free and takes it. Dispose the result to release it.</summary>
    Task<IAsyncDisposable> AcquireAsync(CancellationToken cancellationToken);
}
