using System.Security.Cryptography;
using System.Text;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ProcessTrackingMigration = ImmunoCare.Infrastructure.Persistence.Migrations.ProcessTrackingData;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Process tracking, Module 2 (medical-request-process-tracking.md, D1, C1, C2): the seeded definitions, the snapshot
/// written at submission and kept when the definition changes, the tab read as the API's runtime account, the roles
/// query, and the backfill over the demo requests in every status, run twice.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ProcessTrackingTests(TestDatabase database) : IAsyncLifetime
{
    private ServiceProvider services = null!;
    private int crewMemberId;
    private int pemePurposeId;
    private int unitId;
    private int pemeServiceId;
    private int pemePackageId;
    private int healthFirstId;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        var demo = database.DemoClientId;
        crewMemberId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "CrewMembers" WHERE "ClientId" = {demo} ORDER BY "Id" LIMIT 1""");
        pemePurposeId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        unitId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "RequestingUnits" WHERE "ClientId" = {demo} AND "Code" = 'HR-MANNING'""");
        pemeServiceId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalServiceTypes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        pemePackageId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "MedicalPackages" WHERE "ClientId" = {demo} AND "Code" = '{StandardServiceCoverage.SeafarerPemePackageCode}'""");
        healthFirstId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "Clinics" WHERE "ClientId" = {demo} AND "Name" = 'HealthFirst Medical Center'""");
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    private AsyncServiceScope Demo(int? userId = null) => TestDatabase.Request(services, database.DemoClientId, userId ?? database.DemoUserId);

    private static DateOnly ManilaToday() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);

    /// <summary>A Thursday far from the days the other tests book, avoiding HealthFirst's holiday closures.</summary>
    private static DateOnly Thursday(int weeks)
    {
        var date = ManilaToday().AddDays(7 * (300 + weeks));
        while (date.DayOfWeek != DayOfWeek.Thursday)
        {
            date = date.AddDays(1);
        }

        return (date.Month, date.Day) is (12, 25) or (12, 30) or (1, 1) ? date.AddDays(7) : date;
    }

    private static byte[] Pdf(string marker) =>
        Encoding.ASCII.GetBytes($"%PDF-1.7\n1 0 obj << /Type /Catalog /Marker ({marker}) >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    private static readonly string[] Required =
    [
        StandardDocumentTypes.RequestFormPemeCode, StandardDocumentTypes.InitialRequirementsChecklistCode,
        StandardDocumentTypes.CrewInformationSheetCode, StandardDocumentTypes.ValidIdPassportCode,
    ];

    /// <summary>A PEME request of the demo user, submitted with its required documents.</summary>
    private async Task<int> SubmittedRequestAsync(int week)
    {
        await using var scope = Demo();
        var provider = scope.ServiceProvider;
        var created = await provider.GetRequiredService<IMedicalRequestDrafts>().CreateAsync(
            new MedicalRequestDraftInput("MedicalService", null, crewMemberId, pemePurposeId, null, "Standard", unitId, ManilaToday().AddDays(2500), null),
            CancellationToken.None);
        var coverage = await provider.GetRequiredService<IServiceCoverageDrafts>().UpdateAsync(
            created.Saved!.Id,
            new ServiceCoverageInput(created.Saved.Version, "advance", [pemeServiceId], null, pemePackageId, "CompanyCovered", null),
            CancellationToken.None);
        var schedule = await provider.GetRequiredService<IClinicScheduleDrafts>().UpdateAsync(
            created.Saved.Id, new ClinicScheduleInput(coverage.Saved!.Version, "advance", healthFirstId, Thursday(week), "09:00", null), CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, schedule.Result.Outcome);
        foreach (var code in Required)
        {
            var typeId = await database.ScalarAsync<int>(
                $"""SELECT "Id" FROM "DocumentTypes" WHERE "ClientId" = {database.DemoClientId} AND "Code" = '{code}'""");
            var uploaded = await provider.GetRequiredService<IMedicalRequestAttachments>().UploadAsync(
                created.Saved.Id, new AttachmentUploadInput(new MemoryStream(Pdf($"{code}-{Guid.NewGuid():N}")), $"{code}.pdf", typeId.ToString(), null),
                CancellationToken.None);
            Assert.Equal(AttachmentOutcome.Saved, uploaded.Outcome);
        }

        var submitted = await provider.GetRequiredService<ISubmitMedicalRequests>().SubmitAsync(
            created.Saved.Id, new SubmitInput(schedule.Result.Saved!.Version, true, "Another test request"), Guid.NewGuid().ToString(), CancellationToken.None);
        Assert.Equal(SubmitOutcome.Submitted, submitted.Outcome);
        return created.Saved.Id;
    }

    private async Task<ProcessTrackingView> TabAsync(int requestId)
    {
        // As the creator with view only, the way the API builds the service (the permissions come from the token there).
        await using var scope = Demo();
        var provider = scope.ServiceProvider;
        var details = new RequestDetailService(
            provider.GetRequiredService<IRequestDetailStore>(), provider.GetRequiredService<IDocumentsTabStore>(),
            provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentUser>(),
            new Granted(Permissions.MedicalRequestsView), provider.GetRequiredService<IFileStorage>(), new SchedulingSettings(), TimeProvider.System,
            provider.GetRequiredService<IProcessTrackingStore>(), provider.GetRequiredService<ISlaPerformanceStore>(), provider.GetRequiredService<ICostCoverageStore>());
        return (await details.GetProcessTrackingAsync(requestId, CancellationToken.None))!;
    }

    private static IReadOnlyList<ProcessTrackingRowView> Rows(ProcessTrackingView tab) =>
        ((ProcessTrackingDetailsSection)tab.Sections.Single(s => s.Type == ProcessTrackingSectionTypes.ProcessTrackingDetails).Data!).Rows;

    private async Task<int> PemeDefinitionAsync() => await database.ScalarAsync<int>(
        $"""SELECT "Id" FROM "ProcessDefinitions" WHERE "ClientId" = {database.DemoClientId} AND "PurposeId" = {pemePurposeId} AND "IsActive" """);

    [DatabaseFact]
    public async Task EveryClient_HasItsDefaultAndPemeDefinitions_WithTheStandardSteps_FlaggedForReview()
    {
        foreach (var client in new[] { database.DemoClientId, database.NewClientId })
        {
            Assert.Equal("default,PEME", await database.ScalarAsync<string>($"""
                SELECT string_agg(COALESCE(p."Code", 'default'), ',' ORDER BY p."Code" NULLS FIRST)
                FROM "ProcessDefinitions" d LEFT JOIN "MedicalRequestPurposes" p ON p."Id" = d."PurposeId"
                WHERE d."ClientId" = {client} AND d."IsActive" AND d."NeedsBusinessReview" AND d."Version" = 1
                """));

            // The migration's fixed values and the start-up sync's are the code's (D1).
            Assert.Equal(2L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "ProcessDefinitions" WHERE "ClientId" = {client}"""));
            var ids = (await database.ScalarAsync<string>(
                $"""SELECT string_agg("Id"::text, ',' ORDER BY "Id") FROM "ProcessDefinitions" WHERE "ClientId" = {client}""")).Split(',');
            foreach (var definitionId in ids)
            {
                var json = await database.ScalarAsync<string>($"""
                    SELECT jsonb_agg(jsonb_build_object(
                               'key', s."Key", 'name', s."Name", 'responsibleRole', s."ResponsibleRole",
                               'targetWorkingDays', s."TargetWorkingDays", 'description', s."Description", 'startsWhen', s."StartsWhen")
                           ORDER BY s."SortOrder")::text
                    FROM "ProcessDefinitionSteps" s WHERE s."ProcessDefinitionId" = {definitionId}
                    """);
                Assert.Equal(StandardProcessDefinition.Steps, ProcessSnapshotJson.Read(json));
            }
        }
    }

    [DatabaseFact]
    public async Task Submission_WritesTheSnapshot_AndALaterDefinitionChange_DoesntMoveIt()
    {
        var requestId = await SubmittedRequestAsync(1);
        var definitionId = await PemeDefinitionAsync();

        Assert.Equal($"{definitionId}:1:False", await database.ScalarAsync<string>($"""
            SELECT "ProcessDefinitionId" || ':' || "DefinitionVersion" || ':' || CASE WHEN "Backfilled" THEN 'True' ELSE 'False' END
            FROM "MedicalRequestProcessSnapshots" WHERE "MedicalRequestId" = {requestId}
            """));
        Assert.Equal("Approval", Rows(await TabAsync(requestId))[1].Name);

        try
        {
            Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
                $"""UPDATE "ProcessDefinitionSteps" SET "Name" = 'Approval (changed)' WHERE "ProcessDefinitionId" = {definitionId} AND "Key" = 'approved'"""));

            Assert.Equal("Approval", Rows(await TabAsync(requestId))[1].Name);
            var later = await SubmittedRequestAsync(2);
            Assert.Equal("Approval (changed)", Rows(await TabAsync(later))[1].Name);
        }
        finally
        {
            await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
                $"""UPDATE "ProcessDefinitionSteps" SET "Name" = 'Approval' WHERE "ProcessDefinitionId" = {definitionId} AND "Key" = 'approved'""");
        }
    }

    [DatabaseFact]
    public async Task TheTab_IsReadAsTheRuntimeAccount_WithTheSubmittersRequestingUnit_AndEverySection()
    {
        var requestId = await SubmittedRequestAsync(3);

        var tab = await TabAsync(requestId);

        Assert.Equal(ProcessTrackingSectionTypes.Default, tab.Sections.Select(s => s.Type));
        Assert.All(tab.Sections, s => Assert.False(s.Error));
        var rows = Rows(tab);
        Assert.Equal(
            [ProcessStepStatus.Completed, ProcessStepStatus.InProgress, ProcessStepStatus.Pending, ProcessStepStatus.Pending, ProcessStepStatus.Pending, ProcessStepStatus.Pending],
            rows.Select(r => r.Status));
        Assert.Equal(OwnerKinds.Person, rows[0].Owner.Kind);
        Assert.Equal("HR – Manning & Deployment", rows[0].Owner.Role);
        Assert.Equal("waiting.approved", rows[1].Remark.Key);
    }

    [DatabaseFact]
    public async Task TheRolesQuery_ReturnsEachUsersRoleNames_InOneRead()
    {
        int officer;
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
                new NewUser("DEMO", $"track.{Guid.NewGuid():N}@demo.example", "Track Officer", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)),
                    SystemRoles.MedicalOfficer),
                CancellationToken.None);
            officer = created.UserId!.Value;
        }

        await using var demo = Demo();
        var roles = await demo.ServiceProvider.GetRequiredService<IProcessTrackingStore>()
            .UserRoleNamesAsync([officer, database.DemoUserId, -1], CancellationToken.None);

        Assert.Equal(["Medical Officer"], roles[officer]);
        Assert.Contains("Administrator", roles[database.DemoUserId]);
        Assert.False(roles.ContainsKey(-1));
    }

    [DatabaseFact]
    public async Task TheBackfill_GivesEverySubmittedRequestOneSnapshot_InEveryStatus_AndRunsTwice()
    {
        var submitted = await SubmittedRequestAsync(4);
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""DELETE FROM "MedicalRequestProcessSnapshots" WHERE "MedicalRequestId" = {submitted}"""));

        for (var run = 0; run < 2; run++)
        {
            Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, ProcessTrackingMigration.DefinitionsSql));
            Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, ProcessTrackingMigration.StepsSql));
            Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, ProcessTrackingMigration.BackfillSnapshotsSql));
        }

        // The demo requests (seeded in every status, without snapshots) and the one above: exactly one each; drafts none.
        Assert.Equal(0L, await database.ScalarAsync<long>("""
            SELECT count(*) FROM "MedicalRequests" r
            WHERE r."Stage" <> 'Draft' AND (SELECT count(*) FROM "MedicalRequestProcessSnapshots" s WHERE s."MedicalRequestId" = r."Id") <> 1
            """));
        Assert.Equal(0L, await database.ScalarAsync<long>("""
            SELECT count(*) FROM "MedicalRequestProcessSnapshots" s JOIN "MedicalRequests" r ON r."Id" = s."MedicalRequestId" WHERE r."Stage" = 'Draft'
            """));
        // The demo data seeds Pending Approval, Scheduled, In Progress, For Review and Completed.
        Assert.True(await database.ScalarAsync<long>("""SELECT count(DISTINCT "Stage") FROM "MedicalRequests" WHERE "Stage" <> 'Draft'""") >= 5);

        Assert.True(await database.ScalarAsync<bool>($"""SELECT "Backfilled" FROM "MedicalRequestProcessSnapshots" WHERE "MedicalRequestId" = {submitted}"""));
        var json = await database.ScalarAsync<string>($"""SELECT "Steps"::text FROM "MedicalRequestProcessSnapshots" WHERE "MedicalRequestId" = {submitted}""");
        Assert.Equal(StandardProcessDefinition.Steps, ProcessSnapshotJson.Read(json));
        Assert.Equal(await PemeDefinitionAsync(), await database.ScalarAsync<int>(
            $"""SELECT "ProcessDefinitionId" FROM "MedicalRequestProcessSnapshots" WHERE "MedicalRequestId" = {submitted}"""));
    }

    [DatabaseFact]
    public async Task TheDatabase_RefusesASecondActiveDefinition_AndABadTarget()
    {
        var definitionId = await PemeDefinitionAsync();

        Assert.Equal("23505", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            INSERT INTO "ProcessDefinitions" ("ClientId", "PurposeId", "Version", "IsActive", "NeedsBusinessReview", "CreatedAt")
            VALUES ({database.DemoClientId}, {pemePurposeId}, 2, TRUE, TRUE, now())
            """));
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "ProcessDefinitionSteps" SET "TargetWorkingDays" = 0.3 WHERE "ProcessDefinitionId" = {definitionId} AND "Key" = 'created'"""));
    }

    private sealed class Granted(params string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }
}
