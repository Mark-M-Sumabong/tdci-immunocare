using System.Reflection;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Notifications;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;

namespace ImmunoCare.UnitTests.Notifications;

/// <summary>The outbox dispatcher (outbox-dispatcher.md): who is told about each message, and what happens when it fails.</summary>
public sealed class OutboxDispatcherTests
{
    private const int ClientId = 3;
    private const int RequestId = 1949;
    private const int MessageId = 77;
    private const int Requester = 21;
    private const int Responsible = 22;
    private const int Approver = 31;
    private const int OtherApprover = 32;
    private const int Actor = 40;

    private static readonly DateTimeOffset Now = new(2026, 12, 28, 2, 0, 0, TimeSpan.Zero);

    // ---- The rules ----

    [Fact]
    public void EveryEventType_HasARule()
    {
        // Every "…Event" record with a Type constant, so a new message type can't be forgotten.
        var written = typeof(OutboxRules).Assembly.GetTypes()
            .Where(t => t.Name.EndsWith("Event", StringComparison.Ordinal) && t.GetMethods().Any(m => m.Name is "ToOutbox" or "ToJson"))
            .Select(t => (Type: (string)t.GetField("Type", BindingFlags.Public | BindingFlags.Static)!.GetRawConstantValue()!,
                Version: (int)t.GetField("PayloadVersion", BindingFlags.Public | BindingFlags.Static)!.GetRawConstantValue()!))
            .OrderBy(t => t.Type, StringComparer.Ordinal)
            .ToList();

        Assert.Equal(19, written.Count);
        Assert.Equal(written, OutboxRules.All.Select(r => (r.Type, r.LatestVersion)).OrderBy(r => r.Type, StringComparer.Ordinal));
    }

    [Fact]
    public void CrewMessages_AreNeverTaken()
    {
        Assert.Equal(["CrewUpdateRequested", "CrewReminderRequested"], OutboxRules.All.Select(r => r.Type).Except(OutboxRules.Handled));
    }

    [Theory]
    [InlineData("MedicalRequestApproved", NotificationKind.RequestApproved)]
    [InlineData("MedicalRequestRejected", NotificationKind.RequestRejected)]
    [InlineData("MedicalRequestScheduled", NotificationKind.RequestScheduled)]
    [InlineData("MedicalRequestRescheduled", NotificationKind.RequestRescheduled)]
    [InlineData("MedicalRequestCancelled", NotificationKind.RequestCancelled)]
    [InlineData("MedicalRequestEdited", NotificationKind.RequestEdited)]
    [InlineData("MedicalClearanceRecorded", NotificationKind.RequestResultsUpdated)]
    [InlineData("MedicalRequestCompleted", NotificationKind.RequestCompleted)]
    public async Task ARequestsEvent_IsForTheRequesterAndTheResponsiblePerson(string type, NotificationKind kind)
    {
        var store = new Store(Message(type));

        var dispatch = await Dispatch(store);

        Assert.Equal(new OutboxDispatch(MessageId, type, OutboxOutcome.Notified, 2), dispatch);
        Assert.Equal([(Requester, kind), (Responsible, kind)], store.Saved.Select(n => (n.UserId, n.Kind)));
        Assert.All(store.Saved, n => Assert.Equal((ClientId, RequestId, MessageId), (n.ClientId, n.MedicalRequestId, n.OutboxMessageId!.Value)));
        Assert.Equal((OutboxOutcome.Notified, Now), (store.Message!.Outcome!.Value, store.Message.ProcessedAt!.Value));
    }

    [Fact]
    public async Task ASubmission_IsForEveryoneWhoCanApprove_ButNotItsRequester()
    {
        var store = new Store(Message("MedicalRequestSubmitted", createdBy: Requester)) { Approvers = [Requester, Approver, OtherApprover] };

        await Dispatch(store);

        Assert.Equal([(Approver, NotificationKind.RequestSubmitted), (OtherApprover, NotificationKind.RequestSubmitted)], store.Saved.Select(n => (n.UserId, n.Kind)));
    }

    [Fact]
    public async Task ASubmission_AlreadyDecided_TellsNobody()
    {
        var store = new Store(Message("MedicalRequestSubmitted")) { Request = new(MedicalRequestStage.Approved, Requester, null), Approvers = [Approver] };

        Assert.Equal(OutboxOutcome.NoRecipients, (await Dispatch(store))!.Outcome);
        Assert.Empty(store.Saved);
    }

    [Fact]
    public async Task WhoDidIt_IsNotTold()
    {
        var store = new Store(Message("MedicalRequestCancelled", createdBy: Requester));

        await Dispatch(store);

        Assert.Equal([Responsible], store.Saved.Select(n => n.UserId));
    }

    [Fact]
    public async Task TheChangesRequester_WasAlreadyTold()
    {
        var store = new Store(Message("MedicalRequestRescheduled", changeRequestId: 9)) { ChangeRequester = Requester };

        await Dispatch(store);

        Assert.Equal([Responsible], store.Saved.Select(n => n.UserId));
    }

