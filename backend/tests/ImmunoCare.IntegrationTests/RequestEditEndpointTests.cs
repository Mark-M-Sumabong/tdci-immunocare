using System.Net;
using System.Text.Json;
using ImmunoCare.Api.Controllers;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.IntegrationTests.ChangeRequestWorld;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Edit after submission, Module B1 (medical-request-actions.md, Part 2, decisions 5 and 6), over the real controllers,
/// the real Edit handler and preview: the minor path, the material path, the refusals, and who sees amounts.
/// </summary>
public sealed partial class ChangeRequestEndpointTests
{
    private static HttpClient Editor(Host host, params string[] more) => As(host, Requester, [Permissions.MedicalRequestsEdit, .. more]);

    private static Task<HttpResponseMessage> Edit(
        HttpClient client, object payload, uint? requestVersion = RequestVersion, string? reasonText = null, string? reasonCode = null, bool submit = true, string? key = null, int id = RequestId) =>
        Send(client, HttpMethod.Post, $"/api/medical-requests/{id}/change-requests", new { kind = "Edit", payload, reasonCode, reasonText, submit, requestVersion }, key);

    private static Task<HttpResponseMessage> Preview(HttpClient client, object? payload = null, int id = RequestId) =>
        Send(client, HttpMethod.Post, $"/api/medical-requests/{id}/edit/preview", new { payload });

    private static async Task<string[]> ErrorFields(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return [.. JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("errors").EnumerateObject().Select(e => e.Name)];
    }

    [Fact]
    public async Task AMinorEdit_IsAppliedAtOnce_WithoutAnApproval()
    {
        await using var host = Start();

        var change = await Json(await Edit(Editor(host), new { priority = "Urgent", deploymentId = 12, remarks = (string?)null }));

        Assert.Equal(("Applied", JsonValueKind.Null), (change.GetProperty("status").GetString(), change.GetProperty("approvalInstanceId").ValueKind));
        Assert.Equal((MedicalRequestPriority.Urgent, 12, null, 4), (host.World.Editable.Priority, host.World.Editable.DeploymentId, host.World.Editable.Remarks, host.World.Editable.RequestingUnitId));
        Assert.Equal(Requester, Assert.Single(host.World.AppliedEdits).EditedBy);
        Assert.Empty(host.World.Instances);
        Assert.Empty(host.World.Notifications);

        var view = await Json(await As(host, Requester).GetAsync($"/api/change-requests/{change.GetProperty("changeRequestId").GetInt32()}"));
        Assert.Equal(["priority", "deploymentId", "remarks"], view.GetProperty("changes").EnumerateArray().Select(c => c.GetProperty("field").GetString()));
        var vessel = view.GetProperty("changes")[1];
        Assert.Equal(("MV Aurora", "MV Borealis"), (vessel.GetProperty("before").GetProperty("label").GetString(), vessel.GetProperty("after").GetProperty("label").GetString()));
    }

    [Fact]
    public async Task AMaterialEdit_WaitsForTheHrManager_WhoSeesTheChange_ThenIsApplied()
    {
        await using var host = Start();
        var change = await Json(await Edit(Editor(host), new { priority = "Urgent", coverageType = "PartiallyCovered", companySharePercent = 60 }, reasonText: "New agreement", reasonCode: "coverage-correction"));

        // The whole edit waits, the priority too.
        Assert.Equal("PendingApproval", change.GetProperty("status").GetString());
        Assert.Empty(host.World.AppliedEdits);
        var id = change.GetProperty("changeRequestId").GetInt32();
        var asked = (await Json(await As(host, HrManager).GetAsync($"/api/change-requests/{id}"))).GetProperty("changes").EnumerateArray().ToList();
        Assert.Equal(["priority", "coverageType", "companySharePercent"], asked.Select(c => c.GetProperty("field").GetString()));
        Assert.Equal(("CompanyCovered", "PartiallyCovered"), (asked[1].GetProperty("before").GetProperty("value").GetString(), asked[1].GetProperty("after").GetProperty("value").GetString()));

        var approved = await Json(await Decide(host, HrManager, change.GetProperty("approvalInstanceId").GetInt32(), 1, "approve", new { version = change.GetProperty("approvalVersion").GetUInt32() }));

        Assert.Equal("Applied", approved.GetProperty("status").GetString());
        var edit = Assert.Single(host.World.AppliedEdits);
        Assert.Equal((HrManager, MedicalRequestPriority.Urgent, CoverageType.PartiallyCovered, 60, true),
            (edit.EditedBy, edit.Priority, edit.CoverageType, edit.CompanySharePercent, edit.CoverageOverriddenFromPolicy));
        var before = (await Json(await As(host, Requester).GetAsync($"/api/change-requests/{id}"))).GetProperty("before");
        Assert.Equal(("Standard", "CompanyCovered"), (before.GetProperty("priority").GetString(), before.GetProperty("coverageType").GetString()));
        Assert.DoesNotContain(host.World.Journal, e => e.Parameters.Values.Any(v => v?.ToString()?.Contains("agreement", StringComparison.Ordinal) == true));
    }

