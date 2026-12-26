using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Communication;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// The final verification's walk (medical-request-actions.md, Part 2), on PostgreSQL: one request is edited, rescheduled,
/// escalated, cancelled and reopened, one after the other. Each step's own rules have their own tests; this one checks
/// that they work together, and what the whole journey leaves behind.
/// </summary>
public sealed partial class RequestActionApprovalTests
{
    /// <summary>The step waits in this person's queue and bell, and in nobody else's asked here.</summary>
    private async Task AssertWaitsForAsync(int instanceId, int approverId, params int[] notFor)
    {
        foreach (var userId in notFor.Prepend(approverId))
        {
            await using var scope = Demo(userId);
            var queue = (await scope.ServiceProvider.GetRequiredService<IApprovalQueueQueries>().MineAsync(null, CancellationToken.None))!;
            Assert.Equal(userId == approverId, queue.Pending.Any(i => i.InstanceId == instanceId));
        }

        Assert.True((await InboxAsync(approverId)).Items[0] is { Kind: NotificationKind.ApprovalRequested, AwaitsYou: true });
    }

    /// <summary>The escalation in the queue of whoever has it, by its reason's name (X-12); nobody else sees it there.</summary>
    private async Task AssertEscalatedToAsync(int escalation, ApprovalAsk ask, int recipientId, params int[] others)
    {
        foreach (var userId in others.Prepend(recipientId))
        {
            await using var scope = Demo(userId, Permissions.MedicalRequestsResolveEscalation);
            var queue = (await scope.ServiceProvider.GetRequiredService<IApprovalQueueQueries>().MineAsync(null, CancellationToken.None))!;
            var item = queue.Pending.SingleOrDefault(i => i.ChangeRequestId == escalation);
            Assert.Equal(userId == recipientId ? ask : null, item?.Ask);
            if (item is not null)
            {
                Assert.Equal((null, ChangeRequestKind.Escalation), (item.InstanceId, item.Kind));
                Assert.NotEqual(item.ReasonCode, item.ReasonName);
            }
        }
    }