    [Fact]
    public async Task APersonWithBothRoles_IsToldOnce()
    {
        var store = new Store(Message("MedicalRequestApproved")) { Request = new(MedicalRequestStage.Approved, Requester, Requester) };

        await Dispatch(store);

        Assert.Equal([Requester], store.Saved.Select(n => n.UserId));
    }

    [Fact]
    public async Task OnlyPeopleWhoCanOpenTheRequest_AreTold()
    {
        var store = new Store(Message("MedicalRequestApproved")) { CantOpen = [Requester] };
        await Dispatch(store);
        Assert.Equal([Responsible], store.Saved.Select(n => n.UserId));

        store = new Store(Message("MedicalRequestApproved")) { CantOpen = [Requester, Responsible] };
        Assert.Equal(new OutboxDispatch(MessageId, "MedicalRequestApproved", OutboxOutcome.NoRecipients), await Dispatch(store));

        // Another client's request, or none: the client's filter finds nothing.
        store = new Store(Message("MedicalRequestApproved")) { Request = null };
        Assert.Equal(OutboxOutcome.NoRecipients, (await Dispatch(store))!.Outcome);
    }

    [Theory]
    [InlineData("MedicalRequestCheckedIn")]
    [InlineData("MedicalRequestProgressUpdated")]
    [InlineData("EscalationOpened")]
    [InlineData("ApproverNotified")]
    [InlineData("TeamBroadcast")]
    public async Task ATypeThatNeedsNoNotice_IsFinishedWithoutOne(string type)
    {
        var store = new Store(Message(type));

        Assert.Equal(OutboxOutcome.NotNeeded, (await Dispatch(store))!.Outcome);
        Assert.Empty(store.Saved);
    }

    [Theory]
    [InlineData(72, 0, OutboxOutcome.Notified)]
    [InlineData(72, 1, OutboxOutcome.Expired)]
    public async Task AnOldMessage_IsClosedUnsent(int hours, int seconds, OutboxOutcome expected)
    {
        var store = new Store(Message("MedicalRequestApproved", occurredAt: Now.AddHours(-hours).AddSeconds(-seconds)));

        Assert.Equal(expected, (await Dispatch(store))!.Outcome);
        Assert.Equal(expected == OutboxOutcome.Expired, store.Saved.Count == 0);
    }

    [Fact]
    public async Task AnEmptyOutbox_IsNothingToDo() => Assert.Null(await Dispatch(new Store(null)));

    // ---- Failures ----

    [Fact]
    public async Task AFailure_IsRolledBack_ThenRecordedForARetry_WithoutItsMessage()
    {
        var store = new Store(Message("MedicalRequestApproved")) { CommitFails = new InvalidOperationException("Santos, hepatitis", new TimeoutException("secret")) };

        var dispatch = await Dispatch(store);

        Assert.Equal(new OutboxDispatch(MessageId, "MedicalRequestApproved", null, Error: "InvalidOperationException: TimeoutException"), dispatch);
        Assert.Empty(store.Saved);
        Assert.True(store.DisposedBeforeFailure);
        Assert.Equal((0, "InvalidOperationException: TimeoutException", Now.AddSeconds(30)), store.Failure);
    }

    [Fact]
    public void Retries_WaitLonger_ThenStop()
    {
        Assert.Equal(
            [Now.AddSeconds(30), Now.AddMinutes(2), Now.AddMinutes(10), Now.AddHours(1), Now.AddHours(6), null],
            Enumerable.Range(1, 6).Select(n => OutboxRules.RetryAt(n, Now)));

        // The whole way, on the message itself.
        var message = Message("MedicalRequestApproved");
        for (var attempt = 1; attempt <= 6; attempt++)
        {
            Assert.Null(message.Outcome);
            message.RecordFailure("TimeoutException", OutboxRules.RetryAt(attempt, Now), Now);
        }

        Assert.Equal((OutboxOutcome.Failed, 6, "TimeoutException", (DateTimeOffset?)null), (message.Outcome!.Value, message.Attempts, message.LastError, message.NextAttemptAt));
        Assert.Throws<InvalidOperationException>(() => message.Finish(OutboxOutcome.Notified, Now));
    }

    [Theory]
    [InlineData("""{"requestId":1949,"clientId":4}""", 1, OutboxMessageException.ClientMismatch)]
    [InlineData("""{"clientId":3}""", 1, OutboxMessageException.InvalidPayload)]
    [InlineData("""{"requestId":"Santos","clientId":3}""", 1, OutboxMessageException.InvalidPayload)]
    [InlineData("[]", 1, OutboxMessageException.InvalidPayload)]
    [InlineData("""{"requestId":1949,"clientId":3}""", 99, OutboxMessageException.UnknownVersion)]
    public async Task AMessageThatCantBeRead_FailsAtOnce(string payload, int version, string code)
    {
        var store = new Store(Message("MedicalRequestApproved", payload: payload, version: version));

        Assert.Equal(new OutboxDispatch(MessageId, "MedicalRequestApproved", OutboxOutcome.Failed, Error: code), await Dispatch(store));
        Assert.Equal((0, code, null), store.Failure);
        Assert.Empty(store.Saved);
    }

