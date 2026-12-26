using System.Globalization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Application.Tracking;
using Microsoft.Extensions.DependencyInjection;
using SlaDataMigration = ImmunoCare.Infrastructure.Persistence.Migrations.SlaPerformanceData;
using SlaWeekendStopsMigration = ImmunoCare.Infrastructure.Persistence.Migrations.SlaWeekendStops;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// The SLA &amp; Performance tab, Module 2 (medical-request-sla-tab.md, S5, S12, C2, C7): the seeded settings, the
/// start-up backfill over the demo requests in every status (run twice, the same numbers as the strip), the company
/// figures read as the API's runtime account against the same sums in SQL, and another client's figures kept apart.
/// The writes in Finalize, Reject and Cancel are checked in their own tests.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class SlaPerformanceTests(TestDatabase database) : IAsyncLifetime
{
    private ServiceProvider services = null!;

    public Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    private AsyncServiceScope As(int clientId) => TestDatabase.Request(services, clientId, database.DemoUserId);

    private async Task<SlaBackfillResult> BackfillAsync()
    {
        // Without a current client, as at start-up.
        await using var scope = TestDatabase.Request(services, null);
        return await scope.ServiceProvider.GetRequiredService<ISlaOutcomeBackfill>().RunAsync(CancellationToken.None);
    }

    private const string EndedWithoutOutcome = """
        SELECT count(*) FROM "MedicalRequests" r
        WHERE r."Stage" IN ('Completed', 'Rejected', 'Cancelled')
          AND NOT EXISTS (SELECT 1 FROM "MedicalRequestSlaOutcomes" o WHERE o."MedicalRequestId" = r."Id")
        """;

    [DatabaseFact]
    public async Task EveryClient_HasTheSettings_FlaggedForReview_AndTheMigrationRunsTwice()
    {
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, SlaDataMigration.SettingsSql));

        var defaults = SlaPerformanceSettings.Default;
        var expected = string.Create(CultureInfo.InvariantCulture, $"{defaults.RiskSlackDays:0.0}:{defaults.MedianMinimumSamples}:{defaults.MinimumSampleSize}:True");
        foreach (var client in new[] { database.DemoClientId, database.NewClientId })
        {
            Assert.Equal(expected, await database.ScalarAsync<string>($"""
                SELECT "RiskSlackDays" || ':' || "MedianMinimumSamples" || ':' || "MinimumSampleSize" || ':' || CASE WHEN "NeedsBusinessReview" THEN 'True' ELSE 'False' END
                FROM "ClientSlaSettings" WHERE "ClientId" = {client}
                """));

            await using var scope = As(client);
            Assert.Equal(defaults, await scope.ServiceProvider.GetRequiredService<ISlaPerformanceStore>().SettingsAsync(CancellationToken.None));
        }

        Assert.Equal(1L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "ClientSlaSettings" WHERE "ClientId" = {database.DemoClientId}"""));
    }

    [DatabaseFact]
    public async Task TheBackfill_GivesEveryEndedRequestOneOutcome_WithTheStripsSla_AndRunsTwice()
    {
        var first = await BackfillAsync();
        Assert.Equal(first.Skipped, await database.ScalarAsync<long>(EndedWithoutOutcome));

        var second = await BackfillAsync();
        Assert.Equal(new SlaBackfillResult(0, first.Skipped), second);

        // The demo data's ended requests are Completed (the other tests add Rejected and Cancelled ones); each row's
        // outcome is its request's status, and only Completed rows carry a result.
        Assert.True(await database.ScalarAsync<long>($"""
            SELECT count(*) FROM "MedicalRequestSlaOutcomes" WHERE "ClientId" = {database.DemoClientId} AND "Backfilled" AND "Outcome" = 'Completed'
            """) > 0);
        Assert.Equal(0L, await database.ScalarAsync<long>("""
            SELECT count(*) FROM "MedicalRequestSlaOutcomes" WHERE "Outcome" <> 'Completed' AND "SlaResult" IS NOT NULL
            """));
        Assert.Equal(0L, await database.ScalarAsync<long>("""
            SELECT count(*) FROM "MedicalRequestSlaOutcomes" o JOIN "MedicalRequests" r ON r."Id" = o."MedicalRequestId"
            WHERE o."Outcome"::text <> r."Stage"::text
            """));

        // A backfilled Completed request: the same status and Time Elapsed as the page's summary strip.
        var id = await database.ScalarAsync<int>($"""
            SELECT "MedicalRequestId" FROM "MedicalRequestSlaOutcomes"
            WHERE "ClientId" = {database.DemoClientId} AND "Backfilled" AND "Outcome" = 'Completed' AND "SlaResult" IS NOT NULL
            ORDER BY "MedicalRequestId" LIMIT 1
            """);
        await using var scope = As(database.DemoClientId);
        var provider = scope.ServiceProvider;
        var data = (await provider.GetRequiredService<IRequestDetailStore>().FindAsync(id, new RequestScopeViewer(database.DemoUserId, true, false, false, []), CancellationToken.None))!;
        var calendar = await provider.GetRequiredService<IWorkingCalendars>().GetAsync(CancellationToken.None);
        var endedAt = await database.ScalarAsync<DateTime>($"""SELECT "EndedAt" FROM "MedicalRequestSlaOutcomes" WHERE "MedicalRequestId" = {id}""");
        var sla = RequestDetailBuilder.Sla(data, calendar, new DateTimeOffset(DateTime.SpecifyKind(endedAt, DateTimeKind.Utc)));
        Assert.Equal(string.Create(CultureInfo.InvariantCulture, $"{sla.Status}:{sla.ElapsedDays:0.0000}"), await database.ScalarAsync<string>(
            $"""SELECT "SlaResult" || ':' || "SlaDays" FROM "MedicalRequestSlaOutcomes" WHERE "MedicalRequestId" = {id}"""));
    }

    [DatabaseFact]
    public async Task TheWeekendStopsMigration_RemovesOnlyRowsTheRuleChangeCanAffect_AndTheBackfillWritesThemAgain()
    {
        await BackfillAsync();
        var id = await database.ScalarAsync<int>($"""
            SELECT "MedicalRequestId" FROM "MedicalRequestSlaOutcomes"
            WHERE "ClientId" = {database.DemoClientId} AND "Outcome" = 'Completed' AND "SlaResult" = 'Met'
            ORDER BY "MedicalRequestId" LIMIT 1
            """);
        var row = $"""SELECT "SlaResult" || ':' || "SlaDays" FROM "MedicalRequestSlaOutcomes" WHERE "MedicalRequestId" = {id}""";
        var expected = await database.ScalarAsync<string>(row);

        // A row as the old rule wrote a weekend stop: Breached, with exactly the target in SLA days.
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            UPDATE "MedicalRequestSlaOutcomes" SET "SlaResult" = 'Breached', "SlaDays" = "TargetWorkingDays" WHERE "MedicalRequestId" = {id}
            """));
        var others = await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestSlaOutcomes" WHERE "MedicalRequestId" <> {id}""");

        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, SlaWeekendStopsMigration.RemoveSql));

        Assert.Equal(0L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestSlaOutcomes" WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal(0L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestStepDurations" WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal(others, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestSlaOutcomes" WHERE "MedicalRequestId" <> {id}"""));

        // Written again with the current calculation; running the migration again then removes nothing it shouldn't.
        Assert.True((await BackfillAsync()).Added >= 1);
        Assert.Equal(expected, await database.ScalarAsync<string>(row));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, SlaWeekendStopsMigration.RemoveSql));
        Assert.Equal(expected, await database.ScalarAsync<string>(row));
    }

    [DatabaseFact]
    public async Task TheCompanyFigures_AreTheSumsOfTheSessionClientsRows()
    {
        await BackfillAsync();
        var demo = database.DemoClientId;
        var purposeId = await database.ScalarAsync<int>($"""
            SELECT "PurposeId" FROM "MedicalRequestSlaOutcomes" WHERE "ClientId" = {demo} AND "Outcome" = 'Completed'
            GROUP BY "PurposeId" ORDER BY count(*) DESC LIMIT 1
            """);
        var from = new DateOnly(2000, 1, 1);
        var to = new DateOnly(2100, 12, 1);

        await using var scope = As(demo);
        var store = scope.ServiceProvider.GetRequiredService<ISlaPerformanceStore>();

        var totals = await store.TotalsAsync(purposeId, from, to, CancellationToken.None);
        Assert.Equal(await database.ScalarAsync<string>($"""
            SELECT count(*) || ':' || count(*) FILTER (WHERE "SlaResult" = 'Met') || ':' || count(*) FILTER (WHERE "SlaResult" = 'Breached')
            FROM "MedicalRequestSlaOutcomes" WHERE "ClientId" = {demo} AND "PurposeId" = {purposeId} AND "Outcome" = 'Completed' AND "SlaResult" IS NOT NULL
            """), $"{totals.Completed}:{totals.Met}:{totals.Breached}");
        Assert.True(totals.Completed > 0);
        Assert.Equal(await database.ScalarAsync<decimal>($"""
            SELECT round(avg("SlaDays"), 6) FROM "MedicalRequestSlaOutcomes"
            WHERE "ClientId" = {demo} AND "PurposeId" = {purposeId} AND "Outcome" = 'Completed' AND "SlaResult" IS NOT NULL
            """), Math.Round(totals.AverageSlaDays!.Value, 6));

        var months = await store.MonthlyComplianceAsync(purposeId, from, to, CancellationToken.None);
        Assert.Equal(totals.Completed, months.Sum(m => m.Completed));
        Assert.Equal(totals.Met, months.Sum(m => m.Met));
        Assert.Equal(months.OrderBy(m => m.Month).Select(m => m.Month), months.Select(m => m.Month));

        var approval = await store.ApprovalAverageAsync(from, to, CancellationToken.None);
        Assert.Equal(await database.ScalarAsync<long>($"""
            SELECT count("ApprovalDays") FROM "MedicalRequestSlaOutcomes" WHERE "ClientId" = {demo} AND "Outcome" = 'Completed'
            """), approval.Sample);

        var medians = await store.StepMediansAsync(purposeId, from, to, CancellationToken.None);
        foreach (var median in medians)
        {
            Assert.Equal(await database.ScalarAsync<decimal>($"""
                SELECT round(percentile_cont(0.5) WITHIN GROUP (ORDER BY "Days")::numeric, 6) FROM "MedicalRequestStepDurations"
                WHERE "ClientId" = {demo} AND "PurposeId" = {purposeId} AND "StepKey" = '{median.StepKey}'
                """), Math.Round(median.MedianDays, 6));
        }
    }

    [DatabaseFact]
    public async Task AnotherClient_SeesNoneOfTheDemoClientsFigures()
    {
        await BackfillAsync();
        var purposeId = await database.ScalarAsync<int>(
            $"""SELECT "PurposeId" FROM "MedicalRequestSlaOutcomes" WHERE "ClientId" = {database.DemoClientId} AND "Outcome" = 'Completed' LIMIT 1""");
        var clinicId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "Clinics" WHERE "ClientId" = {database.DemoClientId} AND "Name" = 'HealthFirst Medical Center'""");
        var from = new DateOnly(2000, 1, 1);
        var to = new DateOnly(2100, 12, 1);

        await using var scope = As(database.NewClientId);
        var store = scope.ServiceProvider.GetRequiredService<ISlaPerformanceStore>();

        Assert.Equal(new PeriodTotals(0, 0, 0, null), await store.TotalsAsync(purposeId, from, to, CancellationToken.None));
        Assert.Empty(await store.MonthlyComplianceAsync(purposeId, from, to, CancellationToken.None));
        Assert.Empty(await store.StepMediansAsync(purposeId, from, to, CancellationToken.None));
        Assert.Equal(new AverageFigure(null, 0), await store.ClinicAverageAsync(clinicId, from, to, CancellationToken.None));
        Assert.Equal(0, (await store.ApprovalAverageAsync(from, to, CancellationToken.None)).Sample);
    }

    [DatabaseFact]
    public async Task TheTab_IsReadAsTheRuntimeAccount_WithSectionBOnlyWithThePermission()
    {
        await BackfillAsync();
        var id = await database.ScalarAsync<int>($"""
            SELECT "MedicalRequestId" FROM "MedicalRequestSlaOutcomes" WHERE "ClientId" = {database.DemoClientId} AND "Outcome" = 'Completed' LIMIT 1
            """);

        foreach (var (granted, types) in new[]
                 {
                     (new[] { Permissions.MedicalRequestsApprove }, SlaTabSectionTypes.Request),
                     (new[] { Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewSlaAnalytics }, [.. SlaTabSectionTypes.Request, .. SlaTabSectionTypes.Company]),
                 })
        {
            await using var scope = As(database.DemoClientId);
            var provider = scope.ServiceProvider;
            var details = new RequestDetailService(
                provider.GetRequiredService<IRequestDetailStore>(), provider.GetRequiredService<IDocumentsTabStore>(),
                provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentUser>(),
                new Granted(granted), provider.GetRequiredService<IFileStorage>(), new SchedulingSettings(), TimeProvider.System,
                provider.GetRequiredService<IProcessTrackingStore>(), provider.GetRequiredService<ISlaPerformanceStore>(), provider.GetRequiredService<ICostCoverageStore>());

            var tab = (await details.GetSlaAsync(id, CancellationToken.None))!;

            Assert.Equal(types, tab.Sections.Select(s => s.Type));
            Assert.All(tab.Sections, s => Assert.False(s.Error));
            Assert.Equal(SlaCountdownKinds.Closed, ((SlaCountdownSection)tab.Sections.Single(s => s.Type == SlaTabSectionTypes.SlaCountdown).Data!).Kind);
        }
    }

    private sealed class Granted(params string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }
}
