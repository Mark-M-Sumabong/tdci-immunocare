using System.Net;
using System.Text.Json;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.IntegrationTests.ChangeRequestWorld;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Escalations, Module D1 (medical-request-actions.md, Part 2, decisions 10 to 12), over the real controllers, handler and
/// services: the preview, the way through the levels, who may act, and what everyone is told. The clock starts on
/// Monday 28 December 2026 at 09:00 in Manila.
/// </summary>
public sealed partial class ChangeRequestEndpointTests
{
    private static HttpClient Escalator(Host host, params string[] more) => As(host, Requester, [Permissions.MedicalRequestsEscalate, .. more]);

    private static HttpClient Resolver(Host host, int userId) => As(host, userId, Permissions.MedicalRequestsResolveEscalation);

    private static Task<HttpResponseMessage> Escalate(
        HttpClient client, object? payload = null, string? reasonCode = "clinic-unresponsive", string? reasonText = Secret, bool submit = true, string? key = null, int id = RequestId) =>
        Send(client, HttpMethod.Post, $"/api/medical-requests/{id}/change-requests",
            new { kind = "Escalation", payload = payload ?? new { level = 1, priority = "High" }, reasonCode, reasonText, submit, requestVersion = RequestVersion }, key);

    private static async Task<int> EscalatedAsync(Host host, int level = 1)
    {
        var change = await Json(await Escalate(Escalator(host), new { level, priority = "High" }));
        Assert.Equal("Open", change.GetProperty("status").GetString());
        return change.GetProperty("changeRequestId").GetInt32();
    }

    private static async Task<HttpResponseMessage> Act(Host host, int userId, int id, string action, string? text = null, string? key = null, uint? version = null) =>
        await Send(Resolver(host, userId), HttpMethod.Post, $"/api/escalations/{id}/{action}",
            new { version = version ?? host.World.ChangeRequests.Single(c => c.Id == id).Version, text, summary = text, note = text }, key);

    private static async Task<JsonElement> View(Host host, int userId, int id) => await Json(await Resolver(host, userId).GetAsync($"/api/change-requests/{id}"));

    private static string[] Allowed(JsonElement view) => [.. view.GetProperty("allowedActions").EnumerateArray().Select(a => a.GetString()!)];

    private static int[] Told(Host host, NotificationKind kind, int skip = 0) =>
        [.. host.World.Notifications.Where(n => n.Kind == kind).Skip(skip).Select(n => n.UserId).Order()];

    [Fact]
    public async Task AnEscalation_IsAcknowledged_Noted_AndResolved_WithoutTouchingTheRequest()
    {
        await using var host = Start();
        var id = await EscalatedAsync(host);
        Assert.Equal([TeamLead], Told(host, NotificationKind.EscalationRaised));

        var open = await View(host, TeamLead, id);
        var escalation = open.GetProperty("escalation");
        Assert.Equal((1, "High", "Team Lead", ChangeRequestWorld.Start.AddHours(8), false, 2),
            (escalation.GetProperty("level").GetInt32(), escalation.GetProperty("priority").GetString(), escalation.GetProperty("recipient").GetProperty("label").GetString(),
             escalation.GetProperty("dueAt").GetDateTimeOffset(), escalation.GetProperty("overdue").GetBoolean(), escalation.GetProperty("nextLevel").GetInt32()));
        Assert.Equal(["acknowledge", "add-note", "resolve", "escalate-further"], Allowed(open));
        Assert.NotEqual(JsonValueKind.Null, escalation.GetProperty("impact").ValueKind);

        Assert.Equal("InReview", (await Json(await Act(host, TeamLead, id, "acknowledge"))).GetProperty("status").GetString());
        Assert.Equal("InReview", (await Json(await Act(host, TeamLead, id, "notes", $"Called: {Secret}"))).GetProperty("status").GetString());
        var acknowledged = await View(host, TeamLead, id);
        Assert.Equal(["add-note", "resolve", "escalate-further"], Allowed(acknowledged));
        Assert.Equal(ChangeRequestWorld.Start, acknowledged.GetProperty("escalation").GetProperty("recipient").GetProperty("people")[0].GetProperty("acknowledgedAt").GetDateTimeOffset());
        Assert.Equal("Resolved", (await Json(await Act(host, TeamLead, id, "resolve", $"Done: {Secret}"))).GetProperty("status").GetString());

        var done = await View(host, Requester, id);
        Assert.Equal(["Opened", "Acknowledged", "NoteAdded", "Resolved"], done.GetProperty("escalation").GetProperty("events").EnumerateArray().Select(e => e.GetProperty("kind").GetString()));
        Assert.Equal((JsonValueKind.Null, JsonValueKind.Null), (done.GetProperty("escalation").GetProperty("nextLevel").ValueKind, done.GetProperty("escalation").GetProperty("impact").ValueKind));
        Assert.Empty(Allowed(done));

        // The request is as it was; the requester heard of each step; no outbox, as no level asks for one.
        Assert.Equal(MedicalRequestStage.Scheduled, host.World.Requests.Single(r => r.Id == RequestId).Stage);
        Assert.Equal([Requester, Requester, Requester], Told(host, NotificationKind.EscalationUpdated));
        Assert.Empty(host.World.Outbox);
        Assert.Empty(host.World.Instances);

        // And another may be raised once this one is resolved.
        Assert.True((await Escalate(Escalator(host))).IsSuccessStatusCode);
    }