    [DatabaseFact]
    public async Task OneRequest_IsEdited_Rescheduled_Escalated_Cancelled_AndReopened()
    {
        var id = await ApprovedRequestAsync(50);

        // Edit: a minor change at once; a material one when the HR Manager approves it, with a new estimate.
        Assert.Equal(ChangeRequestStatus.Applied, (await EditAsync(id, $$"""{"priority":"Critical","remarks":"{{Secret}}"}""")).Value!.Status);
        var material = (await EditAsync(id, """{"coverageType":"PartiallyCovered","companySharePercent":60}""", Secret)).Value!;
        Assert.Equal(ChangeRequestStatus.PendingApproval, material.Status);
        await AssertWaitsForAsync(material.ApprovalInstanceId!.Value, hrManagerId, manningManagerId, database.DemoUserId);
        Assert.Equal(ChangeRequestStatus.Applied, (await ApproveChangeAsync(material.ApprovalInstanceId.Value)).Value!.Status);
        Assert.Equal("CoverageChanged PartiallyCovered", await database.ScalarAsync<string>(
            $"""SELECT "Reason" || ' ' || "CoverageType" FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id} AND "IsCurrent" """));

        // Reschedule: the old slot is free, the new one taken, and with one place there a second request can't have it.
        await ConfirmAsync(id, "HF-50");
        var (from, to) = (HealthFirst(50, "09:00"), HealthFirst(51, "10:00"));
        var other = await ApprovedRequestAsync(52);
        var capacity = await database.ScalarAsync<int>($"""SELECT "CapacityPerSlot" FROM "Clinics" WHERE "Id" = {healthFirstId}""");
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "Clinics" SET "CapacityPerSlot" = 1 WHERE "Id" = {healthFirstId}"""));
        try
        {
            var (mine, theirs) = (await AskedAsync(id, to), await AskedAsync(other, to));
            Assert.Equal(ChangeRequestStatus.Applied, (await ApproveChangeAsync(mine)).Value!.Status);
            var lost = await ApproveChangeAsync(theirs);
            Assert.Equal((ChangeRequestOutcome.Conflict, SchedulingCodes.SlotTaken), (lost.Outcome, lost.Code));
        }
        finally
        {
            Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "Clinics" SET "CapacityPerSlot" = {capacity} WHERE "Id" = {healthFirstId}"""));
        }

        Assert.Equal($"Scheduled {Text(to)} HF-50 1", await StateAsync(id));
        Assert.Equal((0L, 1L), (await HoldersAsync(from), await HoldersAsync(to)));

        // Escalate: raised at Level 2, acknowledged, moved up to Level 3 and resolved there.
        var escalation = await EscalatedRequestAsync(id, level: 2);
        await AssertEscalatedToAsync(escalation, ApprovalAsk.Acknowledge, hrManagerId, operationsHeadId, database.DemoUserId);
        Assert.Equal(ChangeRequestStatus.InReview, (await ActAsync(hrManagerId, escalation, (c, v, k) => c.AcknowledgeAsync(escalation, v, k, default))).Value!.Status);
        await AssertEscalatedToAsync(escalation, ApprovalAsk.Resolve, hrManagerId, operationsHeadId);
        Assert.Equal(ChangeRequestStatus.Open, (await ActAsync(hrManagerId, escalation, (c, v, k) => c.EscalateFurtherAsync(escalation, v, Secret, k, default))).Value!.Status);
        Assert.Equal(1, (await InboxAsync(database.DemoUserId)).Items.Count(i => i.RequestId == id && i.Kind == NotificationKind.EscalationUpdated));
        await AssertEscalatedToAsync(escalation, ApprovalAsk.Acknowledge, operationsHeadId, hrManagerId);
        Assert.Equal(ChangeRequestStatus.Resolved, (await ActAsync(operationsHeadId, escalation, (c, v, k) => c.ResolveAsync(escalation, v, Secret, k, default))).Value!.Status);

        // The bell shows an escalation's latest update once, and reading it leaves none of the older ones behind.
        var updates = await CountAsync($"""SELECT count(*) FROM "InAppNotifications" WHERE "UserId" = {database.DemoUserId} AND "ChangeRequestId" = {escalation} AND "Kind" = 'EscalationUpdated'""");
        Assert.True(updates > 1, $"{updates} updates");
        var latest = Assert.Single((await InboxAsync(database.DemoUserId)).Items, i => i.RequestId == id && i.Kind == NotificationKind.EscalationUpdated);
        Assert.Equal(ChangeRequestStatus.Resolved, latest.ChangeStatus);
        await MarkReadAsync(database.DemoUserId, new InboxReadInput([latest.Id], null));
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "InAppNotifications" WHERE "UserId" = {database.DemoUserId} AND "ChangeRequestId" = {escalation} AND "Kind" = 'EscalationUpdated' AND "ReadAt" IS NULL"""));

        // Cancel: each level in turn, then the clinic's acknowledgement.
        var cancellation = await SubmitCancellationAsync(id);
        var steps = cancellation.ApprovalInstanceId!.Value;
        await AssertWaitsForAsync(steps, hrManagerId, manningManagerId, coordinatorId, database.DemoUserId);
        await DecideAsync(hrManagerId, steps, 1, ApprovalDecisionKind.Approved, new(await InstanceVersionAsync(steps)));
        await AssertWaitsForAsync(steps, manningManagerId, hrManagerId, coordinatorId);
        await DecideAsync(manningManagerId, steps, 2, ApprovalDecisionKind.Approved, new(await InstanceVersionAsync(steps)));
        await AssertWaitsForAsync(steps, coordinatorId, hrManagerId, manningManagerId);
        Assert.Equal(1L, await HoldersAsync(to));
        var last = await DecideAsync(coordinatorId, steps, 3, ApprovalDecisionKind.Acknowledged, new(await InstanceVersionAsync(steps), Note: "The clinic knows", Source: "Email"));
        Assert.Equal(ChangeRequestStatus.Applied, last.Value!.Status);
        await using (var scope = Demo(database.DemoUserId))
        {
            var view = (await scope.ServiceProvider.GetRequiredService<IChangeRequestQueries>().GetAsync(cancellation.ChangeRequestId, CancellationToken.None))!;
            Assert.Equal([(null, null), (null, null), ("The clinic knows", AcknowledgementSource.Email)], view.Approval!.Steps.Select(s => (s.Note, s.Source)));
        }

        Assert.StartsWith("Cancelled ", await StateAsync(id), StringComparison.Ordinal);
        Assert.Equal(0L, await HoldersAsync(to));
        Assert.Equal("Cancelled:none", await database.ScalarAsync<string>(
            $"""SELECT "Outcome" || ':' || COALESCE("SlaResult", 'none') FROM "MedicalRequestSlaOutcomes" WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal((ChangeRequestOutcome.Conflict, ChangeRequestCodes.RequestClosed), await OutcomeAsync(EditAsync(id, """{"priority":"Standard"}""")));

        // Reopen: a new draft for the requester; the cancelled request stays as it was.
        var reopening = (await ReopenAsync(id)).Value!;
        await AssertWaitsForAsync(reopening.ApprovalInstanceId!.Value, hrManagerId, manningManagerId);
        Assert.Equal(ChangeRequestStatus.Applied, (await ApproveChangeAsync(reopening.ApprovalInstanceId.Value)).Value!.Status);
        var copy = (await DataAsync(id, database.DemoUserId)).ReopenedAs!;
        await using (var scope = Demo(database.DemoUserId, Permissions.MedicalRequestsCreate))
        {
            var draft = (await scope.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>().GetAsync(copy.Id, CancellationToken.None))!;
            Assert.StartsWith("IMC-REQ-", draft.ReopenedFromNumber, StringComparison.Ordinal);
        }

        Assert.StartsWith("Cancelled ", await StateAsync(id), StringComparison.Ordinal);

        await AssertWhatTheJourneyLeftAsync(id, [material.ChangeRequestId, escalation, cancellation.ChangeRequestId, reopening.ChangeRequestId]);
    }

    private async Task AssertWhatTheJourneyLeftAsync(int id, int[] changeRequestIds)
    {
        // Process Tracking: every change that was submitted, in order; the minor edit never was.
        await using (var scope = Demo(database.DemoUserId))
        {
            var facts = (await scope.ServiceProvider.GetRequiredService<IProcessTrackingStore>().ReadAsync(id, CancellationToken.None))!.ChangeRequests!;
            Assert.Equal(
                ["Edit Applied", "Reschedule Applied", "Escalation Resolved", "Cancellation Applied", "Reopen Applied"],
                facts.OrderBy(f => f.SubmittedAt).Select(f => $"{f.Kind} {f.Status}"));
        }

        // The versions: each change of the request's own data, and nothing for the escalation, cancellation or reopening.
        Assert.Equal("edited,coverage-changed,schedule-confirmed,rescheduled", await database.ScalarAsync<string>($"""
            SELECT string_agg("ChangeKey", ',' ORDER BY "Major", "Minor") FROM "MedicalRequestVersions" WHERE "MedicalRequestId" = {id} AND ("Major", "Minor") > (1, 0)
            """));

        // The journal: every action once, in order.
        Assert.Equal(
            string.Join(',',
                "change-request.submitted", "change-request.step-approved", "change-request.applied",
                "change-request.submitted", "change-request.step-approved", "change-request.applied",
                "escalation.opened", "escalation.acknowledged", "escalation.escalated-further", "escalation.resolved",
                "change-request.submitted", "change-request.step-approved", "change-request.step-approved", "change-request.step-acknowledged", "change-request.applied",
                "change-request.submitted", "change-request.step-approved", "change-request.applied"),
            await database.ScalarAsync<string>($"""
                SELECT string_agg("ActionCode", ',' ORDER BY "ChainSeq") FROM "MedicalRequestEvents"
                WHERE "MedicalRequestId" = {id} AND ("ActionCode" LIKE 'change-request.%' OR "ActionCode" LIKE 'escalation.%')
                """));
        foreach (var code in new[] { "schedule.rescheduled", "request.cancelled", "request.reopened" })
        {
            Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" = '{code}'"""));
        }

        // The requester heard how each of the four approvals ended.
        Assert.Equal(4L, await CountAsync($"""
            SELECT count(*) FROM "InAppNotifications" WHERE "MedicalRequestId" = {id} AND "UserId" = {database.DemoUserId} AND "Kind" = 'ApprovalDecided'
            """));

        // What people wrote is in no journal row, outbox message or change history of the change requests.
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "Parameters"::text LIKE '%{Secret}%'"""));
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "OutboxMessages" WHERE "Payload"::text LIKE '%{Secret}%'"""));

        // Another company finds none of it, whatever it may do at home.
        await using var elsewhere = TestDatabase.Request(services, database.NewClientId, hrManagerId);
        granted.Set(Permissions.All.Select(p => p.Code));
        var provider = elsewhere.ServiceProvider;
        Assert.Null(await provider.GetRequiredService<IRequestDetailStore>().FindAsync(id, new RequestScopeViewer(hrManagerId, true, false, false, []), CancellationToken.None));
        Assert.Null(await provider.GetRequiredService<IChangeRequestQueries>().ListAsync(id, null, null, CancellationToken.None));
        foreach (var changeRequestId in changeRequestIds)
        {
            Assert.Null(await provider.GetRequiredService<IChangeRequestQueries>().GetAsync(changeRequestId, CancellationToken.None));
        }

        Assert.Empty((await provider.GetRequiredService<INotificationInbox>().ReadAsync(null, CancellationToken.None))!.Items);
    }
}
