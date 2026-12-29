using System.Collections.Concurrent;
using System.Net;
using ImmunoCare.Api.Hosting;
using ImmunoCare.Application.Abstractions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;

namespace ImmunoCare.IntegrationTests;

/// <summary>Platform hardening, Module 1: the start-up tasks run in the background, in order, under one lock.</summary>
public sealed class StartupTaskTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    [Fact]
    public void TheApiRegistersItsTasksInTheirRunningOrder()
    {
        var names = factory.Services.GetServices<IStartupTask>().Select(task => task.Name);

        // Roles first: sign-in needs them. The backfills last: they only fill rows the tabs read; the journal after the cost
        // estimates, so the estimates the cost backfill adds are recorded too.
        Assert.Equal(["standard roles", "OIDC client registration", "standard lookups", "SLA outcome backfill", "Cost estimate backfill", "Request journal backfill", "crew medical records"], names);
    }

    [Fact]
    public void InAutomatedTests_NoTaskIsEnabled_SoTheInstanceIsReadyWithoutADatabase()
    {
        Assert.All(factory.Services.GetServices<IStartupTask>(), task => Assert.False(task.IsEnabled, task.Name));
        Assert.True(factory.Services.GetRequiredService<StartupTaskStatus>().Finished);
    }

    [Fact]
    public async Task Tasks_RunInOrder_WhileTheLockIsHeld_ThenTheInstanceIsReady()
    {
        var journal = new ConcurrentQueue<string>();
        var startupLock = new FakeLock(journal);
        var (runner, status) = Runner([new FakeTask("a", journal), new FakeTask("b", journal)], startupLock, new FakeDatabase(journal));

        await runner.StartAsync(CancellationToken.None);
        await runner.ExecuteTask!.WaitAsync(Patience);

        Assert.Equal(["database checked", "lock taken", "a", "b", "lock released"], journal);
        Assert.True(status.Finished);
    }

    [Fact]
    public async Task AFailingTask_IsLogged_AndTheNextTaskStillRuns()
    {
        var journal = new ConcurrentQueue<string>();
        var (runner, status) = Runner(
            [new FakeTask("broken", journal, fail: true), new FakeTask("after", journal)], new FakeLock(journal), new FakeDatabase(journal));

        await runner.StartAsync(CancellationToken.None);
        await runner.ExecuteTask!.WaitAsync(Patience);

        Assert.Contains("after", journal);
        Assert.Equal("lock released", journal.Last());
        Assert.True(status.Finished);
    }

    [Fact]
    public async Task WhileTheDatabaseIsUnreachable_TheRunnerRetries_AndTakesTheLockOnlyOnceItIsBack()
    {
        var journal = new ConcurrentQueue<string>();
        var (runner, status) = Runner([new FakeTask("a", journal)], new FakeLock(journal), new FakeDatabase(journal, failures: 2));

        await runner.StartAsync(CancellationToken.None);
        await runner.ExecuteTask!.WaitAsync(Patience);

        Assert.Equal(["database down", "database down", "database checked", "lock taken", "a", "lock released"], journal);
        Assert.True(status.Finished);
    }

    [Fact]
    public async Task Stopping_WhileWaitingForTheDatabase_EndsTheWait_AndTheInstanceNeverBecomesReady()
    {
        var journal = new ConcurrentQueue<string>();
        var (runner, status) = Runner([new FakeTask("a", journal)], new FakeLock(journal), new FakeDatabase(journal, failures: int.MaxValue));

        await runner.StartAsync(CancellationToken.None);
        await runner.StopAsync(CancellationToken.None).WaitAsync(Patience);

        Assert.DoesNotContain("lock taken", journal);
        Assert.False(status.Finished);
    }

    [Fact]
    public async Task Ready_Is503_WhileTheStartupTasksRun_And200_OnceTheyFinish()
    {
        var release = new TaskCompletionSource();
        await using var host = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            var journal = new ConcurrentQueue<string>();
            services.AddScoped<IDatabaseConnectivityCheck>(_ => new FakeDatabase(journal));
            services.RemoveAll<IStartupLock>();
            services.AddSingleton<IStartupLock>(new FakeLock(journal));
            services.AddSingleton<IStartupTask>(new FakeTask("slow", journal, waitFor: release.Task));
        }));
        using var client = host.CreateClient();

        // Live answers at once: the tasks don't hold up the start.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/live")).StatusCode);
        var whileRunning = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, whileRunning.StatusCode);
        Assert.Equal("Unhealthy", await whileRunning.Content.ReadAsStringAsync());

        release.SetResult();
        await host.Services.GetServices<IHostedService>().OfType<StartupTaskRunner>().Single().ExecuteTask!.WaitAsync(Patience);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health/ready")).StatusCode);
    }

    private static (StartupTaskRunner Runner, StartupTaskStatus Status) Runner(
        IEnumerable<IStartupTask> tasks, IStartupLock startupLock, IDatabaseConnectivityCheck database)
    {
        var scopes = new ServiceCollection().AddScoped(_ => database).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>();
        var status = new StartupTaskStatus();
        var runner = new StartupTaskRunner(tasks, scopes, startupLock, status, NullLogger<StartupTaskRunner>.Instance)
        {
            RetryDelay = TimeSpan.FromMilliseconds(10),
        };
        return (runner, status);
    }

    private sealed class FakeTask(string name, ConcurrentQueue<string> journal, bool fail = false, Task? waitFor = null) : IStartupTask
    {
        public string Name => name;

        public bool IsEnabled => true;

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            if (waitFor is not null)
            {
                await waitFor.WaitAsync(cancellationToken);
            }

            if (fail)
            {
                throw new InvalidOperationException("Broken on purpose.");
            }

            journal.Enqueue(name);
        }
    }

    private sealed class FakeLock(ConcurrentQueue<string> journal) : IStartupLock
    {
        public Task<IAsyncDisposable> AcquireAsync(CancellationToken cancellationToken)
        {
            journal.Enqueue("lock taken");
            return Task.FromResult<IAsyncDisposable>(new Held(journal));
        }

        private sealed class Held(ConcurrentQueue<string> journal) : IAsyncDisposable
        {
            public ValueTask DisposeAsync()
            {
                journal.Enqueue("lock released");
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class FakeDatabase(ConcurrentQueue<string> journal, int failures = 0) : IDatabaseConnectivityCheck
    {
        private int calls;

        public Task CheckAsync(CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref calls) <= failures)
            {
                journal.Enqueue("database down");
                throw new InvalidOperationException("Database unreachable.");
            }

            journal.Enqueue("database checked");
            return Task.CompletedTask;
        }
    }
}
