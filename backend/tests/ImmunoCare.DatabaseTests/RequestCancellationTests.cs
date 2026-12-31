using System.Text.Json;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Cancel and Reopen, Module E1 (medical-request-actions.md, Part 2, decisions 13 to 16), on PostgreSQL: what the last step
/// writes, a rejection, a request whose examination has started, the copy a reopening makes, and the migration.
/// </summary>
public sealed partial class RequestActionApprovalTests
{
    private async Task<ChangeRequestResult<ChangeRequestChange>> ApproveCancellationAsync(int instanceId)
    {
        await DecideAsync(hrManagerId, instanceId, 1, ApprovalDecisionKind.Approved, new(await InstanceVersionAsync(instanceId)));
        await DecideAsync(manningManagerId, instanceId, 2, ApprovalDecisionKind.Approved, new(await InstanceVersionAsync(instanceId)));
        return await DecideAsync(coordinatorId, instanceId, 3, ApprovalDecisionKind.Acknowledged, new(await InstanceVersionAsync(instanceId), Source: "Phone"));
    }

    private async Task<int> CancelledRequestAsync(int weeks)
    {
        var id = await ApprovedRequestAsync(weeks);
        var result = await ApproveCancellationAsync((await SubmitCancellationAsync(id)).ApprovalInstanceId!.Value);
        Assert.Equal((ChangeRequestOutcome.Done, ChangeRequestStatus.Applied), (result.Outcome, result.Value!.Status));
        return id;
    }

    private async Task<ChangeRequestResult<ChangeRequestChange>> ReopenAsync(int requestId)
    {
        await using var scope = Demo(database.DemoUserId, Permissions.MedicalRequestsReopen, Permissions.MedicalRequestsCreate);
        return await Commands(scope).CreateAsync(
            requestId, new CreateChangeRequestInput("Reopen", null, "cancelled-in-error", Secret, true, await VersionAsync(requestId)), Guid.NewGuid().ToString(), CancellationToken.None);
    }

    private async Task<RequestDetailData> DataAsync(int requestId, int userId)
    {
        await using var scope = Demo(userId);
        return (await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>().FindAsync(requestId, new RequestScopeViewer(userId, true, false, false, []), CancellationToken.None))!;
    }

