using System.Collections.Concurrent;
using ImmunoCare.Api.Hosting;
using ImmunoCare.Application.Notifications;
using ImmunoCare.Domain.Messaging;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;

namespace ImmunoCare.IntegrationTests;

/// <summary>The outbox worker (outbox-dispatcher.md): when it runs, one scope per message, and carrying on after an error.</summary>
public sealed class OutboxDispatcherWorkerTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    [Fact]
    public void InAutomatedTests_TheWorkerIsRegistered_ButOff()
    {
        var worker = Assert.Single(factory.Services.GetServices<IHostedService>().OfType<OutboxDispatcherWorker>());
        Assert.False(worker.IsEnabled);
        Assert.Null(worker.ExecuteTask);
        Assert.True(factory.Services.GetRequiredService<OutboxDispatcherSettings>().Enabled);
    }

    [Theory]
    [InlineData("PollSeconds")]
    [InlineData("MaxAgeHours")]
    public void ASettingBelowOne_StopsTheStart(string setting)
    {
        using var host = factory.WithWebHostBuilder(builder => builder.UseSetting($"Notifications:Dispatcher:{setting}", "0"));
        Assert.Contains("Notifications:Dispatcher", Assert.ThrowsAny<Exception>(() => host.Services).ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TurnedOff_ItNeverLooksAtTheOutbox()
    {
        var outbox = new FakeOutbox(1);
        using var worker = Worker(outbox, started: true, new OutboxDispatcherSettings { Enabled = false });

        await worker.StartAsync(CancellationToken.None);

        Assert.Null(worker.ExecuteTask);
        Assert.Empty(outbox.Scopes);
    }

    [Fact]
    public async Task ItWaitsForTheStartupTasks()
    {
        var outbox = new FakeOutbox(1);
        using var worker = Worker(outbox, started: false);

        await worker.StartAsync(CancellationToken.None);
        await Task.Delay(100);
        await worker.StopAsync(CancellationToken.None).WaitAsync(Patience);

        Assert.Empty(outbox.Scopes);
    }

    [Fact]
    public async Task ItEmptiesTheOutbox_EachMessageInItsOwnScope_EvenAfterTheDatabaseWasAway()
    {
        var outbox = new FakeOutbox(3, failures: 2);
        using var worker = Worker(outbox, started: true);

        await worker.StartAsync(CancellationToken.None);
        await outbox.Emptied.Task.WaitAsync(Patience);
        await worker.StopAsync(CancellationToken.None).WaitAsync(Patience);

        Assert.Equal(3, outbox.Processed);
        Assert.Equal(outbox.Scopes.Count, outbox.Scopes.Distinct().Count());
    }

    private static OutboxDispatcherWorker Worker(FakeOutbox outbox, bool started, OutboxDispatcherSettings? settings = null)
    {
        var services = new ServiceCollection()
            .AddSingleton(outbox)
            .AddSingleton<IOutboxDispatchStore>(new NoBacklog())
            .AddScoped<IOutboxDispatcher, FakeDispatcher>()
            .BuildServiceProvider();
        var status = new StartupTaskStatus();
        if (started)
        {
            // Without tasks, the runner marks the instance ready at once.
            new StartupTaskRunner([], services.GetRequiredService<IServiceScopeFactory>(), null!, status, NullLogger<StartupTaskRunner>.Instance)
                .StartAsync(CancellationToken.None).GetAwaiter().GetResult();
        }

        return new OutboxDispatcherWorker(
            services.GetRequiredService<IServiceScopeFactory>(), status, settings ?? new OutboxDispatcherSettings(), new OutboxMetrics(TimeProvider.System),
            new HostingEnvironment { EnvironmentName = "Production" }, NullLogger<OutboxDispatcherWorker>.Instance)
        {
            PollDelay = TimeSpan.FromMilliseconds(10),
        };
    }

    private sealed class FakeOutbox(int messages, int failures = 0)
    {
        private int left = messages;
        private int failuresLeft = failures;

        public ConcurrentQueue<object> Scopes { get; } = new();

        public int Processed => messages - left;

        public TaskCompletionSource Emptied { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public OutboxDispatch? Next(object scope)
        {
            Scopes.Enqueue(scope);
            if (failuresLeft-- > 0)
            {
                throw new TimeoutException();
            }

            if (left == 0)
            {
                Emptied.TrySetResult();
                return null;
            }

            return new OutboxDispatch(left--, "MedicalRequestApproved", OutboxOutcome.Notified, 1);
        }
    }

    private sealed class FakeDispatcher(FakeOutbox outbox) : IOutboxDispatcher
    {
        public Task<OutboxDispatch?> DispatchNextAsync(CancellationToken cancellationToken) => Task.FromResult(outbox.Next(this));
    }

    private sealed class NoBacklog : IOutboxDispatchStore
    {
        public Task<IOutboxDispatchSession?> ClaimAsync(IReadOnlyList<string> types, DateTimeOffset now, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task RecordFailureAsync(int messageId, int attempts, string error, DateTimeOffset? retryAt, DateTimeOffset now, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<OutboxBacklog> BacklogAsync(IReadOnlyList<string> types, CancellationToken cancellationToken) => Task.FromResult(new OutboxBacklog(0, null));
    }
}
