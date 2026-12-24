using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Api.Controllers;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Communication;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using static ImmunoCare.IntegrationTests.ChangeRequestWorld;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// The change request and approval endpoints, Module A2 (medical-request-actions.md, Part 2, section 11): the real
/// controllers, services and permission claims over <see cref="ChangeRequestWorld"/>, with a test Cancellation kind (the
/// real kinds come with Parts B to E). Create, submit, approve through three levels, reject, acknowledge and withdraw;
/// self-approval; a conflicting change; the queue; another client's ids; and the journal rows, without their text.
/// </summary>
public sealed partial class ChangeRequestEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Secret = "Crew has hypertension";

    /// <summary>The world's request 100.</summary>
    private const uint RequestVersion = 7;

    private sealed record Host(WebApplicationFactory<Program> App, ChangeRequestWorld World, TestClock Clock) : IAsyncDisposable
    {
        public RecordingAccessLog Log => App.Services.GetRequiredService<RecordingAccessLog>();

        public ValueTask DisposeAsync() => App.DisposeAsync();
    }

    private Host Start()
    {
        var world = new ChangeRequestWorld();
        var clock = new TestClock { Now = ChangeRequestWorld.Start };
        var app = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(world);
            services.AddSingleton<TimeProvider>(clock);
            services.AddScoped<IRequestCancellationStore, WorldCancellationStore>();
            services.AddScoped<IRequestReopenStore, WorldReopenStore>();
            services.AddScoped<IRequestEditStore, WorldEditStore>();
            services.AddScoped<IRequestRescheduleStore, WorldRescheduleStore>();
            services.AddScoped<IScheduleOptionsStore, WorldRescheduleStore>();
            services.AddScoped<IClinicScheduleStore, WorldRescheduleStore>();
            services.AddScoped<ISlaPerformanceStore, WorldSlaFigures>();
            services.AddScoped<IMedicalRequestLookups, WorldLookups>();
            services.AddScoped<IChangeRequestStore, WorldChangeRequestStore>();
            services.AddScoped<IChangeRequestReadStore, WorldChangeRequestReads>();
            services.AddScoped<IApprovalQueueStore, WorldApprovalQueue>();
            services.AddScoped<INotificationInboxStore, WorldInbox>();
            services.AddScoped<IRequestJournal, WorldActionJournal>();
            services.AddScoped<IWorkingCalendars, WorldManilaCalendar>();
        }));
        return new Host(app, world, clock);
    }

    private static HttpClient As(Host host, int userId, params string[] permissions) =>
        host.App.CreateClient().SignedInAs(userId, userId == OtherClientUser ? OtherClient : Client, [Permissions.MedicalRequestsView, .. permissions]);

    private static HttpClient RequesterClient(Host host) => As(host, Requester, Permissions.MedicalRequestsCancel);

    private static async Task<HttpResponseMessage> Send(HttpClient client, HttpMethod method, string url, object? body = null, string? key = null)
    {
        using var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return await client.SendAsync(request);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonDocument.Parse(text).RootElement;
    }

    private static async Task<string?> Code(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.TryGetProperty("code", out var code) ? code.GetString() : null;

    private static object CancellationBody(bool submit = true) => new
    {
        kind = "Cancellation",
        payload = new { effectiveDate = "2026-12-29" },
        reasonCode = "deployment-changed",
        reasonText = Secret,
        submit,
        requestVersion = RequestVersion,
    };

    /// <summary>Submits a cancellation as the requester: its change request id, approval id and version.</summary>
    private static async Task<(int ChangeRequestId, int InstanceId, uint Version)> SubmitAsync(Host host)
    {
        var change = await Json(await Send(RequesterClient(host), HttpMethod.Post, $"/api/medical-requests/{RequestId}/change-requests", CancellationBody()));
        return (change.GetProperty("changeRequestId").GetInt32(), change.GetProperty("approvalInstanceId").GetInt32(), change.GetProperty("approvalVersion").GetUInt32());
    }

    private static Task<HttpResponseMessage> Decide(Host host, int userId, int instanceId, int level, string action, object body) =>
        Send(As(host, userId), HttpMethod.Post, $"/api/approvals/{instanceId}/steps/{level}/{action}", body);

    [Fact]
    public async Task ACancellation_IsSubmitted_ApprovedTwice_Acknowledged_AndApplied_WithTheJournalAndNotices()
    {
        await using var host = Start();
        var (changeRequestId, instanceId, version) = await SubmitAsync(host);

        var first = await Json(await Decide(host, HrManager, instanceId, 1, "approve", new { version }));
        var second = await Json(await Decide(host, ManningManager, instanceId, 2, "approve", new { version = first.GetProperty("approvalVersion").GetUInt32() }));
        var last = await Json(await Decide(host, ClinicCoordinator, instanceId, 3, "acknowledge",
            new { version = second.GetProperty("approvalVersion").GetUInt32(), source = "Phone" }));

        Assert.Equal("Applied", last.GetProperty("status").GetString());
        var view = await Json(await As(host, Requester).GetAsync($"/api/change-requests/{changeRequestId}"));
        Assert.Equal("Applied", view.GetProperty("status").GetString());
        Assert.Equal("Scheduled", view.GetProperty("before").GetProperty("stage").GetString());
        Assert.Equal(["Approved", "Approved", "Acknowledged"],
            view.GetProperty("approval").GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("status").GetString()));
        Assert.Equal(["Hana Hr", "Manny Manning", "Cora Coordinator"],
            view.GetProperty("approval").GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("decidedByName").GetString()));

        Assert.Equal(
            [RequestEventCodes.ChangeRequestSubmitted, RequestEventCodes.ChangeRequestStepApproved, RequestEventCodes.ChangeRequestStepApproved,
             RequestEventCodes.ChangeRequestStepAcknowledged, RequestEventCodes.ChangeRequestApplied],
            host.World.Journal.Select(e => e.Code));
        Assert.DoesNotContain(host.World.Journal, e => e.Parameters.Values.Any(v => v?.ToString()?.Contains(Secret, StringComparison.Ordinal) == true));

        // Each level's approvers were told in turn; the requester was told the outcome.
        Assert.Equal([HrManager, ManningManager, ClinicCoordinator],
            host.World.Notifications.Where(n => n.Kind == NotificationKind.ApprovalRequested).Select(n => n.UserId));
        Assert.Single(host.World.Notifications, n => n.Kind == NotificationKind.ApprovalDecided && n.UserId == Requester);
    }

    [Fact]
    public async Task ARejection_EndsTheApproval_WithItsReasonCode()
    {
        await using var host = Start();
        var (changeRequestId, instanceId, version) = await SubmitAsync(host);

        var missing = await Decide(host, HrManager, instanceId, 1, "reject", new { version });
        var rejected = await Json(await Decide(host, HrManager, instanceId, 1, "reject", new { version, reasonCode = "information-missing" }));
        var after = await Decide(host, ManningManager, instanceId, 2, "approve", new { version = rejected.GetProperty("approvalVersion").GetUInt32() });

        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal("Rejected", rejected.GetProperty("status").GetString());
        Assert.Equal((HttpStatusCode.Conflict, ChangeRequestCodes.ApprovalFinished), (after.StatusCode, await Code(after)));
        var view = await Json(await As(host, Requester).GetAsync($"/api/change-requests/{changeRequestId}"));
        Assert.Equal(["Rejected", "Skipped", "Skipped"],
            view.GetProperty("approval").GetProperty("steps").EnumerateArray().Select(s => s.GetProperty("status").GetString()));
        Assert.Equal("information-missing", host.World.Journal.Last().Parameters[EventParams.ReasonCode]);
    }

    [Fact]
    public async Task SelfApproval_IsRefusedAndLogged_EvenForAHolderOfTheRole()
    {
        await using var host = Start();
        host.World.Users[Requester] = (Client, "Rita Requester", [SystemRoles.HrManager]);
        var (_, instanceId, version) = await SubmitAsync(host);

        var response = await Decide(host, Requester, instanceId, 1, "approve", new { version });

        Assert.Equal((HttpStatusCode.Forbidden, ChangeRequestCodes.OwnChangeRequest), (response.StatusCode, await Code(response)));
        Assert.Contains(host.Log.Entries, e => e.Event == AccessEvents.AccessDenied && e.Detail!.Contains(ChangeRequestCodes.OwnChangeRequest, StringComparison.Ordinal));
        Assert.True(host.World.Instances.Single().IsPending);
    }

    [Fact]
    public async Task TheWrongPerson_TheWrongLevel_AndTheWrongKind_AreRefused()
    {
        await using var host = Start();
        var (_, instanceId, version) = await SubmitAsync(host);

        var bystander = await Decide(host, Bystander, instanceId, 1, "approve", new { version });
        var laterLevel = await Decide(host, ManningManager, instanceId, 2, "approve", new { version });
        var acknowledge = await Decide(host, HrManager, instanceId, 1, "acknowledge", new { version });
        var stale = await Decide(host, HrManager, instanceId, 1, "approve", new { version = version + 5 });

        // A bystander isn't named on the approval, so the request itself is out of their reach.
        Assert.Equal(HttpStatusCode.NotFound, bystander.StatusCode);
        Assert.Equal((HttpStatusCode.Conflict, ChangeRequestCodes.StepNotActive), (laterLevel.StatusCode, await Code(laterLevel)));
        Assert.Equal(HttpStatusCode.BadRequest, acknowledge.StatusCode);
        Assert.Equal((HttpStatusCode.Conflict, ChangeRequestCodes.StaleVersion), (stale.StatusCode, await Code(stale)));
    }

    [Fact]
    public async Task ASecondChange_WhileOneIsPending_IsRefused()
    {
        await using var host = Start();
        await SubmitAsync(host);

        var second = await Send(RequesterClient(host), HttpMethod.Post, $"/api/medical-requests/{RequestId}/change-requests", CancellationBody());

        Assert.Equal((HttpStatusCode.Conflict, ChangeRequestConflicts.ChangePending), (second.StatusCode, await Code(second)));
        Assert.Single(host.World.ChangeRequests, c => c.Status == ChangeRequestStatus.PendingApproval);
    }

    [Fact]
    public async Task ADraft_IsSaved_Changed_Submitted_AndAPendingOneWithdrawn()
    {
        await using var host = Start();
        var client = RequesterClient(host);
        var draft = await Json(await Send(client, HttpMethod.Post, $"/api/medical-requests/{RequestId}/change-requests", CancellationBody(submit: false)));
        var id = draft.GetProperty("changeRequestId").GetInt32();
        Assert.Equal("Draft", draft.GetProperty("status").GetString());
        Assert.Empty(host.World.Journal);

        // Someone else never sees another person's draft.
        Assert.Equal(HttpStatusCode.NotFound, (await As(host, HrManager, Permissions.MedicalRequestsApprove).GetAsync($"/api/change-requests/{id}")).StatusCode);

        var updated = await Json(await Send(client, HttpMethod.Patch, $"/api/change-requests/{id}",
            new { version = draft.GetProperty("version").GetUInt32(), payload = new { effectiveDate = "2026-12-30" }, reasonCode = "other", reasonText = "Changed" }));
        var submitted = await Json(await Send(client, HttpMethod.Post, $"/api/change-requests/{id}/submit", new { version = updated.GetProperty("version").GetUInt32(), requestVersion = RequestVersion }));
        var withdrawn = await Json(await Send(client, HttpMethod.Post, $"/api/change-requests/{id}/withdraw", new { version = submitted.GetProperty("version").GetUInt32() }));

        Assert.Equal(("PendingApproval", "Withdrawn"), (submitted.GetProperty("status").GetString(), withdrawn.GetProperty("status").GetString()));
        Assert.Equal(ApprovalInstanceStatus.Withdrawn, host.World.Instances.Single().Status);
        Assert.Equal([RequestEventCodes.ChangeRequestSubmitted, RequestEventCodes.ChangeRequestWithdrawn], host.World.Journal.Select(e => e.Code));
    }

    [Fact]
    public async Task ARetry_WithTheSameKey_IsReplayed()
    {
        await using var host = Start();
        var key = Guid.NewGuid().ToString();
        var first = await Send(RequesterClient(host), HttpMethod.Post, $"/api/medical-requests/{RequestId}/change-requests", CancellationBody(), key);
        var again = await Send(RequesterClient(host), HttpMethod.Post, $"/api/medical-requests/{RequestId}/change-requests", CancellationBody(), key);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("true", again.Headers.GetValues(SubmissionController.ReplayedHeader).Single());
        Assert.Single(host.World.ChangeRequests);
    }

    [Fact]
    public async Task TheQueue_ShowsOnlyTheStepsWaitingForTheUser_AndTheirDecisions()
    {
        await using var host = Start();
        var (changeRequestId, instanceId, version) = await SubmitAsync(host);

        var hr = await Json(await As(host, HrManager).GetAsync("/api/approvals/mine"));
        var manning = await Json(await As(host, ManningManager).GetAsync("/api/approvals/mine"));
        var requester = await Json(await As(host, Requester).GetAsync("/api/approvals/mine"));

        var item = Assert.Single(hr.GetProperty("pending").EnumerateArray());
        Assert.Equal((changeRequestId, 1, "deployment-changed"),
            (item.GetProperty("changeRequestId").GetInt32(), item.GetProperty("level").GetInt32(), item.GetProperty("reasonCode").GetString()));
        Assert.DoesNotContain(Secret, hr.GetRawText(), StringComparison.Ordinal);
        Assert.Empty(manning.GetProperty("pending").EnumerateArray());
        Assert.Empty(requester.GetProperty("pending").EnumerateArray());

        await Json(await Decide(host, HrManager, instanceId, 1, "approve", new { version }));
        var decided = await Json(await As(host, HrManager).GetAsync("/api/approvals/mine?status=decided"));
        Assert.Equal("Approved", Assert.Single(decided.GetProperty("decided").EnumerateArray()).GetProperty("decision").GetString());
        Assert.Single((await Json(await As(host, ManningManager).GetAsync("/api/approvals/mine"))).GetProperty("pending").EnumerateArray());

        // X-13: each reading is logged with the crew it named, or without any when the list was empty. The id itself isn't sent.
        var read = host.Log.Entries.Where(e => e.Event == AccessEvents.RequestsListed).ToList();
        Assert.Equal(["changes, pending: 1 item", "changes, pending: 0 items", "changes, pending: 0 items", "changes, decided: 1 item", "changes, pending: 1 item"], read.Select(e => e.Detail));
        Assert.Equal([WorldApprovalQueue.CrewId], read[0].SubjectIds!);
        Assert.Null(read[1].SubjectIds);
        Assert.Equal([WorldApprovalQueue.CrewId], read[3].SubjectIds!);
        Assert.DoesNotContain("crewId", hr.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnApprover_NamedOnTheApproval_CanOpenIt_WithTheirButtons()
    {
        await using var host = Start();
        var (changeRequestId, _, _) = await SubmitAsync(host);

        // The HR Manager has no approve permission: X-7 lets them open what they must decide.
        var view = await Json(await As(host, HrManager).GetAsync($"/api/change-requests/{changeRequestId}"));
        var list = await Json(await As(host, HrManager).GetAsync($"/api/medical-requests/{RequestId}/change-requests"));

        Assert.Equal(["approve", "reject"], view.GetProperty("allowedActions").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal("HR Manager", view.GetProperty("approval").GetProperty("steps")[0].GetProperty("approverLabel").GetString());
        Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal(["withdraw"], (await Json(await As(host, Requester).GetAsync($"/api/change-requests/{changeRequestId}")))
            .GetProperty("allowedActions").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal(HttpStatusCode.NotFound, (await As(host, Bystander).GetAsync($"/api/change-requests/{changeRequestId}")).StatusCode);
    }

    [Fact]
    public async Task AnotherClientsIds_AreNotFound()
    {
        await using var host = Start();
        var (changeRequestId, instanceId, version) = await SubmitAsync(host);
        var other = As(host, OtherClientUser, Permissions.MedicalRequestsCancel, Permissions.MedicalRequestsApprove);

        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/change-requests/{changeRequestId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"/api/medical-requests/{RequestId}/change-requests")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(other, HttpMethod.Post, $"/api/approvals/{instanceId}/steps/1/approve", new { version })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(other, HttpMethod.Post, $"/api/medical-requests/{RequestId}/change-requests", CancellationBody())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(other, HttpMethod.Post, $"/api/change-requests/{changeRequestId}/withdraw", new { version = 1 })).StatusCode);
        Assert.Empty((await Json(await other.GetAsync("/api/approvals/mine"))).GetProperty("pending").EnumerateArray());
    }

    [Fact]
    public async Task WithoutThePermissions_TheEndpointsRefuse_AndLogIt()
    {
        await using var host = Start();

        var noKind = await Send(As(host, Requester), HttpMethod.Post, $"/api/medical-requests/{RequestId}/change-requests", CancellationBody());
        var noView = await host.App.CreateClient().SignedInAs(Requester, Client).GetAsync("/api/approvals/mine");
        var anonymous = await host.App.CreateClient().GetAsync("/api/approvals/mine");

        Assert.Equal(HttpStatusCode.Forbidden, noKind.StatusCode);
        Assert.Contains(host.Log.Entries, e => e.Event == AccessEvents.AccessDenied && e.Detail!.Contains(Permissions.MedicalRequestsCancel, StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.Forbidden, noView.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Empty(host.World.ChangeRequests);
    }

    [Fact]
    public async Task TheReasonLists_AreServed_AndAnUnknownListIsNotFound()
    {
        await using var host = Start();

        var rejection = await Json(await As(host, HrManager).GetAsync("/api/change-reasons/rejection"));
        var reschedule = await Json(await As(host, HrManager).GetAsync("/api/change-reasons/reschedule"));
        var unknown = await As(host, HrManager).GetAsync("/api/change-reasons/1");

        Assert.Contains(rejection.GetProperty("items").EnumerateArray(), r => r.GetProperty("code").GetString() == "other" && r.GetProperty("requiresNote").GetBoolean());
        Assert.Equal([("crew-unavailable", false), ("other", true)],
            reschedule.GetProperty("items").EnumerateArray().Select(r => (r.GetProperty("code").GetString()!, r.GetProperty("requiresNote").GetBoolean())));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }
}
