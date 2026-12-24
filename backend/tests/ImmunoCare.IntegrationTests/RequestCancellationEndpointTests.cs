using System.Net;
using System.Text.Json;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.IntegrationTests.ChangeRequestWorld;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Cancel and Reopen, Module E1 (medical-request-actions.md, Part 2, decisions 13 to 16), over the real controllers,
/// handlers and preview: the impact, what a cancellation needs, its approval and rejection, and the reopening after it.
/// </summary>
public sealed partial class ChangeRequestEndpointTests
{
    private static object Cancelling(object payload, string? reasonCode = "deployment-changed", string? reasonText = null, bool submit = true) =>
        new { kind = "Cancellation", payload, reasonCode, reasonText, submit, requestVersion = RequestVersion };

    private static Task<HttpResponseMessage> Cancel(Host host, object body) =>
        Send(RequesterClient(host), HttpMethod.Post, $"/api/medical-requests/{RequestId}/change-requests", body);

    private static HttpClient Reopener(Host host) => As(host, Requester, Permissions.MedicalRequestsReopen, Permissions.MedicalRequestsCreate);

    private static Task<HttpResponseMessage> Reopen(HttpClient client, string? reasonCode = "cancelled-in-error", string? reasonText = null, int id = RequestId) =>
        Send(client, HttpMethod.Post, $"/api/medical-requests/{id}/reopen", new { reasonCode, reasonText, version = RequestVersion });

    private static async Task<string[]> FieldsWithErrors(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return [.. JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("errors").EnumerateObject().Select(e => e.Name).Order()];
    }

    /// <summary>Approves each level of the seeded policy in turn, and acknowledges it; the last answer.</summary>
    private static async Task<HttpResponseMessage> ApproveCancellation(Host host, int instanceId, uint version)
    {
        var first = await Json(await Decide(host, HrManager, instanceId, 1, "approve", new { version }));
        var second = await Json(await Decide(host, ManningManager, instanceId, 2, "approve", new { version = first.GetProperty("approvalVersion").GetUInt32() }));
        return await Decide(host, ClinicCoordinator, instanceId, 3, "acknowledge", new { version = second.GetProperty("approvalVersion").GetUInt32(), source = "Phone" });
    }

