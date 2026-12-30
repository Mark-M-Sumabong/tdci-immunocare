using System.Security.Cryptography;
using System.Text;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Request Full Details, Module 2 (medical-request-detail.md): the detail page's reads on a real PostgreSQL as the
/// API's runtime account (who may open what, the facts, the documents, the approvers, the calendar and the recent-view
/// lookup), and the RequestDetail migration (Requested renamed, holidays added) run twice as the idempotent script.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class RequestDetailTests(TestDatabase database) : IAsyncLifetime
{
    private ServiceProvider services = null!;
    private int crewMemberId;
    private int pemePurposeId;
    private int unitId;
    private int pemeServiceId;
    private int pemePackageId;
    private int healthFirstId;
    private int crewingOfficerId;
    private int medicalOfficerId;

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
        crewingOfficerId = await UserAsync(SystemRoles.CrewingOfficer);
        medicalOfficerId = await UserAsync(SystemRoles.MedicalOfficer);
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    private async Task<int> UserAsync(string role)
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser("DEMO", $"detail.{role.ToLowerInvariant()}.{Guid.NewGuid():N}@demo.example", $"Detail {role}",
                Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private AsyncServiceScope Demo(int? userId = null) => TestDatabase.Request(services, database.DemoClientId, userId ?? database.DemoUserId);

    private static DateOnly ManilaToday() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);

    /// <summary>A Tuesday well after the ones SubmissionTests books, avoiding HealthFirst's holiday closures.</summary>
    private static DateOnly Tuesday(int weeks)
    {
        var date = ManilaToday().AddDays(7 * (30 + weeks));
        while (date.DayOfWeek != DayOfWeek.Tuesday)
        {
            date = date.AddDays(1);
        }

        return (date.Month, date.Day) is (12, 25) or (12, 30) or (1, 1) ? date.AddDays(7) : date;
    }

    private static byte[] Pdf(string marker) =>
        Encoding.ASCII.GetBytes($"%PDF-1.7\n1 0 obj << /Type /Catalog /Marker ({marker}) >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    /// <summary>A draft of the demo user, ready to submit (PEME at HealthFirst, the four required documents).</summary>
    private async Task<(int Id, uint Version)> ReadyDraftAsync(DateOnly day, string time)
    {
        await using var scope = Demo();
        var provider = scope.ServiceProvider;
        var created = await provider.GetRequiredService<IMedicalRequestDrafts>().CreateAsync(
            new MedicalRequestDraftInput("MedicalService", null, crewMemberId, pemePurposeId, null, "Urgent", unitId, ManilaToday().AddDays(400), null),
            CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, created.Outcome);
        var coverage = await provider.GetRequiredService<IServiceCoverageDrafts>().UpdateAsync(
            created.Saved!.Id,
            new ServiceCoverageInput(created.Saved.Version, "advance", [pemeServiceId], null, pemePackageId, "CompanyCovered", null),
            CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, coverage.Outcome);
        var schedule = await provider.GetRequiredService<IClinicScheduleDrafts>().UpdateAsync(
            created.Saved.Id, new ClinicScheduleInput(coverage.Saved!.Version, "advance", healthFirstId, day, time, null), CancellationToken.None);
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

        return (created.Saved.Id, schedule.Result.Saved!.Version);
    }

    private async Task<int> SubmittedRequestAsync(DateOnly day, string time)
    {
        var draft = await ReadyDraftAsync(day, time);
        await using var scope = Demo();
        var result = await scope.ServiceProvider.GetRequiredService<ISubmitMedicalRequests>()
            .SubmitAsync(draft.Id, new SubmitInput(draft.Version, true, "Another test request"), Guid.NewGuid().ToString(), CancellationToken.None);
        Assert.Equal(SubmitOutcome.Submitted, result.Outcome);
        return draft.Id;
    }

    private async Task<RequestDetailData?> FindAsync(int requestId, int userId, bool canApprove)
    {
        await using var scope = Demo(userId);
        return await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>()
            .FindAsync(requestId, new RequestScopeViewer(userId, canApprove, false, false, []), CancellationToken.None);
    }

    // ---- Who may open what (decision 8) ----

    [DatabaseFact]
    public async Task ASubmittedRequest_OpensForItsCreator_AndForApprovers_ButNotForOthers()
    {
        var id = await SubmittedRequestAsync(Tuesday(1), "09:00");

        Assert.NotNull(await FindAsync(id, database.DemoUserId, canApprove: false));
        Assert.NotNull(await FindAsync(id, medicalOfficerId, canApprove: true));
        Assert.Null(await FindAsync(id, crewingOfficerId, canApprove: false));

        // Another client's user never sees it, even with approve: the ClientId filter.
        await using var scope = TestDatabase.Request(services, database.NewClientId, crewingOfficerId);
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>()
            .FindAsync(id, new RequestScopeViewer(crewingOfficerId, true, false, false, []), CancellationToken.None));
    }

    [DatabaseFact]
    public async Task ADraft_OpensOnlyForItsCreator()
    {
        var draft = await ReadyDraftAsync(Tuesday(2), "09:00");

        Assert.Equal(MedicalRequestStage.Draft, (await FindAsync(draft.Id, database.DemoUserId, false))!.Stage);
        Assert.Null(await FindAsync(draft.Id, medicalOfficerId, canApprove: true));
    }

    // ---- The facts ----

    [DatabaseFact]
    public async Task TheStore_ReadsEveryFactThePageShows()
    {
        var id = await SubmittedRequestAsync(Tuesday(3), "10:30");

        var data = (await FindAsync(id, database.DemoUserId, false))!;

        Assert.Equal(MedicalRequestStage.PendingApproval, data.Stage);
        Assert.StartsWith("IMC-REQ-", data.SubmissionNumber);
        Assert.StartsWith("MR-", data.DraftNumber);
        Assert.Equal(database.DemoUserId, data.CreatedBy);
        Assert.Equal(database.DemoUserId, data.SubmittedBy);
        Assert.Equal(crewMemberId, data.Crew.Id);
        Assert.Equal(pemePurposeId, data.Purpose.Id);
        Assert.Null(data.PurposeSlaTargetWorkingDays);
        Assert.Equal(["PEME"], data.Services.Select(s => s.Name));
        Assert.Equal("HR – Manning & Deployment", data.RequestingUnit);
        Assert.Equal(MedicalRequestPriority.Urgent, data.Priority);
        Assert.Equal(CoverageType.CompanyCovered, data.CoverageType);
        Assert.Equal(Tuesday(3), data.AppointmentDate);
        Assert.Equal("HealthFirst Medical Center", data.ClinicName);
        Assert.NotNull(data.PackageTurnaroundWorkingDays);
        Assert.NotNull(data.ReadinessSnapshot);
        var change = Assert.Single(data.History);
        Assert.Equal((MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, database.DemoUserId),
            (change.FromStatus!.Value, change.ToStatus, change.ChangedBy!.Value));

        await using var scope = Demo();
        var store = scope.ServiceProvider.GetRequiredService<IRequestDetailStore>();
        var documents = await store.IncludedAttachmentsAsync(id, CancellationToken.None);
        Assert.Equal(6, documents.Count);
        Assert.All(documents, d => Assert.Equal("application/pdf", d.ContentType));
        Assert.Contains(documents, d => d.DocumentType == "Crew Information Sheet");

        Assert.Equal("DB Test", (await store.UserNamesAsync([database.DemoUserId, -1], CancellationToken.None))[database.DemoUserId]);
    }

    // ---- The Request Details tab (medical-request-details-tab.md, Module 2) ----

    [DatabaseFact]
    public async Task TheRequestDetailsExtras_AreTheCompanyRemarksDeploymentAndPackageComponents_AndTheUploaderIsRead()
    {
        var id = await SubmittedRequestAsync(Tuesday(5), "09:30");
        var demo = database.DemoClientId;
        var company = await database.ScalarAsync<string>($"""SELECT "Name" FROM "Clients" WHERE "Id" = {demo}""");
        var expected = new List<RequestComponentView>();
        await using (var connection = new NpgsqlConnection(database.OwnerConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                $"""
                SELECT "Name", "IsConditional" FROM "MedicalPackageInclusions"
                WHERE "PackageId" = {pemePackageId} AND "Kind" <> 'Deliverable' ORDER BY "SortOrder", "Id"
                """, connection);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                expected.Add(new RequestComponentView(reader.GetString(0), reader.GetBoolean(1)));
            }
        }

        RequestDetailsExtras before;
        await using (var scope = Demo())
        {
            var store = scope.ServiceProvider.GetRequiredService<IRequestDetailStore>();
            before = await store.RequestDetailsExtrasAsync(id, CancellationToken.None);
            var documents = await store.IncludedAttachmentsAsync(id, CancellationToken.None);
            Assert.All(documents, d => Assert.Equal(database.DemoUserId, d.UploadedBy));
        }

        Assert.Equal(company, before.Company);
        Assert.Null(before.Remarks);
        Assert.Equal((null, null), (before.DeploymentPosition, before.DeploymentStatus));
        Assert.NotEmpty(expected);
        Assert.Equal(expected, before.PackageComponents);

        // A planned deployment of another crew member, with that crew member, and remarks.
        var deploymentId = await database.ScalarAsync<int>($"""SELECT min("Id") FROM "CrewDeployments" WHERE "ClientId" = {demo} AND "Status" = 'Planned'""");
        var deployedCrewId = await database.ScalarAsync<int>($"""SELECT "CrewMemberId" FROM "CrewDeployments" WHERE "Id" = {deploymentId}""");
        var position = await database.ScalarAsync<string>($"""SELECT "Position" FROM "CrewDeployments" WHERE "Id" = {deploymentId}""");
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequests" SET "CrewMemberId" = {deployedCrewId}, "DeploymentId" = {deploymentId}, "Remarks" = 'Bring the previous PEME.' WHERE "Id" = {id}"""));

        await using (var scope = Demo())
        {
            var after = await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>().RequestDetailsExtrasAsync(id, CancellationToken.None);
            Assert.Equal(("Bring the previous PEME.", position, (DeploymentStatus?)DeploymentStatus.Planned),
                (after.Remarks, after.DeploymentPosition, after.DeploymentStatus));
        }
    }

    [DatabaseFact]
    public async Task AnExcludedOrRemovedAttachment_IsNotAnInitialDocument()
    {
        var draft = await ReadyDraftAsync(Tuesday(4), "13:30");
        var ids = await AttachmentIdsAsync(draft.Id);
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequestAttachments" SET "IncludeInRequest" = FALSE WHERE "Id" = {ids[0]}"""));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequestAttachments" SET "DeletedAt" = now() WHERE "Id" = {ids[1]}"""));

        await using var scope = Demo();
        var documents = await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>()
            .IncludedAttachmentsAsync(draft.Id, CancellationToken.None);

        Assert.Equal(ids.Skip(2), documents.Select(d => d.Id));

        var store = scope.ServiceProvider.GetRequiredService<IRequestDetailStore>();
        Assert.Null(await store.IncludedAttachmentAsync(draft.Id, ids[0], CancellationToken.None));
        Assert.Null(await store.IncludedAttachmentAsync(draft.Id, ids[1], CancellationToken.None));
        Assert.Null(await store.IncludedAttachmentAsync(draft.Id + 1, ids[2], CancellationToken.None));
        var file = (await store.IncludedAttachmentAsync(draft.Id, ids[2], CancellationToken.None))!;
        Assert.Equal(("application/pdf", true), (file.ContentType, file.StorageKey.Length > 0));
    }

    // ---- The Documents tab (medical-request-documents-tab.md, Module 2) ----

    [DatabaseFact]
    public async Task TheDocumentsTab_ReadsEveryStage_WithItsSensitivityAndUploader_OnlyInTheClient()
    {
        var id = await SubmittedRequestAsync(Tuesday(6), "10:30");
        var ids = await AttachmentIdsAsync(id);
        Assert.Equal(6, ids.Count);
        var demo = database.DemoClientId;
        var clinicalType = await database.ScalarAsync<int>($"""SELECT min("Id") FROM "DocumentTypes" WHERE "ClientId" = {demo} AND "Sensitivity" = 'Clinical'""");
        var clearanceType = await database.ScalarAsync<int>($"""SELECT min("Id") FROM "DocumentTypes" WHERE "ClientId" = {demo} AND "Sensitivity" = 'Clearance'""");
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""
            UPDATE "MedicalRequestAttachments" SET "Stage" = 'clinic-scheduling', "VerificationStatus" = NULL WHERE "Id" = {ids[1]};
            UPDATE "MedicalRequestAttachments" SET "Stage" = 'medical-examination', "VerificationStatus" = NULL, "DocumentTypeId" = {clinicalType} WHERE "Id" = {ids[2]};
            UPDATE "MedicalRequestAttachments" SET "Stage" = 'results-clearance', "VerificationStatus" = NULL, "DocumentTypeId" = {clearanceType} WHERE "Id" = {ids[3]};
            UPDATE "MedicalRequestAttachments" SET "DeletedAt" = now() WHERE "Id" IN ({ids[4]}, {ids[5]});
            """));
        ids = ids.Take(4).ToList();

        IReadOnlyList<RequestDocumentData> documents;
        IReadOnlyList<ReviewDocumentData> reviewed;
        await using (var scope = Demo())
        {
            documents = await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>().IncludedAttachmentsAsync(id, CancellationToken.None);
            reviewed = await scope.ServiceProvider.GetRequiredService<IDocumentsTabStore>().DocumentsAsync(id, CancellationToken.None);
        }

        Assert.Equal(ids, documents.Select(d => d.Id));
        Assert.Equal(DocumentStage.All, documents.Select(d => d.Stage));
        Assert.Equal(
            [DocumentSensitivity.Standard, DocumentSensitivity.Standard, DocumentSensitivity.Clinical, DocumentSensitivity.Clearance],
            documents.Select(d => d.Sensitivity));
        Assert.All(documents, d => Assert.Equal(database.DemoUserId, d.UploadedBy));

        // The tab's read has the same documents; for a viewer without clinical or clearance access the builder leaves
        // those two out (D7) and has nothing to log.
        Assert.Equal(ids, reviewed.Select(d => d.Id));
        var data = (await FindAsync(id, database.DemoUserId, canApprove: false))!;
        var shared = new OverviewFacts(
            data, new RequestViewerContext(true, true, true, false, false), new WorkingCalendar(TimeZoneInfo.Utc, []), DateTimeOffset.UtcNow,
            [], new Dictionary<int, string>(), [], []);
        var tab = DocumentsTabBuilder.Build(new DocumentsTabFacts(shared, database.DemoUserId, reviewed, [], [], History: false));
        var uploaded = (UploadedDocumentsSection)tab.Sections.Single(s => s.Type == DocumentsTabSectionTypes.UploadedDocuments).Data!;
        Assert.Equal(ids.Take(2), uploaded.Documents.Select(d => d.Id));
        Assert.Empty(tab.ClinicalAttachmentIds);

        // Another client's scope reads none of them.
        await using (var otherClient = TestDatabase.Request(services, demo + 1_000_000, database.DemoUserId))
        {
            Assert.Empty(await otherClient.ServiceProvider.GetRequiredService<IRequestDetailStore>().IncludedAttachmentsAsync(id, CancellationToken.None));
        }
    }

    private async Task<List<int>> AttachmentIdsAsync(int requestId)
    {
        var ids = new List<int>();
        await using var connection = new NpgsqlConnection(database.OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            $"""SELECT "Id" FROM "MedicalRequestAttachments" WHERE "MedicalRequestId" = {requestId} ORDER BY "CreatedAt", "Id" """, connection);
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            ids.Add(reader.GetInt32(0));
        }

        return ids;
    }

    [DatabaseFact]
    public async Task TheApprovers_AreTheRolesHoldingTheApprovePermission()
    {
        await using var scope = Demo();

        var roles = await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>().ApproverRolesAsync(CancellationToken.None);

        Assert.Contains(roles, r => r.Code == SystemRoles.MedicalOfficer);
        Assert.Contains(roles, r => r.Code == SystemRoles.Administrator);
        Assert.DoesNotContain(roles, r => r.Code == SystemRoles.CrewingOfficer);
        Assert.DoesNotContain(roles, r => r.Code == SystemRoles.Viewer);
    }

    [DatabaseFact]
    public async Task TheWorkingCalendar_HasTheClientsZone_AndHolidays()
    {
        await using var scope = Demo();

        var calendar = await scope.ServiceProvider.GetRequiredService<IWorkingCalendars>().GetAsync(CancellationToken.None);

        Assert.Equal(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila").BaseUtcOffset, calendar.Zone.BaseUtcOffset);
        Assert.False(calendar.IsWorkingDay(new DateOnly(2026, 12, 25)));
        Assert.False(calendar.IsWorkingDay(new DateOnly(2026, 6, 12)));
        Assert.True(calendar.IsWorkingDay(new DateOnly(2026, 12, 28)));
    }

    // ---- The recent-view lookup (decision 7) ----

    [DatabaseFact]
    public async Task ARecentView_IsFound_OnlyForThisUserRequestAndWindow()
    {
        const int request = 900_001;
        var demo = database.DemoClientId;
        Assert.Null(await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString, $"""
            INSERT INTO "AccessLogs" ("OccurredAt", "ClientId", "UserId", "Event", "Detail") VALUES
                (now() - interval '10 minutes', {demo}, {crewingOfficerId}, 'medical-request.viewed', 'request {request}: detail'),
                (now() - interval '40 minutes', {demo}, {medicalOfficerId}, 'medical-request.viewed', 'request {request}: detail'),
                (now(), {demo}, {medicalOfficerId}, 'medical-request.viewed', 'request {request}0: detail'),
                (now(), {demo}, {medicalOfficerId}, 'medical-request.attachment-viewed', 'request {request}: overview');
            """));

        Assert.True(await ViewedAsync(crewingOfficerId, request));
        Assert.False(await ViewedAsync(crewingOfficerId, request + 1));
        // 40 minutes ago is outside the window; "request 9000010" is another request; another event doesn't count.
        Assert.False(await ViewedAsync(medicalOfficerId, request));
    }

    private async Task<bool> ViewedAsync(int userId, int requestId)
    {
        await using var scope = Demo(userId);
        return await scope.ServiceProvider.GetRequiredService<IRequestViewHistory>()
            .ViewedRecentlyAsync(requestId, TimeSpan.FromMinutes(30), CancellationToken.None);
    }

    // ---- The migration ----

    [DatabaseFact]
    public async Task TheIdempotentScript_RenamesRequested_AddsHolidays_KeepsTheHistoryAppendOnly_AndRunsTwice()
    {
        var name = $"{database.DatabaseName}_detail";
        var server = TestDatabase.ServerConnectionString!;
        await TestDatabase.TryExecuteAsync(server, $"""CREATE DATABASE "{name}";""");
        var fresh = new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString;
        try
        {
            string upToInitial, upToSubmission, all;
            await using (var owner = TestDatabase.Services(fresh))
            await using (var scope = owner.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
                var migrator = db.GetService<IMigrator>();
                var migrations = db.Database.GetMigrations().ToList();
                upToInitial = migrator.GenerateScript(toMigration: migrations[0], options: MigrationsSqlGenerationOptions.Idempotent);
                upToSubmission = migrator.GenerateScript(
                    toMigration: migrations.Single(m => m.EndsWith("_Submission", StringComparison.Ordinal)),
                    options: MigrationsSqlGenerationOptions.Idempotent);
                all = migrator.GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
            }

            // Two clients from before: one on Manila time, one elsewhere. Then a request submitted under Step 5.
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, upToInitial));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, """
                INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES
                    ('OLDCO', 'Old Co', 'Asia/Manila', TRUE, now()),
                    ('UTCCO', 'UTC Co', 'UTC', TRUE, now());
                """));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, upToSubmission));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, """
                INSERT INTO "CrewMembers" ("ClientId", "EmployeeNumber", "FamilyName", "GivenName", "Position", "Readiness",
                    "AvailableForDeployment", "IsActive", "JoinedOn", "CreatedAt")
                SELECT "Id", 'CR-1', 'Reyes', 'Ana', 'Able Seaman', 'Ready', TRUE, TRUE, DATE '2020-01-01', now()
                FROM "Clients" WHERE "Code" = 'OLDCO';

                INSERT INTO "MedicalRequests" ("ClientId", "RequestNumber", "CrewMemberId", "RequestType", "PurposeId", "Type",
                    "Stage", "Priority", "RequestingUnitId", "TargetCompletionDate", "CoverageOverriddenFromPolicy",
                    "ScheduleWarningsAcknowledged", "SubmissionAttested", "RequestedAt", "SubmissionNumber", "CreatedAt")
                SELECT c."Id", 'MR-2026-000001', m."Id", 'MedicalService', p."Id", 'Peme', 'Requested', 'Standard', u."Id",
                       DATE '2026-12-31', FALSE, FALSE, FALSE, now(), 'IMC-REQ-2026-000001', now()
                FROM "Clients" c
                JOIN "CrewMembers" m ON m."ClientId" = c."Id"
                JOIN "MedicalRequestPurposes" p ON p."ClientId" = c."Id" AND p."Code" = 'PEME'
                JOIN "RequestingUnits" u ON u."ClientId" = c."Id" AND u."Code" = 'HR-MANNING'
                WHERE c."Code" = 'OLDCO';

                INSERT INTO "MedicalRequestStatusHistory" ("ClientId", "MedicalRequestId", "FromStatus", "ToStatus", "ChangedAt", "CreatedAt")
                SELECT "ClientId", "Id", 'Draft', 'Requested', now(), now() FROM "MedicalRequests";
                """));

            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, all));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, all));

            Assert.Equal("PendingApproval", await database.ScalarAsync<string>("""SELECT "Stage" FROM "MedicalRequests" """, fresh));
            Assert.Equal("Draft>PendingApproval", await database.ScalarAsync<string>(
                """SELECT "FromStatus" || '>' || "ToStatus" FROM "MedicalRequestStatusHistory" """, fresh));
            Assert.Equal(0L, await database.ScalarAsync<long>(
                """SELECT count(*) FROM "MedicalRequestStatusHistory" WHERE 'Requested' IN ("FromStatus", "ToStatus")""", fresh));
            // The trigger is back on: the history still refuses changes.
            Assert.Equal("42501", await TestDatabase.TryExecuteAsync(fresh, """UPDATE "MedicalRequestStatusHistory" SET "Note" = 'x'"""));

            // Ten holidays for the Manila client only, once each.
            Assert.Equal("OLDCO:10", await database.ScalarAsync<string>("""
                SELECT string_agg(c."Code" || ':' || n, ',') FROM (
                    SELECT "ClientId", count(*) AS n FROM "ClientHolidays" GROUP BY "ClientId") h
                JOIN "Clients" c ON c."Id" = h."ClientId"
                """, fresh));
            Assert.Equal("Rizal Day", await database.ScalarAsync<string>(
                """SELECT "Name" FROM "ClientHolidays" WHERE "Date" = DATE '2026-12-30'""", fresh));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await TestDatabase.TryExecuteAsync(server, $"""DROP DATABASE IF EXISTS "{name}" WITH (FORCE);""");
        }
    }

    [DatabaseFact]
    public async Task ThePurposeSlaTarget_IsChecked()
    {
        var demo = database.DemoClientId;
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequestPurposes" SET "SlaTargetWorkingDays" = 0 WHERE "ClientId" = {demo} AND "Code" = 'PEME'"""));
        Assert.Equal("23505", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""INSERT INTO "ClientHolidays" ("ClientId", "Date", "Name", "CreatedAt") VALUES ({demo}, DATE '2026-12-25', 'Again', now())"""));
    }

    // ---- The approval decision (section 9.3) ----

    private sealed class Granted(params string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }

    /// <summary>The decision as the API runs it, for this user holding the approve permission (the API's filter checks it).</summary>
    private async Task<DecideResult> DecideAsync(int userId, int requestId, RequestDecision decision, uint version, string key, string? text = null)
    {
        // These tests are about the decision itself; the documents gate (D4) has its own tests.
        await database.VerifyDocumentsAsync(requestId, userId);
        await using var scope = Demo(userId);
        var provider = scope.ServiceProvider;
        var service = new RequestDecisionService(
            provider.GetRequiredService<IRequestDecisionStore>(),
            provider.GetRequiredService<ICurrentUser>(),
            new Granted(Permissions.MedicalRequestsApprove),
            TimeProvider.System);
        return decision == RequestDecision.Approve
            ? await service.ApproveAsync(requestId, new ApproveInput(version, text), key, CancellationToken.None)
            : await service.RejectAsync(requestId, new RejectInput(version, text ?? "Wrong purpose."), key, CancellationToken.None);
    }

    private async Task<uint> VersionAsync(int requestId) =>
        (await FindAsync(requestId, database.DemoUserId, false))!.Version;

    private static string NewKey() => Guid.NewGuid().ToString();

    [DatabaseFact]
    public async Task AnApproval_IsSaved_WithItsHistoryOutboxAndChangeHistory_AndTheStoreReadsIt()
    {
        var id = await SubmittedRequestAsync(Tuesday(5), "09:00");
        var version = await VersionAsync(id);
        var key = NewKey();

        var result = await DecideAsync(medicalOfficerId, id, RequestDecision.Approve, version, key, "Fit to proceed.");

        Assert.Equal(DecideOutcome.Decided, result.Outcome);
        Assert.Equal(MedicalRequestStage.Approved, result.Result!.Status);
        Assert.NotEqual(version, result.Result.Version);

        var data = (await FindAsync(id, database.DemoUserId, false))!;
        Assert.Equal((MedicalRequestStage.Approved, result.Result.Version), (data.Stage, data.Version));
        var approval = data.History.Last();
        Assert.Equal((MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, medicalOfficerId, "Fit to proceed."),
            (approval.FromStatus!.Value, approval.ToStatus, approval.ChangedBy!.Value, approval.Note));
        Assert.Equal(key, await database.ScalarAsync<string>($"""
            SELECT "IdempotencyKey"::text FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id} AND "ToStatus" = 'Approved'
            """));

        // The requested schedule and the package, for the Approved layout.
        Assert.Equal(new TimeOnly(9, 0), data.Schedule!.StartTime);
        Assert.Equal("Asia/Manila", data.Schedule.TimeZoneId);
        Assert.NotNull(data.Schedule.ClinicCity);
        Assert.NotNull(data.Schedule.PackageName);

        // The outbox message: ids only, never the note.
        var payload = await database.ScalarAsync<string>($"""
            SELECT "Payload"::text FROM "OutboxMessages" WHERE "Type" = 'MedicalRequestApproved' AND ("Payload" ->> 'requestId')::int = {id}
            """);
        Assert.Contains($"\"approvedBy\": {medicalOfficerId}", payload, StringComparison.Ordinal);
        Assert.DoesNotContain("Fit to proceed", payload, StringComparison.Ordinal);

        // The change history of the same transaction: the request's update and the new history row.
        Assert.Contains("Approved", await database.ScalarAsync<string>($"""
            SELECT string_agg("Changes"::text, ' ') FROM "AuditLogs" WHERE "EntityType" = 'MedicalRequests' AND "EntityId" = {id}
            """), StringComparison.Ordinal);
        Assert.Equal(2, await database.ScalarAsync<long>($"""
            SELECT count(*) FROM "AuditLogs" a
            WHERE a."EntityType" = 'MedicalRequestStatusHistory'
              AND a."EntityId" IN (SELECT "Id" FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id})
            """));

        // The approver's own approver roles.
        await using var scope = Demo();
        Assert.Equal(["Medical Officer"], await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>()
            .UserApproverRolesAsync(medicalOfficerId, CancellationToken.None));
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>()
            .UserApproverRolesAsync(crewingOfficerId, CancellationToken.None));
    }

    [DatabaseFact]
    public async Task ARejection_Replays_RefusesItsKeyForTheOtherDecision_AndThenIsNoLongerPending()
    {
        var id = await SubmittedRequestAsync(Tuesday(5), "10:30");
        var version = await VersionAsync(id);
        var key = NewKey();

        var rejected = await DecideAsync(medicalOfficerId, id, RequestDecision.Reject, version, key, "Wrong purpose.");
        var replay = await DecideAsync(medicalOfficerId, id, RequestDecision.Reject, version, key, "Wrong purpose.");
        var otherDecision = await DecideAsync(medicalOfficerId, id, RequestDecision.Approve, version, key);
        var later = await DecideAsync(medicalOfficerId, id, RequestDecision.Approve, rejected.Result!.Version, NewKey());

        Assert.Equal(DecideOutcome.Decided, rejected.Outcome);
        Assert.Equal((DecideOutcome.Replayed, rejected.Result), (replay.Outcome, replay.Result));
        Assert.Equal(DecideOutcome.KeyReused, otherDecision.Outcome);
        Assert.Equal((DecideOutcome.NotPendingApproval, MedicalRequestStage.Rejected), (later.Outcome, later.Status!.Value));
        Assert.Equal("Wrong purpose.", (await FindAsync(id, database.DemoUserId, false))!.History.Last().Note);
        Assert.Equal(1, await database.ScalarAsync<long>($"""
            SELECT count(*) FROM "OutboxMessages" WHERE "Type" = 'MedicalRequestRejected' AND ("Payload" ->> 'requestId')::int = {id}
            """));

        // The SLA outcome, once (SLA tab, C1): no SLA result, so never in a rate; no step durations.
        Assert.Equal("Rejected:none:False", await database.ScalarAsync<string>($"""
            SELECT "Outcome" || ':' || COALESCE("SlaResult", 'none') || ':' || CASE WHEN "Backfilled" THEN 'True' ELSE 'False' END
            FROM "MedicalRequestSlaOutcomes" WHERE "MedicalRequestId" = {id}
            """));
        Assert.Equal(0L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestStepDurations" WHERE "MedicalRequestId" = {id}"""));
    }

    [DatabaseFact]
    public async Task TheSubmitter_AStaleVersion_AndAnotherClient_AreRefused_AndNothingIsSaved()
    {
        var id = await SubmittedRequestAsync(Tuesday(5), "13:30");
        var version = await VersionAsync(id);

        var own = await DecideAsync(database.DemoUserId, id, RequestDecision.Approve, version, NewKey());
        var stale = await DecideAsync(medicalOfficerId, id, RequestDecision.Approve, version - 1, NewKey());
        await using (var otherClient = TestDatabase.Request(services, database.DemoClientId + 1_000_000, medicalOfficerId))
        {
            Assert.Null(await otherClient.ServiceProvider.GetRequiredService<IRequestDecisionStore>()
                .BeginAsync(id, medicalOfficerId, CancellationToken.None));
        }

        Assert.Equal(DecideOutcome.OwnRequest, own.Outcome);
        Assert.Equal(DecideOutcome.StaleVersion, stale.Outcome);
        var data = (await FindAsync(id, database.DemoUserId, false))!;
        Assert.Equal((MedicalRequestStage.PendingApproval, version, 1), (data.Stage, data.Version, data.History.Count));
        Assert.Equal(0, await database.ScalarAsync<long>($"""
            SELECT count(*) FROM "OutboxMessages" WHERE "Type" LIKE 'MedicalRequest%ed' AND "Type" <> 'MedicalRequestSubmitted'
              AND ("Payload" ->> 'requestId')::int = {id}
            """));
    }

    [DatabaseFact]
    public async Task ADraft_IsNotPendingApproval_ForItsCreator_AndNotFound_ForAnApprover()
    {
        var draft = await ReadyDraftAsync(Tuesday(6), "09:00");

        Assert.Equal(DecideOutcome.NotPendingApproval,
            (await DecideAsync(database.DemoUserId, draft.Id, RequestDecision.Approve, draft.Version, NewKey())).Outcome);
        Assert.Equal(DecideOutcome.NotFound,
            (await DecideAsync(medicalOfficerId, draft.Id, RequestDecision.Approve, draft.Version, NewKey())).Outcome);
    }

    [DatabaseFact]
    public async Task ADoubleClick_IsOneDecision_AndTwoApprovers_AreOneDecisionAndOneConflict()
    {
        var clicked = await SubmittedRequestAsync(Tuesday(6), "10:30");
        var clickedVersion = await VersionAsync(clicked);
        var key = NewKey();
        var doubleClick = await Task.WhenAll(
            DecideAsync(medicalOfficerId, clicked, RequestDecision.Approve, clickedVersion, key),
            DecideAsync(medicalOfficerId, clicked, RequestDecision.Approve, clickedVersion, key));

        Assert.Equal([DecideOutcome.Decided, DecideOutcome.Replayed], doubleClick.Select(r => r.Outcome).Order());
        Assert.Equal(doubleClick[0].Result, doubleClick[1].Result);

        var raced = await SubmittedRequestAsync(Tuesday(6), "13:30");
        var racedVersion = await VersionAsync(raced);
        var secondApprover = await UserAsync(SystemRoles.MedicalOfficer);
        var twoApprovers = await Task.WhenAll(
            DecideAsync(medicalOfficerId, raced, RequestDecision.Approve, racedVersion, NewKey()),
            DecideAsync(secondApprover, raced, RequestDecision.Reject, racedVersion, NewKey()));

        Assert.Single(twoApprovers, r => r.Outcome == DecideOutcome.Decided);
        Assert.Single(twoApprovers, r => r.Outcome == DecideOutcome.NotPendingApproval);
        Assert.Equal(2, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {raced}"""));
    }

    [DatabaseFact]
    public async Task ADecisionKey_IsUniquePerRequest_InTheDatabase()
    {
        var id = await SubmittedRequestAsync(Tuesday(7), "09:00");
        var key = NewKey();
        Assert.Equal(DecideOutcome.Decided, (await DecideAsync(medicalOfficerId, id, RequestDecision.Approve, await VersionAsync(id), key)).Outcome);

        Assert.Equal("23505", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            INSERT INTO "MedicalRequestStatusHistory" ("ClientId", "MedicalRequestId", "FromStatus", "ToStatus", "ChangedAt", "IdempotencyKey", "CreatedAt")
            VALUES ({database.DemoClientId}, {id}, 'Approved', 'Cancelled', now(), '{key}', now())
            """));
    }
}
