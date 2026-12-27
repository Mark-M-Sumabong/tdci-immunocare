using ImmunoCare.Application.Notifications;
using ImmunoCare.Domain.Messaging;

namespace ImmunoCare.Api.Hosting;

/// <summary>
/// Runs the outbox dispatcher in the background (outbox-dispatcher.md): once the start-up tasks have finished, so the
/// database has every migration, it empties the outbox and then looks again every few seconds. Every instance runs one;
/// each message goes to whichever locks it first. Not part of <c>/health/ready</c>: an instance that can't notify can
/// still serve requests.
/// </summary>
public sealed class OutboxDispatcherWorker(
    IServiceScopeFactory scopes,
    StartupTaskStatus startup,
    OutboxDispatcherSettings settings,
    OutboxMetrics metrics,
    IHostEnvironment environment,
    ILogger<OutboxDispatcherWorker> logger) : BackgroundService
{
    /// <summary>Off in automated tests, which run without a database.</summary>
    public bool IsEnabled { get; init; } = settings.Enabled && !environment.IsEnvironment("Testing");

    public TimeSpan PollDelay { get; init; } = TimeSpan.FromSeconds(settings.PollSeconds);

    public override Task StartAsync(CancellationToken cancellationToken)
    {
        if (!IsEnabled)
        {
            logger.LogInformation("The outbox dispatcher is off: notifications wait in the outbox.");
            return Task.CompletedTask;
        }

        return base.StartAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var failing = false;
        while (true)
        {
            if (startup.Finished)
            {
                try
                {
                    await EmptyOutboxAsync(stoppingToken);
                    if (failing)
                    {
                        logger.LogInformation("The outbox dispatcher works again.");
                    }

                    failing = false;
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    // Logged once, not every look: usually the database, which /health/ready reports.
                    if (!failing)
                    {
                        logger.LogWarning(exception, "The outbox can't be processed; retrying every {PollSeconds} s.", PollDelay.TotalSeconds);
                    }

                    failing = true;
                }
            }

            await Task.Delay(PollDelay, stoppingToken);
        }
    }

    private async Task EmptyOutboxAsync(CancellationToken stoppingToken)
    {
        await RecordBacklogAsync(stoppingToken);
        var processed = 0;
        while (await DispatchNextAsync(stoppingToken) is { } dispatch)
        {
            processed++;
            metrics.Record(dispatch);
            Log(dispatch);
        }

        if (processed > 0)
        {
            await RecordBacklogAsync(stoppingToken);
        }
    }

    /// <summary>In a scope of its own: the scope is in the message's client from then on.</summary>
    private async Task<OutboxDispatch?> DispatchNextAsync(CancellationToken stoppingToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IOutboxDispatcher>().DispatchNextAsync(stoppingToken);
    }

    private async Task RecordBacklogAsync(CancellationToken stoppingToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        metrics.Record(await scope.ServiceProvider.GetRequiredService<IOutboxDispatchStore>().BacklogAsync(OutboxRules.Handled, stoppingToken));
    }

    /// <summary>The message's id and type, counts and codes; never who was notified.</summary>
    private void Log(OutboxDispatch dispatch)
    {
        if (dispatch.Outcome == OutboxOutcome.Failed)
        {
            logger.LogError("Outbox message {OutboxMessageId} ({OutboxType}) failed for good: {OutboxError}.", dispatch.MessageId, dispatch.Type, dispatch.Error);
        }
        else if (dispatch.Error is not null)
        {
            logger.LogWarning("Outbox message {OutboxMessageId} ({OutboxType}) failed and will be retried: {OutboxError}.", dispatch.MessageId, dispatch.Type, dispatch.Error);
        }
        else
        {
            logger.LogInformation(
                "Outbox message {OutboxMessageId} ({OutboxType}): {OutboxOutcome}, {NoticeCount} notified.",
                dispatch.MessageId, dispatch.Type, dispatch.Outcome, dispatch.Notified);
        }
    }
}
