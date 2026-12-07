using System.Security.Cryptography;
using System.Text;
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
            .SubmitAsync(draft.Id, new SubmitInput(draft.Version, true), Guid.NewGuid().ToString(), CancellationToken.None);
        Assert.Equal(SubmitOutcome.Submitted, result.Outcome);
        return draft.Id;
    }

    private async Task<RequestDetailData?> FindAsync(int requestId, int userId, bool canApprove)
    {
        await using var scope = Demo(userId);
        return await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>()
            .FindAsync(requestId, userId, canApprove, CancellationToken.None);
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
            .FindAsync(id, crewingOfficerId, true, CancellationToken.None));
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
        Assert.Equal(4, documents.Count);
        Assert.All(documents, d => Assert.Equal("application/pdf", d.ContentType));
        Assert.Contains(documents, d => d.DocumentType == "Crew Information Sheet");

        Assert.Equal("DB Test", (await store.UserNamesAsync([database.DemoUserId, -1], CancellationToken.None))[database.DemoUserId]);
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
}
