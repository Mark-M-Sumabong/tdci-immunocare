using System.Security.Cryptography;
using System.Text;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// The Create Medical Record wizard (crew-medical-records.md, module C1) on a real PostgreSQL as the API's runtime account:
/// drafts and their files, validation, and the three ways to create a record. Linking a finalized request is in
/// <see cref="FitToWorkFinalTests"/>.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class CrewRecordDraftTests(TestDatabase database) : IAsyncLifetime
{
    private static readonly DateOnly Today = new(2031, 6, 16);
    private static readonly DateTimeOffset Now = new DateTimeOffset(2031, 6, 16, 9, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime();
    private static readonly string[] Editor = [Permissions.CrewRecordsView, Permissions.CrewRecordsEdit, Permissions.CrewRecordsViewClinical];

    private const string Provider = "Harbor Test Clinic";

    private readonly string code = $"CD{RandomNumberGenerator.GetHexString(8)}";
    private ServiceProvider services = null!;
    private int clientId;
    private int authorId;
    private int otherId;
    private int crewId;
    private int otherCrewId;
    private int reportTypeId;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES ('{code}', 'Crew Drafts Test', 'Asia/Manila', TRUE, now())"""));
        clientId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "Clients" WHERE "Code" = '{code}'""");
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISystemRoleSync>().SyncAllClientsAsync(CancellationToken.None);
        }

        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ICrewRecordMaintenance>().RunAsync(CancellationToken.None);
        }

        authorId = await UserAsync();
        otherId = await UserAsync();
        await using (var scope = Request())
        {
            var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            db.DocumentTypes.AddRange(StandardDocumentTypes.All.Select(t => new DocumentType { ClientId = clientId, Code = t.Code, Name = t.Name, SortOrder = t.SortOrder, Sensitivity = t.Sensitivity }));
            var (first, second) = (ClientSeparationTests.NewCrewMember($"{code}-1", clientId), ClientSeparationTests.NewCrewMember($"{code}-2", clientId));
            db.CrewMembers.AddRange(first, second);
            await db.SaveChangesAsync();
            (crewId, otherCrewId) = (first.Id, second.Id);
            reportTypeId = await db.DocumentTypes.Where(t => t.Code == StandardDocumentTypes.MedicalExamReportCode).Select(t => t.Id).SingleAsync();
        }
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    // ---- Create ----

    [DatabaseFact]
    public async Task ADraft_BecomesTheRecord_Once_AndTheProfileFollows()
    {
        var draft = await StartAsync();
        Assert.Equal((RecordDraftModes.Create, crewId, null), (draft.Mode, draft.Crew.CrewId, draft.Base));
        Assert.Equal(draft.Id, (await StartAsync()).Id);
        draft = await FillAsync(draft);

        // Without an expiry date, the validity rule gives it.
        draft = Done(await DoAsync(d => d.AddCertificateAsync(draft.Id, Certificate(StandardCrewRecords.MedicalCertificateCode, number: "MC-SECRET", file: "certificate"), default)));
        draft = Done(await DoAsync(d => d.AddCertificateAsync(draft.Id, Certificate(StandardCrewRecords.FitToWorkClearanceCode, number: "FW-1"), default)));
        Assert.Equal([Today.AddDays(-1).AddMonths(12), Today.AddDays(-1).AddMonths(12)], draft.Certificates.Select(c => c.ExpiresOn!.Value));
        Assert.Equal("certificate.pdf", draft.Certificates[0].File!.FileName);
        draft = Done(await DoAsync(d => d.AddAttachmentAsync(draft.Id, Attachment("report"), default)));
        Assert.Equal("report.pdf", Assert.Single(draft.Attachments).FileName);

        var validation = (await DoAsync(d => d.ValidateAsync(draft.Id, default))).Validation!;
        Assert.DoesNotContain(validation.Checks, c => c.Level == "fail");
        Assert.Equal((100, "compliant", "ready-for-onboarding"), (validation.Completeness, validation.Compliance, validation.Readiness));
        Assert.Equal("Draft 0 2", await StateAsync(draft.Id));

        // Two clicks at once with one key: one record.
        var key = Key();
        var input = new RecordCreateInput(draft.Version, true, "Checked against the original.", null);
        var answers = await Task.WhenAll(Task.Run(() => DoAsync(d => d.CreateAsync(draft.Id, input, key, default))), Task.Run(() => DoAsync(d => d.CreateAsync(draft.Id, input, key, default))));

        Assert.Equal([RecordDraftOutcome.Done, RecordDraftOutcome.Replayed], answers.Select(a => a.Outcome).Order());
        Assert.Equal(answers[0].Created, answers[1].Created);
        Assert.Equal(("CMR-2031-000001", crewId, Now), (answers[0].Created!.RecordNumber, answers[0].Created!.CrewId, answers[0].Created!.CreatedAt));
        Assert.Equal("Active 2 2", await StateAsync(draft.Id));
        Assert.Equal($"FitToWork false {Today.AddDays(-1).AddMonths(12):yyyy-MM-dd}", await ProfileAsync());

        // The draft is gone, and the key belongs to that record.
        var again = await DoAsync(d => d.CreateAsync(draft.Id, input, Key(), default));
        Assert.Equal((RecordDraftOutcome.Conflict, RecordDraftCodes.RecordExists, "CMR-2031-000001"), (again.Outcome, again.Code, again.Existing!.RecordNumber));
        var next = await StartAsync();
        Assert.NotEqual(draft.Id, next.Id);
        Assert.Equal(RecordDraftCodes.KeyReused, (await DoAsync(d => d.CreateAsync(next.Id, input with { Version = next.Version }, key, default))).Code);

        // Every change is in the history, by its author, and no clinical text is.
        var history = await HistoryAsync();
        Assert.Contains("MedicalRecordEntries", history, StringComparison.Ordinal);
        Assert.Contains("CrewCertificates", history, StringComparison.Ordinal);
        Assert.Contains("CrewRecordAttachments", history, StringComparison.Ordinal);
        foreach (var secret in new[] { "MC-SECRET", Provider, "Secret note", "Checked against", "certificate.pdf" })
        {
            Assert.DoesNotContain(secret, history, StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task Creating_NeedsEveryStep_TheConfirmation_AndTheCurrentVersion()
    {
        var draft = await StartAsync();
        var incomplete = await DoAsync(d => d.SaveStepAsync(draft.Id, new RecordDraftStepInput(RecordDraftSteps.Crew, draft.Version, new RecordDraftValues()), default));
        Assert.Equal([RecordDraftFields.Coverage, RecordDraftFields.Purpose], incomplete.Errors!.Keys.Order());

        // Save as Draft takes it.
        var saved = Done(await DoAsync(d => d.SaveStepAsync(
            draft.Id, new RecordDraftStepInput(RecordDraftSteps.Crew, draft.Version, new RecordDraftValues { Purpose = "peme" }, Complete: false), default)));
        Assert.Equal((RecordPurpose.Peme, true), (saved.Purpose, saved.Version != draft.Version));
        Assert.Equal(RecordDraftCodes.StaleVersion,
            (await DoAsync(d => d.SaveStepAsync(draft.Id, new RecordDraftStepInput(RecordDraftSteps.Attachments, draft.Version, null), default))).Code);

        var blocked = await DoAsync(d => d.CreateAsync(draft.Id, new RecordCreateInput(saved.Version, true, null, null), Key(), default));
        Assert.Equal((RecordDraftOutcome.Conflict, RecordDraftCodes.ValidationFailed), (blocked.Outcome, blocked.Code));
        Assert.Equal(["crew", "details"], blocked.Validation!.Checks.Where(c => c.MessageKey == "completeness.step-unfinished").Select(c => c.Params["step"]));

        var ready = await FillAsync(saved);
        var unconfirmed = await DoAsync(d => d.CreateAsync(draft.Id, new RecordCreateInput(ready.Version, false, null, null), "no-key", default));
        Assert.Equal([RecordDraftFields.Confirmed, RecordDraftFields.IdempotencyKey], unconfirmed.Errors!.Keys.Order());
        Assert.Equal(RecordDraftCodes.StaleVersion, (await DoAsync(d => d.CreateAsync(draft.Id, new RecordCreateInput(saved.Version, true, null, null), Key(), default))).Code);
        Assert.Equal("Draft 0 0", await StateAsync(draft.Id));
        Assert.Equal(0L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "RequestNumberCounters" WHERE "ClientId" = {clientId} AND "Series" = 'CMR'"""));
    }

    [DatabaseFact]
    public async Task OnlyItsAuthor_WithEveryPermission_AndForCrewOfTheCompany()
    {
        var draft = await StartAsync();
        foreach (var act in new Func<IRecordDrafts, Task<RecordDraftResult>>[]
                 {
                     d => d.GetAsync(draft.Id, default),
                     d => d.SaveStepAsync(draft.Id, new RecordDraftStepInput("crew", draft.Version, null), default),
                     d => d.DiscardAsync(draft.Id, default),
                     d => d.AddCertificateAsync(draft.Id, Certificate(StandardCrewRecords.VaccinationCode), default),
                     d => d.ChangeCertificateAsync(draft.Id, 1, Certificate(StandardCrewRecords.VaccinationCode), default),
                     d => d.RemoveCertificateAsync(draft.Id, 1, default),
                     d => d.AddAttachmentAsync(draft.Id, Attachment("x"), default),
                     d => d.RemoveAttachmentAsync(draft.Id, 1, default),
                     d => d.ValidateAsync(draft.Id, default),
                     d => d.CreateAsync(draft.Id, new RecordCreateInput(draft.Version, true, null, null), Key(), default),
                 })
        {
            Assert.Equal(RecordDraftOutcome.NotAuthor, (await DoAsync(act, otherId)).Outcome);
            foreach (var missing in Editor)
            {
                var refused = await DoAsync(act, authorId, [.. Editor.Except([missing])]);
                Assert.Equal((RecordDraftOutcome.Refused, missing), (refused.Outcome, refused.MissingPermission));
            }
        }

        var foreign = await database.ScalarAsync<int>($"""SELECT min("Id") FROM "CrewMembers" WHERE "ClientId" <> {clientId}""");
        Assert.Equal(RecordDraftOutcome.NotFound, (await DoAsync(d => d.StartAsync(new RecordDraftStartInput("create", foreign, null), default))).Outcome);
        Assert.Equal(RecordDraftOutcome.NotFound, (await DoAsync(d => d.GetAsync(int.MaxValue, default))).Outcome);
        Assert.Equal([RecordDraftFields.EntryId], (await DoAsync(d => d.StartAsync(new RecordDraftStartInput("update", crewId, null), default))).Errors!.Keys);
        Assert.Equal("Draft 0 0", await StateAsync(draft.Id));

        // Someone who left keeps the draft from being created.
        var ready = await FillAsync(draft);
        await using (var scope = Request())
        {
            var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            (await db.CrewMembers.SingleAsync(c => c.Id == crewId)).IsActive = false;
            await db.SaveChangesAsync();
        }

        var inactive = await DoAsync(d => d.CreateAsync(draft.Id, new RecordCreateInput(ready.Version, true, null, null), Key(), default));
        Assert.Contains(inactive.Validation!.Checks, c => c is { Level: "fail", MessageKey: "crew-match.inactive" });
        Assert.Equal(RecordDraftOutcome.NotFound, (await DoAsync(d => d.StartAsync(new RecordDraftStartInput("certificates", crewId, null), default))).Outcome);
    }

    [DatabaseFact]
    public async Task TheSameExamTwice_IsBlocked_AndAnotherProviderThatDay_OnlyWarns()
    {
        await CreateRecordAsync();
        var draft = await FillAsync(await StartAsync());

        var twice = await DoAsync(d => d.CreateAsync(draft.Id, new RecordCreateInput(draft.Version, true, null, null), Key(), default));
        Assert.Equal(RecordDraftCodes.ValidationFailed, twice.Code);
        Assert.Contains(twice.Validation!.Checks, c => c is { Rule: RecordRules.SameExam, Level: "fail" });

        draft = Done(await DoAsync(d => d.SaveStepAsync(draft.Id, Details(draft.Version, provider: "Another Clinic"), default)));
        var validation = (await DoAsync(d => d.ValidateAsync(draft.Id, default))).Validation!;
        Assert.Contains(validation.Checks, c => c is { Rule: RecordRules.SameExam, Level: "warn" });
        Assert.Equal("warn", validation.Result);
        Assert.Equal(RecordDraftOutcome.Done, (await DoAsync(d => d.CreateAsync(draft.Id, new RecordCreateInput(draft.Version, true, null, null), Key(), default))).Outcome);
    }

    // ---- Update Record ----

    [DatabaseFact]
    public async Task AnUpdate_SupersedesTheRecord_ReplacesAndWithdrawsCertificates_AndKeepsTheRest()
    {
        var first = await CreateRecordAsync(StandardCrewRecords.MedicalCertificateCode, StandardCrewRecords.FitToWorkClearanceCode, StandardCrewRecords.VaccinationCode);
        var updateId = await UpdateRequestAsync();
        var rival = await StartAsync(RecordDraftModes.Update, otherId);
        var draft = await StartAsync(RecordDraftModes.Update);

        Assert.NotEqual(rival.Id, draft.Id);
        Assert.Equal((new DraftBaseView(first.EntryId, first.RecordNumber, true), Provider, FitnessOutcome.FitToWork, updateId),
            (draft.Base, draft.ExternalProvider, draft.Outcome, draft.UpdateRequest!.Id));
        Assert.Equal(3, draft.CurrentCertificates.Count);
        int Held(string type) => draft.CurrentCertificates.Single(c => c.TypeCode == type).Id;
        var (medical, vaccination) = (Held(StandardCrewRecords.MedicalCertificateCode), Held(StandardCrewRecords.VaccinationCode));

        draft = Done(await DoAsync(d => d.AddCertificateAsync(
            draft.Id, Certificate(StandardCrewRecords.MedicalCertificateCode, number: "MC-2", issued: Today.AddDays(-3), replaces: medical), default)));
        var wrongType = await DoAsync(d => d.AddCertificateAsync(draft.Id, Certificate(StandardCrewRecords.DrugAlcoholTestCode, replaces: vaccination, outcome: "Acceptable"), default));
        Assert.Equal([RecordDraftFields.ReplacesCertificateId], wrongType.Errors!.Keys);

        RecordDraftStepInput Withdraw(int id, string reason) => new(
            RecordDraftSteps.Certificates, draft.Version, new RecordDraftValues { Withdrawals = [new CertificateWithdrawalInput(id, reason)] });
        Assert.Equal([RecordDraftFields.Withdrawals], (await DoAsync(d => d.SaveStepAsync(draft.Id, Withdraw(medical, WithdrawalReasons.EnteredInError), default))).Errors!.Keys);
        Assert.Equal([RecordDraftFields.Withdrawals], (await DoAsync(d => d.SaveStepAsync(draft.Id, Withdraw(vaccination, WithdrawalReasons.LaterUnfit), default))).Errors!.Keys);
        draft = Done(await DoAsync(d => d.SaveStepAsync(draft.Id, Withdraw(vaccination, WithdrawalReasons.EnteredInError), default)));
        Assert.Equal(WithdrawalReasons.EnteredInError, draft.CurrentCertificates.Single(c => c.Id == vaccination).WithdrawReason);

        var wrongRequest = await DoAsync(d => d.CreateAsync(draft.Id, new RecordCreateInput(draft.Version, true, null, int.MaxValue), Key(), default));
        Assert.Equal([RecordDraftFields.FulfilUpdateRequestId], wrongRequest.Errors!.Keys);
        var created = (await DoAsync(d => d.CreateAsync(draft.Id, new RecordCreateInput(draft.Version, true, null, updateId), Key(), default))).Created!;

        Assert.Equal("CMR-2031-000002", created.RecordNumber);
        Assert.Equal("Superseded 1 0; Active 1 0", $"{await StateAsync(first.EntryId)}; {await StateAsync(created.EntryId)}");
        Assert.Equal("FIT_TO_WORK_CLEARANCE Current,MEDICAL_CERTIFICATE Current,MEDICAL_CERTIFICATE Replaced,VACCINATION Withdrawn", await CertificatesAsync());
        Assert.Equal($"Fulfilled {created.EntryId}", await database.ScalarAsync<string>($"""SELECT "Status" || ' ' || "FulfilledByEntryId" FROM "RecordUpdateRequests" WHERE "Id" = {updateId}"""));
        Assert.Equal(0L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "CrewCertificateWithdrawals" WHERE "ClientId" = {clientId}"""));

        // The other officer started from a record that isn't current any more.
        Assert.False(Done(await DoAsync(d => d.GetAsync(rival.Id, default), otherId)).Base!.IsCurrent);
        Assert.Equal(RecordDraftCodes.StaleRecord, (await DoAsync(d => d.ValidateAsync(rival.Id, default), otherId)).Code);
        Assert.Equal(RecordDraftCodes.StaleRecord,
            (await DoAsync(d => d.CreateAsync(rival.Id, new RecordCreateInput(rival.Version, true, null, null), Key(), default), otherId)).Code);

        // A closed update request can't be fulfilled again; then nothing is created.
        var next = await FillAsync(await StartAsync(), exam: Today);
        Assert.Equal(RecordDraftCodes.UpdateRequestClosed,
            (await DoAsync(d => d.CreateAsync(next.Id, new RecordCreateInput(next.Version, true, null, updateId), Key(), default))).Code);
        Assert.Equal("Draft 0 0", await StateAsync(next.Id));
    }

    // ---- Upload Certificate ----

    [DatabaseFact]
    public async Task UploadedCertificates_AreAdded_AndNeverChangeTheMedicalStatus()
    {
        await CreateRecordAsync(StandardCrewRecords.FitToWorkClearanceCode);
        var before = await ProfileAsync();
        var draft = await StartAsync(RecordDraftModes.Certificates);

        Assert.Equal([RecordDraftFields.Step], (await DoAsync(d => d.SaveStepAsync(draft.Id, Details(draft.Version), default))).Errors!.Keys);
        Assert.Equal([RecordDraftFields.Certificates],
            (await DoAsync(d => d.SaveStepAsync(draft.Id, new RecordDraftStepInput(RecordDraftSteps.Certificates, draft.Version, null), default))).Errors!.Keys);
        Assert.Equal(RecordDraftCodes.ValidationFailed, (await DoAsync(d => d.CreateAsync(draft.Id, new RecordCreateInput(draft.Version, true, null, null), Key(), default))).Code);

        draft = Done(await DoAsync(d => d.AddCertificateAsync(draft.Id, Certificate(StandardCrewRecords.VaccinationCode, file: "vaccine"), default)));
        Assert.Equal(RecordDraftOutcome.Done, (await DoAsync(d => d.CreateAsync(draft.Id, new RecordCreateInput(draft.Version, true, null, null), Key(), default))).Outcome);

        Assert.Equal(before, await ProfileAsync());
        Assert.Equal("FIT_TO_WORK_CLEARANCE Current,VACCINATION Current", await CertificatesAsync());
        Assert.Equal("CertificateFiling", await database.ScalarAsync<string>($"""SELECT "Kind" FROM "MedicalRecordEntries" WHERE "Id" = {draft.Id}"""));
    }

    // ---- Certificates and files of a draft ----

    [DatabaseFact]
    public async Task UploadCertificate_FilesNewCertificates_AndNothingElse()
    {
        string[] uploader = [Permissions.CrewRecordsView, Permissions.CrewRecordsViewClinical, Permissions.CrewRecordsUploadCertificate];
        async Task RefusedAsync(Func<IRecordDrafts, Task<RecordDraftResult>> act, string[] permissions, string missing)
        {
            var refused = await DoAsync(act, permissions: permissions);
            Assert.Equal((RecordDraftOutcome.Refused, missing), (refused.Outcome, refused.MissingPermission));
        }

        Task<RecordDraftResult> Start(IRecordDrafts drafts, string mode) => drafts.StartAsync(new RecordDraftStartInput(mode, crewId, null), default);
        await CreateRecordAsync("MEDICAL_CERTIFICATE");
        var whole = await StartAsync();
        var held = await database.ScalarAsync<int>($"""SELECT "Id" FROM "CrewCertificates" WHERE "CrewMemberId" = {crewId}""");
        var asked = await UpdateRequestAsync();

        // Not at the status level, not without the permission, and never a whole record, not even an older draft of one.
        await RefusedAsync(d => Start(d, "certificates"), [Permissions.CrewRecordsView, Permissions.CrewRecordsUploadCertificate], Permissions.CrewRecordsViewClinical);
        await RefusedAsync(d => Start(d, "certificates"), [Permissions.CrewRecordsView, Permissions.CrewRecordsViewClinical], Permissions.CrewRecordsEdit);
        await RefusedAsync(d => Start(d, "create"), uploader, Permissions.CrewRecordsEdit);
        await RefusedAsync(d => Start(d, "update"), uploader, Permissions.CrewRecordsEdit);
        await RefusedAsync(d => d.GetAsync(whole.Id, default), uploader, Permissions.CrewRecordsEdit);
        await RefusedAsync(d => d.DiscardAsync(whole.Id, default), uploader, Permissions.CrewRecordsEdit);

        // Naming the certificate to replace, and closing an update request, stay an editor's.
        var draft = Done(await DoAsync(d => Start(d, "certificates"), permissions: uploader));
        await RefusedAsync(d => d.AddCertificateAsync(draft.Id, Certificate("MEDICAL_CERTIFICATE", "A-9", Today.AddDays(-40), replaces: held), default), uploader, Permissions.CrewRecordsEdit);
        draft = Done(await DoAsync(d => d.AddCertificateAsync(draft.Id, Certificate("FIT_TO_WORK_CLEARANCE", "F-1", file: "clearance"), default), permissions: uploader));
        await RefusedAsync(d => d.CreateAsync(draft.Id, new RecordCreateInput(draft.Version, true, null, asked), Key(), default), uploader, Permissions.CrewRecordsEdit);

        // Completing it is safe to repeat, and the crew member's compliance follows.
        Assert.Contains("true", await ProfileAsync());
        var key = Key();
        Task<RecordDraftResult> CompleteAsync() =>
            DoAsync(d => d.CreateAsync(draft.Id, new RecordCreateInput(draft.Version, true, null, null), key, default), permissions: uploader);
        var completed = await CompleteAsync();
        var repeated = await CompleteAsync();
        Assert.Equal((RecordDraftOutcome.Done, RecordDraftOutcome.Replayed, completed.Created), (completed.Outcome, repeated.Outcome, repeated.Created));
        Assert.Equal("FIT_TO_WORK_CLEARANCE Current,MEDICAL_CERTIFICATE Current", await CertificatesAsync());
        Assert.StartsWith("FitToWork false", await ProfileAsync());
        Assert.Contains("CrewCertificates", await HistoryAsync());
    }

    [DatabaseFact]
    public async Task UploadingACertificate_AnswersValid_Warnings_OrAProblem()
    {
        var draft = await StartAsync(RecordDraftModes.Certificates);
        async Task<RecordValidationView> ResultAsync(RecordCertificateInput certificate)
        {
            foreach (var earlier in draft.Certificates)
            {
                draft = Done(await DoAsync(d => d.RemoveCertificateAsync(draft.Id, earlier.Id, default)));
            }

            draft = Done(await DoAsync(d => d.AddCertificateAsync(draft.Id, certificate, default)));
            return (await DoAsync(d => d.ValidateAsync(draft.Id, default))).Validation!;
        }

        static string Findings(RecordValidationView view) => string.Join(", ", view.Checks.Where(c => c.Level != "pass").Select(c => c.MessageKey));

        // Everything the crew member needs is there: no finding at all.
        await CreateRecordAsync("MEDICAL_CERTIFICATE");
        var valid = await ResultAsync(Certificate("FIT_TO_WORK_CLEARANCE", "F-1", file: "one"));
        Assert.Equal(("pass", "", "compliant"), (valid.Result, Findings(valid), valid.Compliance));

        // An expired one is history: it is filed with a warning and doesn't make the crew member compliant.
        var expired = await ResultAsync(Certificate("FIT_TO_WORK_CLEARANCE", "F-1", Today.AddYears(-3), file: "two"));
        Assert.Equal(("warn", "dates.expired", "non-compliant"), (expired.Result, Findings(expired), expired.Compliance));

        // Longer than the policy allows, or issued in the future.
        var tooLong = await ResultAsync(Certificate("FIT_TO_WORK_CLEARANCE", "F-1", file: "three") with { ExpiresOn = Today.AddYears(5).ToString("yyyy-MM-dd") });
        Assert.Equal(("fail", "validity.too-long", null), (tooLong.Result, Findings(tooLong), tooLong.Compliance));

        // The one that is filed already, by type and number, can't be filed again.
        draft = Done(await DoAsync(d => d.AddCertificateAsync(draft.Id, Certificate("VACCINATION", "V-1", file: "four"), default)));
        draft = Done(await DoAsync(d => d.RemoveCertificateAsync(draft.Id, draft.Certificates[0].Id, default)));
        Assert.NotNull((await DoAsync(d => d.CreateAsync(draft.Id, new RecordCreateInput(draft.Version, true, null, null), Key(), default))).Created);
        draft = await StartAsync(RecordDraftModes.Certificates);
        var duplicate = await ResultAsync(Certificate("VACCINATION", "v-1", file: "five"));
        Assert.Equal("fail", duplicate.Result);
        Assert.Contains("duplicate.certificate", Findings(duplicate));
        Assert.Equal(RecordDraftCodes.ValidationFailed,
            (await DoAsync(d => d.CreateAsync(draft.Id, new RecordCreateInput(draft.Version, true, null, null), Key(), default))).Code);

        // The file's content decides its format, not its name.
        var fake = await DoAsync(d => d.AddCertificateAsync(
            draft.Id, Certificate("VACCINATION", "V-2") with { Content = new MemoryStream("not a pdf"u8.ToArray()), FileName = "real.pdf" }, default));
        Assert.Equal(RecordDraftOutcome.Invalid, fake.Outcome);
        Assert.NotNull(fake.Code);
    }

    [DatabaseFact]
    public async Task Certificates_AreAddedOnce_Changed_AndRemovedWithTheirFiles()
    {
        var draft = await StartAsync(RecordDraftModes.Certificates);
        Task<RecordDraftResult> Add(RecordCertificateInput input) => DoAsync(d => d.AddCertificateAsync(draft.Id, input, default));

        Assert.Equal([RecordDraftFields.IssuedOn, RecordDraftFields.Issuer, RecordDraftFields.TypeCode],
            (await Add(new RecordCertificateInput(null, null, null, null, null, null, null, null, null))).Errors!.Keys.Order());
        var one = Done(await Add(Certificate(StandardCrewRecords.VaccinationCode, number: "V-1")));
        var same = Done(await Add(Certificate(StandardCrewRecords.VaccinationCode, number: "V-1")));
        Assert.Equal(one.Certificates[0].Id, Assert.Single(same.Certificates).Id);

        var certificate = same.Certificates[0];
        Task<RecordDraftResult> Change(RecordCertificateInput input, uint version) =>
            DoAsync(d => d.ChangeCertificateAsync(draft.Id, certificate.Id, input with { Version = version.ToString() }, default));
        var withFile = Done(await Change(Certificate(StandardCrewRecords.VaccinationCode, number: "V-2", file: "first"), certificate.Version)).Certificates[0];
        Assert.Equal(("V-2", "first.pdf"), (withFile.Number, withFile.File!.FileName));
        Assert.Equal(1, Stored());
        Assert.Equal(RecordDraftCodes.StaleVersion, (await Change(Certificate(StandardCrewRecords.VaccinationCode), certificate.Version)).Code);

        // Another file takes the first one's place; the same content twice on one draft is refused.
        var changed = Done(await Change(Certificate(StandardCrewRecords.VaccinationCode, number: "V-2", file: "second"), withFile.Version)).Certificates[0];
        Assert.Equal(("second.pdf", 1), (changed.File!.FileName, Stored()));
        Assert.Equal(AttachmentErrorCodes.FileDuplicate, (await DoAsync(d => d.AddAttachmentAsync(draft.Id, Attachment("second"), default))).Code);
        Assert.Equal(AttachmentErrorCodes.FileType,
            (await DoAsync(d => d.AddAttachmentAsync(draft.Id, new RecordAttachmentInput(new MemoryStream(Encoding.ASCII.GetBytes("hello")), "x.pdf", reportTypeId.ToString(), null), default))).Code);
        Assert.Equal(1, Stored());

        var bare = Done(await Change(Certificate(StandardCrewRecords.VaccinationCode, number: "V-2") with { RemoveFile = "true" }, changed.Version)).Certificates[0];
        Assert.Equal((null, 0), (bare.File, Stored()));
        Done(await Change(Certificate(StandardCrewRecords.VaccinationCode, number: "V-2", file: "third"), bare.Version));

        var attached = Done(await DoAsync(d => d.AddAttachmentAsync(draft.Id, Attachment("extra"), default)));
        Assert.Equal(2, Stored());
        Assert.Equal(RecordDraftOutcome.NotFound, (await DoAsync(d => d.RemoveAttachmentAsync(draft.Id, attached.Certificates[0].File!.Id, default))).Outcome);
        Assert.Empty(Done(await DoAsync(d => d.RemoveAttachmentAsync(draft.Id, attached.Attachments[0].Id, default))).Attachments);
        Assert.Empty(Done(await DoAsync(d => d.RemoveCertificateAsync(draft.Id, certificate.Id, default))).Certificates);
        Assert.Equal(0, Stored());
    }

    [DatabaseFact]
    public async Task ACertificatesType_CanBeChanged_AndItsFileStaysOrIsReplaced()
    {
        var draft = await StartAsync(RecordDraftModes.Certificates);
        var saved = Assert.Single(Done(await DoAsync(d => d.AddCertificateAsync(draft.Id, Certificate(StandardCrewRecords.VaccinationCode, number: "T-1", file: "first"), default))).Certificates);
        async Task<DraftCertificateView> Change(DraftCertificateView from, RecordCertificateInput input) => Assert.Single(
            Done(await DoAsync(d => d.ChangeCertificateAsync(draft.Id, from.Id, input with { Version = from.Version.ToString() }, default))).Certificates);

        var medical = await Change(saved, Certificate(StandardCrewRecords.MedicalCertificateCode, number: "T-1"));
        Assert.Equal((StandardCrewRecords.MedicalCertificateCode, saved.File!.Id, 1), (medical.TypeCode, medical.File!.Id, Stored()));

        var refiled = await Change(medical, Certificate(StandardCrewRecords.VaccinationCode, number: "T-1", file: "second"));
        Assert.Equal((StandardCrewRecords.VaccinationCode, "second.pdf", 1), (refiled.TypeCode, refiled.File!.FileName, Stored()));

        var bare = await Change(refiled, Certificate(StandardCrewRecords.MedicalCertificateCode, number: "T-1") with { RemoveFile = "true" });
        Assert.Equal((StandardCrewRecords.MedicalCertificateCode, null, 0), (bare.TypeCode, bare.File, Stored()));
    }

    [DatabaseFact]
    public async Task ARecordTakesTwentyFiles_AndDiscardingRemovesThemAll()
    {
        var draft = await StartAsync(RecordDraftModes.Certificates);
        Done(await DoAsync(d => d.AddCertificateAsync(draft.Id, Certificate(StandardCrewRecords.VaccinationCode, file: "certificate"), default)));
        for (var i = 1; i < CrewRecordAttachment.MaxPerRecord; i++)
        {
            Done(await DoAsync(d => d.AddAttachmentAsync(draft.Id, Attachment($"file-{i}"), default)));
        }

        Assert.Equal(AttachmentErrorCodes.TooManyFiles, (await DoAsync(d => d.AddAttachmentAsync(draft.Id, Attachment("one more"), default))).Code);
        Assert.Equal(20, Stored());

        Assert.Equal(RecordDraftOutcome.Done, (await DoAsync(d => d.DiscardAsync(draft.Id, default))).Outcome);
        Assert.Equal(0, Stored());
        Assert.Equal(0L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRecordEntries" WHERE "ClientId" = {clientId}"""));
        Assert.Equal(RecordDraftOutcome.NotFound, (await DoAsync(d => d.GetAsync(draft.Id, default))).Outcome);
    }

    [DatabaseFact]
    public async Task StartingTwiceAtOnce_OpensOneDraft()
    {
        var drafts = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => StartAsync())));

        Assert.Single(drafts.Select(d => d.Id).Distinct());
        Assert.NotEqual(drafts[0].Id, (await StartAsync(RecordDraftModes.Certificates)).Id);
    }

    [DatabaseFact]
    public async Task TheOptions_HaveTheChoicesAndTheValidityOfEachPurpose()
    {
        await using var scope = Request(authorId);
        var options = await Drafts(scope, Editor).OptionsAsync(default);

        Assert.Equal(StandardCrewRecords.CertificateTypes.Select(t => t.Code), options.CertificateTypes.Select(t => t.Code));
        Assert.Equal([null, .. Enum.GetNames<RecordPurpose>()], options.ClearanceValidity.Select(v => v.Purpose));
        Assert.All(options.ClearanceValidity, v => Assert.InRange(v.DefaultMonths, 1, v.MaxMonths));
        Assert.Equal((20, AttachmentRules.MaxFileBytes), (options.MaxFiles, options.MaxFileBytes));
        Assert.Contains(options.DocumentTypes, t => t.Code == StandardDocumentTypes.MedicalExamReportCode);
        Assert.Empty(await Drafts(scope, Editor).LinkableRequestsAsync(crewId, null, default));
    }

    // ---- Request Renewal (C-3) ----

    [DatabaseFact]
    public async Task ARenewal_StartsFromTheRecord_AndIsLinkedWithTheFirstSave()
    {
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IStandardLookupSync>().SyncAllClientsAsync(CancellationToken.None);
        }

        // Without a record: a periodic exam, and nothing to link.
        var empty = (await PrefillAsync(crewId))!;
        Assert.Equal((crewId, "PERIODIC", null), (empty.Crew.Id, await PurposeAsync(empty.PurposeId), empty.RecordId));
        var record = await CreateRecordAsync();
        var renewal = (await PrefillAsync(crewId))!;
        Assert.Equal((StandardLookups.PemeCode, record.EntryId), (await PurposeAsync(renewal.PurposeId), renewal.RecordId!.Value));
        Assert.Null(await PrefillAsync(int.MaxValue));

        await using var viewers = TestDatabase.Services(database.RuntimeConnectionString, s => s.AddSingleton<ICurrentPermissions>(new Granted(Permissions.CrewRecordsView)));
        var unitId = await database.ScalarAsync<int>($"""SELECT min("Id") FROM "RequestingUnits" WHERE "ClientId" = {clientId}""");
        MedicalRequestDraftInput Input(int crew, int? renews, uint? version = null) =>
            new("MedicalService", null, crew, renewal.PurposeId, null, "Standard", unitId, DateOnly.FromDateTime(DateTime.UtcNow).AddDays(60), null, version, renews);
        async Task<DraftSaveResult> SaveAsync(ServiceProvider from, Func<IMedicalRequestDrafts, Task<DraftSaveResult>> act)
        {
            await using var scope = TestDatabase.Request(from, clientId, authorId);
            return await act(scope.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>());
        }

        // Another crew member's record, a draft, or a user who may not see records: the same answer, and nothing is saved.
        var draft = await StartAsync();
        foreach (var refused in new[]
        {
            await SaveAsync(viewers, d => d.CreateAsync(Input(otherCrewId, record.EntryId), default)),
            await SaveAsync(viewers, d => d.CreateAsync(Input(crewId, draft.Id), default)),
            await SaveAsync(services, d => d.CreateAsync(Input(crewId, record.EntryId), default)),
        })
        {
            Assert.Equal(DraftSaveOutcome.Invalid, refused.Outcome);
            Assert.Equal([MedicalRequestDraftValidator.RecordUnavailable], refused.Errors![MedicalRequestFields.RenewsRecordId]);
        }

        Assert.Equal(0L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequests" WHERE "ClientId" = {clientId}"""));

        var saved = (await SaveAsync(viewers, d => d.CreateAsync(Input(crewId, record.EntryId), default))).Saved!;
        Task<string> LinksAsync() => database.ScalarAsync<string>($"""
            SELECT COALESCE(string_agg("MedicalRequestId" || '>' || "RecordEntryId", ','), '-') FROM "MedicalRequestRenewals" WHERE "ClientId" = {clientId}
            """);
        Assert.Equal($"{saved.Id}>{record.EntryId}", await LinksAsync());

        // A later save keeps the link; another crew member ends it.
        saved = (await SaveAsync(services, d => d.UpdateAsync(saved.Id, Input(crewId, null, saved.Version), default))).Saved!;
        Assert.Equal($"{saved.Id}>{record.EntryId}", await LinksAsync());
        Assert.Equal(DraftSaveOutcome.Saved, (await SaveAsync(services, d => d.UpdateAsync(saved.Id, Input(otherCrewId, null, saved.Version), default))).Outcome);
        Assert.Equal("-", await LinksAsync());

        // Discarding a linked draft ends its link and leaves the record.
        var discarded = (await SaveAsync(viewers, d => d.CreateAsync(Input(crewId, record.EntryId), default))).Saved!;
        Assert.Equal($"{discarded.Id}>{record.EntryId}", await LinksAsync());
        Assert.Equal(DraftSaveOutcome.Saved, (await SaveAsync(services, d => d.DiscardAsync(discarded.Id, default))).Outcome);
        Assert.Equal("-", await LinksAsync());
        Assert.Equal(1L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRecordEntries" WHERE "Id" = {record.EntryId}"""));
    }

    private async Task<RecordRenewalView?> PrefillAsync(int crew)
    {
        await using var scope = Request(authorId);
        return await scope.ServiceProvider.GetRequiredService<IRecordRenewals>().PrefillAsync(crew, null, default);
    }

    private Task<string> PurposeAsync(int? id) => database.ScalarAsync<string>($"""SELECT "Code" FROM "MedicalRequestPurposes" WHERE "Id" = {id}""");

    // ---- Setup ----

    private AsyncServiceScope Request(int? userId = null) => TestDatabase.Request(services, clientId, userId);

    private async Task<int> UserAsync()
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser(code, $"draft.{Guid.NewGuid():N}@demo.example", "Draft Author", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), SystemRoles.MedicalOfficer),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private static RecordDraftService Drafts(AsyncServiceScope scope, string[] permissions)
    {
        var provider = scope.ServiceProvider;
        return new RecordDraftService(
            provider.GetRequiredService<IRecordDraftStore>(), provider.GetRequiredService<IFileStorage>(), provider.GetRequiredService<IAttachmentScanner>(),
            provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentUser>(), new Granted(permissions), new FixedClock());
    }

    /// <summary>One command, in a request of its own.</summary>
    private async Task<RecordDraftResult> DoAsync(Func<IRecordDrafts, Task<RecordDraftResult>> act, int? userId = null, string[]? permissions = null)
    {
        await using var scope = Request(userId ?? authorId);
        return await act(Drafts(scope, permissions ?? Editor));
    }

    private static RecordDraftView Done(RecordDraftResult result)
    {
        Assert.True(result.Outcome == RecordDraftOutcome.Done,
            $"{result.Outcome} {result.Code} {string.Join("; ", (result.Errors ?? new Dictionary<string, string[]>()).Select(e => $"{e.Key}: {string.Join(' ', e.Value)}"))}");
        return result.Draft!;
    }

    private async Task<RecordDraftView> StartAsync(string mode = RecordDraftModes.Create, int? userId = null) =>
        Done(await DoAsync(d => d.StartAsync(new RecordDraftStartInput(mode, crewId, null), default), userId));

    private static RecordDraftStepInput Details(uint version, string provider = Provider, DateOnly? exam = null) => new(
        RecordDraftSteps.Details, version,
        new RecordDraftValues { ExamDate = exam ?? Today.AddDays(-1), ExternalProvider = provider, Outcome = "FitToWork", Notes = "Secret note" });

    /// <summary>Steps 1 and 2, complete.</summary>
    private async Task<RecordDraftView> FillAsync(RecordDraftView draft, DateOnly? exam = null)
    {
        draft = Done(await DoAsync(d => d.SaveStepAsync(
            draft.Id,
            new RecordDraftStepInput(RecordDraftSteps.Crew, draft.Version, new RecordDraftValues { Purpose = "Peme", Coverage = ["MedicalHistoryExam"] }),
            default)));
        return Done(await DoAsync(d => d.SaveStepAsync(draft.Id, Details(draft.Version, exam: exam), default)));
    }

    private async Task<RecordCreatedView> CreateRecordAsync(params string[] certificateTypes)
    {
        var draft = await FillAsync(await StartAsync());
        foreach (var type in certificateTypes)
        {
            draft = Done(await DoAsync(d => d.AddCertificateAsync(draft.Id, Certificate(type), default)));
        }

        var created = await DoAsync(d => d.CreateAsync(draft.Id, new RecordCreateInput(draft.Version, true, null, null), Key(), default));
        return created.Created ?? throw new InvalidOperationException($"{created.Outcome} {created.Code}");
    }

    private async Task<int> UpdateRequestAsync()
    {
        await using var scope = Request(otherId);
        var provider = scope.ServiceProvider;
        var asked = await new RecordUpdateService(
                provider.GetRequiredService<IRecordUpdateStore>(), provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentUser>(),
                new Granted(Permissions.CrewRecordsView, Permissions.CrewRecordsRequestUpdate), new FixedClock())
            .CreateAsync(crewId, new RecordUpdateInput("certificate-expiring", Today.AddDays(7), authorId), Key(), default);
        Assert.Equal(RecordUpdateOutcome.Done, asked.Outcome);
        return await database.ScalarAsync<int>($"""SELECT "Id" FROM "RecordUpdateRequests" WHERE "ClientId" = {clientId} AND "Status" = 'Open'""");
    }

    private static RecordCertificateInput Certificate(
        string type, string? number = null, DateOnly? issued = null, string? file = null, int? replaces = null, string? outcome = null) => new(
            file is null ? null : Pdf(file), file is null ? null : $"{file}.pdf", type, "Issuing Clinic", number,
            (issued ?? Today.AddDays(-1)).ToString("yyyy-MM-dd"), null, outcome, replaces?.ToString());

    private RecordAttachmentInput Attachment(string marker) => new(Pdf(marker), $"{marker}.pdf", reportTypeId.ToString(), null);

    private static MemoryStream Pdf(string marker) =>
        new(Encoding.ASCII.GetBytes($"%PDF-1.7\n1 0 obj << /Type /Catalog /Marker ({marker}) >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n"));

    private static string Key() => Guid.NewGuid().ToString();

    private int Stored() => ((ImmunoCare.Infrastructure.Storage.InMemoryFileStorage)services.GetRequiredService<IFileStorage>()).Keys.Count;

    /// <summary>The entry's status, its certificates in use and its files.</summary>
    private Task<string> StateAsync(int entryId) => database.ScalarAsync<string>($"""
        SELECT e."Status" || ' ' || (SELECT count(*) FROM "CrewCertificates" c WHERE c."EntryId" = e."Id" AND c."State" = 'Current')
            || ' ' || (SELECT count(*) FROM "CrewRecordAttachments" a WHERE a."EntryId" = e."Id")
        FROM "MedicalRecordEntries" e WHERE e."Id" = {entryId}
        """);

    private Task<string> CertificatesAsync() => database.ScalarAsync<string>($"""
        SELECT string_agg(t."Code" || ' ' || c."State", ',' ORDER BY t."Code", c."State")
        FROM "CrewCertificates" c JOIN "CrewCertificateTypes" t ON t."Id" = c."CertificateTypeId" WHERE c."CrewMemberId" = {crewId}
        """);

    private Task<string> ProfileAsync() => database.ScalarAsync<string>($"""
        SELECT "MedicalStatus" || ' ' || "CriticalMissing" || ' ' || COALESCE("ClearanceValidUntil"::text, '-') FROM "CrewMedicalProfiles" WHERE "CrewMemberId" = {crewId}
        """);

    private Task<string> HistoryAsync() => database.ScalarAsync<string>($"""
        SELECT string_agg(to_jsonb(a)::text, ' ') FROM "AuditLogs" a WHERE a."ClientId" = {clientId} AND a."UserId" = {authorId}
        """);

    private sealed class Granted(params string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
