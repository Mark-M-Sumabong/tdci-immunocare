using ImmunoCare.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>Platform hardening, Module 1: the start-up lock on a real PostgreSQL, with the runtime account.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class StartupLockTests(TestDatabase database)
{
    /// <summary>PostgresStartupLock.Key, which is internal to Infrastructure.</summary>
    private const long Key = 0x494D_4D55_4E4F_5354;

    [DatabaseFact]
    public async Task ASecondInstance_WaitsForTheLock_UntilTheFirstReleasesIt()
    {
        // Two service providers: two instances with their own connection pools.
        await using var first = TestDatabase.Services(database.RuntimeConnectionString);
        await using var second = TestDatabase.Services(database.RuntimeConnectionString);

        var held = await first.GetRequiredService<IStartupLock>().AcquireAsync(CancellationToken.None);
        var waiting = second.GetRequiredService<IStartupLock>().AcquireAsync(CancellationToken.None);
        await Task.Delay(TimeSpan.FromMilliseconds(500));
        Assert.False(waiting.IsCompleted);

        await held.DisposeAsync();
        await using (await waiting.WaitAsync(TimeSpan.FromSeconds(10)))
        {
        }
    }

    [DatabaseFact]
    public async Task Waiting_EndsWhenTheInstanceStops()
    {
        await using var first = TestDatabase.Services(database.RuntimeConnectionString);
        await using var second = TestDatabase.Services(database.RuntimeConnectionString);
        await using var held = await first.GetRequiredService<IStartupLock>().AcquireAsync(CancellationToken.None);
        using var stopping = new CancellationTokenSource();

        var waiting = second.GetRequiredService<IStartupLock>().AcquireAsync(stopping.Token);
        await Task.Delay(TimeSpan.FromMilliseconds(200));
        await stopping.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    [DatabaseFact]
    public async Task AfterRelease_NoPooledConnectionKeepsTheLock()
    {
        await using var services = TestDatabase.Services(database.RuntimeConnectionString);
        await using (await services.GetRequiredService<IStartupLock>().AcquireAsync(CancellationToken.None))
        {
        }

        // The released connection is back in the pool, still open: another session must get the lock at once.
        // Taken and given back in one statement, so the test's own pooled connection doesn't keep it either.
        Assert.True(await database.ScalarAsync<bool>($"SELECT pg_try_advisory_lock({Key}) AND pg_advisory_unlock({Key})"));
        Assert.Equal(0L, await database.ScalarAsync<long>("""
            SELECT count(*) FROM pg_locks
            WHERE locktype = 'advisory' AND granted AND database = (SELECT oid FROM pg_database WHERE datname = current_database())
            """));
    }
}