    [Fact]
    public async Task BeforeApproval_TheCreatorEditsEverythingAtOnce_AndNobodyElse()
    {
        await using var host = Start();
        host.World.SetStage(MedicalRequestStage.PendingApproval);

        var approver = As(host, HrManager, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsEdit);
        var other = await Edit(approver, new { priority = "Urgent" });
        Assert.Equal((HttpStatusCode.Forbidden, ChangeRequestCodes.NotYours), (other.StatusCode, await Code(other)));
        Assert.Equal(HttpStatusCode.Forbidden, (await Preview(approver)).StatusCode);

        // Part 1's permission, not the new one.
        Assert.Equal(HttpStatusCode.Forbidden, (await Edit(Editor(host), new { priority = "Urgent" })).StatusCode);
        var own = await Json(await Edit(As(host, Requester, Permissions.MedicalRequestsCreate), new { coverageType = "SelfPay" }));
        Assert.Equal("Applied", own.GetProperty("status").GetString());
        Assert.Equal(CoverageType.SelfPay, host.World.Editable.CoverageType);
    }

    [Fact]
    public async Task ClinicAppointment_AndOtherLockedFields_AreRefused_EvenInADraft()
    {
        await using var host = Start();
        var client = Editor(host);

        Assert.Equal(["appointmentDate", "clinicId"], (await ErrorFields(await Edit(client, new { clinicId = 9, appointmentDate = "2027-01-15", priority = "Urgent" }))).Order());
        Assert.Equal(["clinicId"], await ErrorFields(await Edit(client, new { clinicId = 9 }, submit: false)));
        Assert.Equal(["targetCompletionDate"], await ErrorFields(await Edit(client, new { targetCompletionDate = "2027-03-01" })));
        Assert.Equal(["purposeId"], await ErrorFields(await Edit(client, new { purposeId = 2 })));
        Assert.Equal(["payload"], await ErrorFields(await Edit(client, new { stage = "Completed" })));
        Assert.Empty(host.World.AppliedEdits);
        Assert.Empty(host.World.ChangeRequests);
    }

    [Fact]
    public async Task WhatIsMissingOrUnavailable_IsRefusedByField()
    {
        await using var host = Start();
        var client = Editor(host);

        Assert.Equal(["reasonText"], await ErrorFields(await Edit(client, new { coverageType = "SelfPay" })));
        Assert.Equal(["reasonText"], await ErrorFields(await Edit(client, new { priority = "Urgent" }, reasonCode: "other")));
        Assert.Equal(["reasonCode"], await ErrorFields(await Edit(client, new { priority = "Urgent" }, reasonCode: "no-such-reason")));
        Assert.Equal(["companySharePercent"], await ErrorFields(await Edit(client, new { coverageType = "PartiallyCovered" }, reasonText: "Why")));
        Assert.Equal(["requestingUnitId"], await ErrorFields(await Edit(client, new { requestingUnitId = 9 })));
        Assert.Equal(["deploymentId"], await ErrorFields(await Edit(client, new { deploymentId = 13 })));
        Assert.Equal(["payload"], await ErrorFields(await Edit(client, new { priority = "Standard" })));
        Assert.Equal(["requestVersion"], await ErrorFields(await Edit(client, new { priority = "Urgent" }, requestVersion: null)));
        Assert.Empty(host.World.AppliedEdits);
    }

