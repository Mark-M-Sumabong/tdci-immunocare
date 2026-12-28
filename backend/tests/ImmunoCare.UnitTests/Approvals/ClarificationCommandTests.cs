using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Common;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;
using static ImmunoCare.UnitTests.Approvals.ApprovalsTestData;

namespace ImmunoCare.UnitTests.Approvals;

/// <summary>Asking, answering and withdrawing a clarification (medical-request-actions.md, Part 3, decisions 5 and 8), in memory.</summary>
public sealed class ClarificationCommandTests
{
    private const int RequestId = 11;
    private const int OtherApprover = 10;
    private const int Officer = 21;
    private const int Coordinator = 22;
    private const int Stranger = 23;
    private const int Bystander = 24;
    private const string Question = "Who pays for this one? Secret detail.";
    private const string Reply = "The company pays. Private answer.";

    private static string NewKey() => Guid.NewGuid().ToString();

    // ---- Asking ----

    [Fact]
    public async Task Sending_StartsAThread_TellsThePeople_AndPausesTheApproval()
    {
        var world = new World();

        var result = await world.Send(recipients: [Requester, Officer], attachments: [5]);

        var clarification = Assert.Single(world.All<RequestClarification>());
        Assert.Equal((ClarificationOutcome.Done, (int?)clarification.Id), (result.Outcome, result.Id));
        Assert.Equal((ClarificationStatus.Open, 1, ApproverId, "coverage-unclear"), (clarification.Status, clarification.Round, clarification.RequestedBy, clarification.ReasonCode));
        Assert.Equal((Now, WorkingHours.Add(Calendar, Now, 9)), (clarification.SentAt, clarification.DueAt));

        var thread = Assert.Single(world.All<CommunicationThread>());
        Assert.Equal((thread.Id, ThreadAudience.Approver, ThreadSensitivity.Standard), (clarification.ThreadId!.Value, thread.Audience, thread.Sensitivity));
        Assert.Equal([ApproverId, Requester, Officer], world.All<CommunicationParticipant>().Select(p => p.UserId!.Value));
        var message = Assert.Single(world.All<CommunicationMessage>());
        Assert.Equal((Question, (int?)message.Id), (message.Body, clarification.MessageId));
        Assert.Equal(5, Assert.Single(world.All<CommunicationMessageAttachment>()).AttachmentId);
        Assert.Equal([(Requester, NotificationKind.ClarificationRequested), (Officer, NotificationKind.ClarificationRequested)], world.Notified());
        Assert.Equal(["ClarificationRequested"], world.All<OutboxMessage>().Select(o => o.Type));
        Assert.True(world.Committed);
        Assert.Equal(ClarificationState.Open, ClarificationRules.StateOf([clarification]));
    }

