using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;

namespace ImmunoCare.UnitTests.Communication;

/// <summary>The communication commands and reads (B1 to B9) against an in-memory world.</summary>
public sealed class CommunicationServiceTests
{
    private const int ClientId = 3;
    private const int RequestId = 1924;
    private const int CrewId = 458;
    private const int Me = 7;
    private const int Colleague = 9;
    private const int NoCommunication = 11;
    private const int ClinicalReader = 12;
    private const int ClinicContactId = 31;
    private const string Secret = "Crew BP is 180/110, results positive";
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 2, 0, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static string NewKey() => Guid.NewGuid().ToString();

    private static readonly string[] Everything =
    [
        Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewCommunication,
        Permissions.MedicalRequestsPostMessage, Permissions.MedicalRequestsRecordExternalMessage, Permissions.MedicalRequestsManageNoteItems,
        Permissions.MedicalRequestsSendExternalUpdate,
    ];

    private sealed class World
    {
        public MedicalRequestStage Stage = MedicalRequestStage.Approved;
        public readonly FakeSession Session = new();
        public readonly FakeJournal Journal = new();
        public string[] Granted = Everything;
        public bool ReadOnly;
        public int UserId = Me;
        public DateTimeOffset Now = CommunicationServiceTests.Now;

        public CommunicationAccess Access() =>
            new(new FakeRequests(this), new FakeClient(), new FakeUser(UserId), new FakePermissions(Granted));

        public CommunicationService Commands()
        {
            Session.Journal = Journal;
            Session.CurrentUser = UserId;
            return new(Access(), new FakeStore(Session), Journal, new FakePermissions(Granted), new FixedClock(Now));
        }

        public CommunicationQueryService Queries(FakeReadStore? read = null) =>
            new(Access(), read ?? new FakeReadStore(Session), new FakeStore(Session), new FakeAudit(), new FixedClock(Now));
    }

    private static async Task<(World World, int ThreadId, int MessageId)> WithThread(
        ThreadAudience audience = ThreadAudience.InternalTeam, ThreadSensitivity sensitivity = ThreadSensitivity.Standard, string body = "First")
    {
        var clinical = sensitivity == ThreadSensitivity.Clinical;
        var world = new World { Granted = clinical ? [.. Everything, Permissions.MedicalRequestsViewClinicalDocuments] : Everything };
        var result = await world.Commands().CreateThreadAsync(
            RequestId, new CreateThreadInput("Schedule", audience.ToString(), sensitivity.ToString(), clinical ? [ClinicalReader] : [Colleague], null, body), NewKey(), CancellationToken.None);
        Assert.Equal(CommunicationOutcome.Done, result.Outcome);
        return (world, result.Value!.ThreadId!.Value, result.Value.MessageId!.Value);
    }

    // ---- Threads and messages ----

    [Fact]
    public async Task CreateThread_AddsTheThread_ItsParticipants_ItsFirstMessage_AndTwoJournalRows()
    {
        var (world, threadId, messageId) = await WithThread();

        var thread = Assert.Single(world.Session.All<CommunicationThread>());
        Assert.Equal((threadId, ClientId, RequestId, ThreadAudience.InternalTeam), (thread.Id, thread.ClientId, thread.MedicalRequestId, thread.Audience));
        Assert.Equal([Me, Colleague], world.Session.All<CommunicationParticipant>().Select(p => p.UserId!.Value));
        Assert.Equal(messageId, Assert.Single(world.Session.All<CommunicationMessage>()).Id);
        Assert.Equal([RequestEventCodes.ThreadCreated, RequestEventCodes.MessagePosted], world.Journal.Drafts.Select(d => d.ActionCode));
        Assert.True(world.Session.Committed);
    }