    /// <summary>X-12: what the queue holds for a user, as "Kind Ask Level overdue".</summary>
    private static async Task<string[]> Waiting(HttpClient client) =>
        [.. (await Json(await client.GetAsync("/api/approvals/mine"))).GetProperty("pending").EnumerateArray().Select(i =>
            $"{i.GetProperty("kind").GetString()} {i.GetProperty("ask").GetString()} {i.GetProperty("level").GetInt32()}{(i.GetProperty("overdue").GetBoolean() ? " overdue" : "")}")];

    [Fact]
    public async Task TheQueue_HoldsAnEscalation_ForWhoHasItNow_UntilItIsResolved()
    {
        await using var host = Start();
        var id = await EscalatedAsync(host);

        Assert.Equal(["Escalation Acknowledge 1"], await Waiting(Resolver(host, TeamLead)));
        Assert.Empty(await Waiting(Resolver(host, HrManager)));
        Assert.Empty(await Waiting(Resolver(host, Requester)));
        Assert.Empty(await Waiting(As(host, TeamLead))); // without the permission they couldn't act on it

        await Json(await Act(host, TeamLead, id, "acknowledge"));
        host.Clock.Now = ChangeRequestWorld.Start.AddHours(9);
        Assert.Equal(["Escalation Resolve 1 overdue"], await Waiting(Resolver(host, TeamLead)));

        await Json(await Act(host, TeamLead, id, "escalate-further", Secret));
        Assert.Empty(await Waiting(Resolver(host, TeamLead)));
        var raw = (await Json(await Resolver(host, HrManager).GetAsync("/api/approvals/mine"))).GetRawText();
        Assert.DoesNotContain(Secret, raw, StringComparison.Ordinal);
        Assert.Equal(["Escalation Acknowledge 2"], await Waiting(Resolver(host, HrManager)));

        await Json(await Act(host, HrManager, id, "resolve", "Done"));
        Assert.Empty(await Waiting(Resolver(host, HrManager)));
    }

    [Fact]
    public async Task TheQueue_PutsTheEarliestDueFirst_StepsAndEscalationsTogether()
    {
        await using var host = Start();
        await EscalatedAsync(host, level: 2);
        host.Clock.Now = ChangeRequestWorld.Start.AddMinutes(30);
        await SubmitAsync(host);

        Assert.Equal(["Escalation Acknowledge 2", "Cancellation Approve 1"], await Waiting(Resolver(host, HrManager)));
    }