    [Fact]
    public async Task Stopping_IsNotAFailedAttempt()
    {
        using var stopping = new CancellationTokenSource();
        var store = new Store(Message("MedicalRequestApproved")) { OnCommit = stopping.Cancel, CommitFails = new OperationCanceledException() };

        await Assert.ThrowsAsync<OperationCanceledException>(() => Dispatcher(store).DispatchNextAsync(stopping.Token));
        Assert.Null(store.Failure);
    }

    // ---- Payloads ----

    [Fact]
    public void TheRealPayloads_GiveTheirIds()
    {
        Assert.Equal(new OutboxPayload(ClientId, RequestId, null),
            OutboxPayload.Read(new MedicalRequestSubmittedEvent(RequestId, ClientId, 5, 458, Requester, Now, [1, 2]).ToJson(), ClientId));
        Assert.Equal(new OutboxPayload(ClientId, RequestId, 9),
            OutboxPayload.Read(new MedicalRequestCancelledEvent(RequestId, ClientId, 458, "Approved", "other", Actor, Now, 9).ToOutbox().Payload, ClientId));
        Assert.Equal(new OutboxPayload(ClientId, RequestId, null),
            OutboxPayload.Read(new MedicalRequestCancelledEvent(RequestId, ClientId, 458, "Approved", "other", Actor, Now).ToOutbox().Payload, ClientId));
    }

    private static Task<OutboxDispatch?> Dispatch(Store store) => Dispatcher(store).DispatchNextAsync(CancellationToken.None);

    private static OutboxDispatcher Dispatcher(Store store) => new(store, new OutboxDispatcherSettings(), new Clock());

    private static OutboxMessage Message(
        string type, int createdBy = Actor, int? changeRequestId = null, DateTimeOffset? occurredAt = null, string? payload = null, int version = 1) => new()
        {
            Id = MessageId,
            ClientId = ClientId,
            Type = type,
            PayloadVersion = version,
            Payload = payload ?? $$"""{"requestId":{{RequestId}},"clientId":{{ClientId}},"changeRequestId":{{changeRequestId?.ToString() ?? "null"}}}""",
            OccurredAt = occurredAt ?? Now.AddSeconds(-5),
            CreatedBy = createdBy,
        };

    private sealed class Clock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Store(OutboxMessage? message) : IOutboxDispatchStore, IOutboxDispatchSession
    {
        private readonly List<InAppNotification> added = [];
        private bool disposed;

        public OutboxMessage? Message => message;

        OutboxMessage IOutboxDispatchSession.Message => message!;

        public OutboxRequest? Request { get; init; } = new(MedicalRequestStage.PendingApproval, Requester, Responsible);

        public IReadOnlyList<int> Approvers { get; init; } = [];

        public int[] CantOpen { get; init; } = [];

        public int? ChangeRequester { get; init; }

        public Exception? CommitFails { get; init; }

        public Action? OnCommit { get; init; }

        /// <summary>The committed notices.</summary>
        public List<InAppNotification> Saved { get; } = [];

        public (int Attempts, string Error, DateTimeOffset? RetryAt)? Failure { get; private set; }

        public bool DisposedBeforeFailure { get; private set; }

        public Task<IOutboxDispatchSession?> ClaimAsync(IReadOnlyList<string> types, DateTimeOffset now, CancellationToken cancellationToken)
        {
            Assert.Same(OutboxRules.Handled, types);
            return Task.FromResult<IOutboxDispatchSession?>(message is null ? null : this);
        }

        public Task RecordFailureAsync(int messageId, int attempts, string error, DateTimeOffset? retryAt, DateTimeOffset now, CancellationToken cancellationToken)
        {
            DisposedBeforeFailure = disposed;
            Failure = (attempts, error, retryAt);
            return Task.CompletedTask;
        }

        public Task<OutboxBacklog> BacklogAsync(IReadOnlyList<string> types, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<OutboxRequest?> RequestAsync(int requestId, CancellationToken cancellationToken) => Task.FromResult(Request);

        public Task<IReadOnlyList<int>> ApproverUserIdsAsync(int requestId, CancellationToken cancellationToken) => Task.FromResult(Approvers);

        public Task<int?> ChangeRequesterAsync(int changeRequestId, CancellationToken cancellationToken) => Task.FromResult(ChangeRequester);

        public Task<IReadOnlySet<int>> WhoCanOpenAsync(int requestId, IReadOnlyList<int> userIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<int>>(userIds.Except(CantOpen).ToHashSet());

        public void Add(InAppNotification notification) => added.Add(notification);

        public Task CommitAsync(CancellationToken cancellationToken)
        {
            OnCommit?.Invoke();
            if (CommitFails is not null)
            {
                throw CommitFails;
            }

            Saved.AddRange(added);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            disposed = true;
            return ValueTask.CompletedTask;
        }
    }
}
