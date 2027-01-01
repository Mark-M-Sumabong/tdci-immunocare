using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Clinics;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using CostMigration = ImmunoCare.Infrastructure.Persistence.Migrations.CostCoverage;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// The Cost &amp; Coverage tab, Modules 2 and 3 (medical-request-cost-tab.md, C1–C3, C3.1, C5, C6, Q8, E2–E4): the demo seed, the
/// estimate written by Submit, Approve and a Reschedule to another clinic, as the API's runtime account; the tables'
/// constraints; the backfill run twice; and an action rolled back when its estimate can't be written.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class CostCoverageTests(TestDatabase database) : IAsyncLifetime
{
    private const string CheckViolation = "23514";
    private const string UniqueViolation = "23505";

    private ServiceProvider services = null!;
    private int crewMemberId;
    private int pemePurposeId;
    private int unitId;
    private int pemeServiceId;
    private int pemePackageId;
    private int healthFirstId;
    private int metroHealthId;
    private int medicalOfficerId;
    private int schedulerId;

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
        healthFirstId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "Clinics" WHERE "ClientId" = {demo} AND "Name" = 'HealthFirst Medical Center'""");
        metroHealthId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "Clinics" WHERE "ClientId" = {demo} AND "Name" = 'MetroHealth Diagnostic Center'""");
        medicalOfficerId = await UserAsync(SystemRoles.MedicalOfficer);
        schedulerId = await UserAsync(SystemRoles.CrewingOfficer);
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    private async Task<int> UserAsync(string role)
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser("DEMO", $"cost.{role.ToLowerInvariant()}.{Guid.NewGuid():N}@demo.example", $"Cost {role}",
                Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private AsyncServiceScope Demo(int? userId = null) => TestDatabase.Request(services, database.DemoClientId, userId ?? database.DemoUserId);

    private static DateOnly ManilaToday() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);

    /// <summary>A Wednesday well after the days the other tests book, avoiding the clinics' holiday closures.</summary>
    private static DateOnly Wednesday(int weeks)
    {
        var date = ManilaToday().AddDays(7 * (90 + weeks));
        while (date.DayOfWeek != DayOfWeek.Wednesday)
        {
            date = date.AddDays(1);
        }

        return (date.Month, date.Day) is (12, 25) or (12, 30) or (1, 1) ? date.AddDays(7) : date;
    }

    private static byte[] Pdf(string marker) =>
        Encoding.ASCII.GetBytes($"%PDF-1.7\n1 0 obj << /Type /Catalog /Marker ({marker}) >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    private async Task<int> TypeIdAsync(string code) =>
        await database.ScalarAsync<int>($"""SELECT "Id" FROM "DocumentTypes" WHERE "ClientId" = {database.DemoClientId} AND "Code" = '{code}'""");

    /// <summary>A request of the demo user, submitted: PEME at HealthFirst, with the given coverage.</summary>
    private async Task<int> SubmittedRequestAsync(DateOnly day, string coverage = "CompanyCovered", int? share = null)
    {
        await using var scope = Demo();
        var provider = scope.ServiceProvider;
        var created = await provider.GetRequiredService<IMedicalRequestDrafts>().CreateAsync(
            new MedicalRequestDraftInput("MedicalService", null, crewMemberId, pemePurposeId, null, "Urgent", unitId, ManilaToday().AddDays(900), null),
            CancellationToken.None);
        var coverageSaved = await provider.GetRequiredService<IServiceCoverageDrafts>().UpdateAsync(
            created.Saved!.Id,
            new ServiceCoverageInput(created.Saved.Version, "advance", [pemeServiceId], null, pemePackageId, coverage, share),
            CancellationToken.None);
        var schedule = await provider.GetRequiredService<IClinicScheduleDrafts>().UpdateAsync(
            created.Saved.Id, new ClinicScheduleInput(coverageSaved.Saved!.Version, "advance", healthFirstId, day, "09:00", null), CancellationToken.None);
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
        return created.Saved.Id;
    }

    private RequestDecisionService Decisions(IServiceProvider provider) => new(
        provider.GetRequiredService<IRequestDecisionStore>(), provider.GetRequiredService<ICurrentUser>(),
        new Granted(Permissions.MedicalRequestsApprove), TimeProvider.System);

    private async Task<DecideResult> ApproveAsync(int id)
    {
        await database.VerifyDocumentsAsync(id, medicalOfficerId);
        await using var scope = Demo(medicalOfficerId);
        return await Decisions(scope.ServiceProvider).ApproveAsync(id, new ApproveInput(await VersionAsync(id), null), Guid.NewGuid().ToString(), CancellationToken.None);
    }

    private RequestSchedulingService Scheduling(IServiceProvider provider) => new(
        provider.GetRequiredService<IRequestSchedulingStore>(), provider.GetRequiredService<ICurrentUser>(),
        new Granted(Permissions.MedicalRequestsSchedule, Permissions.MedicalRequestsApprove),
        TimeProvider.System);

    private async Task ConfirmAsync(int id)
    {
        await using var scope = Demo(schedulerId);
        var result = await Scheduling(scope.ServiceProvider)
            .ConfirmAsync(id, new ConfirmScheduleInput(await VersionAsync(id), null, null, "HF-PEME-COST", null), Guid.NewGuid().ToString(), CancellationToken.None);
        Assert.Equal(ScheduleOutcome.Done, result.Outcome);
    }

    private async Task RescheduleAsync(int id, int clinicId, DateOnly day)
    {
        await using var scope = Demo(schedulerId);
        await scope.ServiceProvider.MoveAppointmentAsync(id, clinicId, day, "09:00", schedulerId);
    }

    private async Task<uint> VersionAsync(int id) =>
        (uint)await database.ScalarAsync<long>($"""SELECT xmin::text::bigint FROM "MedicalRequests" WHERE "Id" = {id}""");

    /// <summary>Each snapshot as "sequence reason total/company/crew unpriced frozen current".</summary>
    private async Task<IReadOnlyList<string>> EstimatesAsync(int id)
    {
        var rows = new List<string>();
        var count = await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id}""");
        for (var sequence = 1; sequence <= count; sequence++)
        {
            rows.Add(await database.ScalarAsync<string>($"""
                SELECT "Sequence" || ' ' || "Reason" || ' ' || "Total" || '/' || "CompanyTotal" || '/' || "CrewTotal" || ' ' || "UnpricedCount"
                    || CASE WHEN "FrozenAt" IS NULL THEN '' ELSE ' frozen' END || CASE WHEN "IsCurrent" THEN ' current' ELSE '' END
                FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id} AND "Sequence" = {sequence}
                """));
        }

        return rows;
    }

    // ---- The seed (C3.1, C5) ----

    [DatabaseFact]
    public async Task TheDemoClient_HasThePemePolicyPricesAndBenchmark_AndTheSeedRunsTwice()
    {
        await using (var scope = Demo())
        {
            var again = await scope.ServiceProvider.GetRequiredService<IDemoCostSeeder>().SeedAsync(CancellationToken.None);
            Assert.Equal((true, 0, 0, 0), (again.DemoClientFound, again.PoliciesAdded, again.PriceItemsAdded, again.BenchmarksAdded));
            Assert.Empty(again.MissingInclusions);
        }

        var demo = database.DemoClientId;
        Assert.Equal("Company Medical (PEME):1:CompanyCovered:10000.00:PHP", await database.ScalarAsync<string>($"""
            SELECT "Name" || ':' || "Version" || ':' || "CoverageType" || ':' || "LimitPerRequest" || ':' || "Currency"
            FROM "CoveragePolicies" WHERE "ClientId" = {demo} AND "PurposeId" = {pemePurposeId} AND "IsActive"
            """));
        Assert.Equal("Company Covered:1:", await database.ScalarAsync<string>($"""
            SELECT "Name" || ':' || "Version" || ':' || coalesce("LimitPerRequest"::text, '')
            FROM "CoveragePolicies" WHERE "ClientId" = {demo} AND "PurposeId" IS NULL
            """));
        Assert.Equal("7500.00-9000.00", await database.ScalarAsync<string>(
            $"""SELECT "MinAmount" || '-' || "MaxAmount" FROM "ClientCostBenchmarks" WHERE "ClientId" = {demo} AND "PurposeId" = {pemePurposeId}"""));

        foreach (var (clinic, prices) in new[] { (healthFirstId, "PEME-BASIC 6500.00, DRUG-ALCOHOL 800.00, SEAFARER-CERT 500.00, DIGITAL-RESULTS 0.00"), (metroHealthId, "PEME-BASIC 7200.00, DRUG-ALCOHOL 900.00, SEAFARER-CERT 500.00, DIGITAL-RESULTS 0.00") })
        {
            Assert.Equal(prices, await database.ScalarAsync<string>($"""
                SELECT string_agg("ItemCode" || ' ' || "Price", ', ' ORDER BY "SortOrder") FROM "ClinicPriceListItems" WHERE "ClinicId" = {clinic}
                """));
        }

        // The bundle covers the six examination inclusions; the other three are priced alone.
        Assert.Equal(6L, await database.ScalarAsync<long>($"""
            SELECT count(*) FROM "ClinicPriceListItemInclusions" c JOIN "ClinicPriceListItems" i ON i."Id" = c."PriceListItemId"
            WHERE i."ClinicId" = {healthFirstId} AND i."ItemCode" = 'PEME-BASIC'
            """));
        Assert.Equal(0L, await database.ScalarAsync<long>($"""
            SELECT count(*) FROM "ClinicPriceListItems" i JOIN "Clinics" c ON c."Id" = i."ClinicId" WHERE c."Name" = 'WellCare Family Medical Clinic'
            """));
    }

    [DatabaseFact]
    public async Task ThePolicyNamesMigration_NamesUnnamedPolicies_AndRunsTwice()
    {
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, CostMigration.PolicyNamesSql));
        Assert.Equal(0L, await database.ScalarAsync<long>("""SELECT count(*) FROM "CoveragePolicies" WHERE btrim("Name") = '' """));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString,
            $"""UPDATE "CoveragePolicies" SET "Name" = ' ' WHERE "ClientId" = {database.DemoClientId}"""));
    }

    // ---- The snapshots (C2, E3) ----

    [DatabaseFact]
    public async Task Submit_TakesTheFirstEstimate_AndApprove_RePricesAndFreezesIt()
    {
        var id = await SubmittedRequestAsync(Wednesday(1));

        Assert.Equal(["1 Submitted 7800.00/7800.00/0.00 0 current"], await EstimatesAsync(id));
        Assert.Equal("Company Medical (PEME):1:10000.00:HealthFirst Medical Center", await database.ScalarAsync<string>($"""
            SELECT "PolicyName" || ':' || "PolicyVersion" || ':' || "LimitPerRequest" || ':' || "ClinicName"
            FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id}
            """));
        Assert.Equal("1 PEME-BASIC 6500.00 f, 2 DRUG-ALCOHOL 800.00 t, 3 SEAFARER-CERT 500.00 f, 4 DIGITAL-RESULTS 0.00 f", await database.ScalarAsync<string>($"""
            SELECT string_agg(i."Position" || ' ' || i."ItemCode" || ' ' || i."Price" || ' ' || CASE WHEN i."IsConditional" THEN 't' ELSE 'f' END, ', ' ORDER BY i."Position")
            FROM "MedicalRequestCostEstimateItems" i JOIN "MedicalRequestCostEstimates" e ON e."Id" = i."EstimateId" WHERE e."MedicalRequestId" = {id}
            """));

        Assert.Equal(DecideOutcome.Decided, (await ApproveAsync(id)).Outcome);

        Assert.Equal(["1 Submitted 7800.00/7800.00/0.00 0", "2 Approved 7800.00/7800.00/0.00 0 frozen current"], await EstimatesAsync(id));
        Assert.Equal(medicalOfficerId, await database.ScalarAsync<int>(
            $"""SELECT "TakenBy" FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id} AND "Sequence" = 2"""));
    }

    /// <summary>A price changed in Clinic Management (docs/architecture/clinic-management.md, section 3.4).</summary>
    [DatabaseFact]
    public async Task ANewClinicPrice_LeavesAnApprovedEstimate_AndCountsFromItsFirstDay()
    {
        var approved = await SubmittedRequestAsync(Wednesday(10));
        Assert.Equal(DecideOutcome.Decided, (await ApproveAsync(approved)).Outcome);
        var before = await EstimatesAsync(approved);
        var item = await database.ScalarAsync<int>($"""SELECT "Id" FROM "ClinicPriceListItems" WHERE "ClinicId" = {healthFirstId} AND "ItemCode" = 'DRUG-ALCOHOL' AND "EffectiveTo" IS NULL""");
        try
        {
            await using (var scope = Demo(medicalOfficerId))
            {
                var provider = scope.ServiceProvider;
                var version = uint.Parse(await database.ScalarAsync<string>($"""SELECT xmin::text FROM "Clinics" WHERE "Id" = {healthFirstId}"""));
                var changed = await new ClinicChangeService(
                        provider.GetRequiredService<IClinicChangeStore>(), provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentUser>(), TimeProvider.System)
                    .ChangePriceAsync(healthFirstId, item, new ClinicPriceVersionInput("900", ManilaToday(), version), Guid.NewGuid().ToString(), CancellationToken.None);
                Assert.Equal(ClinicChangeOutcome.Done, changed.Outcome);
            }

            Assert.Equal(before, await EstimatesAsync(approved));
            Assert.Equal(["1 Submitted 7900.00/7900.00/0.00 0 current"], await EstimatesAsync(await SubmittedRequestAsync(Wednesday(11))));
        }
        finally
        {
            // The other tests share this clinic, and the demo seeder leaves one alone that a person changed.
            await database.ScalarAsync<long>($"""
                WITH gone AS (DELETE FROM "ClinicPriceListItems" WHERE "ClinicId" = {healthFirstId} AND "ItemCode" = 'DRUG-ALCOHOL' AND "Id" <> {item} RETURNING 1)
                SELECT count(*) FROM gone
                """);
            await database.ScalarAsync<int>($"""UPDATE "ClinicPriceListItems" SET "EffectiveTo" = NULL WHERE "Id" = {item} RETURNING "Id" """);
            await database.ScalarAsync<int>($"""UPDATE "Clinics" SET "ModifiedBy" = NULL WHERE "Id" = {healthFirstId} RETURNING "Id" """);
        }
    }

    [DatabaseFact]
    public async Task PartialCoverage_IsSplitPerRow()
    {
        var id = await SubmittedRequestAsync(Wednesday(2), "PartiallyCovered", 75);

        // 6500 × 75% = 4875.00, 800 → 600.00, 500 → 375.00, 0 → 0.00.
        Assert.Equal(["1 Submitted 7800.00/5850.00/1950.00 0 current"], await EstimatesAsync(id));
        Assert.Equal(75, await database.ScalarAsync<int>($"""SELECT "CompanySharePercent" FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id}"""));
    }

    [DatabaseFact]
    public async Task ARescheduleToAnotherClinic_RePricesThere_AndTheSameClinicChangesNothing()
    {
        var day = Wednesday(3);
        var id = await SubmittedRequestAsync(day);
        Assert.Equal(DecideOutcome.Decided, (await ApproveAsync(id)).Outcome);
        await ConfirmAsync(id);

        await RescheduleAsync(id, healthFirstId, day.AddDays(7));
        Assert.Equal(2, (await EstimatesAsync(id)).Count);

        await RescheduleAsync(id, metroHealthId, day.AddDays(14));
        Assert.Equal(
            ["1 Submitted 7800.00/7800.00/0.00 0", "2 Approved 7800.00/7800.00/0.00 0 frozen", "3 ClinicChanged 8600.00/8600.00/0.00 0 frozen current"],
            await EstimatesAsync(id));
        Assert.Equal(("MetroHealth Diagnostic Center", schedulerId), (
            await database.ScalarAsync<string>($"""SELECT "ClinicName" FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id} AND "IsCurrent" """),
            await database.ScalarAsync<int>($"""SELECT "TakenBy" FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id} AND "IsCurrent" """)));
    }

    [DatabaseFact]
    public async Task ARejection_LeavesTheEstimateAsItWas()
    {
        var id = await SubmittedRequestAsync(Wednesday(4));
        await using (var scope = Demo(medicalOfficerId))
        {
            var rejected = await Decisions(scope.ServiceProvider)
                .RejectAsync(id, new RejectInput(await VersionAsync(id), "Not needed."), Guid.NewGuid().ToString(), CancellationToken.None);
            Assert.Equal(DecideOutcome.Decided, rejected.Outcome);
        }

        Assert.Equal(["1 Submitted 7800.00/7800.00/0.00 0 current"], await EstimatesAsync(id));
    }

    [DatabaseFact]
    public async Task AnApproval_WhoseEstimateCantBeWritten_IsRolledBack()
    {
        var id = await SubmittedRequestAsync(Wednesday(5));
        await database.VerifyDocumentsAsync(id, medicalOfficerId);
        var version = await VersionAsync(id);

        // A second snapshot already there (it can't be, outside this test): the approval's own insert then fails.
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            INSERT INTO "MedicalRequestCostEstimates" ("ClientId", "MedicalRequestId", "Sequence", "Reason", "TakenAt", "PricedOn", "CoverageOverriddenFromPolicy",
                "Currency", "Total", "CompanyTotal", "CrewTotal", "UnpricedCount", "IsCurrent", "CreatedAt")
            SELECT "ClientId", "Id", 2, 'Approved', now(), current_date, FALSE, 'PHP', 0, 0, 0, 0, FALSE, now() FROM "MedicalRequests" WHERE "Id" = {id}
            """));

        await using (var scope = Demo(medicalOfficerId))
        {
            await Assert.ThrowsAnyAsync<DbUpdateException>(() =>
                Decisions(scope.ServiceProvider).ApproveAsync(id, new ApproveInput(version, null), Guid.NewGuid().ToString(), CancellationToken.None));
        }

        Assert.Equal("PendingApproval", await database.ScalarAsync<string>($"""SELECT "Stage" FROM "MedicalRequests" WHERE "Id" = {id}"""));
        Assert.Equal(version, await VersionAsync(id));
        Assert.Equal(0L, await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id} AND "ToStatus" = 'Approved'"""));
        Assert.Equal("1 Submitted 7800.00/7800.00/0.00 0 current", (await EstimatesAsync(id))[0]);
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""DELETE FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id} AND "Sequence" = 2"""));
    }

    // ---- The backfill (Q8) ----

    private async Task<CostBackfillResult> BackfillAsync()
    {
        // Without a current client, as at start-up.
        await using var scope = TestDatabase.Request(services, null);
        return await scope.ServiceProvider.GetRequiredService<ICostEstimateBackfill>().RunAsync(CancellationToken.None);
    }

    [DatabaseFact]
    public async Task TheBackfill_PricesRequestsWithoutAnEstimate_FrozenAtTheirApproval_AndRunsTwice()
    {
        var pending = await SubmittedRequestAsync(Wednesday(6));
        var approved = await SubmittedRequestAsync(Wednesday(7));
        Assert.Equal(DecideOutcome.Decided, (await ApproveAsync(approved)).Outcome);

        // As if both were submitted before this feature.
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            DELETE FROM "MedicalRequestCostEstimateItems" i USING "MedicalRequestCostEstimates" e
            WHERE e."Id" = i."EstimateId" AND e."MedicalRequestId" IN ({pending}, {approved});
            DELETE FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" IN ({pending}, {approved});
            """));

        var first = await BackfillAsync();
        Assert.True(first.Added >= 2);
        Assert.Equal(["1 Backfilled 7800.00/7800.00/0.00 0 current"], await EstimatesAsync(pending));
        Assert.Equal(["1 Backfilled 7800.00/7800.00/0.00 0 frozen current"], await EstimatesAsync(approved));
        Assert.True(await database.ScalarAsync<bool>($"""
            SELECT e."FrozenAt" = h."ChangedAt" AND e."TakenAt" = h."ChangedAt" AND e."TakenBy" IS NULL
            FROM "MedicalRequestCostEstimates" e JOIN "MedicalRequestStatusHistory" h ON h."MedicalRequestId" = e."MedicalRequestId" AND h."ToStatus" = 'Approved'
            WHERE e."MedicalRequestId" = {approved}
            """));

        Assert.Equal(new CostBackfillResult(0, first.WithoutPackage), await BackfillAsync());

        // Every submitted request with a package has exactly one current estimate; drafts have none.
        Assert.Equal(0L, await database.ScalarAsync<long>("""
            SELECT count(*) FROM "MedicalRequests" r
            WHERE r."Stage" <> 'Draft' AND r."PackageId" IS NOT NULL
              AND (SELECT count(*) FROM "MedicalRequestCostEstimates" e WHERE e."MedicalRequestId" = r."Id" AND e."IsCurrent") <> 1
            """));
        Assert.Equal(0L, await database.ScalarAsync<long>("""
            SELECT count(*) FROM "MedicalRequestCostEstimates" e JOIN "MedicalRequests" r ON r."Id" = e."MedicalRequestId" WHERE r."Stage" = 'Draft'
            """));
    }

    // ---- The constraints (C1, C4) ----

    [DatabaseFact]
    public async Task TheTables_RefuseAmountsThatDontAddUp_ASecondCurrentEstimate_AndOverlappingOpenPrices()
    {
        var id = await SubmittedRequestAsync(Wednesday(8));
        var rt = database.RuntimeConnectionString;
        var estimateId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id}""");
        string Estimate(int sequence, string totals = "100, 60, 40", string current = "FALSE", string currency = "'PHP'") => $"""
            INSERT INTO "MedicalRequestCostEstimates" ("ClientId", "MedicalRequestId", "Sequence", "Reason", "TakenAt", "PricedOn", "CoverageOverriddenFromPolicy",
                "Currency", "Total", "CompanyTotal", "CrewTotal", "UnpricedCount", "IsCurrent", "CreatedAt")
            VALUES ({database.DemoClientId}, {id}, {sequence}, 'Approved', now(), current_date, FALSE, {currency}, {totals}, 0, {current}, now())
            """;

        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, Estimate(5, totals: "100, 60, 50")));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, Estimate(5, totals: "100, 110, -10")));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, Estimate(5, currency: "'php'")));
        Assert.Equal(UniqueViolation, await TestDatabase.TryExecuteAsync(rt, Estimate(5, current: "TRUE")));
        Assert.Equal(UniqueViolation, await TestDatabase.TryExecuteAsync(rt, Estimate(1)));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, $"""
            UPDATE "MedicalRequestCostEstimateItems" SET "CrewAmount" = "CrewAmount" + 1 WHERE "EstimateId" = {estimateId} AND "Position" = 1
            """));

        string Price(string code, string price = "100", string from = "2026-01-01", string to = "NULL", int version = 9, string kind = "'Inclusion'", string inclusion = "i.\"Id\"") => $"""
            INSERT INTO "ClinicPriceListItems" ("ClientId", "ClinicId", "ItemCode", "ItemName", "Kind", "PackageId", "InclusionId", "Price", "Currency",
                "EffectiveFrom", "EffectiveTo", "Version", "SortOrder", "CreatedAt")
            SELECT {database.DemoClientId}, {healthFirstId}, '{code}', 'Test', {kind}, {pemePackageId}, {inclusion}, {price}, 'PHP',
                DATE '{from}', {to}, {version}, 99, now()
            FROM "MedicalPackageInclusions" i WHERE i."PackageId" = {pemePackageId} AND i."Name" LIKE 'ECG%'
            """;

        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, Price("T-NEG", price: "-1")));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, Price("T-DATES", to: "DATE '2026-01-01'")));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, Price("T-KIND", kind: "'Bundle'")));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, Price("T-KIND", inclusion: "NULL")));
        // Another open version of an item code that has one, and a version number used twice.
        Assert.Equal(UniqueViolation, await TestDatabase.TryExecuteAsync(rt, Price("DRUG-ALCOHOL", from: "2027-01-01")));
        Assert.Equal(UniqueViolation, await TestDatabase.TryExecuteAsync(rt, Price("DRUG-ALCOHOL", from: "2027-01-01", to: "DATE '2027-06-01'", version: 1)));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, $"""
            UPDATE "ClientCostBenchmarks" SET "MinAmount" = "MaxAmount" + 1 WHERE "ClientId" = {database.DemoClientId}
            """));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, $"""
            UPDATE "CoveragePolicies" SET "LimitPerRequest" = -1 WHERE "ClientId" = {database.DemoClientId}
            """));
    }

    [DatabaseFact]
    public async Task MoneyColumns_AreNumeric18Comma2_NeverFloatingPoint()
    {
        Assert.Equal(0L, await database.ScalarAsync<long>("""
            SELECT count(*) FROM information_schema.columns
            WHERE table_name IN ('ClinicPriceListItems', 'MedicalRequestCostEstimates', 'MedicalRequestCostEstimateItems', 'ClientCostBenchmarks', 'CoveragePolicies')
              AND data_type IN ('real', 'double precision', 'money')
            """));
        Assert.Equal(11L, await database.ScalarAsync<long>("""
            SELECT count(*) FROM information_schema.columns
            WHERE table_name IN ('ClinicPriceListItems', 'MedicalRequestCostEstimates', 'MedicalRequestCostEstimateItems', 'ClientCostBenchmarks', 'CoveragePolicies')
              AND data_type = 'numeric' AND numeric_precision = 18 AND numeric_scale = 2
            """));
        Assert.Equal(
            string.Join(",", new[] { "ClientCostBenchmarks", "ClinicPriceListItems", "CoveragePolicies", "MedicalRequestCostEstimates" }),
            await database.ScalarAsync<string>("""
                SELECT string_agg(table_name, ',' ORDER BY table_name) FROM information_schema.columns
                WHERE column_name = 'Currency' AND data_type = 'character' AND character_maximum_length = 3
                  AND table_name IN ('ClinicPriceListItems', 'MedicalRequestCostEstimates', 'MedicalRequestCostEstimateItems', 'ClientCostBenchmarks', 'CoveragePolicies')
                """));
    }

    // ---- The tab (Module 3, section 17.3) ----

    private static RequestDetailService Details(IServiceProvider provider, params string[] granted) => new(
        provider.GetRequiredService<IRequestDetailStore>(), provider.GetRequiredService<IDocumentsTabStore>(),
        provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentUser>(),
        new Granted(granted), provider.GetRequiredService<IFileStorage>(), new SchedulingSettings(), TimeProvider.System,
        provider.GetRequiredService<IProcessTrackingStore>(), provider.GetRequiredService<ISlaPerformanceStore>(), provider.GetRequiredService<ICostCoverageStore>());

    /// <summary>What only the cost tab may carry: the request's amounts, the policy's name and limit, and the money fields.</summary>
    private static readonly string[] CostMarkers =
        ["7800.00", "5850.00", "1950.00", "6500.00", "10000.00", "Company Medical (PEME)", "\"limitPerRequest\"", "\"amount\"", "\"companyTotal\""];

    [DatabaseFact]
    public async Task TheCostTab_IsTheStoredSnapshot_AndNoOtherTabCarriesAnAmount()
    {
        var id = await SubmittedRequestAsync(Wednesday(9), "PartiallyCovered", 75);
        Assert.Equal(DecideOutcome.Decided, (await ApproveAsync(id)).Outcome);

        await using var scope = Demo();
        var provider = scope.ServiceProvider;
        var withCost = Details(provider, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewCost, Permissions.MedicalRequestsViewSlaAnalytics);

        var tab = (await withCost.GetCostCoverageAsync(id, CancellationToken.None))!.Tab!;
        Assert.All(tab.Sections, s => Assert.False(s.Error));
        var overview = Assert.IsType<CostOverviewSection>(tab.Sections[0].Data);
        Assert.Equal(("7800.00", "5850.00", "1950.00", "75.0"), (overview.Estimated.Amount, overview.Company.Amount, overview.Crew.Amount, overview.CompanyPercent));
        var coverage = Assert.IsType<CoverageDetailsSection>(tab.Sections[1].Data);
        Assert.Equal(("Company Medical (PEME)", "10000.00", "4150.00", CoverageStatus.PartiallyCovered),
            (coverage.Policy!.Name, coverage.LimitPerRequest!.Amount, coverage.RemainingLimit!.Amount, coverage.Status));
        var breakdown = Assert.IsType<CostBreakdownSection>(tab.Sections[2].Data);
        Assert.Equal(["4875.00", "600.00", "375.00", "0.00"], breakdown.Rows.Select(r => r.Company.Amount));
        Assert.Contains(Assert.IsType<CostInsightsSection>(tab.Sections[^1].Data).Items, i => i.Key == "within-benchmark");

        // Every other answer, for a viewer with and without ViewCost (C6): never an amount, limit or policy name.
        foreach (var details in new[] { withCost, Details(provider, Permissions.MedicalRequestsCreate) })
        {
            object?[] others =
            [
                await details.GetAsync(id, CancellationToken.None),
                await details.GetOverviewAsync(id, CancellationToken.None),
                await details.GetRequestDetailsAsync(id, CancellationToken.None),
                await details.GetDocumentsAsync(id, history: true, CancellationToken.None),
                await details.GetProcessTrackingAsync(id, CancellationToken.None),
                await details.GetSlaAsync(id, CancellationToken.None),
            ];
            Assert.All(others, Assert.NotNull);
            var text = string.Join("\n", others.Select(o => JsonSerializer.Serialize(o, o!.GetType(), JsonSerializerOptions.Web)));
            Assert.All(CostMarkers, marker => Assert.DoesNotContain(marker, text, StringComparison.Ordinal));
        }

        Assert.Equal(CostCoverageOutcome.Refusal, await Details(provider, Permissions.MedicalRequestsCreate).GetCostCoverageAsync(id, CancellationToken.None));
    }

    [DatabaseFact]
    public async Task TheCostReads_AreScopedToTheCurrentClient()
    {
        var id = await SubmittedRequestAsync(Wednesday(10));
        var purpose = pemePurposeId;

        await using (var ours = Demo())
        {
            var store = ours.ServiceProvider.GetRequiredService<ICostCoverageStore>();
            Assert.Single(await store.EstimatesAsync(id, CancellationToken.None));
            Assert.Equal(new CostBenchmarkRange(7500m, 9000m), await store.BenchmarkAsync(purpose, Currencies.Php, CancellationToken.None));
            Assert.Null(await store.BenchmarkAsync(purpose, "USD", CancellationToken.None));
        }

        await using var theirs = TestDatabase.Request(services, database.NewClientId);
        var other = theirs.ServiceProvider.GetRequiredService<ICostCoverageStore>();
        Assert.Empty(await other.EstimatesAsync(id, CancellationToken.None));
        Assert.Null(await other.BenchmarkAsync(purpose, Currencies.Php, CancellationToken.None));
    }

    private sealed class Granted(params string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }
}
