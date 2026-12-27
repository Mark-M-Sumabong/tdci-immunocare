using System.Data.Common;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Messaging;

namespace ImmunoCare.Application.Notifications;

/// <summary>The <c>Notifications:Dispatcher</c> settings (docs/operations/notifications.md).</summary>
public sealed class OutboxDispatcherSettings
{
    public const string Section = "Notifications:Dispatcher";

    public bool Enabled { get; init; } = true;

    /// <summary>The wait between looks at the outbox once it is empty.</summary>
    public int PollSeconds { get; init; } = 10;

    /// <summary>A message older than this is closed unsent, e.g. after the dispatcher was off for a while.</summary>
    public int MaxAgeHours { get; init; } = 72;
}

/// <summary>What became of one message.</summary>
/// <param name="Outcome">Null when the attempt failed and will be repeated.</param>
public sealed record OutboxDispatch(int MessageId, string Type, OutboxOutcome? Outcome, int Notified = 0, string? Error = null);

/// <summary>The messages the dispatcher should have taken by now.</summary>
/// <param name="OldestAt">When the oldest was written; null when none wait.</param>
public sealed record OutboxBacklog(long Waiting, DateTimeOffset? OldestAt);

/// <summary>The dispatcher's database work (Infrastructure).</summary>
public interface IOutboxDispatchStore
{
    /// <summary>
    /// Starts a transaction and locks the oldest due message of these types, skipping any that another instance has
    /// locked; null when there is none. From then on the scope works in the message's client, so it takes one message.
    /// </summary>
    Task<IOutboxDispatchSession?> ClaimAsync(IReadOnlyList<string> types, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Records a failed attempt in a transaction of its own, after the session was disposed. Does nothing when another
    /// instance has taken the message meanwhile.
    /// </summary>
    /// <param name="attempts">The message's failed attempts when it was claimed.</param>
    Task RecordFailureAsync(int messageId, int attempts, string error, DateTimeOffset? retryAt, DateTimeOffset now, CancellationToken cancellationToken);

    Task<OutboxBacklog> BacklogAsync(IReadOnlyList<string> types, CancellationToken cancellationToken);
}

/// <summary>One claimed message's transaction, in its client. Disposing it without committing rolls everything back.</summary>
public interface IOutboxDispatchSession : IAsyncDisposable
{
    OutboxMessage Message { get; }

    /// <summary>Null when the client has no such request.</summary>
    Task<OutboxRequest?> RequestAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>The active users who can approve requests.</summary>
    Task<IReadOnlyList<int>> ApproverUserIdsAsync(int requestId, CancellationToken cancellationToken);

    Task<int?> ChangeRequesterAsync(int changeRequestId, CancellationToken cancellationToken);

    /// <summary>Those of <paramref name="userIds"/> who are active and can open the request now.</summary>
    Task<IReadOnlySet<int>> WhoCanOpenAsync(int requestId, IReadOnlyList<int> userIds, CancellationToken cancellationToken);

    void Add(InAppNotification notification);

    /// <summary>Saves the notices and the message's outcome together: both or neither.</summary>
    Task CommitAsync(CancellationToken cancellationToken);
}

public interface IOutboxDispatcher
{
    /// <summary>
    /// Processes the oldest due message; null when none is due. Needs a scope of its own for each call. A failed attempt
    /// is recorded and returned; an exception means it couldn't even be recorded, e.g. without a database, and the
    /// message is as it was.
    /// </summary>
    Task<OutboxDispatch?> DispatchNextAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Turns outbox messages into in-app notices (outbox-dispatcher.md). Exactly once: a message's notices and its outcome
/// are saved in one transaction, while its row is locked.
/// </summary>
public sealed class OutboxDispatcher(IOutboxDispatchStore store, OutboxDispatcherSettings settings, TimeProvider clock) : IOutboxDispatcher
{
    public async Task<OutboxDispatch?> DispatchNextAsync(CancellationToken cancellationToken)
    {
        (int Id, string Type, int Attempts) claimed;
        string error;
        DateTimeOffset? retryAt;
        await using (var session = await store.ClaimAsync(OutboxRules.Handled, clock.GetUtcNow(), cancellationToken))
        {
            if (session is null)
            {
                return null;
            }

            var message = session.Message;
            claimed = (message.Id, message.Type, message.Attempts);
            try
            {
                var (outcome, notified) = await ProcessAsync(session, cancellationToken);
                message.Finish(outcome, clock.GetUtcNow());
                await session.CommitAsync(cancellationToken);
                return new OutboxDispatch(claimed.Id, claimed.Type, outcome, notified);
            }
            catch (OutboxMessageException exception)
            {
                (error, retryAt) = (exception.Code, null);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                (error, retryAt) = (Describe(exception), OutboxRules.RetryAt(claimed.Attempts + 1, clock.GetUtcNow()));
            }
        }

        // The session is rolled back by now, so the row is free again.
        await store.RecordFailureAsync(claimed.Id, claimed.Attempts, error, retryAt, clock.GetUtcNow(), cancellationToken);
        return new OutboxDispatch(claimed.Id, claimed.Type, retryAt is null ? OutboxOutcome.Failed : null, Error: error);
    }

    private async Task<(OutboxOutcome Outcome, int Notified)> ProcessAsync(IOutboxDispatchSession session, CancellationToken cancellationToken)
    {
        var message = session.Message;
        var rule = OutboxRules.For(message.Type);
        if (rule.Kind is not { } kind)
        {
            return (OutboxOutcome.NotNeeded, 0);
        }

        if (clock.GetUtcNow() - message.OccurredAt > TimeSpan.FromHours(settings.MaxAgeHours))
        {
            return (OutboxOutcome.Expired, 0);
        }

        if (message.PayloadVersion > rule.LatestVersion)
        {
            throw new OutboxMessageException(OutboxMessageException.UnknownVersion);
        }

        var payload = OutboxPayload.Read(message.Payload, message.ClientId);
        if (await session.RequestAsync(payload.RequestId, cancellationToken) is not { } request)
        {
            return (OutboxOutcome.NoRecipients, 0);
        }

        var candidates = OutboxRules.Candidates(
            rule.Audience,
            request,
            rule.Audience == OutboxAudience.Approvers ? await session.ApproverUserIdsAsync(payload.RequestId, cancellationToken) : [],
            message.CreatedBy,
            payload.ChangeRequestId is { } changeRequestId ? await session.ChangeRequesterAsync(changeRequestId, cancellationToken) : null);
        if (candidates.Count == 0)
        {
            return (OutboxOutcome.NoRecipients, 0);
        }

        var readers = await session.WhoCanOpenAsync(payload.RequestId, candidates, cancellationToken);
        var recipients = candidates.Where(readers.Contains).ToList();
        foreach (var userId in recipients)
        {
            session.Add(new InAppNotification
            {
                ClientId = message.ClientId,
                UserId = userId,
                Kind = kind,
                MedicalRequestId = payload.RequestId,
                OutboxMessageId = message.Id,
            });
        }

        return (recipients.Count == 0 ? OutboxOutcome.NoRecipients : OutboxOutcome.Notified, recipients.Count);
    }

    /// <summary>The exception's type, its cause's, and the database's error code; never a message, which can quote data.</summary>
    private static string Describe(Exception exception)
    {
        var cause = exception.GetBaseException();
        var text = ReferenceEquals(cause, exception) ? exception.GetType().Name : $"{exception.GetType().Name}: {cause.GetType().Name}";
        return cause is DbException { SqlState: { } code } ? $"{text} {code}" : text;
    }
}
