using System.Security.Cryptography;
using System.Text;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// The Medical Examination stage, Module 2 (medical-request-detail.md, section 11): Check In, Update Progress and
/// clinical stage uploads on a real PostgreSQL as the API's runtime account, and the MedicalExaminationData migration
/// run twice. The commands run on a fixed clock on the appointment day, so nothing has to be backdated.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class MedicalExaminationTests(TestDatabase database) : IAsyncLifetime
{
    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");

    private ServiceProvider services = null!;
    private int crewMemberId;
    private int pemePurposeId;
    private int unitId;
    private int pemeServiceId;
    private int pemePackageId;
    private int healthFirstId;
    private int medicalOfficerId;
    private int nurseId;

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
        nurseId = await UserAsync(SystemRoles.CrewingOfficer);
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    private async Task<int> UserAsync(string role)
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser("DEMO", $"exam.{role.ToLowerInvariant()}.{Guid.NewGuid():N}@demo.example", $"Exam {role}",
                Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private AsyncServiceScope Demo(int? userId = null) => TestDatabase.Request(services, database.DemoClientId, userId ?? database.DemoUserId);

    private static DateOnly ManilaToday() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Manila).DateTime);

    /// <summary>A Wednesday far from the days the other tests book, avoiding HealthFirst's holiday closures.</summary>
    private static DateOnly Wednesday(int weeks)
    {
        var date = ManilaToday().AddDays(7 * (90 + weeks));
        while (date.DayOfWeek != DayOfWeek.Wednesday)
        {
            date = date.AddDays(1);
        }

        return (date.Month, date.Day) is (12, 25) or (12, 30) or (1, 1) ? date.AddDays(7) : date;
    }

    /// <summary>A time on the clinic's clock on that day.</summary>
    private static DateTimeOffset At(DateOnly day, int hour, int minute = 0) =>
        new DateTimeOffset(day.ToDateTime(new TimeOnly(hour, minute)), TimeSpan.FromHours(8)).ToUniversalTime();

    private static byte[] Pdf(string marker) =>
        Encoding.ASCII.GetBytes($"%PDF-1.7\n1 0 obj << /Type /Catalog /Marker ({marker}) >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    private async Task<int> TypeIdAsync(string code) =>
        await database.ScalarAsync<int>($"""SELECT "Id" FROM "DocumentTypes" WHERE "ClientId" = {database.DemoClientId} AND "Code" = '{code}'""");

    /// <summary>A request of the demo user, submitted (PEME at HealthFirst), approved and confirmed for 09:00 that day.</summary>
    private async Task<int> ConfirmedRequestAsync(DateOnly day)
    {
        int id;
        uint version;
        await using (var scope = Demo())
        {
            var provider = scope.ServiceProvider;
            var created = await provider.GetRequiredService<IMedicalRequestDrafts>().CreateAsync(
                new MedicalRequestDraftInput("MedicalService", null, crewMemberId, pemePurposeId, null, "Urgent", unitId, ManilaToday().AddDays(900), null),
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
                created.Saved.Id, new SubmitInput(schedule.Result.Saved!.Version, true, "Another test request"), Guid.NewGuid().ToString(), CancellationToken.None);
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

            var confirmed = await new RequestSchedulingService(
                    provider.GetRequiredService<IRequestSchedulingStore>(), provider.GetRequiredService<ICurrentUser>(),
                    new Granted(Permissions.MedicalRequestsSchedule, Permissions.MedicalRequestsApprove), TimeProvider.System)
                .ConfirmAsync(id, new ConfirmScheduleInput(decided.Result!.Version, null, null, "WC-PEME-2026-20501", null), NewKey(), CancellationToken.None);
            Assert.Equal(ScheduleOutcome.Done, confirmed.Outcome);
        }

        return id;
    }

    private RequestExaminationService Examination(IServiceProvider provider, DateTimeOffset now) => new(
        provider.GetRequiredService<IRequestExaminationStore>(), provider.GetRequiredService<ICurrentUser>(),
        new Granted(Permissions.MedicalRequestsTrackExamination, Permissions.MedicalRequestsApprove), new FixedClock(now));

    private async Task<ExaminationResult> CheckInAsync(int id, uint version, string key, DateTimeOffset now, DateTimeOffset? checkedInAt = null)
    {
        await using var scope = Demo(nurseId);
        return await Examination(scope.ServiceProvider, now).CheckInAsync(id, new CheckInInput(version, checkedInAt), key, CancellationToken.None);
    }

    private async Task<ExaminationResult> ProgressAsync(int id, uint version, string key, DateTimeOffset now, params ProcedureProgressInput[] procedures)
    {
        await using var scope = Demo(nurseId);
        return await Examination(scope.ServiceProvider, now).UpdateProgressAsync(id, new ProgressInput(version, procedures), key, CancellationToken.None);
    }

    private async Task<RequestDetailData> FindAsync(int id)
    {
        await using var scope = Demo();
        return (await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>().FindAsync(id, new RequestScopeViewer(database.DemoUserId, false, false, false, []), CancellationToken.None))!;
    }

    private async Task<IReadOnlyList<ScheduledProcedureView>> ProceduresAsync(int id)
    {
        await using var scope = Demo();
        return await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>().ProceduresAsync(id, CancellationToken.None);
    }

    private async Task<int> ProcedureIdAsync(int id, string name) =>
        await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequestProcedures" WHERE "MedicalRequestId" = {id} AND "Name" = '{name}'""");

    private static string NewKey() => Guid.NewGuid().ToString();

    // ---- Check In ----

    [DatabaseFact]
    public async Task ACheckIn_IsSaved_WithItsHistoryOutboxAndChangeHistory_AndTheStoreReadsIt()
    {
        var day = Wednesday(1);
        var id = await ConfirmedRequestAsync(day);
        var key = NewKey();

        var result = await CheckInAsync(id, (await FindAsync(id)).Version, key, At(day, 10, 30), At(day, 8, 55));

        Assert.Equal((ExaminationOutcome.Done, MedicalRequestStage.InProgress), (result.Outcome, result.Result!.Status));
        var data = await FindAsync(id);
        Assert.Equal((MedicalRequestStage.InProgress, result.Result.Version), (data.Stage, data.Version));
        Assert.Equal(new ExaminationData(At(day, 8, 55), nurseId, 6, 0), data.Examination);
        Assert.NotNull(data.Confirmation);
        Assert.Equal(key, await database.ScalarAsync<string>(
            $"""SELECT "IdempotencyKey"::text FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id} AND "ToStatus" = 'InProgress'"""));
        Assert.Equal(At(day, 8, 55).UtcDateTime, await database.ScalarAsync<DateTime>(
            $"""SELECT "ChangedAt" FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id} AND "ToStatus" = 'InProgress'"""));

        // The procedures keep their status: six Scheduled, the evaluation Pending.
        var procedures = await ProceduresAsync(id);
        Assert.Equal(6, procedures.Count(p => p.Status == ProcedureStatus.Scheduled));
        Assert.Equal(ProcedureStatus.Pending, procedures.Single(p => p.Kind == ProcedureKind.Evaluation).Status);

        // The outbox message: ids and times only.
        var payload = await database.ScalarAsync<string>($"""
            SELECT "Payload"::text FROM "OutboxMessages" WHERE "Type" = 'MedicalRequestCheckedIn' AND ("Payload" ->> 'requestId')::int = {id}
            """);
        Assert.Contains($"\"checkedInBy\": {nurseId}", payload, StringComparison.Ordinal);
        Assert.Contains($"\"clinicId\": {healthFirstId}", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("WC-PEME", payload, StringComparison.Ordinal);

        // The change history of the same transaction records the check-in.
        Assert.Contains("CheckedInAt", await database.ScalarAsync<string>($"""
            SELECT string_agg("Changes"::text, ' ') FROM "AuditLogs" WHERE "EntityType" = 'MedicalRequests' AND "EntityId" = {id}
            """), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task ADoubleClick_IsOneCheckIn_AndTheKeyIsRefusedForProgress()
    {
        var day = Wednesday(2);
        var id = await ConfirmedRequestAsync(day);
        var version = (await FindAsync(id)).Version;
        var key = NewKey();
        var now = At(day, 9, 5);

        var doubleClick = await Task.WhenAll(CheckInAsync(id, version, key, now), CheckInAsync(id, version, key, now));
        var examination = await ProcedureIdAsync(id, "Medical History & Physical Exam");
        var reused = await ProgressAsync(id, (await FindAsync(id)).Version, key, now, new ProcedureProgressInput(examination, "InProgress", null, null));
        var again = await CheckInAsync(id, (await FindAsync(id)).Version, NewKey(), now);

        Assert.Equal([ExaminationOutcome.Done, ExaminationOutcome.Replayed], doubleClick.Select(r => r.Outcome).Order());
        Assert.Equal(doubleClick[0].Result!.Version, doubleClick[1].Result!.Version);
        Assert.Equal(ExaminationOutcome.KeyReused, reused.Outcome);
        Assert.Equal((ExaminationOutcome.WrongStatus, ExaminationCodes.NotScheduled), (again.Outcome, again.Code));
        Assert.Equal(1L, await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id} AND "ToStatus" = 'InProgress'"""));
        Assert.Equal(1L, await database.ScalarAsync<long>($"""
            SELECT count(*) FROM "OutboxMessages" WHERE "Type" = 'MedicalRequestCheckedIn' AND ("Payload" ->> 'requestId')::int = {id}
            """));
    }

    [DatabaseFact]
    public async Task BeforeTheAppointmentDay_AStaleVersion_AndAnotherClient_AreRefused_AndNothingIsSaved()
    {
        var day = Wednesday(3);
        var id = await ConfirmedRequestAsync(day);
        var version = (await FindAsync(id)).Version;

        var early = await CheckInAsync(id, version, NewKey(), At(day.AddDays(-1), 23, 59));
        var stale = await CheckInAsync(id, version + 1, NewKey(), At(day, 9));
        ExaminationResult otherClient;
        await using (var scope = TestDatabase.Request(services, database.NewClientId, database.DemoUserId))
        {
            otherClient = await Examination(scope.ServiceProvider, At(day, 9))
                .CheckInAsync(id, new CheckInInput(version, null), NewKey(), CancellationToken.None);
        }

        Assert.Equal((ExaminationOutcome.BeforeAppointment, ExaminationCodes.BeforeAppointment), (early.Outcome, early.Code));
        Assert.Equal(ExaminationOutcome.StaleVersion, stale.Outcome);
        Assert.Equal(ExaminationOutcome.NotFound, otherClient.Outcome);
        Assert.Equal("Scheduled", await database.ScalarAsync<string>($"""SELECT "Stage" FROM "MedicalRequests" WHERE "Id" = {id}"""));
        Assert.Equal(0L, await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "MedicalRequests" WHERE "Id" = {id} AND "CheckedInAt" IS NOT NULL"""));
    }

    // ---- Update Progress ----

    [DatabaseFact]
    public async Task AProgressUpdate_ChangesTheProcedures_MovesTheVersion_AndKeepsAnAppendOnlyHistory()
    {
        var day = Wednesday(4);
        var id = await ConfirmedRequestAsync(day);
        Assert.Equal(ExaminationOutcome.Done, (await CheckInAsync(id, (await FindAsync(id)).Version, NewKey(), At(day, 9), At(day, 8, 50))).Outcome);
        var examination = await ProcedureIdAsync(id, "Medical History & Physical Exam");
        var xray = await ProcedureIdAsync(id, "Chest X-ray");
        var drugTest = await ProcedureIdAsync(id, "Drug & Alcohol Test");
        var ecg = await ProcedureIdAsync(id, "ECG");
        var before = (await FindAsync(id)).Version;
        var key = NewKey();

        var result = await ProgressAsync(id, before, key, At(day, 11),
            new ProcedureProgressInput(examination, "Completed", At(day, 10, 15), null),
            new ProcedureProgressInput(xray, "Waived", null, "valid-recent-result"),
            new ProcedureProgressInput(drugTest, "NotRequired", null, null),
            new ProcedureProgressInput(ecg, "InProgress", null, null));

        Assert.Equal(ExaminationOutcome.Done, result.Outcome);
        Assert.NotEqual(before, result.Result!.Version);
        var data = await FindAsync(id);
        Assert.Equal((result.Result.Version, 6, 3), (data.Version, data.Examination!.ProceduresToUpdate, data.Examination.ProceduresFinished));
        var procedures = (await ProceduresAsync(id)).ToDictionary(p => p.Id);
        Assert.Equal((ProcedureStatus.Completed, (DateTimeOffset?)At(day, 10, 15)), (procedures[examination].Status, procedures[examination].CompletedAt));
        Assert.Equal((ProcedureStatus.Waived, "Valid recent result on file"), (procedures[xray].Status, procedures[xray].WaiveReason));
        Assert.Equal(ProcedureStatus.NotRequired, procedures[drugTest].Status);
        Assert.Equal(ProcedureStatus.InProgress, procedures[ecg].Status);
        Assert.Equal($"4 {key}", await database.ScalarAsync<string>($"""
            SELECT count(*) || ' ' || min("IdempotencyKey"::text) FROM "MedicalRequestProcedureChanges" WHERE "MedicalRequestId" = {id}
            """));
        Assert.Equal("Scheduled>Waived valid-recent-result", await database.ScalarAsync<string>($"""
            SELECT "FromStatus" || '>' || "ToStatus" || ' ' || "ReasonCode" FROM "MedicalRequestProcedureChanges"
            WHERE "MedicalRequestProcedureId" = {xray}
            """));

        // The outbox carries ids, kinds, statuses and codes; never a test's name.
        var payload = await database.ScalarAsync<string>($"""
            SELECT "Payload"::text FROM "OutboxMessages" WHERE "Type" = 'MedicalRequestProgressUpdated' AND ("Payload" ->> 'requestId')::int = {id}
            """);
        Assert.Contains("\"Imaging\"", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("X-ray", payload, StringComparison.Ordinal);

        // A replay answers the same; the old version is now stale; the history refuses changes, even from the owner.
        var replay = await ProgressAsync(id, before, key, At(day, 11), new ProcedureProgressInput(ecg, "InProgress", null, null));
        Assert.Equal((ExaminationOutcome.Replayed, result.Result.Version), (replay.Outcome, replay.Result!.Version));
        Assert.Equal(ExaminationOutcome.StaleVersion,
            (await ProgressAsync(id, before, NewKey(), At(day, 11), new ProcedureProgressInput(ecg, "Completed", null, null))).Outcome);
        Assert.Equal("42501", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequestProcedureChanges" SET "ReasonCode" = 'other' WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal("42501", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""DELETE FROM "MedicalRequestProcedureChanges" WHERE "MedicalRequestId" = {id}"""));
    }

    [DatabaseFact]
    public async Task AnUnchangedUpdate_SavesNothing_AndACorrection_IsKeptInTheHistory()
    {
        var day = Wednesday(5);
        var id = await ConfirmedRequestAsync(day);
        Assert.Equal(ExaminationOutcome.Done, (await CheckInAsync(id, (await FindAsync(id)).Version, NewKey(), At(day, 9))).Outcome);
        var ecg = await ProcedureIdAsync(id, "ECG");
        var completed = await ProgressAsync(id, (await FindAsync(id)).Version, NewKey(), At(day, 10),
            new ProcedureProgressInput(ecg, "Completed", At(day, 9, 30), null));
        Assert.Equal(ExaminationOutcome.Done, completed.Outcome);

        var unchanged = await ProgressAsync(id, completed.Result!.Version, NewKey(), At(day, 10),
            new ProcedureProgressInput(ecg, "Completed", At(day, 9, 30), null));
        var corrected = await ProgressAsync(id, completed.Result.Version, NewKey(), At(day, 10, 5),
            new ProcedureProgressInput(ecg, "InProgress", null, null));

        Assert.Equal((ExaminationOutcome.Done, completed.Result.Version), (unchanged.Outcome, unchanged.Result!.Version));
        Assert.Equal(ExaminationOutcome.Done, corrected.Outcome);
        Assert.Equal("Scheduled>Completed,Completed>InProgress", await database.ScalarAsync<string>($"""
            SELECT string_agg("FromStatus" || '>' || "ToStatus", ',' ORDER BY "Id") FROM "MedicalRequestProcedureChanges" WHERE "MedicalRequestId" = {id}
            """));
        Assert.Null((await ProceduresAsync(id)).Single(p => p.Id == ecg).CompletedAt);
    }

    [DatabaseFact]
    public async Task AnInactiveWaiveReason_TheEvaluation_AndAnotherRequestsProcedure_AreRefused()
    {
        var day = Wednesday(6);
        var id = await ConfirmedRequestAsync(day);
        var other = await ConfirmedRequestAsync(day);
        Assert.Equal(ExaminationOutcome.Done, (await CheckInAsync(id, (await FindAsync(id)).Version, NewKey(), At(day, 9))).Outcome);
        var version = (await FindAsync(id)).Version;
        var xray = await ProcedureIdAsync(id, "Chest X-ray");
        await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "WaiveReasons" SET "IsActive" = FALSE WHERE "ClientId" = {database.DemoClientId} AND "Code" = 'crew-declined'""");
        try
        {
            var inactive = await ProgressAsync(id, version, NewKey(), At(day, 10), new ProcedureProgressInput(xray, "Waived", null, "crew-declined"));
            var evaluation = await ProgressAsync(id, version, NewKey(), At(day, 10),
                new ProcedureProgressInput(await ProcedureIdAsync(id, "Fit-to-Work Evaluation"), "Completed", null, null));
            var notOnRequest = await ProgressAsync(id, version, NewKey(), At(day, 10),
                new ProcedureProgressInput(await ProcedureIdAsync(other, "Chest X-ray"), "InProgress", null, null));

            Assert.Equal(ExaminationOutcome.Invalid, inactive.Outcome);
            Assert.Contains("procedures[0].reasonCode", inactive.Errors!.Keys);
            Assert.Equal(ExaminationOutcome.Invalid, evaluation.Outcome);
            Assert.Equal((ExaminationOutcome.ProcedureNotOnRequest, ExaminationCodes.ProcedureNotOnRequest), (notOnRequest.Outcome, notOnRequest.Code));
            Assert.Equal(0L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestProcedureChanges" WHERE "MedicalRequestId" = {id}"""));
        }
        finally
        {
            await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
                $"""UPDATE "WaiveReasons" SET "IsActive" = TRUE WHERE "ClientId" = {database.DemoClientId} AND "Code" = 'crew-declined'""");
        }
    }

    [DatabaseFact]
    public async Task TheCheckInAndProgressColumns_AreCheckedInTheDatabase()
    {
        var day = Wednesday(7);
        var id = await ConfirmedRequestAsync(day);
        var xray = await ProcedureIdAsync(id, "Chest X-ray");

        // The check-in's time and who go together, and only once the examination has started.
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequests" SET "CheckedInAt" = now() WHERE "Id" = {id}"""));
        // A completed time only for Completed; a waive reason only for Waived.
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequestProcedures" SET "CompletedAt" = now() WHERE "Id" = {xray}"""));
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequestProcedures" SET "WaiveReasonCode" = 'other' WHERE "Id" = {xray}"""));
    }

    // ---- Clinical stage uploads (M5, M6) ----

    [DatabaseFact]
    public async Task OnceCheckedIn_AClinicalReport_IsUploadedToTheExamination_AndOnlyReadWithThePermission()
    {
        var day = Wednesday(8);
        var id = await ConfirmedRequestAsync(day);
        Assert.Equal(ExaminationOutcome.Done, (await CheckInAsync(id, (await FindAsync(id)).Version, NewKey(), At(day, 9))).Outcome);

        StageUploadResult uploaded;
        await using (var scope = Demo(nurseId))
        {
            var provider = scope.ServiceProvider;
            uploaded = await new StageDocumentService(
                    provider.GetRequiredService<IStageDocumentStore>(), provider.GetRequiredService<IFileStorage>(), new AcceptAllScanner(),
                    provider.GetRequiredService<ICurrentUser>(), new Granted(Permissions.MedicalRequestsUploadDocuments, Permissions.MedicalRequestsApprove),
                    TimeProvider.System)
                .UploadAsync(
                    id,
                    new StageDocumentUploadInput(new MemoryStream(Pdf($"radiology-{Guid.NewGuid():N}")), "cxr.pdf",
                        (await TypeIdAsync(StandardDocumentTypes.RadiologyReportCode)).ToString()),
                    CancellationToken.None);
        }

        Assert.Equal((StageUploadOutcome.Uploaded, DocumentStage.MedicalExamination), (uploaded.Outcome, uploaded.Document!.Stage));
        await using (var scope = Demo())
        {
            var provider = scope.ServiceProvider;
            var documents = await provider.GetRequiredService<IRequestDetailStore>().IncludedAttachmentsAsync(id, CancellationToken.None);
            Assert.Equal(DocumentSensitivity.Clinical, documents.Single(d => d.Id == uploaded.Document.Id).Sensitivity);
            Assert.All(documents.Where(d => d.Id != uploaded.Document.Id), d => Assert.Equal(DocumentSensitivity.Standard, d.Sensitivity));

            RequestDetailService Details(params string[] granted) => new(
                provider.GetRequiredService<IRequestDetailStore>(), provider.GetRequiredService<IDocumentsTabStore>(),
                provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentUser>(),
                new Granted(granted), provider.GetRequiredService<IFileStorage>(), new SchedulingSettings(), TimeProvider.System,
                provider.GetRequiredService<IProcessTrackingStore>(), provider.GetRequiredService<ISlaPerformanceStore>(), provider.GetRequiredService<ICostCoverageStore>());

            var refused = (await Details(Permissions.MedicalRequestsCreate).GetDocumentAsync(id, uploaded.Document.Id, CancellationToken.None))!;
            Assert.True(refused.ClinicalRefused);
            Assert.Null(refused.Content);

            var read = (await Details(Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewClinicalDocuments)
                .GetDocumentAsync(id, uploaded.Document.Id, CancellationToken.None))!;
            await using var stream = (await read.Content!.OpenAsync(CancellationToken.None))!;
            Assert.True(stream.Length > 0);
        }
    }

    // ---- Data ----

    [DatabaseFact]
    public async Task EveryClient_HasTheWaiveReasons_CrewNoShow_AndTheClinicalTypes_AndEveryOtherTypeStaysStandard()
    {
        foreach (var client in new[] { database.DemoClientId, database.NewClientId })
        {
            Assert.Equal("clinic-unable,crew-declined,valid-recent-result,not-indicated,other", await database.ScalarAsync<string>(
                $"""SELECT string_agg("Code", ',' ORDER BY "SortOrder") FROM "WaiveReasons" WHERE "ClientId" = {client} AND "IsActive" """));
            Assert.Equal(1L, await database.ScalarAsync<long>(
                $"""SELECT count(*) FROM "RescheduleReasons" WHERE "ClientId" = {client} AND "Code" = 'crew-no-show'"""));
            Assert.Equal("MEDICAL_EXAM_REPORT,LABORATORY_RESULTS,RADIOLOGY_REPORT,ECG_REPORT,DRUG_TEST_RESULT", await database.ScalarAsync<string>(
                $"""SELECT string_agg("Code", ',' ORDER BY "SortOrder") FROM "DocumentTypes" WHERE "ClientId" = {client} AND "Sensitivity" = 'Clinical'"""));
            Assert.Equal(8L, await database.ScalarAsync<long>(
                $"""SELECT count(*) FROM "DocumentTypes" WHERE "ClientId" = {client} AND "Sensitivity" = 'Standard'"""));
        }
    }

    [DatabaseFact]
    public async Task TheDataMigration_AddsTheReasonsAndClinicalTypes_ProtectsTheHistory_KeepsAClientsOwnType_AndRunsTwice()
    {
        var name = $"{database.DatabaseName}_examination";
        var server = TestDatabase.ServerConnectionString!;
        await TestDatabase.TryExecuteAsync(server, $"""CREATE DATABASE "{name}";""");
        var fresh = new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString;
        try
        {
            string upToSchema, all;
            await using (var owner = TestDatabase.Services(fresh))
            await using (var scope = owner.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
                var migrator = db.GetService<IMigrator>();
                upToSchema = migrator.GenerateScript(
                    toMigration: db.Database.GetMigrations().Single(m => m.EndsWith("_MedicalExamination", StringComparison.Ordinal)),
                    options: MigrationsSqlGenerationOptions.Idempotent);
                all = migrator.GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
            }

            // Two clients from before; one already made its own ECG report type.
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, upToSchema));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, """
                INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES
                    ('OLDCO', 'Old Co', 'Asia/Manila', TRUE, now()), ('OWNCO', 'Own Co', 'Asia/Manila', TRUE, now());
                INSERT INTO "DocumentTypes" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "CreatedAt")
                SELECT "Id", 'ECG_REPORT', 'Our ECG', 15, TRUE, now() FROM "Clients" WHERE "Code" = 'OWNCO';
                """));

            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, all));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, all));

            Assert.Equal(10L, await database.ScalarAsync<long>("""SELECT count(*) FROM "WaiveReasons" """, fresh));
            Assert.Equal(2L, await database.ScalarAsync<long>("""SELECT count(*) FROM "RescheduleReasons" WHERE "Code" = 'crew-no-show'""", fresh));
            Assert.Equal(9L, await database.ScalarAsync<long>("""SELECT count(*) FROM "DocumentTypes" WHERE "Sensitivity" = 'Clinical'""", fresh));
            Assert.Equal("Our ECG:Standard", await database.ScalarAsync<string>("""
                SELECT t."Name" || ':' || t."Sensitivity" FROM "DocumentTypes" t JOIN "Clients" c ON c."Id" = t."ClientId"
                WHERE c."Code" = 'OWNCO' AND t."Code" = 'ECG_REPORT'
                """, fresh));
            Assert.Equal(1L, await database.ScalarAsync<long>(
                """SELECT count(*) FROM pg_trigger WHERE tgname = 'TR_MedicalRequestProcedureChanges_AppendOnly'""", fresh));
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

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }
}
