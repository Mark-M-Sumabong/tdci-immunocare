using System.Security.Cryptography;
using System.Text;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Cancel and Edit, Module 2 (medical-request-actions.md): the services on a real PostgreSQL as the API's runtime
/// account, the slot a cancellation releases, the append-only edit history, and the RequestActionsData migration run twice.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class RequestActionsTests(TestDatabase database) : IAsyncLifetime
{
    private ServiceProvider services = null!;
    private int crewMemberId;
    private int deploymentId;
    private int otherCrewDeploymentId;
    private int pemePurposeId;
    private int unitId;
    private int otherUnitId;
    private int pemeServiceId;
    private int pemePackageId;
    private int healthFirstId;
    private int medicalOfficerId;
    private int crewingOfficerId;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        var demo = database.DemoClientId;
        crewMemberId = await database.ScalarAsync<int>(
            $"""SELECT min("CrewMemberId") FROM "CrewDeployments" WHERE "ClientId" = {demo} AND "Status" = 'Planned'""");
        deploymentId = await database.ScalarAsync<int>(
            $"""SELECT min("Id") FROM "CrewDeployments" WHERE "CrewMemberId" = {crewMemberId} AND "Status" = 'Planned'""");
        otherCrewDeploymentId = await database.ScalarAsync<int>(
            $"""SELECT min("Id") FROM "CrewDeployments" WHERE "ClientId" = {demo} AND "CrewMemberId" <> {crewMemberId} AND "Status" = 'Planned'""");
        pemePurposeId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        unitId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "RequestingUnits" WHERE "ClientId" = {demo} AND "Code" = 'HR-MANNING'""");
        otherUnitId = await database.ScalarAsync<int>(
            $"""SELECT min("Id") FROM "RequestingUnits" WHERE "ClientId" = {demo} AND "IsActive" AND "Id" <> {unitId}""");
        pemeServiceId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalServiceTypes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        pemePackageId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "MedicalPackages" WHERE "ClientId" = {demo} AND "Code" = '{StandardServiceCoverage.SeafarerPemePackageCode}'""");
        healthFirstId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "Clinics" WHERE "ClientId" = {demo} AND "Name" = 'HealthFirst Medical Center'""");
        medicalOfficerId = await UserAsync(SystemRoles.MedicalOfficer);
        crewingOfficerId = await UserAsync(SystemRoles.CrewingOfficer);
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

    private AsyncServiceScope Demo(int? userId = null) => TestDatabase.Request(services, database.DemoClientId, userId ?? database.DemoUserId);

    private static DateOnly ManilaToday() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);

    /// <summary>A Friday far from the days the other tests book, avoiding HealthFirst's holiday closures.</summary>
    private static DateOnly Friday(int weeks)
    {
        var date = ManilaToday().AddDays(7 * (240 + weeks));
        while (date.DayOfWeek != DayOfWeek.Friday)
        {
            date = date.AddDays(1);
        }

        return (date.Month, date.Day) is (12, 25) or (12, 30) or (1, 1) ? date.AddDays(7) : date;
    }

    private static DateOnly Target => ManilaToday().AddDays(2000);

    private static byte[] Pdf(string marker) =>
        Encoding.ASCII.GetBytes($"%PDF-1.7\n1 0 obj << /Type /Catalog /Marker ({marker}) >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    private async Task<int> TypeIdAsync(string code) =>
        await database.ScalarAsync<int>($"""SELECT "Id" FROM "DocumentTypes" WHERE "ClientId" = {database.DemoClientId} AND "Code" = '{code}'""");

    private static string NewKey() => Guid.NewGuid().ToString();

    /// <summary>A request of the demo user for the crew member with a planned deployment, submitted (PEME at HealthFirst at 09:00).</summary>
    private async Task<int> SubmittedRequestAsync(DateOnly day)
    {
        await using var scope = Demo();
        var provider = scope.ServiceProvider;
        var created = await provider.GetRequiredService<IMedicalRequestDrafts>().CreateAsync(
            new MedicalRequestDraftInput("MedicalService", null, crewMemberId, pemePurposeId, null, "Standard", unitId, Target, null),
            CancellationToken.None);
        var coverage = await provider.GetRequiredService<IServiceCoverageDrafts>().UpdateAsync(
            created.Saved!.Id,
            new ServiceCoverageInput(created.Saved.Version, "advance", [pemeServiceId], null, pemePackageId, "CompanyCovered", null),
            CancellationToken.None);
        var schedule = await provider.GetRequiredService<IClinicScheduleDrafts>().UpdateAsync(
            created.Saved.Id, new ClinicScheduleInput(coverage.Saved!.Version, "advance", healthFirstId, day, "09:00", null), CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, schedule.Result.Outcome);
        foreach (var code in new[]
                 {
                     StandardDocumentTypes.CrewInformationSheetCode, StandardDocumentTypes.PreviousMedicalRecordCode,
                     StandardDocumentTypes.ValidIdPassportCode, StandardDocumentTypes.VaccinationRecordCode,
                     StandardDocumentTypes.RequestFormPemeCode, StandardDocumentTypes.InitialRequirementsChecklistCode,
                 })
        {
            var uploaded = await provider.GetRequiredService<IMedicalRequestAttachments>().UploadAsync(
                created.Saved.Id,
                new AttachmentUploadInput(new MemoryStream(Pdf($"{code}-{Guid.NewGuid():N}")), $"{code}.pdf", (await TypeIdAsync(code)).ToString(), null),
                CancellationToken.None);
            Assert.Equal(AttachmentOutcome.Saved, uploaded.Outcome);
        }

        var submitted = await provider.GetRequiredService<ISubmitMedicalRequests>().SubmitAsync(
            created.Saved.Id, new SubmitInput(schedule.Result.Saved!.Version, true), NewKey(), CancellationToken.None);
        Assert.Equal(SubmitOutcome.Submitted, submitted.Outcome);
        return created.Saved.Id;
    }

    private async Task ApproveAsync(int id)
    {
        await database.VerifyDocumentsAsync(id, medicalOfficerId);
        await using var scope = Demo(medicalOfficerId);
        var provider = scope.ServiceProvider;
        var decided = await new RequestDecisionService(
                provider.GetRequiredService<IRequestDecisionStore>(), provider.GetRequiredService<ICurrentUser>(),
                new Granted(Permissions.MedicalRequestsApprove), TimeProvider.System)
            .ApproveAsync(id, new ApproveInput(await VersionAsync(id), null), NewKey(), CancellationToken.None);
        Assert.Equal(DecideOutcome.Decided, decided.Outcome);
    }

    private async Task<uint> VersionAsync(int id) =>
        (uint)await database.ScalarAsync<long>($"""SELECT xmin::text::bigint FROM "MedicalRequests" WHERE "Id" = {id}""");

    /// <summary>The creator (who can create) by default; the medical officer is given the approve permission.</summary>
    private static RequestActionService Actions(IServiceProvider provider, params string[] granted) => new(
        provider.GetRequiredService<IRequestActionStore>(), provider.GetRequiredService<IWorkingCalendars>(),
        provider.GetRequiredService<ICurrentUser>(), new Granted(granted), TimeProvider.System);

    private async Task<RequestActionResult> CancelAsync(int id, uint version, string key, string code = "no-longer-required", string? note = null, int? userId = null, params string[] granted)
    {
        await using var scope = Demo(userId);
        return await Actions(scope.ServiceProvider, granted.Length == 0 ? [Permissions.MedicalRequestsCreate] : granted)
            .CancelAsync(id, new CancelInput(version, code, note), key, CancellationToken.None);
    }

    private async Task<RequestActionResult> EditAsync(int id, EditDetailsInput input, string key, int? userId = null, params string[] granted)
    {
        await using var scope = Demo(userId);
        return await Actions(scope.ServiceProvider, granted.Length == 0 ? [Permissions.MedicalRequestsCreate] : granted)
            .EditDetailsAsync(id, input, key, CancellationToken.None);
    }

    private async Task<int> BookingsAsync(DateOnly day)
    {
        await using var scope = Demo();
        var bookings = await scope.ServiceProvider.GetRequiredService<IClinicScheduleStore>()
            .CountBookingsAsync([healthFirstId], day, day, null, CancellationToken.None);
        return bookings.Count(healthFirstId, day, new TimeOnly(9, 0));
    }

    // ---- Cancel ----

    [DatabaseFact]
    public async Task ACancellation_IsSaved_WithItsHistoryAndOutbox_AndReleasesTheSlot()
    {
        var day = Friday(1);
        var id = await SubmittedRequestAsync(day);
        await ApproveAsync(id);
        Assert.Equal(1, await BookingsAsync(day));
        var key = NewKey();

        var result = await CancelAsync(id, await VersionAsync(id), key, "other", "Crew member resigned before joining.");

        Assert.Equal(ActionOutcome.Done, result.Outcome);
        Assert.Equal(await VersionAsync(id), result.Result!.Version);
        Assert.Equal($"Cancelled other {database.DemoUserId}", await database.ScalarAsync<string>($"""
            SELECT "Stage" || ' ' || "CancelReasonCode" || ' ' || "CancelledBy" FROM "MedicalRequests" WHERE "Id" = {id} AND "CancelledAt" IS NOT NULL
            """));
        Assert.Equal($"Approved>Cancelled Crew member resigned before joining. {key}", await database.ScalarAsync<string>($"""
            SELECT "FromStatus" || '>' || "ToStatus" || ' ' || "Note" || ' ' || "IdempotencyKey"::text
            FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id} AND "ToStatus" = 'Cancelled'
            """));
        var payload = await database.ScalarAsync<string>($"""
            SELECT "Payload"::text FROM "OutboxMessages" WHERE "Type" = 'MedicalRequestCancelled' AND ("Payload" ->> 'requestId')::int = {id}
            """);
        Assert.Contains("\"reasonCode\": \"other\"", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("resigned", payload, StringComparison.Ordinal);
        Assert.Equal(0, await BookingsAsync(day));

        // The SLA outcome, in the same transaction (SLA tab, C1): no SLA result, so never in a rate.
        Assert.Equal("Cancelled:none:none:False", await database.ScalarAsync<string>($"""
            SELECT "Outcome" || ':' || COALESCE("SlaResult", 'none') || ':' || COALESCE("SlaDays"::text, 'none') || ':'
                || CASE WHEN "Backfilled" THEN 'True' ELSE 'False' END
            FROM "MedicalRequestSlaOutcomes" WHERE "MedicalRequestId" = {id} AND "EndedAt" = (SELECT "CancelledAt" FROM "MedicalRequests" WHERE "Id" = {id})
            """));

        // The Overview's cancellation record (C6): the reason's name, who and when.
        await using (var scope = Demo())
        {
            var data = (await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>().FindAsync(id, database.DemoUserId, false, CancellationToken.None))!;
            Assert.Equal(("other", "Other", database.DemoUserId), (data.Cancellation!.ReasonCode, data.Cancellation.ReasonName, data.Cancellation.CancelledBy));
            Assert.Equal(OverviewLayouts.Cancelled, OverviewLayouts.For(data));
        }

        // A double click answers the same; the key can't then edit, and the closed request refuses another cancel.
        var replay = await CancelAsync(id, result.Result.Version, key);
        Assert.Equal((ActionOutcome.Replayed, MedicalRequestStage.Cancelled), (replay.Outcome, replay.Result!.Status));
        Assert.Equal(ActionOutcome.KeyReused, (await EditAsync(id, new EditDetailsInput(result.Result.Version, "Urgent", Target, unitId, null, null), key)).Outcome);
        var again = await CancelAsync(id, result.Result.Version, NewKey());
        Assert.Equal((ActionOutcome.WrongStatus, ClosedRequests.Code), (again.Outcome, again.Code));
        Assert.Equal(1L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id} AND "ToStatus" = 'Cancelled'"""));
    }

    [DatabaseFact]
    public async Task ACancellation_WhoseSlaOutcomeCantBeWritten_IsRolledBack()
    {
        var id = await SubmittedRequestAsync(Friday(40));
        var version = await VersionAsync(id);

        // An outcome row already there (it can't be, outside this test): the action's own insert then fails.
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            INSERT INTO "MedicalRequestSlaOutcomes" ("ClientId", "MedicalRequestId", "PurposeId", "Outcome", "EndedAt", "EndedMonth", "TargetWorkingDays", "Backfilled", "CreatedAt")
            SELECT "ClientId", "Id", "PurposeId", 'Cancelled', now(), date_trunc('month', now())::date, 5, FALSE, now() FROM "MedicalRequests" WHERE "Id" = {id}
            """));

        await Assert.ThrowsAnyAsync<DbUpdateException>(() => CancelAsync(id, version, NewKey()));

        // Nothing of the action was kept: the status, the history and the outbox are as before.
        Assert.Equal("PendingApproval", await database.ScalarAsync<string>($"""SELECT "Stage" FROM "MedicalRequests" WHERE "Id" = {id}"""));
        Assert.Equal(version, await VersionAsync(id));
        Assert.Equal(0L, await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id} AND "ToStatus" = 'Cancelled'"""));
        Assert.Equal(0L, await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "OutboxMessages" WHERE "Type" = 'MedicalRequestCancelled' AND ("Payload" ->> 'requestId')::int = {id}"""));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""DELETE FROM "MedicalRequestSlaOutcomes" WHERE "MedicalRequestId" = {id}"""));
    }

    [DatabaseFact]
    public async Task AnApprover_CancelsAPendingRequest_SomeoneElse_CannotOpenIt_AndAStaleVersionSavesNothing()
    {
        var id = await SubmittedRequestAsync(Friday(2));
        var version = await VersionAsync(id);

        var stranger = await CancelAsync(id, version, NewKey(), userId: crewingOfficerId, granted: Permissions.MedicalRequestsCreate);
        var stale = await CancelAsync(id, version - 1, NewKey(), userId: medicalOfficerId, granted: Permissions.MedicalRequestsApprove);
        Assert.Equal(ActionOutcome.NotFound, stranger.Outcome);
        Assert.Equal(ActionOutcome.StaleVersion, stale.Outcome);
        Assert.Equal("PendingApproval", await database.ScalarAsync<string>($"""SELECT "Stage" FROM "MedicalRequests" WHERE "Id" = {id}"""));

        var cancelled = await CancelAsync(id, version, NewKey(), "duplicate-request", userId: medicalOfficerId, granted: Permissions.MedicalRequestsApprove);

        Assert.Equal(ActionOutcome.Done, cancelled.Outcome);
        Assert.Equal(medicalOfficerId, await database.ScalarAsync<int>($"""SELECT "CancelledBy" FROM "MedicalRequests" WHERE "Id" = {id}"""));
    }

    [DatabaseFact]
    public async Task TheCancellationColumns_AreCheckedTogether_AndOnlyForACancelledRequest()
    {
        var id = await SubmittedRequestAsync(Friday(3));

        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequests" SET "CancelReasonCode" = 'other' WHERE "Id" = {id}"""));
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequests" SET "CancelReasonCode" = 'other', "CancelledBy" = {database.DemoUserId}, "CancelledAt" = now() WHERE "Id" = {id}"""));
    }

    // ---- Edit ----

    [DatabaseFact]
    public async Task AnEdit_SavesTheChangedFields_InAnAppendOnlyHistory_WithAnOutboxOfFieldNames()
    {
        var id = await SubmittedRequestAsync(Friday(4));
        var key = NewKey();
        var input = new EditDetailsInput(await VersionAsync(id), "Critical", Target.AddDays(-1), otherUnitId, deploymentId, "Bring the yellow card.");

        var result = await EditAsync(id, input, key);

        Assert.Equal(ActionOutcome.Done, result.Outcome);
        Assert.Equal(["priority", "targetCompletionDate", "requestingUnitId", "deploymentId", "remarks"], result.ChangedFields);
        Assert.Equal($"Critical {otherUnitId} {deploymentId} Bring the yellow card.", await database.ScalarAsync<string>($"""
            SELECT "Priority" || ' ' || "RequestingUnitId" || ' ' || "DeploymentId" || ' ' || "Remarks" FROM "MedicalRequests" WHERE "Id" = {id}
            """));
        Assert.Equal($"priority,targetCompletionDate,requestingUnitId,deploymentId,remarks {database.DemoUserId} {key}", await database.ScalarAsync<string>($"""
            SELECT "ChangedFields" || ' ' || "EditedBy" || ' ' || "IdempotencyKey"::text FROM "MedicalRequestDetailEdits" WHERE "MedicalRequestId" = {id}
            """));
        var payload = await database.ScalarAsync<string>($"""
            SELECT "Payload"::text FROM "OutboxMessages" WHERE "Type" = 'MedicalRequestEdited' AND ("Payload" ->> 'requestId')::int = {id}
            """);
        Assert.Contains("\"remarks\"", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("yellow", payload, StringComparison.Ordinal);

        // A replay answers the same and saves nothing more; the history refuses changes, even from the owner.
        var replay = await EditAsync(id, input, key);
        Assert.Equal((ActionOutcome.Replayed, result.Result!.Version), (replay.Outcome, replay.Result!.Version));
        Assert.Equal(1L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestDetailEdits" WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal("42501", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequestDetailEdits" SET "ChangedFields" = 'remarks' WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal("42501", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""DELETE FROM "MedicalRequestDetailEdits" WHERE "MedicalRequestId" = {id}"""));
    }

    [DatabaseFact]
    public async Task TheEditableDetails_SentBackUnchanged_LeaveNoTrace_AndTheVersionStays()
    {
        var id = await SubmittedRequestAsync(Friday(5));
        var version = await VersionAsync(id);
        RequestActionResult read;
        await using (var scope = Demo())
        {
            read = await Actions(scope.ServiceProvider, Permissions.MedicalRequestsCreate).EditableDetailsAsync(id, CancellationToken.None);
        }

        // What the dialog starts from, sent back as it is.
        var details = read.Details!;
        Assert.Equal(new EditableDetails(id, version, crewMemberId, MedicalRequestPriority.Standard, Target, unitId, null, null), details);
        var result = await EditAsync(
            id,
            new EditDetailsInput(details.Version, details.Priority.ToString(), details.TargetCompletionDate, details.RequestingUnitId, details.DeploymentId, details.Remarks),
            NewKey());

        Assert.Equal(ActionOutcome.Done, result.Outcome);
        Assert.Empty(result.ChangedFields!);
        Assert.Equal(version, await VersionAsync(id));
        Assert.Equal(0L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestDetailEdits" WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal(0L, await database.ScalarAsync<long>($"""
            SELECT count(*) FROM "OutboxMessages" WHERE "Type" = 'MedicalRequestEdited' AND ("Payload" ->> 'requestId')::int = {id}
            """));
    }

    [DatabaseFact]
    public async Task AnEdit_RefusesAnotherCrewMembersDeployment_AnApprover_AndAnApprovedRequest()
    {
        var id = await SubmittedRequestAsync(Friday(6));
        var version = await VersionAsync(id);

        var mismatch = await EditAsync(id, new EditDetailsInput(version, "Standard", Target, unitId, otherCrewDeploymentId, null), NewKey());
        var approver = await EditAsync(id, new EditDetailsInput(version, "Urgent", Target, unitId, null, null), NewKey(), medicalOfficerId, Permissions.MedicalRequestsApprove);
        await ApproveAsync(id);
        var approved = await EditAsync(id, new EditDetailsInput(await VersionAsync(id), "Urgent", Target, unitId, null, null), NewKey());

        Assert.Equal([MedicalRequestDraftValidator.DeploymentMismatch], mismatch.Errors![MedicalRequestFields.DeploymentId]);
        Assert.Equal(ActionOutcome.Forbidden, approver.Outcome);
        Assert.Equal((ActionOutcome.WrongStatus, ActionCodes.WrongStatus), (approved.Outcome, approved.Code));
        Assert.Equal(0L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestDetailEdits" WHERE "MedicalRequestId" = {id}"""));
    }

    // ---- Reasons ----

    [DatabaseFact]
    public async Task TheReasons_AreOfferedToWhoeverCanOpenTheRequest_AndEveryClientHasThem()
    {
        var id = await SubmittedRequestAsync(Friday(7));

        await using (var scope = Demo())
        {
            var reasons = await Actions(scope.ServiceProvider, Permissions.MedicalRequestsCreate).CancelReasonsAsync(id, CancellationToken.None);
            Assert.Equal(["crew-unavailable", "deployment-changed", "duplicate-request", "no-longer-required", "other"], reasons!.Select(r => r.Code));
            Assert.Equal(["other"], reasons!.Where(r => r.RequiresNote).Select(r => r.Code));
        }

        await using (var scope = Demo(crewingOfficerId))
        {
            Assert.Null(await Actions(scope.ServiceProvider, Permissions.MedicalRequestsCreate).CancelReasonsAsync(id, CancellationToken.None));
        }

        foreach (var client in new[] { database.DemoClientId, database.NewClientId })
        {
            Assert.Equal(5L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "CancelReasons" WHERE "ClientId" = {client} AND "IsActive" """));
        }
    }

    [DatabaseFact]
    public async Task TheDataMigration_GivesExistingClientsTheReasons_ProtectsTheEdits_AndRunsTwice()
    {
        var name = $"{database.DatabaseName}_actions";
        var server = TestDatabase.ServerConnectionString!;
        await TestDatabase.TryExecuteAsync(server, $"""CREATE DATABASE "{name}";""");
        var fresh = new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString;
        try
        {
            string beforeActions, all;
            await using (var owner = TestDatabase.Services(fresh))
            await using (var scope = owner.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
                var migrator = db.GetService<IMigrator>();
                var migrations = db.Database.GetMigrations().ToList();
                var schema = migrations.FindIndex(m => m.EndsWith("_RequestActions", StringComparison.Ordinal));
                beforeActions = migrator.GenerateScript(toMigration: migrations[schema - 1], options: MigrationsSqlGenerationOptions.Idempotent);
                all = migrator.GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
            }

            // A client from before the feature gets the five reasons; a second run adds none.
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, beforeActions));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, """
                INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES ('OLDCO', 'Old Co', 'Asia/Manila', TRUE, now());
                """));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, all));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, all));

            Assert.Equal("crew-unavailable,deployment-changed,duplicate-request,no-longer-required,other", await database.ScalarAsync<string>(
                """SELECT string_agg("Code", ',' ORDER BY "SortOrder") FROM "CancelReasons" """, fresh));
            Assert.Equal(1L, await database.ScalarAsync<long>(
                """SELECT count(*) FROM pg_trigger WHERE tgname = 'TR_MedicalRequestDetailEdits_AppendOnly'""", fresh));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await TestDatabase.TryExecuteAsync(server, $"""DROP DATABASE IF EXISTS "{name}" WITH (FORCE);""");
        }
    }

    private sealed class Granted(params string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }
}
