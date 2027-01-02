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

    /// <summary>
    /// <paramref name="count"/> completed requests, one every <paramref name="minutes"/> minutes, over two purposes and two
    /// clinics, each with its outcome, its steps and, for most, an estimate. The figures differ but repeat on every run.
    /// </summary>
    private async Task CompletedRequestsAsync(int count, int minutes) => await SqlAsync($"""
        INSERT INTO "MedicalRequests" ({RequestColumns}, "CompletedAt")
        SELECT {clientId}, 'MR-2031-' || 500000 + n, 'IMC-REQ-2031-' || 500000 + n, {crewId}, 'MedicalService', p."Id", p."ReportingType", 'Completed', 'Standard',
            (SELECT min("Id") FROM "RequestingUnits" WHERE "ClientId" = {clientId}), DATE '2031-09-01', FALSE, FALSE, FALSE,
            TIMESTAMPTZ '2029-06-02 00:00+08' + n * INTERVAL '{minutes} minutes', now(), {officerId}, 0,
            CASE WHEN n % 3 = 0 THEN {clinics["Harbor"]} ELSE {clinics["New"]} END, NULL, NULL, NULL, TIMESTAMPTZ '2029-06-02 00:00+08' + n * INTERVAL '{minutes} minutes'
        FROM generate_series(0, {count - 1}) n
        JOIN "MedicalRequestPurposes" p ON p."ClientId" = {clientId} AND p."Code" = CASE WHEN n % 4 = 0 THEN 'VACCINATION' ELSE 'PEME' END;
        INSERT INTO "MedicalRequestSlaOutcomes" ("ClientId", "MedicalRequestId", "PurposeId", "ClinicId", "Outcome", "EndedAt", "EndedMonth", "SlaResult", "SlaDays", "ApprovalDays",
            "ClinicDays", "OverallDays", "TargetWorkingDays", "Backfilled", "CreatedAt")
        SELECT "ClientId", "Id", "PurposeId", "ClinicId", 'Completed', "CompletedAt", date_trunc('month', "CompletedAt" AT TIME ZONE 'Asia/Manila')::date,
            CASE "Id" % 7 WHEN 0 THEN NULL WHEN 1 THEN 'Breached' ELSE 'Met' END, NULL, NULL, ("Id" * 31 % 400) / 100.0, ("Id" * 7919 % 2000) / 100.0, 5, FALSE, now()
        FROM "MedicalRequests" WHERE "ClientId" = {clientId} AND "Stage" = 'Completed';
        INSERT INTO "MedicalRequestStepDurations" ("ClientId", "MedicalRequestId", "PurposeId", "ClinicId", "StepKey", "StepNumber", "Days", "TargetDays", "OnTime", "EndedMonth", "CreatedAt")
        SELECT o."ClientId", o."MedicalRequestId", o."PurposeId", o."ClinicId", s.key, s.number, (o."MedicalRequestId" * 7 * s.number % 300) / 100.0, s.target,
            CASE WHEN o."MedicalRequestId" % 11 = 0 THEN NULL ELSE o."MedicalRequestId" % 3 > 0 END, o."EndedMonth", now()
        FROM "MedicalRequestSlaOutcomes" o CROSS JOIN (VALUES ('created', 1, 0.5), ('approved', 2, 1), ('clinic-scheduled', 3, 1), ('medical-examination', 4, 1),
            ('results-clearance', 5, 1), ('fit-to-work', 6, 0.5)) s(key, number, target)
        WHERE o."ClientId" = {clientId};
        INSERT INTO "MedicalRequestCostEstimates" ("ClientId", "MedicalRequestId", "Sequence", "Reason", "TakenAt", "PricedOn", "ClinicId", "CoverageOverriddenFromPolicy",
            "Currency", "Total", "CompanyTotal", "CrewTotal", "UnpricedCount", "IsCurrent", "CreatedAt")
        SELECT r."ClientId", r."Id", 1, 'Approved', now(), DATE '2029-06-01', r."ClinicId", FALSE, 'PHP', c.company + c.crew, c.company, c.crew, CASE WHEN r."Id" % 10 = 0 THEN 1 ELSE 0 END, TRUE, now()
        FROM "MedicalRequests" r CROSS JOIN LATERAL (SELECT 1000.05 + (r."Id" % 8) * 250.25 AS company, (r."Id" % 3) * 33.33 AS crew) c
        WHERE r."ClientId" = {clientId} AND r."Stage" = 'Completed' AND r."Id" % 13 > 0;
        -- An older estimate, replaced by another.
        INSERT INTO "MedicalRequestCostEstimates" ("ClientId", "MedicalRequestId", "Sequence", "Reason", "TakenAt", "PricedOn", "ClinicId", "CoverageOverriddenFromPolicy",
            "Currency", "Total", "CompanyTotal", "CrewTotal", "UnpricedCount", "IsCurrent", "CreatedAt")
        SELECT "ClientId", "MedicalRequestId", 2, 'Submitted', now(), DATE '2029-06-01', "ClinicId", FALSE, 'PHP', 99999, 99999, 0, 0, FALSE, now()
        FROM "MedicalRequestCostEstimates" WHERE "ClientId" = {clientId} AND "MedicalRequestId" % 5 = 0;
        ANALYZE "MedicalRequests"; ANALYZE "MedicalRequestSlaOutcomes"; ANALYZE "MedicalRequestStepDurations"; ANALYZE "MedicalRequestCostEstimates";
        """);

    [DatabaseFact]
    public async Task EveryFigure_EqualsTheDatabasesOwn()
    {
        await CompletedRequestsAsync(1000, 1000);
        var (from, to) = (new DateOnly(2030, 1, 1), new DateOnly(2030, 6, 1));
        var period = new ReportPeriod(from, to, new(2031, 9, 1));
        foreach (var (purpose, clinic) in new (int?, int?)[] { (null, null), (await PurposeAsync("PEME"), null), (null, clinics["Harbor"]) })
        {
            var (completed, steps, estimates, purposes, companyClinics) = await AskAsync(async (store, _) => (
                await store.CompletedAsync(period.ReadFrom, to, purpose, clinic, CancellationToken.None),
                await store.StepsAsync(from, to, purpose, clinic, CancellationToken.None),
                await store.EstimatesAsync(period.ReadFrom, to, purpose, clinic, CancellationToken.None),
                await store.PurposesAsync(CancellationToken.None),
                await store.ClinicsAsync(CancellationToken.None)));
            string Where(string table, string months = "BETWEEN '2030-01-01' AND '2030-06-01'") =>
                $"""{table}."ClientId" = {clientId} AND {table}."EndedMonth" {months}{(purpose is null ? "" : $" AND {table}.\"PurposeId\" = {purpose}")}{(clinic is null ? "" : $" AND {table}.\"ClinicId\" = {clinic}")}""";
            Task<string> Sql(string select) => database.ScalarAsync<string>(select);

            var performance = ReportFigures.Performance(period, completed, steps, 5);
            const string OnTime = """count(*) FILTER (WHERE o."SlaResult" = 'Met') || ' ' || count(*) FILTER (WHERE o."SlaResult" = 'Breached') || ' ' || round(100.0 * count(*) FILTER (WHERE o."SlaResult" = 'Met') / count(o."SlaResult")) || ' ' || round((percentile_cont(0.5) WITHIN GROUP (ORDER BY o."OverallDays"))::numeric, 1)""";
            Assert.Equal(
                await Sql($"""SELECT {OnTime} FROM "MedicalRequestSlaOutcomes" o WHERE {Where("o")}"""),
                FormattableString.Invariant($"{performance.OnTime.Met} {performance.OnTime.Breached} {performance.OnTime.OnTimePercent} {performance.TurnaroundDays:0.0}"));
            Assert.Equal(
                await Sql($"""SELECT round(100.0 * count(*) FILTER (WHERE o."SlaResult" = 'Met') / count(o."SlaResult")) || ' ' || round((percentile_cont(0.5) WITHIN GROUP (ORDER BY o."OverallDays"))::numeric, 1) FROM "MedicalRequestSlaOutcomes" o WHERE {Where("o", "BETWEEN '2029-07-01' AND '2029-12-01'")}"""),
                FormattableString.Invariant($"{performance.PreviousOnTimePercent} {performance.PreviousTurnaroundDays:0.0}"));
            Assert.Equal(
                await Sql($"""
                    SELECT string_agg(line, '; ' ORDER BY number) FROM (
                        SELECT d."StepNumber" AS number, d."StepKey" || ' ' || count(*) || ' ' || round((percentile_cont(0.5) WITHIN GROUP (ORDER BY d."Days"))::numeric, 1)
                            || ' ' || round(100.0 * count(*) FILTER (WHERE d."OnTime") / count(d."OnTime")) AS line
                        FROM "MedicalRequestStepDurations" d WHERE {Where("d")} GROUP BY 1, d."StepKey") s
                    """),
                string.Join("; ", performance.Steps.Select(s => FormattableString.Invariant($"{s.Step} {s.Requests} {s.MedianDays:0.0} {s.OnTimePercent}"))));

            Assert.Equal(
                await Sql($"""
                    SELECT string_agg(line, '; ' ORDER BY line) FROM (
                        SELECT c."Name" || ' ' || count(*) || ' ' || {OnTime} || ' ' || round((percentile_cont(0.5) WITHIN GROUP (ORDER BY o."ClinicDays"))::numeric, 1) AS line
                        FROM "MedicalRequestSlaOutcomes" o JOIN "Clinics" c ON c."Id" = o."ClinicId" WHERE {Where("o")} GROUP BY c."Name") s
                    """),
                string.Join("; ", ReportFigures.Clinics(period, completed, companyClinics, 5).Clinics
                    .Select(c => FormattableString.Invariant($"{c.Name} {c.Completed} {c.OnTime.Met} {c.OnTime.Breached} {c.OnTime.OnTimePercent} {c.TurnaroundDays:0.0} {c.ClinicDays:0.0}"))
                    .Order(StringComparer.Ordinal)));

            var cost = ReportFigures.Cost(period, estimates, purposes, companyClinics, 5);
            var php = Assert.Single(cost.Currencies);
            const string Current = """ "MedicalRequestSlaOutcomes" o LEFT JOIN "MedicalRequestCostEstimates" e ON e."MedicalRequestId" = o."MedicalRequestId" AND e."IsCurrent" AND e."UnpricedCount" = 0 """;
            const string Sums = """count(e."Id") || ' ' || sum(e."Total") || ' ' || sum(e."CompanyTotal") || ' ' || sum(e."CrewTotal")""";
            Assert.Equal(
                await Sql($"""SELECT count(*) || ' ' || count(*) - count(e."Id") || ' ' || {Sums} || ' ' || round((percentile_cont(0.5) WITHIN GROUP (ORDER BY e."Total"))::numeric, 2) FROM {Current} WHERE {Where("o")}"""),
                $"{cost.Completed} {cost.LeftOut} {php.Totals.Requests} {php.Totals.Total} {php.Totals.Company} {php.Totals.Crew} {php.Totals.MedianTotal}");
            Assert.Equal(
                await Sql($"""SELECT string_agg(line, '; ' ORDER BY line) FROM (SELECT to_char(o."EndedMonth", 'YYYY-MM') || ' ' || {Sums} AS line FROM {Current} WHERE {Where("o")} GROUP BY o."EndedMonth") s"""),
                string.Join("; ", php.Months.Select(m => $"{m.Month} {m.Amounts.Requests} {m.Amounts.Total} {m.Amounts.Company} {m.Amounts.Crew}")));
            Assert.Equal(php.Totals.Requests, php.Purposes.Sum(p => p.Amounts.Requests));
            Assert.Equal(php.Totals.Requests, php.Clinics!.Sum(c => c.Amounts.Requests));
        }

        // Another company sees none of it.
        Assert.Equal((0, 0, 0), await AskAsync(
            async (store, _) => (
                (await store.CompletedAsync(from, to, null, null, CancellationToken.None)).Count,
                (await store.StepsAsync(from, to, null, null, CancellationToken.None)).Count,
                (await store.EstimatesAsync(from, to, null, null, CancellationToken.None)).Count),
            database.NewClientId));
        Assert.Equal(5, await AskAsync((store, _) => store.MinimumRequestsAsync(CancellationToken.None)));
    }

    [DatabaseFact]
    public async Task TwentyThousandEndedRequests_AreCountedQuickly()
    {
        await CompletedRequestsAsync(20000, 50);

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
                counts.Where(c => c.Outcome is null).Select(c => (c.Month, c.PurposeId, c.Count)).Order(),
                counts.Where(c => c.Outcome is not null).Select(c => (c.Month, c.PurposeId, c.Count)).Order());
        }

        // The target is 500 ms (section 6); this bound only catches a query per month or request, so a busy computer doesn't fail it.
        Report("volume", times);

        async Task MeasureAsync(string section, Func<IReportStore, Task<int>> read)
        {
            var taken = new List<double>();
            for (var i = 0; i < 6; i++)
            {
                var watch = Stopwatch.StartNew();
                Assert.NotEqual(0, await AskAsync((store, _) => read(store)));
                taken.Add(watch.Elapsed.TotalMilliseconds);
            }

            Report(section, taken);
        }

        var (from, purposes, companyClinics) = (new DateOnly(2029, 6, 1), new NamedReference[] { new(await PurposeAsync("PEME"), "PEME") }, clinics.Select(c => new NamedReference(c.Value, c.Key)).ToList());
        var period = new ReportPeriod(new(2029, 7, 1), June, new(2031, 9, 1));
        await MeasureAsync("performance", async store => ReportFigures.Performance(
            period,
            await store.CompletedAsync(from, June, null, null, CancellationToken.None),
            await store.StepsAsync(from, June, null, null, CancellationToken.None),
            5).Steps[0].Requests);
        await MeasureAsync("clinics", async store => ReportFigures.Clinics(period, await store.CompletedAsync(from, June, null, null, CancellationToken.None), companyClinics, 5).Clinics.Count);
        await MeasureAsync("cost", async store => ReportFigures.Cost(
            period, await store.EstimatesAsync(from, June, null, null, CancellationToken.None), purposes, companyClinics, 5).Completed);

        void Report(string section, List<double> taken)
        {
            output.WriteLine($"{section}, 20,000 ended requests: {string.Join(", ", taken.Select(t => $"{t:0} ms"))}");
            Assert.True(taken.Min() < 1500, $"{section} took {taken.Min():0} ms at best.");
        }
    }
}