    [Fact]
    public async Task EscalatingFurther_GivesItToTheNextLevel_WithANewDeadline()
    {
        await using var host = Start();
        var id = await EscalatedAsync(host);
        await Json(await Act(host, TeamLead, id, "acknowledge"));
        host.Clock.Now = ChangeRequestWorld.Start.AddHours(9);
        Assert.True((await View(host, TeamLead, id)).GetProperty("escalation").GetProperty("overdue").GetBoolean());

        Assert.Equal("Open", (await Json(await Act(host, TeamLead, id, "escalate-further", "No answer"))).GetProperty("status").GetString());

        // The Team Lead becomes a CC: told of level 1 only, since they moved it up themselves, and may only read now.
        var second = await View(host, HrManager, id);
        var escalation = second.GetProperty("escalation");
        Assert.Equal((2, "HR Manager", "Team Lead", false),
            (escalation.GetProperty("level").GetInt32(), escalation.GetProperty("recipient").GetProperty("label").GetString(),
             escalation.GetProperty("cc")[0].GetProperty("label").GetString(), escalation.GetProperty("overdue").GetBoolean()));
        // 18:00 is after hours, so the 8 hours are the next working day's: until 16:00 on the 29th.
        Assert.Equal(new DateTimeOffset(2026, 12, 29, 16, 0, 0, TimeSpan.FromHours(8)), escalation.GetProperty("dueAt").GetDateTimeOffset());
        Assert.Contains("acknowledge", Allowed(second));
        Assert.Empty(Allowed(await View(host, TeamLead, id)));
        Assert.Equal([HrManager], Told(host, NotificationKind.EscalationRaised, skip: 1));
        foreach (var action in new[] { "acknowledge", "notes", "resolve", "escalate-further" })
        {
            var refused = await Act(host, TeamLead, id, action, "x");
            Assert.Equal((HttpStatusCode.Forbidden, "not-recipient"), (refused.StatusCode, await Code(refused)));
        }

        await Json(await Act(host, HrManager, id, "escalate-further"));
        Assert.Equal([HrManager, OperationsHead], host.World.Notifications.Where(n => n.Kind == NotificationKind.EscalationRaised).Skip(1).Select(n => n.UserId));
        var top = await Act(host, OperationsHead, id, "escalate-further");
        Assert.Equal((HttpStatusCode.Conflict, "top-level"), (top.StatusCode, await Code(top)));
        Assert.DoesNotContain("escalate-further", Allowed(await View(host, OperationsHead, id)));

        // Resolving tells the requester, and the CC (the HR Manager).
        var before = Told(host, NotificationKind.EscalationUpdated).Length;
        await Json(await Act(host, OperationsHead, id, "resolve", "Agreed with the clinic"));
        Assert.Equal([Requester, HrManager], Told(host, NotificationKind.EscalationUpdated, before));
    }