    [Fact]
    public async Task EveryCommand_WritesAJournalRow_WithoutTheBody()
    {
        var world = new World();
        world.Session.Approvers = [Colleague];
        var commands = world.Commands();
        var created = (await commands.CreateThreadAsync(RequestId, new CreateThreadInput("Clinic", "Clinic", null, null, [new("ClinicContact", ClinicContactId)], Secret), NewKey(), default)).Value!;
        var threadId = created.ThreadId!.Value;
        var posted = (await commands.PostMessageAsync(threadId, new PostMessageInput(Secret, null, null), NewKey(), default)).Value!;
        await commands.PostMessageAsync(threadId, new PostMessageInput(Secret, null, new RecordedInput("ClinicContact", ClinicContactId, "Phone", Now.AddMinutes(-10))), NewKey(), default);
        await commands.EditMessageAsync(posted.MessageId!.Value, new EditMessageInput(Secret + " (edited)", 0), default);
        await commands.MarkThreadReadAsync(threadId, posted.MessageId.Value, default);
        await commands.UpdateThreadAsync(threadId, new UpdateThreadInput(0, "Clinic follow-up", null, null), default);
        var note = (await commands.CreateNoteItemAsync(RequestId, new NoteItemInput("Action", Secret, posted.MessageId, Colleague, new DateOnly(2026, 12, 30)), NewKey(), default)).Value!;
        await commands.UpdateNoteItemAsync(note.NoteItemId!.Value, new UpdateNoteItemInput(0, Secret, Colleague, new DateOnly(2026, 12, 30), true), default);
        await commands.SendUpdateToCrewAsync(RequestId, new OutgoingInput(Secret), NewKey(), default);
        await commands.NotifyApproverAsync(RequestId, new OutgoingInput(Secret), NewKey(), default);
        await commands.RetractMessageAsync(posted.MessageId.Value, new VersionInput(0), default);

        string[] expected =
        [
            RequestEventCodes.ThreadCreated, RequestEventCodes.MessagePosted, RequestEventCodes.MessagePosted, RequestEventCodes.MessageRecorded,
            RequestEventCodes.MessageEdited, RequestEventCodes.ThreadRead, RequestEventCodes.ThreadUpdated, RequestEventCodes.NoteItemCreated,
            RequestEventCodes.NoteItemUpdated, RequestEventCodes.ThreadCreated, RequestEventCodes.MessagePosted, RequestEventCodes.CrewUpdateSent,
            RequestEventCodes.ThreadCreated, RequestEventCodes.MessagePosted, RequestEventCodes.ApproverNotified, RequestEventCodes.MessageRetracted,
        ];
        Assert.Equal(expected, world.Journal.Drafts.Select(d => d.ActionCode));
        Assert.All(world.Journal.Drafts, draft =>
        {
            var json = draft.ParametersJson();
            Assert.DoesNotContain("180", json);
            Assert.DoesNotContain("positive", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Clinic follow-up", json);
        });
    }

    /// <summary>Someone who opens the request through their team or as view-all only (medical-request-tracking.md, T-3).</summary>
    [Fact]
    public async Task AReadOnlyViewer_WritesNothing_EvenWithThePermissions_ButCanStillRead()
    {
        var (world, threadId, _) = await WithThread();
        world.ReadOnly = true;
        var commands = world.Commands();
        var events = world.Journal.Drafts.Count;

        CommunicationOutcome[] refused =
        [
            (await commands.CreateThreadAsync(RequestId, new CreateThreadInput("Clinic", "Clinic", null, null, null, "Hello"), NewKey(), default)).Outcome,
            (await commands.PostMessageAsync(threadId, new PostMessageInput("Hello", null, null), NewKey(), default)).Outcome,
            (await commands.CreateNoteItemAsync(RequestId, new NoteItemInput("KeyNote", "Hello", null, null, null), NewKey(), default)).Outcome,
            (await commands.SendUpdateToCrewAsync(RequestId, new OutgoingInput("Hello"), NewKey(), default)).Outcome,
        ];

        Assert.All(refused, o => Assert.Equal(CommunicationOutcome.Refused, o));
        Assert.Equal(events, world.Journal.Drafts.Count);
        var reading = (await world.Access().OpenAsync(RequestId, permission: null, default)).Context!;
        Assert.False(reading.Viewer.CanApprove);
        Assert.True(reading.Viewer.CanViewCommunication);
    }

    [Fact]
    public async Task Broadcast_IsJournalledToo()
    {
        var (world, _, _) = await WithThread();

        var result = await world.Commands().BroadcastAsync(RequestId, new OutgoingInput("Team, note the new date."), NewKey(), default);

        Assert.Equal(CommunicationOutcome.Done, result.Outcome);
        Assert.Equal(RequestEventCodes.TeamBroadcast, world.Journal.Drafts[^1].ActionCode);
    }

    [Fact]
    public async Task PostMessage_IsReplayedForTheSameKey()
    {
        var (world, threadId, _) = await WithThread();
        var key = NewKey();

        var first = await world.Commands().PostMessageAsync(threadId, new PostMessageInput("Hello", null, null), key, default);
        var again = await world.Commands().PostMessageAsync(threadId, new PostMessageInput("Hello", null, null), key, default);

        Assert.Equal(CommunicationOutcome.Replayed, again.Outcome);
        Assert.Equal(first.Value!.MessageId, again.Value!.MessageId);
        Assert.Equal(2, world.Session.All<CommunicationMessage>().Count());
    }

    [Fact]
    public async Task ABodyOverTheLimit_OrBlank_IsRefused()
    {
        var (world, threadId, _) = await WithThread();

        var tooLong = await world.Commands().PostMessageAsync(threadId, new PostMessageInput(new string('a', 4001), null, null), NewKey(), default);
        var blank = await world.Commands().PostMessageAsync(threadId, new PostMessageInput("   ", null, null), NewKey(), default);

        Assert.Equal(CommunicationOutcome.Invalid, tooLong.Outcome);
        Assert.Equal([CommunicationService.BodyTooLong], tooLong.Errors![CommunicationFields.Body]);
        Assert.Equal(CommunicationOutcome.Invalid, blank.Outcome);
    }

    [Fact]
    public async Task MoreThanFiveAttachments_OrAnotherRequestsFiles_AreRefused()
    {
        var (world, threadId, _) = await WithThread();
        world.Session.UsableAttachments = [1, 2, 3, 4, 5, 6];

        var six = await world.Commands().PostMessageAsync(threadId, new PostMessageInput("Files", [1, 2, 3, 4, 5, 6], null), NewKey(), default);
        var foreign = await world.Commands().PostMessageAsync(threadId, new PostMessageInput("Files", [1, 99], null), NewKey(), default);
        var fine = await world.Commands().PostMessageAsync(threadId, new PostMessageInput("Files", [1, 2], null), NewKey(), default);

        Assert.Equal(CommunicationOutcome.Invalid, six.Outcome);
        Assert.Equal(CommunicationOutcome.Invalid, foreign.Outcome);
        Assert.Equal(CommunicationOutcome.Done, fine.Outcome);
        Assert.Equal(2, world.Session.All<CommunicationMessageAttachment>().Count());
    }

    [Fact]
    public async Task AMessageThatLooksClinical_IsFlagged_NotBlocked()
    {
        var (world, threadId, _) = await WithThread();

        var result = await world.Commands().PostMessageAsync(threadId, new PostMessageInput("The blood results are in", null, null), NewKey(), default);

        Assert.Equal(CommunicationOutcome.Done, result.Outcome);
        Assert.True(result.Value!.LooksClinical);
    }

    // ---- Edit window and retraction ----

    [Fact]
    public async Task Edit_WithinTheWindow_KeepsTheOldBody()
    {
        var (world, _, messageId) = await WithThread(body: "Frist");
        world.Now = Now.AddMinutes(10);

        var result = await world.Commands().EditMessageAsync(messageId, new EditMessageInput("First", 0), default);

        Assert.Equal(CommunicationOutcome.Done, result.Outcome);
        Assert.Equal("Frist", Assert.Single(world.Session.All<CommunicationMessageRevision>()).Body);
        Assert.Equal("First", Assert.Single(world.Session.All<CommunicationMessage>()).Body);
    }

    [Fact]
    public async Task Edit_AfterTheWindow_BySomeoneElse_OrStale_IsRefused()
    {
        var (world, _, messageId) = await WithThread();

        world.Now = Now.AddMinutes(16);
        Assert.Equal(CommunicationCodes.EditWindowPassed, (await world.Commands().EditMessageAsync(messageId, new EditMessageInput("x", 0), default)).Code);

        world.Now = Now.AddMinutes(1);
        Assert.Equal(CommunicationCodes.Stale, (await world.Commands().EditMessageAsync(messageId, new EditMessageInput("x", 3), default)).Code);

        world.UserId = Colleague;
        Assert.Equal(CommunicationOutcome.NotYours, (await world.Commands().EditMessageAsync(messageId, new EditMessageInput("x", 0), default)).Outcome);
        Assert.Empty(world.Session.All<CommunicationMessageRevision>());
    }

    [Fact]
    public async Task Retract_HidesTheBody_ButKeepsIt()
    {
        var (world, threadId, messageId) = await WithThread(body: "Wrong thread, sorry");

        var result = await world.Commands().RetractMessageAsync(messageId, new VersionInput(0), default);
        var again = await world.Commands().RetractMessageAsync(messageId, new VersionInput(0), default);
        var view = (await world.Queries().MessagesAsync(threadId, null, null, null, default))!.Value!.Items.Single();

        Assert.Equal(CommunicationOutcome.Done, result.Outcome);
        Assert.Equal(CommunicationCodes.Retracted, again.Code);
        Assert.Equal("Wrong thread, sorry", Assert.Single(world.Session.All<CommunicationMessage>()).Body);
        Assert.True(view.Retracted);
        Assert.Null(view.Body);
        Assert.Null(view.Attachments);
    }

    /// <summary>Someone who can only read the request takes back their own answer to a clarification, and nothing else.</summary>
    [Theory]
    [InlineData(ThreadKind.Clarification, Me, true, true)]
    [InlineData(ThreadKind.Clarification, Me, false, false)]
    [InlineData(ThreadKind.Clarification, Colleague, true, false)]
    [InlineData(ThreadKind.General, Me, true, false)]
    public async Task AReader_RetractsOnlyTheirOwnAnswer_AndEditsNothing(ThreadKind kind, int author, bool mayRespond, bool allowed)
    {
        var (world, threadId, messageId) = await WithThread();
        Assert.Single(world.Session.All<CommunicationThread>()).Kind = kind;
        Assert.Single(world.Session.All<CommunicationMessage>()).ActorUserId = author;
        world.ReadOnly = true;
        world.Granted = mayRespond ? [.. Everything, Permissions.MedicalRequestsRespondClarification] : Everything;

        var view = (await world.Queries().MessagesAsync(threadId, null, null, null, default))!.Value!.Items.Single();
        var edited = await world.Commands().EditMessageAsync(messageId, new EditMessageInput("Changed", 0), default);
        var retracted = await world.Commands().RetractMessageAsync(messageId, new VersionInput(0), default);

        Assert.Equal((false, allowed), (view.Editable, view.Retractable));
        Assert.Equal(CommunicationOutcome.Refused, edited.Outcome);
        Assert.Equal(allowed ? CommunicationOutcome.Done : CommunicationOutcome.Refused, retracted.Outcome);
        Assert.Equal(allowed, Assert.Single(world.Session.All<CommunicationMessage>()).IsRetracted);
        Assert.Equal(allowed, world.Journal.Drafts.Any(d => d.ActionCode == RequestEventCodes.MessageRetracted));
    }

    [Fact]
    public async Task AWriter_MayEditAndRetractTheirOwnMessage_AndNobodyElses()
    {
        var (world, threadId, _) = await WithThread();

        var own = (await world.Queries().MessagesAsync(threadId, null, null, null, default))!.Value!.Items.Single();
        world.UserId = Colleague;
        var others = (await world.Queries().MessagesAsync(threadId, null, null, null, default))!.Value!.Items.Single();

        Assert.Equal((true, true), (own.Editable, own.Retractable));
        Assert.Equal((false, false), (others.Editable, others.Retractable));
    }

    // ---- Mentions ----

    [Fact]
    public async Task Mentions_NotifyOnlyUsersWhoCanReadTheThread()
    {
        var (world, threadId, _) = await WithThread();

        await world.Commands().PostMessageAsync(
            threadId, new PostMessageInput($"@[Ben](user:{Colleague}) @[Cy](user:{NoCommunication}) @[Me](user:{Me})", null, null), NewKey(), default);

        Assert.Equal([Colleague, Me], world.Session.All<CommunicationMention>().Select(m => m.UserId));
        var notified = Assert.Single(world.Session.All<InAppNotification>());
        Assert.Equal((Colleague, NotificationKind.Mention), (notified.UserId, notified.Kind));
    }

    [Fact]
    public async Task InAClinicalThread_OnlyClinicalReadersCanBeMentioned()
    {
        var (world, threadId, _) = await WithThread(sensitivity: ThreadSensitivity.Clinical);

        await world.Commands().PostMessageAsync(
            threadId, new PostMessageInput($"@[Ben](user:{Colleague}) @[Dee](user:{ClinicalReader})", null, null), NewKey(), default);

        Assert.Equal([ClinicalReader], world.Session.All<CommunicationMention>().Select(m => m.UserId));
    }

    [Fact]
    public async Task ARenderedMention_OfAnIneligibleUser_IsPlainText()
    {
        var (world, threadId, _) = await WithThread(body: $"Hi @[Cy](user:{NoCommunication}) and @[Ben](user:{Colleague})");

        var body = (await world.Queries().MessagesAsync(threadId, null, null, null, default))!.Value!.Items.Single().Body!;

        var spans = Assert.Single(body.Blocks).Spans!;
        Assert.DoesNotContain(spans, s => s.Type == "mention" && s.UserId == NoCommunication);
        Assert.Contains(spans, s => s.Type == "mention" && s.UserId == Colleague);
    }

    // ---- Clinical threads ----

    [Fact]
    public async Task AClinicalThread_CantBeStarted_WithoutClinicalAccess()
    {
        var world = new World();

        var result = await world.Commands().CreateThreadAsync(RequestId, new CreateThreadInput("Labs", "InternalTeam", "Clinical", null, null, "x"), NewKey(), default);

        Assert.Equal(CommunicationOutcome.Invalid, result.Outcome);
        Assert.Contains(CommunicationFields.Sensitivity, result.Errors!.Keys);
    }

    [Fact]
    public async Task AClinicalThread_IsAbsent_ForAViewerWithoutClinicalAccess()
    {
        var world = new World { Granted = [.. Everything, Permissions.MedicalRequestsViewClinicalDocuments] };
        var clinical = (await world.Commands().CreateThreadAsync(RequestId, new CreateThreadInput("Labs", "InternalTeam", "Clinical", [ClinicalReader], null, "x"), NewKey(), default)).Value!;
        await world.Commands().CreateThreadAsync(RequestId, new CreateThreadInput("Logistics", "InternalTeam", null, [Colleague], null, "y"), NewKey(), default);
        world.UserId = Colleague;
        world.Granted = Everything;

        var threads = (await world.Queries().ThreadsAsync(RequestId, null, default))!.Value!;
        var post = await world.Commands().PostMessageAsync(clinical.ThreadId!.Value, new PostMessageInput("hi", null, null), NewKey(), default);
        var messages = await world.Queries().MessagesAsync(clinical.ThreadId.Value, null, null, null, default);

        Assert.Equal(["Logistics"], threads.Items.Select(t => t.Subject));
        Assert.Equal(1, threads.Unread.All);
        Assert.Equal(CommunicationOutcome.NotFound, post.Outcome);
        Assert.Null(messages);
    }

    [Fact]
    public async Task ANoteFromAClinicalMessage_IsClinical_AndAbsentWithoutClinicalAccess()
    {
        var world = new World { Granted = [.. Everything, Permissions.MedicalRequestsViewClinicalDocuments] };
        var clinical = (await world.Commands().CreateThreadAsync(RequestId, new CreateThreadInput("Labs", "InternalTeam", "Clinical", null, null, "x"), NewKey(), default)).Value!;
        await world.Commands().CreateNoteItemAsync(RequestId, new NoteItemInput("KeyNote", "From the labs", clinical.MessageId, null, null), NewKey(), default);
        await world.Commands().CreateNoteItemAsync(RequestId, new NoteItemInput("Decision", "Go ahead", null, null, null), NewKey(), default);
        world.Granted = Everything;

        var items = (await world.Queries().NoteItemsAsync(RequestId, null, default))!.Value!;

        Assert.Equal(ThreadSensitivity.Clinical, world.Session.All<CommunicationNoteItem>().First().Sensitivity);
        Assert.Equal(["Decision"], items.Items.Select(i => i.Kind));
        Assert.Equal(new NoteItemCountsView(0, 0, 1), items.Counts);
    }

    // ---- Unread counts ----

    [Fact]
    public async Task UnreadCounts_ArePerAudience_AndGoDownWhenRead()
    {
        var (world, threadId, _) = await WithThread();
        var clinic = (await world.Commands().CreateThreadAsync(RequestId, new CreateThreadInput("Clinic", "Clinic", null, [Colleague], null, "c1"), NewKey(), default)).Value!;
        world.UserId = Colleague;

        var before = (await world.Queries().ThreadsAsync(RequestId, null, default))!.Value!;
        var last = world.Session.All<CommunicationMessage>().Where(m => m.ThreadId == threadId).Max(m => m.Id);
        await world.Commands().MarkThreadReadAsync(threadId, last, default);
        var after = (await world.Queries().ThreadsAsync(RequestId, null, default))!.Value!;
        var clinicOnly = (await world.Queries().ThreadsAsync(RequestId, "Clinic", default))!.Value!;

        Assert.Equal(new AudienceCountsView(2, 1, 1, 0, 0), before.Unread);
        Assert.Equal(new AudienceCountsView(1, 0, 1, 0, 0), after.Unread);
        Assert.Equal([clinic.ThreadId!.Value], clinicOnly.Items.Select(t => t.Id));
        Assert.Equal(ClinicalKeywords.All, before.ClinicalKeywords);
    }

    [Fact]
    public async Task MarkRead_IsJournalledOncePerVisit()
    {
        var (world, threadId, messageId) = await WithThread();
        world.UserId = Colleague;
        var second = (await world.Commands().PostMessageAsync(threadId, new PostMessageInput("Two", null, null), NewKey(), default)).Value!.MessageId!.Value;
        var count = world.Journal.Drafts.Count;

        await world.Commands().MarkThreadReadAsync(threadId, messageId, default);
        await world.Commands().MarkThreadReadAsync(threadId, second, default);

        Assert.Equal(1, world.Journal.Drafts.Skip(count).Count(d => d.ActionCode == RequestEventCodes.ThreadRead));
    }

    // ---- Recorded external messages ----

    [Fact]
    public async Task ARecordedMessage_NamesTheContact_TheRecorder_AndTheSource()
    {
        var (world, threadId, _) = await WithThread(ThreadAudience.Clinic);
        world.Session.ContactNames[ClinicContactId] = ("Liza Cruz", "Clinic Coordinator · HealthFirst Clinic");

        var result = await world.Commands().PostMessageAsync(
            threadId, new PostMessageInput("Slot confirmed for 9:00", null, new RecordedInput("ClinicContact", ClinicContactId, "Email", Now.AddHours(-1))), NewKey(), default);
        var view = (await world.Queries().MessagesAsync(threadId, null, null, null, default))!.Value!.Items[^1];

        Assert.Equal(CommunicationOutcome.Done, result.Outcome);
        var message = world.Session.All<CommunicationMessage>().Last();
        Assert.Equal((Me, ExternalContactKind.ClinicContact, ClinicContactId, MessageSource.Email, Now.AddHours(-1)),
            (message.ActorUserId, message.OnBehalfOfKind!.Value, message.OnBehalfOfId!.Value, message.Source, message.ReceivedAt!.Value));
        Assert.Equal(new PersonView("ClinicContact", "Liza Cruz", "Clinic Coordinator · HealthFirst Clinic", ContactId: ClinicContactId), view.Author);
        Assert.Equal(Me, view.RecordedBy!.UserId);
        Assert.Equal("Email", view.Source);
        var draft = world.Journal.Drafts[^1];
        Assert.Equal((RequestEventCodes.MessageRecorded, ExternalContactKind.ClinicContact, ClinicContactId, MessageSource.Email),
            (draft.ActionCode, draft.OnBehalfOfKind!.Value, draft.OnBehalfOfId!.Value, draft.Source!.Value));
    }

    [Fact]
    public async Task Recording_NeedsItsPermission_ARightContact_AndAPastTime()
    {
        var (world, threadId, _) = await WithThread(ThreadAudience.Clinic);
        RecordedInput Recorded(string kind = "ClinicContact", int id = ClinicContactId, string source = "Phone", int minutes = -5) =>
            new(kind, id, source, Now.AddMinutes(minutes));

        Assert.Equal(CommunicationFields.Contact, (await world.Commands().PostMessageAsync(threadId, new PostMessageInput("x", null, Recorded("CrewMember", CrewId)), NewKey(), default)).Errors!.Keys.Single());
        Assert.Equal(CommunicationFields.Contact, (await world.Commands().PostMessageAsync(threadId, new PostMessageInput("x", null, Recorded(id: 99)), NewKey(), default)).Errors!.Keys.Single());
        Assert.Equal(CommunicationFields.Source, (await world.Commands().PostMessageAsync(threadId, new PostMessageInput("x", null, Recorded(source: "Portal")), NewKey(), default)).Errors!.Keys.Single());
        Assert.Equal(CommunicationFields.ReceivedAt, (await world.Commands().PostMessageAsync(threadId, new PostMessageInput("x", null, Recorded(minutes: 30)), NewKey(), default)).Errors!.Keys.Single());

        world.Granted = [.. Everything.Where(p => p != Permissions.MedicalRequestsRecordExternalMessage)];
        var refused = await world.Commands().PostMessageAsync(threadId, new PostMessageInput("x", null, Recorded()), NewKey(), default);
        Assert.Equal((CommunicationOutcome.Refused, Permissions.MedicalRequestsRecordExternalMessage), (refused.Outcome, refused.MissingPermission));
    }

    // ---- Outgoing updates ----

    [Fact]
    public async Task SendUpdateToCrew_PostsToTheCrewThread_AndQueuesAnIdsOnlyEvent()
    {
        var world = new World();

        var result = await world.Commands().SendUpdateToCrewAsync(RequestId, new OutgoingInput(Secret), NewKey(), default);

        var thread = Assert.Single(world.Session.All<CommunicationThread>());
        var message = Assert.Single(world.Session.All<CommunicationMessage>());
        var outbox = Assert.Single(world.Session.All<OutboxMessage>());
        Assert.Equal((ThreadAudience.Crew, CommunicationService.CrewThreadSubject), (thread.Audience, thread.Subject));
        Assert.Contains(world.Session.All<CommunicationParticipant>(), p => p.Kind == ParticipantKind.CrewMember && p.ContactId == CrewId);
        Assert.Equal(outbox.Id, message.OutboxMessageId);
        Assert.Equal(CrewUpdateRequestedEvent.Type, outbox.Type);
        Assert.Equal(new CrewUpdateRequestedEvent(ClientId, RequestId, thread.Id, message.Id, CrewId), JsonSerializer.Deserialize<CrewUpdateRequestedEvent>(outbox.Payload, Web));
        AssertIdsOnly(outbox.Payload);
        Assert.Equal(CommunicationOutcome.Done, result.Outcome);
    }

    [Fact]
    public async Task NotifyApprover_NotifiesTheApprovers_AndQueuesAnIdsOnlyEvent()
    {
        var world = new World();
        world.Session.Approvers = [Me, Colleague, ClinicalReader];

        await world.Commands().NotifyApproverAsync(RequestId, new OutgoingInput(Secret), NewKey(), default);

        var outbox = Assert.Single(world.Session.All<OutboxMessage>());
        var payload = JsonSerializer.Deserialize<ApproverNotifiedEvent>(outbox.Payload, Web)!;
        Assert.Equal([Colleague, ClinicalReader], payload.UserIds);
        Assert.Equal([Colleague, ClinicalReader], world.Session.All<InAppNotification>().Select(n => n.UserId));
        Assert.All(world.Session.All<InAppNotification>(), n => Assert.Equal(NotificationKind.ApproverNotified, n.Kind));
        AssertIdsOnly(outbox.Payload);
    }

    [Fact]
    public async Task Broadcast_NotifiesTheInternalParticipants_AndQueuesAnIdsOnlyEvent()
    {
        var (world, threadId, _) = await WithThread();

        await world.Commands().BroadcastAsync(RequestId, new OutgoingInput(Secret), NewKey(), default);

        var outbox = Assert.Single(world.Session.All<OutboxMessage>());
        var payload = JsonSerializer.Deserialize<TeamBroadcastEvent>(outbox.Payload, Web)!;
        Assert.Equal((ClientId, RequestId, threadId, world.Session.All<CommunicationMessage>().Last().Id), (payload.ClientId, payload.RequestId, payload.ThreadId, payload.MessageId));
        Assert.Equal([Colleague], payload.UserIds);
        Assert.Equal([Colleague], world.Session.All<InAppNotification>().Select(n => n.UserId));
        AssertIdsOnly(outbox.Payload);
    }

    [Fact]
    public async Task AnUpdateToCrew_ShowsQueued()
    {
        var world = new World();
        await world.Commands().SendUpdateToCrewAsync(RequestId, new OutgoingInput("Bring your passport."), NewKey(), default);
        var threadId = world.Session.All<CommunicationThread>().Single().Id;

        var view = (await world.Queries().MessagesAsync(threadId, null, null, null, default))!.Value!.Items.Single();

        Assert.Equal("Queued", view.Delivery);
    }

    [Fact]
    public async Task NotifyApprover_SkipsApproversWhoCantReadTheThread()
    {
        var world = new World();
        world.Session.Approvers = [Colleague, NoCommunication];

        await world.Commands().NotifyApproverAsync(RequestId, new OutgoingInput("Please review"), NewKey(), default);

        var payload = JsonSerializer.Deserialize<ApproverNotifiedEvent>(Assert.Single(world.Session.All<OutboxMessage>()).Payload, Web)!;
        Assert.Equal([Colleague], payload.UserIds);
        Assert.Equal([Colleague], world.Session.All<InAppNotification>().Select(n => n.UserId));
    }

    [Fact]
    public async Task NotifyApprover_WithOnlyApproversWhoCantReadIt_HasNobodyToTell()
    {
        var world = new World();
        world.Session.Approvers = [NoCommunication];

        var result = await world.Commands().NotifyApproverAsync(RequestId, new OutgoingInput("Please review"), NewKey(), default);

        Assert.Equal(CommunicationCodes.NoRecipients, result.Code);
        Assert.Empty(world.Session.All<OutboxMessage>());
    }

    [Fact]
    public async Task Broadcast_WithNobodyToTell_IsRefused()
    {
        var world = new World();

        var result = await world.Commands().BroadcastAsync(RequestId, new OutgoingInput("Hello?"), NewKey(), default);

        Assert.Equal(CommunicationCodes.NoRecipients, result.Code);
        Assert.Empty(world.Session.All<OutboxMessage>());
    }

    // ---- Closed requests ----

    [Fact]
    public async Task OnAClosedRequest_InternalPostsAndNotesAreAllowed_ExternalOnesAndOutgoingAreNot()
    {
        var (world, internalThread, _) = await WithThread();
        var clinic = (await world.Commands().CreateThreadAsync(RequestId, new CreateThreadInput("Clinic", "Clinic", null, null, null, "x"), NewKey(), default)).Value!.ThreadId!.Value;
        world.Stage = MedicalRequestStage.Completed;
        var commands = world.Commands();

        Assert.Equal(CommunicationOutcome.Done, (await commands.PostMessageAsync(internalThread, new PostMessageInput("Follow-up", null, null), NewKey(), default)).Outcome);
        Assert.Equal(CommunicationOutcome.Done, (await commands.CreateNoteItemAsync(RequestId, new NoteItemInput("Action", "File the certificate", null, null, null), NewKey(), default)).Outcome);
        Assert.Equal(CommunicationOutcome.Done, (await commands.PostMessageAsync(clinic, new PostMessageInput("They called", null, new RecordedInput("ClinicContact", ClinicContactId, "Phone", Now)), NewKey(), default)).Outcome);
        Assert.Equal(CommunicationCodes.RequestClosed, (await commands.PostMessageAsync(clinic, new PostMessageInput("Hi clinic", null, null), NewKey(), default)).Code);
        Assert.Equal(CommunicationCodes.RequestClosed, (await commands.CreateThreadAsync(RequestId, new CreateThreadInput("Crew", "Crew", null, null, null, "x"), NewKey(), default)).Code);
        Assert.Equal(CommunicationCodes.RequestClosed, (await commands.SendUpdateToCrewAsync(RequestId, new OutgoingInput("x"), NewKey(), default)).Code);
        Assert.Equal(CommunicationCodes.RequestClosed, (await commands.BroadcastAsync(RequestId, new OutgoingInput("x"), NewKey(), default)).Code);
    }

    [Fact]
    public async Task ARequestClosedRefusal_NamesTheRequest_ForTheAccessLog()
    {
        var (world, _, _) = await WithThread();
        var clinic = (await world.Commands().CreateThreadAsync(RequestId, new CreateThreadInput("Clinic", "Clinic", null, null, null, "x"), NewKey(), default)).Value!.ThreadId!.Value;
        world.Stage = MedicalRequestStage.Cancelled;
        var commands = world.Commands();

        Assert.Equal(RequestId, (await commands.PostMessageAsync(clinic, new PostMessageInput("Hi clinic", null, null), NewKey(), default)).RequestId);
        Assert.Equal(RequestId, (await commands.NotifyApproverAsync(RequestId, new OutgoingInput("x"), NewKey(), default)).RequestId);
        Assert.Equal(RequestId, (await commands.CreateThreadAsync(RequestId, new CreateThreadInput("Crew", "Crew", null, null, null, "x"), NewKey(), default)).RequestId);
    }

    // ---- Files, notifications and the mention picker ----

    [Fact]
    public async Task AClinicalFile_IsRefusedInAStandardThread_AndAcceptedInAClinicalOne()
    {
        var (standard, standardThread, _) = await WithThread();
        standard.Session.UsableAttachments = [41];
        standard.Session.ClinicalAttachments = [41];
        var refused = await standard.Commands().PostMessageAsync(standardThread, new PostMessageInput("Lab", [41], null), NewKey(), default);
        Assert.Equal(CommunicationService.AttachmentsUnusable, refused.Errors![CommunicationFields.Attachments].Single());

        var (clinical, clinicalThread, _) = await WithThread(sensitivity: ThreadSensitivity.Clinical);
        clinical.Session.UsableAttachments = [41];
        clinical.Session.ClinicalAttachments = [41];
        var accepted = await clinical.Commands().PostMessageAsync(clinicalThread, new PostMessageInput("Lab", [41], null), NewKey(), default);
        Assert.Equal(CommunicationOutcome.Done, accepted.Outcome);
        Assert.Equal(41, Assert.Single(clinical.Session.All<CommunicationMessageAttachment>()).AttachmentId);
    }

    [Fact]
    public async Task ANotification_IsMarkedRead_ByItsUserOnly_Once()
    {
        var (world, _, _) = await WithThread(body: $"See @[Colleague](user:{Colleague})");
        var notification = Assert.Single(world.Session.All<InAppNotification>());

        Assert.Equal(CommunicationOutcome.NotFound, (await world.Commands().MarkNotificationReadAsync(notification.Id, default)).Outcome);

        world.UserId = Colleague;
        var read = await world.Commands().MarkNotificationReadAsync(notification.Id, default);
        Assert.Equal((CommunicationOutcome.Done, Now), (read.Outcome, read.Value!.ReadAt));
        world.Now = Now.AddMinutes(5);
        Assert.Equal(Now, (await world.Commands().MarkNotificationReadAsync(notification.Id, default)).Value!.ReadAt);
        Assert.Empty(world.Journal.Drafts.Where(d => d.ActionCode == RequestEventCodes.ThreadRead));
    }

    [Fact]
    public async Task ANotificationAboutAThreadNowHidden_CantBeMarkedRead()
    {
        var (world, _, _) = await WithThread(sensitivity: ThreadSensitivity.Clinical, body: $"See @[Reader](user:{ClinicalReader})");
        var notification = Assert.Single(world.Session.All<InAppNotification>());
        world.UserId = ClinicalReader;
        world.Granted = Everything;

        Assert.Equal(CommunicationOutcome.NotFound, (await world.Commands().MarkNotificationReadAsync(notification.Id, default)).Outcome);
        Assert.Null(notification.ReadAt);
    }

    [Fact]
    public async Task TheMentionPicker_OffersEligibleUsers_ForTheThreadsSensitivity()
    {
        var (world, threadId, _) = await WithThread(sensitivity: ThreadSensitivity.Clinical);
        var queries = world.Queries();

        Assert.Equal([Colleague, ClinicalReader], (await queries.MentionableUsersAsync(RequestId, null, null, null, default))!.Value!.Select(p => p.UserId));
        Assert.Equal([ClinicalReader], (await queries.MentionableUsersAsync(RequestId, threadId, null, null, default))!.Value!.Select(p => p.UserId));
        Assert.Equal([ClinicalReader], (await queries.MentionableUsersAsync(RequestId, null, "Clinical", null, default))!.Value!.Select(p => p.UserId));
        Assert.Null(await queries.MentionableUsersAsync(RequestId, null, "Secret", null, default));

        world.Granted = Everything;
        Assert.Null(await world.Queries().MentionableUsersAsync(RequestId, threadId, null, null, default));
        Assert.Null(await world.Queries().MentionableUsersAsync(RequestId, null, "Clinical", null, default));
        world.Granted = [Permissions.MedicalRequestsView, Permissions.MedicalRequestsViewCommunication];
        Assert.Equal(Permissions.MedicalRequestsPostMessage, (await world.Queries().MentionableUsersAsync(RequestId, null, null, null, default))!.MissingPermission);
    }

    // ---- Access ----

    [Fact]
    public async Task WithoutViewCommunication_EveryCommandIsRefused_AndNothingIsRead()
    {
        var world = new World { Granted = [Permissions.MedicalRequestsView, Permissions.MedicalRequestsPostMessage] };

        var result = await world.Commands().CreateThreadAsync(RequestId, new CreateThreadInput("x", "InternalTeam", null, null, null, "x"), NewKey(), default);
        var read = await world.Queries().ThreadsAsync(RequestId, null, default);

        Assert.Equal((CommunicationOutcome.Refused, Permissions.MedicalRequestsViewCommunication), (result.Outcome, result.MissingPermission));
        Assert.Equal(Permissions.MedicalRequestsViewCommunication, read!.MissingPermission);
        Assert.Equal(0, world.Session.Reads);
    }

    [Fact]
    public async Task ADraft_OrAnotherClientsRequest_IsNotFound()
    {
        var world = new World { Stage = MedicalRequestStage.Draft };

        Assert.Equal(CommunicationOutcome.NotFound, (await world.Commands().CreateNoteItemAsync(RequestId, new NoteItemInput("KeyNote", "x", null, null, null), NewKey(), default)).Outcome);
        Assert.Null(await new World().Queries().ThreadsAsync(RequestId + 1, null, default));
    }

    [Fact]
    public async Task OnlyTheCreator_OrAnAdministrator_ChangesAThread()
    {
        var (world, threadId, _) = await WithThread();
        world.UserId = Colleague;

        Assert.Equal(CommunicationOutcome.NotYours, (await world.Commands().UpdateThreadAsync(threadId, new UpdateThreadInput(0, null, "Closed", null), default)).Outcome);

        world.Granted = [.. Everything, Permissions.UsersManage];
        Assert.Equal(CommunicationOutcome.Done, (await world.Commands().UpdateThreadAsync(threadId, new UpdateThreadInput(0, null, "Closed", null), default)).Outcome);
        Assert.Equal(CommunicationCodes.ThreadClosed, (await world.Commands().PostMessageAsync(threadId, new PostMessageInput("x", null, null), NewKey(), default)).Code);
    }

    [Fact]
    public async Task SensitivityCantBeLowered()
    {
        var world = new World { Granted = [.. Everything, Permissions.MedicalRequestsViewClinicalDocuments] };
        var threadId = (await world.Commands().CreateThreadAsync(RequestId, new CreateThreadInput("Labs", "InternalTeam", "Clinical", null, null, "x"), NewKey(), default)).Value!.ThreadId!.Value;

        var result = await world.Commands().UpdateThreadAsync(threadId, new UpdateThreadInput(0, null, null, "Standard"), default);

        Assert.Equal(CommunicationCodes.SensitivityLowered, result.Code);
    }

    // ---- Note items ----

    [Fact]
    public async Task AnAction_FromAMessage_IsAssigned_AndCompleted()
    {
        var (world, _, messageId) = await WithThread();

        var created = await world.Commands().CreateNoteItemAsync(RequestId, new NoteItemInput("Action", "Call the clinic", messageId, Colleague, new DateOnly(2026, 12, 28)), NewKey(), default);
        var done = await world.Commands().UpdateNoteItemAsync(created.Value!.NoteItemId!.Value, new UpdateNoteItemInput(0, "Call the clinic", Colleague, new DateOnly(2026, 12, 28), true), default);

        var item = Assert.Single(world.Session.All<CommunicationNoteItem>());
        Assert.Equal(CommunicationOutcome.Done, done.Outcome);
        Assert.Equal((messageId, Colleague, Me), (item.SourceMessageId!.Value, item.AssigneeUserId!.Value, item.DoneBy!.Value));
        Assert.Equal(Now, item.DoneAt);
    }

    [Fact]
    public async Task ANoteOrDecision_HasNoAssignee_AndAnAssigneeMustSeeTheRequest()
    {
        var world = new World();

        var note = await world.Commands().CreateNoteItemAsync(RequestId, new NoteItemInput("KeyNote", "x", null, Colleague, null), NewKey(), default);
        var outsider = await world.Commands().CreateNoteItemAsync(RequestId, new NoteItemInput("Action", "x", null, NoCommunication, null), NewKey(), default);

        Assert.Equal(CommunicationOutcome.Invalid, note.Outcome);
        Assert.Equal(CommunicationOutcome.Invalid, outsider.Outcome);
        Assert.Empty(world.Session.All<CommunicationNoteItem>());
    }

    // ---- System Notifications ----

    [Fact]
    public async Task SystemNotifications_AreBuiltFromTheJournal_WithGenericClinicalText()
    {
        var world = new World();
        var read = new FakeReadStore(world.Session)
        {
            Events =
            [
                Event(1, RequestEventCodes.ApprovalApproved, RequestEventCategory.Approval, EventSensitivity.Standard, "{}"),
                Event(2, RequestEventCodes.ResultsRecorded, RequestEventCategory.Results, EventSensitivity.Clinical, "{\"clearance\":\"Unfit\"}"),
                Event(3, RequestEventCodes.RequestFinalized, RequestEventCategory.Request, EventSensitivity.Clinical, "{\"clearance\":\"Unfit\"}"),
                Event(4, RequestEventCodes.CostEstimated, RequestEventCategory.Cost, EventSensitivity.Financial, "{}"),
            ],
        };

        var items = (await world.Queries(read).SystemNotificationsAsync(RequestId, default))!.Value!;

        Assert.Equal([RequestEventCodes.ApprovalApproved, RequestEventCodes.RequestFinalized], items.Select(i => i.ActionCode));
        Assert.Equal("request.finalized.generic", items[1].DetailKey);
        Assert.Empty(items[1].Params);
    }

    private static MedicalRequestEvent Event(long id, string code, RequestEventCategory category, EventSensitivity sensitivity, string parameters) =>
        new()
        {
            Id = id,
            ClientId = ClientId,
            MedicalRequestId = RequestId,
            OccurredAt = Now,
            ActionCode = code,
            Category = category,
            Sensitivity = sensitivity,
            Parameters = parameters,
            SearchText = string.Empty,
            Hash = [],
            PrevHash = [],
        };

    private static void AssertIdsOnly(string payload)
    {
        Assert.DoesNotContain("180", payload);
        Assert.DoesNotContain("positive", payload, StringComparison.OrdinalIgnoreCase);
        using var document = JsonDocument.Parse(payload);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            Assert.True(
                property.Value.ValueKind == JsonValueKind.Number
                || (property.Value.ValueKind == JsonValueKind.Array && property.Value.EnumerateArray().All(v => v.ValueKind == JsonValueKind.Number)),
                $"{property.Name} isn't an id");
        }
    }

