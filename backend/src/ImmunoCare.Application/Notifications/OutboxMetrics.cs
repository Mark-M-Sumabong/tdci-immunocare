using System.Diagnostics.Metrics;

namespace ImmunoCare.Application.Notifications;

/// <summary>
/// The dispatcher's metrics (docs/operations/notifications.md): types, outcomes and counts, never an id or a person.
/// The two gauges are the whole database's figures as this instance last read them, so combine instances with max, not sum.
/// </summary>
public sealed class OutboxMetrics : IDisposable
{
    public const string MeterName = "ImmunoCare.Outbox";

    private readonly Meter meter = new(MeterName);
    private readonly Counter<long> processed;
    private readonly Counter<long> failedAttempts;
    private readonly Counter<long> notices;
    private readonly TimeProvider clock;
    private OutboxBacklog backlog = new(0, null);

    public OutboxMetrics(TimeProvider clock)
    {
        this.clock = clock;
        processed = meter.CreateCounter<long>("immunocare.outbox.processed", description: "Outbox messages finished, by type and outcome.");
        failedAttempts = meter.CreateCounter<long>("immunocare.outbox.failed_attempts", description: "Failed attempts, by type.");
        notices = meter.CreateCounter<long>("immunocare.outbox.notices", description: "In-app notices written, by message type.");
        meter.CreateObservableGauge("immunocare.outbox.waiting", () => Volatile.Read(ref backlog).Waiting, description: "Messages not finished yet, without the crew's.");
        meter.CreateObservableGauge("immunocare.outbox.oldest_waiting_age", OldestAge, "s", "The age of the oldest of them.");
    }

    public void Record(OutboxDispatch dispatch)
    {
        var type = new KeyValuePair<string, object?>("type", dispatch.Type);
        if (dispatch.Error is not null)
        {
            failedAttempts.Add(1, type);
        }

        if (dispatch.Outcome is { } outcome)
        {
            processed.Add(1, type, new KeyValuePair<string, object?>("outcome", outcome.ToString()));
        }

        if (dispatch.Notified > 0)
        {
            notices.Add(dispatch.Notified, type);
        }
    }

    public void Record(OutboxBacklog current) => Volatile.Write(ref backlog, current);

    public void Dispose() => meter.Dispose();

    private double OldestAge() => Volatile.Read(ref backlog).OldestAt is { } at ? Math.Max(0, (clock.GetUtcNow() - at).TotalSeconds) : 0;
}
