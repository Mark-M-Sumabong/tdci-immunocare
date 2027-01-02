using System.Diagnostics;
using ImmunoCare.Application.Dashboard;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Reports;
using ImmunoCare.Domain.Medical;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// The reports' totals on a real PostgreSQL as the API's runtime account (reports-analytics.md): what counts, in which
/// month of the company's calendar, and for which company.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ReportStoreTests(TestDatabase database, ITestOutputHelper output) : ClinicCompanyTests(database)
{
    private static readonly DateOnly May = new(2031, 5, 1);
    private static readonly DateOnly June = new(2031, 6, 1);

    private int added;

    /// <summary>A request with its times in Manila; <paramref name="endedAt"/> also writes its outcome, as ending it does.</summary>
    private async Task AddAsync(string purpose, string? clinic, string stage, string submittedAt, string? endedAt = null)
    {
        var number = $"{700000 + added++}";
        var clinicId = clinic is null ? "NULL" : $"{clinics[clinic]}";
        await SqlAsync($"""
            INSERT INTO "MedicalRequests" ({RequestColumns}, "CompletedAt")
            SELECT {clientId}, 'MR-2031-{number}', 'IMC-REQ-2031-{number}', {crewId}, 'MedicalService', p."Id", p."ReportingType", '{stage}', 'Standard',
                (SELECT min("Id") FROM "RequestingUnits" WHERE "ClientId" = {clientId}), DATE '2031-09-01', FALSE, FALSE, FALSE, TIMESTAMPTZ '{submittedAt}+08', now(), {officerId}, 0,
                {clinicId}, NULL, NULL, NULL, {(stage == "Completed" ? $"TIMESTAMPTZ '{endedAt}+08'" : "NULL")}
            FROM "MedicalRequestPurposes" p WHERE p."ClientId" = {clientId} AND p."Code" = '{purpose}';
            """);
        if (endedAt is not null)
        {
            await SqlAsync($"""
                INSERT INTO "MedicalRequestSlaOutcomes" ("ClientId", "MedicalRequestId", "PurposeId", "ClinicId", "Outcome", "EndedAt", "EndedMonth", "TargetWorkingDays", "Backfilled", "CreatedAt")
                SELECT "ClientId", "Id", "PurposeId", "ClinicId", "Stage", TIMESTAMPTZ '{endedAt}+08', date_trunc('month', TIMESTAMP '{endedAt}')::date, 5, FALSE, now()
                FROM "MedicalRequests" WHERE "ClientId" = {clientId} AND "RequestNumber" = 'MR-2031-{number}';
                """);
        }
    }

    private async Task<int> PurposeAsync(string code) =>
        await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {clientId} AND "Code" = '{code}'""");

    private async Task<T> AskAsync<T>(Func<IReportStore, WorkingCalendar, Task<T>> ask, int? client = null)
    {
        await using var scope = TestDatabase.Request(services, client ?? clientId, client is null ? officerId : null);
        var calendar = await scope.ServiceProvider.GetRequiredService<IWorkingCalendars>().GetAsync(CancellationToken.None);
        return await ask(scope.ServiceProvider.GetRequiredService<IReportStore>(), calendar);
    }

    private Task<IReadOnlyList<ReportVolumeCount>> VolumeAsync(DateOnly from, DateOnly to, int? purpose = null, int? clinic = null, int? client = null) =>
        AskAsync((store, calendar) => store.VolumeAsync(from, to, purpose, clinic, calendar, CancellationToken.None), client);

    private static IEnumerable<string> Lines(IEnumerable<ReportVolumeCount> counts) =>
        counts.Select(c => $"{c.Month:yyyy-MM} {c.PurposeId} {c.Outcome?.ToString() ?? "Submitted"} {c.Count}").Order(StringComparer.Ordinal);

    [DatabaseFact]
    public async Task Requests_CountInTheCompanysMonths_ByPurposeAndClinic()
    {
        var (peme, vaccination) = (await PurposeAsync("PEME"), await PurposeAsync("VACCINATION"));
        // The first and the last second of May in Manila; the first is still April in UTC.
        await AddAsync("PEME", "Harbor", "Completed", "2031-05-01 00:00:00", "2031-05-31 23:59:59");
        await AddAsync("PEME", "New", "Rejected", "2031-05-31 23:59:59", "2031-06-01 00:00:00");
        await AddAsync("VACCINATION", null, "Cancelled", "2031-06-01 00:00:00", "2031-06-30 12:00:00");
        await AddAsync("PEME", "Harbor", "InProgress", "2031-06-10 08:00:00");
        await AddAsync("PEME", "Harbor", "InProgress", "2031-04-30 23:59:59");
        await AddAsync("PEME", "Harbor", "InProgress", "2031-07-01 00:00:00");

        Assert.Equal(
            new[]
            {
                $"2031-05 {peme} Completed 1", $"2031-05 {peme} Submitted 2", $"2031-06 {peme} Rejected 1", $"2031-06 {peme} Submitted 1",
                $"2031-06 {vaccination} Cancelled 1", $"2031-06 {vaccination} Submitted 1",
            }.Order(StringComparer.Ordinal),
            Lines(await VolumeAsync(May, June)));
        Assert.Equal(
            new[] { $"2031-06 {vaccination} Cancelled 1", $"2031-06 {vaccination} Submitted 1" },
            Lines(await VolumeAsync(May, June, purpose: vaccination)));
        Assert.Equal(
            new[] { $"2031-05 {peme} Completed 1", $"2031-05 {peme} Submitted 1", $"2031-06 {peme} Submitted 1" },
            Lines(await VolumeAsync(May, June, clinic: clinics["Harbor"])));

        // Open: the three above, and the company's own five (neither its draft nor its cancelled one).
        Assert.Equal(8, await AskAsync((store, _) => store.OpenAsync(null, null, CancellationToken.None)));
        Assert.Equal(0, await AskAsync((store, _) => store.OpenAsync(vaccination, null, CancellationToken.None)));
        Assert.Equal(1, await AskAsync((store, _) => store.OpenAsync(peme, clinics["Closed"], CancellationToken.None)));

        // Another company, even asking for this one's purpose and clinic.
        Assert.Empty(await VolumeAsync(May, June, peme, clinics["Harbor"], database.NewClientId));
        Assert.Equal(0, await AskAsync((store, _) => store.OpenAsync(peme, null, CancellationToken.None), database.NewClientId));
        Assert.DoesNotContain(await AskAsync((store, _) => store.ClinicsAsync(CancellationToken.None), database.NewClientId), c => clinics.ContainsValue(c.Id));
        Assert.Equal(["Closed", "Harbor", "New"], (await AskAsync((store, _) => store.ClinicsAsync(CancellationToken.None))).Select(c => c.Name));
        Assert.Contains(await AskAsync((store, _) => store.PurposesAsync(CancellationToken.None)), p => p.Id == peme);
    }

    [DatabaseFact]
    public async Task Readiness_IsTheDashboardsOwn_ForEachMonth()
    {
        await using var scope = TestDatabase.Request(services, database.DemoClientId, database.DemoUserId);
        var provider = scope.ServiceProvider;
        var calendar = await provider.GetRequiredService<IWorkingCalendars>().GetAsync(CancellationToken.None);
        var today = calendar.DateOf(DateTimeOffset.UtcNow);
        var trend = (await provider.GetRequiredService<IDashboardReadiness>().GetAsync(today, 13, CancellationToken.None)).Trend;

        var view = (await provider.GetRequiredService<IReportQueries>().ReadinessAsync(null, null, CancellationToken.None)).View!;

        Assert.Equal(7, view.Months.Count);
        Assert.All(view.Months, m => Assert.Equal(trend.SingleOrDefault(t => t.Month == m.Month)?.ReadyPercent, m.ReadyPercent));
        Assert.NotNull(view.Months[^1].ReadyPercent);
    }

    [DatabaseFact]
    public async Task TwentyThousandEndedRequests_AreCountedQuickly()
    {
        await SqlAsync($"""
            INSERT INTO "MedicalRequests" ({RequestColumns}, "CompletedAt")
            SELECT {clientId}, 'MR-2031-' || 500000 + n, 'IMC-REQ-2031-' || 500000 + n, {crewId}, 'MedicalService', p."Id", p."ReportingType", 'Completed', 'Standard',
                (SELECT min("Id") FROM "RequestingUnits" WHERE "ClientId" = {clientId}), DATE '2031-09-01', FALSE, FALSE, FALSE,
                TIMESTAMPTZ '2029-06-02 00:00+08' + n * INTERVAL '50 minutes', now(), {officerId}, 0, {clinics["Harbor"]}, NULL, NULL, NULL,
                TIMESTAMPTZ '2029-06-02 00:00+08' + n * INTERVAL '50 minutes'
            FROM generate_series(0, 19999) n JOIN "MedicalRequestPurposes" p ON p."ClientId" = {clientId} AND p."Code" = 'PEME';
            INSERT INTO "MedicalRequestSlaOutcomes" ("ClientId", "MedicalRequestId", "PurposeId", "ClinicId", "Outcome", "EndedAt", "EndedMonth", "TargetWorkingDays", "Backfilled", "CreatedAt")
            SELECT "ClientId", "Id", "PurposeId", "ClinicId", 'Completed', "CompletedAt", date_trunc('month', "CompletedAt" AT TIME ZONE 'Asia/Manila')::date, 5, FALSE, now()
            FROM "MedicalRequests" WHERE "ClientId" = {clientId} AND "Stage" = 'Completed';
            ANALYZE "MedicalRequests"; ANALYZE "MedicalRequestSlaOutcomes";
            """);

        var times = new List<double>();
        for (var i = 0; i < 6; i++)
        {
            var watch = Stopwatch.StartNew();
            var counts = await VolumeAsync(new(2029, 6, 1), June);
            await AskAsync((store, _) => store.OpenAsync(null, null, CancellationToken.None));
            times.Add(watch.Elapsed.TotalMilliseconds);
            Assert.Equal((20000, 20000), (counts.Where(c => c.Outcome is null).Sum(c => c.Count), counts.Where(c => c.Outcome == RequestSlaOutcome.Completed).Sum(c => c.Count)));
            // Both sides put each request in the same month.
            Assert.Equal(
                counts.Where(c => c.Outcome is null).OrderBy(c => c.Month).Select(c => (c.Month, c.Count)),
                counts.Where(c => c.Outcome is not null).OrderBy(c => c.Month).Select(c => (c.Month, c.Count)));
        }

        // The target is 500 ms (section 6); this bound only catches a query per month or request, so a busy computer doesn't fail it.
        output.WriteLine($"20,000 ended requests: {string.Join(", ", times.Select(t => $"{t:0} ms"))}");
        Assert.True(times.Min() < 1500, $"The counts took {times.Min():0} ms at best.");
    }
}
