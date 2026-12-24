using System.Security.Cryptography;
using System.Text;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// The Clinic Scheduled stage, Module 2 (medical-request-detail.md, section 10): Confirm Schedule, Reschedule and
/// stage uploads on a real PostgreSQL as the API's runtime account, and the ClinicSchedulingData migration run twice.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ClinicSchedulingTests(TestDatabase database) : IAsyncLifetime
{
    private ServiceProvider services = null!;
    private int crewMemberId;
    private int pemePurposeId;
    private int unitId;
    private int pemeServiceId;
    private int pemePackageId;
    private int healthFirstId;
    private int medicalOfficerId;
    private int schedulerId;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        var demo = database.DemoClientId;
        crewMemberId = await database.ScalarAsync<int>($"""SELECT max("Id") FROM "CrewMembers" WHERE "ClientId" = {demo} AND "IsActive" """);
        pemePurposeId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        unitId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "RequestingUnits" WHERE "ClientId" = {demo} AND "Code" = 'HR-MANNING'""");
        pemeServiceId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalServiceTypes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        pemePackageId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "MedicalPackages" WHERE "ClientId" = {demo} AND "Code" = '{StandardServiceCoverage.SeafarerPemePackageCode}'""");
        healthFirstId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "Clinics" WHERE "ClientId" = {demo} AND "Name" = 'HealthFirst Medical Center'""");
        medicalOfficerId = await UserAsync(SystemRoles.MedicalOfficer);
        schedulerId = await UserAsync(SystemRoles.CrewingOfficer);
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    private async Task<int> UserAsync(string role)
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser("DEMO", $"schedule.{role.ToLowerInvariant()}.{Guid.NewGuid():N}@demo.example", $"Schedule {role}",
                Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private AsyncServiceScope Demo(int? userId = null) => TestDatabase.Request(services, database.DemoClientId, userId ?? database.DemoUserId);

    private static DateOnly ManilaToday() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);

    /// <summary>A Tuesday well after the ones the other tests book, avoiding HealthFirst's holiday closures.</summary>
    private static DateOnly Tuesday(int weeks)
    {
        var date = ManilaToday().AddDays(7 * (60 + weeks));
        while (date.DayOfWeek != DayOfWeek.Tuesday)
        {
            date = date.AddDays(1);
        }

        return (date.Month, date.Day) is (12, 25) or (12, 30) or (1, 1) ? date.AddDays(7) : date;
    }

    private static byte[] Pdf(string marker) =>
        Encoding.ASCII.GetBytes($"%PDF-1.7\n1 0 obj << /Type /Catalog /Marker ({marker}) >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    private async Task<int> TypeIdAsync(string code) =>
        await database.ScalarAsync<int>($"""SELECT "Id" FROM "DocumentTypes" WHERE "ClientId" = {database.DemoClientId} AND "Code" = '{code}'""");

    /// <summary>A request of the demo user, submitted (PEME at HealthFirst), and approved by the medical officer.</summary>
    private async Task<int> ApprovedRequestAsync(DateOnly day, string time)
    {
        int id;
        uint version;
        await using (var scope = Demo())
        {
            var provider = scope.ServiceProvider;
            var created = await provider.GetRequiredService<IMedicalRequestDrafts>().CreateAsync(
                new MedicalRequestDraftInput("MedicalService", null, crewMemberId, pemePurposeId, null, "Urgent", unitId, ManilaToday().AddDays(600), null),
                CancellationToken.None);
            var coverage = await provider.GetRequiredService<IServiceCoverageDrafts>().UpdateAsync(
                created.Saved!.Id,
                new ServiceCoverageInput(created.Saved.Version, "advance", [pemeServiceId], null, pemePackageId, "CompanyCovered", null),
                CancellationToken.None);
            var schedule = await provider.GetRequiredService<IClinicScheduleDrafts>().UpdateAsync(
                created.Saved.Id, new ClinicScheduleInput(coverage.Saved!.Version, "advance", healthFirstId, day, time, null), CancellationToken.None);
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
                created.Saved.Id, new SubmitInput(schedule.Result.Saved!.Version, true), Guid.NewGuid().ToString(), CancellationToken.None);
            Assert.Equal(SubmitOutcome.Submitted, submitted.Outcome);
            (id, version) = (created.Saved.Id, submitted.Submitted!.Version);
        }

        await using (var scope = Demo(medicalOfficerId))
        {
            var provider = scope.ServiceProvider;
            await database.VerifyDocumentsAsync(id, medicalOfficerId);
            var decided = await new RequestDecisionService(
                    provider.GetRequiredService<IRequestDecisionStore>(), provider.GetRequiredService<ICurrentUser>(),
                    new Granted(Permissions.MedicalRequestsApprove), TimeProvider.System)
                .ApproveAsync(id, new ApproveInput(version, null), Guid.NewGuid().ToString(), CancellationToken.None);
            Assert.Equal(DecideOutcome.Decided, decided.Outcome);
        }

        return id;
    }

    private RequestSchedulingService Scheduling(IServiceProvider provider, int max = 3) => new(
        provider.GetRequiredService<IRequestSchedulingStore>(), provider.GetRequiredService<ICurrentUser>(),
        new Granted(Permissions.MedicalRequestsSchedule, Permissions.MedicalRequestsApprove), new SchedulingSettings { MaxReschedules = max },
        TimeProvider.System);

    private async Task<ScheduleResult> ConfirmAsync(int id, uint version, string key, DateOnly? date = null, string? time = null, int? documentId = null)
    {
        await using var scope = Demo(schedulerId);
        return await Scheduling(scope.ServiceProvider)
            .ConfirmAsync(id, new ConfirmScheduleInput(version, date, time, "WC-PEME-2026-10402", documentId), key, CancellationToken.None);
    }

    private async Task<ScheduleResult> RescheduleAsync(int id, uint version, string key, DateOnly date, string time, string? note = null, int max = 3)
    {
        await using var scope = Demo(schedulerId);
        return await Scheduling(scope.ServiceProvider, max)
            .RescheduleAsync(id, new RescheduleInput(version, healthFirstId, date, time, "crew-unavailable", note, null), key, CancellationToken.None);
    }

    private async Task<StageUploadResult> UploadAsync(int id, string marker)
    {
        await using var scope = Demo(schedulerId);
        var provider = scope.ServiceProvider;
        var service = new StageDocumentService(
            provider.GetRequiredService<IStageDocumentStore>(), provider.GetRequiredService<IFileStorage>(), new AcceptAllScanner(),
            provider.GetRequiredService<ICurrentUser>(), new Granted(Permissions.MedicalRequestsUploadDocuments, Permissions.MedicalRequestsApprove),
            TimeProvider.System);
        return await service.UploadAsync(
            id,
            new StageDocumentUploadInput(new MemoryStream(Pdf(marker)), "confirmation.pdf",
                (await TypeIdAsync(StandardDocumentTypes.AppointmentConfirmationCode)).ToString()),
            CancellationToken.None);
    }

    private async Task<RequestDetailData> FindAsync(int id)
    {
        await using var scope = Demo();
        return (await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>().FindAsync(id, database.DemoUserId, false, CancellationToken.None))!;
    }

    private static string NewKey() => Guid.NewGuid().ToString();

    // ---- Confirm Schedule ----

    [DatabaseFact]
    public async Task AConfirmation_IsSaved_WithItsProceduresHistoryOutboxAndChangeHistory_AndTheStoreReadsIt()
    {
        var day = Tuesday(1);
        var id = await ApprovedRequestAsync(day, "09:00");
        var uploaded = await UploadAsync(id, $"confirmation-{Guid.NewGuid():N}");
        Assert.Equal((StageUploadOutcome.Uploaded, DocumentStage.ClinicScheduling), (uploaded.Outcome, uploaded.Document!.Stage));
        var key = NewKey();

        var result = await ConfirmAsync(id, (await FindAsync(id)).Version, key, documentId: uploaded.Document.Id);

        Assert.Equal((ScheduleOutcome.Done, MedicalRequestStage.Scheduled), (result.Outcome, result.Result!.Status));
        var data = await FindAsync(id);
        Assert.Equal((MedicalRequestStage.Scheduled, result.Result.Version), (data.Stage, data.Version));
        Assert.Equal(("WC-PEME-2026-10402", (int?)schedulerId, 0), (data.Confirmation!.ReferenceNumber, data.Confirmation.ConfirmedBy, data.Confirmation.RescheduleCount));
        Assert.Equal((day, new TimeOnly(9, 0)), (data.AppointmentDate!.Value, data.Schedule!.StartTime!.Value));
        Assert.NotNull(data.Schedule.ClinicId);
        Assert.Equal(uploaded.Document.Id, await database.ScalarAsync<int>(
            $"""SELECT "ScheduleConfirmationDocumentId" FROM "MedicalRequests" WHERE "Id" = {id}"""));
        Assert.Equal(key, await database.ScalarAsync<string>(
            $"""SELECT "IdempotencyKey"::text FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id} AND "ToStatus" = 'Scheduled'"""));

        // The standard package's seven procedures (its two deliverables aren't), the evaluation pending.
        await using (var scope = Demo())
        {
            var procedures = await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>().ProceduresAsync(id, CancellationToken.None);
            Assert.Equal(7, procedures.Count);
            Assert.DoesNotContain(procedures, p => p.Kind == ProcedureKind.Deliverable);
            Assert.Equal(("Fit-to-Work Evaluation", ProcedureStatus.Pending), (procedures[^1].Name, procedures[^1].Status));
            Assert.Equal(("Drug & Alcohol Test", true), (procedures[^2].Name, procedures[^2].Conditional));
            Assert.All(procedures.Take(procedures.Count - 1), p => Assert.Equal(ProcedureStatus.Scheduled, p.Status));

            var documents = await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>().IncludedAttachmentsAsync(id, CancellationToken.None);
            Assert.Equal(DocumentStage.ClinicScheduling, documents.Single(d => d.Id == uploaded.Document.Id).Stage);
            Assert.Equal(6, documents.Count(d => d.Stage == DocumentStage.RequestCreation));
        }

        // The outbox message: ids and times only, never the reference.
        var payload = await database.ScalarAsync<string>($"""
            SELECT "Payload"::text FROM "OutboxMessages" WHERE "Type" = 'MedicalRequestScheduled' AND ("Payload" ->> 'requestId')::int = {id}
            """);
        Assert.Contains($"\"confirmedBy\": {schedulerId}", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("WC-PEME", payload, StringComparison.Ordinal);

        // The change history of the same transaction: the request and its seven procedures.
        Assert.Equal(7L, await database.ScalarAsync<long>($"""
            SELECT count(*) FROM "AuditLogs" a
            WHERE a."EntityType" = 'MedicalRequestProcedures'
              AND a."EntityId" IN (SELECT "Id" FROM "MedicalRequestProcedures" WHERE "MedicalRequestId" = {id})
            """));
        Assert.Contains("WC-PEME-2026-10402", await database.ScalarAsync<string>($"""
            SELECT string_agg("Changes"::text, ' ') FROM "AuditLogs" WHERE "EntityType" = 'MedicalRequests' AND "EntityId" = {id}
            """), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task ADoubleClick_IsOneConfirmation_AndTheKeyIsRefusedForAReschedule()
    {
        var id = await ApprovedRequestAsync(Tuesday(2), "09:00");
        var version = (await FindAsync(id)).Version;
        var key = NewKey();

        var doubleClick = await Task.WhenAll(ConfirmAsync(id, version, key), ConfirmAsync(id, version, key));
        var reused = await RescheduleAsync(id, (await FindAsync(id)).Version, key, Tuesday(2), "10:00");
        var again = await ConfirmAsync(id, (await FindAsync(id)).Version, NewKey());

        Assert.Equal([ScheduleOutcome.Done, ScheduleOutcome.Replayed], doubleClick.Select(r => r.Outcome).Order());
        Assert.Equal(ScheduleOutcome.KeyReused, reused.Outcome);
        Assert.Equal((ScheduleOutcome.WrongStatus, SchedulingCodes.NotApproved), (again.Outcome, again.Code));
        Assert.Equal(7L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestProcedures" WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal(1L, await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id} AND "ToStatus" = 'Scheduled'"""));
    }

    [DatabaseFact]
    public async Task AStaleVersion_AnotherClient_AndARequestCreationDocument_AreRefused_AndNothingIsSaved()
    {
        var id = await ApprovedRequestAsync(Tuesday(3), "09:00");
        var version = (await FindAsync(id)).Version;
        var initialDocument = await database.ScalarAsync<int>($"""SELECT min("Id") FROM "MedicalRequestAttachments" WHERE "MedicalRequestId" = {id}""");

        var stale = await ConfirmAsync(id, version + 1, NewKey());
        var notStage = await ConfirmAsync(id, version, NewKey(), documentId: initialDocument);
        ScheduleResult otherClient;
        await using (var scope = TestDatabase.Request(services, database.NewClientId, database.DemoUserId))
        {
            otherClient = await Scheduling(scope.ServiceProvider)
                .ConfirmAsync(id, new ConfirmScheduleInput(version, null, null, "REF-1", null), NewKey(), CancellationToken.None);
        }

        Assert.Equal(ScheduleOutcome.StaleVersion, stale.Outcome);
        Assert.Equal(ScheduleOutcome.DocumentNotOnRequest, notStage.Outcome);
        Assert.Equal(ScheduleOutcome.NotFound, otherClient.Outcome);
        Assert.Equal("Approved", await database.ScalarAsync<string>($"""SELECT "Stage" FROM "MedicalRequests" WHERE "Id" = {id}"""));
        Assert.Equal(0L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestProcedures" WHERE "MedicalRequestId" = {id}"""));
    }

    // ---- Reschedule ----

    [DatabaseFact]
    public async Task AReschedule_MovesTheSlot_FreesTheOld_AndKeepsAnAppendOnlyHistory()
    {
        var day = Tuesday(4);
        var id = await ApprovedRequestAsync(day, "09:00");
        Assert.Equal(ScheduleOutcome.Done, (await ConfirmAsync(id, (await FindAsync(id)).Version, NewKey())).Outcome);
        var key = NewKey();

        var result = await RescheduleAsync(id, (await FindAsync(id)).Version, key, day.AddDays(7), "10:00", "Crew delayed at port.");

        Assert.Equal(ScheduleOutcome.Done, result.Outcome);
        var data = await FindAsync(id);
        Assert.Equal((day.AddDays(7), new TimeOnly(10, 0), 1, "WC-PEME-2026-10402"),
            (data.AppointmentDate!.Value, data.Schedule!.StartTime!.Value, data.Confirmation!.RescheduleCount, data.Confirmation.ReferenceNumber));
        Assert.Equal($"{day:yyyy-MM-dd} 09:00>{day.AddDays(7):yyyy-MM-dd} 10:00 crew-unavailable {key}", await database.ScalarAsync<string>($"""
            SELECT to_char("FromDate", 'YYYY-MM-DD') || ' ' || to_char("FromStartTime", 'HH24:MI') || '>'
                || to_char("ToDate", 'YYYY-MM-DD') || ' ' || to_char("ToStartTime", 'HH24:MI') || ' ' || "ReasonCode" || ' ' || "IdempotencyKey"::text
            FROM "MedicalRequestScheduleChanges" WHERE "MedicalRequestId" = {id}
            """));

        // The old slot no longer counts this request; the outbox never carries the note.
        Assert.Equal(0L, await database.ScalarAsync<long>($"""
            SELECT count(*) FROM "MedicalRequests" WHERE "Id" = {id} AND "AppointmentDate" = DATE '{day:yyyy-MM-dd}'
            """));
        Assert.DoesNotContain("Crew delayed", await database.ScalarAsync<string>($"""
            SELECT "Payload"::text FROM "OutboxMessages" WHERE "Type" = 'MedicalRequestRescheduled' AND ("Payload" ->> 'requestId')::int = {id}
            """), StringComparison.Ordinal);

        // A replay answers the same; the history refuses changes, even from the owner.
        Assert.Equal(ScheduleOutcome.Replayed, (await RescheduleAsync(id, data.Version, key, day.AddDays(7), "10:00")).Outcome);
        Assert.Equal("42501", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequestScheduleChanges" SET "Note" = 'x' WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal("42501", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""DELETE FROM "MedicalRequestScheduleChanges" WHERE "MedicalRequestId" = {id}"""));
    }

    [DatabaseFact]
    public async Task TheRescheduleLimit_IsKept_AndAKeyIsUniquePerRequest_InTheDatabase()
    {
        var day = Tuesday(5);
        var id = await ApprovedRequestAsync(day, "09:00");
        Assert.Equal(ScheduleOutcome.Done, (await ConfirmAsync(id, (await FindAsync(id)).Version, NewKey())).Outcome);
        var key = NewKey();
        Assert.Equal(ScheduleOutcome.Done, (await RescheduleAsync(id, (await FindAsync(id)).Version, key, day, "10:00", max: 1)).Outcome);

        var limited = await RescheduleAsync(id, (await FindAsync(id)).Version, NewKey(), day, "11:00", max: 1);

        Assert.Equal((ScheduleOutcome.RescheduleLimit, SchedulingCodes.RescheduleLimit), (limited.Outcome, limited.Code));
        Assert.Equal(1, await database.ScalarAsync<int>($"""SELECT "RescheduleCount" FROM "MedicalRequests" WHERE "Id" = {id}"""));
        Assert.Equal("23505", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            INSERT INTO "MedicalRequestScheduleChanges" ("ClientId", "MedicalRequestId", "FromClinicId", "FromDate", "FromStartTime",
                "FromTimeZoneId", "ToClinicId", "ToDate", "ToStartTime", "ToTimeZoneId", "ReasonCode", "ChangedBy", "ChangedAt",
                "IdempotencyKey", "CreatedAt")
            VALUES ({database.DemoClientId}, {id}, {healthFirstId}, DATE '{day:yyyy-MM-dd}', TIME '10:00', 'Asia/Manila', {healthFirstId},
                DATE '{day:yyyy-MM-dd}', TIME '11:00', 'Asia/Manila', 'other', {schedulerId}, now(), '{key}', now())
            """));
    }

    [DatabaseFact]
    public async Task TheConfirmationColumns_AreCheckedTogether()
    {
        var id = await ApprovedRequestAsync(Tuesday(6), "09:00");

        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequests" SET "ScheduleReference" = 'REF-1' WHERE "Id" = {id}"""));
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequests" SET "RescheduleCount" = -1 WHERE "Id" = {id}"""));

        // An appointment can be moved before it is confirmed (medical-request-actions.md, decision 8).
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequests" SET "RescheduleCount" = 1 WHERE "Id" = {id}"""));
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequests" SET "ScheduleReference" = 'BAD REF', "ScheduleConfirmedAt" = now(), "ScheduleConfirmedBy" = {schedulerId} WHERE "Id" = {id}"""));
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequestAttachments" SET "Stage" = 'somewhere' WHERE "MedicalRequestId" = {id}"""));
    }

    // ---- Stage uploads ----

    [DatabaseFact]
    public async Task AStageUpload_IsOnlyForAnApprovedOrConfirmedRequest_AndRefusesTheSameFileTwice()
    {
        var id = await ApprovedRequestAsync(Tuesday(7), "09:00");
        var marker = $"stage-{Guid.NewGuid():N}";

        var first = await UploadAsync(id, marker);
        var duplicate = await UploadAsync(id, marker);
        Assert.Equal(ScheduleOutcome.Done, (await ConfirmAsync(id, (await FindAsync(id)).Version, NewKey())).Outcome);
        var afterConfirm = await UploadAsync(id, $"stage-{Guid.NewGuid():N}");
        await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "MedicalRequests" SET "Stage" = 'InProgress' WHERE "Id" = {id}""");
        var closed = await UploadAsync(id, $"stage-{Guid.NewGuid():N}");

        Assert.Equal((StageUploadOutcome.Uploaded, "Appointment Confirmation"), (first.Outcome, first.Document!.DocumentType));
        Assert.Equal((StageUploadOutcome.Invalid, AttachmentErrorCodes.FileDuplicate), (duplicate.Outcome, duplicate.Code));
        Assert.Equal(StageUploadOutcome.Uploaded, afterConfirm.Outcome);
        Assert.Equal((StageUploadOutcome.DocumentsClosed, MedicalRequestStage.InProgress), (closed.Outcome, closed.Status!.Value));
        Assert.Equal(2L, await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "MedicalRequestAttachments" WHERE "MedicalRequestId" = {id} AND "Stage" = 'clinic-scheduling' AND "IncludeInRequest" """));
    }

    // ---- Data ----

    [DatabaseFact]
    public async Task EveryClient_HasTheRescheduleReasons_AndTheStandardPackagesKinds()
    {
        foreach (var client in new[] { database.DemoClientId, database.NewClientId })
        {
            Assert.Equal("crew-unavailable,clinic-request,vessel-schedule-change,crew-no-show,other", await database.ScalarAsync<string>(
                $"""SELECT string_agg("Code", ',' ORDER BY "SortOrder") FROM "RescheduleReasons" WHERE "ClientId" = {client} AND "IsActive" """));
            Assert.Equal(
                "Examination,Laboratory,Imaging,Diagnostic,Examination,DrugTest,Evaluation,Deliverable,Deliverable",
                await database.ScalarAsync<string>($"""
                    SELECT string_agg(i."Kind", ',' ORDER BY i."SortOrder") FROM "MedicalPackageInclusions" i
                    JOIN "MedicalPackages" p ON p."Id" = i."PackageId"
                    WHERE p."ClientId" = {client} AND p."Code" = 'PEME-SEAFARER-STD'
                    """));
        }
    }

    [DatabaseFact]
    public async Task TheDataMigration_SetsKindsAddsTheEvaluationReasonsAndType_ProtectsTheHistory_AndRunsTwice()
    {
        var name = $"{database.DatabaseName}_scheduling";
        var server = TestDatabase.ServerConnectionString!;
        await TestDatabase.TryExecuteAsync(server, $"""CREATE DATABASE "{name}";""");
        var fresh = new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString;
        try
        {
            string upToInitial, upToSchema, all;
            await using (var owner = TestDatabase.Services(fresh))
            await using (var scope = owner.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
                var migrator = db.GetService<IMigrator>();
                var migrations = db.Database.GetMigrations().ToList();
                upToInitial = migrator.GenerateScript(toMigration: migrations[0], options: MigrationsSqlGenerationOptions.Idempotent);
                upToSchema = migrator.GenerateScript(
                    toMigration: migrations.Single(m => m.EndsWith("_ClinicScheduling", StringComparison.Ordinal)),
                    options: MigrationsSqlGenerationOptions.Idempotent);
                all = migrator.GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
            }

            // A client from before: the Step 2 migration gives it the standard PEME package with its eight inclusions,
            // all of them Examination once the schema migration adds the column.
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, upToInitial));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, """
                INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES ('OLDCO', 'Old Co', 'Asia/Manila', TRUE, now());
                """));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, upToSchema));
            Assert.Equal("Examination:8", await database.ScalarAsync<string>(
                """SELECT string_agg(DISTINCT "Kind", ',') || ':' || count(*) FROM "MedicalPackageInclusions" """, fresh));
            // An administrator's own kind is kept.
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh,
                """UPDATE "MedicalPackageInclusions" SET "Kind" = 'Diagnostic' WHERE "Name" = 'Vision & Hearing Test'"""));

            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, all));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, all));

            Assert.Equal(
                "Medical History & Physical Exam:Examination,Laboratory Tests (CBC, Urinalysis, etc.):Laboratory,Chest X-ray:Imaging,"
                + "ECG:Diagnostic,Vision & Hearing Test:Diagnostic,Drug & Alcohol Test:DrugTest,Fit-to-Work Evaluation:Evaluation,"
                + "Seafarer Medical Certificate (STCW / Flag State):Deliverable,Digital Results to ImmunoCare:Deliverable",
                await database.ScalarAsync<string>(
                    """SELECT string_agg("Name" || ':' || "Kind", ',' ORDER BY "SortOrder") FROM "MedicalPackageInclusions" """, fresh));
            // Four from ClinicSchedulingData, plus crew-no-show from MedicalExaminationData.
            Assert.Equal(5L, await database.ScalarAsync<long>("""SELECT count(*) FROM "RescheduleReasons" """, fresh));
            Assert.Equal(1L, await database.ScalarAsync<long>(
                """SELECT count(*) FROM "DocumentTypes" WHERE "Code" = 'APPOINTMENT_CONFIRMATION'""", fresh));
            Assert.Equal(1L, await database.ScalarAsync<long>(
                """SELECT count(*) FROM pg_trigger WHERE tgname = 'TR_MedicalRequestScheduleChanges_AppendOnly'""", fresh));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await TestDatabase.TryExecuteAsync(server, $"""DROP DATABASE IF EXISTS "{name}" WITH (FORCE);""");
        }
    }

    // ---- Module 3: the dialogs' reads ----

    [DatabaseFact]
    public async Task TheScheduleOptions_ReadTheRequestsMonth_WithoutItsOwnBooking_AndFollowVisibility()
    {
        var day = Tuesday(7);
        var id = await ApprovedRequestAsync(day, "09:00");

        ScheduleOptionsResult Options(IServiceProvider provider, params string[] granted) => new ScheduleOptionsService(
                provider.GetRequiredService<IScheduleOptionsStore>(), provider.GetRequiredService<IClinicScheduleStore>(),
                provider.GetRequiredService<ICurrentUser>(), new Granted(granted), new SchedulingSettings(), new ClinicScheduleSettings(), TimeProvider.System)
            .GetAsync(id, null, null, CancellationToken.None).GetAwaiter().GetResult();

        await using (var scope = Demo(schedulerId))
        {
            var approved = Options(scope.ServiceProvider, Permissions.MedicalRequestsSchedule, Permissions.MedicalRequestsApprove);
            var view = approved.View!;
            Assert.Equal(("confirm-schedule", healthFirstId, $"{day:yyyy-MM}"), (view.Action, view.Clinic.Id, view.Month));
            Assert.Equal(new HeldSlotView(healthFirstId, day, "09:00", "Asia/Manila"), view.Current);
            Assert.Equal("available", view.Days.Single(d => d.Date == day).Slots.Single(s => s.StartTime == "09:00").Status);
            Assert.Empty(view.Reasons);

            // Someone who neither created the request nor may approve can't see it.
            Assert.Equal(ScheduleOptionsOutcome.NotFound, Options(scope.ServiceProvider, Permissions.MedicalRequestsSchedule).Outcome);
        }

        Assert.Equal(ScheduleOutcome.Done, (await ConfirmAsync(id, (await FindAsync(id)).Version, NewKey())).Outcome);
        await using (var scope = Demo(schedulerId))
        {
            var view = Options(scope.ServiceProvider, Permissions.MedicalRequestsSchedule, Permissions.MedicalRequestsApprove).View!;
            Assert.Equal("reschedule", view.Action);
            Assert.Equal(["crew-unavailable", "clinic-request", "vessel-schedule-change", "crew-no-show", "other"], view.Reasons.Select(r => r.Code));
            Assert.Contains(view.Clinics, c => c.Id == healthFirstId);
        }
    }

    [DatabaseFact]
    public async Task TheUploadDialog_ListsTheClientsActiveDocumentTypes()
    {
        await using var scope = Demo(schedulerId);

        var types = await scope.ServiceProvider.GetRequiredService<IStageDocumentStore>().ListDocumentTypesAsync(CancellationToken.None);

        Assert.Contains(types, t => t.Code == StandardDocumentTypes.AppointmentConfirmationCode);
        Assert.All(types, t => Assert.True(t.IsActive));
    }

    private sealed class Granted(params string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }
}
