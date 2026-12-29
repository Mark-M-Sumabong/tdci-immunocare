using System.Diagnostics;
using ImmunoCare.Api.Authentication;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Abstractions;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ImmunoCare.Api.Hosting;

/// <summary>
/// A job the API runs once at every start, before the instance is ready (platform-hardening.md, section 2.1). It must
/// be safe to run again: it only adds or updates what is missing, so a second instance's run changes nothing.
/// </summary>
public interface IStartupTask
{
    /// <summary>For the log.</summary>
    string Name { get; }

    /// <summary>False when the task has nothing to do here, e.g. in automated tests, which run without a database.</summary>
    bool IsEnabled { get; }

    Task RunAsync(CancellationToken cancellationToken);
}

/// <summary>Whether this instance's start-up tasks have finished; <c>/health/ready</c> waits for it.</summary>
public sealed class StartupTaskStatus
{
    private volatile bool finished;

    public bool Finished => finished;

    internal void MarkFinished() => finished = true;
}

/// <summary>
/// Runs the start-up tasks in the order they are registered, in the background, so the API answers at once and
/// <c>/health/live</c> is never held up. First it waits until the database is reachable and has every migration this
/// version needs (retrying), then it takes <see cref="IStartupLock"/> so only one instance runs the tasks at a time.
/// A task that fails is logged and the next one still runs (Q2: the instance becomes ready, as before).
/// </summary>
public sealed class StartupTaskRunner(
    IEnumerable<IStartupTask> tasks,
    IServiceScopeFactory scopes,
    IStartupLock startupLock,
    StartupTaskStatus status,
    ILogger<StartupTaskRunner> logger) : BackgroundService
{
    private readonly IReadOnlyList<IStartupTask> enabled = [.. tasks.Where(task => task.IsEnabled)];

    /// <summary>The wait between attempts while the database is unreachable or migrations are missing.</summary>
    public TimeSpan RetryDelay { get; init; } = TimeSpan.FromSeconds(10);

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        // Nothing to run (automated tests): ready at once, decided before the host serves its first request.
        if (enabled.Count == 0)
        {
            status.MarkFinished();
            return Task.CompletedTask;
        }

        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await using (await WaitForDatabaseAndLockAsync(stoppingToken))
        {
            foreach (var task in enabled)
            {
                stoppingToken.ThrowIfCancellationRequested();
                var started = Stopwatch.GetTimestamp();
                try
                {
                    await task.RunAsync(stoppingToken);
                    logger.LogInformation(
                        "Start-up task {StartupTask} finished in {ElapsedMs} ms.", task.Name, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds);
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    logger.LogError(exception, "Start-up task {StartupTask} failed; the next tasks still run.", task.Name);
                }
            }
        }

        status.MarkFinished();
        logger.LogInformation("Start-up tasks finished; the instance is ready.");
    }

    private async Task<IAsyncDisposable> WaitForDatabaseAndLockAsync(CancellationToken stoppingToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await using (var scope = scopes.CreateAsyncScope())
                {
                    await scope.ServiceProvider.GetRequiredService<IDatabaseConnectivityCheck>().CheckAsync(stoppingToken);
                }

                return await startupLock.AcquireAsync(stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                // Logged once, not every attempt: /health/ready already reports the database.
                if (attempt == 1)
                {
                    logger.LogWarning(
                        exception,
                        "Start-up tasks are waiting for the database and its migrations; retrying every {RetrySeconds} s.",
                        RetryDelay.TotalSeconds);
                }

                await Task.Delay(RetryDelay, stoppingToken);
            }
        }
    }
}

internal static class StartupTasks
{
    /// <summary>
    /// The start-up tasks, in the order they run. Roles first, because sign-in needs them; then the frontend's OIDC
    /// client; then the standard lookups; then the SLA and cost backfills, which only fill rows the tabs read; then the request journal backfill;
    /// then the crew medical records, which need the lookups.
    /// </summary>
    public static IServiceCollection AddImmunoCareStartupTasks(this IServiceCollection services)
    {
        services.AddSingleton<IStartupTask, SystemRoleRegistration>();
        services.AddSingleton<IStartupTask, SpaClientRegistration>();
        services.AddSingleton<IStartupTask, StandardLookupRegistration>();
        services.AddSingleton<IStartupTask, SlaOutcomeBackfillRegistration>();
        services.AddSingleton<IStartupTask, CostEstimateBackfillRegistration>();
        services.AddSingleton<IStartupTask, RequestJournalBackfillRegistration>();
        services.AddSingleton<IStartupTask, CrewRecordMaintenanceRegistration>();

        services.AddSingleton<StartupTaskStatus>();
        services.AddHostedService<StartupTaskRunner>();
        services.AddHealthChecks().AddCheck<StartupTasksHealthCheck>("startup-tasks", tags: [HealthEndpoints.ReadyTag]);
        return services;
    }

    private sealed class StartupTasksHealthCheck(StartupTaskStatus status) : IHealthCheck
    {
        public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken) =>
            Task.FromResult(status.Finished ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy("Start-up tasks are still running."));
    }
}
