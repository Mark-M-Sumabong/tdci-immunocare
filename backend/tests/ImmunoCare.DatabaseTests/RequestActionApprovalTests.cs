using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Request actions, Module A2 (medical-request-actions.md, Part 2): the approval and change request tables and stores on a
/// real PostgreSQL as the API's runtime account.
/// The seed; a cancellation through three levels with its journal, notices and Process Tracking row; two submits racing;
/// the database's own rules; who may open a request (X-7); and the request approval staying off the engine (decision 2).
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed partial class RequestActionApprovalTests(TestDatabase database) : IAsyncLifetime
{
    private const string UniqueViolation = "23505";
    private const string Secret = "Quillfeather";

    private readonly GrantedPermissions granted = new();
    private ServiceProvider services = null!;
    private int crewMemberId;
    private int pemePurposeId;
    private int unitId;
    private int pemeServiceId;
    private int pemePackageId;
    private int healthFirstId;
    private int medicalOfficerId;
    private int hrManagerId;
    private int manningManagerId;
    private int coordinatorId;
    private int viewerId;
    private int teamLeadId;
    private int operationsHeadId;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString, s =>
        {
            s.AddSingleton<ICurrentPermissions>(granted);
        });
        var demo = database.DemoClientId;
        crewMemberId = await database.ScalarAsync<int>($"""SELECT min("Id") FROM "CrewMembers" WHERE "ClientId" = {demo} AND "IsActive" """);
        pemePurposeId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        unitId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "RequestingUnits" WHERE "ClientId" = {demo} AND "Code" = 'HR-MANNING'""");
        pemeServiceId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalServiceTypes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        pemePackageId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "MedicalPackages" WHERE "ClientId" = {demo} AND "Code" = '{StandardServiceCoverage.SeafarerPemePackageCode}'""");
        healthFirstId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "Clinics" WHERE "ClientId" = {demo} AND "Name" = 'HealthFirst Medical Center'""");

        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IStandardLookupSync>().SyncAllClientsAsync(CancellationToken.None);
        }

        medicalOfficerId = await UserAsync(SystemRoles.MedicalOfficer);
        hrManagerId = await UserAsync(SystemRoles.HrManager);
        manningManagerId = await UserAsync(SystemRoles.ManningManager);
        coordinatorId = await UserAsync(SystemRoles.ClinicCoordinator);
        viewerId = await UserAsync(SystemRoles.Viewer);
        teamLeadId = await UserAsync(SystemRoles.TeamLead);
        operationsHeadId = await UserAsync(SystemRoles.OperationsHead);
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    private async Task<int> UserAsync(string role)
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser("DEMO", $"actions.{role.ToLowerInvariant()}.{Guid.NewGuid():N}@demo.example", $"Actions {role}",
                Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private AsyncServiceScope Demo(int userId, params string[] permissions)
    {
        granted.Set([Permissions.MedicalRequestsView, .. permissions]);
        return TestDatabase.Request(services, database.DemoClientId, userId);
    }

    private static IChangeRequestCommands Commands(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IChangeRequestCommands>();

    private Task<long> CountAsync(string sql) => database.ScalarAsync<long>(sql);

    private async Task<uint> VersionAsync(int id) =>
        (uint)await database.ScalarAsync<long>($"""SELECT xmin::text::bigint FROM "MedicalRequests" WHERE "Id" = {id}""");

    private static byte[] Pdf(string marker) =>
        Encoding.ASCII.GetBytes($"%PDF-1.7\n1 0 obj << /Type /Catalog /Marker ({marker}) >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    /// <summary>A Tuesday far from the days the other tests book, avoiding HealthFirst's holiday closures.</summary>
    private static DateOnly Tuesday(int weeks)
    {
        var manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, manila).DateTime).AddDays(7 * (380 + weeks));
        while (date.DayOfWeek != DayOfWeek.Tuesday)
        {
            date = date.AddDays(1);
        }

        return (date.Month, date.Day) is (12, 25) or (12, 30) or (1, 1) ? date.AddDays(7) : date;
    }

    /// <summary>From now on requests are for a crew member without an open PEME, so the duplicate warning stays out of it.</summary>
    private async Task UseFreeCrewMemberAsync() => crewMemberId = await database.ScalarAsync<int>($"""
        SELECT min(c."Id") FROM "CrewMembers" c WHERE c."ClientId" = {database.DemoClientId} AND c."IsActive"
          AND NOT EXISTS (SELECT 1 FROM "MedicalRequests" r WHERE r."CrewMemberId" = c."Id" AND r."PurposeId" = {pemePurposeId}
                          AND r."Stage" NOT IN ('Draft', 'Completed', 'Rejected', 'Cancelled'))
        """);

    /// <summary>A request the demo user submitted (PEME at HealthFirst, the required documents).</summary>
    private async Task<int> SubmittedRequestAsync(int weeks)
    {
        await using var scope = Demo(database.DemoUserId, [.. Permissions.All.Select(p => p.Code)]);
        var provider = scope.ServiceProvider;
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var created = await provider.GetRequiredService<IMedicalRequestDrafts>().CreateAsync(
            new MedicalRequestDraftInput("MedicalService", null, crewMemberId, pemePurposeId, null, "Urgent", unitId, today.AddDays(3500), null),
            CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, created.Outcome);
        var coverage = await provider.GetRequiredService<IServiceCoverageDrafts>().UpdateAsync(
            created.Saved!.Id,
            new ServiceCoverageInput(created.Saved.Version, "advance", [pemeServiceId], null, pemePackageId, "CompanyCovered", null),
            CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, coverage.Outcome);
        var schedule = await provider.GetRequiredService<IClinicScheduleDrafts>().UpdateAsync(
            created.Saved.Id, new ClinicScheduleInput(coverage.Saved!.Version, "advance", healthFirstId, Tuesday(weeks), "09:00", true), CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, schedule.Result.Outcome);

        string[] required =
        [
            StandardDocumentTypes.CrewInformationSheetCode, StandardDocumentTypes.PreviousMedicalRecordCode,
            StandardDocumentTypes.ValidIdPassportCode, StandardDocumentTypes.VaccinationRecordCode,
            StandardDocumentTypes.RequestFormPemeCode, StandardDocumentTypes.InitialRequirementsChecklistCode,
        ];
        foreach (var code in required)
        {
            var typeId = await database.ScalarAsync<int>(
                $"""SELECT "Id" FROM "DocumentTypes" WHERE "ClientId" = {database.DemoClientId} AND "Code" = '{code}'""");
            var uploaded = await provider.GetRequiredService<IMedicalRequestAttachments>().UploadAsync(
                created.Saved.Id,
                new AttachmentUploadInput(new MemoryStream(Pdf($"{code}-{Guid.NewGuid():N}")), $"{code}.pdf", typeId.ToString(), null),
                CancellationToken.None);
            Assert.Equal(AttachmentOutcome.Saved, uploaded.Outcome);
        }

        var result = await provider.GetRequiredService<ISubmitMedicalRequests>()
            .SubmitAsync(created.Saved.Id, new SubmitInput(schedule.Result.Saved!.Version, true, "Another test request"), Guid.NewGuid().ToString(), CancellationToken.None);
        Assert.Equal(SubmitOutcome.Submitted, result.Outcome);
        return created.Saved.Id;
    }

    private RequestDecisionService Decisions(IServiceProvider provider) => new(
        provider.GetRequiredService<IRequestDecisionStore>(), provider.GetRequiredService<ICurrentUser>(),
        new Granted(Permissions.MedicalRequestsApprove), TimeProvider.System);

    /// <summary>A submitted request the Medical Officer has approved (the request approval, decision 2: unchanged).</summary>
    private async Task<int> ApprovedRequestAsync(int weeks)
    {
        var id = await SubmittedRequestAsync(weeks);
        await database.VerifyDocumentsAsync(id, medicalOfficerId);
        await using var scope = Demo(medicalOfficerId, Permissions.MedicalRequestsApprove);
        var approved = await Decisions(scope.ServiceProvider).ApproveAsync(id, new ApproveInput(await VersionAsync(id), null), Guid.NewGuid().ToString(), CancellationToken.None);
        Assert.Equal(DecideOutcome.Decided, approved.Outcome);
        return id;
    }

    /// <summary>A cancellation effective today, on the client's calendar.</summary>
    private static JsonElement EffectiveToday(bool chargesAcknowledged = false) => JsonDocument.Parse(new CancellationChange(
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime), chargesAcknowledged).ToJson()).RootElement;

    private async Task<ChangeRequestChange> SubmitCancellationAsync(int requestId, string? key = null)
    {
        await using var scope = Demo(database.DemoUserId, Permissions.MedicalRequestsCancel);
        var result = await Commands(scope).CreateAsync(
            requestId,
            new CreateChangeRequestInput("Cancellation", EffectiveToday(), "deployment-changed", Secret, true, await VersionAsync(requestId)),
            key ?? Guid.NewGuid().ToString(),
            CancellationToken.None);
        Assert.True(result.Outcome == ChangeRequestOutcome.Done, $"{result.Outcome} {result.Code}");
        return result.Value!;
    }

    private async Task<ChangeRequestResult<ChangeRequestChange>> DecideAsync(int userId, int instanceId, int level, ApprovalDecisionKind decision, DecideStepInput input)
    {
        await using var scope = Demo(userId);
        return await Commands(scope).DecideAsync(instanceId, level, decision, input, Guid.NewGuid().ToString(), CancellationToken.None);
    }

    private Task<uint> InstanceVersionAsync(int instanceId) =>
        database.ScalarAsync<long>($"""SELECT xmin::text::bigint FROM "ApprovalInstances" WHERE "Id" = {instanceId}""").ContinueWith(t => (uint)t.Result);

    // ---- The seed ----

    [DatabaseFact]
    public async Task EveryClient_HasTheRoles_Policies_AndReasons_MarkedForReview_AndASecondSyncChangesNothing()
    {
        foreach (var client in new[] { database.DemoClientId, database.NewClientId })
        {
            Assert.Equal(5L, await CountAsync($"""
                SELECT count(*) FROM "Roles" WHERE "ClientId" = {client} AND "IsSystem"
                  AND "Code" IN ('HR-MANAGER', 'MANNING-MANAGER', 'TEAM-LEAD', 'OPERATIONS-HEAD', 'CLINIC-COORDINATOR')
                """));
            Assert.Equal(6L, await CountAsync($"""SELECT count(*) FROM "ApprovalPolicies" WHERE "ClientId" = {client} AND "NeedsBusinessReview" """));
            Assert.Equal("HR-MANAGER/Approve/8,MANNING-MANAGER/Approve/8,CLINIC-COORDINATOR/Acknowledge/8", await database.ScalarAsync<string>($"""
                SELECT string_agg(s."ApproverRoleCode" || '/' || s."Kind" || '/' || s."DueWorkingHours", ',' ORDER BY s."Level")
                FROM "ApprovalPolicySteps" s JOIN "ApprovalPolicies" p ON p."Id" = s."PolicyId"
                WHERE p."ClientId" = {client} AND p."ActionType" = 'Cancellation'
                """));
            Assert.Equal((long)StandardApprovals.Reasons.Count, await CountAsync($"""SELECT count(*) FROM "ChangeReasons" WHERE "ClientId" = {client}"""));
            Assert.Equal("1:TEAM-LEAD::8,2:HR-MANAGER:TEAM-LEAD:8,3:OPERATIONS-HEAD:HR-MANAGER:4", await database.ScalarAsync<string>($"""
                SELECT string_agg("Level" || ':' || "RecipientRoleCode" || ':' || array_to_string("CcRoleCodes", '+') || ':' || "ResponseWorkingHours", ',' ORDER BY "Level")
                FROM "EscalationLevels" WHERE "ClientId" = {client} AND "NeedsBusinessReview" AND "IsActive" AND NOT "SendsOutboxEvent"
                """));
        }

        // The new roles see the requests they are routed and discuss them (IM-232), and an escalation's recipients may resolve it.
        // The Manning Manager also sees workforce readiness (workforce-readiness.md, Q6), and verifies deployment clearances (crew-medical-records.md, E6).
        // The HR Manager reads the reports too (reports-analytics.md, R-2).
        Assert.Equal(
            "dashboard.view,medical-requests.assign,medical-requests.export,medical-requests.manage-note-items,medical-requests.post-message,medical-requests.resolve-escalation,medical-requests.respond-clarification,"
            + "medical-requests.view,medical-requests.view-all,medical-requests.view-approvals-queue,medical-requests.view-audit-trail,medical-requests.view-communication,"
            + "medical-requests.view-cost,medical-requests.view-sla-analytics,medical-requests.view-team,reports.view",
            await PermissionsOfAsync("HR-MANAGER"));
        Assert.Equal(
            "crew-records.verify-clearance,dashboard.view,medical-requests.post-message,medical-requests.view,medical-requests.view-approvals-queue,medical-requests.view-communication,medical-requests.view-team,workforce.view", await PermissionsOfAsync("MANNING-MANAGER"));

        Task<string> PermissionsOfAsync(string role) => database.ScalarAsync<string>($"""
            SELECT string_agg(p."Permission", ',' ORDER BY p."Permission") FROM "RolePermissions" p JOIN "Roles" r ON r."Id" = p."RoleId"
            WHERE r."ClientId" = {database.DemoClientId} AND r."Code" = '{role}'
            """);

        // A client's own change survives the next sync.
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            UPDATE "ApprovalPolicies" SET "Name" = 'Edited by the client' WHERE "ClientId" = {database.NewClientId} AND "ActionType" = 'Reopen'
            """));
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IStandardLookupSync>().SyncAllClientsAsync(CancellationToken.None);
        }

        Assert.Equal(6L, await CountAsync($"""SELECT count(*) FROM "ApprovalPolicies" WHERE "ClientId" = {database.NewClientId}"""));
        Assert.Equal("Edited by the client", await database.ScalarAsync<string>(
            $"""SELECT "Name" FROM "ApprovalPolicies" WHERE "ClientId" = {database.NewClientId} AND "ActionType" = 'Reopen'"""));
    }

    // ---- A cancellation, end to end ----

    [DatabaseFact]
    public async Task ACancellation_RunsThroughThreeLevels_WithTheJournal_Notices_AndItsProcessTrackingRow()
    {
        var id = await ApprovedRequestAsync(1);
        var submitted = await SubmitCancellationAsync(id);
        var instanceId = submitted.ApprovalInstanceId!.Value;

        // Level 1's approvers are told; the Manning Manager isn't, yet, and doesn't see it in their queue.
        Assert.Equal(1L, await CountAsync($"""
            SELECT count(*) FROM "InAppNotifications" WHERE "ChangeRequestId" = {submitted.ChangeRequestId} AND "UserId" = {hrManagerId} AND "Kind" = 'ApprovalRequested'
            """));
        await using (var scope = Demo(manningManagerId))
        {
            Assert.DoesNotContain((await scope.ServiceProvider.GetRequiredService<IApprovalQueueQueries>().MineAsync(null, CancellationToken.None))!.Pending,
                i => i.InstanceId == instanceId);
        }

        await using (var scope = Demo(hrManagerId))
        {
            var mine = await scope.ServiceProvider.GetRequiredService<IApprovalQueueQueries>().MineAsync(null, CancellationToken.None);
            var item = Assert.Single(mine!.Pending, i => i.InstanceId == instanceId);
            Assert.Equal((1, ChangeRequestKind.Cancellation, "deployment-changed"), (item.Level, item.Kind, item.ReasonCode));
            Assert.Equal(await database.ScalarAsync<string>($"""SELECT "Name" FROM "CancelReasons" WHERE "ClientId" = {database.DemoClientId} AND "Code" = 'deployment-changed'"""), item.ReasonName);
            Assert.Equal(await database.ScalarAsync<int>($"""SELECT "CrewMemberId" FROM "MedicalRequests" WHERE "Id" = {id}"""), item.CrewId);
            Assert.Equal(await database.ScalarAsync<string>($"""SELECT "FamilyName" || ', ' || "GivenName" FROM "CrewMembers" WHERE "Id" = {item.CrewId}"""), item.CrewName);
        }

        Assert.Equal(ChangeRequestOutcome.Done,
            (await DecideAsync(hrManagerId, instanceId, 1, ApprovalDecisionKind.Approved, new(await InstanceVersionAsync(instanceId)))).Outcome);
        Assert.Equal(ChangeRequestOutcome.Done,
            (await DecideAsync(manningManagerId, instanceId, 2, ApprovalDecisionKind.Approved, new(await InstanceVersionAsync(instanceId)))).Outcome);
        var last = await DecideAsync(coordinatorId, instanceId, 3, ApprovalDecisionKind.Acknowledged, new(await InstanceVersionAsync(instanceId), Source: "Phone"));

        Assert.Equal((ChangeRequestOutcome.Done, ChangeRequestStatus.Applied), (last.Outcome, last.Value!.Status));
        Assert.Equal("Approved", await database.ScalarAsync<string>($"""SELECT "Status" FROM "ApprovalInstances" WHERE "Id" = {instanceId}"""));
        Assert.Equal("Approved,Approved,Acknowledged", await database.ScalarAsync<string>(
            $"""SELECT string_agg("Decision", ',' ORDER BY "Level") FROM "ApprovalStepDecisions" WHERE "InstanceId" = {instanceId}"""));

        // The journal: five Actions rows, ids and codes only.
        Assert.Equal(5L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "Category" = 'Actions'"""));
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "Parameters"::text LIKE '%{Secret}%'"""));
        Assert.Equal(1L, await CountAsync($"""
            SELECT count(*) FROM "InAppNotifications" WHERE "ChangeRequestId" = {submitted.ChangeRequestId} AND "Kind" = 'ApprovalDecided' AND "UserId" = {database.DemoUserId}
            """));

        // Process Tracking: one sub-event, under the step that was in progress (the request was Approved).
        await using (var scope = Demo(database.DemoUserId))
        {
            var tracking = await scope.ServiceProvider.GetRequiredService<IProcessTrackingStore>().ReadAsync(id, CancellationToken.None);
            var fact = Assert.Single(tracking!.ChangeRequests!);
            Assert.Equal((ChangeRequestKind.Cancellation, ChangeRequestStatus.Applied, RequestMilestones.ClinicScheduled), (fact.Kind, fact.Status, fact.ParentKey));
        }
    }

    [DatabaseFact]
    public async Task ARejection_EndsIt_AndSelfApproval_IsRefused()
    {
        var id = await ApprovedRequestAsync(2);
        var submitted = await SubmitCancellationAsync(id);
        var instanceId = submitted.ApprovalInstanceId!.Value;

        // The requester holds no HR Manager role; give it to them to prove the role isn't enough.
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            INSERT INTO "UserRoles" ("ClientId", "UserId", "RoleId", "CreatedAt")
            SELECT {database.DemoClientId}, {database.DemoUserId}, "Id", now() FROM "Roles" WHERE "ClientId" = {database.DemoClientId} AND "Code" = 'HR-MANAGER'
            ON CONFLICT DO NOTHING
            """));
        var own = await DecideAsync(database.DemoUserId, instanceId, 1, ApprovalDecisionKind.Approved, new(await InstanceVersionAsync(instanceId)));
        Assert.Equal((ChangeRequestOutcome.Forbidden, ChangeRequestCodes.OwnChangeRequest), (own.Outcome, own.Code));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            DELETE FROM "UserRoles" WHERE "UserId" = {database.DemoUserId}
              AND "RoleId" = (SELECT "Id" FROM "Roles" WHERE "ClientId" = {database.DemoClientId} AND "Code" = 'HR-MANAGER')
            """));

        var rejected = await DecideAsync(hrManagerId, instanceId, 1, ApprovalDecisionKind.Rejected, new(await InstanceVersionAsync(instanceId), "information-missing"));

        Assert.Equal(ChangeRequestStatus.Rejected, rejected.Value!.Status);
        Assert.Equal("Rejected", await database.ScalarAsync<string>($"""SELECT "Status" FROM "ChangeRequests" WHERE "Id" = {submitted.ChangeRequestId}"""));

        // With nothing pending, a new cancellation may be submitted.
        Assert.Equal(ChangeRequestStatus.PendingApproval, (await SubmitCancellationAsync(id)).Status);
    }

    [DatabaseFact]
    public async Task TwoSubmitsRacing_OnlyOnePasses_AndARetryReplays()
    {
        var id = await ApprovedRequestAsync(3);

        var version = await VersionAsync(id);

        async Task<ChangeRequestResult<ChangeRequestChange>> Submit(string key)
        {
            await using var scope = TestDatabase.Request(services, database.DemoClientId, database.DemoUserId);
            return await Commands(scope).CreateAsync(
                id, new CreateChangeRequestInput("Cancellation", EffectiveToday(), "deployment-changed", null, true, version), key, CancellationToken.None);
        }

        granted.Set([Permissions.MedicalRequestsView, Permissions.MedicalRequestsCancel]);
        var key = Guid.NewGuid().ToString();
        var results = await Task.WhenAll(Submit(key), Submit(Guid.NewGuid().ToString()));

        Assert.Single(results, r => r.Outcome == ChangeRequestOutcome.Done);
        Assert.Single(results, r => r.Outcome == ChangeRequestOutcome.Conflict && r.Code == ChangeRequestConflicts.ChangePending
            || r.Outcome == ChangeRequestOutcome.Replayed);
        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "ChangeRequests" WHERE "MedicalRequestId" = {id} AND "Status" = 'PendingApproval'"""));
        Assert.Contains((await Submit(key)).Outcome, new[] { ChangeRequestOutcome.Replayed, ChangeRequestOutcome.Conflict });
    }

    [DatabaseFact]
    public async Task TheDatabase_RefusesASecondPendingChange_AndChangingADecision()
    {
        var id = await ApprovedRequestAsync(4);
        var submitted = await SubmitCancellationAsync(id);
        var instanceId = submitted.ApprovalInstanceId!.Value;
        await DecideAsync(hrManagerId, instanceId, 1, ApprovalDecisionKind.Approved, new(await InstanceVersionAsync(instanceId)));

        Assert.Equal(UniqueViolation, await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString, $"""
            INSERT INTO "ChangeRequests" ("ClientId", "MedicalRequestId", "Kind", "Status", "PayloadVersion", "Payload", "SubmittedAt", "SubmittedBy", "ApprovalInstanceId", "CreatedAt")
            VALUES ({database.DemoClientId}, {id}, 'Reschedule', 'PendingApproval', 1, '{"{}"}', now(), {database.DemoUserId}, {instanceId}, now())
            """));
        Assert.NotNull(await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString,
            $"""UPDATE "ApprovalStepDecisions" SET "Note" = 'changed' WHERE "InstanceId" = {instanceId}"""));
        Assert.NotNull(await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString,
            $"""DELETE FROM "ApprovalStepDecisions" WHERE "InstanceId" = {instanceId}"""));
        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "ApprovalStepDecisions" WHERE "InstanceId" = {instanceId}"""));
    }

    // ---- Who may open a request (X-7) ----

    [DatabaseFact]
    public async Task AnApproverNamedOnAStep_CanOpenTheRequest_ButNobodyElse_AndNeverAnotherClient()
    {
        var id = await ApprovedRequestAsync(5);

        async Task<bool> Opens(int userId, int clientId)
        {
            await using var scope = TestDatabase.Request(services, clientId, userId);
            return await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>().FindAsync(id, new RequestScopeViewer(userId, false, false, false, []), CancellationToken.None) is not null;
        }

        Assert.False(await Opens(hrManagerId, database.DemoClientId));
        await SubmitCancellationAsync(id);

        Assert.True(await Opens(hrManagerId, database.DemoClientId));
        Assert.True(await Opens(manningManagerId, database.DemoClientId));
        Assert.False(await Opens(viewerId, database.DemoClientId));
        Assert.False(await Opens(hrManagerId, database.NewClientId));

        await using var other = TestDatabase.Request(services, database.NewClientId, hrManagerId);
        granted.Set([Permissions.MedicalRequestsView]);
        Assert.Null(await other.ServiceProvider.GetRequiredService<IChangeRequestQueries>().ListAsync(id, null, null, CancellationToken.None));
        Assert.Empty((await other.ServiceProvider.GetRequiredService<IApprovalQueueQueries>().MineAsync(null, CancellationToken.None))!.Pending);
    }

    [DatabaseFact]
    public async Task WhoeverIsNamedOnTheRequest_CanBeMentioned_AsTheyCanOpenIt()
    {
        var id = await ApprovedRequestAsync(40);
        int[] people = [medicalOfficerId, hrManagerId, manningManagerId, coordinatorId, teamLeadId, operationsHeadId, viewerId];

        // At first who can approve requests or view all of them (medical-request-tracking.md, decision 10), besides its creator.
        Assert.Equal(new[] { medicalOfficerId, hrManagerId, operationsHeadId }.Order(), await MentionableAsync());

        // Level 2: the Team Lead is copied in.
        await EscalatedRequestAsync(id, level: 2);
        Assert.Equal(new[] { medicalOfficerId, hrManagerId, teamLeadId, operationsHeadId }.Order(), await MentionableAsync());

        // A cancellation names its three levels.
        await SubmitCancellationAsync(id);
        Assert.Equal(new[] { medicalOfficerId, hrManagerId, manningManagerId, coordinatorId, teamLeadId, operationsHeadId }.Order(), await MentionableAsync());

        async Task<IEnumerable<int>> MentionableAsync()
        {
            await using var scope = Demo(database.DemoUserId);
            await using var session = await scope.ServiceProvider.GetRequiredService<ICommunicationStore>().BeginAsync(CancellationToken.None);
            return CommunicationRules.Eligible(await session.MentionCandidatesAsync(id, people, CancellationToken.None), ThreadSensitivity.Standard).Order();
        }
    }

    // ---- Decision 2: the request approval stays as it is ----

    [DatabaseFact]
    public async Task ApprovingAndRejectingARequest_StartNoApproval_AndNoChangeRequest()
    {
        var approved = await ApprovedRequestAsync(6);
        var rejected = await SubmittedRequestAsync(7);
        await using (var scope = Demo(medicalOfficerId, Permissions.MedicalRequestsApprove))
        {
            var result = await Decisions(scope.ServiceProvider).RejectAsync(
                rejected, new RejectInput(await VersionAsync(rejected), "Wrong purpose"), Guid.NewGuid().ToString(), CancellationToken.None);
            Assert.Equal(DecideOutcome.Decided, result.Outcome);
        }

        foreach (var id in new[] { approved, rejected })
        {
            Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "ApprovalInstances" WHERE "MedicalRequestId" = {id}"""));
            Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "ChangeRequests" WHERE "MedicalRequestId" = {id}"""));
            Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "Category" = 'Actions'"""));
        }

        Assert.Equal("Approved", await database.ScalarAsync<string>($"""SELECT "Stage" FROM "MedicalRequests" WHERE "Id" = {approved}"""));
        Assert.Equal("Rejected", await database.ScalarAsync<string>($"""SELECT "Stage" FROM "MedicalRequests" WHERE "Id" = {rejected}"""));
    }

    // ---- The migration ----

    [DatabaseFact]
    public async Task TheMigration_GoesDownAndUpAgain_ThroughTheIdempotentScriptTwice_KeepingEveryOtherRow()
    {
        string[] tables = ["ApprovalPolicies", "ApprovalPolicySteps", "ApprovalInstances", "ApprovalStepDecisions", "ChangeRequests", "ChangeRequestAttachments", "ChangeReasons", "EscalationLevels", "EscalationEvents"];
        const string existing = """
            SELECT (SELECT count(*) FROM "MedicalRequests") || ':' || (SELECT count(*) FROM "InAppNotifications") || ':'
                || (SELECT count(*) FROM "MedicalRequestEvents") || ':' || (SELECT count(*) FROM "Roles")
            """;

        // Down needs no change request rows pointing at notifications; the other tests' rows go with the tables.
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, """UPDATE "InAppNotifications" SET "ChangeRequestId" = NULL"""));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, """DELETE FROM "InAppNotifications" WHERE "Kind" IN ('ApprovalRequested', 'ApprovalDecided', 'EscalationRaised', 'EscalationUpdated') OR "Kind" LIKE 'Clarification%' OR "OutboxMessageId" IS NOT NULL"""));
        var before = await database.ScalarAsync<string>(existing);

        string all;
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Infrastructure.Persistence.ImmunoCareDbContext>();
            var migrator = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(db);
            var migrations = Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.GetMigrations(db.Database).ToList();
            var index = migrations.FindIndex(m => m.EndsWith("_RequestActionApprovals", StringComparison.Ordinal));
            await migrator.MigrateAsync(migrations[index - 1]);
            all = migrator.GenerateScript(options: Microsoft.EntityFrameworkCore.Migrations.MigrationsSqlGenerationOptions.Idempotent);
        }

        Assert.All(tables, table => Assert.True(database.ScalarAsync<bool>($"""SELECT to_regclass('"{table}"') IS NULL""").Result));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, all));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, all));

        // The rights come back through --migrate's grant step, and the seed through the start-up sync, as in a deployment.
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>().GrantRuntimeAccessAsync(database.RuntimeRole, CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<IStandardLookupSync>().SyncAllClientsAsync(CancellationToken.None);
        }

        Assert.Equal(before, await database.ScalarAsync<string>(existing));
        Assert.All(tables, table => Assert.True(database.ScalarAsync<bool>($"""SELECT to_regclass('"{table}"') IS NOT NULL""").Result));
        Assert.Equal(1L, await CountAsync("""SELECT count(*) FROM pg_trigger WHERE tgname = 'TR_ApprovalStepDecisions_AppendOnly'"""));
        Assert.Equal(6L, await CountAsync($"""SELECT count(*) FROM "ApprovalPolicies" WHERE "ClientId" = {database.DemoClientId}"""));

        // And the tables work again for the runtime account.
        var id = await ApprovedRequestAsync(8);
        Assert.Equal(ChangeRequestStatus.PendingApproval, (await SubmitCancellationAsync(id)).Status);
    }

    private sealed class Granted(params string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }

    /// <summary>The caller's permissions, changed per step (the API reads them from the access token).</summary>
    private sealed class GrantedPermissions : ICurrentPermissions
    {
        private HashSet<string> codes = [];

        public void Set(IEnumerable<string> permissions) => codes = [.. permissions];

        public bool Has(string permission) => codes.Contains(permission);
    }
}
