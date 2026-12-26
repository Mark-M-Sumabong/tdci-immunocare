using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Common;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;
using static ImmunoCare.UnitTests.MedicalRequests.OverviewBaseline;

namespace ImmunoCare.UnitTests.Tracking;

/// <summary>Assign, Send Reminder to Crew and Link to Other Request (medical-request-tracking.md, decisions 2 and 8), in memory.</summary>
public sealed class TrackingCommandTests
{
    private const int Me = 7;
    private const int Ana = 21;
    private const int Ben = 22;
    private const int NotAUser = 99;
    private const int RequestId = 1924;
    private const int SameCrew = 1925;
    private const int OtherCrew = 1926;
    private const int Hidden = 1927;
    private const string Secret = "Tested positive for hepatitis";

    private static string NewKey() => Guid.NewGuid().ToString();

    // ---- Assign ----

    [Fact]
    public async Task Assign_AddsAnOpenAssignment_NotifiesThePerson_AndWritesAJournalRow()
    {
        var world = new World();

        var result = await world.Assign(Ana, null, note: "Please follow up");

        var row = Assert.Single(world.All<MedicalRequestAssignment>());
        Assert.Equal((TrackingOutcome.Done, (int?)row.Id), (result.Outcome, result.Id));
        Assert.Equal((RequestId, Ana, Me, "Please follow up", true), (row.MedicalRequestId, row.AssigneeUserId, row.AssignedBy, row.Note, row.IsOpen));
        Assert.Equal([(Ana, NotificationKind.RequestAssigned)], world.Notified());
        Assert.Equal((RequestEventCodes.AssignmentChanged, """{"change":"assigned"}"""), world.LastEvent());
        Assert.True(world.Committed);
    }

    [Fact]
    public async Task Reassign_EndsTheOldOne_KeepsItAsHistory_AndTellsBoth()
    {
        var world = new World();
        await world.Assign(Ana, null);

        var result = await world.Assign(Ben, Ana);

        Assert.Equal(TrackingOutcome.Done, result.Outcome);
        var rows = world.All<MedicalRequestAssignment>().ToList();
        Assert.Equal([Ana, Ben], rows.Select(r => r.AssigneeUserId));
        Assert.Equal([false, true], rows.Select(r => r.IsOpen));
        Assert.Equal(Me, rows[0].EndedBy);
        Assert.Equal([(Ana, NotificationKind.RequestAssigned), (Ana, NotificationKind.RequestUnassigned), (Ben, NotificationKind.RequestAssigned)], world.Notified());
        Assert.Equal((RequestEventCodes.AssignmentChanged, """{"change":"reassigned"}"""), world.LastEvent());
        // One open assignment at a time, at every save: the old one ends before the new one is added.
        Assert.Equal(1, world.MostOpenAtOnce);
    }

    [Fact]
    public async Task Unassign_EndsIt_AndItsRetryAnswersTheSame()
    {
        var world = new World();
        await world.Assign(Ana, null);
        var key = NewKey();

        var first = await world.Assign(null, Ana, key: key);
        var retry = await world.Assign(null, Ana, key: key);

        Assert.Equal((TrackingOutcome.Done, (int?)null), (first.Outcome, first.Id));
        Assert.Equal((TrackingOutcome.Replayed, (int?)null), (retry.Outcome, retry.Id));
        Assert.False(Assert.Single(world.All<MedicalRequestAssignment>()).IsOpen);
        Assert.Equal((RequestEventCodes.AssignmentChanged, """{"change":"unassigned"}"""), world.LastEvent());
    }

    [Fact]
    public async Task AssigningYourself_NotifiesNobody()
    {
        var world = new World();

        await world.Assign(Me, null);

        Assert.Empty(world.Notified());
    }

    [Fact]
    public async Task TwoPeopleAssigningAtOnce_TheSecondIsStale()
    {
        var world = new World();
        await world.Assign(Ana, null);

        var second = await world.Assign(Ben, null);

        Assert.Equal((TrackingOutcome.Conflict, TrackingCodes.Stale), (second.Outcome, second.Code));
        Assert.Single(world.All<MedicalRequestAssignment>());
    }

    [Fact]
    public async Task AssigningTheSamePersonAgain_ChangesNothing()
    {
        var world = new World();
        await world.Assign(Ana, null);
        var events = world.Journal.Count;

        var again = await world.Assign(Ana, Ana);

        Assert.Equal(TrackingOutcome.Done, again.Outcome);
        Assert.Single(world.All<MedicalRequestAssignment>());
        Assert.Equal(events, world.Journal.Count);
    }

