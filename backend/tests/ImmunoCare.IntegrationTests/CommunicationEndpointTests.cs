using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using static ImmunoCare.IntegrationTests.CommunicationWorld;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// The Notes &amp; Communication endpoints, Module 8 (medical-request-detail.md, section 19): the real controller,
/// services and permission claims over <see cref="CommunicationWorld"/>. Threads, posting, recording, editing,
/// retracting and reading; mentions; Clinical threads absent from the JSON; the three outgoing updates queued; note items;
/// unsafe text returned as a safe tree; limits; the closed-request rules; stale versions; another client's ids; message
/// files; and every action on the Audit Trail without its text.
/// </summary>
public sealed class CommunicationEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Secret = "Crew BP is 180/110";

    private static readonly string[] Writer =
    [
        Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewCommunication,
        Permissions.MedicalRequestsPostMessage, Permissions.MedicalRequestsRecordExternalMessage, Permissions.MedicalRequestsManageNoteItems,
        Permissions.MedicalRequestsSendExternalUpdate,
    ];

    private sealed record Host(WebApplicationFactory<Program> App, CommunicationWorld World, TestClock Clock) : IAsyncDisposable
    {
        public RecordingAccessLog Log => App.Services.GetRequiredService<RecordingAccessLog>();

        public ValueTask DisposeAsync() => App.DisposeAsync();
    }

    private Host Start()
    {
        var world = new CommunicationWorld();
        var clock = new TestClock();
        var app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(world);
            services.AddSingleton<TimeProvider>(clock);
            services.AddScoped<IRequestDetailStore, WorldRequests>();
            services.AddScoped<ICommunicationStore, WorldCommunicationStore>();
            services.AddScoped<ICommunicationReadStore, WorldCommunicationReadStore>();
            services.AddScoped<IRequestJournal, WorldJournal>();
            services.AddScoped<IRequestAuditStore, WorldAudit>();
            services.AddScoped<ICommunicationFileStore, WorldFiles>();
            services.AddScoped<IWorkingCalendars, ManilaCalendar>();
        }));
        return new Host(app, world, clock);
    }

    private static HttpClient As(Host host, int userId, params string[] permissions) =>
        host.App.CreateClient().SignedInAs(userId, userId == OtherClientUser ? OtherClient : Client, permissions);

    private static HttpClient Requester(Host host, params string[] extra) => As(host, CommunicationWorld.Requester, [.. Writer, .. extra]);

    private static HttpClient Reader(Host host, int userId, params string[] extra) =>
        As(host, userId, [Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewCommunication, .. extra]);

    private static async Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, object? body = null, bool key = true)
    {
        using var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        if (key)
        {
            request.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        }

        return await client.SendAsync(request);
    }

    private static async Task<JsonElement> Ok(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private static async Task<JsonElement> Problem(HttpResponseMessage response, HttpStatusCode status)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == status, $"expected {(int)status}, got {(int)response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private static async Task<JsonElement> Get(HttpClient client, string url) => await Ok(await client.GetAsync(url));

    private static async Task<(int ThreadId, int MessageId)> NewThread(
        HttpClient client, int requestId = OpenRequest, string audience = "InternalTeam", string sensitivity = "Standard", int[]? users = null, object[]? contacts = null,
        string body = "First message")
    {
        var created = await Ok(await Send(client, HttpMethod.Post, $"/api/medical-requests/{requestId}/threads",
            new { subject = "Schedule", audience, sensitivity, userIds = users ?? [Colleague], contacts, body }));
        return (created.GetProperty("threadId").GetInt32(), created.GetProperty("messageId").GetInt32());
    }

    private static async Task<int> Post(HttpClient client, int threadId, string body, object? recorded = null, int[]? attachmentIds = null) =>
        (await Ok(await Send(client, HttpMethod.Post, $"/api/threads/{threadId}/messages", new { body, attachmentIds, recorded })))
        .GetProperty("messageId").GetInt32();

    private static JsonElement Message(JsonElement page, int id) =>
        page.GetProperty("items").EnumerateArray().Single(m => m.GetProperty("id").GetInt32() == id);

    /// <summary>Every span of a message body, nested ones included.</summary>
    private static IEnumerable<JsonElement> Spans(JsonElement body)
    {
        static IEnumerable<JsonElement> Walk(JsonElement spans)
        {
            foreach (var span in spans.EnumerateArray())
            {
                yield return span;
                if (span.TryGetProperty("children", out var children))
                {
                    foreach (var child in Walk(children))
                    {
                        yield return child;
                    }
                }
            }
        }

        foreach (var block in body.GetProperty("blocks").EnumerateArray())
        {
            if (block.TryGetProperty("spans", out var spans))
            {
                foreach (var span in Walk(spans))
                {
                    yield return span;
                }
            }

            if (block.TryGetProperty("items", out var items))
            {
                foreach (var item in items.EnumerateArray())
                {
                    foreach (var span in Walk(item))
                    {
                        yield return span;
                    }
                }
            }
        }
    }

    private static string Text(JsonElement body) =>
        string.Concat(Spans(body).Where(s => s.TryGetProperty("text", out _)).Select(s => s.GetProperty("text").GetString()));

    // ---- Contacts ----

    [Fact]
    public async Task TheContacts_ListTheClinicsPeopleAndTheCrewMember_WithTheirIds_ToWritersOnly()
    {
        await using var host = Start();

        var contacts = await Get(Requester(host), $"/api/medical-requests/{OpenRequest}/contacts");
        Assert.Equal(
            [("ClinicContact", "Maria Santos", CommunicationWorld.ClinicContactId), ("CrewMember", "Jhiron Santos", CommunicationWorld.CrewId)],
            contacts.EnumerateArray().Select(c => (c.GetProperty("kind").GetString(), c.GetProperty("name").GetString(), c.GetProperty("contactId").GetInt32())));

        // A recorder without PostMessage may list them too; a reader is refused (403), and another client's request is not found.
        var recorder = Reader(host, Colleague, Permissions.MedicalRequestsRecordExternalMessage);
        Assert.Equal(2, (await Get(recorder, $"/api/medical-requests/{OpenRequest}/contacts")).GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, (await Reader(host, Colleague).GetAsync($"/api/medical-requests/{OpenRequest}/contacts")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Requester(host).GetAsync($"/api/medical-requests/{CommunicationWorld.OtherClientRequest}/contacts")).StatusCode);

        // A recorded message's author carries the contact's id, so a reply can be recorded from the same person.
        var (threadId, _) = await NewThread(Requester(host), audience: "Clinic", contacts: [new { kind = "ClinicContact", id = CommunicationWorld.ClinicContactId }]);
        var thread = Assert.Single((await Get(Requester(host), $"/api/medical-requests/{OpenRequest}/threads")).GetProperty("items").EnumerateArray(),
            t => t.GetProperty("id").GetInt32() == threadId);
        Assert.Contains(thread.GetProperty("participants").EnumerateArray(),
            p => p.GetProperty("kind").GetString() == "ClinicContact" && p.GetProperty("contactId").GetInt32() == CommunicationWorld.ClinicContactId);
    }

    // ---- A conversation ----

    [Fact]
    public async Task AThread_IsStarted_Posted_Edited_Retracted_AndRead()
    {
        await using var host = Start();
        var me = Requester(host);
        var colleague = Reader(host, Colleague, Permissions.MedicalRequestsPostMessage);

        var (threadId, first) = await NewThread(me, body: "Schedule is **confirmed**");
        var second = await Post(colleague, threadId, "Thanks, *noted*");

        // The colleague's message is unread for the writer, in the thread and its audience.
        var threads = await Get(me, $"/api/medical-requests/{OpenRequest}/threads");
        var thread = threads.GetProperty("items").EnumerateArray().Single();
        Assert.Equal((threadId, "Schedule", "InternalTeam", "Standard", "Open", 1),
            (thread.GetProperty("id").GetInt32(), thread.GetProperty("subject").GetString(), thread.GetProperty("audience").GetString(),
             thread.GetProperty("sensitivity").GetString(), thread.GetProperty("status").GetString(), thread.GetProperty("unread").GetInt32()));
        Assert.Equal((1, 1, 0), (threads.GetProperty("unread").GetProperty("all").GetInt32(), threads.GetProperty("unread").GetProperty("internalTeam").GetInt32(),
            threads.GetProperty("unread").GetProperty("clinic").GetInt32()));
        Assert.Equal(["Ana Reyes", "Carla Diaz"], thread.GetProperty("participants").EnumerateArray().Select(p => p.GetProperty("name").GetString()));
        Assert.Contains("hepatitis", threads.GetProperty("clinicalKeywords").EnumerateArray().Select(k => k.GetString()));

        var page = await Get(me, $"/api/threads/{threadId}/messages");
        Assert.Equal([first, second], page.GetProperty("items").EnumerateArray().Select(m => m.GetProperty("id").GetInt32()));
        var mine = Message(page, first);
        Assert.Equal(("User", "Ana Reyes", "Portal", true, true), (mine.GetProperty("author").GetProperty("kind").GetString(),
            mine.GetProperty("author").GetProperty("name").GetString(), mine.GetProperty("source").GetString(), mine.GetProperty("mine").GetBoolean(),
            mine.GetProperty("editable").GetBoolean()));
        Assert.Contains(Spans(mine.GetProperty("body")), s => s.GetProperty("type").GetString() == "bold");
        Assert.False(Message(page, second).GetProperty("editable").GetBoolean());

        // Edit (the version from the read), then retract.
        var edited = await Ok(await Send(me, HttpMethod.Patch, $"/api/messages/{first}", new { body = "Schedule is confirmed for Monday", version = mine.GetProperty("version").GetUInt32() }, key: false));
        page = await Get(me, $"/api/threads/{threadId}/messages");
        Assert.Equal("Schedule is confirmed for Monday", Text(Message(page, first).GetProperty("body")));
        Assert.NotEqual(JsonValueKind.Null, Message(page, first).GetProperty("editedAt").ValueKind);

        await Ok(await Send(me, HttpMethod.Post, $"/api/messages/{first}/retract", new { version = edited.GetProperty("version").GetUInt32() }, key: false));
        page = await Get(me, $"/api/threads/{threadId}/messages");
        var retracted = Message(page, first);
        Assert.True(retracted.GetProperty("retracted").GetBoolean());
        Assert.Equal(JsonValueKind.Null, retracted.GetProperty("body").ValueKind);
        Assert.Equal(JsonValueKind.Null, retracted.GetProperty("attachments").ValueKind);
        Assert.DoesNotContain("Monday", page.GetRawText(), StringComparison.Ordinal);

        // Read up to the latest: nothing unread, one journal row however often it is read.
        await Ok(await Send(me, HttpMethod.Post, $"/api/threads/{threadId}/read", new { lastMessageId = second }, key: false));
        await Ok(await Send(me, HttpMethod.Post, $"/api/threads/{threadId}/read", new { lastMessageId = second }, key: false));
        Assert.Equal(0, (await Get(me, $"/api/medical-requests/{OpenRequest}/threads")).GetProperty("unread").GetProperty("all").GetInt32());
        Assert.Single(host.World.Events, e => e.ActionCode == RequestEventCodes.ThreadRead);
    }

    [Fact]
    public async Task ARetriedPost_WithTheSameKey_IsAnsweredAgain_AndStoredOnce()
    {
        await using var host = Start();
        var me = Requester(host);
        var (threadId, _) = await NewThread(me);
        var key = Guid.NewGuid().ToString();

        async Task<HttpResponseMessage> Once()
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/threads/{threadId}/messages") { Content = JsonContent.Create(new { body = "Once" }) };
            request.Headers.Add("Idempotency-Key", key);
            return await me.SendAsync(request);
        }

        var first = await Ok(await Once());
        var again = await Once();
        Assert.Equal(first.GetProperty("messageId").GetInt32(), (await Ok(again)).GetProperty("messageId").GetInt32());
        Assert.Equal("true", again.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal(2, host.World.All<CommunicationMessage>(Client).Count(m => m.ThreadId == threadId));

        var noKey = await Problem(await Send(me, HttpMethod.Post, $"/api/threads/{threadId}/messages", new { body = "No key" }, key: false), HttpStatusCode.BadRequest);
        Assert.True(noKey.GetProperty("errors").TryGetProperty("idempotencyKey", out _));
    }

    [Fact]
    public async Task AMessageFromTheClinic_IsRecorded_WithItsContactSourceAndRecorder()
    {
        await using var host = Start();
        var me = Requester(host);
        var (threadId, _) = await NewThread(me, audience: "Clinic", users: [], contacts: [new { kind = "ClinicContact", id = ClinicContactId }]);

        var recorded = new { contactKind = "ClinicContact", contactId = ClinicContactId, source = "Phone", receivedAt = host.Clock.Now.AddMinutes(-10) };
        var id = await Post(me, threadId, "The clinic called: slot moved to 10:00", recorded);

        var message = Message(await Get(me, $"/api/threads/{threadId}/messages"), id);
        Assert.Equal(("ClinicContact", "Maria Santos", "Clinic Coordinator"),
            (message.GetProperty("author").GetProperty("kind").GetString(), message.GetProperty("author").GetProperty("name").GetString(),
             message.GetProperty("author").GetProperty("detail").GetString()));
        Assert.Equal(("Ana Reyes", "Phone"), (message.GetProperty("recordedBy").GetProperty("name").GetString(), message.GetProperty("source").GetString()));
        Assert.Equal(host.Clock.Now.AddMinutes(-10), message.GetProperty("receivedAt").GetDateTimeOffset());

        // Recording needs its own permission; another clinic's contact is refused.
        var poster = As(host, CommunicationWorld.Requester, [.. Writer.Where(p => p != Permissions.MedicalRequestsRecordExternalMessage)]);
        await Problem(await Send(poster, HttpMethod.Post, $"/api/threads/{threadId}/messages", new { body = "x", recorded }), HttpStatusCode.Forbidden);
        Assert.Contains(host.Log.Entries, e => e.Event == AccessEvents.AccessDenied && e.Detail == "POST api/threads/{threadId:int}/messages: needs medical-requests.record-external-message");
        var other = await Problem(await Send(me, HttpMethod.Post, $"/api/threads/{threadId}/messages",
            new { body = "x", recorded = new { contactKind = "ClinicContact", contactId = OtherClinicContactId, source = "Email", receivedAt = host.Clock.Now } }), HttpStatusCode.BadRequest);
        Assert.True(other.GetProperty("errors").TryGetProperty(CommunicationFields.Contact, out _));
    }

    // ---- Mentions ----

    [Fact]
    public async Task AMention_NotifiesOnlyUsersWhoMayReadTheThread()
    {
        await using var host = Start();
        var me = Requester(host);
        var body = $"Please check @[Carla](user:{Colleague}), @[Dan](user:{NoCommunication}), @[Eve](user:{Inactive}) and @[Zed](user:{OtherClientUser})";
        var (threadId, messageId) = await NewThread(me, users: [], body: body);

        var notifications = host.World.All<InAppNotification>(Client).ToList();
        var notified = Assert.Single(notifications);
        Assert.Equal((Colleague, NotificationKind.Mention, threadId, messageId), (notified.UserId, notified.Kind, notified.ThreadId, notified.MessageId));
        Assert.Empty(host.World.All<InAppNotification>(OtherClient));

        // Only the eligible mention is a mention span; the others stay text.
        var spans = Spans(Message(await Get(me, $"/api/threads/{threadId}/messages"), messageId).GetProperty("body")).ToList();
        Assert.Equal([Colleague], spans.Where(s => s.GetProperty("type").GetString() == "mention").Select(s => s.GetProperty("userId").GetInt32()));

        // Carla reads it in her notifications and marks it read; Dan, without ViewCommunication, has no such list.
        var carla = Reader(host, Colleague);
        var list = await Get(carla, $"/api/me/notifications?requestId={OpenRequest}");
        var item = Assert.Single(list.EnumerateArray());
        Assert.Equal(("Mention", "Schedule", "Ana Reyes", false), (item.GetProperty("kind").GetString(), item.GetProperty("threadSubject").GetString(),
            item.GetProperty("by").GetProperty("name").GetString(), item.GetProperty("read").GetBoolean()));
        await Ok(await Send(carla, HttpMethod.Post, $"/api/me/notifications/{item.GetProperty("id").GetInt32()}/read", key: false));
        Assert.True((await Get(carla, $"/api/me/notifications?requestId={OpenRequest}"))[0].GetProperty("read").GetBoolean());
        await Problem(await Send(me, HttpMethod.Post, $"/api/me/notifications/{item.GetProperty("id").GetInt32()}/read", key: false), HttpStatusCode.NotFound);
        await Problem(await As(host, NoCommunication, Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove)
            .GetAsync($"/api/me/notifications?requestId={OpenRequest}"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task TheMentionPicker_ListsEligibleUsersOnly_NamesAndRoles()
    {
        await using var host = Start();
        var me = Requester(host, Permissions.MedicalRequestsViewClinicalDocuments);

        var standard = await Get(me, $"/api/medical-requests/{OpenRequest}/mentionable-users");
        Assert.Equal(["Ben Cruz", "Carla Diaz", "Dr. Lim"], standard.EnumerateArray().Select(p => p.GetProperty("name").GetString()));
        Assert.Equal("Coordinator", standard[1].GetProperty("detail").GetString());
        Assert.Equal(["Carla Diaz"], (await Get(me, $"/api/medical-requests/{OpenRequest}/mentionable-users?q=carl")).EnumerateArray().Select(p => p.GetProperty("name").GetString()));

        var (clinical, _) = await NewThread(me, sensitivity: "Clinical", users: [Doctor]);
        Assert.Equal(["Dr. Lim"], (await Get(me, $"/api/medical-requests/{OpenRequest}/mentionable-users?threadId={clinical}")).EnumerateArray().Select(p => p.GetProperty("name").GetString()));
        Assert.Equal(["Dr. Lim"], (await Get(me, $"/api/medical-requests/{OpenRequest}/mentionable-users?sensitivity=Clinical")).EnumerateArray().Select(p => p.GetProperty("name").GetString()));

        // It needs PostMessage.
        await Problem(await Reader(host, Colleague).GetAsync($"/api/medical-requests/{OpenRequest}/mentionable-users"), HttpStatusCode.Forbidden);
    }

    // ---- Clinical threads ----

    [Fact]
    public async Task AClinicalThread_IsAbsentFromTheJson_WithoutClinicalAccess()
    {
        await using var host = Start();
        var doctor = As(host, Doctor, [.. Writer, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewClinicalDocuments]);
        var (clinical, message) = await NewThread(doctor, sensitivity: "Clinical", users: [], body: $"Hepatitis panel pending @[Carla](user:{Colleague})");
        var item = await Ok(await Send(doctor, HttpMethod.Post, $"/api/medical-requests/{OpenRequest}/note-items", new { kind = "KeyNote", text = "Repeat the panel", sourceMessageId = message }));
        Assert.Empty(host.World.All<InAppNotification>(Client)); // Carla can't read a Clinical thread: not mentioned.

        var carla = Reader(host, Colleague, Permissions.MedicalRequestsPostMessage, Permissions.MedicalRequestsManageNoteItems);
        var threads = await carla.GetAsync($"/api/medical-requests/{OpenRequest}/threads");
        var text = await threads.Content.ReadAsStringAsync();
        Assert.Equal(HttpStatusCode.OK, threads.StatusCode);
        Assert.Empty(JsonDocument.Parse(text).RootElement.GetProperty("items").EnumerateArray());
        Assert.DoesNotContain("Schedule", text, StringComparison.Ordinal);
        Assert.DoesNotContain($"\"id\":{clinical}", text, StringComparison.Ordinal);
        Assert.Equal(0, JsonDocument.Parse(text).RootElement.GetProperty("unread").GetProperty("all").GetInt32());

        await Problem(await carla.GetAsync($"/api/threads/{clinical}/messages"), HttpStatusCode.NotFound);
        await Problem(await Send(carla, HttpMethod.Post, $"/api/threads/{clinical}/messages", new { body = "x" }), HttpStatusCode.NotFound);
        await Problem(await Send(carla, HttpMethod.Post, $"/api/threads/{clinical}/read", new { lastMessageId = message }, key: false), HttpStatusCode.NotFound);
        var notes = await Get(carla, $"/api/medical-requests/{OpenRequest}/note-items");
        Assert.Empty(notes.GetProperty("items").EnumerateArray());
        Assert.Equal(0, notes.GetProperty("counts").GetProperty("keyNote").GetInt32());
        await Problem(await Send(carla, HttpMethod.Patch, $"/api/note-items/{item.GetProperty("noteItemId").GetInt32()}",
            new { version = item.GetProperty("version").GetUInt32(), text = "x" }, key: false), HttpStatusCode.NotFound);

        // The doctor sees it all.
        Assert.Single((await Get(doctor, $"/api/medical-requests/{OpenRequest}/threads")).GetProperty("items").EnumerateArray());
        Assert.Single((await Get(doctor, $"/api/medical-requests/{OpenRequest}/note-items")).GetProperty("items").EnumerateArray());
    }

    [Fact]
    public async Task AThreadsSensitivity_CanBeRaised_NeverLowered()
    {
        await using var host = Start();
        var me = Requester(host, Permissions.MedicalRequestsViewClinicalDocuments);
        var (threadId, _) = await NewThread(me);
        var version = (await Get(me, $"/api/medical-requests/{OpenRequest}/threads")).GetProperty("items")[0].GetProperty("version").GetUInt32();

        var raised = await Ok(await Send(me, HttpMethod.Patch, $"/api/threads/{threadId}", new { version, sensitivity = "Clinical" }, key: false));
        var lowered = await Problem(await Send(me, HttpMethod.Patch, $"/api/threads/{threadId}",
            new { version = raised.GetProperty("version").GetUInt32(), sensitivity = "Standard" }, key: false), HttpStatusCode.Conflict);
        Assert.Equal(CommunicationCodes.SensitivityLowered, lowered.GetProperty("code").GetString());

        // Someone who isn't its creator (nor Administrator) can't change it.
        var notYours = await Problem(await Send(As(host, Doctor, [.. Writer, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewClinicalDocuments]),
            HttpMethod.Patch, $"/api/threads/{threadId}", new { version = raised.GetProperty("version").GetUInt32(), subject = "Mine now" }, key: false), HttpStatusCode.Forbidden);
        Assert.Equal(CommunicationCodes.NotYours, notYours.GetProperty("code").GetString());
    }

    // ---- Outgoing updates ----

    [Fact]
    public async Task EachOutgoingUpdate_QueuesAnIdsOnlyOutboxEvent_AndShowsItsDelivery()
    {
        await using var host = Start();
        var me = Requester(host);
        var (team, _) = await NewThread(me, users: [Colleague, Doctor]);

        var crew = await Ok(await Send(me, HttpMethod.Post, $"/api/medical-requests/{OpenRequest}/updates/crew", new { body = Secret }));
        var approver = await Ok(await Send(me, HttpMethod.Post, $"/api/medical-requests/{OpenRequest}/notify-approver", new { body = Secret }));
        var broadcast = await Ok(await Send(me, HttpMethod.Post, $"/api/medical-requests/{OpenRequest}/broadcast", new { body = Secret }));
        Assert.Equal(team, broadcast.GetProperty("threadId").GetInt32());

        Assert.Equal([CrewUpdateRequestedEvent.Type, ApproverNotifiedEvent.Type, TeamBroadcastEvent.Type], host.World.Outbox.Select(o => o.Type));
        Assert.All(host.World.Outbox, o =>
        {
            Assert.DoesNotContain("180", o.Payload, StringComparison.Ordinal);
            Assert.Equal(1, o.PayloadVersion);
        });
        var crewPayload = JsonDocument.Parse(host.World.Outbox[0].Payload).RootElement;
        Assert.Equal((OpenRequest, CrewId, crew.GetProperty("messageId").GetInt32()),
            (crewPayload.GetProperty("requestId").GetInt32(), crewPayload.GetProperty("crewMemberId").GetInt32(), crewPayload.GetProperty("messageId").GetInt32()));
        Assert.Equal([Approver, Colleague, Doctor], JsonDocument.Parse(host.World.Outbox[1].Payload).RootElement.GetProperty("userIds").EnumerateArray().Select(u => u.GetInt32()));

        // The crew can't be reached yet; the others were notified with the message.
        foreach (var (sent, delivery) in new[] { (crew, "Queued"), (approver, "Notified"), (broadcast, "Notified") })
        {
            var message = Message(await Get(me, $"/api/threads/{sent.GetProperty("threadId").GetInt32()}/messages"), sent.GetProperty("messageId").GetInt32());
            Assert.Equal(delivery, message.GetProperty("delivery").GetString());
        }

        // Approvers and the team's participants are told in the app; the crew is not a user.
        Assert.Equal(
            [(Approver, NotificationKind.ApproverNotified), (Colleague, NotificationKind.ApproverNotified), (Doctor, NotificationKind.ApproverNotified),
             (Colleague, NotificationKind.Broadcast), (Doctor, NotificationKind.Broadcast)],
            host.World.All<InAppNotification>(Client).Select(n => (n.UserId, n.Kind)));

        // Without SendExternalUpdate: refused.
        var poster = As(host, CommunicationWorld.Requester, [.. Writer.Where(p => p != Permissions.MedicalRequestsSendExternalUpdate)]);
        await Problem(await Send(poster, HttpMethod.Post, $"/api/medical-requests/{OpenRequest}/broadcast", new { body = "x" }), HttpStatusCode.Forbidden);
    }

    // ---- Note items ----

    [Fact]
    public async Task NoteItems_AreAdded_ActionsFromAMessage_Completed_AndCounted()
    {
        await using var host = Start();
        var me = Requester(host);
        var (_, messageId) = await NewThread(me);

        await Ok(await Send(me, HttpMethod.Post, $"/api/medical-requests/{OpenRequest}/note-items", new { kind = "KeyNote", text = "Crew prefers mornings" }));
        await Ok(await Send(me, HttpMethod.Post, $"/api/medical-requests/{OpenRequest}/note-items", new { kind = "Decision", text = "Use HealthFirst" }));
        var action = await Ok(await Send(me, HttpMethod.Post, $"/api/medical-requests/{OpenRequest}/note-items",
            new { kind = "Action", text = "Call the clinic", sourceMessageId = messageId, assigneeUserId = Colleague, dueDate = "2026-12-30" }));
        var itemId = action.GetProperty("noteItemId").GetInt32();

        var done = await Ok(await Send(me, HttpMethod.Patch, $"/api/note-items/{itemId}",
            new { version = action.GetProperty("version").GetUInt32(), text = "Call the clinic", assigneeUserId = Colleague, dueDate = "2026-12-30", done = true }, key: false));
        Assert.NotEqual(action.GetProperty("version").GetUInt32(), done.GetProperty("version").GetUInt32());

        var notes = await Get(me, $"/api/medical-requests/{OpenRequest}/note-items");
        Assert.Equal((1, 1, 1), (notes.GetProperty("counts").GetProperty("keyNote").GetInt32(), notes.GetProperty("counts").GetProperty("action").GetInt32(),
            notes.GetProperty("counts").GetProperty("decision").GetInt32()));
        var item = notes.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("id").GetInt32() == itemId);
        Assert.Equal((true, "Carla Diaz", messageId, "2026-12-30"), (item.GetProperty("done").GetBoolean(), item.GetProperty("assignee").GetProperty("name").GetString(),
            item.GetProperty("sourceMessageId").GetInt32(), item.GetProperty("dueDate").GetString()));
        Assert.Equal(["Action"], (await Get(me, $"/api/medical-requests/{OpenRequest}/note-items?kind=Action")).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("kind").GetString()));

        // The old version is stale; ManageNoteItems is needed.
        var stale = await Problem(await Send(me, HttpMethod.Patch, $"/api/note-items/{itemId}",
            new { version = action.GetProperty("version").GetUInt32(), text = "Changed" }, key: false), HttpStatusCode.Conflict);
        Assert.Equal(CommunicationCodes.Stale, stale.GetProperty("code").GetString());
        await Problem(await Send(Reader(host, Colleague), HttpMethod.Post, $"/api/medical-requests/{OpenRequest}/note-items", new { kind = "KeyNote", text = "x" }), HttpStatusCode.Forbidden);
    }

    // ---- Safety and limits ----

    [Fact]
    public async Task UnsafeText_IsStoredAsWritten_AndReturnedAsASafeTree()
    {
        await using var host = Start();
        var me = Requester(host);
        const string attack = "<script>alert(1)</script> <img src=x onerror=alert(2)> [click](javascript:alert(3)) [ok](https://example.com) **<b>bold</b>**";
        var (threadId, messageId) = await NewThread(me, body: attack);

        Assert.Equal(attack, host.World.All<CommunicationMessage>(Client).Single(m => m.Id == messageId).Body);
        var body = Message(await Get(me, $"/api/threads/{threadId}/messages"), messageId).GetProperty("body");
        var spans = Spans(body).ToList();

        // Text spans carry the characters as text; the only link is the https one; nothing is an HTML string.
        Assert.Contains("<script>alert(1)</script>", Text(body), StringComparison.Ordinal);
        Assert.Contains("onerror=alert(2)", Text(body), StringComparison.Ordinal);
        Assert.Equal(["https://example.com"], spans.Where(s => s.GetProperty("type").GetString() == "link").Select(s => s.GetProperty("href").GetString()));
        Assert.DoesNotContain("javascript:", string.Concat(spans.Where(s => s.TryGetProperty("href", out _)).Select(s => s.GetProperty("href").GetString())), StringComparison.OrdinalIgnoreCase);
        Assert.All(spans, s => Assert.Contains(s.GetProperty("type").GetString(), new[] { "text", "bold", "italic", "link", "mention", "break" }));
        Assert.DoesNotContain("html", body.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task TheLimits_AreEnforced()
    {
        await using var host = Start();
        var me = Requester(host);
        var (threadId, _) = await NewThread(me);

        await Post(me, threadId, new string('a', 4000));
        var tooLong = await Problem(await Send(me, HttpMethod.Post, $"/api/threads/{threadId}/messages", new { body = new string('a', 4001) }), HttpStatusCode.BadRequest);
        Assert.True(tooLong.GetProperty("errors").TryGetProperty("body", out _));
        await Problem(await Send(me, HttpMethod.Post, $"/api/threads/{threadId}/messages", new { body = "   " }), HttpStatusCode.BadRequest);

        var six = await Problem(await Send(me, HttpMethod.Post, $"/api/threads/{threadId}/messages", new { body = "x", attachmentIds = new[] { 1, 2, 3, 4, 5, 6 } }), HttpStatusCode.BadRequest);
        Assert.True(six.GetProperty("errors").TryGetProperty(CommunicationFields.Attachments, out _));

        var note = await Problem(await Send(me, HttpMethod.Post, $"/api/medical-requests/{OpenRequest}/note-items", new { kind = "KeyNote", text = new string('n', 1001) }), HttpStatusCode.BadRequest);
        Assert.True(note.GetProperty("errors").TryGetProperty("text", out _));
        await Ok(await Send(me, HttpMethod.Post, $"/api/medical-requests/{OpenRequest}/note-items", new { kind = "KeyNote", text = new string('n', 1000) }));
    }

    // ---- Message files ----

    private static byte[] Pdf(string marker) =>
        Encoding.ASCII.GetBytes($"%PDF-1.7\n1 0 obj << /Type /Catalog /Marker ({marker}) >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    private static MultipartFormDataContent Form(byte[] file, int documentTypeId)
    {
        var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(file);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(part, "file", "Crew Santos lab.pdf");
        form.Add(new StringContent(documentTypeId.ToString(System.Globalization.CultureInfo.InvariantCulture)), "documentTypeId");
        return form;
    }

    [Fact]
    public async Task AMessageFile_IsUploaded_Attached_ReadThroughItsMessage_AndGoneOnRetraction()
    {
        await using var host = Start();
        var me = Requester(host);
        var (threadId, _) = await NewThread(me);

        var uploaded = await Ok(await me.PostAsync($"/api/medical-requests/{OpenRequest}/message-files", Form(Pdf("one"), StandardType)));
        var fileId = uploaded.GetProperty("id").GetInt32();
        Assert.Equal(("Clinic confirmation", "application/pdf"), (uploaded.GetProperty("documentType").GetString(), uploaded.GetProperty("contentType").GetString()));
        Assert.Equal(DocumentStage.Communication, host.World.Files.Single().Stage);
        Assert.False(host.World.Files.Single().IncludeInRequest);
        var upload = host.Log.Entries.Single(e => e.Event == AccessEvents.DocumentUploaded);
        Assert.Equal($"request {OpenRequest}, attachment {fileId}, stage communication", upload.Detail);

        var messageId = await Post(me, threadId, "Confirmation attached", attachmentIds: [fileId]);
        var message = Message(await Get(me, $"/api/threads/{threadId}/messages"), messageId);
        var attachment = Assert.Single(message.GetProperty("attachments").EnumerateArray());
        Assert.Equal((fileId, "Clinic confirmation"), (attachment.GetProperty("id").GetInt32(), attachment.GetProperty("documentType").GetString()));

        var content = await me.GetAsync($"/api/messages/{messageId}/attachments/{fileId}/content?disposition=attachment");
        Assert.Equal(HttpStatusCode.OK, content.StatusCode);
        Assert.Equal(Pdf("one"), await content.Content.ReadAsByteArrayAsync());
        Assert.Equal("no-store", content.Headers.CacheControl?.ToString() ?? string.Join(",", content.Headers.GetValues("Cache-Control")));
        var read = host.Log.Entries.Single(e => e.Event == AccessEvents.AttachmentDownloaded);
        Assert.Equal($"request {OpenRequest}, message {messageId}, attachment {fileId}", read.Detail);
        Assert.DoesNotContain(host.Log.Entries, e => e.Detail?.Contains("lab", StringComparison.OrdinalIgnoreCase) == true);

        // A file is used once, by its uploader; the same content twice is refused.
        await Problem(await Send(me, HttpMethod.Post, $"/api/threads/{threadId}/messages", new { body = "Again", attachmentIds = new[] { fileId } }), HttpStatusCode.BadRequest);
        await Problem(await me.PostAsync($"/api/medical-requests/{OpenRequest}/message-files", Form(Pdf("one"), StandardType)), HttpStatusCode.BadRequest);
        var colleagues = (await Ok(await me.PostAsync($"/api/medical-requests/{OpenRequest}/message-files", Form(Pdf("two"), StandardType)))).GetProperty("id").GetInt32();
        await Problem(await Send(Reader(host, Colleague, Permissions.MedicalRequestsPostMessage), HttpMethod.Post, $"/api/threads/{threadId}/messages",
            new { body = "Not mine", attachmentIds = new[] { colleagues } }), HttpStatusCode.BadRequest);

        // Retracted: its file is no longer served.
        var version = message.GetProperty("version").GetUInt32();
        await Ok(await Send(me, HttpMethod.Post, $"/api/messages/{messageId}/retract", new { version }, key: false));
        await Problem(await me.GetAsync($"/api/messages/{messageId}/attachments/{fileId}/content"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task ClinicalFiles_NeedClinicalAccess_AndAClinicalThread()
    {
        await using var host = Start();
        var me = Requester(host);

        Assert.Equal(["Clinic confirmation"], (await Get(me, $"/api/medical-requests/{OpenRequest}/message-files/document-types")).EnumerateArray().Select(t => t.GetProperty("name").GetString()));
        await Problem(await me.PostAsync($"/api/medical-requests/{OpenRequest}/message-files", Form(Pdf("lab"), ClinicalType)), HttpStatusCode.BadRequest);

        var doctor = As(host, Doctor, [.. Writer, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewClinicalDocuments]);
        var lab = (await Ok(await doctor.PostAsync($"/api/medical-requests/{OpenRequest}/message-files", Form(Pdf("lab"), ClinicalType)))).GetProperty("id").GetInt32();
        var (standard, _) = await NewThread(doctor, users: []);
        var refused = await Problem(await Send(doctor, HttpMethod.Post, $"/api/threads/{standard}/messages", new { body = "Lab", attachmentIds = new[] { lab } }), HttpStatusCode.BadRequest);
        Assert.Equal(CommunicationService.AttachmentsUnusable, refused.GetProperty("errors").GetProperty(CommunicationFields.Attachments)[0].GetString());

        var (clinical, _) = await NewThread(doctor, sensitivity: "Clinical", users: []);
        var messageId = await Post(doctor, clinical, "Lab attached", attachmentIds: [lab]);
        Assert.Equal(HttpStatusCode.OK, (await doctor.GetAsync($"/api/messages/{messageId}/attachments/{lab}/content")).StatusCode);
        await Problem(await Reader(host, Colleague).GetAsync($"/api/messages/{messageId}/attachments/{lab}/content"), HttpStatusCode.NotFound);
    }

    // ---- Closed requests (B8) ----

    [Fact]
    public async Task OnAClosedRequest_InternalWorkContinues_AndNothingGoesOut()
    {
        await using var host = Start();
        var me = Requester(host);

        // Allowed: an internal thread, a recorded message, a note item, marking read.
        await NewThread(me, requestId: ClosedRequest);
        var recorded = new { contactKind = "ClinicContact", contactId = ClinicContactId, source = "Email", receivedAt = host.Clock.Now.AddHours(-1) };
        var recordedId = await Post(me, ClosedClinicThread, "The clinic sent the invoice", recorded);
        await Ok(await Send(me, HttpMethod.Post, $"/api/medical-requests/{ClosedRequest}/note-items", new { kind = "Action", text = "File the invoice" }));
        await Ok(await Send(me, HttpMethod.Post, $"/api/threads/{ClosedClinicThread}/read", new { lastMessageId = recordedId }, key: false));

        // Refused with request-closed, and logged as every closed-request refusal is.
        var refusals = new[]
        {
            await Send(me, HttpMethod.Post, $"/api/medical-requests/{ClosedRequest}/threads", new { subject = "To the clinic", audience = "Clinic", userIds = Array.Empty<int>(), body = "x" }),
            await Send(me, HttpMethod.Post, $"/api/threads/{ClosedClinicThread}/messages", new { body = "x" }),
            await Send(me, HttpMethod.Post, $"/api/medical-requests/{ClosedRequest}/updates/crew", new { body = "x" }),
            await Send(me, HttpMethod.Post, $"/api/medical-requests/{ClosedRequest}/notify-approver", new { body = "x" }),
            await Send(me, HttpMethod.Post, $"/api/medical-requests/{ClosedRequest}/broadcast", new { body = "x" }),
        };
        foreach (var refusal in refusals)
        {
            Assert.Equal(CommunicationCodes.RequestClosed, (await Problem(refusal, HttpStatusCode.Conflict)).GetProperty("code").GetString());
        }

        Assert.Equal(
            [$"request {ClosedRequest}: thread refused, request-closed", $"request {ClosedRequest}: message refused, request-closed",
             $"request {ClosedRequest}: update to crew refused, request-closed", $"request {ClosedRequest}: approver notification refused, request-closed",
             $"request {ClosedRequest}: broadcast refused, request-closed"],
            host.Log.Entries.Where(e => e.Event == AccessEvents.ClosedChangeRefused).Select(e => e.Detail));
        Assert.Empty(host.World.Outbox);
    }

    // ---- Versions and the edit window ----

    [Fact]
    public async Task AStaleVersion_AndAPassedEditWindow_AreRefused()
    {
        await using var host = Start();
        var me = Requester(host);
        var (threadId, messageId) = await NewThread(me);
        var version = Message(await Get(me, $"/api/threads/{threadId}/messages"), messageId).GetProperty("version").GetUInt32();

        await Ok(await Send(me, HttpMethod.Patch, $"/api/messages/{messageId}", new { body = "Edited once", version }, key: false));
        var stale = await Problem(await Send(me, HttpMethod.Patch, $"/api/messages/{messageId}", new { body = "Edited twice", version }, key: false), HttpStatusCode.Conflict);
        Assert.Equal(CommunicationCodes.Stale, stale.GetProperty("code").GetString());
        Assert.Equal("Edited once", host.World.All<CommunicationMessage>(Client).Single(m => m.Id == messageId).Body);

        var current = Message(await Get(me, $"/api/threads/{threadId}/messages"), messageId).GetProperty("version").GetUInt32();
        host.Clock.Now = host.Clock.Now.AddMinutes(16);
        Assert.False(Message(await Get(me, $"/api/threads/{threadId}/messages"), messageId).GetProperty("editable").GetBoolean());
        var late = await Problem(await Send(me, HttpMethod.Patch, $"/api/messages/{messageId}", new { body = "Too late", version = current }, key: false), HttpStatusCode.Conflict);
        Assert.Equal(CommunicationCodes.EditWindowPassed, late.GetProperty("code").GetString());

        // Someone else's message is not theirs to edit.
        var colleague = Reader(host, Colleague, Permissions.MedicalRequestsPostMessage);
        await Problem(await Send(colleague, HttpMethod.Post, $"/api/messages/{messageId}/retract", new { version = current }, key: false), HttpStatusCode.Forbidden);
    }

    // ---- Access ----

    [Fact]
    public async Task AnotherClient_FindsNothing()
    {
        await using var host = Start();
        var me = Requester(host);
        var (threadId, messageId) = await NewThread(me);
        var note = (await Ok(await Send(me, HttpMethod.Post, $"/api/medical-requests/{OpenRequest}/note-items", new { kind = "KeyNote", text = "x" }))).GetProperty("noteItemId").GetInt32();
        var other = As(host, OtherClientUser, [.. Writer, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewClinicalDocuments]);

        foreach (var url in new[]
                 {
                     $"/api/medical-requests/{OpenRequest}/threads", $"/api/threads/{threadId}/messages", $"/api/medical-requests/{OpenRequest}/note-items",
                     $"/api/me/notifications?requestId={OpenRequest}", $"/api/medical-requests/{OpenRequest}/system-notifications",
                     $"/api/medical-requests/{OpenRequest}/mentionable-users",
                 })
        {
            await Problem(await other.GetAsync(url), HttpStatusCode.NotFound);
        }

        await Problem(await Send(other, HttpMethod.Post, $"/api/threads/{threadId}/messages", new { body = "x" }), HttpStatusCode.NotFound);
        await Problem(await Send(other, HttpMethod.Patch, $"/api/messages/{messageId}", new { body = "x", version = 0 }, key: false), HttpStatusCode.NotFound);
        await Problem(await Send(other, HttpMethod.Patch, $"/api/note-items/{note}", new { text = "x", version = 0 }, key: false), HttpStatusCode.NotFound);
        await Problem(await Send(other, HttpMethod.Post, $"/api/medical-requests/{OpenRequest}/broadcast", new { body = "x" }), HttpStatusCode.NotFound);

        // And the other way round: client 1 can't reach client 2's request.
        await Problem(await me.GetAsync($"/api/medical-requests/{OtherClientRequest}/threads"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task WithoutViewCommunication_EveryEndpointIsNotFound_AndTheRefusalIsLoggedWithoutTheRequest()
    {
        await using var host = Start();
        var (threadId, messageId) = await NewThread(Requester(host));
        var dan = As(host, NoCommunication, Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsPostMessage);

        await Problem(await dan.GetAsync($"/api/medical-requests/{OpenRequest}/threads"), HttpStatusCode.NotFound);
        await Problem(await dan.GetAsync($"/api/threads/{threadId}/messages"), HttpStatusCode.NotFound);
        await Problem(await Send(dan, HttpMethod.Post, $"/api/threads/{threadId}/messages", new { body = "x" }), HttpStatusCode.NotFound);
        await Problem(await Send(dan, HttpMethod.Patch, $"/api/messages/{messageId}", new { body = "x", version = 0 }, key: false), HttpStatusCode.NotFound);
        await Problem(await dan.GetAsync($"/api/medical-requests/{OpenRequest}/system-notifications"), HttpStatusCode.NotFound);

        var denied = host.Log.Entries.Where(e => e.Event == AccessEvents.AccessDenied).ToList();
        Assert.Equal(5, denied.Count);
        Assert.All(denied, e =>
        {
            Assert.EndsWith($"needs {Permissions.MedicalRequestsViewCommunication}", e.Detail, StringComparison.Ordinal);
            Assert.DoesNotContain(OpenRequest.ToString(System.Globalization.CultureInfo.InvariantCulture), e.Detail, StringComparison.Ordinal);
        });

        // Without medical-requests.view the filter answers first, and drafts have no tab.
        await Problem(await As(host, CommunicationWorld.Requester, Permissions.MedicalRequestsViewCommunication).GetAsync($"/api/medical-requests/{OpenRequest}/threads"), HttpStatusCode.Forbidden);
        await Problem(await Requester(host).GetAsync($"/api/medical-requests/{DraftRequest}/threads"), HttpStatusCode.NotFound);
        await Problem(await Send(Requester(host), HttpMethod.Post, $"/api/medical-requests/{DraftRequest}/threads",
            new { subject = "x", audience = "InternalTeam", body = "x" }), HttpStatusCode.NotFound);
    }

    // ---- The Audit Trail and System Notifications ----

    [Fact]
    public async Task EveryCommunicationAction_IsOnTheAuditTrail_WithoutItsText()
    {
        await using var host = Start();
        var me = Requester(host);
        var (team, first) = await NewThread(me, body: Secret);
        var (clinic, _) = await NewThread(me, audience: "Clinic", users: [], contacts: [new { kind = "ClinicContact", id = ClinicContactId }], body: Secret);
        await Post(me, clinic, Secret, new { contactKind = "ClinicContact", contactId = ClinicContactId, source = "Phone", receivedAt = host.Clock.Now.AddMinutes(-5) });
        var version = Message(await Get(me, $"/api/threads/{team}/messages"), first).GetProperty("version").GetUInt32();
        var edited = await Ok(await Send(me, HttpMethod.Patch, $"/api/messages/{first}", new { body = Secret + "!", version }, key: false));
        var note = await Ok(await Send(me, HttpMethod.Post, $"/api/medical-requests/{OpenRequest}/note-items", new { kind = "Action", text = Secret, sourceMessageId = first }));
        await Ok(await Send(me, HttpMethod.Patch, $"/api/note-items/{note.GetProperty("noteItemId").GetInt32()}",
            new { version = note.GetProperty("version").GetUInt32(), text = Secret, done = true }, key: false));
        await Ok(await Send(me, HttpMethod.Post, $"/api/medical-requests/{OpenRequest}/updates/crew", new { body = Secret }));
        await Ok(await Send(me, HttpMethod.Post, $"/api/medical-requests/{OpenRequest}/notify-approver", new { body = Secret }));
        await Ok(await Send(me, HttpMethod.Post, $"/api/medical-requests/{OpenRequest}/broadcast", new { body = Secret }));
        await Ok(await Send(me, HttpMethod.Post, $"/api/messages/{first}/retract", new { version = edited.GetProperty("version").GetUInt32() }, key: false));
        await Ok(await Send(me, HttpMethod.Post, $"/api/threads/{team}/read", new { lastMessageId = first }, key: false));
        var tversion = (await Get(me, $"/api/medical-requests/{OpenRequest}/threads")).GetProperty("items").EnumerateArray()
            .Single(t => t.GetProperty("id").GetInt32() == team).GetProperty("version").GetUInt32();
        await Ok(await Send(me, HttpMethod.Patch, $"/api/threads/{team}", new { version = tversion, status = "Closed" }, key: false));

        var auditor = As(host, CommunicationWorld.Requester, Permissions.MedicalRequestsView, Permissions.MedicalRequestsViewAuditTrail);
        var response = await auditor.GetAsync($"/api/medical-requests/{OpenRequest}/audit?category=Communication&pageSize=100");
        var text = await response.Content.ReadAsStringAsync();
        var page = await Ok(response);

        var codes = page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("actionCode").GetString()).ToHashSet();
        Assert.Superset(new HashSet<string?>
        {
            RequestEventCodes.ThreadCreated, RequestEventCodes.ThreadUpdated, RequestEventCodes.ThreadRead, RequestEventCodes.MessagePosted,
            RequestEventCodes.MessageRecorded, RequestEventCodes.MessageEdited, RequestEventCodes.MessageRetracted, RequestEventCodes.NoteItemCreated,
            RequestEventCodes.NoteItemUpdated, RequestEventCodes.CrewUpdateSent, RequestEventCodes.ApproverNotified, RequestEventCodes.TeamBroadcast,
        }, codes);
        Assert.All(page.GetProperty("items").EnumerateArray(), i =>
        {
            Assert.Equal(("Communication", "WebPortal", "Ana Reyes"),
                (i.GetProperty("category").GetString(), i.GetProperty("channel").GetString(), i.GetProperty("performedBy").GetProperty("name").GetString()));
        });
        Assert.DoesNotContain("180", text, StringComparison.Ordinal);
        Assert.Contains("Communication", page.GetProperty("categories").EnumerateArray().Select(c => c.GetString()));

        var recorded = page.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("actionCode").GetString() == RequestEventCodes.MessageRecorded);
        Assert.Equal(("ClinicContact", "Maria Santos", "Phone"), (recorded.GetProperty("onBehalfOf").GetProperty("kind").GetString(),
            recorded.GetProperty("onBehalfOf").GetProperty("name").GetString(), recorded.GetProperty("onBehalfOf").GetProperty("source").GetString()));
    }

    [Fact]
    public async Task AClinicalThreadsRows_AreGenericOnTheAuditTrail_WithoutClinicalAccess()
    {
        await using var host = Start();
        var doctor = As(host, Doctor, [.. Writer, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewClinicalDocuments]);
        await NewThread(doctor, sensitivity: "Clinical", users: []);

        var plain = await Get(As(host, CommunicationWorld.Requester, Permissions.MedicalRequestsView, Permissions.MedicalRequestsViewAuditTrail),
            $"/api/medical-requests/{OpenRequest}/audit?category=Communication");
        Assert.All(plain.GetProperty("items").EnumerateArray(), i => Assert.EndsWith(".generic", i.GetProperty("detailKey").GetString(), StringComparison.Ordinal));
    }

    [Fact]
    public async Task SystemNotifications_AreTheRequestsOwnEvents_NotItsMessages()
    {
        await using var host = Start();
        var me = Requester(host);
        await NewThread(me);

        var system = await Get(me, $"/api/medical-requests/{OpenRequest}/system-notifications");
        Assert.Equal([RequestEventCodes.ApprovalApproved, RequestEventCodes.RequestSubmitted], system.EnumerateArray().Select(e => e.GetProperty("actionCode").GetString()));
        Assert.Equal(2, (await Get(me, $"/api/medical-requests/{OpenRequest}/threads")).GetProperty("systemNotifications").GetInt32());
    }

    private sealed class ManilaCalendar : IWorkingCalendars
    {
        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []));
    }
}