    [Fact]
    public async Task OnlyACurrentRecipient_WithThePermission_MayAct()
    {
        await using var host = Start();
        var id = await EscalatedAsync(host, level: 2);
        Assert.Equal([HrManager, TeamLead], Told(host, NotificationKind.EscalationRaised));

        // The CC reads it, the requester waits; neither acts. Someone unrelated and another client find nothing.
        foreach (var user in new[] { TeamLead, Requester })
        {
            var refused = await Act(host, user, id, "acknowledge");
            Assert.Equal((HttpStatusCode.Forbidden, "not-recipient"), (refused.StatusCode, await Code(refused)));
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await Send(As(host, HrManager), HttpMethod.Post, $"/api/escalations/{id}/acknowledge", new { version = 1 })).StatusCode);
        Assert.Contains(host.Log.Entries, e => e.Event == AccessEvents.AccessDenied);
        Assert.Equal(HttpStatusCode.NotFound, (await Act(host, Bystander, id, "resolve", "x")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Act(host, OtherClientUser, id, "resolve", "x")).StatusCode);
        Assert.Single(host.World.EscalationEvents);
    }

    [Fact]
    public async Task ACommand_ChecksItsText_Version_Key_AndState()
    {
        await using var host = Start();
        var id = await EscalatedAsync(host);

        Assert.Equal(["text"], await ErrorFields(await Act(host, TeamLead, id, "notes", " ")));
        Assert.Equal(["summary"], await ErrorFields(await Act(host, TeamLead, id, "resolve")));
        Assert.Equal(["summary"], await ErrorFields(await Act(host, TeamLead, id, "resolve", new string('x', 501))));
        Assert.Equal(["note"], await ErrorFields(await Act(host, TeamLead, id, "escalate-further", new string('x', 501))));
        Assert.Equal(["idempotencyKey"], await ErrorFields(await Act(host, TeamLead, id, "acknowledge", key: "no-guid")));
        Assert.Equal("stale-version", await Code(await Act(host, TeamLead, id, "acknowledge", version: 999)));

        var key = Guid.NewGuid().ToString();
        await Json(await Act(host, TeamLead, id, "acknowledge", key: key));
        await Json(await Act(host, TeamLead, id, "acknowledge", key: key));
        Assert.Equal(2, host.World.EscalationEvents.Count);
        Assert.Equal("already-acknowledged", await Code(await Act(host, TeamLead, id, "acknowledge")));
        Assert.Equal(ChangeRequestCodes.KeyReused, await Code(await Act(host, TeamLead, id, "resolve", "x", key)));

        await Json(await Act(host, TeamLead, id, "resolve", "x"));
        Assert.Equal("escalation-finished", await Code(await Act(host, TeamLead, id, "notes", "x")));
    }

    [Fact]
    public async Task TheRequester_MayWithdrawIt_UntilItIsResolved()
    {
        await using var host = Start();
        var id = await EscalatedAsync(host, level: 2);
        await Json(await Act(host, HrManager, id, "acknowledge"));
        var client = Escalator(host);
        Assert.Contains("withdraw", Allowed(await Json(await client.GetAsync($"/api/change-requests/{id}"))));

        var version = host.World.ChangeRequests.Single().Version;
        Assert.Equal("Withdrawn", (await Json(await Send(client, HttpMethod.Post, $"/api/change-requests/{id}/withdraw", new { version }))).GetProperty("status").GetString());

        Assert.Equal(EscalationEventKind.Withdrawn, host.World.EscalationEvents[^1].Kind);
        Assert.Equal([HrManager, TeamLead], Told(host, NotificationKind.EscalationUpdated, skip: 1));
        Assert.DoesNotContain(host.World.Journal, e => e.Code == RequestEventCodes.ChangeRequestWithdrawn);

        var resolved = await EscalatedAsync(host);
        await Json(await Act(host, TeamLead, resolved, "resolve", "x"));
        var late = await Send(client, HttpMethod.Post, $"/api/change-requests/{resolved}/withdraw", new { version = host.World.ChangeRequests.Single(c => c.Id == resolved).Version });
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
    }

    [Fact]
    public async Task ARequester_WithTheLevelsRole_IsNoRecipient_AndMayOnlyWithdraw()
    {
        await using var host = Start();
        host.World.Users[Requester].Roles.Add(SystemRoles.HrManager);
        var client = Escalator(host, Permissions.MedicalRequestsResolveEscalation);
        static string[] People(JsonElement holder) =>
            [.. holder.GetProperty("recipient").GetProperty("people").EnumerateArray().Select(p => p.GetProperty("name").GetString()!)];

        var preview = await Json(await Send(client, HttpMethod.Post, $"/api/medical-requests/{RequestId}/escalate/preview"));
        Assert.Equal(["Hana Hr"], People(preview.GetProperty("levels")[1]));

        var id = await EscalatedAsync(host, level: 2);
        var own = await Json(await client.GetAsync($"/api/change-requests/{id}"));
        Assert.Equal(["withdraw"], Allowed(own));
        Assert.Equal(["Hana Hr"], People(own.GetProperty("escalation")));
        foreach (var action in new[] { "acknowledge", "notes", "resolve", "escalate-further" })
        {
            var refused = await Act(host, Requester, id, action, "x");
            Assert.Equal((HttpStatusCode.Forbidden, "not-recipient"), (refused.StatusCode, await Code(refused)));
        }

        Assert.Single(host.World.EscalationEvents);

        // The other holder of the role still may.
        Assert.Contains("acknowledge", Allowed(await View(host, HrManager, id)));
        Assert.True((await Act(host, HrManager, id, "resolve", "Done")).IsSuccessStatusCode);
    }

    [Fact]
    public async Task ItRunsBesideAnOpenReschedule_ButOnlyOneAtATime()
    {
        await using var host = Start();
        await Json(await Reschedule(Rescheduler(host), Slot()));

        await EscalatedAsync(host);

        Assert.Equal([ChangeRequestStatus.PendingApproval, ChangeRequestStatus.Open], host.World.ChangeRequests.Select(c => c.Status));
        var second = await Escalate(Escalator(host));
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.True((await Json(await Send(Escalator(host), HttpMethod.Post, $"/api/medical-requests/{RequestId}/escalate/preview"))).GetProperty("escalationOpen").GetBoolean());
    }

    [Fact]
    public async Task ThePreview_ListsTheLevels_TheirPeople_Deadlines_AndTheImpact_AndSavesNothing()
    {
        await using var host = Start();
        host.World.Users.Remove(OperationsHead);

        var preview = await Json(await Send(Escalator(host), HttpMethod.Post, $"/api/medical-requests/{RequestId}/escalate/preview"));

        Assert.Equal([(1, "Team Lead", true), (2, "HR Manager", true), (3, "Operations Head", false)], preview.GetProperty("levels").EnumerateArray()
            .Select(l => (l.GetProperty("level").GetInt32(), l.GetProperty("recipient").GetProperty("label").GetString()!, l.GetProperty("canReceive").GetBoolean())));
        Assert.Equal("Tala Lead", preview.GetProperty("levels")[1].GetProperty("cc")[0].GetProperty("people")[0].GetProperty("name").GetString());
        Assert.Equal(ChangeRequestWorld.Start.AddHours(4), preview.GetProperty("levels")[2].GetProperty("dueAt").GetDateTimeOffset());
        Assert.Equal((RequestVersion, 5, false), (preview.GetProperty("version").GetUInt32(), preview.GetProperty("impact").GetProperty("slaTargetWorkingDays").GetInt32(), preview.GetProperty("escalationOpen").GetBoolean()));

        // The appointment on 12 January is past the due date.
        Assert.Contains("sla-breach", preview.GetProperty("impact").GetProperty("risks").EnumerateArray().Select(r => r.GetProperty("key").GetString()));
        Assert.Empty(host.World.ChangeRequests);
        Assert.Empty(host.World.Notifications);

        // A level nobody holds can't be used.
        var nobody = await Escalate(Escalator(host), new { level = 3 });
        Assert.Equal((HttpStatusCode.Conflict, "no-recipients"), (nobody.StatusCode, await Code(nobody)));
    }

    [Fact]
    public async Task ABadEscalation_IsNotSubmitted_ButMayBeADraft()
    {
        await using var host = Start();
        var client = Escalator(host);

        Assert.Equal(["level"], await ErrorFields(await Escalate(client, new { level = 9 })));
        Assert.Equal(["priority"], await ErrorFields(await Escalate(client, new { priority = "Urgent" })));
        Assert.Equal(["reasonCode"], await ErrorFields(await Escalate(client, reasonCode: "crew-unavailable")));
        Assert.Equal(["reasonText"], await ErrorFields(await Escalate(client, reasonText: null)));
        Assert.Equal(HttpStatusCode.Forbidden, (await Escalate(As(host, Requester))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Escalate(Escalator(host), id: OtherRequestId)).StatusCode);
        Assert.Empty(host.World.ChangeRequests);

        var draft = await Json(await Escalate(client, reasonCode: null, reasonText: null, submit: false));
        Assert.Equal("Draft", draft.GetProperty("status").GetString());
        Assert.Empty(host.World.EscalationEvents);
        Assert.Empty(host.World.Notifications);
        Assert.Equal(HttpStatusCode.NotFound, (await Act(host, TeamLead, draft.GetProperty("changeRequestId").GetInt32(), "acknowledge")).StatusCode);
    }

    [Theory]
    [InlineData(MedicalRequestStage.Completed)]
    [InlineData(MedicalRequestStage.Cancelled)]
    public async Task AClosedRequest_CantBeEscalated(MedicalRequestStage stage)
    {
        await using var host = Start();
        host.World.SetStage(stage);
        foreach (var response in new[] { await Escalate(Escalator(host)), await Send(Escalator(host), HttpMethod.Post, $"/api/medical-requests/{RequestId}/escalate/preview") })
        {
            Assert.Equal((HttpStatusCode.Conflict, "request-closed"), (response.StatusCode, await Code(response)));
        }
    }

    [Fact]
    public async Task ALevelThatAsksForIt_WritesAnOutboxMessage_WithoutText()
    {
        await using var host = Start();
        host.World.Levels.Single(l => l.ClientId == Client && l.Level == 1).SendsOutboxEvent = true;

        await EscalatedAsync(host);

        var message = Assert.Single(host.World.Outbox);
        Assert.Equal("EscalationOpened", message.Type);
        Assert.Contains("clinic-unresponsive", message.Payload, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, message.Payload, StringComparison.Ordinal);
    }
}