    [Fact]
    public async Task Assign_ReplaysItsKey_AndRefusesTheKeyForSomethingElse()
    {
        var world = new World();
        var key = NewKey();
        var first = await world.Assign(Ana, null, key: key);

        Assert.Equal((TrackingOutcome.Replayed, first.Id), Answer(await world.Assign(Ana, null, key: key)));
        Assert.Contains("idempotencyKey", (await world.Assign(Ben, Ana, key: key)).Errors!.Keys);
        Assert.Single(world.All<MedicalRequestAssignment>());
    }

    [Fact]
    public async Task Assign_RefusesAnUnknownPerson_ALongNote_AndAMissingKey()
    {
        var world = new World();

        Assert.Contains(TrackingFields.Assignee, (await world.Assign(NotAUser, null)).Errors!.Keys);
        Assert.Contains(TrackingFields.Note, (await world.Assign(Ana, null, note: new string('x', 501))).Errors!.Keys);
        Assert.Contains("idempotencyKey", (await world.Commands().AssignAsync(RequestId, new(Ana, null, null), null, default)).Errors!.Keys);
        Assert.Empty(world.All<MedicalRequestAssignment>());
        Assert.False(world.Committed);
    }

    [Theory]
    [InlineData(MedicalRequestStage.Completed)]
    [InlineData(MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.Cancelled)]
    public async Task AClosedRequest_CanBeNeitherAssignedNorReminded(MedicalRequestStage stage)
    {
        var world = new World();
        world.Stages[RequestId] = stage;

        Assert.Equal(TrackingCodes.RequestClosed, (await world.Assign(Ana, null)).Code);
        Assert.Equal(TrackingCodes.RequestClosed, (await world.Remind("contact-us")).Code);
        Assert.False(world.Committed);
    }

    // ---- Permissions and scope ----

    [Theory]
    [InlineData(Permissions.MedicalRequestsAssign)]
    [InlineData(Permissions.MedicalRequestsSendCrewReminder)]
    [InlineData(Permissions.MedicalRequestsViewCommunication)]
    [InlineData(Permissions.MedicalRequestsLink)]
    public async Task WithoutThePermission_NothingIsEvenRead(string missing)
    {
        var world = new World();
        world.Granted.Remove(missing);

        TrackingResult[] refused = missing switch
        {
            Permissions.MedicalRequestsAssign => [await world.Assign(Ana, null)],
            Permissions.MedicalRequestsLink => [await world.Link(SameCrew), await world.Unlink(1)],
            _ => [await world.Remind("contact-us")],
        };

        Assert.All(refused, r => Assert.Equal((TrackingOutcome.Refused, missing), (r.Outcome, r.MissingPermission)));
        Assert.Equal(0, world.Begun);
    }

    [Fact]
    public async Task ARequestOutsideTheScope_IsNotFound_LikeAMissingOne()
    {
        var world = new World();

        foreach (var id in new[] { Hidden, 424242 })
        {
            Assert.Equal(TrackingResult.NotFound, await world.Commands().AssignAsync(id, new(Ana, null, null), NewKey(), default));
            Assert.Equal(TrackingResult.NotFound, await world.Commands().RemindCrewAsync(id, new("contact-us", null), NewKey(), default));
            Assert.Equal(TrackingResult.NotFound, await world.Commands().LinkAsync(id, new(RequestId, "Related"), NewKey(), default));
        }

        Assert.False(world.Committed);
    }

    // ---- Reminders ----

