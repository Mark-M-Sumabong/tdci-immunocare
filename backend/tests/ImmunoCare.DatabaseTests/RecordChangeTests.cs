using System.Security.Cryptography;
using System.Text;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Record updates and the next review (crew-medical-records.md, module B1) on a real PostgreSQL as the API's runtime
/// account: applied directly or after an approval, what is kept, and who may see and decide them.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class RecordChangeTests(TestDatabase database) : IAsyncLifetime
{
    private static readonly DateOnly Today = new(2031, 6, 16);
    private static readonly DateTimeOffset Now = new DateTimeOffset(2031, 6, 16, 9, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime();
    private static readonly string[] Officer = [Permissions.CrewRecordsView, Permissions.CrewRecordsViewClinical, Permissions.CrewRecordsRequestUpdate, Permissions.CrewRecordsEdit];
    private static readonly string[] Applier = [.. Officer, Permissions.CrewRecordsApplyUpdate];
    private static readonly string[] Approver = [Permissions.CrewRecordsView, Permissions.CrewRecordsViewClinical];

    private readonly string code = $"RC{RandomNumberGenerator.GetHexString(8)}";
    private ServiceProvider services = null!;
    private int clientId;
    private int authorId;
    private int approverId;
    private int clerkId;
    private int crewId;
    private int otherCrewId;
    private int deploymentId;
    private int examId;
    private int certificateId;
    private int reportTypeId;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES ('{code}', 'Record Changes Test', 'Asia/Manila', TRUE, now())"""));
        clientId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "Clients" WHERE "Code" = '{code}'""");
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISystemRoleSync>().SyncAllClientsAsync(CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<IStandardLookupSync>().SyncAllClientsAsync(CancellationToken.None);
        }

        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ICrewRecordMaintenance>().RunAsync(CancellationToken.None);
        }

        authorId = await UserAsync("Ana Author", SystemRoles.MedicalOfficer);
        approverId = await UserAsync("Omar Officer", SystemRoles.MedicalOfficer);
        clerkId = await UserAsync("Carla Clerk", SystemRoles.HrManager);
        await using (var scope = Request(authorId))
        {
            var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            db.DocumentTypes.AddRange(StandardDocumentTypes.All.Select(t => new DocumentType { ClientId = clientId, Code = t.Code, Name = t.Name, SortOrder = t.SortOrder, Sensitivity = t.Sensitivity }));
            var (first, second) = (ClientSeparationTests.NewCrewMember($"{code}-1", clientId), ClientSeparationTests.NewCrewMember($"{code}-2", clientId));
            var vessel = new Vessel { ClientId = clientId, Name = "MV Test" };
            db.CrewMembers.AddRange(first, second);
            db.Vessels.Add(vessel);
            await db.SaveChangesAsync();
            (crewId, otherCrewId) = (first.Id, second.Id);
            var deployment = new CrewDeployment
            {
                ClientId = clientId, CrewMemberId = crewId, VesselId = vessel.Id, Position = "Cook", JoiningDate = Today.AddDays(400), Status = DeploymentStatus.Planned,
            };
            db.CrewDeployments.Add(deployment);

            // The record they start with: an examination with its Medical Certificate and its clearance.
            var types = await db.CrewCertificateTypes.ToDictionaryAsync(t => t.Code, t => t.Id);
            var exam = new MedicalRecordEntry
            {
                ClientId = clientId, CrewMemberId = crewId, Kind = RecordEntryKind.MedicalRecord, Source = RecordEntrySource.Manual, Purpose = RecordPurpose.Peme,
                Coverage = [RecordCoverage.MedicalHistoryExam], ExamDate = Today.AddDays(-340), ExternalProvider = "Harbor Test Clinic", Outcome = FitnessOutcome.FitToWork,
                Notes = "Secret exam note",
            };
            db.MedicalRecordEntries.Add(exam);
            CrewCertificate Held(string type, string number) => new()
            {
                ClientId = clientId, CrewMemberId = crewId, Entry = exam, CertificateTypeId = types[type], Issuer = "Harbor Test Clinic", Number = number,
                IssuedOn = Today.AddDays(-340), ExpiresOn = Today.AddDays(20),
            };
            var certificate = Held(StandardCrewRecords.MedicalCertificateCode, "MC-OLD");
            var clearance = Held(StandardCrewRecords.FitToWorkClearanceCode, "FW-OLD");
            db.CrewCertificates.AddRange(certificate, clearance);
            exam.Activate("CMR-2030-000900", authorId, Now.AddDays(-340), Guid.NewGuid());
            certificate.File();
            clearance.File();
            await db.SaveChangesAsync();
            (examId, certificateId, deploymentId) = (exam.Id, certificate.Id, deployment.Id);
            reportTypeId = await db.DocumentTypes.Where(t => t.Code == StandardDocumentTypes.MedicalExamReportCode).Select(t => t.Id).SingleAsync();
        }
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    // ---- Applied directly ----

    [DatabaseFact]
    public async Task ARenewal_IsAppliedDirectly_KeepsTheOldCertificate_AndHappensOnce()
    {
        var update = Done(await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput("update", certificateId, null, "certificate-expiring"), default), Applier));

        // It starts with the record as it is, and a second start opens the same draft.
        Assert.Equal(("draft", "update", "certificate", certificateId, "Medical Certificate"), (update.Status, update.Type, update.Subject.Kind, update.Subject.Id, update.Subject.Name));
        Assert.DoesNotContain(update.Fields, f => f.Changed);
        Assert.False(update.NeedsApproval);
        Assert.Equal(update.Id, Done(await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput("add", null, null, "other"), default), Applier)).Id);
        Assert.Equal(["change.none", "change.request-unfinished", "documents.certificate-file"], Failures(update.Validation!).Except(["change.not-newer"]));
        Assert.Contains("change.not-newer", Failures(update.Validation!));

        update = await RenewalAsync(update);

        // Only what is different counts as changed.
        Assert.Equal(["document", "expiresOn", "issuedOn", "number"], update.Fields.Where(f => f.Changed).Select(f => f.Field).Order());
        Assert.Equal(("MC-OLD", "MC-NEW"), (Field(update, "number").Current, Field(update, "number").Updated));
        Assert.Equal(("Harbor Test Clinic", "Harbor Test Clinic", false), (Field(update, "issuer").Current, Field(update, "issuer").Updated, Field(update, "issuer").Changed));
        Assert.False(Field(update, "certificateType").Editable);
        Assert.True(Assert.Single(update.Requirements).Uploaded);
        var validation = (await DoAsync(c => c.ValidateAsync(update.Id, default), Applier)).Validation!;
        Assert.Empty(Failures(validation));
        Assert.NotNull(validation.Readiness);

        // The assignment starts after the new certificate ends: a warning only.
        Assert.Contains(validation.Checks, k => k is { MessageKey: "deployment.expires-before-joining", Level: "warn" });
        Assert.Equal("Medical Certificate MC-OLD Current", await CertificatesAsync("MEDICAL_CERTIFICATE"));

        // Two clicks at once with one key: one update.
        var key = Key();
        var input = new RecordChangeSubmitInput(update.Version, true);
        var answers = await Task.WhenAll(
            Task.Run(() => DoAsync(c => c.SubmitAsync(update.Id, input, key, default), Applier)), Task.Run(() => DoAsync(c => c.SubmitAsync(update.Id, input, key, default), Applier)));
        Assert.Equal([RecordDraftOutcome.Done, RecordDraftOutcome.Replayed], answers.Select(a => a.Outcome).Order());
        Assert.Equal(new RecordChangeSubmittedView(update.Id, "MRU-2031-000001", "applied"), answers[0].Submitted);
        Assert.Equal(answers[0].Submitted, answers[1].Submitted);
        Assert.Equal("Medical Certificate MC-NEW Current,Medical Certificate MC-OLD Replaced", await CertificatesAsync("MEDICAL_CERTIFICATE"));

        var applied = await GetAsync(update.Id);
        Assert.Equal(("applied", "MRU-2031-000001", "Ana Author", null, null), (applied.Status, applied.Number, applied.ClosedByName, applied.VerifiedByName, applied.Approval));
        Assert.StartsWith("CMR-2031-", applied.RecordNumber);
        Assert.Equal(["document", "expiresOn", "issuedOn", "number"], applied.Fields.Where(f => f.Changed).Select(f => f.Field).Order());
        Assert.Equal(ReadinessReasons.Ready, applied.ReadinessReason);
        Assert.Null(applied.Validation);
        Assert.False(applied.CanEdit);

        // It never waited, so it never counted. And it can't be changed or sent again.
        Assert.Equal(0, (await CountsAsync()).PendingUpdates);
        Assert.Equal(RecordChangeCodes.Submitted, (await DoAsync(c => c.SubmitAsync(update.Id, input, Key(), default), Applier)).Code);
        Assert.Equal(RecordChangeCodes.Submitted, (await DoAsync(c => c.DiscardAsync(update.Id, default), Applier)).Code);

        // The history has every step and no value.
        var history = await HistoryAsync();
        Assert.Contains("\"RecordUpdates\"", history, StringComparison.Ordinal);
        Assert.Contains("MRU-2031-000001", history, StringComparison.Ordinal);
        foreach (var secret in new[] { "MC-OLD", "MC-NEW", "Harbor Test Clinic", "Secret", "renewed.pdf" })
        {
            Assert.DoesNotContain(secret, history, StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task ACertificate_CanBeAdded_Corrected_AndTakenOutOfUse()
    {
        // Added: the type can change until it is submitted, and the file stays.
        var added = Done(await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput("add", null, null, "certificate-missing"), default), Applier));
        Assert.Equal(AttachmentErrorCodes.Invalid, (await DoAsync(c => c.AddDocumentAsync(added.Id, new RecordChangeDocumentInput(Pdf("early"), "early.pdf", null), default), Applier)).Code);
        added = await RequestStepAsync(added);
        var information = new RecordChangeValues { CertificateType = StandardCrewRecords.SpecialExamCode, Issuer = "Lab", Number = "V-1", IssuedOn = Today.AddDays(-2), Remarks = "Remark" };
        added = Done(await SaveAsync(added, RecordChangeSteps.Information, information, Applier));
        added = Done(await DoAsync(c => c.AddDocumentAsync(added.Id, new RecordChangeDocumentInput(Pdf("added"), "added.pdf", null), default), Applier));
        added = Done(await SaveAsync(added, RecordChangeSteps.Information, information with { CertificateType = StandardCrewRecords.VaccinationCode }, Applier));
        Assert.Equal((StandardCrewRecords.VaccinationCode, true), (Field(added, "certificateType").Updated, Assert.Single(added.Documents).OfCertificate));
        Assert.Equal("applied", (await SubmitAsync(added, Applier)).Status);
        var vaccination = await database.ScalarAsync<int>($"""SELECT "Id" FROM "CrewCertificates" WHERE "CrewMemberId" = {crewId} AND "Number" = 'V-1' AND "State" = 'Current'""");

        // Corrected with an earlier date, which a newer one couldn't have.
        var corrected = Done(await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput("correct", vaccination, null, "information-outdated"), default), Applier));
        Assert.Equal("Remark", Field(corrected, "remarks").Current);
        corrected = await RequestStepAsync(corrected);
        corrected = Done(await SaveAsync(corrected, RecordChangeSteps.Information, information with { CertificateType = "IGNORED", IssuedOn = Today.AddDays(-5), Number = "V-2" }, Applier));
        corrected = Done(await DoAsync(c => c.AddDocumentAsync(corrected.Id, new RecordChangeDocumentInput(Pdf("corrected"), "corrected.pdf", null), default), Applier));
        Assert.Equal("applied", (await SubmitAsync(corrected, Applier)).Status);
        Assert.Equal("Vaccination / Immunization V-1 Replaced,Vaccination / Immunization V-2 Current", await CertificatesAsync("VACCINATION"));

        // Taken out of use, with a reason from the list and no document.
        var current = await database.ScalarAsync<int>($"""SELECT "Id" FROM "CrewCertificates" WHERE "CrewMemberId" = {crewId} AND "Number" = 'V-2'""");
        var ended = Done(await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput("end-use", current, null, "other"), default), Applier));
        Assert.Contains("change.reason-missing", Failures(ended.Validation!));
        ended = await RequestStepAsync(ended);
        Assert.Equal([RecordChangeFields.WithdrawReason], (await SaveAsync(ended, RecordChangeSteps.Information, new RecordChangeValues(), Applier)).Errors!.Keys);
        Assert.Equal([RecordChangeFields.WithdrawReason], (await SaveAsync(ended, RecordChangeSteps.Information, new RecordChangeValues { WithdrawReason = "later-unfit" }, Applier)).Errors!.Keys);
        ended = Done(await SaveAsync(ended, RecordChangeSteps.Information, new RecordChangeValues { WithdrawReason = "revoked-by-issuer", Remarks = "Remark" }, Applier));
        Assert.Equal(["withdrawReason"], ended.Fields.Where(f => f.Changed).Select(f => f.Field));
        Assert.Empty(ended.Requirements);
        Assert.Equal("applied", (await SubmitAsync(ended, Applier)).Status);
        Assert.Equal("Vaccination / Immunization V-1 Replaced,Vaccination / Immunization V-2 Withdrawn", await CertificatesAsync("VACCINATION"));
        Assert.Equal(["MRU-2031-000001", "MRU-2031-000002", "MRU-2031-000003"], (await OptionsAsync()).Recent.Select(r => r.Number).Order());
    }

    // ---- After an approval ----

    [DatabaseFact]
    public async Task WithoutTheRightToApply_ItWaitsForAnotherOfficer_AndTheirApprovalAppliesIt()
    {
        var update = await RenewalAsync(Done(await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput("update", certificateId, null, "certificate-expiring"), default))));
        Assert.True(update.NeedsApproval);
        Assert.Equal("pending-approval", (await SubmitAsync(update)).Status);

        // Nothing is applied. It counts once as a pending update, also beside an open request of the same crew member.
        Assert.Equal("Medical Certificate MC-OLD Current", await CertificatesAsync("MEDICAL_CERTIFICATE"));
        Assert.Equal(1, (await CountsAsync()).PendingUpdates);
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            INSERT INTO "RecordUpdateRequests" ("ClientId", "CrewMemberId", "ReasonCode", "AssigneeUserId", "RequestedBy", "RequestedAt", "Status", "IdempotencyKey", "CreatedAt")
            VALUES ({clientId}, {crewId}, 'other', {authorId}, {authorId}, now(), 'Open', gen_random_uuid(), now())
            """));
        Assert.Equal(1, (await CountsAsync()).PendingUpdates);
        var row = Assert.Single(await ListAsync("pending-updates"));
        Assert.Equal((crewId, true, true), (row.CrewId, row.UpdateRequested, row.UpdatePending));

        // One pending update per record, whoever asks.
        Assert.Equal(RecordChangeCodes.UpdatePending,
            (await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput("correct", certificateId, null, "other"), default), Applier, approverId)).Code);
        Assert.True((await OptionsAsync()).Records.Single(r => r.Id == certificateId && r.Kind == "certificate").Pending);

        // Its author can't decide it; an editor who isn't an approver can only read it; nobody else sees it.
        var pending = await GetAsync(update.Id);
        Assert.Equal((false, true), (pending.Approval!.CanDecide, pending.CanWithdraw));
        var decision = new RecordChangeDecisionInput(pending.Version, null, null);
        var own = await DoAsync(c => c.ApproveAsync(update.Id, decision, Key(), default));
        Assert.Equal((RecordDraftOutcome.Refused, RecordChangeCodes.OwnRequest), (own.Outcome, own.Code));
        var clerk = await DoAsync(c => c.ApproveAsync(update.Id, decision, Key(), default), Officer, clerkId);
        Assert.Equal((RecordDraftOutcome.Refused, RecordChangeCodes.NotApprover), (clerk.Outcome, clerk.Code));
        Assert.Equal(RecordDraftOutcome.NotAuthor, (await DoAsync(c => c.ApproveAsync(update.Id, decision, Key(), default), Approver, clerkId)).Outcome);
        Assert.Equal(RecordDraftOutcome.NotAuthor, (await DoAsync(c => c.GetAsync(update.Id, default), Approver, clerkId)).Outcome);
        Assert.Equal(RecordDraftOutcome.NotAuthor, (await DoAsync(c => c.WithdrawAsync(update.Id, new RecordChangeVersionInput(pending.Version), default), Officer, approverId)).Outcome);

        // Its approver is told, not its author, nor the clerk, whose role doesn't approve.
        var notice = Assert.Single(await InboxAsync(approverId));
        Assert.Equal(("RecordChangeSubmitted", true, "MRU-2031-000001", RecordChangeStatus.PendingApproval),
            (notice.Kind.ToString(), notice.AwaitsYou, notice.RecordChange!.Number, notice.RecordChange.Status));
        Assert.Empty(await InboxAsync(authorId));
        Assert.Empty(await InboxAsync(clerkId));

        // It is on the approver's list, with a due time in office hours and no values.
        var list = (await ApprovalsAsync(decided: false))!;
        var item = Assert.Single(list.Items);
        Assert.Equal((1, "MRU-2031-000001", "Medical Certificate", "Ana Author", "urgent", false), (list.Pending, item.Number, item.Subject, item.SubmittedByName, item.Priority, item.Overdue));
        Assert.Equal(new DateTimeOffset(2031, 6, 17, 16, 0, 0, TimeSpan.FromHours(8)), item.DueAt);
        Assert.NotEmpty(list.RejectionReasons);
        Assert.Equal(0, (await ApprovalsAsync(decided: false, authorId))!.Pending);
        Assert.Equal(0, (await ApprovalsAsync(decided: false, clerkId))!.Pending);

        // The approver reads the values and opens the documents.
        var seen = Done(await DoAsync(c => c.GetAsync(update.Id, default), Approver, approverId));
        Assert.True(seen.Approval!.CanDecide);
        Assert.Equal("MC-NEW", Field(seen, "number").Updated);
        Assert.Equal("renewed.pdf", (await DoAsync(c => c.DocumentAsync(update.Id, seen.Documents[0].Id, default), Approver, approverId)).File!.FileName);
        Assert.Equal(RecordDraftOutcome.NotAuthor, (await DoAsync(c => c.DocumentAsync(update.Id, seen.Documents[0].Id, default), Approver, clerkId)).Outcome);

        var key = Key();
        var first = await DoAsync(c => c.ApproveAsync(update.Id, decision with { Note = "Checked" }, key, default), Approver, approverId);
        var again = await DoAsync(c => c.ApproveAsync(update.Id, decision, key, default), Approver, approverId);
        Assert.Equal((RecordDraftOutcome.Done, RecordDraftOutcome.Replayed), (first.Outcome, again.Outcome));
        Assert.Equal(("applied", "Omar Officer", "approved", "Omar Officer"), (first.View!.Status, first.View.VerifiedByName, first.View.Approval!.Decision, first.View.ClosedByName));
        Assert.Equal("Medical Certificate MC-NEW Current,Medical Certificate MC-OLD Replaced", await CertificatesAsync("MEDICAL_CERTIFICATE"));
        Assert.Equal(RecordChangeCodes.Closed, (await DoAsync(c => c.ApproveAsync(update.Id, decision, Key(), default), Approver, approverId)).Code);
        Assert.Equal(RecordChangeCodes.Closed, (await DoAsync(c => c.WithdrawAsync(update.Id, new RecordChangeVersionInput(first.View.Version), default))).Code);

        // Its author is told once, and nothing waits for the approver any more.
        var decided = Assert.Single(await InboxAsync(authorId));
        Assert.Equal(("RecordChangeDecided", false, RecordChangeStatus.Applied), (decided.Kind.ToString(), decided.AwaitsYou, decided.RecordChange!.Status));
        Assert.False(Assert.Single(await InboxAsync(approverId)).AwaitsYou);

        // The record is its author's, and the open request stays: the update didn't say that it answers it.
        Assert.Equal($"{authorId} Active", await database.ScalarAsync<string>($"""SELECT "ConfirmedBy" || ' ' || "Status" FROM "MedicalRecordEntries" WHERE "RecordUpdateId" = {update.Id}"""));
        Assert.Equal((false, true), ((await ListAsync("pending-updates")).Single().UpdatePending, (await ListAsync("pending-updates")).Single().UpdateRequested));
        Assert.Equal(0, (await ApprovalsAsync(decided: false))!.Pending);
        Assert.Equal(("applied", Now), ((await ApprovalsAsync(decided: true))!.Items.Single().Status, (await ApprovalsAsync(decided: true))!.Items.Single().DecidedAt));
    }

    [DatabaseFact]
    public async Task AChangedOutcome_AlwaysNeedsAnApproval_ARejectionChangesNothing_AndItCanStartAgain()
    {
        var update = Done(await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput("correct", null, examId, "information-outdated"), default), Applier));
        Assert.Equal(("examination", "CMR-2030-000900", false), (update.Subject.Kind, update.Subject.RecordNumber, update.NeedsApproval));
        Assert.Empty(update.Requirements);
        update = await RequestStepAsync(update);
        var values = new RecordChangeValues
        {
            ExamDate = Today.AddDays(-340), ExternalProvider = "Harbor Test Clinic", FitnessOutcome = "FitWithRestrictions", Remarks = "Secret exam note",
        };
        Assert.Equal([RecordChangeFields.RestrictionSummary], (await SaveAsync(update, RecordChangeSteps.Information, values, Applier)).Errors!.Keys);
        update = Done(await SaveAsync(update, RecordChangeSteps.Information, values with { RestrictionSummary = "Secret restriction" }, Applier));
        Assert.True(update.NeedsApproval);
        Assert.Equal(["fitnessOutcome", "restrictionSummary"], update.Fields.Where(f => f.Changed).Select(f => f.Field).Order());
        Assert.Equal(["documents.fitness-document"], Failures(update.Validation!));
        var blocked = await DoAsync(c => c.SubmitAsync(update.Id, new RecordChangeSubmitInput(update.Version, true), Key(), default), Applier);
        Assert.Equal((RecordChangeCodes.ValidationFailed, true), (blocked.Code, blocked.Validation is not null));
        update = Done(await DoAsync(c => c.AddDocumentAsync(update.Id, new RecordChangeDocumentInput(Pdf("report"), "report.pdf", reportTypeId.ToString()), default), Applier));
        Assert.Equal("pending-approval", (await SubmitAsync(update, Applier)).Status);

        // Rejected with a reason of the list; "other" needs a note.
        var version = (await GetAsync(update.Id)).Version;
        Assert.Equal([RecordChangeFields.ReasonCode], (await DoAsync(c => c.RejectAsync(update.Id, new RecordChangeDecisionInput(version, "bad-mood", null), Key(), default), Approver, approverId)).Errors!.Keys);
        Assert.Equal([RecordChangeFields.Note], (await DoAsync(c => c.RejectAsync(update.Id, new RecordChangeDecisionInput(version, "other", null), Key(), default), Approver, approverId)).Errors!.Keys);
        Assert.Equal(RecordChangeCodes.StaleVersion,
            (await DoAsync(c => c.RejectAsync(update.Id, new RecordChangeDecisionInput(version + 1, "information-missing", null), Key(), default), Approver, approverId)).Code);
        var rejected = Done(await DoAsync(c => c.RejectAsync(update.Id, new RecordChangeDecisionInput(version, "information-missing", "Page 2?"), Key(), default), Approver, approverId));
        Assert.Equal(("rejected", "Information missing", "Page 2?", null), (rejected.Status, rejected.Approval!.ReasonName, rejected.Approval.Note, rejected.VerifiedByName));
        Assert.Equal("Active FitToWork", await ExamAsync(examId));
        Assert.Equal(0, (await CountsAsync()).PendingUpdates);

        // Still readable with its file, and the start of the next one: the values, not the file.
        Assert.Equal("report.pdf", Assert.Single((await GetAsync(update.Id)).Documents).FileName);
        Assert.Equal([RecordChangeFields.FromUpdateId],
            (await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput(null, null, null, null, update.Id), default), Applier, approverId)).Errors!.Keys);
        var next = Done(await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput(null, null, null, null, update.Id), default), Applier));
        Assert.NotEqual(update.Id, next.Id);
        Assert.Equal(("Secret restriction", "urgent", Today.AddDays(7), 0), (Field(next, "restrictionSummary").Updated, next.Priority, next.NeededBy, next.Documents.Count));
        next = Done(await DoAsync(c => c.AddDocumentAsync(next.Id, new RecordChangeDocumentInput(Pdf("report"), "report.pdf", reportTypeId.ToString()), default), Applier));
        Assert.Equal("pending-approval", (await SubmitAsync(next, Applier)).Status);
        var approved = Done(await DoAsync(c => c.ApproveAsync(next.Id, new RecordChangeDecisionInput(GetAsync(next.Id).Result.Version, null, null), Key(), default), Approver, approverId));

        // The corrected version is the record; the earlier one is kept.
        Assert.Equal(("fit-with-restrictions", ReadinessReasons.Restrictions), (approved.CrewStatus!.MedicalStatus, approved.ReadinessReason));
        Assert.Equal("Superseded FitToWork", await ExamAsync(examId));
        Assert.Equal("Active FitWithRestrictions", await database.ScalarAsync<string>(
            $"""SELECT "Status" || ' ' || "Outcome" FROM "MedicalRecordEntries" WHERE "SupersedesEntryId" = {examId} AND "Status" <> 'Draft'"""));
        var history = await HistoryAsync();
        Assert.DoesNotContain("Secret", history, StringComparison.Ordinal);
        Assert.DoesNotContain("Page 2?", history, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task ARecordWithoutCoverage_LikeAFinalizedRequests_CanBeCorrected()
    {
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRecordEntries" SET "Coverage" = ARRAY[]::text[] WHERE "Id" = {examId}"""));

        var update = Done(await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput("correct", null, examId, "information-outdated"), default), Applier));
        update = await RequestStepAsync(update);
        var values = new RecordChangeValues
        {
            ExamDate = Today.AddDays(-340), ExternalProvider = "Harbor Test Clinic", FitnessOutcome = "FitToWork", PhysicianName = "Dr. New",
        };
        update = Done(await SaveAsync(update, RecordChangeSteps.Information, values, Applier));

        Assert.Empty(Failures(update.Validation!));
        Assert.Equal("applied", (await SubmitAsync(update, Applier)).Status);
        Assert.Equal("Superseded FitToWork", await ExamAsync(examId));
    }

    [DatabaseFact]
    public async Task WhenTheRecordChangedMeanwhile_ItCanOnlyBeRejected_OrWithdrawn()
    {
        var update = await RenewalAsync(Done(await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput("update", certificateId, null, "certificate-expiring"), default))));
        await SubmitAsync(update);
        var draft = await RenewalAsync(Done(await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput("add", null, null, "other"), default))), add: true);

        // Somebody files a newer certificate another way, which takes the old one's place.
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            UPDATE "CrewCertificates" SET "State" = 'Withdrawn', "WithdrawnAt" = now(), "WithdrawnBy" = {approverId}, "WithdrawnReason" = 'entered-in-error' WHERE "Id" = {certificateId}
            """));
        var pending = Done(await DoAsync(c => c.GetAsync(update.Id, default), Approver, approverId));
        Assert.Equal((true, null), (pending.Stale, pending.Validation));
        Assert.Equal(RecordChangeCodes.StaleRecord,
            (await DoAsync(c => c.ApproveAsync(update.Id, new RecordChangeDecisionInput(pending.Version, null, null), Key(), default), Approver, approverId)).Code);

        var withdrawn = Done(await DoAsync(c => c.WithdrawAsync(update.Id, new RecordChangeVersionInput(pending.Version), default)));
        Assert.Equal(("withdrawn", "Ana Author", false), (withdrawn.Status, withdrawn.ClosedByName, withdrawn.Approval!.CanDecide));
        Assert.Equal(0, (await CountsAsync()).PendingUpdates);

        // The other draft isn't about that certificate. Discarded, nothing of it is left, and the stale one can't start again.
        Assert.False((await GetAsync(draft.Id)).Stale);
        var stored = Stored();
        Assert.Equal(RecordDraftOutcome.Done, (await DoAsync(c => c.DiscardAsync(draft.Id, default))).Outcome);
        Assert.Equal(stored - 1, Stored());
        Assert.Equal(RecordDraftOutcome.NotFound, (await DoAsync(c => c.GetAsync(draft.Id, default))).Outcome);
        Assert.Equal(RecordChangeCodes.StaleRecord, (await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput(null, null, null, null, update.Id), default))).Code);
    }

    [DatabaseFact]
    public async Task Applying_CanCloseTheOpenUpdateRequest()
    {
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            INSERT INTO "RecordUpdateRequests" ("ClientId", "CrewMemberId", "ReasonCode", "AssigneeUserId", "RequestedBy", "RequestedAt", "Status", "IdempotencyKey", "CreatedAt")
            VALUES ({clientId}, {crewId}, 'certificate-expiring', {authorId}, {approverId}, now(), 'Open', gen_random_uuid(), now())
            """));
        Assert.Equal("certificate-expiring", (await OptionsAsync()).OpenRequest!.ReasonCode);
        var update = await RenewalAsync(Done(await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput("update", certificateId, null, "certificate-expiring"), default), Applier)), closes: true);
        Assert.True(update.ClosesRequest);

        Assert.Equal("applied", (await SubmitAsync(update, Applier)).Status);

        Assert.Equal("Fulfilled True", await database.ScalarAsync<string>($"""
            SELECT r."Status" || ' ' || initcap((e."RecordUpdateId" = {update.Id})::text)
            FROM "RecordUpdateRequests" r JOIN "MedicalRecordEntries" e ON e."Id" = r."FulfilledByEntryId" WHERE r."CrewMemberId" = {crewId}
            """));
    }

    // ---- What is refused ----

    [DatabaseFact]
    public async Task StartingAndSaving_AreChecked()
    {
        async Task<string> Start(string? type, int? certificate, int? entry, string? reason) =>
            string.Join(',', (await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput(type, certificate, entry, reason), default))).Errors!.Keys.Order());
        Assert.Equal("reasonCode,type", await Start(null, null, null, null));
        Assert.Equal("certificateId", await Start("update", null, null, "other"));
        Assert.Equal("certificateId", await Start("correct", certificateId, examId, "other"));
        Assert.Equal("type", await Start("update", null, examId, "other"));
        Assert.Equal("type", await Start("end-use", null, examId, "other"));
        Assert.Equal("certificateId", await Start("add", certificateId, null, "other"));
        Assert.Equal("certificateId", await Start("update", 999_999, null, "other"));
        Assert.Equal("entryId", await Start("correct", null, 999_999, "other"));
        Assert.Equal("reasonCode", await Start("update", certificateId, null, "no-reason"));

        var update = Done(await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput("update", certificateId, null, "other"), default)));
        Assert.Equal(["neededBy", "priority", "reasonCode"], (await SaveAsync(update, RecordChangeSteps.Request, new RecordChangeValues())).Errors!.Keys.Order());
        Assert.Equal(["deploymentId", "neededBy"], (await SaveAsync(update, RecordChangeSteps.Request,
            new RecordChangeValues { ReasonCode = "other", Priority = "normal", NeededBy = Today.AddDays(-1), DeploymentId = 999_999 })).Errors!.Keys.Order());
        Assert.Equal(["step"], (await SaveAsync(update, "details", new RecordChangeValues())).Errors!.Keys);
        Assert.Equal(["expiresOn", "issuer"], (await SaveAsync(update, RecordChangeSteps.Information,
            new RecordChangeValues { IssuedOn = Today, ExpiresOn = Today.AddDays(-1) })).Errors!.Keys.Order());

        // The same issue date isn't newer, and it overlaps nothing: the certificate it replaces doesn't count.
        var same = Done(await SaveAsync(update, RecordChangeSteps.Information,
            new RecordChangeValues { Issuer = "Other clinic", IssuedOn = Today.AddDays(-340), ExpiresOn = Today.AddDays(20), Number = "MC-OLD" }));
        Assert.Contains("change.not-newer", Failures(same.Validation!));
        Assert.DoesNotContain(same.Validation!.Checks, c => c is { Rule: "duplicate", Level: "fail" });

        // Save as Draft keeps what there is; an old version is refused.
        Assert.Equal("other", Done(await SaveAsync(same, RecordChangeSteps.Request, new RecordChangeValues { ReasonCode = "other" }, complete: false)).ReasonCode);
        Assert.Equal(RecordChangeCodes.StaleVersion, (await SaveAsync(update, RecordChangeSteps.Request, new RecordChangeValues { ReasonCode = "other" }, complete: false)).Code);
        Assert.Equal(["confirmed", "idempotencyKey", "version"], (await DoAsync(c => c.SubmitAsync(update.Id, new RecordChangeSubmitInput(null, null), "x", default))).Errors!.Keys.Order());
    }

    [DatabaseFact]
    public async Task ItNeedsItsPermissions_AndStaysWithTheCompanyAndItsAuthor()
    {
        var update = Done(await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput("update", certificateId, null, "other"), default)));
        foreach (var missing in new[] { Permissions.CrewRecordsView, Permissions.CrewRecordsViewClinical, Permissions.CrewRecordsRequestUpdate })
        {
            string[] rest = [.. Officer.Except([missing])];
            Assert.Equal(missing, (await DoAsync(c => c.OptionsAsync(crewId, default), rest)).MissingPermission);
            Assert.Equal(missing, (await DoAsync(c => c.StartAsync(crewId, new RecordChangeStartInput("add", null, null, "other"), default), rest)).MissingPermission);
            Assert.Equal(missing, (await DoAsync(c => c.SubmitAsync(update.Id, new RecordChangeSubmitInput(1, true), Key(), default), rest)).MissingPermission);
        }

        // Somebody else's draft, even for an administrator or an approver.
        Assert.Equal(RecordDraftOutcome.NotAuthor, (await DoAsync(c => c.GetAsync(update.Id, default), Applier, approverId)).Outcome);
        Assert.Equal(RecordDraftOutcome.NotAuthor, (await DoAsync(c => c.DiscardAsync(update.Id, default), Applier, approverId)).Outcome);

        // Another company: nothing of it exists.
        await using (var scope = TestDatabase.Request(services, database.NewClientId, approverId))
        {
            var changes = Changes(scope, Applier);
            Assert.Equal(RecordDraftOutcome.NotFound, (await changes.OptionsAsync(crewId, default)).Outcome);
            Assert.Equal(RecordDraftOutcome.NotFound, (await changes.StartAsync(crewId, new RecordChangeStartInput("add", null, null, "other"), default)).Outcome);
            Assert.Equal(RecordDraftOutcome.NotFound, (await changes.GetAsync(update.Id, default)).Outcome);
            Assert.Equal(RecordDraftOutcome.NotFound, (await changes.ApproveAsync(update.Id, new RecordChangeDecisionInput(update.Version, null, null), Key(), default)).Outcome);
            Assert.Equal(RecordDraftOutcome.NotFound, (await changes.SetNextReviewAsync(crewId, new NextReviewInput(Today, null), default)).Outcome);
        }

        // Another crew member's certificate isn't this one's.
        Assert.Equal(["certificateId"], (await DoAsync(c => c.StartAsync(otherCrewId, new RecordChangeStartInput("update", certificateId, null, "other"), default))).Errors!.Keys);

        // The wizard neither opens the update's draft entry nor is stopped by it.
        var entryId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRecordEntries" WHERE "RecordUpdateId" = {update.Id}""");
        await using (var scope = Request(authorId))
        {
            var provider = scope.ServiceProvider;
            var wizard = Wizard(provider, Officer);
            Assert.Equal(RecordDraftOutcome.NotFound, (await wizard.GetAsync(entryId, default)).Outcome);
            var upload = await wizard.StartAsync(new RecordDraftStartInput("certificates", crewId, null), default);
            Assert.NotEqual(entryId, upload.Draft!.Id);
        }
    }

    // ---- The next review ----

    [DatabaseFact]
    public async Task TheNextReview_MarksTheCrewMember_FromItsDay_AndChangesNothingElse()
    {
        Assert.Equal(Permissions.CrewRecordsEdit, (await DoAsync(c => c.SetNextReviewAsync(crewId, new NextReviewInput(Today, null), default), Approver)).MissingPermission);
        Assert.Equal([RecordChangeFields.Date], (await DoAsync(c => c.SetNextReviewAsync(crewId, new NextReviewInput(Today.AddDays(-1), null), default))).Errors!.Keys);

        var later = (await DoAsync(c => c.SetNextReviewAsync(crewId, new NextReviewInput(Today.AddDays(30), null), default))).Review!;
        Assert.Equal((Today.AddDays(30), false), (later.Date, later.Due));
        Assert.Empty(await ListAsync("review-due"));
        Assert.Equal(RecordChangeCodes.StaleVersion, (await DoAsync(c => c.SetNextReviewAsync(crewId, new NextReviewInput(Today, null), default))).Code);

        var before = Assert.Single(await ListAsync(null, crewId));
        var due = (await DoAsync(c => c.SetNextReviewAsync(crewId, new NextReviewInput(Today, later.Version), default))).Review!;
        var row = Assert.Single(await ListAsync("review-due"));
        Assert.Equal(before with { ReviewDue = true }, row);
        Assert.True(due.Due);

        var cleared = (await DoAsync(c => c.SetNextReviewAsync(crewId, new NextReviewInput(null, due.Version), default))).Review!;
        Assert.Equal((null, false), (cleared.Date, cleared.Due));
        Assert.Empty(await ListAsync("review-due"));
        Assert.Contains("\"CrewMedicalReviews\"", await HistoryAsync(), StringComparison.Ordinal);
    }

    // ---- Setup ----

    private AsyncServiceScope Request(int? userId = null) => TestDatabase.Request(services, clientId, userId);

    private async Task<int> UserAsync(string name, string role)
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser(code, $"change.{Guid.NewGuid():N}@demo.example", name, Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role), CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private static RecordDraftService Wizard(IServiceProvider provider, string[] permissions) => new(
        provider.GetRequiredService<IRecordDraftStore>(), provider.GetRequiredService<IFileStorage>(), provider.GetRequiredService<IAttachmentScanner>(),
        provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentUser>(), new Granted(permissions), new FixedClock());

    private static RecordChangeService Changes(AsyncServiceScope scope, string[] permissions)
    {
        var provider = scope.ServiceProvider;
        return new RecordChangeService(
            provider.GetRequiredService<IRecordChangeStore>(), Wizard(provider, permissions), provider.GetRequiredService<ICrewRecordStore>(),
            provider.GetRequiredService<IFileStorage>(), provider.GetRequiredService<IAttachmentScanner>(), provider.GetRequiredService<IWorkingCalendars>(),
            provider.GetRequiredService<ICurrentUser>(), new Granted(permissions), new FixedClock());
    }

    /// <summary>One command, in a request of its own.</summary>
    private async Task<RecordChangeResult> DoAsync(Func<IRecordChanges, Task<RecordChangeResult>> act, string[]? permissions = null, int? userId = null)
    {
        await using var scope = Request(userId ?? authorId);
        return await act(Changes(scope, permissions ?? Officer));
    }

    private static RecordChangeView Done(RecordChangeResult result)
    {
        Assert.True(result.Outcome == RecordDraftOutcome.Done,
            $"{result.Outcome} {result.Code} {result.MissingPermission} {string.Join("; ", (result.Errors ?? new Dictionary<string, string[]>()).Select(e => $"{e.Key}: {string.Join(' ', e.Value)}"))}");
        return result.View!;
    }

    private async Task<IReadOnlyList<InboxItemView>> InboxAsync(int userId)
    {
        await using var scope = Request(userId);
        var provider = scope.ServiceProvider;
        var inbox = new NotificationInboxService(
            provider.GetRequiredService<INotificationInboxStore>(), provider.GetRequiredService<ICurrentClient>(), provider.GetRequiredService<ICurrentUser>(),
            new Granted(Permissions.CrewRecordsView), new FixedClock());
        return (await inbox.ReadAsync(null, default))!.Items;
    }

    private async Task<RecordChangeView> GetAsync(int id) => Done(await DoAsync(c => c.GetAsync(id, default)));

    private Task<RecordChangeResult> SaveAsync(RecordChangeView update, string step, RecordChangeValues values, string[]? permissions = null, bool complete = true) =>
        DoAsync(c => c.SaveStepAsync(update.Id, new RecordChangeStepInput(step, update.Version, values, complete), default), permissions);

    private async Task<RecordChangeView> RequestStepAsync(RecordChangeView update, bool closes = false) => Done(await SaveAsync(update, RecordChangeSteps.Request,
        new RecordChangeValues { ReasonCode = update.ReasonCode, NeededBy = Today.AddDays(7), Priority = "urgent", DeploymentId = deploymentId, ClosesRequest = closes }));

    /// <summary>Every step of a newer Medical Certificate, ready to submit.</summary>
    private async Task<RecordChangeView> RenewalAsync(RecordChangeView update, bool closes = false, bool add = false)
    {
        update = await RequestStepAsync(update, closes);
        update = Done(await SaveAsync(update, RecordChangeSteps.Information, new RecordChangeValues
        {
            CertificateType = add ? StandardCrewRecords.VaccinationCode : null, Issuer = "Harbor Test Clinic", Number = "MC-NEW", IssuedOn = Today.AddDays(-1), ExpiresOn = Today.AddDays(300),
        }));
        return Done(await DoAsync(c => c.AddDocumentAsync(update.Id, new RecordChangeDocumentInput(Pdf($"renewed {update.Id}"), "renewed.pdf", null), default)));
    }

    private async Task<RecordChangeSubmittedView> SubmitAsync(RecordChangeView update, string[]? permissions = null)
    {
        var result = await DoAsync(c => c.SubmitAsync(update.Id, new RecordChangeSubmitInput(update.Version, true), Key(), default), permissions);
        Assert.True(result.Submitted is not null, $"{result.Outcome} {result.Code} {(result.Validation is { } v ? string.Join(',', Failures(v)) : "")}");
        return result.Submitted!;
    }

    private async Task<RecordChangeOptionsView> OptionsAsync() => (await DoAsync(c => c.OptionsAsync(crewId, default))).Options!;

    private async Task<RecordChangeApprovalsView?> ApprovalsAsync(bool decided, int? userId = null)
    {
        await using var scope = Request(userId ?? approverId);
        return await Changes(scope, Approver).ApprovalsAsync(decided, default);
    }

    private async Task<CrewRecordCounts> CountsAsync()
    {
        await using var scope = Request(authorId);
        return await scope.ServiceProvider.GetRequiredService<ICrewRecordStore>().CountsAsync(Today, default);
    }

    private async Task<IReadOnlyList<CrewRecordRowView>> ListAsync(string? preset, int? crew = null)
    {
        await using var scope = Request(authorId);
        var query = CrewRecordListQuery.Create(new CrewRecordListInput { Preset = preset }, Today, new FieldErrors())!;
        var page = await scope.ServiceProvider.GetRequiredService<ICrewRecordStore>().ListAsync(query, Today, default);
        return [.. page.Rows.Where(r => crew is null || r.CrewId == crew).Select(r => CrewRecordRowView.Of(r, Today))];
    }

    private static RecordChangeFieldView Field(RecordChangeView update, string field) => update.Fields.Single(f => f.Field == field);

    private static IEnumerable<string> Failures(RecordValidationView validation) => validation.Checks.Where(c => c.Level == "fail").Select(c => c.MessageKey).Order();

    private static MemoryStream Pdf(string marker) =>
        new(Encoding.ASCII.GetBytes($"%PDF-1.7\n1 0 obj << /Type /Catalog /Marker ({marker}) >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n"));

    private static string Key() => Guid.NewGuid().ToString();

    private int Stored() => ((ImmunoCare.Infrastructure.Storage.InMemoryFileStorage)services.GetRequiredService<IFileStorage>()).Keys.Count;

    private Task<string> CertificatesAsync(string type) => database.ScalarAsync<string>($"""
        SELECT string_agg(t."Name" || ' ' || c."Number" || ' ' || c."State", ',' ORDER BY c."Number")
        FROM "CrewCertificates" c JOIN "CrewCertificateTypes" t ON t."Id" = c."CertificateTypeId"
        WHERE c."CrewMemberId" = {crewId} AND t."Code" = '{type}' AND c."State" <> 'Draft'
        """);

    private Task<string> ExamAsync(int id) => database.ScalarAsync<string>($"""SELECT "Status" || ' ' || "Outcome" FROM "MedicalRecordEntries" WHERE "Id" = {id}""");

    private Task<string> HistoryAsync() => database.ScalarAsync<string>($"""
        SELECT string_agg(to_jsonb(a)::text, ' ') FROM "AuditLogs" a WHERE a."ClientId" = {clientId} AND a."UserId" IN ({authorId}, {approverId})
            AND a."EntityType" NOT IN ('CrewMember', 'Vessel', 'CrewDeployment')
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