    [Fact]
    public async Task TheCancelPreview_ShowsTheImpact_TheDates_AndWhoApproves_WithoutAmounts()
    {
        await using var host = Start();

        var response = await Send(RequesterClient(host), HttpMethod.Post, $"/api/medical-requests/{RequestId}/cancel/preview");
        var preview = await Json(response);

        Assert.Equal(["clinic-schedule", "examination", "cost", "sla", "resources"], preview.GetProperty("checks").EnumerateArray().Select(c => c.GetProperty("key").GetString()));
        Assert.Equal(("2026-12-28", "2027-01-12"), (preview.GetProperty("earliestEffectiveDate").GetString(), preview.GetProperty("latestEffectiveDate").GetString()));
        Assert.Equal(
            [(1, "Approve", "HR Manager", 8, true), (2, "Approve", "Manning Manager", 8, true), (3, "Acknowledge", "Clinic Coordinator (internal)", 8, true)],
            preview.GetProperty("steps").EnumerateArray().Select(s => (
                s.GetProperty("level").GetInt32(), s.GetProperty("kind").GetString()!, s.GetProperty("approverLabel").GetString()!,
                s.GetProperty("dueWorkingHours").GetInt32(), s.GetProperty("hasApprover").GetBoolean())));
        Assert.False(preview.GetProperty("chargesMayApply").GetBoolean());
        Assert.False(preview.GetProperty("changePending").GetBoolean());

        // Without ViewCost, and with it as long as no cancellation charge exists, there is no amount anywhere.
        Assert.DoesNotContain("amount", preview.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PHP", preview.GetRawText(), StringComparison.Ordinal);
        Assert.Empty(host.World.ChangeRequests);
    }

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, ChangeRequestCodes.WrongStatus)]
    [InlineData(MedicalRequestStage.ForReview, ChangeRequestCodes.WrongStatus)]
    [InlineData(MedicalRequestStage.Completed, ChangeRequestCodes.RequestClosed)]
    [InlineData(MedicalRequestStage.Cancelled, ChangeRequestCodes.RequestClosed)]
    public async Task ACancellation_IsRefused_BeforeTheApproval_AndOnceTheResultsAreIn(MedicalRequestStage stage, string code)
    {
        await using var host = Start();
        host.World.SetStage(stage);

        var preview = await Send(RequesterClient(host), HttpMethod.Post, $"/api/medical-requests/{RequestId}/cancel/preview");
        var submitted = await Cancel(host, CancellationBody());

        Assert.Equal((HttpStatusCode.Conflict, code), (preview.StatusCode, await Code(preview)));
        Assert.Equal((HttpStatusCode.Conflict, code), (submitted.StatusCode, await Code(submitted)));
        Assert.Empty(host.World.ChangeRequests);
    }

    [Fact]
    public async Task ACancellation_NeedsAReason_ADateInRange_AndANoteForSomeReasons()
    {
        await using var host = Start();

        Assert.Equal(["effectiveDate", "reasonCode"], await FieldsWithErrors(await Cancel(host, Cancelling(new { }, reasonCode: null))));
        Assert.Equal(["reasonCode"], await FieldsWithErrors(await Cancel(host, Cancelling(new { effectiveDate = "2026-12-29" }, "no-such-reason"))));
        Assert.Equal(["effectiveDate"], await FieldsWithErrors(await Cancel(host, Cancelling(new { effectiveDate = "2026-12-27" }))));
        Assert.Equal(["effectiveDate"], await FieldsWithErrors(await Cancel(host, Cancelling(new { effectiveDate = "2027-01-13" }))));
        Assert.Equal(["reasonText"], await FieldsWithErrors(await Cancel(host, Cancelling(new { effectiveDate = "2026-12-29" }, "other"))));
        Assert.Equal(["reasonText"], await FieldsWithErrors(await Cancel(host, Cancelling(new { effectiveDate = "2026-12-29" }, CancelReason.MedicalReasonCode))));
        Assert.Empty(host.World.ChangeRequests);

        await Json(await Cancel(host, Cancelling(new { effectiveDate = "2027-01-12" })));
    }

    [Fact]
    public async Task OnceTheExaminationStarted_ItNeedsANote_AndTheChargesAcknowledged()
    {
        await using var host = Start();
        host.World.SetStage(MedicalRequestStage.InProgress);

        var preview = await Json(await Send(RequesterClient(host), HttpMethod.Post, $"/api/medical-requests/{RequestId}/cancel/preview"));
        Assert.True(preview.GetProperty("chargesMayApply").GetBoolean());
        Assert.Equal("warn", preview.GetProperty("checks")[1].GetProperty("status").GetString());
        Assert.Equal(["chargesAcknowledged", "reasonText"], await FieldsWithErrors(await Cancel(host, Cancelling(new { effectiveDate = "2026-12-28" }))));

        var change = await Json(await Cancel(host, Cancelling(new { effectiveDate = "2026-12-28", chargesAcknowledged = true }, reasonText: Secret)));
        var applied = await Json(await ApproveCancellation(host, change.GetProperty("approvalInstanceId").GetInt32(), change.GetProperty("approvalVersion").GetUInt32()));

        Assert.Equal("Applied", applied.GetProperty("status").GetString());
        var shown = await Json(await As(host, Requester).GetAsync($"/api/change-requests/{change.GetProperty("changeRequestId").GetInt32()}"));
        Assert.Equal("2026-12-28", shown.GetProperty("payload").GetProperty("effectiveDate").GetString());
        Assert.Equal(["pass", "warn", "warn", "pass", "pass"], shown.GetProperty("impact").EnumerateArray().Select(c => c.GetProperty("status").GetString()));
        var (cancellation, outbox) = Assert.Single(host.World.Cancellations);
        Assert.Equal((true, ClinicCoordinator, "deployment-changed"), (cancellation.Approved, cancellation.CancelledBy, cancellation.ReasonCode));
        Assert.Equal(("MedicalRequestCancelled", "InProgress"), (outbox.Type, JsonDocument.Parse(outbox.Payload).RootElement.GetProperty("fromStatus").GetString()));
        Assert.DoesNotContain(Secret, outbox.Payload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACheckInWhileItWaits_StopsTheLastStep_BecauseChargesWereNeverAcknowledged()
    {
        await using var host = Start();
        var (_, instanceId, version) = await SubmitAsync(host);
        host.World.SetStage(MedicalRequestStage.InProgress);

        var last = await ApproveCancellation(host, instanceId, version);

        Assert.Equal((HttpStatusCode.Conflict, ChangeRequestCodes.CannotApply), (last.StatusCode, await Code(last)));
        Assert.Empty(host.World.Cancellations);
    }

    [Fact]
    public async Task ARejectionAtLevel2_LeavesTheRequestUntouched()
    {
        await using var host = Start();
        var (changeId, instanceId, version) = await SubmitAsync(host);

        // The approver sees what it affects, without the permission the preview needs.
        var waiting = await Json(await As(host, HrManager).GetAsync($"/api/change-requests/{changeId}"));
        Assert.Equal(5, waiting.GetProperty("impact").GetArrayLength());
        var first = await Json(await Decide(host, HrManager, instanceId, 1, "approve", new { version }));

        var rejected = await Json(await Decide(host, ManningManager, instanceId, 2, "reject",
            new { version = first.GetProperty("approvalVersion").GetUInt32(), reasonCode = "information-missing" }));

        Assert.Equal("Rejected", rejected.GetProperty("status").GetString());
        var shown = await Json(await As(host, Requester).GetAsync($"/api/change-requests/{changeId}"));
        Assert.False(shown.TryGetProperty("impact", out _));
        Assert.Empty(host.World.Cancellations);
        Assert.Equal(MedicalRequestStage.Scheduled, host.World.Requests.Single(r => r.Id == RequestId).Stage);
    }

    [Fact]
    public async Task OnceCancelled_TheRequestTakesNoOtherChange_ButCanBeReopened_AsTheRequestersDraft()
    {
        await using var host = Start();
        var (_, instanceId, version) = await SubmitAsync(host);
        await Json(await ApproveCancellation(host, instanceId, version));

        // The closed-request guard.
        var again = await Cancel(host, CancellationBody());
        Assert.Equal((HttpStatusCode.Conflict, ChangeRequestCodes.RequestClosed), (again.StatusCode, await Code(again)));

        host.Clock.Now = ChangeRequestWorld.Start.AddDays(30);
        Assert.Equal(["reasonCode"], await FieldsWithErrors(await Reopen(Reopener(host), reasonCode: null)));
        Assert.Equal(["reasonText"], await FieldsWithErrors(await Reopen(Reopener(host), "other")));
        var change = await Json(await Reopen(Reopener(host), reasonText: Secret));
        Assert.Equal("PendingApproval", change.GetProperty("status").GetString());
        Assert.Empty(host.World.Reopened);

        // Approved after the limit: it was asked for in time.
        host.Clock.Now = ChangeRequestWorld.Start.AddDays(33);
        var approved = await Json(await Decide(host, HrManager, change.GetProperty("approvalInstanceId").GetInt32(), 1, "approve", new { version = change.GetProperty("approvalVersion").GetUInt32() }));

        Assert.Equal("Applied", approved.GetProperty("status").GetString());
        Assert.Equal((Requester, new DateOnly(2027, 1, 30)), Assert.Single(host.World.Reopened));
        Assert.Equal("MR-2026-000300", Assert.Single(host.World.Journal, e => e.Code == RequestEventCodes.RequestReopened).Parameters[EventParams.Number]);
        Assert.DoesNotContain(host.World.Journal, e => e.Parameters.Values.Any(v => v?.ToString()?.Contains(Secret, StringComparison.Ordinal) == true));
        var shown = (await Json(await As(host, Requester).GetAsync($"/api/change-requests/{change.GetProperty("changeRequestId").GetInt32()}"))).GetProperty("changes")[0];
        Assert.Equal(("reopenedAs", "300", "MR-2026-000300"),
            (shown.GetProperty("field").GetString(), shown.GetProperty("after").GetProperty("value").GetString(), shown.GetProperty("after").GetProperty("label").GetString()));

        host.Clock.Now = ChangeRequestWorld.Start.AddDays(5);
        var twice = await Reopen(Reopener(host));
        Assert.Equal((HttpStatusCode.Conflict, ChangeRequestCodes.AlreadyReopened), (twice.StatusCode, await Code(twice)));
    }

    [Fact]
    public async Task Reopening_IsRefused_AfterTheLimit_ForAnOpenRequest_AndWithoutBothPermissions()
    {
        await using var host = Start();
        var open = await Reopen(Reopener(host));
        host.World.SetStage(MedicalRequestStage.Cancelled);
        host.World.CancelledAt = ChangeRequestWorld.Start;

        var noCreate = await Reopen(As(host, Requester, Permissions.MedicalRequestsReopen));
        var noReopen = await Reopen(As(host, Requester, Permissions.MedicalRequestsCreate));
        var otherClient = await Reopen(As(host, OtherClientUser, Permissions.MedicalRequestsReopen, Permissions.MedicalRequestsCreate));
        host.Clock.Now = ChangeRequestWorld.Start.AddDays(31);
        var late = await Reopen(Reopener(host));

        Assert.Equal((HttpStatusCode.Conflict, ChangeRequestCodes.WrongStatus), (open.StatusCode, await Code(open)));
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.NotFound), (noCreate.StatusCode, noReopen.StatusCode, otherClient.StatusCode));
        Assert.Equal((HttpStatusCode.Conflict, ChangeRequestCodes.ReopenExpired), (late.StatusCode, await Code(late)));
        Assert.Empty(host.World.ChangeRequests);
    }

    [Fact]
    public async Task TheCancellationAndReopenReasons_AreServed()
    {
        await using var host = Start();

        var cancellation = await Json(await RequesterClient(host).GetAsync("/api/change-reasons/cancellation"));
        var reopen = await Json(await RequesterClient(host).GetAsync("/api/change-reasons/reopen"));

        Assert.Equal([CancelReason.MedicalReasonCode, CancelReason.OtherCode],
            cancellation.GetProperty("items").EnumerateArray().Where(r => r.GetProperty("requiresNote").GetBoolean()).Select(r => r.GetProperty("code").GetString()));
        Assert.Contains(reopen.GetProperty("items").EnumerateArray(), r => r.GetProperty("code").GetString() == "cancelled-in-error");
    }
}
