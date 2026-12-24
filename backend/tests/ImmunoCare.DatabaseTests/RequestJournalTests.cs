using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// The Audit Trail, Module 2 (medical-request-audit-communication.md): the request journal on a real PostgreSQL as the
/// API's runtime account. Live events and versions through the lifecycle, the access entries' journal rows, the backfill
/// after the migration goes down and up again on a populated database (twice, through the idempotent script), the
/// integrity check passing and catching a changed row, and the append-only rights.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class RequestJournalTests(TestDatabase database) : IAsyncLifetime
{
    private const string InsufficientPrivilege = "42501";
    private static readonly string[] JournalTables = ["MedicalRequestEvents", "MedicalRequestVersions", "AuditIntegrityChecks"];
    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");

    private ServiceProvider services = null!;
    private int crewMemberId;
    private int pemePurposeId;
    private int unitId;
    private int otherUnitId;
    private int pemeServiceId;
    private int pemePackageId;
    private int healthFirstId;
    private int medicalOfficerId;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(
            database.RuntimeConnectionString,
            s => s.AddSingleton<ICurrentPermissions>(new Granted(Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate)));
        var demo = database.DemoClientId;
        crewMemberId = await database.ScalarAsync<int>($"""SELECT min("Id") FROM "CrewMembers" WHERE "ClientId" = {demo} AND "IsActive" """);
        pemePurposeId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        unitId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "RequestingUnits" WHERE "ClientId" = {demo} AND "Code" = 'HR-MANNING'""");
        otherUnitId = await database.ScalarAsync<int>($"""SELECT min("Id") FROM "RequestingUnits" WHERE "ClientId" = {demo} AND "Id" <> {unitId}""");
        pemeServiceId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalServiceTypes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        pemePackageId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "MedicalPackages" WHERE "ClientId" = {demo} AND "Code" = '{StandardServiceCoverage.SeafarerPemePackageCode}'""");
        healthFirstId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "Clinics" WHERE "ClientId" = {demo} AND "Name" = 'HealthFirst Medical Center'""");
        medicalOfficerId = await UserAsync(SystemRoles.MedicalOfficer);
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    private async Task<int> UserAsync(string role)
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser("DEMO", $"journal.{role.ToLowerInvariant()}.{Guid.NewGuid():N}@demo.example", $"Journal {role}",
                Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private AsyncServiceScope Demo(int? userId = null) => TestDatabase.Request(services, database.DemoClientId, userId ?? database.DemoUserId);

    private static DateOnly ManilaToday() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Manila).DateTime);

    /// <summary>A Tuesday far from the days the other tests book, avoiding HealthFirst's holiday closures.</summary>
    private static DateOnly Tuesday(int weeks)
    {
        var date = ManilaToday().AddDays(7 * (220 + weeks));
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

    private static string NewKey() => Guid.NewGuid().ToString();

    private async Task<uint> VersionAsync(int id) =>
        (uint)await database.ScalarAsync<long>($"""SELECT xmin::text::bigint FROM "MedicalRequests" WHERE "Id" = {id}""");

    private static RequestSchedulingService Scheduling(IServiceProvider provider) => new(
        provider.GetRequiredService<IRequestSchedulingStore>(), provider.GetRequiredService<ICurrentUser>(),
        new Granted(Permissions.MedicalRequestsSchedule, Permissions.MedicalRequestsApprove), new SchedulingSettings(), TimeProvider.System);

    /// <summary>
    /// A request of the demo user, uploaded to and submitted, then edited, approved, confirmed for 09:00 on the day and
    /// rescheduled to 10:00 a week later: every version-making change.
    /// </summary>
    private async Task<int> RescheduledRequestAsync(DateOnly day)
    {
        int id;
        await using (var scope = Demo())
        {
            var provider = scope.ServiceProvider;
            var created = await provider.GetRequiredService<IMedicalRequestDrafts>().CreateAsync(
                new MedicalRequestDraftInput("MedicalService", null, crewMemberId, pemePurposeId, null, "Urgent", unitId, ManilaToday().AddDays(1600), null),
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
            id = created.Saved.Id;

            var edited = await provider.GetRequiredService<IChangeRequestCommands>().CreateAsync(
                id,
                new CreateChangeRequestInput(
                    "Edit", JsonSerializer.SerializeToElement(new { priority = "Critical", requestingUnitId = otherUnitId }), null, null, true, await VersionAsync(id)),
                NewKey(),
                CancellationToken.None);
            Assert.Equal(ChangeRequestStatus.Applied, edited.Value!.Status);
        }

        await using (var scope = Demo(medicalOfficerId))
        {
            var provider = scope.ServiceProvider;
            await database.VerifyDocumentsAsync(id, medicalOfficerId);
            var decided = await new RequestDecisionService(
                    provider.GetRequiredService<IRequestDecisionStore>(), provider.GetRequiredService<ICurrentUser>(),
                    new Granted(Permissions.MedicalRequestsApprove), TimeProvider.System)
                .ApproveAsync(id, new ApproveInput(await VersionAsync(id), null), NewKey(), CancellationToken.None);
            Assert.Equal(DecideOutcome.Decided, decided.Outcome);

            var confirmed = await Scheduling(provider)
                .ConfirmAsync(id, new ConfirmScheduleInput(await VersionAsync(id), null, null, "WC-PEME-2026-40701", null), NewKey(), CancellationToken.None);
            Assert.Equal(ScheduleOutcome.Done, confirmed.Outcome);

            var rescheduled = await Scheduling(provider).RescheduleAsync(
                id, new RescheduleInput(await VersionAsync(id), healthFirstId, day.AddDays(7), "10:00", "crew-unavailable", null, null), NewKey(), CancellationToken.None);
            Assert.Equal(ScheduleOutcome.Done, rescheduled.Outcome);
        }

        return id;
    }

    private async Task<string> CodesAsync(int id, string where = "TRUE") => await database.ScalarAsync<string>($"""
        SELECT COALESCE(string_agg("ActionCode", ',' ORDER BY "ChainSeq"), '') FROM "MedicalRequestEvents"
        WHERE "MedicalRequestId" = {id} AND {where}
        """);

    private async Task<string> VersionsAsync(int id) => await database.ScalarAsync<string>($"""
        SELECT string_agg("Major" || '.' || "Minor" || ':' || "ChangeKey" || ':' || CASE WHEN "Backfilled" THEN 'B' ELSE 'L' END, ',' ORDER BY "Major", "Minor")
        FROM "MedicalRequestVersions" WHERE "MedicalRequestId" = {id}
        """);

    private async Task<JournalBackfillResult> BackfillAsync()
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IRequestJournalBackfill>().RunAsync(CancellationToken.None);
    }

    private async Task<AuditIntegrityCheck> VerifyAsync()
    {
        await using var scope = Demo();
        return (await scope.ServiceProvider.GetRequiredService<IAuditIntegrityVerifier>().VerifyAsync(database.DemoUserId, CancellationToken.None))!;
    }

    // ---- Live recording ----

    [DatabaseFact]
    public async Task TheLifecycle_IsJournalledLive_InTheCommandsTransactions_WithAVersionPerChange()
    {
        var id = await RescheduledRequestAsync(Tuesday(1));

        // Uploads to the draft are not in the journal (drafts have no Audit Trail); the cost snapshots have their own rows.
        Assert.Equal("request.submitted,request.edited,approval.approved,schedule.confirmed,schedule.rescheduled",
            await CodesAsync(id, """ "ActionCode" <> 'cost.estimated'"""));
        Assert.Equal(
            await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id}"""),
            await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" = 'cost.estimated'"""));

        // Each row: live, by its user with a roles snapshot, through the API (no channel set: a signed-in call), linked.
        Assert.Equal(0L, await database.ScalarAsync<long>($"""
            SELECT count(*) FROM "MedicalRequestEvents"
            WHERE "MedicalRequestId" = {id}
              AND ("Backfilled" OR "ActorUserId" IS NULL OR "ActorRoles" IS NULL OR "Channel" <> 'Api' OR "SourceKey" IS NULL
                   OR "ClientId" <> {database.DemoClientId} OR octet_length("Hash") <> 32)
            """));
        Assert.Equal(medicalOfficerId, await database.ScalarAsync<int>(
            $"""SELECT "ActorUserId" FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" = 'approval.approved'"""));

        // The parameters are ids and codes; the search text has names, not ids.
        var rescheduled = await database.ScalarAsync<string>(
            $"""SELECT "Parameters"::text || ' | ' || "SearchText" FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" = 'schedule.rescheduled'""");
        Assert.Contains("\"reasonCode\": \"crew-unavailable\"", rescheduled, StringComparison.Ordinal);
        Assert.Contains("healthfirst medical center", rescheduled, StringComparison.Ordinal);

        Assert.Equal("1.0:submitted:L,1.1:edited:L,1.2:schedule-confirmed:L,1.3:rescheduled:L", await VersionsAsync(id));

        // The backfill finds nothing of it to add.
        var before = await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id}""");
        await BackfillAsync();
        Assert.Equal(before, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal("1.0:submitted:L,1.1:edited:L,1.2:schedule-confirmed:L,1.3:rescheduled:L", await VersionsAsync(id));
    }

    [DatabaseFact]
    public async Task ARoleGivenLater_ChangesNoPastAction_InTheVersionsAccessLogOrProcessTracking()
    {
        var id = await RescheduledRequestAsync(Tuesday(7));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            INSERT INTO "UserRoles" ("ClientId", "UserId", "RoleId", "CreatedAt")
            SELECT {database.DemoClientId}, {medicalOfficerId}, "Id", now() FROM "Roles" WHERE "ClientId" = {database.DemoClientId} AND "Code" = '{SystemRoles.HrManager}'
            """));

        await using var scope = Demo(medicalOfficerId);
        var audit = scope.ServiceProvider.GetRequiredService<IRequestAuditStore>();
        Assert.Equal(["HR Manager", "Medical Officer"], (await audit.UserRolesAsync([medicalOfficerId], CancellationToken.None))[medicalOfficerId]);

        var versions = await audit.VersionsAsync(id, CancellationToken.None);
        var roles = await audit.VersionRolesAsync(id, CancellationToken.None);
        Assert.Equal(versions.Select(v => v.SourceKey).Order(), roles.Keys.Order());
        Assert.All(versions.Where(v => v.ActorUserId == medicalOfficerId), v => Assert.Equal("Medical Officer", roles[v.SourceKey]));
        Assert.All((await audit.ActorRowsAsync(id, CancellationToken.None)).Where(r => r.UserId == medicalOfficerId), r => Assert.Equal("Medical Officer", r.Roles));

        var data = (await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>().FindAsync(id, medicalOfficerId, true, CancellationToken.None))!;
        Assert.Equal("Medical Officer", data.History.Single(h => h.ToStatus == MedicalRequestStage.Approved).ActorRoles);
    }

    [DatabaseFact]
    public async Task AnAccessEntryForARequest_AlsoWritesItsJournalRow_AndOneWithoutLeavesTheJournalAlone()
    {
        var id = await RescheduledRequestAsync(Tuesday(2));
        var before = await database.ScalarAsync<long>("""SELECT count(*) FROM "MedicalRequestEvents" """);

        await using (var scope = Demo(medicalOfficerId))
        {
            var log = scope.ServiceProvider.GetRequiredService<IAccessLog>();
            await log.RecordAsync(new AccessEntry("medical-request.viewed", SubjectType: "MedicalRequest", SubjectIds: [id],
                Journal: RequestEventDraft.Of(id, RequestEventCodes.AccessRequestViewed)), CancellationToken.None);
            await log.RecordAsync(new AccessEntry("medical-request.listed"), CancellationToken.None);
        }

        Assert.Equal(before + 1, await database.ScalarAsync<long>("""SELECT count(*) FROM "MedicalRequestEvents" """));
        Assert.Equal($"Access:Standard:{medicalOfficerId}:Api:False", await database.ScalarAsync<string>($"""
            SELECT "Category" || ':' || "Sensitivity" || ':' || "ActorUserId" || ':' || "Channel" || ':' || CASE WHEN "Backfilled" THEN 'True' ELSE 'False' END
            FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" = 'access.request-viewed'
            """));
    }

    [DatabaseFact]
    public async Task TheStore_FiltersSearchesAndPages_TakesWildcardsLiterally_AndSeesTheVisitsView()
    {
        var id = await RescheduledRequestAsync(Tuesday(6));
        var everything = new AuditViewer(CanSeeOutcome: true, CanViewClinical: true, CanViewCost: true, CanViewAccessLog: true);
        var manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");

        await using var scope = Demo(medicalOfficerId);
        var store = scope.ServiceProvider.GetRequiredService<IRequestAuditStore>();
        async Task<(string Codes, int Total)> ListAsync(AuditListFilter filter, AuditViewer viewer)
        {
            var (rows, total) = await store.ListAsync(id, AuditListQuery.From(filter, viewer, manila)!, CancellationToken.None);
            return (string.Join(',', rows.Select(r => r.ActionCode)), total);
        }

        Assert.Equal(("schedule.rescheduled,schedule.confirmed", 2), await ListAsync(new AuditListFilter("Scheduling", null, null, null), everything));
        Assert.Equal(("schedule.rescheduled,schedule.confirmed", 2), await ListAsync(new AuditListFilter(null, null, null, "HealthFirst"), everything));
        Assert.Equal(("", 0), await ListAsync(new AuditListFilter(null, null, null, "%"), everything));
        Assert.Equal(("", 0), await ListAsync(new AuditListFilter(null, null, null, "_"), everything));
        Assert.Equal(("", 0), await ListAsync(new AuditListFilter(null, ManilaToday().AddDays(1), null, null), everything));

        // Newest first, paged; without ViewCost the cost snapshots are neither listed nor counted.
        var plain = new AuditViewer(false, false, false, false);
        Assert.Equal(("schedule.rescheduled,schedule.confirmed", 5), await ListAsync(new AuditListFilter(null, null, null, null, 1, 2), plain));
        Assert.Equal(("request.submitted", 5), await ListAsync(new AuditListFilter(null, null, null, null, 3, 2), plain));

        // Another client's scope reads nothing of it.
        await using (var other = TestDatabase.Request(services, database.NewClientId, database.DemoUserId))
        {
            var (rows, total) = await other.ServiceProvider.GetRequiredService<IRequestAuditStore>()
                .ListAsync(id, AuditListQuery.From(new AuditListFilter(null, null, null, null), everything, manila)!, CancellationToken.None);
            Assert.Equal(0, rows.Count + total);
        }

        // The visit's view: journalled once, then found.
        var since = DateTimeOffset.UtcNow.AddMinutes(-30);
        Assert.False(await store.ViewLoggedSinceAsync(id, medicalOfficerId, RequestEventCodes.AccessAuditViewed, since, CancellationToken.None));
        await scope.ServiceProvider.GetRequiredService<IAccessLog>().RecordAsync(
            new AccessEntry(AccessEvents.AuditViewed, Detail: $"request {id}: audit trail", Journal: RequestEventDraft.Of(id, RequestEventCodes.AccessAuditViewed)),
            CancellationToken.None);
        Assert.True(await store.ViewLoggedSinceAsync(id, medicalOfficerId, RequestEventCodes.AccessAuditViewed, since, CancellationToken.None));
        Assert.False(await store.ViewLoggedSinceAsync(id, database.DemoUserId, RequestEventCodes.AccessAuditViewed, since, CancellationToken.None));
    }

    // ---- Backfill, migration and integrity ----

    [DatabaseFact]
    public async Task TheMigration_GoesDownAndUpOnAPopulatedDatabase_TheScriptRunsTwice_AndTheBackfillRebuildsAVerifiedChain()
    {
        var id = await RescheduledRequestAsync(Tuesday(3));
        var liveCodes = await CodesAsync(id);

        // Down to the previous migration (the journal tables go), then up through the idempotent script, twice.
        string all;
        int migrationCount;
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            var migrator = db.GetService<IMigrator>();
            var migrations = db.Database.GetMigrations().ToList();
            migrationCount = migrations.Count;
            var journal = migrations.FindIndex(m => m.EndsWith("_RequestJournal", StringComparison.Ordinal));
            await migrator.MigrateAsync(migrations[journal - 1]);
            all = migrator.GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
        }

        Assert.True(await database.ScalarAsync<bool>("""SELECT to_regclass('"MedicalRequestEvents"') IS NULL"""));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, all));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, all));

        // Every migration is applied again, RequestJournal and the ones after it (Communication).
        Assert.Equal(migrationCount, await database.ScalarAsync<long>("""SELECT count(*) FROM "__EFMigrationsHistory" """));

        // The rights come back through --migrate's grant step, as in a deployment.
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>().GrantRuntimeAccessAsync(database.RuntimeRole, CancellationToken.None);
        }

        var first = await BackfillAsync();
        var second = await BackfillAsync();

        Assert.True(first.Events > 0 && first.Versions > 0);
        Assert.Equal(new JournalBackfillResult(0, 0), second);
        Assert.Equal(liveCodes.Split(',').Order(StringComparer.Ordinal), (await CodesAsync(id)).Split(',').Order(StringComparer.Ordinal));
        Assert.Equal(0L, await database.ScalarAsync<long>("""SELECT count(*) FROM "MedicalRequestEvents" WHERE NOT "Backfilled" """));
        Assert.Equal("1.0:submitted:B,1.1:edited:B,1.2:schedule-confirmed:B,1.3:rescheduled:B", await VersionsAsync(id));

        // Every history row that makes an event has exactly one, and every submitted request has its v1.0.
        Assert.Equal(
            await database.ScalarAsync<long>("""
                SELECT count(*) FROM "MedicalRequestStatusHistory"
                WHERE "ToStatus" IN ('PendingApproval', 'Approved', 'Rejected', 'Cancelled', 'InProgress', 'Completed')
                   OR ("ToStatus" = 'Scheduled' AND "FromStatus" = 'Approved')
                """),
            await database.ScalarAsync<long>("""SELECT count(*) FROM "MedicalRequestEvents" WHERE "SourceKey" LIKE 'status:%'"""));
        Assert.Equal(
            await database.ScalarAsync<long>("""SELECT count(DISTINCT "MedicalRequestId") FROM "MedicalRequestStatusHistory" WHERE "ToStatus" = 'PendingApproval'"""),
            await database.ScalarAsync<long>("""SELECT count(*) FROM "MedicalRequestVersions" WHERE "Major" = 1 AND "Minor" = 0"""));

        // Within each client, the backfilled chain runs by time (each batch oldest first) and verifies.
        var check = await VerifyAsync();
        Assert.Equal(
            (IntegrityOutcome.Verified, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "ClientId" = {database.DemoClientId}"""), (long?)null),
            (check.Outcome, check.RecordsChecked, check.FailedSeq));
        Assert.Equal(check.RecordsChecked, check.HeadSeq);
        Assert.Equal(1L, await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "AuditIntegrityChecks" WHERE "Id" = {check.Id} AND "Outcome" = 'Verified' AND "RunBy" = {database.DemoUserId}"""));
    }

    [DatabaseFact]
    public async Task TheIntegrityCheck_FindsARowChangedBehindTheTrigger_AndPassesAgainOnceItIsPutBack()
    {
        var id = await RescheduledRequestAsync(Tuesday(4));
        Assert.Equal(IntegrityOutcome.Verified, (await VerifyAsync()).Outcome);

        var (seq, original) = (
            await database.ScalarAsync<long>($"""SELECT "ChainSeq" FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" = 'approval.approved'"""),
            await database.ScalarAsync<string>($"""SELECT "SearchText" FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" = 'approval.approved'"""));
        var row = $"""WHERE "ClientId" = {database.DemoClientId} AND "ChainSeq" = {seq}""";
        try
        {
            // Only an owner can do this: switch the trigger off and change a row.
            Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
                ALTER TABLE "MedicalRequestEvents" DISABLE TRIGGER "TR_MedicalRequestEvents_AppendOnly";
                UPDATE "MedicalRequestEvents" SET "SearchText" = 'rewritten' {row};
                ALTER TABLE "MedicalRequestEvents" ENABLE TRIGGER "TR_MedicalRequestEvents_AppendOnly";
                """));

            var failed = await VerifyAsync();
            Assert.Equal((IntegrityOutcome.Failed, (long?)seq, (IntegrityFailureKind?)IntegrityFailureKind.Changed, seq - 1),
                (failed.Outcome, failed.FailedSeq, failed.FailureKind, failed.HeadSeq));
        }
        finally
        {
            Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
                ALTER TABLE "MedicalRequestEvents" DISABLE TRIGGER "TR_MedicalRequestEvents_AppendOnly";
                UPDATE "MedicalRequestEvents" SET "SearchText" = '{original.Replace("'", "''", StringComparison.Ordinal)}' {row};
                ALTER TABLE "MedicalRequestEvents" ENABLE TRIGGER "TR_MedicalRequestEvents_AppendOnly";
                """));
        }

        Assert.Equal(IntegrityOutcome.Verified, (await VerifyAsync()).Outcome);
    }

    [DatabaseFact]
    public async Task ASecondCheck_WhileOneRuns_IsRefused()
    {
        await using var holder = new Npgsql.NpgsqlConnection(database.OwnerConnectionString);
        await holder.OpenAsync();
        await using (var command = new Npgsql.NpgsqlCommand(
                         $"SELECT pg_advisory_lock({0x56524659}, {database.DemoClientId})", holder))
        {
            await command.ExecuteNonQueryAsync();
        }

        await using var scope = Demo();
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IAuditIntegrityVerifier>().VerifyAsync(database.DemoUserId, CancellationToken.None));
    }

    // ---- Append-only ----

    [DatabaseFact]
    public async Task TheJournalTables_AreAppendOnly_ForTheRuntimeAccount_AndEvenTheOwner()
    {
        await RescheduledRequestAsync(Tuesday(5));
        await VerifyAsync();

        foreach (var table in JournalTables)
        {
            Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString, $"""UPDATE "{table}" SET "ClientId" = "ClientId" """));
            Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString, $"""DELETE FROM "{table}" """));
            Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString, $"""TRUNCATE "{table}" """));
            Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "{table}" SET "ClientId" = "ClientId" """));
            Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""DELETE FROM "{table}" """));
        }
    }

    private sealed class Granted(params string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }
}
