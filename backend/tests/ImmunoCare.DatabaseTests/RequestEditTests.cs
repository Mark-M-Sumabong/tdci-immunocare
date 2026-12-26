using System.Text.Json;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Edit after submission, Module B1 (medical-request-actions.md, Part 2, decisions 5 and 6), on PostgreSQL with the real
/// handler and store: what an edit writes (the row, version, journal, outbox and estimate), and that a refusal writes nothing.
/// </summary>
public sealed partial class RequestActionApprovalTests
{
    private async Task<ChangeRequestResult<ChangeRequestChange>> EditAsync(
        int requestId, string payload, string? reason = null, bool submit = true, uint? version = null, string? permission = null)
    {
        await using var scope = Demo(database.DemoUserId, permission ?? Permissions.MedicalRequestsEdit);
        return await Commands(scope).CreateAsync(
            requestId,
            new CreateChangeRequestInput("Edit", JsonDocument.Parse(payload).RootElement, null, reason, submit, version ?? await VersionAsync(requestId)),
            Guid.NewGuid().ToString(),
            CancellationToken.None);
    }

    private Task<string> LastVersionAsync(int id) => database.ScalarAsync<string>($"""
        SELECT "Major" || '.' || "Minor" || ' ' || "ChangeKey" || ' ' || "Fields" || ' ' || "ActorUserId" FROM "MedicalRequestVersions"
        WHERE "MedicalRequestId" = {id} ORDER BY "Major" DESC, "Minor" DESC LIMIT 1
        """);