    [Fact]
    public async Task AReminder_PostsToTheCrewThread_QueuesIdsOnly_AndIsRecorded()
    {
        var world = new World();

        var result = await world.Remind("appointment", note: "Bring your seaman's book.");

        Assert.Equal((TrackingOutcome.Done, Now.AddHours(24)), (result.Outcome, result.NextReminderAt!.Value));
        var thread = Assert.Single(world.All<CommunicationThread>());
        Assert.Equal((ThreadAudience.Crew, ThreadSensitivity.Standard), (thread.Audience, thread.Sensitivity));
        var message = Assert.Single(world.All<CommunicationMessage>());
        Assert.Equal(
            "Reminder: your appointment at HealthFirst is on 15 December 2026 at 09:00. Please arrive on time, and tell us early if you can't come.\n\nBring your seaman's book.",
            message.Body);
        var outbox = Assert.Single(world.All<OutboxMessage>());
        Assert.Equal(CrewReminderRequestedEvent.Type, outbox.Type);
        Assert.Equal(outbox.Id, message.OutboxMessageId);
        Assert.DoesNotContain("seaman", outbox.Payload);
        var reminder = Assert.Single(world.All<MedicalRequestCrewReminder>());
        Assert.Equal((CrewReminderTemplate.Appointment, message.Id, Me, Now), (reminder.Template, reminder.MessageId, reminder.SentBy, reminder.SentAt));
        Assert.Equal((RequestEventCodes.CrewReminderSent, """{"kind":"appointment"}"""), world.LastEvent());
    }

    [Fact]
    public async Task OnlyOneReminderIn24Hours_WhoeverSendsIt()
    {
        var world = new World();
        await world.Remind("contact-us");
        world.UserId = Ana;
        world.Now = Now.AddHours(24).AddSeconds(-1);

        var tooSoon = await world.Remind("appointment");

        Assert.Equal((TrackingOutcome.Conflict, TrackingCodes.ReminderLimit, (DateTimeOffset?)Now.AddHours(24)), (tooSoon.Outcome, tooSoon.Code, tooSoon.NextReminderAt));
        Assert.Single(world.All<MedicalRequestCrewReminder>());

        world.Now = Now.AddHours(24);
        Assert.Equal(TrackingOutcome.Done, (await world.Remind("appointment")).Outcome);
        Assert.Equal(2, world.All<MedicalRequestCrewReminder>().Count());
        Assert.Single(world.All<CommunicationThread>());
    }

    [Fact]
    public async Task AReminder_ReplaysItsKey_InsteadOfHittingTheLimit()
    {
        var world = new World();
        var key = NewKey();
        var first = await world.Remind("contact-us", key: key);

        Assert.Equal((TrackingOutcome.Replayed, first.Id), Answer(await world.Remind("contact-us", key: key)));
        Assert.Contains("idempotencyKey", (await world.Remind("appointment", key: key)).Errors!.Keys);
        Assert.Single(world.All<CommunicationMessage>());
    }

    [Fact]
    public async Task ATemplateThatDoesNotApply_IsRefused()
    {
        var world = new World();

        Assert.Equal(TrackingCodes.TemplateNotApplicable, (await world.Remind("documents")).Code);
        world.Stages[RequestId] = MedicalRequestStage.Approved;
        Assert.Equal(TrackingCodes.TemplateNotApplicable, (await world.Remind("appointment")).Code);
        Assert.Contains(TrackingFields.Template, (await world.Remind("something")).Errors!.Keys);
        Assert.Contains(TrackingFields.Template, (await world.Remind(null)).Errors!.Keys);
        Assert.False(world.Committed);

        world.DocumentMissing = true;
        Assert.Equal(TrackingOutcome.Done, (await world.Remind("documents")).Outcome);
    }

    [Fact]
    public async Task ANoteThatLooksClinical_IsFlagged_AndNeverReachesTheJournalOrTheOutbox()
    {
        var world = new World();

        var result = await world.Remind("contact-us", note: Secret);
        await world.Assign(Ana, null, note: Secret);

        Assert.True(result.LooksClinical);
        Assert.All(world.Journal, d => Assert.DoesNotContain("hepatitis", d.ParametersJson()));
        Assert.All(world.All<OutboxMessage>(), o => Assert.DoesNotContain("hepatitis", o.Payload));
    }

    [Fact]
    public void TheFixedTexts_AreNotClinical()
    {
        var request = new TrackedRequest(1, 1, MedicalRequestStage.Scheduled, 1);
        Assert.All(Enum.GetValues<CrewReminderTemplate>(), t =>
        {
            Assert.False(ClinicalKeywords.Match(CrewReminderTemplates.Body(t, request, null)));
            Assert.Equal(t, CrewReminderTemplates.Parse(CrewReminderTemplates.Code(t)));
        });
    }

    // ---- Links ----

