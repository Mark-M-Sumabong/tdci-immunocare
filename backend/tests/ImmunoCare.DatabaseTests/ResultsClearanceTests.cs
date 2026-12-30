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
/// The Results &amp; Clearance stage, Module 2 (medical-request-detail.md, section 12): Record Results and corrections
/// on a real PostgreSQL as the API's runtime account, the detail store's reads, the database's own checks, and the
/// ResultsClearanceData migration run twice. The commands run on a fixed clock on the appointment day.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ResultsClearanceTests(TestDatabase database) : IAsyncLifetime
{
    private const string Restrictions = "No work at heights.";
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
            new NewUser("DEMO", $"results.{role.ToLowerInvariant()}.{Guid.NewGuid():N}@demo.example", $"Results {role}",
                Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private AsyncServiceScope Demo(int? userId = null) => TestDatabase.Request(services, database.DemoClientId, userId ?? database.DemoUserId);

    private static DateOnly ManilaToday() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Manila).DateTime);

    /// <summary>A Thursday far from the days the other tests book, avoiding HealthFirst's holiday closures.</summary>
    private static DateOnly Thursday(int weeks)
    {
        var date = ManilaToday().AddDays(7 * (120 + weeks));
        while (date.DayOfWeek != DayOfWeek.Thursday)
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

    private static string NewKey() => Guid.NewGuid().ToString();

    /// <summary>A request of the demo user, submitted, approved, confirmed for 09:00 that day and checked in at 08:55.</summary>
    private async Task<int> CheckedInRequestAsync(DateOnly day)
    {
        int id;
        uint version;
        await using (var scope = Demo())
        {
            var provider = scope.ServiceProvider;
            var created = await provider.GetRequiredService<IMedicalRequestDrafts>().CreateAsync(
                new MedicalRequestDraftInput("MedicalService", null, crewMemberId, pemePurposeId, null, "Urgent", unitId, ManilaToday().AddDays(1200), null),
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
                created.Saved.Id, new SubmitInput(schedule.Result.Saved!.Version, true, "Another test request"), NewKey(), CancellationToken.None);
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
                .ApproveAsync(id, new ApproveInput(version, null), NewKey(), CancellationToken.None);
            Assert.Equal(DecideOutcome.Decided, decided.Outcome);

            var confirmed = await new RequestSchedulingService(
                    provider.GetRequiredService<IRequestSchedulingStore>(), provider.GetRequiredService<ICurrentUser>(),
                    new Granted(Permissions.MedicalRequestsSchedule, Permissions.MedicalRequestsApprove), TimeProvider.System)
                .ConfirmAsync(id, new ConfirmScheduleInput(decided.Result!.Version, null, null, "WC-PEME-2026-30501", null), NewKey(), CancellationToken.None);
            Assert.Equal(ScheduleOutcome.Done, confirmed.Outcome);
        }

        await using (var scope = Demo(nurseId))
        {
            var checkedIn = await Examination(scope.ServiceProvider, At(day, 9))
                .CheckInAsync(id, new CheckInInput((await FindAsync(id)).Version, At(day, 8, 55)), NewKey(), CancellationToken.None);
            Assert.Equal(ExaminationOutcome.Done, checkedIn.Outcome);
        }

        return id;
    }

    /// <summary>Checked in, every test Completed but the conditional drug test (Not Required), and the report and certificate uploaded.</summary>
    private async Task<(int Id, int Report, int Certificate)> ExaminedRequestAsync(DateOnly day)
    {
        var id = await CheckedInRequestAsync(day);
        var tests = await TestsAsync(id);
        await using (var scope = Demo(nurseId))
        {
            var updated = await Examination(scope.ServiceProvider, At(day, 12)).UpdateProgressAsync(
                id,
                new ProgressInput(
                    (await FindAsync(id)).Version,
                    tests.Select(t => t.Kind == ProcedureKind.DrugTest
                            ? new ProcedureProgressInput(t.Id, "NotRequired", null, null)
                            : new ProcedureProgressInput(t.Id, "Completed", At(day, 10), null))
                        .ToList()),
                NewKey(), CancellationToken.None);
            Assert.Equal(ExaminationOutcome.Done, updated.Outcome);
        }

        return (id, await UploadAsync(id, StandardDocumentTypes.MedicalExamReportCode), await UploadAsync(id, StandardDocumentTypes.ClearanceCertificateCode));
    }

    private async Task<IReadOnlyList<(int Id, ProcedureKind Kind)>> TestsAsync(int id)
    {
        var procedures = await ProceduresAsync(id);
        return procedures.Where(p => p.Kind != ProcedureKind.Evaluation).Select(p => (p.Id, p.Kind)).ToList();
    }

    private async Task<int> UploadAsync(int id, string typeCode)
    {
        await using var scope = Demo(nurseId);
        var provider = scope.ServiceProvider;
        var uploaded = await new StageDocumentService(
                provider.GetRequiredService<IStageDocumentStore>(), provider.GetRequiredService<IFileStorage>(), new AcceptAllScanner(),
                provider.GetRequiredService<ICurrentUser>(), new Granted(Permissions.MedicalRequestsUploadDocuments, Permissions.MedicalRequestsApprove),
                TimeProvider.System)
            .UploadAsync(
                id,
                new StageDocumentUploadInput(new MemoryStream(Pdf($"{typeCode}-{Guid.NewGuid():N}")), $"{typeCode}.pdf", (await TypeIdAsync(typeCode)).ToString()),
                CancellationToken.None);
        Assert.Equal(StageUploadOutcome.Uploaded, uploaded.Outcome);
        return uploaded.Document!.Id;
    }

    private RequestExaminationService Examination(IServiceProvider provider, DateTimeOffset now) => new(
        provider.GetRequiredService<IRequestExaminationStore>(), provider.GetRequiredService<ICurrentUser>(),
        new Granted(Permissions.MedicalRequestsTrackExamination, Permissions.MedicalRequestsApprove), new FixedClock(now));

    private RequestResultsService Results(IServiceProvider provider, DateTimeOffset now) => new(
        provider.GetRequiredService<IRequestResultsStore>(), provider.GetRequiredService<ICurrentUser>(),
        new Granted(Permissions.MedicalRequestsRecordResults, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewClinicalDocuments), new FixedClock(now));

    private static string CodeFor(ProcedureKind kind) => kind switch
    {
        ProcedureKind.Laboratory => "within-normal",
        _ => "normal",
    };

    private async Task<ResultsInput> RestrictedAsync(int id, DateOnly day, int report, int certificate) => new(
        (await FindAsync(id)).Version,
        (await ProceduresAsync(id))
            .Where(p => p.Kind != ProcedureKind.Evaluation && p.Status == ProcedureStatus.Completed)
            .Select(p => new ProcedureResultInput(p.Id, CodeFor(p.Kind), "Cleared"))
            .ToList(),
        "FitWithRestrictions", "ConditionallyCleared", Restrictions, At(day, 15), day.AddMonths(12), [report, certificate]);

    private async Task<ResultsCommandResult> RecordAsync(int id, ResultsInput input, string key, DateTimeOffset now)
    {
        await using var scope = Demo(medicalOfficerId);
        return await Results(scope.ServiceProvider, now).RecordAsync(id, input, key, CancellationToken.None);
    }

    private async Task<ResultsCommandResult> CorrectAsync(int id, ResultsCorrectionInput input, string key, DateTimeOffset now)
    {
        await using var scope = Demo(medicalOfficerId);
        return await Results(scope.ServiceProvider, now).CorrectAsync(id, input, key, CancellationToken.None);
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

    // ---- Record Results ----

    [DatabaseFact]
    public async Task RecordingResults_SavesTheOutcomeTestsLinksHistoryAndOutbox_AndTheStoreReadsThem()
    {
        var day = Thursday(1);
        var (id, report, certificate) = await ExaminedRequestAsync(day);
        var key = NewKey();

        var result = await RecordAsync(id, await RestrictedAsync(id, day, report, certificate), key, At(day, 16));

        Assert.Equal((ResultsOutcome.Done, MedicalRequestStage.ForReview), (result.Outcome, result.Result!.Status));
        var data = await FindAsync(id);
        Assert.Equal((MedicalRequestStage.ForReview, result.Result.Version), (data.Stage, data.Version));
        Assert.Equal(
            new ResultsData(MedicalResult.FitWithRestrictions, MedicalClearance.ConditionallyCleared, Restrictions, At(day, 15), day.AddMonths(12),
                At(day, 16), medicalOfficerId, data.Results!.FinalDocumentIds, certificate),
            data.Results);
        Assert.Equal([report, certificate], data.Results.FinalDocumentIds.Order());
        Assert.Equal(key, await database.ScalarAsync<string>(
            $"""SELECT "IdempotencyKey"::text FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id} AND "ToStatus" = 'ForReview'"""));

        // Each completed test has its result with its code's name; the evaluation is Completed with the overall result.
        var procedures = await ProceduresAsync(id);
        Assert.All(procedures.Where(p => p.Status == ProcedureStatus.Completed && p.Kind != ProcedureKind.Evaluation),
            p => Assert.Equal(ResultStatus.Cleared, p.Result!.Status));
        Assert.Equal("Within Normal Limits", procedures.First(p => p.Kind == ProcedureKind.Laboratory).Result!.Name);
        Assert.Null(procedures.Single(p => p.Kind == ProcedureKind.DrugTest).Result);
        var evaluation = procedures.Single(p => p.Kind == ProcedureKind.Evaluation);
        Assert.Equal((ProcedureStatus.Completed, "fit-with-restrictions", (string?)null), (evaluation.Status, evaluation.Result!.Code, evaluation.Result.Name));

        // One snapshot, its documents as JSON.
        Assert.False(await database.ScalarAsync<bool>(
            $"""SELECT "IsCorrection" FROM "MedicalRequestResultChanges" WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal($"[{Math.Min(report, certificate)}, {Math.Max(report, certificate)}]", await database.ScalarAsync<string>(
            $"""SELECT "DocumentIds"::text FROM "MedicalRequestResultChanges" WHERE "MedicalRequestId" = {id}"""));

        // The outbox: codes only, never the restrictions or a test's result.
        var payload = await database.ScalarAsync<string>($"""
            SELECT "Payload"::text FROM "OutboxMessages" WHERE "Type" = 'MedicalClearanceRecorded' AND ("Payload" ->> 'requestId')::int = {id}
            """);
        Assert.Contains("\"recordedBy\"", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("Cleared", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("heights", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("normal", payload, StringComparison.Ordinal);

        // Later uploads go to the Results & Clearance stage.
        var later = await UploadAsync(id, StandardDocumentTypes.LaboratoryResultsCode);
        Assert.Equal(DocumentStage.ResultsClearance, await database.ScalarAsync<string>(
            $"""SELECT "Stage" FROM "MedicalRequestAttachments" WHERE "Id" = {later}"""));
    }

    [DatabaseFact]
    public async Task ADoubleClick_IsOneRecording_AndTheKeyIsRefusedForACorrection()
    {
        var day = Thursday(2);
        var (id, report, certificate) = await ExaminedRequestAsync(day);
        var input = await RestrictedAsync(id, day, report, certificate);
        var key = NewKey();

        var doubleClick = await Task.WhenAll(RecordAsync(id, input, key, At(day, 16)), RecordAsync(id, input, key, At(day, 16)));
        var reused = await CorrectAsync(id,
            new ResultsCorrectionInput((await FindAsync(id)).Version, "entry-error", null, null, null, null, null, day.AddMonths(6), null), key, At(day, 17));
        var again = await RecordAsync(id, input with { Version = (await FindAsync(id)).Version }, NewKey(), At(day, 17));

        Assert.Equal([ResultsOutcome.Done, ResultsOutcome.Replayed], doubleClick.Select(r => r.Outcome).Order());
        Assert.Equal(doubleClick[0].Result!.Version, doubleClick[1].Result!.Version);
        Assert.Equal(ResultsOutcome.KeyReused, reused.Outcome);
        Assert.Equal((ResultsOutcome.WrongStatus, ResultsCodes.NotInExamination), (again.Outcome, again.Code));
        Assert.Equal(1L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestResultChanges" WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal(1L, await database.ScalarAsync<long>($"""
            SELECT count(*) FROM "OutboxMessages" WHERE "Type" = 'MedicalClearanceRecorded' AND ("Payload" ->> 'requestId')::int = {id}
            """));
    }

    [DatabaseFact]
    public async Task AnotherRequestsDocument_AnUnfinishedTest_AndAnotherClient_AreRefused_AndNothingIsSaved()
    {
        var day = Thursday(3);
        var (id, report, certificate) = await ExaminedRequestAsync(day);
        var unfinished = await CheckedInRequestAsync(day);
        var otherReport = await UploadAsync(unfinished, StandardDocumentTypes.MedicalExamReportCode);
        var input = await RestrictedAsync(id, day, report, certificate);

        var foreignDocument = await RecordAsync(id, input with { DocumentIds = [report, certificate, otherReport] }, NewKey(), At(day, 16));
        var notFinished = await RecordAsync(unfinished, input with { Version = (await FindAsync(unfinished)).Version, DocumentIds = [otherReport] },
            NewKey(), At(day, 16));
        ResultsCommandResult otherClient;
        await using (var scope = TestDatabase.Request(services, database.NewClientId, medicalOfficerId))
        {
            otherClient = await Results(scope.ServiceProvider, At(day, 16)).RecordAsync(id, input, NewKey(), CancellationToken.None);
        }

        Assert.Equal((ResultsOutcome.DocumentNotOnRequest, ResultsCodes.DocumentNotOnRequest), (foreignDocument.Outcome, foreignDocument.Code));
        Assert.Equal((ResultsOutcome.TestsUnfinished, ResultsCodes.TestsUnfinished), (notFinished.Outcome, notFinished.Code));
        Assert.Equal(ResultsOutcome.NotFound, otherClient.Outcome);
        Assert.Equal(0L, await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "MedicalRequests" WHERE "Id" IN ({id}, {unfinished}) AND "ResultsRecordedAt" IS NOT NULL"""));
    }

    // ---- Corrections (R7) ----

    [DatabaseFact]
    public async Task ACorrection_ChangesTheValues_KeepsTheStatusAndStop_AndTheHistoryIsAppendOnly()
    {
        var day = Thursday(4);
        var (id, report, certificate) = await ExaminedRequestAsync(day);
        var recorded = await RecordAsync(id, await RestrictedAsync(id, day, report, certificate), NewKey(), At(day, 16));
        Assert.Equal(ResultsOutcome.Done, recorded.Outcome);
        var key = NewKey();

        var corrected = await CorrectAsync(id,
            new ResultsCorrectionInput(recorded.Result!.Version, "clinic-amended-report", null, "Unfit", "NotCleared", null, null, null, [report]),
            key, At(day, 18));

        Assert.Equal(ResultsOutcome.Done, corrected.Outcome);
        Assert.NotEqual(recorded.Result.Version, corrected.Result!.Version);
        var data = await FindAsync(id);
        Assert.Equal(MedicalRequestStage.ForReview, data.Stage);
        Assert.Equal((MedicalResult.Unfit, MedicalClearance.NotCleared, (string?)null, (DateOnly?)null, At(day, 16), (int?)null),
            (data.Results!.MedicalResult, data.Results.Clearance, data.Results.RestrictionSummary, data.Results.ValidUntil, data.Results.RecordedAt,
                data.Results.CertificateDocumentId));
        Assert.Equal([report], data.Results.FinalDocumentIds);
        Assert.Equal("unfit", (await ProceduresAsync(id)).Single(p => p.Kind == ProcedureKind.Evaluation).Result!.Code);
        Assert.Equal("FitWithRestrictions:,Unfit:clinic-amended-report", await database.ScalarAsync<string>($"""
            SELECT string_agg("MedicalResult" || ':' || coalesce("ReasonCode", ''), ',' ORDER BY "Id")
            FROM "MedicalRequestResultChanges" WHERE "MedicalRequestId" = {id}
            """));

        // R13: the general audit log says that the restriction summary changed, never what it said.
        var audited = await database.ScalarAsync<string>($"""
            SELECT string_agg("Changes"::text, ' ') FROM "AuditLogs"
            WHERE ("EntityType" = 'MedicalRequests' AND "EntityId" = {id})
               OR ("EntityType" = 'MedicalRequestResultChanges'
                   AND "EntityId" IN (SELECT "Id" FROM "MedicalRequestResultChanges" WHERE "MedicalRequestId" = {id}))
            """);
        Assert.Contains("\"RestrictionSummary\": {\"new\": \"(changed)\"", audited, StringComparison.Ordinal);
        Assert.DoesNotContain(Restrictions, audited, StringComparison.Ordinal);

        // A replay answers the same; the history refuses changes, even from the owner.
        var replay = await CorrectAsync(id,
            new ResultsCorrectionInput(recorded.Result.Version, "clinic-amended-report", null, "Unfit", "NotCleared", null, null, null, [report]),
            key, At(day, 18));
        Assert.Equal((ResultsOutcome.Replayed, corrected.Result.Version), (replay.Outcome, replay.Result!.Version));
        Assert.Equal("42501", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequestResultChanges" SET "ReasonCode" = 'other' WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal("42501", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""DELETE FROM "MedicalRequestResultChanges" WHERE "MedicalRequestId" = {id}"""));
    }

    // ---- The database's own checks ----

    [DatabaseFact]
    public async Task TheResultsColumns_AreCheckedInTheDatabase()
    {
        var day = Thursday(5);
        var (id, report, certificate) = await ExaminedRequestAsync(day);
        var other = await CheckedInRequestAsync(day);
        var otherReport = await UploadAsync(other, StandardDocumentTypes.MedicalExamReportCode);
        var pending = (await ProceduresAsync(other)).First(p => p.Kind != ProcedureKind.Evaluation).Id;
        var owner = database.OwnerConnectionString;

        // The results go together, only after a check-in and only at ForReview or Completed.
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(owner,
            $"""UPDATE "MedicalRequests" SET "MedicalResult" = 'FitToWork', "Clearance" = 'Cleared' WHERE "Id" = {id}"""));
        Assert.Equal(ResultsOutcome.Done, (await RecordAsync(id, await RestrictedAsync(id, day, report, certificate), NewKey(), At(day, 16))).Outcome);

        // The matrix, the restriction summary and Valid Until.
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(owner, $"""UPDATE "MedicalRequests" SET "Clearance" = 'Cleared' WHERE "Id" = {id}"""));
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(owner, $"""UPDATE "MedicalRequests" SET "RestrictionSummary" = NULL WHERE "Id" = {id}"""));
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(owner, $"""UPDATE "MedicalRequests" SET "ClearanceValidUntil" = NULL WHERE "Id" = {id}"""));

        // A result only on a Completed procedure; a link only to the request's own attachment.
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(owner, $"""
            UPDATE "MedicalRequestProcedures" SET "ResultCode" = 'normal', "ResultStatus" = 'Cleared', "ResultRecordedAt" = now(), "ResultRecordedBy" = 1
            WHERE "Id" = {pending}
            """));
        Assert.Equal("23503", await TestDatabase.TryExecuteAsync(owner, $"""
            INSERT INTO "MedicalRequestResultDocuments" ("ClientId", "MedicalRequestId", "MedicalRequestAttachmentId", "CreatedAt")
            VALUES ({database.DemoClientId}, {id}, {otherReport}, now())
            """));
    }

    // ---- Options and data ----

    [DatabaseFact]
    public async Task TheOptions_OfferEachCompletedTestsCodes_AndTheClientsDefaultRule()
    {
        var day = Thursday(6);
        var (id, _, _) = await ExaminedRequestAsync(day);

        ResultOptionsView? options;
        await using (var scope = Demo(medicalOfficerId))
        {
            options = await Results(scope.ServiceProvider, At(day, 16)).OptionsAsync(id, CancellationToken.None);
        }

        Assert.NotNull(options);
        Assert.Equal(new ValidityRuleView(12, 24), options.Validity);
        Assert.Equal(["within-normal", "abnormal"], options.Procedures.First(p => p.Kind == ProcedureKind.Laboratory).Codes.Select(c => c.Code));
        Assert.Empty(options.Procedures.Single(p => p.Kind == ProcedureKind.DrugTest).Codes);
        Assert.Empty(options.Procedures.Single(p => p.Kind == ProcedureKind.Evaluation).Codes);
    }

    [DatabaseFact]
    public async Task TheCorrectionOptions_ReadTheRecordedValues_TheirVersion_AndTheActiveReasons()
    {
        var day = Thursday(6);
        var (id, report, certificate) = await ExaminedRequestAsync(day);
        var saved = await RecordAsync(id, await RestrictedAsync(id, day, report, certificate), NewKey(), At(day, 16));
        Assert.Equal(ResultsOutcome.Done, saved.Outcome);

        CorrectionOptionsResult result;
        await using (var scope = Demo(medicalOfficerId))
        {
            result = await Results(scope.ServiceProvider, At(day, 17)).CorrectionOptionsAsync(id, CancellationToken.None);
        }

        Assert.Equal(ResultsOutcome.Done, result.Outcome);
        Assert.True(result.CrewMemberId > 0);
        var view = result.View!;
        Assert.Equal(saved.Result!.Version, view.Version);
        Assert.Equal(["entry-error", "clinic-amended-report", "other"], view.Reasons.Select(r => r.Code));
        Assert.Equal((MedicalResult.FitWithRestrictions, MedicalClearance.ConditionallyCleared, Restrictions, At(day, 15), day.AddMonths(12)),
            (view.Recorded.MedicalResult, view.Recorded.Clearance, view.Recorded.RestrictionSummary, view.Recorded.ReleasedAt, view.Recorded.ValidUntil));
        Assert.Equal(new[] { report, certificate }.Order(), view.Recorded.DocumentIds);
        Assert.Contains(view.Recorded.Procedures, p => p is { ResultCode: "within-normal", ResultName: "Within Normal Limits", ResultStatus: ResultStatus.Cleared });
        Assert.Equal(view.Options.Procedures.Where(p => p.Codes.Count > 0).Select(p => p.Id), view.Recorded.Procedures.Select(p => p.Id));
    }

    [DatabaseFact]
    public async Task EveryClient_HasTheResultCodes_CorrectionReasons_DefaultRule_AndTheCertificateType()
    {
        foreach (var client in new[] { database.DemoClientId, database.NewClientId })
        {
            Assert.Equal(10L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "ResultCodes" WHERE "ClientId" = {client} AND "IsActive" """));
            Assert.Equal("entry-error,clinic-amended-report,other", await database.ScalarAsync<string>(
                $"""SELECT string_agg("Code", ',' ORDER BY "SortOrder") FROM "ResultCorrectionReasons" WHERE "ClientId" = {client}"""));
            Assert.Equal("12/24", await database.ScalarAsync<string>(
                $"""SELECT "DefaultMonths" || '/' || "MaxMonths" FROM "ClearanceValidityRules" WHERE "ClientId" = {client} AND "PurposeId" IS NULL"""));
            Assert.Equal("Clearance", await database.ScalarAsync<string>(
                $"""SELECT "Sensitivity" FROM "DocumentTypes" WHERE "ClientId" = {client} AND "Code" = 'MEDICAL_CLEARANCE_CERTIFICATE'"""));
        }
    }

    [DatabaseFact]
    public async Task TheDataMigration_AddsTheLookupsAndCertificate_ProtectsTheHistory_KeepsAClientsOwnType_AndRunsTwice()
    {
        var name = $"{database.DatabaseName}_results";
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
                    toMigration: db.Database.GetMigrations().Single(m => m.EndsWith("_ResultsClearance", StringComparison.Ordinal)),
                    options: MigrationsSqlGenerationOptions.Idempotent);
                all = migrator.GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
            }

            // Two clients from before; one already made its own certificate type.
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, upToSchema));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, """
                INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES
                    ('OLDCO', 'Old Co', 'Asia/Manila', TRUE, now()), ('OWNCO', 'Own Co', 'Asia/Manila', TRUE, now());
                INSERT INTO "DocumentTypes" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "CreatedAt")
                SELECT "Id", 'MEDICAL_CLEARANCE_CERTIFICATE', 'Our certificate', 15, TRUE, now() FROM "Clients" WHERE "Code" = 'OWNCO';
                """));

            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, all));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, all));

            Assert.Equal(20L, await database.ScalarAsync<long>("""SELECT count(*) FROM "ResultCodes" """, fresh));
            Assert.Equal(6L, await database.ScalarAsync<long>("""SELECT count(*) FROM "ResultCorrectionReasons" """, fresh));
            Assert.Equal(2L, await database.ScalarAsync<long>("""SELECT count(*) FROM "ClearanceValidityRules" WHERE "PurposeId" IS NULL""", fresh));
            Assert.Equal(1L, await database.ScalarAsync<long>(
                """SELECT count(*) FROM "DocumentTypes" WHERE "Code" = 'MEDICAL_CLEARANCE_CERTIFICATE' AND "Sensitivity" = 'Clearance'""", fresh));
            Assert.Equal("Our certificate:Standard", await database.ScalarAsync<string>("""
                SELECT t."Name" || ':' || t."Sensitivity" FROM "DocumentTypes" t JOIN "Clients" c ON c."Id" = t."ClientId"
                WHERE c."Code" = 'OWNCO' AND t."Code" = 'MEDICAL_CLEARANCE_CERTIFICATE'
                """, fresh));
            Assert.Equal(1L, await database.ScalarAsync<long>(
                """SELECT count(*) FROM pg_trigger WHERE tgname = 'TR_MedicalRequestResultChanges_AppendOnly'""", fresh));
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
