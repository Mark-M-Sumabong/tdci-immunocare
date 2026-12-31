using System.Security.Cryptography;
using System.Text;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Deployment clearances (crew-medical-records.md, module D1) on a real PostgreSQL as the API's runtime account: who can
/// prepare, approve, issue and revoke one, what stops it, and what a check of its number and code answers.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class DeploymentClearanceTests(TestDatabase database) : IAsyncLifetime
{
    private const string Title = "Company Medical Officer";
    private static readonly DateOnly Today = new(2031, 6, 16);
    private static readonly DateTimeOffset Now = new DateTimeOffset(2031, 6, 16, 9, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime();
    private static readonly string[] Reader = [Permissions.CrewRecordsView];
    private static readonly string[] Author = [.. Reader, Permissions.CrewRecordsViewClinical, Permissions.CrewRecordsCreateClearance];
    private static readonly string[] Officer = [.. Reader, Permissions.CrewRecordsViewClinical, Permissions.CrewRecordsApproveClearance];
    private static readonly string[] Revoker = [.. Reader, Permissions.CrewRecordsRevokeClearance];
    private static readonly string[] Planner = [Permissions.CrewRecordsVerifyClearance];

    private readonly string code = $"DC{RandomNumberGenerator.GetHexString(8)}";
    private ServiceProvider services = null!;
    private DateTimeOffset now = Now;
    private int clientId;
    private int authorId;
    private int officerId;
    private int doctorId;
    private int plannerId;
    private int crewId;
    private int deploymentId;
    private int examId;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        await SqlAsync($"""INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES ('{code}', 'Clearance Test Lines', 'Asia/Manila', TRUE, now())""");
        clientId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "Clients" WHERE "Code" = '{code}'""");
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISystemRoleSync>().SyncAllClientsAsync(CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<IStandardLookupSync>().SyncAllClientsAsync(CancellationToken.None);
        }

        await MaintainAsync();
        authorId = await UserAsync("Ana Author", SystemRoles.MedicalOfficer);
        officerId = await UserAsync("Omar Officer", SystemRoles.MedicalOfficer);
        doctorId = await UserAsync("Dina Doctor", SystemRoles.MedicalOfficer);
        plannerId = await UserAsync("Pia Planner", SystemRoles.CrewingOfficer);
        await UserAsync("Hanna Hr", SystemRoles.HrManager);
        await SetTitleAsync(officerId, $" {Title} ");
        await SetTitleAsync(authorId, "Staff Physician");

        await using (var scope = Request(authorId))
        {
            var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            var crew = ClientSeparationTests.NewCrewMember($"{code}-1", clientId);
            var vessel = new Vessel { ClientId = clientId, Name = "MV Clearance", FlagState = "PH" };
            db.CrewMembers.Add(crew);
            db.Vessels.Add(vessel);
            await db.SaveChangesAsync();
            crewId = crew.Id;
            var deployment = new CrewDeployment
            {
                ClientId = clientId, CrewMemberId = crewId, VesselId = vessel.Id, Position = "Chief Cook", JoiningDate = Today.AddDays(10), Status = DeploymentStatus.Planned,
            };
            db.CrewDeployments.Add(deployment);

            var types = await db.CrewCertificateTypes.ToDictionaryAsync(t => t.Code, t => t.Id);
            var exam = new MedicalRecordEntry
            {
                ClientId = clientId, CrewMemberId = crewId, Kind = RecordEntryKind.MedicalRecord, Source = RecordEntrySource.Manual, Purpose = RecordPurpose.Peme,
                Coverage = [RecordCoverage.MedicalHistoryExam], ExamDate = Today.AddDays(-30), ExternalProvider = "Secret Clinic", Outcome = FitnessOutcome.FitToWork,
            };
            db.MedicalRecordEntries.Add(exam);
            CrewCertificate Held(string type, int days) => new()
            {
                ClientId = clientId, CrewMemberId = crewId, Entry = exam, CertificateTypeId = types[type], Issuer = "Secret Issuer", Number = "SECRET-9",
                IssuedOn = Today.AddDays(-30), ExpiresOn = Today.AddDays(days),
            };
            CrewCertificate[] certificates = [Held(StandardCrewRecords.MedicalCertificateCode, 300), Held(StandardCrewRecords.FitToWorkClearanceCode, 200)];
            db.CrewCertificates.AddRange(certificates);
            exam.Activate("CMR-2031-000900", authorId, Now.AddDays(-30), Guid.NewGuid());
            Array.ForEach(certificates, c => c.File());
            await db.SaveChangesAsync();
            (examId, deploymentId) = (exam.Id, deployment.Id);
        }

        await MaintainAsync();
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    // ---- Prepare ----

    [DatabaseFact]
    public async Task Readiness_ShowsTheChecks_WhoCanApprove_AndTheOpenClearance()
    {
        var ready = Done(await DoAsync(c => c.ReadinessAsync(crewId, default))).Readiness!;
        Assert.Equal((true, false, ReadinessReasons.Ready, Today.AddDays(200)),
            (ready.Readiness.Ready, ready.Readiness.WithRestrictions, ready.Readiness.Reason, ready.Readiness.CertificatesValidUntil!.Value));
        Assert.Equal(2, ready.Readiness.Checks.Count(c => c.Required));
        Assert.DoesNotContain("SECRET", string.Join(' ', ready.Readiness.Checks), StringComparison.OrdinalIgnoreCase);
        Assert.Equal((12, Today, null, null), (ready.MaxMonths, ready.Today, ready.Open, ready.Restrictions));
        Assert.Equal("MV Clearance", Assert.Single(ready.Deployments).Vessel);

        // Only officers who may approve and have a title, never the user themself.
        Assert.Equal([new ClearanceApproverView(officerId, "Omar Officer", Title)], ready.Approvers);

        var draft = await StartAsync();
        Assert.Equal(new OpenClearanceView(draft.Id, "draft", true, "Ana Author"), Done(await DoAsync(c => c.ReadinessAsync(crewId, default))).Readiness!.Open);
        Assert.False(Done(await DoAsync(c => c.ReadinessAsync(crewId, default), Author, doctorId)).Readiness!.Open!.Mine);
    }

    [DatabaseFact]
    public async Task ACrewMemberWhoIsntReady_CantBeCleared_AndADraftStopsAtSubmission()
    {
        var draft = await StartAsync();
        await SqlAsync($"""UPDATE "MedicalRecordEntries" SET "Outcome" = 'Unfit' WHERE "Id" = {examId}""");
        Assert.Equal(ClearanceCodes.NotReady, (await DoAsync(c => c.SubmitAsync(draft.Id, new(draft.Version), default))).Code);
        Done(await DoAsync(c => c.WithdrawAsync(draft.Id, new(draft.Version), default)));
        Assert.Equal(ClearanceCodes.NotReady, (await DoAsync(c => c.StartAsync(crewId, Form(), default))).Code);
        var checks = Done(await DoAsync(c => c.ReadinessAsync(crewId, default))).Readiness!.Readiness;
        Assert.False(checks.Ready);

        await SqlAsync($"""UPDATE "MedicalRecordEntries" SET "Outcome" = 'FitToWork' WHERE "Id" = {examId}""");
        await SqlAsync($"""UPDATE "CrewCertificates" SET "ExpiresOn" = '2031-06-15' WHERE "CrewMemberId" = {crewId} AND "ExpiresOn" = '2032-01-02'""");
        Assert.Equal(ClearanceCodes.NotReady, (await DoAsync(c => c.StartAsync(crewId, Form(), default))).Code);
    }

    [DatabaseFact]
    public async Task ADraft_IsItsAuthors_OnePerCrewMember_AndItsFormIsChecked()
    {
        // Two starts at once: one draft, both get it.
        var both = await Task.WhenAll(DoAsync(c => c.StartAsync(crewId, Form(), default)), DoAsync(c => c.StartAsync(crewId, Form(), default)));
        var draft = Done(both[0]).View!;
        Assert.Equal(draft.Id, Done(both[1]).View!.Id);
        Assert.Equal(("draft", "MV Clearance", "Chief Cook", Today.AddDays(10), "crew-change-onboarding"),
            (draft.Status, draft.Vessel, draft.Position, draft.JoinDate!.Value, draft.DeploymentType));
        Assert.Equal((Today.AddDays(200), true, null, null), (draft.LatestValidUntil!.Value, draft.Readiness!.Ready, draft.Number, draft.VerificationCode));
        Assert.Equal(new ClearanceActions(true, true, false, false, false, false, false, false), draft.Actions);

        Assert.Equal((RecordDraftOutcome.Conflict, ClearanceCodes.Open), Code(await DoAsync(c => c.StartAsync(crewId, Form(), default), Author, doctorId)));
        Assert.Equal(RecordDraftOutcome.NotAuthor, (await DoAsync(c => c.GetAsync(draft.Id, default), Author, doctorId)).Outcome);
        Assert.Equal(RecordDraftOutcome.NotAuthor, (await DoAsync(c => c.SaveAsync(draft.Id, Form() with { Version = draft.Version }, default), Author, doctorId)).Outcome);
        Assert.Equal(RecordDraftOutcome.NotAuthor, (await DoAsync(c => c.ApproveAsync(draft.Id, new(draft.Version), default), Officer, officerId)).Outcome);

        async Task<string> Wrong(ClearanceInput form) =>
            string.Join(' ', ((await DoAsync(c => c.SaveAsync(draft.Id, form with { Version = draft.Version }, default))).Errors ?? new Dictionary<string, string[]>()).Keys.Order());
        Assert.Equal("validUntil", await Wrong(Form() with { ValidUntil = Today.AddDays(201) }));
        Assert.Equal("validFrom", await Wrong(Form() with { ValidFrom = Today.AddDays(-1) }));
        Assert.Equal("deploymentId deploymentType", await Wrong(Form() with { DeploymentId = int.MaxValue, DeploymentType = "holiday" }));
        Assert.Equal("approverId", await Wrong(Form() with { ApproverId = authorId }));
        Assert.Equal("approverId", await Wrong(Form() with { ApproverId = doctorId }));
        Assert.Equal("vessel", await Wrong(Form() with { DeploymentId = null, Vessel = new string('x', 101) }));
        Assert.Equal("version", string.Join(' ', (await DoAsync(c => c.SaveAsync(draft.Id, Form(), default))).Errors!.Keys));

        // Half a form can be saved, but not submitted. Without an assignment, the position is the crew member's rank.
        var half = Done(await DoAsync(c => c.SaveAsync(draft.Id, new ClearanceInput(draft.Version, Vessel: " MV Other "), default))).View!;
        Assert.Equal(("MV Other", null, half.Crew.Rank), (half.Vessel, half.JoinDate, half.Position));
        Assert.Equal(["approverId", "joinDate", "validFrom", "validUntil"], (await DoAsync(c => c.SubmitAsync(draft.Id, new(half.Version), default))).Errors!.Keys.Order());
        Assert.Equal(ClearanceCodes.StaleVersion, (await DoAsync(c => c.SaveAsync(draft.Id, Form() with { Version = draft.Version }, default))).Code);
    }

    // ---- Approve ----

    [DatabaseFact]
    public async Task OnlyTheChosenOfficer_Approves_AndTheirNameAndTitleStayAsTheyWere()
    {
        var pending = await SubmittedAsync();
        Assert.Equal(("pending-approval", "Omar Officer", Title, true), (pending.Status, pending.Approval!.OfficerName, pending.Approval.OfficerTitle, pending.Approval.Available));
        Assert.NotNull(pending.Approval.DueAt);

        // The officer is told, and nobody else.
        var notice = Assert.Single(await InboxAsync(officerId, Officer));
        Assert.Equal((NotificationKind.ClearanceSubmitted, true, new InboxClearance(pending.Id, null, $"{code}-1", DeploymentClearanceStatus.PendingApproval)),
            (notice.Kind, notice.AwaitsYou, notice.Clearance!));
        Assert.Empty(await InboxAsync(doctorId, Officer));

        // Neither its author, whatever they may do, nor another officer, nor anyone before it is approved.
        Assert.Equal((RecordDraftOutcome.Refused, ClearanceCodes.OwnRequest), Code(await DoAsync(c => c.ApproveAsync(pending.Id, new(pending.Version), default), [.. Author, .. Officer])));
        Assert.Equal((RecordDraftOutcome.Refused, ClearanceCodes.NotApprover), Code(await DoAsync(c => c.ApproveAsync(pending.Id, new(pending.Version), default), Officer, doctorId)));
        Assert.Equal((RecordDraftOutcome.Conflict, ClearanceCodes.NotApproved), Code(await DoAsync(c => c.IssueAsync(pending.Id, new(pending.Version), default))));
        Assert.Equal((RecordDraftOutcome.Conflict, ClearanceCodes.StaleVersion), Code(await DoAsync(c => c.ApproveAsync(pending.Id, new(pending.Version + 1), default), Officer, officerId)));
        Assert.Equal((RecordDraftOutcome.Conflict, ClearanceCodes.Closed), Code(await DoAsync(c => c.SaveAsync(pending.Id, Form() with { Version = pending.Version }, default))));

        var list = (await ApprovalsAsync(false))!;
        Assert.Equal((1, pending.Id, "Ana Author", "MV Clearance", false), (list.Pending, list.Items[0].Id, list.Items[0].SubmittedByName, list.Items[0].Vessel, list.Items[0].Overdue));
        Assert.Equal(0, (await ApprovalsAsync(false, doctorId))!.Pending);
        Assert.Null(await ApprovalsAsync(false, officerId, Reader));

        // Twice at once: one decision.
        var answers = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => DoAsync(c => c.ApproveAsync(pending.Id, new(pending.Version, Note: "Fine"), default), Officer, officerId)));
        var approved = Assert.Single(answers, a => a.Outcome == RecordDraftOutcome.Done).View!;
        Assert.Equal(ClearanceCodes.Closed, Assert.Single(answers, a => a.Outcome == RecordDraftOutcome.Conflict).Code);
        Assert.Equal(("approved", "approved", Now, "Fine", true), (approved.Status, approved.Approval!.Decision, approved.Approval.DecidedAt!.Value, approved.Approval.Note, approved.Actions.Issue));
        Assert.Equal((0, 1), ((await ApprovalsAsync(false))!.Pending, (await ApprovalsAsync(true))!.Items.Count));
        Assert.Equal(NotificationKind.ClearanceDecided, Assert.Single(await InboxAsync(authorId, Author)).Kind);

        // A new title, or losing the role, changes nothing about this one.
        await SetTitleAsync(officerId, "Retired");
        var issued = Done(await DoAsync(c => c.IssueAsync(approved.Id, new(approved.Version), default))).View!;
        Assert.Equal(("Omar Officer", Title), (issued.Approval!.OfficerName, issued.Approval.OfficerTitle));
        Assert.Contains($"{Title}", await database.ScalarAsync<string>($"""SELECT "ApproverTitle" FROM "DeploymentClearances" WHERE "Id" = {issued.Id}"""), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task WhatChangedMeanwhile_StopsTheApprovalAndTheIssue()
    {
        var pending = await SubmittedAsync();
        await SqlAsync($"""UPDATE "MedicalRecordEntries" SET "Outcome" = 'FitWithRestrictions', "RestrictionSummary" = 'Secret limit' WHERE "Id" = {examId}""");
        Task<DeploymentClearanceResult> Approve() => DoAsync(c => c.ApproveAsync(pending.Id, new(pending.Version), default), Officer, officerId);
        Assert.Equal((RecordDraftOutcome.Conflict, ClearanceCodes.NotReady), Code(await Approve()));

        await SqlAsync($"""UPDATE "MedicalRecordEntries" SET "Outcome" = 'FitToWork', "RestrictionSummary" = NULL WHERE "Id" = {examId}""");
        await SqlAsync($"""UPDATE "CrewCertificates" SET "ExpiresOn" = '2031-07-01' WHERE "CrewMemberId" = {crewId}""");
        Assert.Equal((RecordDraftOutcome.Conflict, ClearanceCodes.ValidUntilTooLate), Code(await Approve()));

        await SqlAsync($"""UPDATE "CrewCertificates" SET "ExpiresOn" = '2032-01-02' WHERE "CrewMemberId" = {crewId}""");
        await SetTitleAsync(officerId, " ");
        Assert.Equal((RecordDraftOutcome.Conflict, ClearanceCodes.ApproverNotAvailable), Code(await Approve()));
        await SetTitleAsync(officerId, Title);

        var approved = Done(await Approve()).View!;
        await SqlAsync($"""UPDATE "MedicalRecordEntries" SET "Outcome" = 'Unfit' WHERE "Id" = {examId}""");
        Assert.Equal((RecordDraftOutcome.Conflict, ClearanceCodes.NotReady), Code(await DoAsync(c => c.IssueAsync(pending.Id, new(approved.Version), default))));
        Assert.Empty(Storage.Keys);
    }

    [DatabaseFact]
    public async Task ARejection_NeedsAReason_AndAnotherCanFollow()
    {
        var pending = await SubmittedAsync();
        Task<DeploymentClearanceResult> Reject(string? reason, string? note) =>
            DoAsync(c => c.RejectAsync(pending.Id, new(pending.Version, reason, note), default), Officer, officerId);
        Assert.Equal(["reasonCode"], (await Reject("bad-mood", null)).Errors!.Keys);
        Assert.Equal(["note"], (await Reject("other", " ")).Errors!.Keys);
        var rejected = Done(await Reject("information-missing", "Secret note")).View!;
        Assert.Equal(("rejected", "rejected", "Information missing", "Secret note"),
            (rejected.Status, rejected.Approval!.Decision, rejected.Approval.ReasonName, rejected.Approval.Note));
        Assert.Null(Done(await DoAsync(c => c.GetAsync(pending.Id, default), Reader, doctorId)).View!.Approval!.Note);
        Assert.NotEqual(pending.Id, (await StartAsync()).Id);
    }

    [DatabaseFact]
    public async Task ItsAuthor_OrWhoeverRevokes_CanTakeItBack()
    {
        var pending = await SubmittedAsync();
        Assert.Equal((RecordDraftOutcome.Refused, ClearanceCodes.NotYours), Code(await DoAsync(c => c.WithdrawAsync(pending.Id, new(pending.Version), default), Officer, officerId)));
        Assert.Equal("withdrawn", Done(await DoAsync(c => c.WithdrawAsync(pending.Id, new(pending.Version), default), Revoker, doctorId)).View!.Status);
        Assert.Equal(0, (await ApprovalsAsync(false))!.Pending);
        Assert.Equal((RecordDraftOutcome.Conflict, ClearanceCodes.Closed), Code(await DoAsync(c => c.ApproveAsync(pending.Id, new(pending.Version), default), Officer, officerId)));
    }

    // ---- Issue ----

    [DatabaseFact]
    public async Task AnIssuedClearance_HasItsNumberCodeAndOneFile_AndHappensOnce()
    {
        var approved = await ApprovedAsync();
        var answers = await Task.WhenAll(DoAsync(c => c.IssueAsync(approved.Id, new(approved.Version), default)), DoAsync(c => c.IssueAsync(approved.Id, new(approved.Version), default), Officer, officerId));
        var issued = Assert.Single(answers, a => a.Outcome == RecordDraftOutcome.Done).View!;
        Assert.Equal(ClearanceCodes.AlreadyIssued, Assert.Single(answers, a => a.Outcome == RecordDraftOutcome.Conflict).Code);
        Assert.Equal(("issued", "valid", "DCL-2031-000001"), (issued.Status, issued.Validity, issued.Number));
        Assert.Matches("^[0-9A-Z]{4}(-[0-9A-Z]{4}){3}$", issued.VerificationCode);
        Assert.Null(issued.Readiness);
        Assert.Single(Storage.Keys);

        var file = Done(await DoAsync(c => c.FileAsync(issued.Id, default), Revoker, doctorId)).File!;
        Assert.Equal(("DCL-2031-000001.pdf", "%PDF"), (file.FileName, Encoding.ASCII.GetString(file.Content[..4])));

        // Without the right to its document, there is neither the document nor its code.
        Assert.Null(Done(await DoAsync(c => c.GetAsync(issued.Id, default), Reader, doctorId)).View!.VerificationCode);
        Assert.Equal((RecordDraftOutcome.Refused, Permissions.CrewRecordsCreateClearance), Missing(await DoAsync(c => c.FileAsync(issued.Id, default), Reader, doctorId)));

        await Storage.TryDeleteAsync(Storage.Keys.Single(), default);
        Assert.Equal((RecordDraftOutcome.Conflict, ClearanceCodes.FileUnavailable), Code(await DoAsync(c => c.FileAsync(issued.Id, default))));

        // The database refuses one that was issued without an approval.
        Assert.NotNull(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "DeploymentClearances" SET "ApprovedAt" = NULL WHERE "Id" = {issued.Id}"""));
        Assert.NotNull(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "DeploymentClearances" SET "CreatedBy" = "ApproverId" WHERE "Id" = {issued.Id}"""));
    }

    [DatabaseFact]
    public async Task WithRestrictions_TheyAreNeeded_AndOnlyForClinicalEyes()
    {
        await SqlAsync($"""UPDATE "MedicalRecordEntries" SET "Outcome" = 'FitWithRestrictions', "RestrictionSummary" = 'Secret limit' WHERE "Id" = {examId}""");
        await MaintainAsync();
        Assert.Equal("Secret limit", Done(await DoAsync(c => c.ReadinessAsync(crewId, default))).Readiness!.Restrictions);
        var draft = await StartAsync();
        Assert.Equal(["restrictions"], (await DoAsync(c => c.SubmitAsync(draft.Id, new(draft.Version), default))).Errors!.Keys);
        draft = Done(await DoAsync(c => c.SaveAsync(draft.Id, Form() with { Version = draft.Version, Restrictions = "Secret duty limit" }, default))).View!;
        var pending = Done(await DoAsync(c => c.SubmitAsync(draft.Id, new(draft.Version), default))).View!;
        var approved = Done(await DoAsync(c => c.ApproveAsync(pending.Id, new(pending.Version), default), Officer, officerId)).View!;
        var issued = Done(await DoAsync(c => c.IssueAsync(approved.Id, new(approved.Version), default))).View!;
        Assert.Equal((true, "Secret duty limit", "valid"), (issued.WithRestrictions, issued.Restrictions, issued.Validity));

        var seen = Done(await DoAsync(c => c.GetAsync(issued.Id, default), Reader, doctorId)).View!;
        Assert.Equal((true, null), (seen.WithRestrictions, seen.Restrictions));
        var history = await database.ScalarAsync<string>($"""SELECT string_agg(to_jsonb(h)::text, ' ') FROM "AuditLogs" h WHERE h."ClientId" = {clientId} AND to_jsonb(h)::text LIKE '%DeploymentClearances%'""");
        Assert.NotEmpty(history);
        Assert.DoesNotContain("Secret", history, StringComparison.Ordinal);
        Assert.DoesNotContain(issued.VerificationCode!.Replace("-", "", StringComparison.Ordinal), history, StringComparison.Ordinal);
    }

    // ---- Notify, revoke, reissue ----

    [DatabaseFact]
    public async Task PlanningIsToldOnce_AndToldAgainWhenItIsRevoked()
    {
        var issued = await IssuedAsync();
        Assert.Equal((RecordDraftOutcome.Refused, ClearanceCodes.NotYours), Code(await DoAsync(c => c.NotifyAsync(issued.Id, default), Author, doctorId)));

        // The two other medical officers and the crewing officer; not the HR Manager.
        Assert.Equal(3, Done(await DoAsync(c => c.NotifyAsync(issued.Id, default))).Notified!.Notified);
        Assert.Equal((RecordDraftOutcome.Conflict, ClearanceCodes.AlreadyNotified), Code(await DoAsync(c => c.NotifyAsync(issued.Id, default))));
        var notice = Assert.Single(await InboxAsync(plannerId, Planner));
        Assert.Equal((NotificationKind.ClearanceIssued, new InboxClearance(issued.Id, "DCL-2031-000001", $"{code}-1", DeploymentClearanceStatus.Issued)), (notice.Kind, notice.Clearance!));
        Assert.Empty(await InboxAsync(plannerId));
        Assert.Equal($$"""{"clientId":{{clientId}},"crewMemberId":{{crewId}},"deploymentClearanceId":{{issued.Id}}}""", await database.ScalarAsync<string>(
            $"""SELECT "Payload"::text FROM "OutboxMessages" WHERE "ClientId" = {clientId} AND "Type" = 'DeploymentClearanceIssued'"""), ignoreAllWhiteSpace: true);

        issued = Done(await DoAsync(c => c.GetAsync(issued.Id, default))).View!;
        Assert.Equal((Now, false), (issued.Notified!.Value, issued.Actions.Notify));
        Task<DeploymentClearanceResult> Revoke(string? reason, string? note) => DoAsync(c => c.RevokeAsync(issued.Id, new(issued.Version, reason, note), default), Revoker, doctorId);
        Assert.Equal(["reasonCode"], (await Revoke("reissued", null)).Errors!.Keys);
        Assert.Equal(["note"], (await Revoke("other", null)).Errors!.Keys);
        var revoked = Done(await Revoke("medical-status-changed", "Secret reason")).View!;
        Assert.Equal(("revoked", "revoked", "Medical status changed", null, "Dina Doctor"), (revoked.Status, revoked.Validity, revoked.Revoked!.ReasonName, revoked.Revoked.Note, revoked.Revoked.ByName));
        Assert.Equal((RecordDraftOutcome.Conflict, ClearanceCodes.Closed), Code(await Revoke("other", "again")));
        Assert.Equal((RecordDraftOutcome.Conflict, ClearanceCodes.NotValid), Code(await DoAsync(c => c.FileAsync(issued.Id, default))));
        Assert.Equal([NotificationKind.ClearanceRevoked, NotificationKind.ClearanceIssued], (await InboxAsync(plannerId, Planner)).Select(n => n.Kind));
        Assert.Contains(await InboxAsync(authorId, Author), n => n.Kind == NotificationKind.ClearanceRevoked);
        Assert.DoesNotContain(await InboxAsync(doctorId, Revoker), n => n.Kind == NotificationKind.ClearanceRevoked);
    }

    [DatabaseFact]
    public async Task ANewClearance_TakesThePlaceOfTheOneItReplaces_OnlyWhenItIsIssued()
    {
        var first = await IssuedAsync();
        Assert.Equal(["replacesId"], (await DoAsync(c => c.StartAsync(crewId, Form() with { ReplacesId = int.MaxValue }, default))).Errors!.Keys);
        var draft = Done(await DoAsync(c => c.StartAsync(crewId, Form() with { ReplacesId = first.Id }, default))).View!;
        var approved = await ApprovedAsync(draft);
        Assert.Equal("valid", Done(await DoAsync(c => c.GetAsync(first.Id, default))).View!.Validity);
        var second = Done(await DoAsync(c => c.IssueAsync(approved.Id, new(approved.Version), default))).View!;

        Assert.Equal(("DCL-2031-000002", first.Id), (second.Number, second.ReplacesId));
        var old = Done(await DoAsync(c => c.GetAsync(first.Id, default))).View!;
        Assert.Equal(("revoked", ClearanceRevocation.Reissued), (old.Status, old.Revoked!.ReasonCode));
        Assert.Equal(["valid", "revoked"], Done(await DoAsync(c => c.ReadinessAsync(crewId, default))).Readiness!.Recent.OrderByDescending(r => r.Id).Select(r => r.Validity));
    }

    // ---- Verify ----

    [DatabaseFact]
    public async Task AVerification_AnswersHowItIsNow_AndNeverWhy()
    {
        var issued = await IssuedAsync();
        Task<DeploymentClearanceResult> Verify(string? number, string? verification) => DoAsync(c => c.VerifyAsync(new(number, verification), default), Planner, plannerId);
        async Task<string?> Validity()
        {
            var byCode = Done(await Verify(issued.Number, issued.VerificationCode)).Verification!;
            Assert.Equal(byCode, Done(await DoAsync(c => c.VerificationAsync(issued.Id, default), Planner, plannerId)).Verification);
            return byCode.Validity;
        }

        var answer = Done(await Verify($" {issued.Number!.ToLowerInvariant()} ", issued.VerificationCode!.Replace("-", "", StringComparison.Ordinal).ToLowerInvariant())).Verification!;
        Assert.Equal(("clearance", "valid", $"{code}-1", "MV Clearance", Today, Today.AddDays(90)),
            (answer.Kind, answer.Validity, answer.EmployeeNumber, answer.Vessel, answer.ValidFrom!.Value, answer.ValidUntil!.Value));

        // A wrong code and an unknown number are the same answer.
        Assert.Equal(DeploymentClearanceResult.NotFound, await Verify(issued.Number, "0000-0000-0000-0000"));
        Assert.Equal(DeploymentClearanceResult.NotFound, await Verify("DCL-2031-999999", issued.VerificationCode));
        Assert.Equal(DeploymentClearanceResult.NotFound, await Verify("nonsense", issued.VerificationCode));
        Assert.Equal(["code", "number"], (await Verify(" ", " - ")).Errors!.Keys.Order());

        await SqlAsync($"""UPDATE "MedicalRecordEntries" SET "Outcome" = 'Unfit' WHERE "Id" = {examId}""");
        await MaintainAsync();
        Assert.Equal("not-valid", await Validity());
        await SqlAsync($"""UPDATE "MedicalRecordEntries" SET "Outcome" = 'FitToWork' WHERE "Id" = {examId}""");
        await MaintainAsync();
        now = Now.AddDays(91);
        Assert.Equal("expired", await Validity());
        now = Now;
        Assert.Equal("valid", await Validity());
        Done(await DoAsync(c => c.RevokeAsync(issued.Id, new(issued.Version, "other", "Secret reason"), default), Revoker, doctorId));
        Assert.Equal("revoked", await Validity());

        // Also when the crew member has left.
        await SqlAsync($"""UPDATE "CrewMembers" SET "IsActive" = FALSE WHERE "Id" = {crewId}""");
        Assert.Equal("revoked", await Validity());
        Assert.Equal(DeploymentClearanceResult.NotFound, await DoAsync(c => c.GetAsync(issued.Id, default)));
    }

    [DatabaseFact]
    public async Task AMedicalSummary_CanBeCheckedToo()
    {
        MedicalSummaryResult summary;
        await using (var scope = Request(authorId))
        {
            var provider = scope.ServiceProvider;
            summary = await new MedicalSummaryService(
                    provider.GetRequiredService<IMedicalSummaryStore>(), provider.GetRequiredService<ICrewRecordStore>(), provider.GetRequiredService<ISummaryPdfWriter>(),
                    provider.GetRequiredService<IFileStorage>(), provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentUser>(),
                    new Granted(Permissions.CrewRecordsView, Permissions.CrewRecordsGenerateSummary), new Clock(Now))
                .GenerateAsync(crewId, new SummaryInput("certificates", Today.AddYears(-1), Today, ["certificates"], null), Guid.NewGuid().ToString(), default);
        }

        var verification = await database.ScalarAsync<string>($"""SELECT "VerificationCode" FROM "MedicalSummaries" WHERE "Id" = {summary.Generated!.Id}""");
        var answer = Done(await DoAsync(c => c.VerifyAsync(new(summary.Generated.Number, verification), default), Planner, plannerId)).Verification!;
        Assert.Equal(("summary", null, $"{code}-1", Now, null), (answer.Kind, answer.Validity, answer.EmployeeNumber, answer.IssuedAt, answer.ValidUntil));
        Assert.Equal(DeploymentClearanceResult.NotFound, await DoAsync(c => c.VerifyAsync(new(summary.Generated.Number, "WRONG"), default), Planner, plannerId));
    }

    // ---- Who ----

    [DatabaseFact]
    public async Task EveryCommand_NeedsItsPermissions_AndAnotherCompanyFindsNothing()
    {
        var issued = await IssuedAsync();
        var id = issued.Id;
        (Func<IDeploymentClearances, Task<DeploymentClearanceResult>> Act, string[] Needed)[] commands =
        [
            (c => c.ReadinessAsync(crewId, default), Author),
            (c => c.StartAsync(crewId, Form(), default), Author),
            (c => c.SaveAsync(id, Form() with { Version = 1 }, default), Author),
            (c => c.SubmitAsync(id, new(1), default), Author),
            (c => c.NotifyAsync(id, default), Author),
            (c => c.ApproveAsync(id, new(1), default), Officer),
            (c => c.RejectAsync(id, new(1), default), Officer),
            (c => c.RevokeAsync(id, new(1, "issued-in-error"), default), Revoker),
            (c => c.GetAsync(id, default), Reader),
            (c => c.WithdrawAsync(id, new(1), default), Reader),
            (c => c.IssueAsync(id, new(1), default), Reader),
            (c => c.VerifyAsync(new(issued.Number, issued.VerificationCode), default), Planner),
            (c => c.VerificationAsync(id, default), Planner),
        ];
        foreach (var (act, needed) in commands)
        {
            foreach (var without in needed)
            {
                Assert.Equal((RecordDraftOutcome.Refused, without), Missing(await DoAsync(act, [.. Permissions.All.Select(p => p.Code).Where(p => p != without)])));
            }
        }

        // The demo company has every permission, and finds nothing.
        await using var scope = TestDatabase.Request(services, database.DemoClientId, 1);
        var other = Clearances(scope, [.. Permissions.All.Select(p => p.Code)]);
        foreach (var (act, _) in commands)
        {
            Assert.Equal(DeploymentClearanceResult.NotFound, await act(other));
        }

        Assert.Equal(DeploymentClearanceResult.NotFound, await other.FileAsync(id, default));
    }

    // ---- Setup ----

    private ClearanceInput Form() => new(
        DeploymentId: deploymentId, DeploymentType: "crew-change-onboarding", ValidFrom: Today, ValidUntil: Today.AddDays(90), ApproverId: officerId);

    private ImmunoCare.Infrastructure.Storage.InMemoryFileStorage Storage => (ImmunoCare.Infrastructure.Storage.InMemoryFileStorage)services.GetRequiredService<IFileStorage>();

    private AsyncServiceScope Request(int? userId = null) => TestDatabase.Request(services, clientId, userId);

    private async Task SqlAsync(string sql) => Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, sql));

    private async Task MaintainAsync()
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ICrewRecordMaintenance>().RunAsync(CancellationToken.None);
    }

    private async Task SetTitleAsync(int userId, string? title)
    {
        await using var scope = Request(authorId);
        var users = scope.ServiceProvider.GetRequiredService<IUserAdministration>();
        Assert.Equal(UserChangeOutcome.Done, await users.SetTitleAsync(userId, title, default));
        Assert.Equal(string.IsNullOrWhiteSpace(title) ? null : title.Trim(), (await users.ListUsersAsync(default)).Single(u => u.Id == userId).Title);
        Assert.Equal(UserChangeOutcome.UserNotFound, await users.SetTitleAsync(int.MaxValue, title, default));
    }

    private async Task<int> UserAsync(string name, string role)
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser(code, $"clearance.{Guid.NewGuid():N}@demo.example", name, Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role), CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private DeploymentClearanceService Clearances(AsyncServiceScope scope, string[] permissions)
    {
        var provider = scope.ServiceProvider;
        return new DeploymentClearanceService(
            provider.GetRequiredService<IDeploymentClearanceStore>(), provider.GetRequiredService<ICrewRecordStore>(), provider.GetRequiredService<IClearancePdfWriter>(),
            provider.GetRequiredService<IFileStorage>(), provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentUser>(), new Granted(permissions),
            new Clock(now));
    }

    /// <summary>One command, in a request of its own.</summary>
    private async Task<DeploymentClearanceResult> DoAsync(Func<IDeploymentClearances, Task<DeploymentClearanceResult>> act, string[]? permissions = null, int? userId = null)
    {
        await using var scope = Request(userId ?? authorId);
        return await act(Clearances(scope, permissions ?? Author));
    }

    private async Task<ClearanceApprovalsView?> ApprovalsAsync(bool decided, int? userId = null, string[]? permissions = null)
    {
        await using var scope = Request(userId ?? officerId);
        return await Clearances(scope, permissions ?? Officer).ApprovalsAsync(decided, default);
    }

    private static DeploymentClearanceResult Done(DeploymentClearanceResult result)
    {
        Assert.True(result.Outcome == RecordDraftOutcome.Done,
            $"{result.Outcome} {result.Code} {result.MissingPermission} {string.Join("; ", (result.Errors ?? new Dictionary<string, string[]>()).Select(e => $"{e.Key}: {string.Join(' ', e.Value)}"))}");
        return result;
    }

    private static (RecordDraftOutcome, string?) Code(DeploymentClearanceResult result) => (result.Outcome, result.Code);

    private static (RecordDraftOutcome, string?) Missing(DeploymentClearanceResult result) => (result.Outcome, result.MissingPermission);

    private async Task<DeploymentClearanceView> StartAsync() => Done(await DoAsync(c => c.StartAsync(crewId, Form(), default))).View!;

    private async Task<DeploymentClearanceView> SubmittedAsync(DeploymentClearanceView? draft = null)
    {
        draft ??= await StartAsync();
        return Done(await DoAsync(c => c.SubmitAsync(draft.Id, new(draft.Version), default))).View!;
    }

    private async Task<DeploymentClearanceView> ApprovedAsync(DeploymentClearanceView? draft = null)
    {
        var pending = await SubmittedAsync(draft);
        return Done(await DoAsync(c => c.ApproveAsync(pending.Id, new(pending.Version), default), Officer, officerId)).View!;
    }

    private async Task<DeploymentClearanceView> IssuedAsync()
    {
        var approved = await ApprovedAsync();
        return Done(await DoAsync(c => c.IssueAsync(approved.Id, new(approved.Version), default))).View!;
    }

    private async Task<IReadOnlyList<InboxItemView>> InboxAsync(int userId, params string[] permissions)
    {
        await using var scope = Request(userId);
        var provider = scope.ServiceProvider;
        var inbox = new NotificationInboxService(
            provider.GetRequiredService<INotificationInboxStore>(), provider.GetRequiredService<ICurrentClient>(), provider.GetRequiredService<ICurrentUser>(), new Granted(permissions),
            new Clock(now));
        return (await inbox.ReadAsync(null, default))!.Items;
    }

    private sealed class Granted(params string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }

    private sealed class Clock(DateTimeOffset at) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => at;
    }
}