    [Theory]
    [InlineData("Related", "related", "related")]
    [InlineData("FollowUp", "follow-up-of", "followed-by")]
    [InlineData("Duplicate", "duplicate-of", "duplicated-by")]
    [InlineData("Replaces", "replaces", "replaced-by")]
    public async Task ALink_IsOneRow_ReadFromBothSides(string type, string here, string there)
    {
        var world = new World();

        Assert.Equal(TrackingOutcome.Done, (await world.Link(SameCrew, type)).Outcome);

        var link = Assert.Single(world.All<MedicalRequestLink>());
        Assert.Equal((here, there), (RequestLinkRelations.Of(link, RequestId), RequestLinkRelations.Of(link, SameCrew)));
        Assert.Equal((SameCrew, RequestId), (link.OtherThan(RequestId), link.OtherThan(SameCrew)));
        // A row on each request, from its own side, without the other one's id or number.
        Assert.Equal(
            [(RequestId, RequestEventCodes.LinkCreated, $$"""{"kind":"{{here}}"}"""), (SameCrew, RequestEventCodes.LinkCreated, $$"""{"kind":"{{there}}"}""")],
            world.Journal.Select(d => (d.RequestId, d.ActionCode, d.ParametersJson())));
    }

    [Fact]
    public async Task TheSamePair_IsLinkedOnce_InEitherDirection_UntilTheLinkIsRemoved()
    {
        var world = new World();
        var link = await world.Link(SameCrew);

        Assert.Equal(TrackingCodes.AlreadyLinked, (await world.Link(SameCrew, "Duplicate")).Code);
        Assert.Equal(TrackingCodes.AlreadyLinked, (await world.Commands().LinkAsync(SameCrew, new(RequestId, "Related"), NewKey(), default)).Code);

        await world.Unlink(link.Id!.Value);
        Assert.Equal(TrackingOutcome.Done, (await world.Link(SameCrew, "Duplicate")).Outcome);
        Assert.Equal([false, true], world.All<MedicalRequestLink>().Select(l => l.IsActive));
    }

    [Fact]
    public async Task OnlyRelated_LinksTwoCrewMembersRequests()
    {
        var world = new World();

        foreach (var type in new[] { "FollowUp", "Duplicate", "Replaces" })
        {
            Assert.Contains(TrackingFields.OtherRequest, (await world.Link(OtherCrew, type)).Errors!.Keys);
        }

        Assert.Equal(TrackingOutcome.Done, (await world.Link(OtherCrew)).Outcome);
    }

    [Fact]
    public async Task TheOtherRequest_MustBeInScopeToo_AndTheAnswerDoesNotSayWhy()
    {
        var world = new World();

        var hidden = await world.Link(Hidden);
        var missing = await world.Link(424242);

        Assert.Equal([TrackingCommandService.OtherNotFound], hidden.Errors![TrackingFields.OtherRequest]);
        Assert.Equal(hidden.Errors, missing.Errors);
        Assert.Contains(TrackingFields.OtherRequest, (await world.Link(RequestId)).Errors!.Keys);
        Assert.Contains(TrackingFields.OtherRequest, (await world.Link(null)).Errors!.Keys);
        Assert.Contains(TrackingFields.LinkType, (await world.Link(SameCrew, "1")).Errors!.Keys);
        Assert.Empty(world.All<MedicalRequestLink>());
    }

    [Fact]
    public async Task RemovingALink_RemovesItFromBothSides_FromEither_AndReplays()
    {
        var world = new World();
        var id = (await world.Link(SameCrew, "FollowUp")).Id!.Value;
        var key = NewKey();

        Assert.Equal(TrackingOutcome.Done, (await world.Commands().UnlinkAsync(SameCrew, id, key, default)).Outcome);
        Assert.Equal(TrackingOutcome.Replayed, (await world.Commands().UnlinkAsync(SameCrew, id, key, default)).Outcome);
        Assert.Equal(TrackingOutcome.NotFound, (await world.Unlink(id)).Outcome);

        var link = Assert.Single(world.All<MedicalRequestLink>());
        Assert.Equal((false, (int?)Me, (DateTimeOffset?)Now), (link.IsActive, link.RemovedBy, link.RemovedAt));
        Assert.Equal(2, world.Journal.Count(d => d.ActionCode == RequestEventCodes.LinkRemoved));
    }

