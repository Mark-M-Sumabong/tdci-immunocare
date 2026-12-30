using ImmunoCare.Application.Approvals;
using ImmunoCare.Domain.Approvals;
using System.Security.Cryptography;
using System.Text;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.Dashboard;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.PemeCertificates;
using ImmunoCare.Application.Storage;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// The Fit-to-Work / Final stage, Module 2 (medical-request-detail.md, section 13): Finalize &amp; Release on a real
/// PostgreSQL as the API's runtime account, the crew clearance and its supersession, the closed guard, the detail
/// store's reads, the database's own checks, and the FitToWorkFinalData migration run twice.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class FitToWorkFinalTests(TestDatabase database) : IAsyncLifetime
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
            new NewUser("DEMO", $"final.{role.ToLowerInvariant()}.{Guid.NewGuid():N}@demo.example", $"Final {role}",
                Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private AsyncServiceScope Demo(int? userId = null) => TestDatabase.Request(services, database.DemoClientId, userId ?? database.DemoUserId);

    private static DateOnly ManilaToday() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Manila).DateTime);

    /// <summary>A Thursday far from the days the other tests book, avoiding HealthFirst's holiday closures.</summary>
    private static DateOnly Thursday(int weeks)
    {
        var date = ManilaToday().AddDays(7 * (160 + weeks));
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
                new MedicalRequestDraftInput("MedicalService", null, crewMemberId, pemePurposeId, null, "Urgent", unitId, ManilaToday().AddDays(1300), null),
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
        new Granted(Permissions.MedicalRequestsRecordResults, Permissions.MedicalRequestsApprove), new FixedClock(now));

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

    private RequestFinalizationService Finalization(IServiceProvider provider, DateTimeOffset now) => new(
        provider.GetRequiredService<IRequestFinalizationStore>(), provider.GetRequiredService<ICurrentUser>(),
        new Granted(Permissions.MedicalRequestsFinalize, Permissions.MedicalRequestsViewClearance, Permissions.MedicalRequestsApprove), new FixedClock(now));

    private async Task<FinalizeCommandResult> FinalizeAsync(int id, FinalizeInput input, string key, DateTimeOffset now)
    {
        await using var scope = Demo(medicalOfficerId);
        return await Finalization(scope.ServiceProvider, now).FinalizeAsync(id, input, key, CancellationToken.None);
    }

    /// <summary>Recorded with the given outcome at 16:00 on the day; the certificate is linked when cleared.</summary>
    private async Task<int> RecordedAsync(DateOnly day, MedicalClearance clearance, bool withAssessment = true)
    {
        var (id, report, certificate) = await ExaminedRequestAsync(day);
        var cleared = ClearanceRules.NeedsValidity(clearance);
        var (result, summary) = clearance switch
        {
            MedicalClearance.Cleared => ("FitToWork", (string?)null),
            MedicalClearance.ConditionallyCleared => ("FitWithRestrictions", Restrictions),
            _ => ("Unfit", null),
        };
        var input = new ResultsInput(
            (await FindAsync(id)).Version,
            (await ProceduresAsync(id))
                .Where(p => p.Kind != ProcedureKind.Evaluation && p.Status == ProcedureStatus.Completed)
                .Select(p => new ProcedureResultInput(p.Id, CodeFor(p.Kind), "Cleared"))
                .ToList(),
            result, clearance.ToString(), summary, At(day, 15), cleared ? day.AddMonths(12) : null, cleared ? [report, certificate] : [report]);
        var recorded = await RecordAsync(id, input, NewKey(), At(day, 16));
        Assert.Equal(ResultsOutcome.Done, recorded.Outcome);
        if (withAssessment)
        {
            await UploadAsync(id, StandardDocumentTypes.FitToWorkAssessmentCode);
        }

        return id;
    }

    // ---- Finalize & Release ----

    /// <summary>Request actions, decision 11: an escalation still open on the request closes with it.</summary>
    [DatabaseFact]
    public async Task Finalizing_ClosesTheOpenEscalation()
    {
        var day = Thursday(7);
        var id = await RecordedAsync(day, MedicalClearance.Cleared);
        int escalationId;
        await using (var scope = Demo())
        {
            var db = scope.ServiceProvider.GetRequiredService<Infrastructure.Persistence.ImmunoCareDbContext>();
            var escalation = new ChangeRequest
            {
                ClientId = database.DemoClientId, MedicalRequestId = id, Kind = ChangeRequestKind.Escalation, PayloadVersion = 1,
                Payload = new EscalationRequest(1, EscalationPriority.Normal).ToJson(),
            };
            escalation.Submit(database.DemoUserId, DateTimeOffset.UtcNow, null, escalationLevel: 1);
            db.ChangeRequests.Add(escalation);
            await db.SaveChangesAsync();
            escalationId = escalation.Id;
        }

        var result = await FinalizeAsync(id, new FinalizeInput((await FindAsync(id)).Version, null, null), NewKey(), At(day.AddDays(1), 9));

        Assert.Equal(FinalizeOutcome.Done, result.Outcome);
        Assert.Equal($"Closed {medicalOfficerId}", await database.ScalarAsync<string>($"""SELECT "Status" || ' ' || "FinishedBy" FROM "ChangeRequests" WHERE "Id" = {escalationId}"""));
        Assert.Equal(1L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "EscalationEvents" WHERE "ChangeRequestId" = {escalationId} AND "Kind" = 'Closed'"""));
    }

    [DatabaseFact]
    public async Task Finalizing_SavesTheStatusCrewClearanceAndOutbox_AndTheStoreReadsTheFinalization()
    {
        var day = Thursday(1);
        var id = await RecordedAsync(day, MedicalClearance.Cleared);
        var key = NewKey();

        var result = await FinalizeAsync(id, new FinalizeInput((await FindAsync(id)).Version, "Released to crewing.", null), key, At(day.AddDays(1), 9));

        Assert.Equal((FinalizeOutcome.Done, MedicalRequestStage.Completed), (result.Outcome, result.Result!.Status));
        var data = await FindAsync(id);
        Assert.Equal((MedicalRequestStage.Completed, result.Result.Version, (DateTimeOffset?)At(day.AddDays(1), 9)), (data.Stage, data.Version, data.CompletedAt));
        Assert.Equal(new FinalizationData(At(day.AddDays(1), 9), medicalOfficerId, "Released to crewing.", null, "Planning & Deployment"), data.Finalization);
        Assert.Equal(MedicalClearance.Cleared, data.Results!.Clearance);
        Assert.Equal(OverviewLayouts.FitToWorkFinal, OverviewLayouts.For(data));
        Assert.Equal(key, await database.ScalarAsync<string>(
            $"""SELECT "IdempotencyKey"::text FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id} AND "ToStatus" = 'Completed'"""));

        // The crew clearance: ids, codes and dates; current.
        Assert.Equal($"{crewMemberId}:{pemePurposeId}:FitToWork:Cleared:{day.AddMonths(12):yyyy-MM-dd}:ReadyForOnboarding:False", await database.ScalarAsync<string>($"""
            SELECT "CrewMemberId" || ':' || "PurposeId" || ':' || "MedicalResult" || ':' || "Clearance" || ':' || "ValidUntil" || ':' || "Readiness" || ':'
                || CASE WHEN "Superseded" THEN 'True' ELSE 'False' END
            FROM "CrewMedicalClearances" WHERE "MedicalRequestId" = {id}
            """));

        // The outbox: codes only.
        var payload = await database.ScalarAsync<string>($"""
            SELECT "Payload"::text FROM "OutboxMessages" WHERE "Type" = 'MedicalRequestCompleted' AND ("Payload" ->> 'requestId')::int = {id}
            """);
        Assert.Contains("\"finalizedBy\"", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("Ready", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("Cleared", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("crewing", payload, StringComparison.Ordinal);

        // The SLA outcome, in the same transaction (SLA tab, C1): the strip's own result, and one duration per step.
        await using (var scope = Demo())
        {
            var calendar = await scope.ServiceProvider.GetRequiredService<IWorkingCalendars>().GetAsync(CancellationToken.None);
            var sla = RequestDetailBuilder.Sla(data, calendar, data.CompletedAt!.Value);
            Assert.Equal($"Completed:{sla.Status}:{sla.ElapsedDays:0.0000}:False", await database.ScalarAsync<string>($"""
                SELECT "Outcome" || ':' || "SlaResult" || ':' || "SlaDays" || ':' || CASE WHEN "Backfilled" THEN 'True' ELSE 'False' END
                FROM "MedicalRequestSlaOutcomes" WHERE "MedicalRequestId" = {id}
                """));
        }

        Assert.Equal(6L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestStepDurations" WHERE "MedicalRequestId" = {id}"""));

        // A double click's second answer is the first; the closed request refuses another key.
        var replay = await FinalizeAsync(id, new FinalizeInput(data.Version, null, null), key, At(day.AddDays(1), 9));
        var again = await FinalizeAsync(id, new FinalizeInput(data.Version, null, null), NewKey(), At(day.AddDays(1), 10));
        Assert.Equal((FinalizeOutcome.Replayed, result.Result.Version), (replay.Outcome, replay.Result!.Version));
        Assert.Equal((FinalizeOutcome.WrongStatus, ClosedRequests.Code), (again.Outcome, again.Code));
        Assert.Equal(1L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "CrewMedicalClearances" WHERE "MedicalRequestId" = {id}"""));
    }

    [DatabaseFact]
    public async Task AClosedRequest_RefusesUploadsAndCorrections_WithRequestClosed()
    {
        var day = Thursday(2);
        var id = await RecordedAsync(day, MedicalClearance.Cleared);
        Assert.Equal(FinalizeOutcome.Done, (await FinalizeAsync(id, new FinalizeInput((await FindAsync(id)).Version, null, null), NewKey(), At(day.AddDays(1), 9))).Outcome);

        StageUploadResult upload;
        await using (var scope = Demo(nurseId))
        {
            var provider = scope.ServiceProvider;
            upload = await new StageDocumentService(
                    provider.GetRequiredService<IStageDocumentStore>(), provider.GetRequiredService<IFileStorage>(), new AcceptAllScanner(),
                    provider.GetRequiredService<ICurrentUser>(), new Granted(Permissions.MedicalRequestsUploadDocuments, Permissions.MedicalRequestsApprove),
                    TimeProvider.System)
                .UploadAsync(
                    id,
                    new StageDocumentUploadInput(new MemoryStream(Pdf($"late-{Guid.NewGuid():N}")), "late.pdf",
                        (await TypeIdAsync(StandardDocumentTypes.OtherCode)).ToString()),
                    CancellationToken.None);
        }

        var correction = await CorrectAsync(id,
            new ResultsCorrectionInput((await FindAsync(id)).Version, "entry-error", null, null, null, null, null, day.AddMonths(6), null), NewKey(), At(day.AddDays(1), 10));

        Assert.Equal((StageUploadOutcome.DocumentsClosed, ClosedRequests.Code, MedicalRequestStage.Completed), (upload.Outcome, upload.Code, upload.Status!.Value));
        Assert.Equal((ResultsOutcome.WrongStatus, ClosedRequests.Code), (correction.Outcome, correction.Code));
    }

    [DatabaseFact]
    public async Task AMissingAssessment_IsRefused_AnotherCompanyGetsNotFound_AndNotCleared_IsFinalizedWithItsDisposition()
    {
        var day = Thursday(3);
        var missing = await RecordedAsync(day, MedicalClearance.ConditionallyCleared, withAssessment: false);
        var notCleared = await RecordedAsync(day, MedicalClearance.NotCleared);

        var refused = await FinalizeAsync(missing, new FinalizeInput((await FindAsync(missing)).Version, null, null), NewKey(), At(day.AddDays(1), 9));
        FinalizeCommandResult otherClient;
        FinalizeOptionsView? otherOptions;
        await using (var scope = TestDatabase.Request(services, database.NewClientId, medicalOfficerId))
        {
            var foreign = Finalization(scope.ServiceProvider, At(day.AddDays(1), 9));
            otherClient = await foreign.FinalizeAsync(
                notCleared, new FinalizeInput((await FindAsync(notCleared)).Version, null, "replacement-requested"), NewKey(), CancellationToken.None);
            otherOptions = await foreign.OptionsAsync(notCleared, CancellationToken.None);
        }

        var finalized = await FinalizeAsync(notCleared, new FinalizeInput((await FindAsync(notCleared)).Version, null, "replacement-requested"), NewKey(), At(day.AddDays(1), 9));

        Assert.Equal((FinalizeOutcome.DocumentsMissing, FinalizeCodes.FinalDocumentsMissing), (refused.Outcome, refused.Code));
        Assert.Equal([StandardDocumentTypes.FitToWorkAssessmentCode], refused.Missing);
        Assert.Equal(MedicalRequestStage.ForReview, (await FindAsync(missing)).Stage);
        Assert.Equal((FinalizeOutcome.NotFound, (FinalizeOptionsView?)null), (otherClient.Outcome, otherOptions));
        Assert.Equal(FinalizeOutcome.Done, finalized.Outcome);
        Assert.Equal("Replacement requested", (await FindAsync(notCleared)).Finalization!.DispositionName);
        Assert.Equal("NotReady", await database.ScalarAsync<string>(
            $"""SELECT "Readiness" FROM "CrewMedicalClearances" WHERE "MedicalRequestId" = {notCleared}"""));
    }

    [DatabaseFact]
    public async Task ALaterFinalization_SupersedesTheCrewMembersEarlierClearance_OfThePurpose()
    {
        var day = Thursday(4);
        var first = await RecordedAsync(day, MedicalClearance.Cleared);
        var second = await RecordedAsync(day, MedicalClearance.ConditionallyCleared);

        Assert.Equal(FinalizeOutcome.Done, (await FinalizeAsync(first, new FinalizeInput((await FindAsync(first)).Version, null, null), NewKey(), At(day.AddDays(1), 9))).Outcome);
        Assert.Equal(FinalizeOutcome.Done, (await FinalizeAsync(second, new FinalizeInput((await FindAsync(second)).Version, null, null), NewKey(), At(day.AddDays(1), 10))).Outcome);

        Assert.True(await database.ScalarAsync<bool>($"""SELECT "Superseded" FROM "CrewMedicalClearances" WHERE "MedicalRequestId" = {first}"""));
        Assert.False(await database.ScalarAsync<bool>($"""SELECT "Superseded" FROM "CrewMedicalClearances" WHERE "MedicalRequestId" = {second}"""));
        Assert.Equal(1L, await database.ScalarAsync<long>($"""
            SELECT count(*) FROM "CrewMedicalClearances" WHERE "CrewMemberId" = {crewMemberId} AND "PurposeId" = {pemePurposeId} AND NOT "Superseded"
            """));
    }

    [DatabaseFact]
    public async Task TheFinalizationColumns_AndTheCrewClearances_AreCheckedInTheDatabase()
    {
        var day = Thursday(5);
        var open = await RecordedAsync(day, MedicalClearance.Cleared);
        var done = await RecordedAsync(day, MedicalClearance.Cleared);
        Assert.Equal(FinalizeOutcome.Done, (await FinalizeAsync(done, new FinalizeInput((await FindAsync(done)).Version, null, null), NewKey(), At(day.AddDays(1), 9))).Outcome);
        var owner = database.OwnerConnectionString;

        // Finalized only when Completed; a disposition only for Not Cleared.
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(owner, $"""UPDATE "MedicalRequests" SET "FinalizedBy" = 1 WHERE "Id" = {open}"""));
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(owner, $"""UPDATE "MedicalRequests" SET "DispositionCode" = 'other' WHERE "Id" = {done}"""));

        // Readiness follows the clearance; one current row per crew member and purpose.
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(owner,
            $"""UPDATE "CrewMedicalClearances" SET "Readiness" = 'Expired' WHERE "MedicalRequestId" = {done}"""));
        Assert.Equal("23505", await TestDatabase.TryExecuteAsync(owner, $"""
            INSERT INTO "CrewMedicalClearances" ("ClientId", "CrewMemberId", "MedicalRequestId", "PurposeId", "MedicalResult", "Clearance", "ClearedOn",
                "ValidUntil", "Readiness", "RecordedAt", "RecordedBy", "Superseded", "CreatedAt")
            SELECT "ClientId", "CrewMemberId", {open}, "PurposeId", "MedicalResult", "Clearance", "ClearedOn", "ValidUntil", "Readiness", now(), 1, FALSE, now()
            FROM "CrewMedicalClearances" WHERE "MedicalRequestId" = {done}
            """));
    }

    // ---- Options and data ----

    [DatabaseFact]
    public async Task TheOptions_ListTheRequirements_TheReasons_AndTheTeam()
    {
        var day = Thursday(6);
        var id = await RecordedAsync(day, MedicalClearance.NotCleared, withAssessment: false);

        FinalizeOptionsView? options;
        await using (var scope = Demo(medicalOfficerId))
        {
            options = await Finalization(scope.ServiceProvider, At(day.AddDays(1), 9)).OptionsAsync(id, CancellationToken.None);
        }

        Assert.NotNull(options);
        Assert.Equal([(StandardDocumentTypes.FitToWorkAssessmentCode, false)], options.Requirements.Select(r => (r.DocumentType.Code, r.Met)));
        Assert.Equal(["replacement-requested", "reassigned", "contract-withdrawn", "other"], options.DispositionReasons.Select(r => r.Code));
        Assert.Equal(("Planning & Deployment", true), (options.ReceivingTeam, options.DispositionRequired));
    }

    [DatabaseFact]
    public async Task EveryClient_HasTheAssessmentType_DispositionReasons_AndThePemeRequirements()
    {
        foreach (var client in new[] { database.DemoClientId, database.NewClientId })
        {
            Assert.Equal("Clearance", await database.ScalarAsync<string>(
                $"""SELECT "Sensitivity" FROM "DocumentTypes" WHERE "ClientId" = {client} AND "Code" = 'FIT_TO_WORK_ASSESSMENT'"""));
            Assert.Equal("replacement-requested,reassigned,contract-withdrawn,other", await database.ScalarAsync<string>(
                $"""SELECT string_agg("Code", ',' ORDER BY "SortOrder") FROM "DispositionReasons" WHERE "ClientId" = {client}"""));
            Assert.Equal("FIT_TO_WORK_ASSESSMENT:False,MEDICAL_CLEARANCE_CERTIFICATE:True", await database.ScalarAsync<string>($"""
                SELECT string_agg(t."Code" || ':' || CASE WHEN r."ClearedOnly" THEN 'True' ELSE 'False' END, ',' ORDER BY t."Code")
                FROM "FinalDocumentRequirements" r
                JOIN "DocumentTypes" t ON t."Id" = r."DocumentTypeId"
                JOIN "MedicalRequestPurposes" p ON p."Id" = r."PurposeId"
                WHERE r."ClientId" = {client} AND p."Code" = 'PEME'
                """));
        }
    }

    [DatabaseFact]
    public async Task TheDataMigration_AddsTheTypeReasonsRequirementsAndTeam_KeepsAClientsOwn_AndRunsTwice()
    {
        var name = $"{database.DatabaseName}_final";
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
                    toMigration: db.Database.GetMigrations().Single(m => m.EndsWith("_FitToWorkFinal", StringComparison.Ordinal)),
                    options: MigrationsSqlGenerationOptions.Idempotent);
                all = migrator.GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
            }

            // Two clients from before, each with a PEME purpose and the certificate type; one has its own team and requirement.
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, upToSchema));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, """
                INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES
                    ('OLDCO', 'Old Co', 'Asia/Manila', TRUE, now()), ('OWNCO', 'Own Co', 'Asia/Manila', TRUE, now());
                UPDATE "Clients" SET "ReceivingTeamName" = 'Fleet Crewing' WHERE "Code" = 'OWNCO';
                INSERT INTO "MedicalRequestPurposes" ("ClientId", "Code", "Name", "ReportingType", "SortOrder", "IsActive", "CreatedAt")
                SELECT "Id", 'PEME', 'PEME', 'Peme', 10, TRUE, now() FROM "Clients";
                INSERT INTO "DocumentTypes" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "Sensitivity", "CreatedAt")
                SELECT "Id", 'MEDICAL_CLEARANCE_CERTIFICATE', 'Medical Clearance Certificate', 65, TRUE, 'Clearance', now() FROM "Clients";
                INSERT INTO "FinalDocumentRequirements" ("ClientId", "PurposeId", "DocumentTypeId", "ClearedOnly", "IsActive", "CreatedAt")
                SELECT c."Id", p."Id", t."Id", FALSE, TRUE, now()
                FROM "Clients" c JOIN "MedicalRequestPurposes" p ON p."ClientId" = c."Id" JOIN "DocumentTypes" t ON t."ClientId" = c."Id"
                WHERE c."Code" = 'OWNCO';
                """));

            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, all));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, all));

            Assert.Equal(2L, await database.ScalarAsync<long>("""SELECT count(*) FROM "DocumentTypes" WHERE "Code" = 'FIT_TO_WORK_ASSESSMENT'""", fresh));
            Assert.Equal(8L, await database.ScalarAsync<long>("""SELECT count(*) FROM "DispositionReasons" """, fresh));
            Assert.Equal("OLDCO:FIT_TO_WORK_ASSESSMENT:False,OLDCO:MEDICAL_CLEARANCE_CERTIFICATE:True,OWNCO:MEDICAL_CLEARANCE_CERTIFICATE:False",
                await database.ScalarAsync<string>("""
                    SELECT string_agg(c."Code" || ':' || t."Code" || ':' || CASE WHEN r."ClearedOnly" THEN 'True' ELSE 'False' END, ',' ORDER BY c."Code", t."Code")
                    FROM "FinalDocumentRequirements" r JOIN "Clients" c ON c."Id" = r."ClientId" JOIN "DocumentTypes" t ON t."Id" = r."DocumentTypeId"
                    """, fresh));
            Assert.Equal("OLDCO:Planning & Deployment,OWNCO:Fleet Crewing", await database.ScalarAsync<string>(
                """SELECT string_agg("Code" || ':' || "ReceivingTeamName", ',' ORDER BY "Code") FROM "Clients" """, fresh));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await TestDatabase.TryExecuteAsync(server, $"""DROP DATABASE IF EXISTS "{name}" WITH (FORCE);""");
        }
    }

    // ---- The crew member's medical record (crew-medical-records.md, C-2) ----

    /// <summary>Another crew member for the requests that follow, without any record.</summary>
    private async Task UseNewCrewMemberAsync()
    {
        await using var scope = Demo();
        var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
        var member = ClientSeparationTests.NewCrewMember($"R-{Guid.NewGuid():N}"[..20], database.DemoClientId);
        db.CrewMembers.Add(member);
        await db.SaveChangesAsync();
        crewMemberId = member.Id;
    }

    /// <summary>The crew member's records and certificates, without ids and numbers.</summary>
    private Task<string> RecordsAsync() => database.ScalarAsync<string>($"""
        SELECT COALESCE(string_agg(e."MedicalRequestId" || ' ' || e."Status" || ' ' || e."Outcome" || ' ' || e."ExamDate" || ' ' || e."ConfirmedBy" || ' ' || e."ConfirmedAt"
            || COALESCE((SELECT string_agg(' ' || t."Code" || ' ' || c."State" || ' ' || c."IssuedOn" || ' ' || COALESCE(c."ExpiresOn"::text, '-') || ' ' || COALESCE(c."MedicalRequestAttachmentId"::text, '-'), '' ORDER BY t."SortOrder")
                FROM "CrewCertificates" c JOIN "CrewCertificateTypes" t ON t."Id" = c."CertificateTypeId" WHERE c."EntryId" = e."Id"), ''), '; ' ORDER BY e."ConfirmedAt", e."MedicalRequestId"), '')
        FROM "MedicalRecordEntries" e WHERE e."CrewMemberId" = {crewMemberId}
        """);

    private Task<string> ProfileAsync() => database.ScalarAsync<string>($"""
        SELECT "MedicalStatus" || ' ' || "CriticalMissing" || ' ' || COALESCE("ClearanceValidUntil"::text, '-') FROM "CrewMedicalProfiles" WHERE "CrewMemberId" = {crewMemberId}
        """);

    private async Task FinalizedAsync(int id, DateTimeOffset now, string? disposition = null) =>
        Assert.Equal(FinalizeOutcome.Done, (await FinalizeAsync(id, new FinalizeInput((await FindAsync(id)).Version, null, disposition), NewKey(), now)).Outcome);

    private async Task<CrewRecordMaintenanceResult> MaintainAsync()
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICrewRecordMaintenance>().RunAsync(CancellationToken.None);
    }

    [DatabaseFact]
    public async Task Finalizing_WritesTheMedicalRecord_AndALaterNotCleared_EndsTheClearance()
    {
        await UseNewCrewMemberAsync();
        var (first, second) = (Thursday(8), Thursday(9));
        var id = await RecordedAsync(first, MedicalClearance.ConditionallyCleared);
        await FinalizedAsync(id, At(first.AddDays(1), 9));

        var until = first.AddMonths(12);
        var records = await RecordsAsync();
        Assert.StartsWith($"{id} Active FitWithRestrictions {first:yyyy-MM-dd} {medicalOfficerId} ", records, StringComparison.Ordinal);
        Assert.Matches($"MEDICAL_CERTIFICATE Current {first:yyyy-MM-dd} {until:yyyy-MM-dd} [0-9]+ FIT_TO_WORK_CLEARANCE Current {first:yyyy-MM-dd} {until:yyyy-MM-dd} [0-9]+$", records);
        Assert.Equal($"FitWithRestrictions false {until:yyyy-MM-dd}", await ProfileAsync());
        Assert.Matches($"^CMR-{first.AddDays(1).Year}-[0-9]{{6}}$", await database.ScalarAsync<string>($"""SELECT "RecordNumber" FROM "MedicalRecordEntries" WHERE "MedicalRequestId" = {id}"""));

        // The preview: the exam with the request's own tests, and its document once although two certificates point at it.
        await using (var scope = Demo(medicalOfficerId))
        {
            var store = scope.ServiceProvider.GetRequiredService<ICrewRecordStore>();
            var exam = Assert.Single(await store.ExaminationsAsync(crewMemberId, CancellationToken.None));
            Assert.Equal((id, FitnessOutcome.FitWithRestrictions), (exam.MedicalRequestId, exam.Outcome));
            Assert.NotEmpty(exam.Tests);
            Assert.All(exam.Tests.Where(t => t.Result is not null), t => Assert.NotNull(t.ResultName));
            var files = await store.FilesAsync(crewMemberId, CancellationToken.None);
            Assert.Equal(files.Count, files.DistinctBy(f => f.FileName).Count());
            Assert.All(files, f => Assert.Equal((RecordFileSource.Certificate, id), (f.Source, f.MedicalRequestId)));
            var stored = await store.StoredFileAsync(crewMemberId, RecordFileSource.Certificate, files[0].Id, CancellationToken.None);
            Assert.Equal((files[0].FileName, files[0].ContentType), (stored!.FileName, stored.ContentType));
            Assert.Null(await store.StoredFileAsync(crewMemberId + 1, RecordFileSource.Certificate, files[0].Id, CancellationToken.None));
        }

        var later = await RecordedAsync(second, MedicalClearance.NotCleared);
        await FinalizedAsync(later, At(second.AddDays(1), 9), "replacement-requested");
        Assert.Equal("Unfit true -", await ProfileAsync());
        Assert.Equal("Current,Withdrawn", await database.ScalarAsync<string>(
            $"""SELECT string_agg("State", ',' ORDER BY "State") FROM "CrewCertificates" WHERE "CrewMemberId" = {crewMemberId}"""));
    }

    /// <summary>Workforce Readiness and the dashboard follow with no step of their own (workforce-readiness.md, section 11).</summary>
    [DatabaseFact]
    public async Task Finalizing_ChangesTheReadinessPageAndTheDashboard_ByItself()
    {
        await UseNewCrewMemberAsync();
        var (first, second) = (Thursday(12), Thursday(13));
        async Task<(string Readiness, string? Blocker, bool OnDashboard)> ShownAsync(DateTimeOffset now)
        {
            await using var scope = Demo(nurseId);
            var provider = scope.ServiceProvider;
            var panel = await new WorkforceQueryService(
                    provider.GetRequiredService<IWorkforceStore>(), provider.GetRequiredService<IRecordRenewals>(), provider.GetRequiredService<ITrackingCountCache>(),
                    provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentClient>(), provider.GetRequiredService<ICurrentUser>(),
                    new Granted(Permissions.WorkforceView), new FixedClock(now))
                .CrewAsync(crewMemberId, CancellationToken.None);
            var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Manila).DateTime);
            var dashboard = await provider.GetRequiredService<IDashboardReadiness>().GetAsync(today, 6, CancellationToken.None);
            return (panel!.Crew.Readiness, panel.Crew.MainBlocker?.Code, dashboard.ReadyCrew.Contains(crewMemberId));
        }

        var id = await RecordedAsync(first, MedicalClearance.Cleared);
        var finalized = At(first.AddDays(1), 9);
        Assert.Equal(("not-ready", "no-record", false), await ShownAsync(finalized));

        await FinalizedAsync(id, finalized);
        Assert.Equal(("ready-for-onboarding", null, true), await ShownAsync(finalized));

        var later = await RecordedAsync(second, MedicalClearance.NotCleared);
        await FinalizedAsync(later, At(second.AddDays(1), 9), "replacement-requested");
        Assert.Equal(("not-ready", "not-cleared", false), await ShownAsync(At(second.AddDays(1), 9)));
    }

    /// <summary>PEME &amp; Certificates follows with no step of its own (peme-certificates.md, section 11).</summary>
    [DatabaseFact]
    public async Task Finalizing_TakesTheCertificatesOffToRenew_AndThePemeOffTheOpenOnes()
    {
        await UseNewCrewMemberAsync();
        var day = Thursday(14);
        var lastExam = day.AddDays(10).AddYears(-1);
        await using (var scope = Demo(medicalOfficerId))
        {
            // A PEME of a year ago; both its certificates end ten days after the new exam.
            var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            var types = await db.CrewCertificateTypes.ToListAsync();
            var old = new MedicalRecordEntry
            {
                ClientId = database.DemoClientId, CrewMemberId = crewMemberId, Purpose = RecordPurpose.Peme, ExamDate = lastExam, ClinicId = healthFirstId,
                Outcome = FitnessOutcome.FitToWork,
            };
            old.Activate(RecordNumber.Format(2098, crewMemberId), medicalOfficerId, At(day.AddDays(-30), 10), Guid.NewGuid());
            List<CrewCertificate> certificates = [.. new[] { StandardCrewRecords.MedicalCertificateCode, StandardCrewRecords.FitToWorkClearanceCode }.Select(code => new CrewCertificate
            {
                ClientId = database.DemoClientId, CrewMemberId = crewMemberId, Entry = old, IssuedOn = lastExam, ExpiresOn = day.AddDays(10),
                CertificateTypeId = types.Single(t => t.Code == code).Id,
            })];
            RecordFiling.File(old, certificates, [], [], types);
            db.CrewCertificates.AddRange(certificates);
            await db.SaveChangesAsync();
        }

        var id = await RecordedAsync(day, MedicalClearance.Cleared);
        var now = At(day.AddDays(1), 9);
        // Past its target by now, so the renewal is late and both stay on the list until it is finalized.
        await database.ScalarAsync<int>($"""UPDATE "MedicalRequests" SET "TargetCompletionDate" = DATE '{day:yyyy-MM-dd}' WHERE "Id" = {id} RETURNING "Id" """);
        var employee = await database.ScalarAsync<string>($"""SELECT "EmployeeNumber" FROM "CrewMembers" WHERE "Id" = {crewMemberId}""");
        async Task<(int ToRenew, string? Waiting, string? Outcome)> ShownAsync()
        {
            await using var scope = Demo(medicalOfficerId);
            var provider = scope.ServiceProvider;
            var queries = new PemeCertificateQueryService(
                provider.GetRequiredService<IWorkforceStore>(), provider.GetRequiredService<IPemeStore>(), provider.GetRequiredService<IRecordRenewals>(),
                provider.GetRequiredService<ITrackingCountCache>(), provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentClient>(),
                provider.GetRequiredService<ICurrentUser>(),
                new Granted(Permissions.PemeView, Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewClearance), new FixedClock(now));
            async Task<PemeView?> PemeAsync(bool completed) =>
                (await queries.PemesAsync(new PemeListInput { Q = employee, Completed = completed }, CancellationToken.None)).View!.Items.SingleOrDefault(p => p.RequestId == id);
            return (
                (await queries.CertificatesAsync(new CertificateListInput { Q = employee, Preset = "to-renew" }, CancellationToken.None)).View!.Total,
                (await PemeAsync(false))?.WaitingFor,
                (await PemeAsync(true))?.Outcome);
        }

        Assert.Equal((2, "release", null), await ShownAsync());
        await FinalizedAsync(id, now);
        Assert.Equal((0, null, "cleared"), await ShownAsync());
    }

    [DatabaseFact]
    public async Task Finalizing_TakesThePlaceOfAManualRecord_OfTheSameExam()
    {
        await UseNewCrewMemberAsync();
        var day = Thursday(10);
        var id = await RecordedAsync(day, MedicalClearance.Cleared);
        await using (var scope = Demo(medicalOfficerId))
        {
            var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            var types = await db.CrewCertificateTypes.ToListAsync();
            var manual = new MedicalRecordEntry
            {
                ClientId = database.DemoClientId, CrewMemberId = crewMemberId, Purpose = RecordPurpose.Peme, ExamDate = day, ClinicId = healthFirstId,
                Outcome = FitnessOutcome.FitToWork,
            };
            manual.Activate(RecordNumber.Format(2099, crewMemberId), medicalOfficerId, At(day, 10), Guid.NewGuid());
            var certificate = new CrewCertificate
            {
                ClientId = database.DemoClientId, CrewMemberId = crewMemberId, Entry = manual, IssuedOn = day, ExpiresOn = day.AddMonths(3),
                CertificateTypeId = types.Single(t => t.Code == StandardCrewRecords.FitToWorkClearanceCode).Id,
            };
            RecordFiling.File(manual, [certificate], [], [], types);
            db.CrewCertificates.Add(certificate);
            await db.SaveChangesAsync();
        }

        await FinalizedAsync(id, At(day.AddDays(1), 9));

        Assert.Equal("Active MedicalRequest true,Superseded Manual false", await database.ScalarAsync<string>($"""
            SELECT string_agg("Status" || ' ' || "Source" || ' ' || ("SupersedesEntryId" IS NOT NULL), ',' ORDER BY "Status") FROM "MedicalRecordEntries" WHERE "CrewMemberId" = {crewMemberId}
            """));
        Assert.Equal($"FitToWork false {day.AddMonths(12):yyyy-MM-dd}", await ProfileAsync());
    }

    [DatabaseFact]
    public async Task ARequestsRecord_CantBeCreatedAgain_IsUpdatedWithItsLink_AndPrefillsWhenItHasNone()
    {
        await UseNewCrewMemberAsync();
        var day = Thursday(9);
        var id = await RecordedAsync(day, MedicalClearance.ConditionallyCleared);
        await FinalizedAsync(id, At(day.AddDays(1), 9));
        async Task<RecordDraftResult> Do(Func<IRecordDrafts, Task<RecordDraftResult>> act, bool requests = true)
        {
            await using var scope = Demo();
            return await act(Drafts(scope.ServiceProvider, requests, At(day.AddDays(2), 9)));
        }

        // The author sees the request with its record; without access to requests, none.
        var number = await database.ScalarAsync<string>($"""SELECT "SubmissionNumber" FROM "MedicalRequests" WHERE "Id" = {id}""");
        await using (var scope = Demo())
        {
            var linkable = Assert.Single(await Drafts(scope.ServiceProvider, true, At(day, 9)).LinkableRequestsAsync(crewMemberId, number, default));
            Assert.Equal((id, number, day, "HealthFirst Medical Center", FitnessOutcome.FitWithRestrictions), (linkable.Id, linkable.Number, linkable.ExamDate, linkable.Clinic, linkable.Outcome));
            Assert.StartsWith("CMR-", linkable.RecordNumber, StringComparison.Ordinal);
            Assert.Empty(await Drafts(scope.ServiceProvider, true, At(day, 9)).LinkableRequestsAsync(crewMemberId, "100%", default));
            Assert.Empty(await Drafts(scope.ServiceProvider, false, At(day, 9)).LinkableRequestsAsync(crewMemberId, null, default));
        }

        var draft = (await Do(d => d.StartAsync(new RecordDraftStartInput("create", crewMemberId, null), default))).Draft!;
        RecordDraftStepInput Link(uint version) => new(
            RecordDraftSteps.Details, version,
            new RecordDraftValues { MedicalRequestId = id, ExamDate = day.AddDays(-30), ExternalProvider = "Elsewhere", Outcome = "Unfit", PhysicianName = "Dr. Test" });
        var exists = await Do(d => d.SaveStepAsync(draft.Id, Link(draft.Version), default));
        Assert.Equal((RecordDraftCodes.RecordExists, true), (exists.Code, exists.Existing!.RecordNumber.StartsWith("CMR-", StringComparison.Ordinal)));
        Assert.Equal([RecordDraftFields.MedicalRequestId], (await Do(d => d.SaveStepAsync(draft.Id, Link(draft.Version), default), requests: false)).Errors!.Keys);

        // Update Record keeps the request and what came from it, whatever is sent.
        var update = (await Do(d => d.StartAsync(new RecordDraftStartInput("update", crewMemberId, null), default))).Draft!;
        Assert.Equal(new DraftRequestView(id, number, true), update.Request);
        update = (await Do(d => d.SaveStepAsync(
            update.Id, new RecordDraftStepInput(RecordDraftSteps.Details, update.Version, new RecordDraftValues { Outcome = "Unfit", PhysicianName = "Dr. Test" }), default))).Draft!;
        Assert.Equal((FitnessOutcome.FitWithRestrictions, Restrictions, day, "Dr. Test"), (update.Outcome, update.RestrictionSummary, update.ExamDate, update.PhysicianName));

        // A finalized request doesn't say what its record covers: the author does. Its certificates count.
        Assert.Equal((RecordPurpose.Peme, 0), (update.Purpose, update.Coverage.Count));
        update = (await Do(d => d.SaveStepAsync(
            update.Id,
            new RecordDraftStepInput(RecordDraftSteps.Crew, update.Version, new RecordDraftValues { Purpose = "Peme", Coverage = ["Certificates", "FitnessToWorkClearance"] }),
            default))).Draft!;
        var stage = await database.ScalarAsync<string>($"""SELECT xmin::text FROM "MedicalRequests" WHERE "Id" = {id}""");
        var updated = await Do(d => d.CreateAsync(update.Id, new RecordCreateInput(update.Version, true, null, null), NewKey(), default));
        Assert.True(updated.Outcome == RecordDraftOutcome.Done,
            $"{updated.Code}: {string.Join(", ", updated.Validation?.Checks.Where(c => c.Level != "pass").Select(c => $"{c.Level} {c.MessageKey} {string.Join(' ', c.Params.Values)}") ?? [])}");
        Assert.Equal(stage, await database.ScalarAsync<string>($"""SELECT xmin::text FROM "MedicalRequests" WHERE "Id" = {id}"""));
        Assert.Equal("Active Manual,Superseded MedicalRequest", await database.ScalarAsync<string>($"""
            SELECT string_agg("Status" || ' ' || "Source", ',' ORDER BY "Status") FROM "MedicalRecordEntries" WHERE "MedicalRequestId" = {id}
            """));

        // A finalized request without a current record fills the details in.
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRecordEntries" SET "Status" = 'Superseded' WHERE "MedicalRequestId" = {id}"""));
        var linked = (await Do(d => d.SaveStepAsync(draft.Id, Link(draft.Version), default))).Draft!;
        Assert.Equal((new DraftRequestView(id, number, false), day, "HealthFirst Medical Center", null, FitnessOutcome.FitWithRestrictions, Restrictions, "Dr. Test"),
            (linked.Request, linked.ExamDate, linked.ClinicName, linked.ExternalProvider, linked.Outcome, linked.RestrictionSummary, linked.PhysicianName));

        // Unlinked, the author's own values count again.
        var unlinked = (await Do(d => d.SaveStepAsync(
            draft.Id, new RecordDraftStepInput(RecordDraftSteps.Details, linked.Version, new RecordDraftValues { ClinicId = healthFirstId, ExamDate = day, Outcome = "Unfit" }), default))).Draft!;
        Assert.Equal((null, "HealthFirst Medical Center", FitnessOutcome.Unfit, null), (unlinked.Request, unlinked.ClinicName, unlinked.Outcome, unlinked.RestrictionSummary));
    }

    private static RecordDraftService Drafts(IServiceProvider provider, bool requests, DateTimeOffset now)
    {
        string[] editor = [Permissions.CrewRecordsView, Permissions.CrewRecordsEdit, Permissions.CrewRecordsViewClinical];
        return new RecordDraftService(
            provider.GetRequiredService<IRecordDraftStore>(), provider.GetRequiredService<IFileStorage>(), new AcceptAllScanner(), provider.GetRequiredService<IWorkingCalendars>(),
            provider.GetRequiredService<ICurrentUser>(), new Granted(requests ? [.. editor, Permissions.MedicalRequestsView] : editor), new FixedClock(now));
    }

    [DatabaseFact]
    public async Task WhenTheRecordCantBeWritten_NothingIsFinalized()
    {
        await UseNewCrewMemberAsync();
        var day = Thursday(6);
        var id = await RecordedAsync(day, MedicalClearance.Cleared);
        var input = new FinalizeInput((await FindAsync(id)).Version, null, null);
        var owner = database.OwnerConnectionString;
        async Task RenameAsync(string from, string to) => Assert.Null(await TestDatabase.TryExecuteAsync(owner,
            $"""UPDATE "CrewCertificateTypes" SET "Code" = '{to}' WHERE "Code" = '{from}' AND "ClientId" = {database.DemoClientId}"""));
        var number = await database.ScalarAsync<long>("""SELECT COALESCE(sum("LastNumber"), 0)::bigint FROM "RequestNumberCounters" WHERE "Series" = 'CMR'""");

        await RenameAsync(StandardCrewRecords.MedicalCertificateCode, "TEST_GONE");
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => FinalizeAsync(id, input, NewKey(), At(day.AddDays(1), 9)));
        }
        finally
        {
            await RenameAsync("TEST_GONE", StandardCrewRecords.MedicalCertificateCode);
        }

        Assert.Equal(MedicalRequestStage.ForReview, (await FindAsync(id)).Stage);
        Assert.Equal(number, await database.ScalarAsync<long>("""SELECT COALESCE(sum("LastNumber"), 0)::bigint FROM "RequestNumberCounters" WHERE "Series" = 'CMR'"""));
        Assert.Equal("0 0 0 0", await database.ScalarAsync<string>($"""
            SELECT (SELECT count(*) FROM "CrewMedicalClearances" WHERE "MedicalRequestId" = {id}) || ' ' || (SELECT count(*) FROM "MedicalRecordEntries" WHERE "MedicalRequestId" = {id})
                || ' ' || (SELECT count(*) FROM "MedicalRequestSlaOutcomes" WHERE "MedicalRequestId" = {id})
                || ' ' || (SELECT count(*) FROM "OutboxMessages" WHERE "Type" = 'MedicalRequestCompleted' AND ("Payload" ->> 'requestId')::int = {id})
            """));

        // Nothing was left behind: the same request finalizes afterwards.
        await FinalizedAsync(id, At(day.AddDays(1), 10));
        Assert.StartsWith($"{id} Active FitToWork", await RecordsAsync(), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task FinalizingAtTheSameTime_GivesEachRequestItsOwnNumber_AndOneCurrentCertificate()
    {
        await UseNewCrewMemberAsync();
        var day = Thursday(0);
        var ids = new List<int>();
        for (var i = 0; i < 4; i++)
        {
            if (i == 3)
            {
                await UseNewCrewMemberAsync();
            }

            ids.Add(await RecordedAsync(day, MedicalClearance.Cleared));
        }

        await Task.WhenAll(ids.Select(id => Task.Run(() => FinalizedAsync(id, At(day.AddDays(1), 9)))));

        var list = string.Join(',', ids);
        Assert.Equal(4L, await database.ScalarAsync<long>($"""SELECT count(DISTINCT "RecordNumber") FROM "MedicalRecordEntries" WHERE "MedicalRequestId" IN ({list})"""));
        // Three requests of one crew member, one of another: one clearance in use each, here and on the requests' side.
        Assert.Equal(2L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "CrewMedicalClearances" WHERE "MedicalRequestId" IN ({list}) AND "Superseded" = FALSE"""));
        Assert.Equal(2L, await database.ScalarAsync<long>($"""
            SELECT count(*) FROM "CrewCertificates" c JOIN "CrewCertificateTypes" t ON t."Id" = c."CertificateTypeId" JOIN "MedicalRecordEntries" e ON e."Id" = c."EntryId"
            WHERE e."MedicalRequestId" IN ({list}) AND t."Code" = 'FIT_TO_WORK_CLEARANCE' AND c."State" = 'Current'
            """));
    }

    [DatabaseFact]
    public async Task TheBackfill_WritesWhatFinalizingWouldHave_Once()
    {
        await UseNewCrewMemberAsync();
        var (first, second) = (Thursday(1), Thursday(2));
        await FinalizedAsync(await RecordedAsync(first, MedicalClearance.Cleared), At(first.AddDays(1), 9));
        await FinalizedAsync(await RecordedAsync(second, MedicalClearance.ConditionallyCleared), At(second.AddDays(1), 9));
        var (records, profile) = (await RecordsAsync(), await ProfileAsync());
        await MaintainAsync();

        // As before the module existed: finalized, with a crew clearance, but without a record.
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            DELETE FROM "CrewMedicalProfiles" WHERE "CrewMemberId" = {crewMemberId};
            UPDATE "CrewCertificates" SET "State" = 'Current', "ReplacedById" = NULL WHERE "CrewMemberId" = {crewMemberId} AND "State" = 'Replaced';
            DELETE FROM "CrewCertificates" WHERE "CrewMemberId" = {crewMemberId};
            DELETE FROM "MedicalRecordEntries" WHERE "CrewMemberId" = {crewMemberId};
            """));

        // Two instances starting at once.
        var runs = await Task.WhenAll(Task.Run(MaintainAsync), Task.Run(MaintainAsync));
        var again = await MaintainAsync();

        Assert.Equal((2, 0), (runs.Sum(r => r.RecordsAdded), runs.Sum(r => r.RecordsFailed)));
        Assert.Equal(new CrewRecordMaintenanceResult(0, 0, 0), again);
        Assert.Equal((records, profile), (await RecordsAsync(), await ProfileAsync()));
        Assert.Equal(0L, await database.ScalarAsync<long>("""
            SELECT count(*) FROM "CrewMedicalClearances" c
            WHERE (SELECT count(*) FROM "MedicalRecordEntries" e WHERE e."MedicalRequestId" = c."MedicalRequestId" AND e."Source" = 'MedicalRequest') <> 1
            """));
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