    [DatabaseFact]
    public async Task AnApprovedCancellation_ClosesTheRequest_FreesItsSlot_AndEndsItsEscalation()
    {
        var id = await ApprovedRequestAsync(41);
        await ConfirmAsync(id, "HF-41");
        var slot = HealthFirst(41, "09:00");
        var escalation = await EscalatedRequestAsync(id);
        var estimates = await CountAsync($"""SELECT count(*) FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id}""");
        var instanceId = (await SubmitCancellationAsync(id)).ApprovalInstanceId!.Value;

        // The slot is held until the last step.
        Assert.Equal(1L, await HoldersAsync(slot));
        var last = await ApproveCancellationAsync(instanceId);

        Assert.Equal((ChangeRequestOutcome.Done, ChangeRequestStatus.Applied), (last.Outcome, last.Value!.Status));
        Assert.Equal($"Cancelled deployment-changed {coordinatorId}", await database.ScalarAsync<string>(
            $"""SELECT "Stage" || ' ' || "CancelReasonCode" || ' ' || "CancelledBy" FROM "MedicalRequests" WHERE "Id" = {id} AND "CancelledAt" IS NOT NULL"""));
        Assert.Equal(0L, await HoldersAsync(slot));
        Assert.Equal($"Scheduled {coordinatorId} {Secret}", await database.ScalarAsync<string>(
            $"""SELECT "FromStatus" || ' ' || "ChangedBy" || ' ' || "Note" FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id} AND "ToStatus" = 'Cancelled'"""));

        // Left out of SLA compliance: an outcome without a result.
        Assert.Equal("Cancelled:none", await database.ScalarAsync<string>(
            $"""SELECT "Outcome" || ':' || COALESCE("SlaResult", 'none') FROM "MedicalRequestSlaOutcomes" WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal(1L, await CountAsync($"""
            SELECT count(*) FROM "OutboxMessages" WHERE "Type" = 'MedicalRequestCancelled' AND ("Payload"::jsonb ->> 'requestId')::int = {id} AND "Payload"::text NOT LIKE '%{Secret}%'
            """));
        Assert.Equal("Closed", await database.ScalarAsync<string>($"""SELECT "Status" FROM "ChangeRequests" WHERE "Id" = {escalation}"""));
        Assert.Equal(estimates, await CountAsync($"""SELECT count(*) FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id}"""));

        // The journal: the change request's rows, then the cancellation's own.
        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" = 'change-request.applied'"""));
        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" = 'request.cancelled'"""));
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "Parameters"::text LIKE '%{Secret}%'"""));

        // Closed: nothing else can be asked for.
        await using var scope = Demo(database.DemoUserId, Permissions.MedicalRequestsCancel);
        var again = await Commands(scope).CreateAsync(
            id, new CreateChangeRequestInput("Cancellation", EffectiveToday(), "deployment-changed", null, true, await VersionAsync(id)), Guid.NewGuid().ToString(), CancellationToken.None);
        Assert.Equal((ChangeRequestOutcome.Conflict, ChangeRequestCodes.RequestClosed), (again.Outcome, again.Code));
    }

    [DatabaseFact]
    public async Task ARejectionAtLevel2_LeavesTheRequest_AndItsSlot_AsTheyWere()
    {
        var id = await ApprovedRequestAsync(42);
        var (state, version) = (await StateAsync(id), await VersionAsync(id));
        var instanceId = (await SubmitCancellationAsync(id)).ApprovalInstanceId!.Value;

        await DecideAsync(hrManagerId, instanceId, 1, ApprovalDecisionKind.Approved, new(await InstanceVersionAsync(instanceId)));
        var rejected = await DecideAsync(manningManagerId, instanceId, 2, ApprovalDecisionKind.Rejected, new(await InstanceVersionAsync(instanceId), "information-missing"));

        Assert.Equal(ChangeRequestStatus.Rejected, rejected.Value!.Status);
        Assert.Equal((state, version), (await StateAsync(id), await VersionAsync(id)));
        Assert.Equal(1L, await HoldersAsync(HealthFirst(42, "09:00")));
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestSlaOutcomes" WHERE "MedicalRequestId" = {id}"""));
    }

    [DatabaseFact]
    public async Task ARequestWhoseExaminationStarted_IsCancelled_WithItsNoteAndAcknowledgement()
    {
        var id = await ApprovedRequestAsync(43);
        await ConfirmAsync(id, "HF-43");
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            UPDATE "MedicalRequests" SET "Stage" = 'InProgress', "CheckedInAt" = now(), "CheckedInBy" = {medicalOfficerId} WHERE "Id" = {id}
            """));

        ChangeRequestResult<ChangeRequestChange> submitted;
        await using (var scope = Demo(database.DemoUserId, Permissions.MedicalRequestsCancel))
        {
            submitted = await Commands(scope).CreateAsync(
                id, new CreateChangeRequestInput("Cancellation", EffectiveToday(chargesAcknowledged: true), CancelReason.MedicalReasonCode, Secret, true, await VersionAsync(id)),
                Guid.NewGuid().ToString(), CancellationToken.None);
        }

        Assert.True(submitted.Outcome == ChangeRequestOutcome.Done, $"{submitted.Outcome} {submitted.Code}");
        Assert.Equal(ChangeRequestStatus.Applied, (await ApproveCancellationAsync(submitted.Value!.ApprovalInstanceId!.Value)).Value!.Status);
        Assert.Equal("InProgress medical-reason-generic", await database.ScalarAsync<string>($"""
            SELECT h."FromStatus" || ' ' || r."CancelReasonCode" FROM "MedicalRequestStatusHistory" h JOIN "MedicalRequests" r ON r."Id" = h."MedicalRequestId"
            WHERE r."Id" = {id} AND h."ToStatus" = 'Cancelled'
            """));
    }

    [DatabaseFact]
    public async Task ThePreview_ReadsTheRealRequestAndPolicy()
    {
        var id = await ApprovedRequestAsync(44);
        await using var scope = Demo(database.DemoUserId, Permissions.MedicalRequestsCancel);

        var preview = (await scope.ServiceProvider.GetRequiredService<ICancellationPreviews>().PreviewAsync(id, CancellationToken.None)).Value!;

        Assert.Equal(("HealthFirst Medical Center", "09:00"), (preview.Checks[0].Params["clinic"], preview.Checks[0].Params["time"]));
        Assert.Equal([SystemRoles.HrManager, SystemRoles.ManningManager, SystemRoles.ClinicCoordinator],
            preview.Steps.Select(s => SystemRoles.All.Single(r => r.Name == s.ApproverLabel).Code));
        Assert.All(preview.Steps, s => Assert.True(s.HasApprover));
        Assert.Equal(await VersionAsync(id), preview.Version);
    }

    [DatabaseFact]
    public async Task AReopening_CopiesTheRequest_IntoTheRequestersDraft_LinkedBothWays_AndOnlyOnce()
    {
        var id = await CancelledRequestAsync(45);
        var cancelledVersion = await VersionAsync(id);
        var submitted = await ReopenAsync(id);
        Assert.True(submitted.Outcome == ChangeRequestOutcome.Done, $"{submitted.Outcome} {submitted.Code}");
        Assert.True((await DataAsync(id, database.DemoUserId)).ReopenPending);

        var approved = await ApproveChangeAsync(submitted.Value!.ApprovalInstanceId!.Value);

        Assert.Equal((ChangeRequestOutcome.Done, ChangeRequestStatus.Applied), (approved.Outcome, approved.Value!.Status));
        var copy = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequests" WHERE "ReopenedFromId" = {id}""");
        Assert.Equal($"Draft {database.DemoUserId} none none", await database.ScalarAsync<string>($"""
            SELECT "Stage" || ' ' || "CreatedBy" || ' ' || COALESCE("ClinicId"::text, 'none') || ' ' || COALESCE("AppointmentDate"::text, 'none') FROM "MedicalRequests" WHERE "Id" = {copy}
            """));
        Assert.Equal(1L, await CountAsync($"""
            SELECT count(*) FROM "MedicalRequests" a JOIN "MedicalRequests" b ON b."Id" = {copy}
            WHERE a."Id" = {id} AND (a."CrewMemberId", a."PurposeId", a."RequestType", a."Priority", a."RequestingUnitId", a."PackageId", a."CoverageType", a."TargetCompletionDate")
              = (b."CrewMemberId", b."PurposeId", b."RequestType", b."Priority", b."RequestingUnitId", b."PackageId", b."CoverageType", b."TargetCompletionDate")
            """));
        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestServices" WHERE "MedicalRequestId" = {copy} AND "ServiceTypeId" = {pemeServiceId}"""));
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestAttachments" WHERE "MedicalRequestId" = {copy}"""));

        // The cancelled request is as it was, but for its journal row.
        Assert.Equal(cancelledVersion, await VersionAsync(id));
        var number = await database.ScalarAsync<string>($"""SELECT "RequestNumber" FROM "MedicalRequests" WHERE "Id" = {copy}""");
        Assert.Equal(number, await database.ScalarAsync<string>($"""
            SELECT "Parameters"::jsonb ->> 'number' FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" = 'request.reopened'
            """));

        // Both links; the draft opens for its requester only, and they can go on with it.
        var own = await DataAsync(id, database.DemoUserId);
        Assert.Equal((new RequestLinkView(copy, number, true), false), (own.ReopenedAs, own.ReopenPending));
        Assert.False((await DataAsync(id, medicalOfficerId)).ReopenedAs!.CanOpen);
        await using (var scope = Demo(database.DemoUserId, Permissions.MedicalRequestsCreate))
        {
            Assert.NotNull(await scope.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>().GetAsync(copy, CancellationToken.None));
        }

        var again = await ReopenAsync(id);
        Assert.Equal((ChangeRequestOutcome.Conflict, ChangeRequestCodes.AlreadyReopened), (again.Outcome, again.Code));
        Assert.Equal(UniqueViolation, await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequests" SET "ReopenedFromId" = {id} WHERE "Id" = (SELECT max("Id") FROM "MedicalRequests" WHERE "ClientId" = {database.DemoClientId} AND "Id" NOT IN ({id}, {copy}))"""));

        // The requester discards the copy: the cancelled request can be reopened again.
        await using (var scope = Demo(database.DemoUserId, Permissions.MedicalRequestsCreate))
        {
            Assert.Equal(DraftSaveOutcome.Saved, (await scope.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>().DiscardAsync(copy, CancellationToken.None)).Outcome);
        }

        Assert.Null((await DataAsync(id, database.DemoUserId)).ReopenedAs);
        Assert.Equal(ChangeRequestOutcome.Done, (await ReopenAsync(id)).Outcome);
    }

    [DatabaseFact]
    public async Task ARequestCancelledTooLongAgo_CannotBeReopened()
    {
        var id = await CancelledRequestAsync(46);
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequests" SET "CancelledAt" = now() - interval '32 days' WHERE "Id" = {id}"""));

        var late = await ReopenAsync(id);

        Assert.Equal((ChangeRequestOutcome.Conflict, ChangeRequestCodes.ReopenExpired), (late.Outcome, late.Code));
    }

    [DatabaseFact]
    public async Task TheReopenMigration_GoesDownAndUpAgain_KeepingEveryRow()
    {
        const string rows = """SELECT (SELECT count(*) FROM "MedicalRequests") || ':' || (SELECT count(*) FROM "ChangeRequests") || ':' || (SELECT count(*) FROM "ChangeReasons" WHERE "Set" <> 'Reopen')""";
        var before = await database.ScalarAsync<string>(rows);
        string all;
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Infrastructure.Persistence.ImmunoCareDbContext>();
            var migrator = db.GetService<IMigrator>();
            var migrations = db.Database.GetMigrations().ToList();
            await migrator.MigrateAsync(migrations[migrations.FindIndex(m => m.EndsWith("_RequestReopen", StringComparison.Ordinal)) - 1]);
            all = migrator.GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
        }

        const string column = """SELECT count(*) FROM information_schema.columns WHERE table_name = 'MedicalRequests' AND column_name = 'ReopenedFromId'""";
        Assert.Equal(0L, await CountAsync(column));

        // Reopen reasons are rows of an enum the older code can't read, so Down takes them away.
        Assert.Equal(0L, await CountAsync("""SELECT count(*) FROM "ChangeReasons" WHERE "Set" = 'Reopen'"""));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, all));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, all));
        await RestoreAfterMigrationAsync();

        Assert.Equal(1L, await CountAsync(column));
        Assert.Equal(before, await database.ScalarAsync<string>(rows));
    }
}