    [Fact]
    public async Task ALinkToARequestTheUserCannotOpen_OrOfAnotherRequest_IsNotFound()
    {
        var world = new World();
        var id = (await world.Link(SameCrew)).Id!.Value;

        Assert.Equal(TrackingOutcome.NotFound, (await world.Commands().UnlinkAsync(OtherCrew, id, NewKey(), default)).Outcome);
        world.OutOfScope.Add(SameCrew);
        Assert.Equal(TrackingOutcome.NotFound, (await world.Unlink(id)).Outcome);
        Assert.True(Assert.Single(world.All<MedicalRequestLink>()).IsActive);
    }

    [Fact]
    public async Task ALink_ReplaysItsKey()
    {
        var world = new World();
        var key = NewKey();
        var first = await world.Link(SameCrew, key: key);

        Assert.Equal((TrackingOutcome.Replayed, first.Id), Answer(await world.Link(SameCrew, key: key)));
        Assert.Contains("idempotencyKey", (await world.Link(OtherCrew, key: key)).Errors!.Keys);
    }

    private static (TrackingOutcome, int?) Answer(TrackingResult result) => (result.Outcome, result.Id);

    // ---- The world ----

    private sealed class World : ITrackingStore, ITrackingSession, ICommunicationSession, IRequestJournal, ICurrentUser, ICurrentPermissions
    {
        private readonly List<AuditableEntity> rows = [];
        private readonly List<OutboxMessage> outbox = [];
        private int nextId = 100;

        public HashSet<string> Granted { get; } =
        [
            Permissions.MedicalRequestsAssign, Permissions.MedicalRequestsSendCrewReminder, Permissions.MedicalRequestsViewCommunication, Permissions.MedicalRequestsLink,
        ];

        public Dictionary<int, MedicalRequestStage> Stages { get; } = new()
        {
            [RequestId] = MedicalRequestStage.Scheduled, [SameCrew] = MedicalRequestStage.Completed, [OtherCrew] = MedicalRequestStage.Approved, [Hidden] = MedicalRequestStage.Approved,
        };

        public HashSet<int> OutOfScope { get; } = [Hidden];

        public List<RequestEventDraft> Journal { get; } = [];

        public int UserId { get; set; } = Me;

        public DateTimeOffset Now { get; set; } = MedicalRequests.OverviewBaseline.Now;

        public bool DocumentMissing { get; set; }

        public bool Committed { get; private set; }

        public int Begun { get; private set; }

        public int MostOpenAtOnce { get; private set; }

        public TrackingCommandService Commands() => new(this, this, this, this, new Clock(Now));

        public Task<TrackingResult> Assign(int? to, int? previous, string? note = null, string? key = null) =>
            Commands().AssignAsync(RequestId, new AssignInput(to, previous, note), key ?? NewKey(), default);

        public Task<TrackingResult> Remind(string? template, string? note = null, string? key = null) =>
            Commands().RemindCrewAsync(RequestId, new CrewReminderInput(template, note), key ?? NewKey(), default);

        public Task<TrackingResult> Link(int? other, string type = "Related", string? key = null) =>
            Commands().LinkAsync(RequestId, new LinkInput(other, type), key ?? NewKey(), default);

        public Task<TrackingResult> Unlink(int linkId) => Commands().UnlinkAsync(RequestId, linkId, NewKey(), default);

        public IEnumerable<T> All<T>() => rows.OfType<T>().Concat(outbox.OfType<T>());

        public IEnumerable<(int, NotificationKind)> Notified() => All<InAppNotification>().Select(n => (n.UserId, n.Kind));

        public (string, string) LastEvent() => (Journal[^1].ActionCode, Journal[^1].ParametersJson());

        int? ICurrentUser.UserId => UserId;

        public bool Has(string permission) => Granted.Contains(permission);

        public void Append(RequestEventDraft draft) => Journal.Add(draft);

        public Task<ITrackingSession> BeginAsync(CancellationToken cancellationToken)
        {
            Begun++;
            return Task.FromResult<ITrackingSession>(this);
        }

        public ICommunicationSession Communication => this;

