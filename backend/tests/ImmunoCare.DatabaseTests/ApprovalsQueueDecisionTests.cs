using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Deciding from the Approvals queue (medical-request-actions.md, Part 3, Module A2) on requests submitted through the
/// wizard: the summary, bulk decisions with their history and outbox, two approvers at once, and a change step in the queue.
/// </summary>
public sealed partial class RequestActionApprovalTests
{
    private int vesselId;

    /// <summary>A submitted request that passes the whole checklist: with a planned deployment and verified documents.</summary>
    private async Task<int> ReadyRequestAsync(int weeks)
    {
        var id = await SubmittedRequestAsync(weeks);
        await database.VerifyDocumentsAsync(id, medicalOfficerId);
        if (vesselId == 0)
        {
            vesselId = await database.ScalarAsync<int>($"""SELECT min("Id") FROM "Vessels" WHERE "ClientId" = {database.DemoClientId}""");
        }

        var deployment = await database.ScalarAsync<int>($"""
            INSERT INTO "CrewDeployments" ("ClientId", "CrewMemberId", "VesselId", "JoiningDate", "Status", "Position", "CreatedAt")
            VALUES ({database.DemoClientId}, {crewMemberId}, {vesselId}, DATE '2040-01-01', 'Planned', 'Able Seaman', now()) RETURNING "Id"
            """);
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "MedicalRequests" SET "DeploymentId" = {deployment} WHERE "Id" = {id}"""));
        return id;
    }

    private async Task<BulkDecisionView> BulkAsync(int userId, string action, string? reason, string key, params (int Id, uint Version)[] items)
    {
        await using var scope = Demo(userId, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsBulkApprove);
        var answer = await scope.ServiceProvider.GetRequiredService<IBulkDecisions>().DecideAsync(
            new BulkDecisionInput(action, [.. items.Select(i => new BulkDecisionItem(i.Id, i.Version))], reason), key, CancellationToken.None);
        return answer.View ?? throw new InvalidOperationException(string.Join("; ", answer.Errors!.SelectMany(e => e.Value)));
    }

    private async Task<ApprovalSummaryAnswer> SummaryAsync(int userId, int id, params string[] permissions)
    {
        await using var scope = Demo(userId, [Permissions.MedicalRequestsApprove, .. permissions]);
        return await scope.ServiceProvider.GetRequiredService<IApprovalSummaries>().GetAsync(id, CancellationToken.None);
    }

    [DatabaseFact]
    public async Task TheSummary_ReadsThePassingWarningAndFailingRequest()
    {
        await UseFreeCrewMemberAsync();
        var id = await ReadyRequestAsync(21);
        async Task<(SuggestedDecision, ApprovalRisk, string)> Suggested()
        {
            var suggestion = (await SummaryAsync(medicalOfficerId, id)).View!.Suggestion;
            return (suggestion.Decision, suggestion.Risk, string.Join(",", suggestion.Reasons));
        }

        Assert.Equal((SuggestedDecision.Approve, ApprovalRisk.Low, ""), await Suggested());
        Assert.Equal(await VersionAsync(id), (await SummaryAsync(medicalOfficerId, id)).View!.Version);

        await Sql($"""UPDATE "MedicalRequests" SET "DeploymentId" = NULL WHERE "Id" = {id}""");
        Assert.Equal((SuggestedDecision.Review, ApprovalRisk.Medium, "request-information"), await Suggested());

        await Sql($"""UPDATE "MedicalRequestAttachments" SET "VerificationStatus" = 'PendingReview', "ReviewedBy" = NULL, "ReviewedAt" = NULL WHERE "MedicalRequestId" = {id}""");
        Assert.Equal((SuggestedDecision.Review, ApprovalRisk.Medium, "request-information,documents"), await Suggested());

        await Sql($"""UPDATE "MedicalRequests" SET "AppointmentDate" = DATE '2026-01-05' WHERE "Id" = {id}""");
        Assert.Equal((SuggestedDecision.Review, ApprovalRisk.High, "appointment,request-information,documents"), await Suggested());

        // Its submitter gets no suggestion, and the check that tells an outcome needs its permission.
        Assert.Equal((ApprovalSummaryOutcome.NotForViewer, DecisionCodes.OwnRequest), await Own());
        Assert.Contains((await SummaryAsync(medicalOfficerId, id, Permissions.MedicalRequestsViewClearance)).View!.Checks, c => c.Key == ApprovalCheckKeys.MedicalDue);
        Assert.DoesNotContain((await SummaryAsync(medicalOfficerId, id)).View!.Checks, c => c.Key == ApprovalCheckKeys.MedicalDue);

        await using var scope = Demo(medicalOfficerId, Permissions.MedicalRequestsApprove);
        var info = (await scope.ServiceProvider.GetRequiredService<IApprovalSummaries>().InfoAsync(id, CancellationToken.None))!.View;
        Assert.Equal((ApprovalItemStatus.Pending, false), (info.Status, info.OwnRequest));
        Assert.Contains("Medical Officer", info.ApproverRoles);
        Assert.DoesNotContain("Administrator", info.ApproverRoles);

        async Task Sql(string sql) => Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, sql));
        async Task<(ApprovalSummaryOutcome, string?)> Own()
        {
            var answer = await SummaryAsync(database.DemoUserId, id);
            return (answer.Outcome, answer.Code);
        }
    }

    [DatabaseFact]
    public async Task BulkApprove_DecidesTheEligible_SkipsTheRest_AndEachHasItsOwnHistoryAndEvent()
    {
        await UseFreeCrewMemberAsync();
        var first = await ReadyRequestAsync(22);
        await UseFreeCrewMemberAsync();
        var second = await ReadyRequestAsync(23);
        await UseFreeCrewMemberAsync();
        var unverified = await SubmittedRequestAsync(24);
        var items = new[] { (first, await VersionAsync(first)), (unverified, await VersionAsync(unverified)), (second, await VersionAsync(second)), (int.MaxValue, 1u) };
        var key = Guid.NewGuid().ToString();

        var view = await BulkAsync(medicalOfficerId, "approve", null, key, items);

        Assert.Equal(
            [(first, BulkItemOutcome.Decided, null), (unverified, BulkItemOutcome.Skipped, BulkCodes.ChecklistNotPassed),
                (second, BulkItemOutcome.Decided, null), (int.MaxValue, BulkItemOutcome.Failed, BulkCodes.NotFound)],
            view.Results.Select(r => (r.RequestId, r.Outcome, r.Code)));
        Assert.Equal(new BulkCounts(2, 1, 1), view.Counts);
        Assert.Equal("PendingApproval", await StageAsync(unverified));

        // The same action again finds its decisions.
        Assert.Equal(new BulkCounts(2, 1, 1), (await BulkAsync(medicalOfficerId, "approve", null, key, items)).Counts);
        foreach (var id in new[] { first, second })
        {
            Assert.Equal("Approved", await StageAsync(id));
            Assert.Equal(1L, await CountAsync($"""
                SELECT count(*) FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id} AND "ToStatus" = 'Approved' AND "ChangedBy" = {medicalOfficerId}
                """));
            Assert.Equal(1L, await CountAsync($"""
                SELECT count(*) FROM "OutboxMessages" WHERE "Type" = 'MedicalRequestApproved' AND ("Payload"->>'requestId')::int = {id}
                """));
            Assert.Equal(1L, await CountAsync($"""
                SELECT count(*) FROM "AuditLogs" WHERE "EntityType" = 'MedicalRequests' AND "EntityId" = {id} AND "Changes" ? 'Stage' AND "UserId" = {medicalOfficerId}
                """));
        }
    }

    [DatabaseFact]
    public async Task BulkReject_GivesEachTheReason_AndNeverTheUsersOwn()
    {
        var id = await SubmittedRequestAsync(25);
        var version = await VersionAsync(id);
        var own = await BulkAsync(database.DemoUserId, "reject", "Wrong purpose.", Guid.NewGuid().ToString(), (id, version));
        Assert.Equal((BulkItemOutcome.Skipped, DecisionCodes.OwnRequest), (own.Results[0].Outcome, own.Results[0].Code));

        Assert.Equal(1, (await BulkAsync(medicalOfficerId, "reject", "Wrong purpose.", Guid.NewGuid().ToString(), (id, version))).Counts.Decided);
        Assert.Equal("Wrong purpose.", await database.ScalarAsync<string>(
            $"""SELECT "Note" FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id} AND "ToStatus" = 'Rejected'"""));

        // Too late: whose decision it was, in bulk and singly (X-17).
        var name = await database.ScalarAsync<string>($"""SELECT "DisplayName" FROM "Users" WHERE "Id" = {medicalOfficerId}""");
        var late = (await BulkAsync(hrManagerId, "reject", "No.", Guid.NewGuid().ToString(), (id, version))).Results[0];
        Assert.Equal((BulkItemOutcome.Failed, BulkCodes.AlreadyDecided, name), (late.Outcome, late.Code, late.DecidedBy));
        await using var scope = Demo(hrManagerId, Permissions.MedicalRequestsApprove);
        var single = await Decisions(scope.ServiceProvider).ApproveAsync(id, new ApproveInput(version, null), Guid.NewGuid().ToString(), CancellationToken.None);
        Assert.Equal((DecideOutcome.NotPendingApproval, name), (single.Outcome, single.Earlier!.DecidedByName));
    }

    [DatabaseFact]
    public async Task TwoApproversAtOnce_MakeOneDecision()
    {
        await UseFreeCrewMemberAsync();
        var id = await ReadyRequestAsync(26);
        var version = await VersionAsync(id);
        granted.Set([Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove]);
        async Task<BulkItemResult> Decide(int userId, string action)
        {
            await using var scope = TestDatabase.Request(services, database.DemoClientId, userId);
            var answer = await scope.ServiceProvider.GetRequiredService<IBulkDecisions>().DecideAsync(
                new BulkDecisionInput(action, [new BulkDecisionItem(id, version)], "No."), Guid.NewGuid().ToString(), CancellationToken.None);
            return answer.View!.Results[0];
        }

        var results = await Task.WhenAll(
            Decide(medicalOfficerId, "approve"), Decide(hrManagerId, "reject"), Decide(manningManagerId, "approve"), Decide(operationsHeadId, "reject"));

        Assert.Single(results, r => r.Outcome == BulkItemOutcome.Decided);
        Assert.Equal(3, results.Count(r => r.Outcome == BulkItemOutcome.Failed && r.Code is BulkCodes.AlreadyDecided or DecisionCodes.StaleVersion));
        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id} AND "FromStatus" = 'PendingApproval'"""));
    }

    [DatabaseFact]
    public async Task AChangeStep_IsInItsApproversQueue_AndNobodyElses()
    {
        var id = await ApprovedRequestAsync(27);
        var instance = (await SubmitCancellationAsync(id)).ApprovalInstanceId!.Value;
        var number = await database.ScalarAsync<string>($"""SELECT "SubmissionNumber" FROM "MedicalRequests" WHERE "Id" = {id}""");
        async Task<ApprovalsListView> Queue(int userId, ApprovalsListInput input)
        {
            await using var scope = Demo(userId);
            return (await scope.ServiceProvider.GetRequiredService<IApprovalWorklistQueries>().ListAsync(input with { Q = number }, CancellationToken.None)).View!;
        }

        var item = Assert.Single((await Queue(hrManagerId, new ApprovalsListInput())).Items);
        Assert.Equal(($"instance-{instance}", ApprovalItemKind.Cancellation, id), (item.ItemKey, item.Kind, item.RequestId));
        Assert.Equal(1, item.Level);
        Assert.Empty((await Queue(manningManagerId, new ApprovalsListInput())).Items);
        Assert.Empty((await Queue(hrManagerId, new ApprovalsListInput { Priority = "critical" })).Items);
    }

    private Task<string> StageAsync(int id) => database.ScalarAsync<string>($"""SELECT "Stage" FROM "MedicalRequests" WHERE "Id" = {id}""");
}
