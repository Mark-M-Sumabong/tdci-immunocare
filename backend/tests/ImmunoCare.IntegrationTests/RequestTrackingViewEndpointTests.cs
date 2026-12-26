using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using static ImmunoCare.IntegrationTests.TrackingWorld;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// View Tracking, Module C1 (medical-request-tracking.md, section 4.2): <c>GET {id}/tracking</c> with the real services and
/// permission claims over in-memory stores and a fixed clock. Every status, two process definitions, what each viewer may
/// see and do, not found, and the access log. The scopes, links and assignee are checked in the database tests.
/// </summary>
public sealed class RequestTrackingViewEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly World world = new();

    private WebApplicationFactory<Program> Host(MedicalRequestStage stage, IReadOnlyList<ProcessStep>? steps = null) => TrackingWorld.Host(factory, world, stage, steps);

    private static async Task<JsonElement> View(HttpClient client)
    {
        var response = await client.GetAsync($"{Base}/{RequestId}/tracking");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string?[] Of(JsonElement array, string property) => [.. array.EnumerateArray().Select(e => e.GetProperty(property).GetString())];

    private static string[] Strings(JsonElement array) => [.. array.EnumerateArray().Select(e => e.GetString()!)];

    private static bool IsNull(JsonElement element, string property) => element.GetProperty(property).ValueKind == JsonValueKind.Null;

    // ---- Every status ----

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, "Completed,InProgress,Pending,Pending,Pending,Pending", 1, 17, "pending-approval", "approval-required", "pending")]
    [InlineData(MedicalRequestStage.Approved, "Completed,Completed,InProgress,Pending,Pending,Pending", 2, 33, "approved", "awaiting-clinic-scheduling", "pending")]
    [InlineData(MedicalRequestStage.Scheduled, "Completed,Completed,Completed,InProgress,Pending,Pending", 3, 50, "scheduled", "proceed-to-examination", "pending")]
    [InlineData(MedicalRequestStage.InProgress, "Completed,Completed,Completed,Completed,InProgress,Pending", 4, 67, "in-progress", "examination-in-progress", "pending")]
    [InlineData(MedicalRequestStage.ForReview, "Completed,Completed,Completed,Completed,Completed,InProgress", 5, 83, "for-review", "results-released", "released")]
    [InlineData(MedicalRequestStage.Completed, "Completed,Completed,Completed,Completed,Completed,Completed", 6, 100, "completed", "request-completed", "released")]
    [InlineData(MedicalRequestStage.Rejected, "Completed,Cancelled,Skipped,Skipped,Skipped,Skipped", 1, 17, "rejected", "request-rejected", "none")]
    [InlineData(MedicalRequestStage.Cancelled, "Completed,Completed,Completed,Cancelled,Skipped,Skipped", 3, 50, "cancelled", "request-cancelled", "none")]
    public async Task EveryStatus_HasEveryPart(
        MedicalRequestStage stage, string statuses, int completed, int percent, string key, string nextAction, string results)
    {
        await using var host = Host(stage);

        var view = await View(AsRequester(host));

        Assert.Equal((RequestId, stage.ToString()), (view.GetProperty("frame").GetProperty("id").GetInt32(), view.GetProperty("frame").GetProperty("status").GetString()));
        Assert.Equal(statuses, string.Join(",", Of(view.GetProperty("steps"), "status")));
        var progress = view.GetProperty("progress");
        Assert.Equal((completed, 6, percent), (progress.GetProperty("completed").GetInt32(), progress.GetProperty("total").GetInt32(), progress.GetProperty("percent").GetInt32()));
        Assert.Equal((stage.ToString(), key), (view.GetProperty("currentStatus").GetProperty("status").GetString(), view.GetProperty("currentStatus").GetProperty("key").GetString()));
        Assert.Equal(nextAction, view.GetProperty("nextAction").GetProperty("key").GetString());
        Assert.Equal(5, view.GetProperty("sla").GetProperty("targetWorkingDays").GetInt32());
        // The card and the frame's chip are worked out alike.
        Assert.Equal(view.GetProperty("frame").GetProperty("sla").GetProperty("status").GetString(), view.GetProperty("sla").GetProperty("status").GetString());
        // The final turnaround only once finalized, as on the Overview.
        Assert.Equal(stage == MedicalRequestStage.Completed, view.GetProperty("sla").TryGetProperty("actualDays", out _));
        Assert.Equal(results, view.GetProperty("documents").GetProperty("results").GetProperty("status").GetString());
        Assert.NotEmpty(view.GetProperty("activity").GetProperty("steps").EnumerateArray());

        // Reached steps have a time, open ones a plan, and the one in progress when it began; nothing has two.
        foreach (var step in view.GetProperty("steps").EnumerateArray())
        {
            var status = step.GetProperty("status").GetString();
            Assert.Equal(status is not ("Completed" or "Cancelled"), IsNull(step, "at"));
            Assert.Equal(status != "InProgress", IsNull(step, "since"));
            if (status is "Completed" or "Cancelled" or "Skipped")
            {
                Assert.True(IsNull(step, "plannedOn"));
            }
        }

        Assert.DoesNotContain(Secret, view.GetRawText());
    }

    // ---- Two process definitions ----

    [Fact]
    public async Task EachRequest_HasItsOwnProcesssNamesAndDates()
    {
        await using var peme = Host(MedicalRequestStage.Approved);
        var standard = (await View(AsRequester(peme))).GetProperty("steps");

        await using var other = Host(MedicalRequestStage.Approved, Vaccination);
        var vaccination = (await View(AsRequester(other))).GetProperty("steps");

        Assert.Equal(["Request Created", "Approval", "Clinic Scheduling", "Medical Examination", "Results & Clearance", "Fit-to-Work / Final"], Of(standard, "name"));
        Assert.All(Of(vaccination, "name"), name => Assert.StartsWith("Vaccination: ", name));
        Assert.Equal(Of(standard, "key"), Of(vaccination, "key"));
        // From the approval, over the holiday and the weekend; the examination has its appointment instead.
        Assert.Equal([null, null, "2026-12-09", "2026-12-15", "2026-12-11", "2026-12-14"], Of(standard, "plannedOn"));
        Assert.Equal([null, null, "2026-12-10", "2026-12-15", "2026-12-16", "2026-12-18"], Of(vaccination, "plannedOn"));
        Assert.Equal(Of(standard, "at"), Of(vaccination, "at"));
    }

    // ---- Who sees what ----

    [Fact]
    public async Task WithoutClinicalAccess_AClinicalDocumentIsAStageAndAStatus_AndTheOutcomeIsNowhere()
    {
        await using var host = Host(MedicalRequestStage.ForReview);

        var view = await View(AsRequester(host));

        var documents = view.GetProperty("documents").GetProperty("documents");
        Assert.Equal(2, documents.GetArrayLength());
        Assert.Equal("Valid ID / Passport", documents[0].GetProperty("documentType").GetString());
        Assert.Equal(["stage", "status", "restricted"], documents[1].EnumerateObject().Select(p => p.Name));
        var text = view.GetRawText();
        foreach (var hidden in new[] { "Radiology", "cxr-santos", "passport.pdf", "NotCleared", "not-cleared", "Unfit", Secret })
        {
            Assert.DoesNotContain(hidden, text, StringComparison.Ordinal);
        }

        Assert.False(view.GetProperty("frame").TryGetProperty("outcome", out _));
        Assert.Equal($"request {RequestId}: tracking", Assert.Single(Log(host).Entries).Detail);
    }

    [Fact]
    public async Task WithClinicalAccess_TheDocumentIsNamed_AndEveryLoadIsLogged()
    {
        await using var host = Host(MedicalRequestStage.ForReview);
        var client = As(host, MedicalOfficer, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewClinicalDocuments);

        var view = await View(client);
        await View(client);

        Assert.Equal("Radiology Report", view.GetProperty("documents").GetProperty("documents")[1].GetProperty("documentType").GetString());
        Assert.Equal("NotCleared", view.GetProperty("frame").GetProperty("outcome").GetProperty("clearance").GetString());
        Assert.Equal("not-cleared", view.GetProperty("nextAction").GetProperty("key").GetString());
        Assert.DoesNotContain("cxr-santos", view.GetRawText());
        var log = Log(host).Entries;
        (string, string?)[] each =
        [
            (AccessEvents.MedicalRequestViewed, $"request {RequestId}: tracking"),
            (AccessEvents.ClinicalDocumentsListed, $"request {RequestId}: attachments {RadiologyId}"),
        ];
        Assert.Equal([.. each, .. each], log.Select(e => (e.Event, e.Detail)));
        Assert.All(log, e => Assert.Equal([CrewMemberId], e.SubjectIds!));
    }

    [Fact]
    public async Task TheActivity_IsTheLastFiveAuditRows_WithoutViews_Costs_OrAnythingThisViewerCantRead()
    {
        await using var host = Host(MedicalRequestStage.ForReview);
        // Even someone who may read the access rows doesn't get them here.
        var client = AsRequester(host, Permissions.MedicalRequestsViewAuditTrail, Permissions.MedicalRequestsViewAccessLog);

        var activity = (await View(client)).GetProperty("activity");

        Assert.True(IsNull(activity, "steps"));
        Assert.True(activity.GetProperty("hasMore").GetBoolean());
        Assert.Equal(
            ["results.recorded", "examination.checked-in", "schedule.confirmed", "approval.approved", "request.submitted"],
            Of(activity.GetProperty("events"), "actionCode"));
        Assert.DoesNotContain("NotCleared", activity.GetRawText());
        var entries = Log(host).Entries;
        Assert.Equal([$"request {RequestId}: tracking", $"request {RequestId}: audit trail"], entries.Select(e => e.Detail));
        Assert.Equal((AccessEvents.AuditViewed, RequestEventCodes.AccessAuditViewed), (entries[1].Event, entries[1].Journal?.ActionCode));

        // The same rows and texts as the tab.
        var tab = await client.GetFromJsonAsync<JsonElement>($"{Base}/{RequestId}/audit?pageSize=20");
        var rows = tab.GetProperty("items").EnumerateArray().Where(e => e.GetProperty("category").GetString() != "Access").Take(5);
        Assert.Equal(rows.Select(e => e.GetRawText()), activity.GetProperty("events").EnumerateArray().Select(e => e.GetRawText()));
    }

    [Fact]
    public async Task WithoutTheAuditTrail_TheActivityIsWhatHappened_NewestFirst()
    {
        await using var host = Host(MedicalRequestStage.Cancelled);
        world.Activities = [new TrackingActivityFact(TrackingActivityKind.Assigned, 4, Approved.AddMinutes(5), "Ana Reyes", "Ben Cruz")];

        var activity = (await View(AsRequester(host))).GetProperty("activity");

        Assert.True(IsNull(activity, "events"));
        Assert.Equal(["medical-examination", "clinic-scheduled", "assigned-4", "approved", "created"], Of(activity.GetProperty("steps"), "key"));
        Assert.False(activity.GetProperty("hasMore").GetBoolean());
        var times = activity.GetProperty("steps").EnumerateArray().Select(r => r.GetProperty("at").GetDateTimeOffset()).ToList();
        Assert.Equal(times.OrderDescending(), times);
    }

    [Fact]
    public async Task TheAssignee_TheLinks_AndTheIssues_AreInTheAnswer()
    {
        await using var host = Host(MedicalRequestStage.PendingApproval);
        world.Assignee = new TrackingAssigneeView(14, "Ben Cruz", Submitted);
        world.Links = [new TrackingLinkView(3, RequestLinkRelations.FollowUpOf, 2990, "IMC-REQ-2026-002990", MedicalRequestStage.Completed, "PEME")];
        world.Requirements = [new RequirementData(81, 99, "Seaman's Book", DocumentSensitivity.Standard, RequirementLevel.Required, null, RequirementApplicability.Applies, null, null, null, null, 1, 7u)];

        var view = await View(AsRequester(host));

        Assert.Equal((14, "Ben Cruz"), (view.GetProperty("assignee").GetProperty("userId").GetInt32(), view.GetProperty("assignee").GetProperty("name").GetString()));
        var link = Assert.Single(view.GetProperty("links").EnumerateArray());
        Assert.Equal(("follow-up-of", 2990, "Completed"), (link.GetProperty("relation").GetString(), link.GetProperty("requestId").GetInt32(), link.GetProperty("status").GetString()));
        // Submitted on Monday with one working day to approve: overdue on Wednesday noon.
        Assert.Equal([RequestIssueCodes.DocumentMissing, RequestIssueCodes.ApprovalOverdue], Strings(view.GetProperty("issues")));

        world.Assignee = null;
        world.Links = [];
        var without = await View(AsRequester(host));
        Assert.True(IsNull(without, "assignee"));
        Assert.Empty(without.GetProperty("links").EnumerateArray());
    }

    // ---- What they can do ----

    private static readonly string[] TrackingPermissions =
    [
        Permissions.MedicalRequestsAssign, Permissions.MedicalRequestsSendCrewReminder, Permissions.MedicalRequestsLink,
        Permissions.MedicalRequestsViewCommunication, Permissions.MedicalRequestsManageNoteItems,
    ];

    [Fact]
    public async Task TheShortcuts_AreTheHeadersActions_ThenTrackingsOwn()
    {
        await using var host = Host(MedicalRequestStage.PendingApproval);

        var plain = await View(AsRequester(host));
        Assert.Equal(["edit", "cancel"], Strings(plain.GetProperty("shortcuts")));

        var all = await View(AsRequester(host, TrackingPermissions));
        Assert.Equal(["edit", "cancel", "assign", "remind-crew", "link", "add-note"], Strings(all.GetProperty("shortcuts")));
        Assert.Equal(["edit", "cancel"], Strings(all.GetProperty("frame").GetProperty("allowedActions")));

        // A reminder is a message: it needs the messages too.
        var noMessages = await View(AsRequester(host, Permissions.MedicalRequestsSendCrewReminder, Permissions.MedicalRequestsManageNoteItems));
        Assert.Equal(["edit", "cancel"], Strings(noMessages.GetProperty("shortcuts")));
    }

    [Fact]
    public async Task ATeamReader_AssignsRemindsAndLinks_AndNothingElse()
    {
        await using var host = Host(MedicalRequestStage.PendingApproval);

        var view = await View(As(host, TeamReader, [Permissions.MedicalRequestsViewTeam, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsEdit, .. TrackingPermissions]));

        Assert.Empty(view.GetProperty("frame").GetProperty("allowedActions").EnumerateArray());
        Assert.False(view.GetProperty("nextAction").GetProperty("yourTurn").GetBoolean());
        Assert.Equal(["assign", "remind-crew", "link"], Strings(view.GetProperty("shortcuts")));
    }

    [Theory]
    [InlineData(MedicalRequestStage.Completed)]
    [InlineData(MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.Cancelled)]
    public async Task AClosedRequest_CanStillBeLinkedAndNoted(MedicalRequestStage stage)
    {
        await using var host = Host(stage);
        Assert.Equal(["link", "add-note"], Strings((await View(AsRequester(host, TrackingPermissions))).GetProperty("shortcuts")));
    }

    // ---- Not found, and the log ----

    [Fact]
    public async Task OutOfScope_AnotherCompany_ADraft_AndMissing_AreNotFound_AndNotLogged()
    {
        await using var host = Host(MedicalRequestStage.Scheduled);
        string[] held = [Permissions.MedicalRequestsView, Permissions.MedicalRequestsViewAuditTrail, Permissions.MedicalRequestsViewClinicalDocuments];
        async Task<HttpStatusCode> Get(int user, int client, int id) =>
            (await host.CreateClient().SignedInAs(user, client, held).GetAsync($"{Base}/{id}/tracking")).StatusCode;

        Assert.Equal(HttpStatusCode.NotFound, await Get(Stranger, Client, RequestId));
        Assert.Equal(HttpStatusCode.NotFound, await Get(Requester, 2, RequestId));
        Assert.Equal(HttpStatusCode.NotFound, await Get(Requester, Client, 999999));
        world.Data = Request(MedicalRequestStage.Draft);
        Assert.Equal(HttpStatusCode.NotFound, await Get(Requester, Client, RequestId));
        Assert.Empty(Log(host).Entries);

        // Nothing but the request itself was looked at.
        Assert.False(world.ReadMore);
    }

    [Fact]
    public async Task IfTheLogCantBeWritten_NothingIsServed()
    {
        await using var host = Host(MedicalRequestStage.Scheduled);
        Log(host).FailWith = new InvalidOperationException("The database is unreachable.");

        var response = await AsRequester(host).GetAsync($"{Base}/{RequestId}/tracking");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("Santos", await response.Content.ReadAsStringAsync());
    }
}