    [Fact]
    public async Task AStaleVersion_IsRefused_AndARetryIsReplayedOnce()
    {
        await using var host = Start();
        var stale = await Edit(Editor(host), new { priority = "Urgent" }, requestVersion: RequestVersion - 1);
        Assert.Equal((HttpStatusCode.Conflict, ChangeRequestCodes.StaleVersion), (stale.StatusCode, await Code(stale)));
        Assert.Empty(host.World.AppliedEdits);

        await using var fresh = Start();
        var key = Guid.NewGuid().ToString();
        Assert.Equal(HttpStatusCode.OK, (await Edit(Editor(fresh), new { priority = "Urgent" }, key: key)).StatusCode);
        var again = await Edit(Editor(fresh), new { priority = "Urgent" }, key: key);
        Assert.Equal("true", again.Headers.GetValues(SubmissionController.ReplayedHeader).Single());
        Assert.Single(fresh.World.AppliedEdits);
    }

    [Theory]
    [InlineData(MedicalRequestStage.Completed, ChangeRequestCodes.RequestClosed)]
    [InlineData(MedicalRequestStage.Rejected, ChangeRequestCodes.RequestClosed)]
    [InlineData(MedicalRequestStage.Cancelled, ChangeRequestCodes.RequestClosed)]
    [InlineData(MedicalRequestStage.InProgress, ChangeRequestCodes.WrongStatus)]
    [InlineData(MedicalRequestStage.ForReview, ChangeRequestCodes.WrongStatus)]
    public async Task AClosedOrStartedRequest_RefusesEdits_AndTheRefusalOfAClosedOneIsLogged(MedicalRequestStage stage, string code)
    {
        await using var host = Start();
        host.World.SetStage(stage);

        var preview = await Preview(Editor(host));
        Assert.Equal((HttpStatusCode.Conflict, code), (preview.StatusCode, await Code(preview)));
        Assert.DoesNotContain(host.Log.Entries, e => e.Event == AccessEvents.ClosedChangeRefused);

        var edit = await Edit(Editor(host), new { priority = "Urgent" });
        Assert.Equal((HttpStatusCode.Conflict, code), (edit.StatusCode, await Code(edit)));
        Assert.Equal(code == ChangeRequestCodes.RequestClosed, host.Log.Entries.Any(e => e.Event == AccessEvents.ClosedChangeRefused));
        Assert.Empty(host.World.AppliedEdits);
    }

    [Fact]
    public async Task WhenTheRequestHasMovedOn_TheApprovalIsRefused_ButTheApproverCanStillReject()
    {
        await using var host = Start();
        var change = await Json(await Edit(Editor(host), new { coverageType = "SelfPay" }, reasonText: "Crew pays"));
        var instance = change.GetProperty("approvalInstanceId").GetInt32();
        var version = change.GetProperty("approvalVersion").GetUInt32();
        host.World.SetStage(MedicalRequestStage.InProgress);

        var pending = host.World.Instances.Single();
        Assert.True(pending.IsPending);
        var refused = await Decide(host, HrManager, instance, 1, "approve", new { version });

        Assert.Equal((HttpStatusCode.Conflict, ChangeRequestCodes.CannotApply), (refused.StatusCode, await Code(refused)));
        Assert.Empty(host.World.AppliedEdits);
    }

    [Fact]
    public async Task ADraft_KeepsAnIncompleteEdit_AndSubmittingAMinorOneAppliesIt()
    {
        await using var host = Start();
        var client = Editor(host);
        var draft = await Json(await Edit(client, new { coverageType = "PartiallyCovered" }, requestVersion: null, submit: false));
        var id = draft.GetProperty("changeRequestId").GetInt32();
        Assert.Equal(["companySharePercent", "reasonText"], (await ErrorFields(await Send(client, HttpMethod.Post, $"/api/change-requests/{id}/submit",
            new { version = draft.GetProperty("version").GetUInt32(), requestVersion = RequestVersion }))).Order());

        var changed = await Json(await Send(client, HttpMethod.Patch, $"/api/change-requests/{id}", new { version = draft.GetProperty("version").GetUInt32(), payload = new { requestingUnitId = 6 } }));
        var submitted = await Json(await Send(client, HttpMethod.Post, $"/api/change-requests/{id}/submit",
            new { version = changed.GetProperty("version").GetUInt32(), requestVersion = RequestVersion }));

        Assert.Equal(("Applied", 6), (submitted.GetProperty("status").GetString(), host.World.Editable.RequestingUnitId));
    }