    // ---- Fakes ----

    private sealed class FakeRequests(World world) : IRequestDetailStore
    {
        public Task<RequestDetailData?> FindAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult(requestId == RequestId ? Request(world.Stage) with { ReadOnly = world.ReadOnly } : null);

        public Task<IReadOnlyList<RequestDocumentData>> IncludedAttachmentsAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IncludedDocumentFile?> IncludedAttachmentAsync(int requestId, int attachmentId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ScheduledProcedureView>> ProceduresAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ApproverRole>> ApproverRolesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> UserApproverRolesAsync(int userId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<RequestDetailsExtras> RequestDetailsExtrasAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        private static RequestDetailData Request(MedicalRequestStage stage) => new(
            RequestId, stage, "MR-2026-005000", "IMC-REQ-2026-005000", Me, Me,
            new CrewSummaryData(CrewId, "Santos", "Jhiron", "CR-10456", "Able Seaman", true),
            new NamedReference(1, "PEME"), 5, [new NamedReference(1, "PEME")],
            null, "HR", MedicalRequestKind.MedicalService, null, MedicalRequestPriority.Standard, CoverageType.CompanyCovered, null,
            Now, new DateOnly(2027, 2, 26), null, null, null, null, null, []);
    }

    /// <summary>One shared unit of work: rows added get ids at the next save; nothing is real.</summary>
    private sealed class FakeSession : ICommunicationSession
    {
        private readonly List<object> rows = [];
        private int nextId = 100;

        public bool Committed { get; private set; }

        public int Reads { get; private set; }

        public List<int> UsableAttachments { get; set; } = [];

        public List<int> Approvers { get; set; } = [];

        public Dictionary<int, (string Name, string Detail)> ContactNames { get; } = [];

        public IEnumerable<T> All<T>() => rows.OfType<T>();

        public Task<CommunicationThread?> ThreadAsync(int threadId, CancellationToken cancellationToken) => Find<CommunicationThread>(t => t.Id == threadId);

        public Task<CommunicationThread?> ThreadForAsync(int requestId, ThreadAudience audience, bool canViewClinical, CancellationToken cancellationToken) =>
            Task.FromResult(All<CommunicationThread>().LastOrDefault(t => t.MedicalRequestId == requestId && t.Audience == audience && t.Status == ThreadStatus.Open
                && CommunicationRules.CanSee(t.Sensitivity, canViewClinical)));

        public Task<CommunicationMessage?> MessageAsync(int messageId, CancellationToken cancellationToken) => Find<CommunicationMessage>(m => m.Id == messageId);

        public Task<CommunicationNoteItem?> NoteItemAsync(int itemId, CancellationToken cancellationToken) => Find<CommunicationNoteItem>(i => i.Id == itemId);

        public Task<CommunicationRead?> ReadAsync(int threadId, int userId, CancellationToken cancellationToken) => Find<CommunicationRead>(r => r.ThreadId == threadId && r.UserId == userId);

        public Task<CommunicationThread?> ThreadByKeyAsync(Guid key, CancellationToken cancellationToken) => Find<CommunicationThread>(t => t.IdempotencyKey == key);

        public Task<CommunicationMessage?> MessageByKeyAsync(Guid key, CancellationToken cancellationToken) => Find<CommunicationMessage>(m => m.IdempotencyKey == key);

        public Task<CommunicationNoteItem?> NoteItemByKeyAsync(Guid key, CancellationToken cancellationToken) => Find<CommunicationNoteItem>(i => i.IdempotencyKey == key);

        public Task<IReadOnlyList<MentionCandidate>> MentionCandidatesAsync(int requestId, IReadOnlyCollection<int> userIds, CancellationToken cancellationToken)
        {
            var people = new Dictionary<int, MentionCandidate>
            {
                [Me] = new(Me, true, true, true, CanViewClinical: true),
                [Colleague] = new(Colleague, true, true, true, CanViewClinical: false),
                [NoCommunication] = new(NoCommunication, true, true, CanViewCommunication: false, CanViewClinical: false),
                [ClinicalReader] = new(ClinicalReader, true, true, true, CanViewClinical: true),
            };
            return Task.FromResult<IReadOnlyList<MentionCandidate>>(userIds.Where(people.ContainsKey).Select(id => people[id]).ToList());
        }

        public Task<IReadOnlyList<int>> ApproverUserIdsAsync(int requestId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<int>>(Approvers);

        public Task<IReadOnlyList<int>> ParticipantUserIdsAsync(int threadId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<int>>(All<CommunicationParticipant>().Where(p => p.ThreadId == threadId && p.UserId is not null).Select(p => p.UserId!.Value).ToList());

        public Task<bool> ContactAllowedAsync(int requestId, ExternalContactKind kind, int contactId, CancellationToken cancellationToken) =>
            Task.FromResult((kind, contactId) is (ExternalContactKind.ClinicContact, ClinicContactId) or (ExternalContactKind.CrewMember, CrewId));

        public Task<IReadOnlyList<int>> UsableAttachmentIdsAsync(
            int requestId, int uploadedBy, bool allowClinical, IReadOnlyCollection<int> attachmentIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<int>>(attachmentIds.Where(id => UsableAttachments.Contains(id) && (allowClinical || !ClinicalAttachments.Contains(id))).ToList());

        public List<int> ClinicalAttachments { get; set; } = [];

        public Task<InAppNotification?> NotificationAsync(int notificationId, int userId, CancellationToken cancellationToken) =>
            Find<InAppNotification>(n => n.Id == notificationId && n.UserId == userId);

        /// <summary>The journal rows so far, read as the store reads the journal (the fake journal records no user, so each test reads as one).</summary>
        public FakeJournal? Journal { get; set; }

        public Task<bool> ReadJournalledSinceAsync(int requestId, int threadId, int userId, DateTimeOffset since, CancellationToken cancellationToken) =>
            Task.FromResult(Journal?.Drafts.Any(d => d.ActionCode == RequestEventCodes.ThreadRead && Equals(d.Parameters.GetValueOrDefault(EventParams.ThreadId), threadId)) == true);

        public void Add(object entity) => rows.Add(entity);

        public Task SaveAsync(CancellationToken cancellationToken)
        {
            foreach (var row in rows)
            {
                switch (row)
                {
                    case Domain.Common.AuditableEntity { Id: 0 } entity:
                        entity.Id = ++nextId;
                        entity.CreatedAt = entity.CreatedAt == default ? Now : entity.CreatedAt;
                        entity.CreatedBy ??= CurrentUser;
                        break;
                }
            }

            return Task.CompletedTask;
        }

        public int? CurrentUser { get; set; } = Me;

        public async Task CommitAsync(CancellationToken cancellationToken)
        {
            await SaveAsync(cancellationToken);
            Committed = true;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        private Task<T?> Find<T>(Func<T, bool> match)
            where T : class
        {
            Reads++;
            return Task.FromResult(All<T>().LastOrDefault(match));
        }
    }

    private sealed class FakeStore(FakeSession session) : ICommunicationStore
    {
        public Task<ICommunicationSession> BeginAsync(CancellationToken cancellationToken) => Task.FromResult<ICommunicationSession>(session);
    }

    /// <summary>Remembers thread reads the way the journal would, so "once per visit" can be checked.</summary>
    private sealed class FakeJournal : IRequestJournal
    {
        public List<RequestEventDraft> Drafts { get; } = [];

        public void Append(RequestEventDraft draft) => Drafts.Add(draft);
    }

    private sealed class FakeReadStore(FakeSession session) : ICommunicationReadStore
    {
        public List<MedicalRequestEvent> Events { get; init; } = [];

        public Task<IReadOnlyList<ThreadRow>> ThreadsAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ThreadRow>>(session.All<CommunicationThread>()
                .Where(t => t.MedicalRequestId == requestId)
                .Select(t => new ThreadRow(t, session.All<CommunicationMessage>().Where(m => m.ThreadId == t.Id).Select(m => m.PostedAt).DefaultIfEmpty(t.CreatedAt).Max()))
                .ToList());

        public Task<IReadOnlyList<ParticipantRow>> ParticipantsAsync(IReadOnlyCollection<int> threadIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ParticipantRow>>(session.All<CommunicationParticipant>()
                .Where(p => threadIds.Contains(p.ThreadId))
                .Select(p => new ParticipantRow(p.ThreadId, p.Kind, p.UserId, p.ContactId, $"Person {p.UserId ?? p.ContactId}", null))
                .ToList());

        public Task<IReadOnlyList<UnreadRow>> UnreadRowsAsync(IReadOnlyCollection<int> threadIds, int userId, CancellationToken cancellationToken)
        {
            var reads = session.All<CommunicationRead>().Where(r => r.UserId == userId).ToDictionary(r => r.ThreadId, r => r.LastReadMessageId);
            return Task.FromResult<IReadOnlyList<UnreadRow>>(session.All<CommunicationMessage>()
                .Where(m => threadIds.Contains(m.ThreadId) && m.Id > reads.GetValueOrDefault(m.ThreadId))
                .Select(m => new UnreadRow(m.ThreadId, m.Id, m.ActorUserId, m.IsRetracted))
                .ToList());
        }

        public Task<(IReadOnlyList<MessageRow> Rows, bool HasOlder)> MessagesAsync(int threadId, int? before, int? after, int pageSize, CancellationToken cancellationToken)
        {
            var rows = session.All<CommunicationMessage>()
                .Where(m => m.ThreadId == threadId)
                .Select(m => new MessageRow(
                    m,
                    m.OnBehalfOfId is { } id && session.ContactNames.TryGetValue(id, out var contact) ? contact.Name : null,
                    m.OnBehalfOfId is { } id2 && session.ContactNames.TryGetValue(id2, out var contact2) ? contact2.Detail : null,
                    [],
                    m.OutboxMessageId is null ? null : false))
                .ToList();
            return Task.FromResult<(IReadOnlyList<MessageRow>, bool)>((rows, false));
        }

        public Task<IReadOnlyList<(CommunicationNoteItem Item, int? SourceThreadId)>> NoteItemsAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<(CommunicationNoteItem, int?)>>(session.All<CommunicationNoteItem>()
                .Select(i => (i, i.SourceMessageId is { } id ? session.All<CommunicationMessage>().FirstOrDefault(m => m.Id == id)?.ThreadId : null))
                .ToList());

        public Task<IReadOnlyList<NotificationRow>> NotificationsAsync(int requestId, int userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<NotificationRow>>(session.All<InAppNotification>().Where(n => n.UserId == userId).Select(n => new NotificationRow(n, Me)).ToList());

        public Task<IReadOnlyList<MedicalRequestEvent>> SystemEventsAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<MedicalRequestEvent>>(Events);

        public Task<IReadOnlyList<int>> ActiveUserIdsAsync(string? search, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<int>>(new[] { Me, Colleague, NoCommunication, ClinicalReader }.Take(limit).ToList());

        public Task<IReadOnlyList<PersonView>> ContactsAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PersonView>>([new PersonView("ClinicContact", "Maria Santos", "Clinic Coordinator", null, 31)]);
    }

    private sealed class FakeAudit : IRequestAuditStore
    {
        public Task<(IReadOnlyList<MedicalRequestEvent> Rows, int Total)> ListAsync(int requestId, AuditListQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<MedicalRequestVersion>> VersionsAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<AccessLogRow>> ActorRowsAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<DateTimeOffset?> JournalStartedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<EventLookups> LookupsAsync(IReadOnlyCollection<MedicalRequestEvent> rows, CancellationToken cancellationToken) => Task.FromResult(EventLookups.Empty);

        public Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, string>>(userIds.ToDictionary(id => id, id => $"User {id}"));

        public Task<IReadOnlyDictionary<string, string?>> VersionRolesAsync(int requestId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyDictionary<int, IReadOnlyList<string>>> UserRolesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, IReadOnlyList<string>>>(userIds.ToDictionary(id => id, _ => (IReadOnlyList<string>)["Coordinator"]));

        public Task<IReadOnlyDictionary<(ExternalContactKind Kind, int Id), string>> ContactNamesAsync(
            IReadOnlyCollection<(ExternalContactKind Kind, int Id)> contacts, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> ViewLoggedSinceAsync(int requestId, int userId, string actionCode, DateTimeOffset since, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeClient : ICurrentClient
    {
        public int? ClientId => CommunicationServiceTests.ClientId;
    }

    private sealed class FakeUser(int userId) : ICurrentUser
    {
        public int? UserId => userId;
    }

    private sealed class FakePermissions(string[] granted) : ICurrentPermissions
    {
        public bool Has(string permission) => granted.Contains(permission);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