        public Task<IReadOnlyDictionary<int, TrackedRequest>> LockAsync(IReadOnlyCollection<int> requestIds, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, TrackedRequest>>(requestIds.Where(id => Stages.ContainsKey(id) && !OutOfScope.Contains(id)).ToDictionary(
                id => id, id => new TrackedRequest(id, 3, Stages[id], id == OtherCrew ? 459 : 458, new DateOnly(2026, 12, 15), new TimeOnly(9, 0), "HealthFirst")));

        public Task<MedicalRequestAssignment?> OpenAssignmentAsync(int requestId, CancellationToken cancellationToken) =>
            Find<MedicalRequestAssignment>(a => a.MedicalRequestId == requestId && a.IsOpen);

        public Task<MedicalRequestAssignment?> AssignmentByKeyAsync(Guid key, CancellationToken cancellationToken) =>
            Find<MedicalRequestAssignment>(a => a.IdempotencyKey == key || a.EndedIdempotencyKey == key);

        public Task<bool> AssignableAsync(int userId, CancellationToken cancellationToken) => Task.FromResult(userId is Me or Ana or Ben);

        public Task<MedicalRequestCrewReminder?> LastReminderAsync(int requestId, CancellationToken cancellationToken) =>
            Find<MedicalRequestCrewReminder>(r => r.MedicalRequestId == requestId);

        public Task<MedicalRequestCrewReminder?> ReminderByKeyAsync(Guid key, CancellationToken cancellationToken) =>
            Find<MedicalRequestCrewReminder>(r => r.IdempotencyKey == key);

        public Task<(IReadOnlyList<RequirementData> Requirements, IReadOnlyList<ReviewDocumentData> Documents)> DocumentsAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<(IReadOnlyList<RequirementData>, IReadOnlyList<ReviewDocumentData>)>((
                DocumentMissing
                    ? [new(1, 31, "Passport", DocumentSensitivity.Standard, RequirementLevel.Required, null, RequirementApplicability.Applies, null, null, null, null, 1, 1)]
                    : [],
                []));

        public Task<MedicalRequestLink?> ActiveLinkAsync(int requestId, int otherRequestId, CancellationToken cancellationToken) =>
            Find<MedicalRequestLink>(l => l.IsActive && l.Involves(requestId) && l.Involves(otherRequestId));

        public Task<MedicalRequestLink?> LinkAsync(int linkId, CancellationToken cancellationToken) => Find<MedicalRequestLink>(l => l.Id == linkId);

        public Task<MedicalRequestLink?> LinkByKeyAsync(Guid key, CancellationToken cancellationToken) => Find<MedicalRequestLink>(l => l.IdempotencyKey == key);

        public Task<CommunicationThread?> ThreadForAsync(int requestId, ThreadAudience audience, bool canViewClinical, CancellationToken cancellationToken) =>
            Find<CommunicationThread>(t => t.MedicalRequestId == requestId && t.Audience == audience && CommunicationRules.CanSee(t.Sensitivity, canViewClinical));

        public void Add(object entity)
        {
            if (entity is OutboxMessage message)
            {
                outbox.Add(message);
            }
            else
            {
                rows.Add((AuditableEntity)entity);
            }
        }

        public Task SaveAsync(CancellationToken cancellationToken)
        {
            foreach (var row in rows.Where(r => r.Id == 0))
            {
                row.Id = ++nextId;
            }

            foreach (var message in outbox.Where(m => m.Id == 0))
            {
                message.Id = ++nextId;
            }

            MostOpenAtOnce = Math.Max(MostOpenAtOnce, All<MedicalRequestAssignment>().Count(a => a.IsOpen));
            return Task.CompletedTask;
        }

        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            await SaveAsync(cancellationToken);
            Committed = true;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private Task<T?> Find<T>(Func<T, bool> match)
            where T : class => Task.FromResult(All<T>().LastOrDefault(match));

        // The parts of a communication session these commands don't use.
        public Task<CommunicationThread?> ThreadAsync(int threadId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CommunicationMessage?> MessageAsync(int messageId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CommunicationNoteItem?> NoteItemAsync(int itemId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CommunicationRead?> ReadAsync(int threadId, int userId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CommunicationThread?> ThreadByKeyAsync(Guid key, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CommunicationMessage?> MessageByKeyAsync(Guid key, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CommunicationNoteItem?> NoteItemByKeyAsync(Guid key, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<MentionCandidate>> MentionCandidatesAsync(int requestId, IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<int>> ApproverUserIdsAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<int>> ParticipantUserIdsAsync(int threadId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> ContactAllowedAsync(int requestId, ExternalContactKind kind, int contactId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<int>> UsableAttachmentIdsAsync(int requestId, int uploadedBy, bool allowClinical, IReadOnlyCollection<int> attachmentIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<InAppNotification?> NotificationAsync(int notificationId, int userId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> ReadJournalledSinceAsync(int requestId, int threadId, int userId, DateTimeOffset since, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
