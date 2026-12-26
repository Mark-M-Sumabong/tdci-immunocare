using System.Text.Json;
using ImmunoCare.Application.Abstractions;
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
/// Escalations, Module D1 (medical-request-actions.md, Part 2, decisions 10 to 12), on PostgreSQL: the way through the
/// levels with its journal, notices and Process Tracking row; who may open the request; closing with the request; two
/// recipients racing; the database's own rules; and the migration.
/// </summary>
public sealed partial class RequestActionApprovalTests
{
    private async Task<int> EscalatedRequestAsync(int requestId, int level = 1)
    {
        await using var scope = Demo(database.DemoUserId, Permissions.MedicalRequestsEscalate);
        var result = await Commands(scope).CreateAsync(
            requestId,
            new CreateChangeRequestInput(
                "Escalation", JsonDocument.Parse(new EscalationRequest(level, EscalationPriority.High).ToJson()).RootElement, "clinic-unresponsive", Secret, true, await VersionAsync(requestId)),
            Guid.NewGuid().ToString(),
            CancellationToken.None);
        Assert.True(result.Outcome == ChangeRequestOutcome.Done, $"{result.Outcome} {result.Code} {string.Join(',', result.Errors?.SelectMany(e => e.Value) ?? [])}");
        Assert.Equal(ChangeRequestStatus.Open, result.Value!.Status);
        return result.Value.ChangeRequestId;
    }

    private async Task<uint> ChangeVersionAsync(int changeRequestId) =>
        (uint)await database.ScalarAsync<long>($"""SELECT xmin::text::bigint FROM "ChangeRequests" WHERE "Id" = {changeRequestId}""");

    private async Task<ChangeRequestResult<ChangeRequestChange>> ActAsync(
        int userId, int changeRequestId, Func<IEscalationCommands, uint, string, Task<ChangeRequestResult<ChangeRequestChange>>> act)
    {
        var version = await ChangeVersionAsync(changeRequestId);
        await using var scope = Demo(userId, Permissions.MedicalRequestsResolveEscalation);
        return await act(scope.ServiceProvider.GetRequiredService<IEscalationCommands>(), version, Guid.NewGuid().ToString());
    }

    private Task<string> EscalationEventsAsync(int changeRequestId) => database.ScalarAsync<string>(
        $"""SELECT string_agg("Kind" || ' ' || "Level" || ' ' || "ActedBy", ',' ORDER BY "Id") FROM "EscalationEvents" WHERE "ChangeRequestId" = {changeRequestId}""");

    private Task<string> EscalationJournalAsync(int requestId) => database.ScalarAsync<string>($"""
        SELECT string_agg("ActionCode" || ' ' || ("Parameters"::jsonb ->> 'level'), ',' ORDER BY "ChainSeq")
        FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {requestId} AND "ActionCode" LIKE 'escalation.%'
        """);