    [Fact]
    public async Task NoText_IsInTheJournalOrTheOutbox()
    {
        var world = new World();
        var id = (await world.Send(crewUpdate: true)).Id!.Value;
        await world.Respond(id);

        Assert.Contains(world.Journal, d => d.ActionCode == RequestEventCodes.ClarificationRequested && d.ParametersJson().Contains("\"reasonCode\":\"coverage-unclear\"", StringComparison.Ordinal));
        foreach (var written in world.Journal.Select(d => d.ParametersJson()).Concat(world.All<OutboxMessage>().Select(o => o.Payload)))
        {
            Assert.DoesNotContain("Secret", written, StringComparison.Ordinal);
            Assert.DoesNotContain("Private", written, StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData(Permissions.MedicalRequestsApprove)]
    [InlineData(Permissions.MedicalRequestsViewCommunication)]
    public async Task OnlySomeoneWhoCanApprove_CanAsk(string missing)
    {
        var world = new World();
        world.Granted.Remove(missing);

        Assert.Equal((ClarificationOutcome.Refused, missing), Refusal(await world.Send()));
        Assert.Equal((ClarificationOutcome.Refused, missing), Refusal(await world.SaveDraft()));
        Assert.Equal(0, world.Begun);
    }

    [Fact]
    public async Task NobodyAsksAboutTheirOwnRequest()
    {
        var world = new World { UserId = Requester };

        var result = await world.Send(recipients: [Officer]);

        Assert.Equal((ClarificationOutcome.NotAllowed, "own-request"), (result.Outcome, result.Code));
        Assert.Equal("request 11: request a clarification refused, own-request", result.Refusal);
        Assert.False(world.Committed);
    }

    [Fact]
    public async Task ADecidedRequest_SaysWhoDecided_AndACancelledOneOnlyThatItIsClosed()
    {
        var world = new World { Decision = new RequestDecisionFact(true, Now, OtherApprover, "Ana Reyes") };
        world.Request = world.Request with { Stage = MedicalRequestStage.Approved };

        var decided = await world.Send();
        world.Decision = null;
        world.Request = world.Request with { Stage = MedicalRequestStage.Cancelled };
        var cancelled = await world.Send();

        Assert.Equal((ClarificationOutcome.Conflict, "already-decided", "Ana Reyes"), (decided.Outcome, decided.Code, decided.Decision!.DecidedByName));
        Assert.Equal((ClarificationOutcome.Conflict, "request-closed"), (cancelled.Outcome, cancelled.Code));
    }

    [Fact]
    public async Task OneOpenAtATime_ByWhoeverAsks()
    {
        var world = new World();
        await world.Send();
        world.UserId = OtherApprover;

        var second = await world.Send();

        Assert.Equal((ClarificationOutcome.Conflict, "clarification-open"), (second.Outcome, second.Code));
        Assert.Single(world.All<RequestClarification>());
    }

    [Fact]
    public async Task AfterThreeRounds_TheFourthIsRefused_AndEscalationSuggested()
    {
        var world = new World();
        for (var round = 1; round <= 3; round++)
        {
            world.UserId = ApproverId;
            var sent = await world.Send();
            Assert.Equal(ClarificationOutcome.Done, sent.Outcome);
            Assert.Equal(round, world.All<RequestClarification>().Last().Round);
            Assert.Equal(ClarificationOutcome.Done, (await world.Respond(sent.Id!.Value)).Outcome);
        }

        world.UserId = ApproverId;
        var fourth = await world.Send();

        Assert.Equal((ClarificationOutcome.Conflict, "clarification-limit", true), (fourth.Outcome, fourth.Code, fourth.SuggestEscalation));
        Assert.Equal([ClarificationStatus.Closed, ClarificationStatus.Closed, ClarificationStatus.Answered], world.All<RequestClarification>().Select(c => c.Status));
        Assert.Equal(2, world.Journal.Count(d => d.ActionCode == RequestEventCodes.ClarificationClosed));
        Assert.Equal(3, world.All<CommunicationThread>().Count());
    }

    [Fact]
    public async Task TheRequestsVersion_IsChecked()
    {
        var world = new World();

        Assert.Equal((ClarificationOutcome.Conflict, "stale-version"), Code(await world.Send(version: 4)));
        Assert.False(world.Committed);
    }

    [Fact]
    public async Task WhatIsMissingOrTooMuch_IsRefused_BeforeAnythingIsRead()
    {
        var world = new World();

        Assert.Contains("message", (await world.Send(message: " ")).Errors!.Keys);
        Assert.Contains("message", (await world.Send(message: new string('x', 501))).Errors!.Keys);
        Assert.Contains("reasonCode", (await world.Send(reason: null)).Errors!.Keys);
        Assert.Contains("attachmentIds", (await world.Send(attachments: [1, 2, 3, 4, 5, 6])).Errors!.Keys);
        Assert.Contains("recipientUserIds", (await world.Send(recipients: [.. Enumerable.Range(1, 21)])).Errors!.Keys);
        Assert.Equal("no-recipients", (await world.Send(recipients: [])).Code);
        Assert.Contains("idempotencyKey", (await world.Commands().SendAsync(RequestId, new(5, "other", "Text", [Requester], null, null), null, default)).Errors!.Keys);
        Assert.Contains("version", (await world.Commands().SendAsync(RequestId, new(null, "other", "Text", [Requester], null, null), NewKey(), default)).Errors!.Keys);
        Assert.Equal(0, world.Begun);
    }

    [Fact]
    public async Task TheReasonThePeopleAndTheFiles_AreChecked()
    {
        var world = new World();

        Assert.Contains("reasonCode", (await world.Send(reason: "made-up")).Errors!.Keys);
        Assert.Equal("recipient-not-allowed", (await world.Send(recipients: [Requester, Stranger])).Code);
        Assert.Equal("recipient-not-allowed", (await world.Send(recipients: [Requester, 999])).Code);
        Assert.Equal("recipient-not-allowed", (await world.Send(recipients: [ApproverId])).Code);
        Assert.Equal("no-recipients", (await world.Send(recipients: [Bystander])).Code);
        Assert.Contains("attachmentIds", (await world.Send(attachments: [77])).Errors!.Keys);
        Assert.Empty(world.All<RequestClarification>());
        Assert.False(world.Committed);

        // Someone who can't answer may be told, as long as someone else can.
        Assert.Equal(ClarificationOutcome.Done, (await world.Send(recipients: [Bystander, Coordinator])).Outcome);
    }

    [Fact]
    public async Task ARetry_AnswersTheSame_AndTheKeyIsForThisOnly()
    {
        var world = new World();
        var key = NewKey();
        var first = await world.Send(key: key);
        var retry = await world.Send(key: key);

        Assert.Equal((ClarificationOutcome.Replayed, first.Id), (retry.Outcome, retry.Id));
        Assert.Contains("idempotencyKey", (await world.Withdraw(first.Id!.Value, key: key)).Errors!.Keys);
        Assert.Single(world.All<RequestClarification>());
        Assert.Single(world.All<OutboxMessage>());
    }

    [Fact]
    public async Task TheCrewUpdate_NeedsItsPermission_AndSaysNothingOfTheQuestion()
    {
        var world = new World();
        await world.Send(crewUpdate: true);

        var crew = world.All<CommunicationThread>().Single(t => t.Audience == ThreadAudience.Crew);
        var message = world.All<CommunicationMessage>().Single(m => m.ThreadId == crew.Id);
        Assert.Equal(ClarificationTemplates.CrewUpdate("IMC-REQ-11"), message.Body);
        Assert.Equal(["ClarificationRequested", "CrewUpdateRequested"], world.All<OutboxMessage>().Select(o => o.Type));
        Assert.Contains(world.Journal, d => d.ActionCode == RequestEventCodes.CrewUpdateSent);

        var without = new World();
        without.Granted.Remove(Permissions.MedicalRequestsSendExternalUpdate);
        Assert.Equal((ClarificationOutcome.Refused, Permissions.MedicalRequestsSendExternalUpdate), Refusal(await without.Send(crewUpdate: true)));
        Assert.Equal(ClarificationOutcome.Done, (await without.Send()).Outcome);
    }

    [Fact]
    public async Task ARequestOutOfScope_IsNotFound()
    {
        var world = new World { Visible = false };

        Assert.Equal(ClarificationOutcome.NotFound, (await world.Send()).Outcome);
        Assert.Equal(ClarificationOutcome.NotFound, (await world.SaveDraft()).Outcome);
        Assert.Equal(ClarificationOutcome.NotFound, (await world.Respond(1)).Outcome);
        world.UserId = ApproverId;
        Assert.Equal(ClarificationOutcome.NotFound, (await world.Withdraw(1)).Outcome);
    }

    // ---- Drafts ----

    [Fact]
    public async Task ADraft_TellsNobody_IsSavedAgain_AndBecomesTheQuestion()
    {
        var world = new World();
        var first = await world.SaveDraft(message: "Not finished");
        var second = await world.SaveDraft(message: "Better");

        Assert.Equal(first.Id, second.Id);
        Assert.Empty(world.Notified());
        Assert.Empty(world.Journal);
        Assert.Empty(world.All<OutboxMessage>());
        Assert.Equal("Better", world.All<RequestClarification>().Single().DraftMessage);

        var sent = await world.Send();

        Assert.Equal(first.Id, sent.Id);
        Assert.Null(world.All<RequestClarification>().Single().DraftMessage);
    }

    [Fact]
    public async Task ADraft_MayBeUnfinished_ButNotForPeopleWhoCannotReceiveIt()
    {
        var world = new World();

        Assert.Equal(ClarificationOutcome.Done, (await world.Commands().SaveDraftAsync(RequestId, new(null, null, null, null, null), default)).Outcome);
        Assert.Equal("recipient-not-allowed", (await world.Commands().SaveDraftAsync(RequestId, new(null, null, [Stranger], null, null), default)).Code);
        Assert.Contains("message", (await world.SaveDraft(message: new string('x', 501))).Errors!.Keys);
    }

    [Fact]
    public async Task ADraft_IsItsWritersOnly_AndCanBeDiscarded()
    {
        var world = new World();
        await world.SaveDraft();
        world.UserId = OtherApprover;
        await world.SaveDraft();
        Assert.Equal(2, world.All<RequestClarification>().Count());

        Assert.Equal(ClarificationOutcome.Done, (await world.Commands().DiscardDraftAsync(RequestId, default)).Outcome);
        Assert.Equal(ClarificationOutcome.Done, (await world.Commands().DiscardDraftAsync(RequestId, default)).Outcome);

        Assert.Equal(ApproverId, world.All<RequestClarification>().Single().RequestedBy);
    }

    // ---- Answering ----

    [Fact]
    public async Task AReply_AnswersIt_AndTellsWhoAsked()
    {
        var world = new World();
        var id = (await world.Send()).Id!.Value;

        var result = await world.Respond(id);

        var clarification = world.All<RequestClarification>().Single();
        Assert.Equal((ClarificationOutcome.Done, ClarificationStatus.Answered, (int?)Requester, false),
            (result.Outcome, clarification.Status, clarification.AnsweredBy, clarification.AnsweredWithRevision));
        Assert.Equal(Reply, world.All<CommunicationMessage>().Single(m => m.Id == clarification.AnswerMessageId).Body);
        Assert.Equal((ApproverId, NotificationKind.ClarificationAnswered), world.Notified().Last());
        Assert.Equal("""{"change":"replied","round":1,"threadId":""" + clarification.ThreadId + "}", world.Journal.Last().ParametersJson());
        Assert.Equal(ClarificationState.Answered, ClarificationRules.StateOf([clarification]));
    }

    [Fact]
    public async Task ARevision_AnswersItWithoutAMessage_ButNothingAtAllDoesNot()
    {
        var world = new World();
        var id = (await world.Send()).Id!.Value;

        var nothing = await world.Respond(id, message: null);
        world.RevisedAt = Now.AddMinutes(-1);
        var before = await world.Respond(id, message: null);
        world.RevisedAt = Now.AddMinutes(1);
        var revised = await world.Respond(id, message: null);

        Assert.Contains("message", nothing.Errors!.Keys);
        Assert.Contains("message", before.Errors!.Keys);
        Assert.Equal(ClarificationOutcome.Done, revised.Outcome);
        var clarification = world.All<RequestClarification>().Single();
        Assert.Equal((true, (int?)null), (clarification.AnsweredWithRevision, clarification.AnswerMessageId));
        Assert.Single(world.All<CommunicationMessage>());
    }

    [Fact]
    public async Task OnlyTheRequesterAndThePeopleItWasSentTo_CanAnswer()
    {
        var world = new World();
        var id = (await world.Send(recipients: [Officer])).Id!.Value;

        var stranger = await world.Respond(id, by: Coordinator);
        var asker = await world.Respond(id, by: ApproverId);

        Assert.Equal((ClarificationOutcome.NotAllowed, "not-recipient"), Code(stranger));
        Assert.Equal("request 11: answer a clarification refused, not-recipient", stranger.Refusal);
        Assert.Equal((ClarificationOutcome.NotAllowed, "not-recipient"), Code(asker));

        // The requester wasn't chosen, but it is their request; they join the conversation.
        Assert.Equal(ClarificationOutcome.Done, (await world.Respond(id)).Outcome);
        Assert.Contains(world.All<CommunicationParticipant>(), p => p.UserId == Requester);
    }

    [Fact]
    public async Task Answering_NeedsThePermission()
    {
        var world = new World();
        var id = (await world.Send()).Id!.Value;
        world.Granted.Remove(Permissions.MedicalRequestsRespondClarification);

        Assert.Equal((ClarificationOutcome.Refused, Permissions.MedicalRequestsRespondClarification), Refusal(await world.Respond(id)));
    }

    [Fact]
    public async Task TheFirstAnswerWins_AndItsRetryAnswersTheSame()
    {
        var world = new World();
        var id = (await world.Send(recipients: [Requester, Officer])).Id!.Value;
        var key = NewKey();

        Assert.Equal(ClarificationOutcome.Done, (await world.Respond(id, by: Officer, key: key)).Outcome);
        Assert.Equal((ClarificationOutcome.Conflict, "clarification-not-open"), Code(await world.Respond(id)));
        Assert.Equal((ClarificationOutcome.Replayed, (int?)id), ((await world.Respond(id, by: Officer, key: key)).Outcome, id));
        Assert.Equal(2, world.All<CommunicationMessage>().Count());
    }

    [Fact]
    public async Task AnAnswer_IsCheckedToo()
    {
        var world = new World();
        var id = (await world.Send()).Id!.Value;

        Assert.Contains("message", (await world.Respond(id, message: null, attachments: [5])).Errors!.Keys);
        Assert.Contains("message", (await world.Respond(id, message: new string('x', 4001))).Errors!.Keys);
        Assert.Contains("attachmentIds", (await world.Respond(id, attachments: [77])).Errors!.Keys);
        Assert.Equal((ClarificationOutcome.Conflict, "stale-version"), Code(await world.Respond(id, version: 3)));
        Assert.Equal(ClarificationOutcome.NotFound, (await world.Respond(id + 1)).Outcome);
        Assert.Equal(ClarificationStatus.Open, world.All<RequestClarification>().Single().Status);
    }

    // ---- Withdrawing ----

    [Fact]
    public async Task AnyApprover_CanTakeItBack_AndEveryoneIsTold()
    {
        var world = new World();
        var id = (await world.Send(recipients: [Requester, Officer])).Id!.Value;
        world.UserId = OtherApprover;

        var result = await world.Withdraw(id);

        Assert.Equal((ClarificationOutcome.Done, ClarificationStatus.Withdrawn), (result.Outcome, world.All<RequestClarification>().Single().Status));
        Assert.Equal([Requester, Officer, ApproverId], world.Notified().Where(n => n.Item2 == NotificationKind.ClarificationWithdrawn).Select(n => n.Item1));
        Assert.Equal((ClarificationOutcome.Conflict, "clarification-not-open"), Code(await world.Respond(id)));

        // It used no round, and another can be asked.
        world.UserId = ApproverId;
        await world.Send();
        Assert.Equal(1, world.All<RequestClarification>().Last().Round);
    }

    [Fact]
    public async Task TheRequester_CannotTakeItBack_EvenAsAnApprover()
    {
        var world = new World();
        var id = (await world.Send()).Id!.Value;
        world.UserId = Requester;

        Assert.Equal((ClarificationOutcome.NotAllowed, "own-request"), Code(await world.Withdraw(id)));
    }

    private static (ClarificationOutcome, string?) Refusal(ClarificationResult result) => (result.Outcome, result.MissingPermission);

    private static (ClarificationOutcome, string?) Code(ClarificationResult result) => (result.Outcome, result.Code);

    // ---- The world ----

    private sealed class World : IClarificationStore, IClarificationSession, ICommunicationSession, IRequestJournal, ICurrentUser, ICurrentPermissions
    {
        private readonly List<object> rows = [];
        private int nextId = 100;

        public HashSet<string> Granted { get; } =
        [
            Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewCommunication, Permissions.MedicalRequestsSendExternalUpdate,
            Permissions.MedicalRequestsRespondClarification,
        ];

        public ClarifiableRequest Request { get; set; } = new(RequestId, 1, MedicalRequestStage.PendingApproval, 5, Requester, 411, "IMC-REQ-11");

        public bool Visible { get; init; } = true;

        public RequestDecisionFact? Decision { get; set; }

        public DateTimeOffset? RevisedAt { get; set; }

        public List<RequestEventDraft> Journal { get; } = [];

        public int UserId { get; set; } = ApproverId;

        public bool Committed { get; private set; }

        public int Begun { get; private set; }

        public ClarificationCommandService Commands() => new(this, new Calendars(), this, this, this, new ClarificationSettings(), new Clock(Now));

        public Task<ClarificationResult> Send(
            string? message = Question, string? reason = "coverage-unclear", int[]? recipients = null, int[]? attachments = null, bool crewUpdate = false, uint version = 5, string? key = null) =>
            Commands().SendAsync(RequestId, new(version, reason, message, recipients ?? [Requester], attachments, crewUpdate), key ?? NewKey(), default);

        public Task<ClarificationResult> SaveDraft(string? message = Question) =>
            Commands().SaveDraftAsync(RequestId, new("coverage-unclear", message, [Requester], null, null), default);

        public Task<ClarificationResult> Respond(
            int id, string? message = Reply, int[]? attachments = null, int by = Requester, uint version = 0, string? key = null)
        {
            UserId = by;
            return Commands().RespondAsync(RequestId, id, new(version, message, attachments), key ?? NewKey(), default);
        }

        public Task<ClarificationResult> Withdraw(int id, string? key = null) => Commands().WithdrawAsync(RequestId, id, new(0), key ?? NewKey(), default);

        public IEnumerable<T> All<T>() => rows.OfType<T>();

        public IEnumerable<(int, NotificationKind)> Notified() => All<InAppNotification>().Select(n => (n.UserId, n.Kind));

        int? ICurrentUser.UserId => UserId;

        public bool Has(string permission) => Granted.Contains(permission);

        public void Append(RequestEventDraft draft) => Journal.Add(draft);

        public Task<IClarificationSession?> BeginAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken)
        {
            Begun++;
            return Task.FromResult<IClarificationSession?>(Visible && requestId == RequestId ? this : null);
        }

        public ICommunicationSession Communication => this;

        public Task<IReadOnlyList<RequestClarification>> SentAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<RequestClarification>>([.. All<RequestClarification>().Where(c => c.Status != ClarificationStatus.Draft)]);

        public Task<RequestClarification?> DraftAsync(int userId, CancellationToken cancellationToken) =>
            Task.FromResult(All<RequestClarification>().SingleOrDefault(c => c.Status == ClarificationStatus.Draft && c.RequestedBy == userId));

        public void Remove(RequestClarification draft) => rows.Remove(draft);

        public Task<RequestDecisionFact?> DecisionAsync(CancellationToken cancellationToken) => Task.FromResult(Decision);

        public Task<bool> ReasonExistsAsync(string reasonCode, CancellationToken cancellationToken) =>
            Task.FromResult(ClarificationReasons.Standard.Any(r => r.Code == reasonCode));

        public Task<IReadOnlyList<ClarificationPerson>> PeopleAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ClarificationPerson>>(
            [
                .. new ClarificationPerson[]
                {
                    new(ApproverId, "Test Approver", true, true, true, true, []),
                    new(Requester, "Test Requester", true, true, true, true, []),
                    new(Officer, "Test Officer", true, false, true, true, [SystemRoles.CrewingOfficer]),
                    new(Coordinator, "Test Coordinator", true, false, true, true, [SystemRoles.ClinicCoordinator]),
                    new(Stranger, "Test Stranger", true, false, true, true, []),
                    new(Bystander, "Test Bystander", true, true, true, false, []),
                }.Where(p => userIds.Contains(p.UserId)),
            ]);

        public Task<bool> RevisedSinceAsync(DateTimeOffset since, CancellationToken cancellationToken) => Task.FromResult(RevisedAt >= since);

        // The conversation.
        public Task<CommunicationThread?> ThreadForAsync(int requestId, ThreadAudience audience, bool canViewClinical, CancellationToken cancellationToken) =>
            Task.FromResult(All<CommunicationThread>().LastOrDefault(t => t.Audience == audience));

        public Task<CommunicationThread?> ThreadAsync(int threadId, CancellationToken cancellationToken) =>
            Task.FromResult(All<CommunicationThread>().SingleOrDefault(t => t.Id == threadId));

        public Task<IReadOnlyList<int>> ParticipantUserIdsAsync(int threadId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<int>>([.. All<CommunicationParticipant>().Where(p => p.ThreadId == threadId).Select(p => p.UserId).OfType<int>()]);

        public Task<IReadOnlyList<int>> UsableAttachmentIdsAsync(int requestId, int uploadedBy, bool allowClinical, IReadOnlyCollection<int> attachmentIds, CancellationToken cancellationToken)
        {
            Assert.False(allowClinical);
            return Task.FromResult<IReadOnlyList<int>>([.. attachmentIds.Where(id => id == 5)]);
        }

        public void Add(object entity) => rows.Add(entity);

        public Task SaveAsync(CancellationToken cancellationToken)
        {
            foreach (var entity in rows.OfType<AuditableEntity>().Where(e => e.Id == 0))
            {
                entity.Id = ++nextId;
            }

            return Task.CompletedTask;
        }

        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            await SaveAsync(cancellationToken);
            Committed = true;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        // The parts of a communication session these commands don't use.
        public Task<CommunicationMessage?> MessageAsync(int messageId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CommunicationNoteItem?> NoteItemAsync(int itemId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CommunicationRead?> ReadAsync(int threadId, int userId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CommunicationThread?> ThreadByKeyAsync(Guid key, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CommunicationMessage?> MessageByKeyAsync(Guid key, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CommunicationNoteItem?> NoteItemByKeyAsync(Guid key, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<MentionCandidate>> MentionCandidatesAsync(int requestId, IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<int>> ApproverUserIdsAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> ContactAllowedAsync(int requestId, ExternalContactKind kind, int contactId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<InAppNotification?> NotificationAsync(int notificationId, int userId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> ReadJournalledSinceAsync(int requestId, int threadId, int userId, DateTimeOffset since, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