    [DatabaseFact]
    public async Task AMinorEdit_IsAppliedAtOnce_WithItsVersion_JournalRow_OutboxAndNoApproval()
    {
        var id = await ApprovedRequestAsync(9);
        var target = await database.ScalarAsync<DateTime>($"""SELECT "TargetCompletionDate"::timestamp FROM "MedicalRequests" WHERE "Id" = {id}""");

        var edited = await EditAsync(id, $$"""{"priority":"Critical","remarks":"{{Secret}}"}""");

        Assert.Equal((ChangeRequestOutcome.Done, ChangeRequestStatus.Applied, null), (edited.Outcome, edited.Value!.Status, edited.Value.ApprovalInstanceId));
        Assert.Equal($"Approved/Critical/{Secret}", await database.ScalarAsync<string>(
            $"""SELECT "Stage" || '/' || "Priority" || '/' || "Remarks" FROM "MedicalRequests" WHERE "Id" = {id}"""));
        Assert.Equal(target, await database.ScalarAsync<DateTime>($"""SELECT "TargetCompletionDate"::timestamp FROM "MedicalRequests" WHERE "Id" = {id}"""));
        Assert.Equal($"1.1 edited priority,remarks {database.DemoUserId}", await LastVersionAsync(id));

        // One journal row, naming the fields and never their values; none in the change request category.
        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" = 'request.edited'"""));
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND ("Category" = 'Actions' OR "Parameters"::text LIKE '%{Secret}%')"""));
        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "OutboxMessages" WHERE "Type" = 'MedicalRequestEdited' AND ("Payload"::jsonb->>'requestId')::int = {id} AND "Payload"::text NOT LIKE '%{Secret}%'"""));
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "ApprovalInstances" WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id} AND "Reason" = 'CoverageChanged'"""));

        // The edit history refuses changes, even from the owner.
        Assert.Equal("42501", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequestDetailEdits" SET "ChangedFields" = 'remarks' WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal("42501", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""DELETE FROM "MedicalRequestDetailEdits" WHERE "MedicalRequestId" = {id}"""));

        // It was never a step in the process.
        await using var scope = Demo(database.DemoUserId);
        Assert.Empty((await scope.ServiceProvider.GetRequiredService<IProcessTrackingStore>().ReadAsync(id, CancellationToken.None))!.ChangeRequests!);
    }

    [DatabaseFact]
    public async Task AMaterialEdit_IsAppliedWhenApproved_WithTheFrozenPricesSplitAgain()
    {
        var id = await ApprovedRequestAsync(10);
        const string prices = """
            SELECT string_agg(i."ItemCode" || ':' || i."Price" || ':' || i."PriceListVersion", ',' ORDER BY i."Position")
            FROM "MedicalRequestCostEstimateItems" i JOIN "MedicalRequestCostEstimates" e ON e."Id" = i."EstimateId"
            """;
        var frozen = await database.ScalarAsync<string>($"""{prices} WHERE e."MedicalRequestId" = {id} AND e."Reason" = 'Approved'""");
        Assert.NotEmpty(frozen);

        EditPreviewView preview;
        await using (var scope = Demo(database.DemoUserId, Permissions.MedicalRequestsEdit, Permissions.MedicalRequestsViewCost))
        {
            preview = (await scope.ServiceProvider.GetRequiredService<IEditPreviews>().PreviewAsync(
                id, new EditPreviewInput(JsonDocument.Parse("""{"coverageType":"PartiallyCovered","companySharePercent":60}""").RootElement), CancellationToken.None)).Value!;
        }

        var submitted = await EditAsync(id, """{"priority":"Critical","coverageType":"PartiallyCovered","companySharePercent":60}""", Secret);
        Assert.Equal(ChangeRequestStatus.PendingApproval, submitted.Value!.Status);
        Assert.Equal("Urgent/CompanyCovered", await database.ScalarAsync<string>($"""SELECT "Priority" || '/' || "CoverageType" FROM "MedicalRequests" WHERE "Id" = {id}"""));
        Assert.Equal((ChangeRequestOutcome.Conflict, ChangeRequestConflicts.ChangePending), await OutcomeAsync(EditAsync(id, """{"priority":"Standard"}""")));

        // The request page links to it while it waits, and not after.
        async Task<ChangeRequestKind?> PendingChange()
        {
            await using var scope = Demo(database.DemoUserId);
            return (await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>().FindAsync(id, new RequestScopeViewer(database.DemoUserId, false, false, false, []), CancellationToken.None))!.PendingChange;
        }

        Assert.Equal(ChangeRequestKind.Edit, await PendingChange());
        var instanceId = submitted.Value.ApprovalInstanceId!.Value;
        var approved = await DecideAsync(hrManagerId, instanceId, 1, ApprovalDecisionKind.Approved, new(await InstanceVersionAsync(instanceId)));

        Assert.Equal((ChangeRequestOutcome.Done, ChangeRequestStatus.Applied), (approved.Outcome, approved.Value!.Status));
        Assert.Null(await PendingChange());
        Assert.Equal("Approved/Critical/PartiallyCovered/60", await database.ScalarAsync<string>(
            $"""SELECT "Stage" || '/' || "Priority" || '/' || "CoverageType" || '/' || "CompanySharePercent" FROM "MedicalRequests" WHERE "Id" = {id}"""));
        Assert.Equal($"1.1 coverage-changed priority,coverageType,companySharePercent {hrManagerId}", await LastVersionAsync(id));

        // One current estimate: the same prices, frozen, split as the preview said.
        Assert.Equal("CoverageChanged", await database.ScalarAsync<string>(
            $"""SELECT string_agg("Reason", ',') FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id} AND "IsCurrent" AND "FrozenAt" IS NOT NULL"""));
        Assert.Equal(frozen, await database.ScalarAsync<string>($"""{prices} WHERE e."MedicalRequestId" = {id} AND e."IsCurrent" """));
        Assert.Equal(preview.Estimate!.After.Company.Amount + "/" + preview.Estimate.After.Crew.Amount, await database.ScalarAsync<string>(
            $"""SELECT "CompanyTotal" || '/' || "CrewTotal" FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id} AND "IsCurrent" """));

        // Submitted, approved, applied; the edit and the estimate under their own categories; never the justification.
        Assert.Equal("change-request.applied,change-request.step-approved,change-request.submitted,request.edited", await database.ScalarAsync<string>($"""
            SELECT string_agg("ActionCode", ',' ORDER BY "ActionCode") FROM "MedicalRequestEvents"
            WHERE "MedicalRequestId" = {id} AND ("Category" = 'Actions' OR "ActionCode" = 'request.edited')
            """));
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "Parameters"::text LIKE '%{Secret}%'"""));
    }

    private static async Task<(ChangeRequestOutcome, string?)> OutcomeAsync(Task<ChangeRequestResult<ChangeRequestChange>> result) => ((await result).Outcome, (await result).Code);

    [DatabaseFact]
    public async Task BeforeApproval_ACoverageEditAppliesAtOnce_AndTheApprovalStillPricesAndFreezes()
    {
        var id = await SubmittedRequestAsync(11);

        Assert.Equal(ChangeRequestStatus.Applied, (await EditAsync(id, """{"coverageType":"SelfPay"}""", permission: Permissions.MedicalRequestsCreate)).Value!.Status);

        Assert.Equal($"1.1 coverage-changed coverageType {database.DemoUserId}", await LastVersionAsync(id));
        Assert.Equal(1L, await CountAsync($"""
            SELECT count(*) FROM "MedicalRequestCostEstimates"
            WHERE "MedicalRequestId" = {id} AND "IsCurrent" AND "Reason" = 'CoverageChanged' AND "FrozenAt" IS NULL AND "CompanyTotal" = 0
            """));

        await database.VerifyDocumentsAsync(id, medicalOfficerId);
        await using var scope = Demo(medicalOfficerId, Permissions.MedicalRequestsApprove);
        var approved = await Decisions(scope.ServiceProvider).ApproveAsync(id, new ApproveInput(await VersionAsync(id), null), Guid.NewGuid().ToString(), CancellationToken.None);
        Assert.Equal(DecideOutcome.Decided, approved.Outcome);
        Assert.Equal("Approved SelfPay", await database.ScalarAsync<string>(
            $"""SELECT "Reason" || ' ' || "CoverageType" FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id} AND "IsCurrent" AND "FrozenAt" IS NOT NULL"""));
    }

    [DatabaseFact]
    public async Task ARefusedEdit_WritesNothing_AndADraftNeverSubmittedCanBeWithdrawn()
    {
        var id = await ApprovedRequestAsync(12);
        var version = await VersionAsync(id);
        var otherCrewDeployment = await database.ScalarAsync<int>($"""
            SELECT min("Id") FROM "CrewDeployments" WHERE "ClientId" = {database.DemoClientId} AND "CrewMemberId" <> {crewMemberId}
            """);

        Assert.Equal((ChangeRequestOutcome.Conflict, ChangeRequestCodes.StaleVersion), await OutcomeAsync(EditAsync(id, """{"priority":"Critical"}""", version: version + 1)));
        Assert.Equal(["deploymentId"], (await EditAsync(id, $$"""{"deploymentId":{{otherCrewDeployment}}}""")).Errors!.Keys);
        Assert.Equal(["clinicId"], (await EditAsync(id, """{"clinicId":1}""")).Errors!.Keys);
        Assert.Equal(["reasonText"], (await EditAsync(id, """{"coverageType":"SelfPay"}""")).Errors!.Keys);
        Assert.Equal(version, await VersionAsync(id));
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "ChangeRequests" WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestDetailEdits" WHERE "MedicalRequestId" = {id}"""));

        var draft = (await EditAsync(id, """{"coverageType":"SelfPay"}""", submit: false)).Value!;
        await using (var scope = Demo(database.DemoUserId, Permissions.MedicalRequestsEdit))
        {
            var withdrawn = await Commands(scope).WithdrawAsync(draft.ChangeRequestId, new WithdrawChangeRequestInput(draft.Version), CancellationToken.None);
            Assert.Equal((ChangeRequestOutcome.Done, ChangeRequestStatus.Withdrawn), (withdrawn.Outcome, withdrawn.Value!.Status));
        }

        Assert.Equal(version, await VersionAsync(id));

        // The database still refuses what no command does: another kind applied without an approval, or a submitted "draft".
        Assert.NotNull(await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString,
            $"""UPDATE "ChangeRequests" SET "Status" = 'Applied', "Kind" = 'Cancellation', "SubmittedAt" = now(), "SubmittedBy" = {database.DemoUserId} WHERE "Id" = {draft.ChangeRequestId}"""));
        Assert.NotNull(await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString,
            $"""UPDATE "ChangeRequests" SET "Status" = 'PendingApproval' WHERE "Id" = {draft.ChangeRequestId}"""));
    }
}