    [DatabaseFact]
    public async Task AnEscalation_GoesUpALevel_AndIsResolved_WithItsJournal_Notices_AndProcessTrackingRow()
    {
        var id = await ApprovedRequestAsync(25);
        var (stateBefore, versionsBefore) = (await StateAsync(id), await CountAsync($"""SELECT count(*) FROM "MedicalRequestVersions" WHERE "MedicalRequestId" = {id}"""));
        var escalation = await EscalatedRequestAsync(id);

        Assert.Equal(ChangeRequestStatus.InReview, (await ActAsync(teamLeadId, escalation, (c, v, k) => c.AcknowledgeAsync(escalation, v, k, default))).Value!.Status);
        Assert.Equal(ChangeRequestOutcome.Done, (await ActAsync(teamLeadId, escalation, (c, v, k) => c.AddNoteAsync(escalation, v, Secret, k, default))).Outcome);
        Assert.Equal(ChangeRequestStatus.Open, (await ActAsync(teamLeadId, escalation, (c, v, k) => c.EscalateFurtherAsync(escalation, v, null, k, default))).Value!.Status);
        Assert.Equal(EscalationCodes.NotRecipient, (await ActAsync(teamLeadId, escalation, (c, v, k) => c.ResolveAsync(escalation, v, "x", k, default))).Code);
        Assert.Equal(ChangeRequestStatus.Resolved, (await ActAsync(hrManagerId, escalation, (c, v, k) => c.ResolveAsync(escalation, v, Secret, k, default))).Value!.Status);

        Assert.Equal(
            $"Opened 1 {database.DemoUserId},Acknowledged 1 {teamLeadId},NoteAdded 1 {teamLeadId},EscalatedFurther 2 {teamLeadId},Resolved 2 {hrManagerId}",
            await EscalationEventsAsync(escalation));
        Assert.Equal("escalation.opened 1,escalation.acknowledged 1,escalation.note-added 1,escalation.escalated-further 2,escalation.resolved 2", await EscalationJournalAsync(id));
        Assert.Equal("clinic-unresponsive", await database.ScalarAsync<string>(
            $"""SELECT "Parameters"::jsonb ->> 'reasonCode' FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" = 'escalation.opened'"""));

        // The words are in their own tables only: not in the journal, nor in the change history.
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "Parameters"::text LIKE '%{Secret}%'"""));
        Assert.Equal(0L, await CountAsync($"""
            SELECT count(*) FROM "AuditLogs" WHERE "Changes"::text LIKE '%{Secret}%'
              AND ("EntityType" = 'EscalationEvent' OR ("EntityType" = 'ChangeRequest' AND "EntityId" = '{escalation}'))
            """));

        // Nothing on the request moved: no status, no version, no outbox message.
        Assert.Equal((stateBefore, versionsBefore), (await StateAsync(id), await CountAsync($"""SELECT count(*) FROM "MedicalRequestVersions" WHERE "MedicalRequestId" = {id}""")));
        Assert.Equal(0L, await CountAsync("""SELECT count(*) FROM "OutboxMessages" WHERE "Type" = 'EscalationOpened'"""));

        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "InAppNotifications" WHERE "ChangeRequestId" = {escalation} AND "UserId" = {hrManagerId} AND "Kind" = 'EscalationRaised'"""));
        Assert.Equal(4L, await CountAsync($"""SELECT count(*) FROM "InAppNotifications" WHERE "ChangeRequestId" = {escalation} AND "UserId" = {database.DemoUserId} AND "Kind" = 'EscalationUpdated'"""));

        await using var scope = Demo(database.DemoUserId);
        var fact = Assert.Single((await scope.ServiceProvider.GetRequiredService<IProcessTrackingStore>().ReadAsync(id, CancellationToken.None))!.ChangeRequests!);
        Assert.Equal((ChangeRequestKind.Escalation, ChangeRequestStatus.Resolved, RequestMilestones.ClinicScheduled), (fact.Kind, fact.Status, fact.ParentKey));
    }

    [DatabaseFact]
    public async Task ItsRecipientsAndCcs_CanOpenTheRequest_WhichShowsTheLevel()
    {
        var id = await ApprovedRequestAsync(26);

        async Task<RequestDetailData?> Open(int userId, int clientId)
        {
            await using var scope = TestDatabase.Request(services, clientId, userId);
            return await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>().FindAsync(id, new RequestScopeViewer(userId, false, false, false, []), CancellationToken.None);
        }

        Assert.Null(await Open(hrManagerId, database.DemoClientId));
        Assert.Null((await Open(database.DemoUserId, database.DemoClientId))!.EscalationLevel);
        var escalation = await EscalatedRequestAsync(id, level: 2);

        // Level 2: the HR Manager, with the Team Lead as a CC.
        Assert.Equal(2, (await Open(hrManagerId, database.DemoClientId))!.EscalationLevel);
        Assert.NotNull(await Open(teamLeadId, database.DemoClientId));
        Assert.Null(await Open(operationsHeadId, database.DemoClientId));
        Assert.Null(await Open(viewerId, database.DemoClientId));
        Assert.Null(await Open(hrManagerId, database.NewClientId));

        // What the recipient sees: the impact worked out from the real rows, and what they may do.
        await using var scope = Demo(hrManagerId, Permissions.MedicalRequestsResolveEscalation);
        var view = (await scope.ServiceProvider.GetRequiredService<IChangeRequestQueries>().GetAsync(escalation, CancellationToken.None))!;
        Assert.Equal((2, 3, false), (view.Escalation!.Level, view.Escalation.NextLevel, view.Escalation.Overdue));
        Assert.Contains(view.Escalation.Recipient.People, p => p.Name == $"Actions {SystemRoles.HrManager}" && p.NotifiedAt is not null);
        Assert.Contains(view.Escalation.Impact!.Risks, r => r.Key == EscalationRisks.SlaBreach);
        Assert.Contains(ChangeRequestActions.EscalateFurther, view.AllowedActions);
    }

    [DatabaseFact]
    public async Task ARequestThatCloses_TakesItsOpenEscalationWithIt()
    {
        var id = await SubmittedRequestAsync(27);
        var escalation = await EscalatedRequestAsync(id);

        await using (var scope = Demo(medicalOfficerId, Permissions.MedicalRequestsApprove))
        {
            var rejected = await Decisions(scope.ServiceProvider).RejectAsync(
                id, new RejectInput(await VersionAsync(id), "Wrong purpose"), Guid.NewGuid().ToString(), CancellationToken.None);
            Assert.Equal(DecideOutcome.Decided, rejected.Outcome);
        }

        Assert.Equal("Closed", await database.ScalarAsync<string>($"""SELECT "Status" FROM "ChangeRequests" WHERE "Id" = {escalation}"""));
        Assert.Equal($"Opened 1 {database.DemoUserId},Closed 1 {medicalOfficerId}", await EscalationEventsAsync(escalation));
        Assert.Equal("escalation.opened 1,escalation.closed 1", await EscalationJournalAsync(id));
        foreach (var user in new[] { teamLeadId, database.DemoUserId })
        {
            Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "InAppNotifications" WHERE "ChangeRequestId" = {escalation} AND "UserId" = {user} AND "Kind" = 'EscalationUpdated'"""));
        }

        Assert.Equal(EscalationCodes.Finished, (await ActAsync(teamLeadId, escalation, (c, v, k) => c.AcknowledgeAsync(escalation, v, k, default))).Code);
    }

    [DatabaseFact]
    public async Task ACancelledRequest_TakesItsOpenEscalationWithIt()
    {
        var id = await SubmittedRequestAsync(31);
        var escalation = await EscalatedRequestAsync(id);

        await using (var scope = Demo(database.DemoUserId))
        {
            var provider = scope.ServiceProvider;
            var cancelled = await new RequestActionService(
                    provider.GetRequiredService<IRequestActionStore>(), provider.GetRequiredService<ICurrentUser>(), new Granted(Permissions.MedicalRequestsCreate), TimeProvider.System)
                .CancelAsync(id, new CancelInput(await VersionAsync(id), "no-longer-required", null), Guid.NewGuid().ToString(), CancellationToken.None);
            Assert.Equal(ActionOutcome.Done, cancelled.Outcome);
        }

        Assert.Equal("Closed", await database.ScalarAsync<string>($"""SELECT "Status" FROM "ChangeRequests" WHERE "Id" = {escalation}"""));
        Assert.Equal("escalation.opened 1,escalation.closed 1", await EscalationJournalAsync(id));
    }

    [DatabaseFact]
    public async Task TwoRecipientsRacing_OneActs_AndARetryReplays()
    {
        var id = await ApprovedRequestAsync(28);
        var escalation = await EscalatedRequestAsync(id);
        var other = await UserAsync(SystemRoles.TeamLead);
        var version = await ChangeVersionAsync(escalation);
        granted.Set([Permissions.MedicalRequestsView, Permissions.MedicalRequestsResolveEscalation]);

        async Task<ChangeRequestResult<ChangeRequestChange>> Acknowledge(int userId, string key)
        {
            await using var scope = TestDatabase.Request(services, database.DemoClientId, userId);
            return await scope.ServiceProvider.GetRequiredService<IEscalationCommands>().AcknowledgeAsync(escalation, version, key, CancellationToken.None);
        }

        var keys = new[] { Guid.NewGuid().ToString(), Guid.NewGuid().ToString() };
        var results = await Task.WhenAll(Acknowledge(teamLeadId, keys[0]), Acknowledge(other, keys[1]));

        Assert.Single(results, r => r.Outcome == ChangeRequestOutcome.Done);
        Assert.Single(results, r => r.Outcome == ChangeRequestOutcome.Conflict && r.Code == EscalationCodes.AlreadyAcknowledged);
        var won = results[0].Outcome == ChangeRequestOutcome.Done ? 0 : 1;
        Assert.Equal(ChangeRequestOutcome.Replayed, (await Acknowledge(won == 0 ? teamLeadId : other, keys[won])).Outcome);
        Assert.Equal(2L, await CountAsync($"""SELECT count(*) FROM "EscalationEvents" WHERE "ChangeRequestId" = {escalation}"""));

        // The database's own rules: the history can't change, and a note needs its text.
        Assert.NotNull(await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString, $"""UPDATE "EscalationEvents" SET "Level" = 3 WHERE "ChangeRequestId" = {escalation}"""));
        Assert.NotNull(await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString, $"""DELETE FROM "EscalationEvents" WHERE "ChangeRequestId" = {escalation}"""));
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString, $"""
            INSERT INTO "EscalationEvents" ("ClientId", "MedicalRequestId", "ChangeRequestId", "Kind", "Level", "ActedBy", "ActedAt", "CreatedAt")
            VALUES ({database.DemoClientId}, {id}, {escalation}, 'NoteAdded', 1, {teamLeadId}, now(), now())
            """));
    }

    /// <summary>The runtime account's rights on tables made again, and their seed: as --migrate and the start-up sync do.</summary>
    private async Task RestoreAfterMigrationAsync()
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>().GrantRuntimeAccessAsync(database.RuntimeRole, CancellationToken.None);
        await scope.ServiceProvider.GetRequiredService<IStandardLookupSync>().SyncAllClientsAsync(CancellationToken.None);
    }

    [DatabaseFact]
    public async Task TheEscalationMigration_GoesDownAndUpAgain_ThroughTheIdempotentScriptTwice()
    {
        var (first, second) = (await ApprovedRequestAsync(29), await ApprovedRequestAsync(30));
        await EscalatedRequestAsync(first);
        const string rows = """SELECT (SELECT count(*) FROM "MedicalRequests") || ':' || (SELECT count(*) FROM "ChangeRequests") || ':' || (SELECT count(*) FROM "MedicalRequestEvents")""";
        var before = await database.ScalarAsync<string>(rows);

        string script;
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            var migrator = scope.ServiceProvider.GetRequiredService<Infrastructure.Persistence.ImmunoCareDbContext>().GetService<IMigrator>();
            await migrator.MigrateAsync("RescheduleChangeRequests");
            script = migrator.GenerateScript("RescheduleChangeRequests", options: MigrationsSqlGenerationOptions.Idempotent);
        }

        Assert.True(await database.ScalarAsync<bool>("""SELECT to_regclass('"EscalationEvents"') IS NULL"""));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, script));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, script));
        await RestoreAfterMigrationAsync();

        Assert.Equal(before, await database.ScalarAsync<string>(rows));
        Assert.Equal(1L, await CountAsync("""SELECT count(*) FROM pg_trigger WHERE tgname = 'TR_EscalationEvents_AppendOnly'"""));
        Assert.Equal(3L, await CountAsync($"""SELECT count(*) FROM "EscalationLevels" WHERE "ClientId" = {database.DemoClientId}"""));

        // The journal still has the lost table's events; new ones are added to it, not taken for those.
        await EscalatedRequestAsync(second, level: 3);
        Assert.Equal(("escalation.opened 1", "escalation.opened 3"), (await EscalationJournalAsync(first), await EscalationJournalAsync(second)));
    }
}