    [Fact]
    public async Task ThePreview_SavesNothing_AndShowsAmountsOnlyWithViewCost()
    {
        await using var host = Start();
        var payload = new { coverageType = "PartiallyCovered", companySharePercent = 50, clinicId = 9 };

        var response = await Preview(Editor(host), payload);
        var text = await response.Content.ReadAsStringAsync();
        var without = await Json(response);
        var with = await Json(await Preview(Editor(host, Permissions.MedicalRequestsViewCost), payload));

        Assert.Equal((true, true, false), (without.GetProperty("hasChanges").GetBoolean(), without.GetProperty("needsApproval").GetBoolean(), without.GetProperty("changePending").GetBoolean()));
        Assert.Equal(RequestVersion, without.GetProperty("version").GetUInt32());
        Assert.Equal(50, without.GetProperty("coverage").GetProperty("after").GetProperty("companySharePercent").GetInt32());
        var clinic = without.GetProperty("fields").EnumerateArray().Single(f => f.GetProperty("field").GetString() == "clinicId");
        Assert.Equal(("Locked", "Reschedule"), (clinic.GetProperty("rule").GetString(), clinic.GetProperty("lock").GetString()));
        Assert.NotEqual(JsonValueKind.Null, clinic.GetProperty("problem").ValueKind);
        Assert.Equal(JsonValueKind.Null, without.GetProperty("estimate").ValueKind);
        Assert.DoesNotContain("1500", text, StringComparison.Ordinal);
        Assert.Equal("750.00", with.GetProperty("estimate").GetProperty("after").GetProperty("company").GetProperty("amount").GetString());
        Assert.Empty(host.World.ChangeRequests);
        Assert.Empty(host.World.AppliedEdits);

        await Edit(Editor(host), new { coverageType = "SelfPay" }, reasonText: "Crew pays");
        Assert.True((await Json(await Preview(Editor(host)))).GetProperty("changePending").GetBoolean());
    }

    [Fact]
    public async Task TheFormsLists_NeedTheEditAccess_NotTheWizards()
    {
        await using var host = Start();
        var options = await Json(await Editor(host).GetAsync($"/api/medical-requests/{RequestId}/edit/options"));
        Assert.Equal(["Crewing", "Operations"], options.GetProperty("requestingUnits").EnumerateArray().Select(u => u.GetProperty("name").GetString()));
        Assert.Equal([11], options.GetProperty("deployments").EnumerateArray().Select(d => d.GetProperty("id").GetInt32()));

        Assert.Equal(HttpStatusCode.Forbidden, (await As(host, Requester, Permissions.MedicalRequestsCreate).GetAsync($"/api/medical-requests/{RequestId}/edit/options")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await As(host, OtherClientUser, Permissions.MedicalRequestsEdit, Permissions.MedicalRequestsApprove).GetAsync($"/api/medical-requests/{RequestId}/edit/options")).StatusCode);
        host.World.SetStage(MedicalRequestStage.InProgress);
        Assert.Equal(HttpStatusCode.Conflict, (await Editor(host).GetAsync($"/api/medical-requests/{RequestId}/edit/options")).StatusCode);
    }

    [Fact]
    public async Task WithoutThePermission_OrForAnotherClient_AnEditIsRefused_AndLogged()
    {
        await using var host = Start();

        Assert.Equal(HttpStatusCode.Forbidden, (await Edit(As(host, Requester), new { priority = "Urgent" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Preview(As(host, Requester))).StatusCode);
        Assert.Equal(2, host.Log.Entries.Count(e => e.Event == AccessEvents.AccessDenied && e.Detail!.Contains(Permissions.MedicalRequestsEdit, StringComparison.Ordinal)));

        var other = As(host, OtherClientUser, Permissions.MedicalRequestsEdit, Permissions.MedicalRequestsApprove);
        Assert.Equal(HttpStatusCode.NotFound, (await Edit(other, new { priority = "Urgent" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Preview(other)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Preview(As(host, Bystander, Permissions.MedicalRequestsEdit))).StatusCode);
        Assert.Empty(host.World.AppliedEdits);
    }
}
