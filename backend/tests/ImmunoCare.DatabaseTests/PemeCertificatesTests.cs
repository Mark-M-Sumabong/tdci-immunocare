using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.Dashboard;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.PemeCertificates;
using ImmunoCare.Application.Storage;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// PEME &amp; Certificates, Module A2 (peme-certificates.md), on a real PostgreSQL as the API's runtime account: a hand-counted
/// company with a fixed clock, what each viewer sees, and 5,000 crew.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class PemeCertificatesTests(TestDatabase database, ITestOutputHelper output) : IAsyncLifetime
{
    private const string MedicalCertificate = StandardCrewRecords.MedicalCertificateCode;
    private const string FitToWork = StandardCrewRecords.FitToWorkClearanceCode;
    private static readonly string[] Both = [MedicalCertificate, FitToWork];
    private static readonly DateOnly Today = new(2031, 6, 16);
    private static readonly DateTimeOffset Now = new DateTimeOffset(2031, 6, 16, 9, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime();

    private readonly string code = $"PC{RandomNumberGenerator.GetHexString(8)}";
    private readonly Dictionary<string, int> crew = [];
    private ServiceProvider services = null!;
    private int clientId;
    private int officerId;
    private int crewingId;
    private int aurora;
    private int requestCount;
    private int daysLater;

    /// <summary>Days are from today: the certificates' last day, the planned joining and the requests' target.</summary>
    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        await SqlAsync($"""INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES ('{code}', 'PEME Test', 'Asia/Manila', TRUE, now())""");
        clientId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "Clients" WHERE "Code" = '{code}'""");
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISystemRoleSync>().SyncAllClientsAsync(CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<IStandardLookupSync>().SyncClientAsync(clientId, CancellationToken.None);
        }

        await MaintainAsync();
        officerId = await UserAsync(SystemRoles.MedicalOfficer);
        crewingId = await UserAsync(SystemRoles.CrewingOfficer);
        await using (var scope = Request())
        {
            var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            var vessels = new[] { new Vessel { ClientId = clientId, Name = "MV Aurora" }, new Vessel { ClientId = clientId, Name = "MV Balboa", FlagState = "PA" } };
            db.Vessels.AddRange(vessels);
            foreach (var name in new[] { "Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf" })
            {
                var member = ClientSeparationTests.NewCrewMember($"{code}-{name[0]}", clientId);
                (member.FamilyName, member.GivenName, member.IsActive) = (name, "Test", name != "Golf");
                db.CrewMembers.Add(member);
                await db.SaveChangesAsync();
                crew[name] = member.Id;
            }

            aurora = vessels[0].Id;
            void Plan(string name, Vessel vessel, int days) => db.CrewDeployments.Add(new CrewDeployment
            {
                ClientId = clientId, CrewMemberId = crew[name], VesselId = vessel.Id, Position = "Cook", JoiningDate = Today.AddDays(days), Status = DeploymentStatus.Planned,
            });
            Plan("Alpha", vessels[0], 30);
            Plan("Bravo", vessels[1], 40); // Panama: a vaccination is required too.
            await db.SaveChangesAsync();
        }

        await RecordAsync("Alpha", 20, Both);
        await RecordAsync("Bravo", 30, Both);
        await RecordAsync("Charlie", -5, Both);
        await RecordAsync("Delta", 75, Both);
        await RecordAsync("Foxtrot", 200, [.. Both, StandardCrewRecords.SpecialExamCode, StandardCrewRecords.DrugAlcoholTestCode], CertificateOutcome.NotAcceptable);
        await RecordAsync("Golf", 10, Both);
        await MaintainAsync();

        await RequestAsync("Alpha", "PEME", 20, crewingId); // On the expiry day: in time.
        await RequestAsync("Bravo", "FIT-TO-WORK", 31, officerId); // A day late, and only for the clearance.
        await RequestAsync("Charlie", "PERIODIC", 100, officerId); // Expired: any day to come.
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    // ---- Certificates ----

    [DatabaseFact]
    public async Task ToRenew_IsWhatRunsOut_WithoutARenewalInTime()
    {
        var rows = (await CertificatesAsync(new CertificateListInput { Preset = "to-renew" })).Items;

        Assert.Equal(
            [("Bravo", MedicalCertificate, "expiring", 30, "not-started"), ("Bravo", FitToWork, "expiring", 30, "late")],
            rows.Select(r => (Name(r), r.Certificate.Type, r.Certificate.Status, r.Certificate.DaysLeft!.Value, r.Certificate.Renewal!)));
        Assert.Equal(("MV Balboa", 40), (rows[0].Crew.Joining!.Vessel.Name, rows[0].Crew.Joining!.DaysToJoining));

        // Charlie's renewal, the soonest of all, comes first when nothing is filtered; someone who left never shows.
        var everything = (await CertificatesAsync(new CertificateListInput { PageSize = 50 })).Items;
        Assert.Equal(["Charlie", "Charlie", "Alpha", "Alpha", "Bravo", "Bravo", "Delta", "Delta", "Foxtrot", "Foxtrot", "Bravo", "Echo", "Echo"], everything.Select(Name));
        Assert.Equal(["missing", "missing", "missing"], everything.TakeLast(3).Select(r => r.Certificate.Status));
    }

    [DatabaseFact]
    public async Task EachTile_AndChart_CountsTheRowsItOpens()
    {
        var summary = await SummaryAsync();

        Assert.Equal((6, new CertificateTileView(2, 1), new CertificateTileView(2, 1), new CertificateTileView(4, 2), new CertificateTileView(2, 1), new CertificateTileView(4, 2), new CertificateTileView(3, 2)),
            (summary.Crew, summary.ToRenew, summary.Expired, summary.Expiring, summary.Next, summary.Renewing, summary.Missing));
        async Task<CertificateTileView> Rows(CertificateListInput input)
        {
            var view = await CertificatesAsync(input with { PageSize = 50 }, officerId, Permissions.CrewRecordsView);
            return new CertificateTileView(view.Total, view.Items.Select(i => i.Crew.CrewId).Distinct().Count());
        }

        foreach (var (preset, tile) in new[]
            {
                ("to-renew", summary.ToRenew), ("expired", summary.Expired), ("expiring", summary.Expiring), ("next", summary.Next),
                ("renewing", summary.Renewing), ("missing", summary.Missing),
            })
        {
            Assert.Equal(tile, await Rows(new CertificateListInput { Preset = preset }));
        }

        Assert.Equal((12, Today, new DateOnly(2031, 6, 30), new DateOnly(2032, 5, 1)), (summary.Months.Count, summary.Months[0].From, summary.Months[0].To, summary.Months[^1].From));
        Assert.Equal([0, 4, 2], summary.Months.Take(3).Select(m => m.Certificates));
        foreach (var month in summary.Months)
        {
            Assert.Equal(month.Certificates, (await Rows(new CertificateListInput { Required = true, ExpiresFrom = month.From, ExpiresTo = month.To })).Certificates);
        }

        Assert.Equal(
            [(MedicalCertificate, 4, 6), (FitToWork, 4, 6), (StandardCrewRecords.VaccinationCode, 0, 1)],
            summary.Types.Select(t => (t.Type, t.Valid.Count, t.Valid.OutOf)));
    }

    [DatabaseFact]
    public async Task TheBars_AndTheStatuses_AgreeWithTheDashboardAndTheRecords()
    {
        var summary = await SummaryAsync();
        await using var scope = Request(officerId);
        var figures = await scope.ServiceProvider.GetRequiredService<IDashboardReadiness>().GetAsync(Today, 6, CancellationToken.None);

        Assert.Equal(
            figures.Certificates.Select(c => (c.Label, c.Percent)),
            summary.Types.Select(t => (t.Name, DashboardMath.Percent(t.Valid.Count, t.Valid.OutOf))));
    }

    [DatabaseFact]
    public async Task TheLastDay_IsExpiring_AndTheNextIsExpired_AsInCrewMedicalRecords()
    {
        await RecordAsync("Echo", 0, Both);
        async Task<List<(string Type, string Status)>> InRecordsAsync()
        {
            await using var scope = Request(officerId);
            var provider = scope.ServiceProvider;
            var records = new CrewRecordQueryService(
                provider.GetRequiredService<ICrewRecordStore>(), provider.GetRequiredService<ITrackingCountCache>(), provider.GetRequiredService<IWorkingCalendars>(),
                provider.GetRequiredService<ICurrentClient>(), provider.GetRequiredService<ICurrentUser>(), new Granted(Permissions.CrewRecordsView),
                provider.GetRequiredService<IFileStorage>(), new FixedClock(daysLater));
            return [.. (await records.PreviewAsync(crew["Echo"], CrewRecordTab.Certificates, default))!.Certificates!.Select(c => (c.TypeCode, c.Status)).Order()];
        }

        foreach (var (day, expected) in new[] { (0, "expiring"), (1, "expired") })
        {
            daysLater = day;
            var here = (await PanelAsync("Echo", officerId, Permissions.CrewRecordsView))!.Certificates.Select(c => (c.Type, c.Status)).Order().ToList();
            Assert.Equal([(FitToWork, expected), (MedicalCertificate, expected)], here.Where(c => Both.Contains(c.Type)));
            Assert.Equal(here, await InRecordsAsync());
        }
    }

    [DatabaseFact]
    public async Task WhatIsntRequired_CantBeFound_WithoutAccessToRecords()
    {
        async Task<int> Found(CertificateListInput input, params string[] permissions) => (await CertificatesAsync(input, crewingId, permissions)).Total;
        var special = new CertificateListInput { Type = StandardCrewRecords.SpecialExamCode };
        var foxtrot = new CertificateListInput { Q = "Foxtrot" };

        Assert.Equal((0, 2), (await Found(special), await Found(foxtrot)));
        Assert.Equal((1, 3), (await Found(special, Permissions.CrewRecordsView), await Found(foxtrot, Permissions.CrewRecordsView)));

        // A drug test with a problem is found by nobody: it reads like having none.
        Assert.Equal(0, await Found(new CertificateListInput { Type = StandardCrewRecords.DrugAlcoholTestCode }, Permissions.CrewRecordsView));
        // The vaccination is the one to be confirmed: no vessel yet, so no flag.
        Assert.Equal([MedicalCertificate, FitToWork, StandardCrewRecords.VaccinationCode], (await PanelAsync("Foxtrot", crewingId))!.Certificates.Select(c => c.Type));
        Assert.Equivalent(new[] { MedicalCertificate, FitToWork, StandardCrewRecords.VaccinationCode, StandardCrewRecords.SpecialExamCode }, (await PanelAsync("Foxtrot", officerId, Permissions.CrewRecordsView))!.Certificates.Select(c => c.Type), strict: true);

        await using var scope = Request(crewingId);
        Assert.Equal([MedicalCertificate, FitToWork, StandardCrewRecords.VaccinationCode], (await Queries(scope).OptionsAsync(default)).Types.Select(t => t.Type));
        Assert.Equal(6, (await Queries(scope, Permissions.CrewRecordsView).OptionsAsync(default)).Types.Count);

        var file = (await Queries(scope).ExportCertificatesAsync(foxtrot, default)).File!;
        Assert.Equal((3, "export, filters search: 2 certificates"), (Encoding.UTF8.GetString(file.Content).Trim().Split('\n').Length, file.Detail));
        Assert.DoesNotContain("Special", Encoding.UTF8.GetString(file.Content), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task ThePanel_ShowsWhatIsToBeConfirmed_AndNamesARequestOnlyToWhoMayOpenIt()
    {
        // Alpha's vessel has no flag on file, so the vaccination can't be decided.
        var alpha = (await PanelAsync("Alpha", crewingId, Permissions.MedicalRequestsView))!;
        Assert.Equal(
            [("valid", false), ("valid", false), ("missing", true)],
            alpha.Certificates.Select(c => (c.Status == "expiring" ? "valid" : c.Status, c.ToBeConfirmed)));
        Assert.StartsWith("IMC-REQ-2031-", alpha.Certificates[0].Request!.RequestNumber, StringComparison.Ordinal);
        Assert.Equal((false, true), (alpha.Certificates[0].CanRequest, alpha.Certificates[2].CanRequest));

        // Bravo's is the Medical Officer's: the Crewing Officer only sees that it won't finish in time.
        var bravo = (await PanelAsync("Bravo", crewingId, Permissions.MedicalRequestsView))!.Certificates.Single(c => c.Type == FitToWork);
        Assert.Equal(("late", null, true), (bravo.Renewal, bravo.Request, bravo.CanRequest));
        Assert.NotNull((await PanelAsync("Bravo", officerId, Permissions.MedicalRequestsView))!.Certificates.Single(c => c.Type == FitToWork).Request);
        Assert.All((await PanelAsync("Alpha", crewingId))!.Certificates, c => Assert.Null(c.Request));
    }

    [DatabaseFact]
    public async Task ANewCertificate_TakesTheOldOneOffToRenew()
    {
        await RecordAsync("Bravo", 365, Both);

        Assert.Equal(0, (await CertificatesAsync(new CertificateListInput { Preset = "to-renew" })).Total);
        Assert.Equal(3, (await PanelAsync("Bravo", crewingId))!.Certificates.Count);
    }

    [DatabaseFact]
    public async Task ARenewal_StartsWithThePurposeThatGivesTheCertificate()
    {
        await using var scope = Request(crewingId);
        async Task<string?> Purpose(string name, string type)
        {
            var start = (await Queries(scope).RequestStartAsync(crew[name], type, default)).View!;
            Assert.Equal(crew[name], start.Crew.Id);
            return start.PurposeId is { } id ? await database.ScalarAsync<string>($"""SELECT "Code" FROM "MedicalRequestPurposes" WHERE "Id" = {id}""") : null;
        }

        Assert.Equal("PEME", await Purpose("Alpha", MedicalCertificate));
        Assert.Equal("PERIODIC", await Purpose("Echo", FitToWork)); // No record, as from Workforce Readiness.
        Assert.Equal("VACCINATION", await Purpose("Alpha", StandardCrewRecords.VaccinationCode));
        Assert.Equal("DIAGNOSTIC", await Purpose("Alpha", StandardCrewRecords.SpecialExamCode));
        Assert.Null(await Purpose("Alpha", StandardCrewRecords.DrugAlcoholTestCode));
        Assert.Equal(["type"], (await Queries(scope).RequestStartAsync(crew["Alpha"], null, default)).Errors!.Keys);
    }

    [DatabaseFact]
    public async Task TheRules_AreTheCompanysOwn()
    {
        await using var scope = Request(officerId);
        var rules = await Queries(scope, Permissions.PemeManage).RulesAsync(default);

        Assert.Equal(6, rules.Types.Count);
        Assert.True(rules.Types[0] is { Type: MedicalCertificate, Validity: null, Requirements: [{ Critical: true, Everyone: true, Conditions.Count: 0 }] });
        var vaccination = Assert.Single(rules.Types.Single(t => t.Type == StandardCrewRecords.VaccinationCode).Requirements);
        Assert.False(vaccination.Critical || vaccination.Everyone);
        Assert.Equal("""[{"Input":"flagState","Op":"in","Values":["PA"]}]""", JsonSerializer.Serialize(vaccination.Conditions));
        Assert.Equal((null, 12, 24), (rules.ClearanceValidity[0].Purpose, rules.ClearanceValidity[0].Validity.DefaultMonths, rules.ClearanceValidity[0].Validity.MaxMonths));
        Assert.Equal((30, 60, 0, 95), (rules.ExpiringDays, rules.RenewWithinDays, rules.MarginDays, rules.TargetPercent));
    }

    // ---- PEME ----

    /// <summary>Alpha's own waits for approval; the others are the Medical Officer's.</summary>
    private async Task PemesAsync()
    {
        var clinic = await database.ScalarAsync<int>($"""
            INSERT INTO "Clinics" ("ClientId", "Name", "City", "IsAccredited", "IsActive", "TimeZoneId", "CreatedAt") VALUES ({clientId}, 'Harbor Test Clinic', 'Manila', TRUE, TRUE, 'Asia/Manila', now()) RETURNING "Id"
            """);
        string Appointment(int days) => $"""
            "ClinicId" = {clinic}, "AppointmentDate" = DATE '{Today.AddDays(days):yyyy-MM-dd}', "AppointmentStartTime" = TIME '09:00', "AppointmentTimeZoneId" = 'Asia/Manila'
            """;
        // A check-in needs a confirmed schedule.
        string CheckedIn() => $"""
            {Appointment(-6)}, "ScheduleConfirmedAt" = TIMESTAMPTZ '2031-06-09 02:00Z', "ScheduleConfirmedBy" = {officerId}, "ScheduleReference" = 'TEST-' || lpad("Id"::text, 6, '0'),
            "CheckedInAt" = TIMESTAMPTZ '2031-06-10 02:00Z', "CheckedInBy" = {officerId}
            """;
        string Recorded() => $"""
            {CheckedIn()}, "ResultsRecordedAt" = TIMESTAMPTZ '2031-06-14 02:00Z', "ResultsReleasedAt" = TIMESTAMPTZ '2031-06-13 02:00Z', "ResultsRecordedBy" = {officerId}
            """;
        async Task<int> PemeAsync(string name, int target, string stage, int sinceDaysAgo, string? set = null)
        {
            var id = await RequestAsync(name, "PEME", target, officerId, stage);
            await SqlAsync($"""
                INSERT INTO "MedicalRequestStatusHistory" ("ClientId", "MedicalRequestId", "FromStatus", "ToStatus", "ChangedAt", "CreatedAt")
                VALUES ({clientId}, {id}, 'Draft', 'PendingApproval', TIMESTAMPTZ '2031-05-01 02:00Z', now()), ({clientId}, {id}, 'PendingApproval', '{stage}', TIMESTAMPTZ '{Now.AddDays(-sinceDaysAgo):yyyy-MM-dd HH:mm}Z', now())
                """);
            if (set is not null)
            {
                await SqlAsync($"""UPDATE "MedicalRequests" SET {set} WHERE "Id" = {id}""");
            }

            return id;
        }

        async Task TestsAsync(int id, params (ProcedureKind Kind, ProcedureStatus Status, int DaysAgo)[] tests)
        {
            await using var scope = Request(officerId);
            var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            db.MedicalRequestProcedures.AddRange(tests.Select((t, i) => new MedicalRequestProcedure
            {
                ClientId = clientId, MedicalRequestId = id, Name = $"Secret test {i}", Kind = t.Kind, SortOrder = i, Status = t.Status,
                StatusChangedAt = Now.AddDays(-t.DaysAgo), CompletedAt = t.Status == ProcedureStatus.Completed ? Now.AddDays(-t.DaysAgo) : null,
            }));
            await db.SaveChangesAsync();
        }

        await PemeAsync("Bravo", 41, "Approved", 3, Appointment(5));
        await PemeAsync("Charlie", 5, "Scheduled", 8, Appointment(-1));
        await PemeAsync("Delta", 5, "Scheduled", 2, Appointment(0));
        await TestsAsync(await PemeAsync("Echo", -1, "InProgress", 6, CheckedIn()),
            (ProcedureKind.Laboratory, ProcedureStatus.Completed, 5), (ProcedureKind.Laboratory, ProcedureStatus.Scheduled, 6), (ProcedureKind.Evaluation, ProcedureStatus.Pending, 6));
        await TestsAsync(await PemeAsync("Foxtrot", 5, "InProgress", 6, CheckedIn()),
            (ProcedureKind.Laboratory, ProcedureStatus.Completed, 5), (ProcedureKind.Laboratory, ProcedureStatus.NotRequired, 4), (ProcedureKind.Evaluation, ProcedureStatus.Pending, 6));
        await PemeAsync("Golf", 5, "ForReview", 2, $"""{Recorded()}, "MedicalResult" = 'PendingFurtherEvaluation', "Clearance" = 'Pending' """);
        await PemeAsync("Echo", 5, "ForReview", 2, $"""{Recorded()}, "MedicalResult" = 'Unfit', "Clearance" = 'NotCleared' """);
        await PemeAsync("Delta", 5, "ForReview", 1); // From before results were recorded.
        await PemeAsync("Bravo", 5, "Completed", 1, $"""
            {Recorded()}, "MedicalResult" = 'FitToWork', "Clearance" = 'Cleared', "ClearanceValidUntil" = DATE '2032-06-10', "CompletedAt" = TIMESTAMPTZ '2031-06-15 23:00Z'
            """);
        await PemeAsync("Bravo", 5, "Cancelled", 1);
    }

    [DatabaseFact]
    public async Task EachPeme_WaitsForOneThing_SinceItsStepBegan()
    {
        await PemesAsync();
        var view = await PemeListAsync(new PemeListInput { PageSize = 50 }, officerId, Permissions.MedicalRequestsViewClearance);

        Assert.Equal(
            [
                ("Alpha", "approval", 0, false), ("Bravo", "confirmation", 3, true), ("Charlie", "missed", 1, false), ("Delta", "appointment", 2, false),
                ("Delta", "results", 1, false), ("Echo", "examination", 6, true), ("Echo", "release", 2, false), ("Foxtrot", "results", 4, false), ("Golf", "evaluation", 2, false),
            ],
            view.Items.Select(p => (p.Name.Split(',')[0], p.WaitingFor!, p.WaitingFor == "approval" ? 0 : p.DaysWaiting!.Value, p.Late)).OrderBy(p => p.Item1).ThenBy(p => p.Item2, StringComparer.Ordinal));
        Assert.Equal(new PemeCountsView(9, 1, 1, 1, 1, 1, 4, 2), view.Counts);
        // Late ones first, then who waits longest.
        Assert.Equal(["Echo", "Bravo"], view.Items.Take(2).Select(p => p.Name.Split(',')[0]));
        Assert.Equal((2, 1), (view.Items[0].Tests, view.Items[0].TestsFinished));
        Assert.Equal(("Harbor Test Clinic", new TimeOnly(9, 0)), (view.Items[1].Clinic!.Name, view.Items[1].AppointmentTime));

        async Task<int> Rows(PemeListInput input) => (await PemeListAsync(input, officerId, Permissions.MedicalRequestsViewClearance)).Total;
        Assert.Equal(view.Counts.Review, await Rows(new PemeListInput { Waiting = "results,evaluation,release" }));
        Assert.Equal(view.Counts.Late, await Rows(new PemeListInput { Late = true }));
        Assert.Equal(7, await Rows(new PemeListInput { Clinic = view.Items[1].Clinic!.Id }));
        Assert.Equal(1, await Rows(new PemeListInput { AppointmentFrom = Today, AppointmentTo = Today }));
    }

    /// <summary>The dashboard reads the requests' own bookings, once the clinic has confirmed them.</summary>
    [DatabaseFact]
    public async Task TheDashboard_ShowsTodaysBookings()
    {
        await PemesAsync();
        async Task<(int Crew, string Slots)> DayAsync()
        {
            await using var provider = TestDatabase.Services(database.RuntimeConnectionString, s => s.AddSingleton<TimeProvider>(new FixedClock(0)));
            await using var scope = TestDatabase.Request(provider, clientId, officerId);
            var dashboard = await scope.ServiceProvider.GetRequiredService<IDashboardQueries>().GetAsync(default);
            Assert.Equal(Today, dashboard.Appointments.Date);
            return (dashboard.Summary.AppointmentsToday, string.Join('|', dashboard.Appointments.Appointments.Select(a => $"{a.Time} {a.CrewCount} {a.Type} {a.Clinic}")));
        }

        // Only Delta's is today.
        Assert.Equal((1, "09:00 1 PEME (Pre-Employment) Harbor Test Clinic"), await DayAsync());

        // Everyone's today: not Bravo's approved one (unconfirmed), nor Golf's (left the company).
        await SqlAsync($"""UPDATE "MedicalRequests" SET "AppointmentDate" = DATE '{Today:yyyy-MM-dd}' WHERE "ClientId" = {clientId} AND "ClinicId" IS NOT NULL""");
        await SqlAsync($"""UPDATE "MedicalRequests" SET "AppointmentStartTime" = TIME '07:30' WHERE "CrewMemberId" = {crew["Charlie"]} AND "Stage" = 'Scheduled'""");
        Assert.Equal((6, "07:30 1 PEME (Pre-Employment) Harbor Test Clinic|09:00 5 PEME (Pre-Employment) Harbor Test Clinic"), await DayAsync());
    }

    [DatabaseFact]
    public async Task WithoutOutcomeAccess_TheReviewStepsAreOne_AndNoOutcomeIsSent()
    {
        await PemesAsync();
        var view = await PemeListAsync(new PemeListInput { PageSize = 50 }, officerId);

        Assert.Equal(["Echo, Test", "Golf, Test"], view.Items.Where(p => p.WaitingFor == "under-review").Select(p => p.Name).Order());
        Assert.Equal(4, view.Counts.Review);
        Assert.DoesNotContain("release", view.WaitingFor);
        Assert.DoesNotContain("evaluation", view.WaitingFor);

        var completed = Assert.Single((await PemeListAsync(new PemeListInput { Completed = true }, officerId)).Items);
        Assert.Equal((new DateOnly(2031, 6, 16), null, null, null), (completed.CompletedOn, completed.WaitingFor, completed.Outcome, completed.ValidUntil));
        var known = Assert.Single((await PemeListAsync(new PemeListInput { Completed = true }, officerId, Permissions.MedicalRequestsViewClearance)).Items);
        Assert.Equal(("cleared", new DateOnly(2032, 6, 10)), (known.Outcome, known.ValidUntil));

        await using var scope = Request(officerId);
        foreach (var completedOnes in new[] { true, false })
        {
            var file = (await Queries(scope, Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove).ExportPemesAsync(new PemeListInput { Completed = completedOnes }, default)).File!;
            var text = Encoding.UTF8.GetString(file.Content);
            foreach (var word in new[] { "Secret test", "Cleared", "Outcome", "Valid Until", "evaluation", "finalize" })
            {
                Assert.DoesNotContain(word, text, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [DatabaseFact]
    public async Task OnlyThePemes_TheViewerMayOpen_AreListedAndCounted()
    {
        await PemesAsync();
        var view = await PemeListAsync(new PemeListInput(), crewingId, Permissions.MedicalRequestsViewClearance);

        Assert.Equal(("Alpha, Test", 1, 1), (Assert.Single(view.Items).Name, view.Total, view.Counts.Open));
    }

    [DatabaseFact]
    public async Task AnotherCompany_SeesNothingOfThis()
    {
        await using var scope = TestDatabase.Request(services, database.DemoClientId, database.DemoUserId);
        var queries = Queries(scope, Permissions.CrewRecordsView, Permissions.MedicalRequestsApprove);

        Assert.Null(await queries.CrewAsync(crew["Alpha"], default));
        Assert.Null((await queries.RequestStartAsync(crew["Alpha"], MedicalCertificate, default)).View);
        Assert.Equal(0, (await queries.CertificatesAsync(new CertificateListInput { Q = code }, default)).View!.Total);
        Assert.Equal(0, (await queries.PemesAsync(new PemeListInput { Q = code }, default)).View!.Total);
        Assert.DoesNotContain((await queries.OptionsAsync(default)).Vessels, v => v.Id == aurora);
        Assert.Null(await PanelAsync("Golf", officerId, Permissions.CrewRecordsView)); // Someone who left.
    }

    // ---- Speed ----

    [DatabaseFact]
    public async Task FiveThousandCrew_AreAnsweredQuickly()
    {
        await RecordAsync("Echo", 100, Both);
        await SqlAsync($"""
            INSERT INTO "CrewMembers" ("ClientId", "EmployeeNumber", "FamilyName", "GivenName", "Position", "Readiness", "IsActive", "AvailableForDeployment", "JoinedOn", "CreatedAt")
            SELECT {clientId}, '{code}-N' || n, 'Many' || n, 'Test', 'Oiler', (SELECT "Readiness" FROM "CrewMembers" WHERE "Id" = {crew["Alpha"]}), TRUE, FALSE, DATE '2030-01-01', now()
            FROM generate_series(1, 5000) n;
            INSERT INTO "MedicalRecordEntries" SELECT (jsonb_populate_record(e, jsonb_build_object('Id', nextval(pg_get_serial_sequence('"MedicalRecordEntries"', 'Id')), 'CrewMemberId', c."Id", 'RecordNumber', 'CMR-2031-' || lpad((500000 + c."Id")::text, 6, '0'), 'IdempotencyKey', gen_random_uuid()))).*
            FROM "CrewMembers" c, "MedicalRecordEntries" e WHERE e."ClientId" = {clientId} AND e."CrewMemberId" = {crew["Echo"]} AND c."ClientId" = {clientId} AND c."FamilyName" LIKE 'Many%';
            INSERT INTO "CrewCertificates" SELECT (jsonb_populate_record(x, jsonb_build_object('Id', nextval(pg_get_serial_sequence('"CrewCertificates"', 'Id')), 'CrewMemberId', c."Id", 'EntryId', n."Id", 'ExpiresOn', DATE '2031-06-01' + (c."Id" % 400)::int))).*
            FROM "CrewMembers" c JOIN "MedicalRecordEntries" n ON n."CrewMemberId" = c."Id", "CrewCertificates" x
            WHERE x."ClientId" = {clientId} AND x."CrewMemberId" = {crew["Echo"]} AND c."ClientId" = {clientId} AND c."FamilyName" LIKE 'Many%';
            INSERT INTO "CrewDeployments" ("ClientId", "CrewMemberId", "VesselId", "Position", "JoiningDate", "Status", "CreatedAt")
            SELECT "ClientId", "Id", {aurora}, 'Oiler', DATE '2031-06-16' + ("Id" % 90)::int, 'Planned', now()
            FROM "CrewMembers" WHERE "ClientId" = {clientId} AND "FamilyName" LIKE 'Many%';
            INSERT INTO "MedicalRequests" ("ClientId", "RequestNumber", "SubmissionNumber", "CrewMemberId", "RequestType", "PurposeId", "Type", "Stage", "Priority",
                "RequestingUnitId", "TargetCompletionDate", "CoverageOverriddenFromPolicy", "ScheduleWarningsAcknowledged", "SubmissionAttested", "RequestedAt", "CreatedAt", "CreatedBy", "RescheduleCount")
            SELECT c."ClientId", 'MR-2031-' || lpad((600000 + row_number() OVER ())::text, 6, '0'), 'IMC-REQ-2031-' || lpad((600000 + row_number() OVER ())::text, 6, '0'), c."Id", 'MedicalService',
                (SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {clientId} AND "Code" = 'PEME'), 'Peme', 'PendingApproval', 'Standard',
                (SELECT min("Id") FROM "RequestingUnits" WHERE "ClientId" = {clientId}), DATE '2031-07-01', FALSE, FALSE, FALSE, now(), now(), {officerId}, 0
            FROM "CrewMembers" c WHERE c."ClientId" = {clientId} AND c."FamilyName" LIKE 'Many%' AND c."Id" % 5 = 0;
            """);
        await SqlAsync("ANALYZE");

        async Task<double> BestAsync(string what, Func<Task> read)
        {
            await read(); // Warm: compiled queries and open connections, as in a running API.
            var times = new List<double>();
            for (var i = 0; i < 5; i++)
            {
                var watch = Stopwatch.StartNew();
                await read();
                times.Add(watch.Elapsed.TotalMilliseconds);
            }

            output.WriteLine($"{what}: {string.Join(", ", times.Select(t => t.ToString("0", CultureInfo.InvariantCulture)))} ms");
            return times.Min();
        }

        // The target is 500 ms (section 7); these bounds only catch a query per crew member, so a busy computer doesn't fail them.
        Assert.True(await BestAsync("Certificates, first page", () => CertificatesAsync(new CertificateListInput { Preset = "to-renew" }, officerId, Permissions.CrewRecordsView, Permissions.MedicalRequestsView)) < 1500);
        Assert.True(await BestAsync("PEME, first page", () => PemeListAsync(new PemeListInput(), officerId)) < 1500);
        Assert.True(await BestAsync("Side panel", () => PanelAsync("Alpha", officerId)) < 500);
        Assert.Equal(10_013, (await CertificatesAsync(new CertificateListInput { Required = true })).Total);
    }

    // ---- Setup ----

    private static string Name(CertificateListItemView item) => item.Crew.Name.Split(',')[0];

    private AsyncServiceScope Request(int? userId = null) => TestDatabase.Request(services, clientId, userId);

    private async Task SqlAsync(string sql) => Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, sql));

    private async Task MaintainAsync()
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ICrewRecordMaintenance>().RunAsync(CancellationToken.None);
    }

    private async Task<int> UserAsync(string role)
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser(code, $"peme.{Guid.NewGuid():N}@demo.example", $"Peme {role}", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    /// <summary>A PEME a year before the expiry, with its certificates; they replace the ones in use.</summary>
    private async Task RecordAsync(string name, int expiresIn, string[] held, CertificateOutcome? drugTest = null)
    {
        await using var scope = Request(officerId);
        var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
        var types = await db.CrewCertificateTypes.ToListAsync();
        var examDate = Today.AddDays(expiresIn).AddYears(-1);
        var entry = new MedicalRecordEntry
        {
            ClientId = clientId, CrewMemberId = crew[name], Kind = RecordEntryKind.MedicalRecord, Source = RecordEntrySource.Manual, Purpose = RecordPurpose.Peme,
            ExamDate = examDate, ExternalProvider = "Harbor Test Clinic", PhysicianName = "Dr. Test Physician", Outcome = FitnessOutcome.FitToWork,
            Coverage = [RecordCoverage.MedicalHistoryExam, RecordCoverage.Certificates],
        };
        var certificates = held.Select(type => new CrewCertificate
        {
            ClientId = clientId, CrewMemberId = crew[name], Entry = entry, CertificateTypeId = types.Single(t => t.Code == type).Id,
            Issuer = "Harbor Test Clinic", Number = "TEST-1", IssuedOn = examDate, ExpiresOn = Today.AddDays(expiresIn),
            Outcome = type == StandardCrewRecords.DrugAlcoholTestCode ? drugTest : null,
        }).ToList();
        entry.Activate(RecordNumber.Format(Today.Year, (crew[name] * 2) + (expiresIn > 300 ? 1 : 0)), officerId, Now, Guid.NewGuid());
        RecordFiling.File(entry, certificates, await db.CrewCertificates.Where(c => c.CrewMemberId == entry.CrewMemberId).ToListAsync(), [], types);
        db.MedicalRecordEntries.Add(entry);
        db.CrewCertificates.AddRange(certificates);
        await db.SaveChangesAsync();
    }

    private async Task<int> RequestAsync(string name, string purpose, int target, int createdBy, string stage = "PendingApproval")
    {
        var number = $"{++requestCount:000000}";
        return await database.ScalarAsync<int>($"""
            INSERT INTO "MedicalRequests" ("ClientId", "RequestNumber", "SubmissionNumber", "CrewMemberId", "RequestType", "PurposeId", "Type", "Stage", "Priority",
                "RequestingUnitId", "TargetCompletionDate", "CoverageOverriddenFromPolicy", "ScheduleWarningsAcknowledged", "SubmissionAttested", "RequestedAt", "CompletedAt", "CreatedAt", "CreatedBy", "RescheduleCount")
            SELECT {clientId}, 'MR-2031-{number}', 'IMC-REQ-2031-{number}', {crew[name]}, 'MedicalService', p."Id", p."ReportingType", '{stage}', 'Standard',
                (SELECT min("Id") FROM "RequestingUnits" WHERE "ClientId" = {clientId}), DATE '{Today.AddDays(target):yyyy-MM-dd}', FALSE, FALSE, FALSE, now(), {(stage == "Completed" ? "now()" : "NULL")}, now(), {createdBy}, 0
            FROM "MedicalRequestPurposes" p WHERE p."ClientId" = {clientId} AND p."Code" = '{purpose}' RETURNING "Id"
            """);
    }

    private PemeCertificateQueryService Queries(AsyncServiceScope scope, params string[] permissions)
    {
        var provider = scope.ServiceProvider;
        return new PemeCertificateQueryService(
            provider.GetRequiredService<IWorkforceStore>(), provider.GetRequiredService<IPemeStore>(), provider.GetRequiredService<IRecordRenewals>(),
            provider.GetRequiredService<ITrackingCountCache>(), provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentClient>(),
            provider.GetRequiredService<ICurrentUser>(), new Granted([Permissions.PemeView, .. permissions]), new FixedClock(daysLater));
    }

    private async Task<CertificateListView> CertificatesAsync(CertificateListInput input, int? userId = null, params string[] permissions)
    {
        await using var scope = Request(userId ?? officerId);
        var answer = await Queries(scope, permissions).CertificatesAsync(input, CancellationToken.None);
        return answer.View ?? throw new InvalidOperationException(JsonSerializer.Serialize(answer.Errors));
    }

    private async Task<CertificateSummaryView> SummaryAsync()
    {
        await using var scope = Request(officerId);
        return await Queries(scope).SummaryAsync(CancellationToken.None);
    }

    private async Task<CertificatePanelView?> PanelAsync(string name, int userId, params string[] permissions)
    {
        await using var scope = Request(userId);
        return await Queries(scope, permissions).CrewAsync(crew[name], CancellationToken.None);
    }

    /// <summary>The Medical Officer may open every request, as an approver.</summary>
    private async Task<PemeListView> PemeListAsync(PemeListInput input, int userId, params string[] permissions)
    {
        await using var scope = Request(userId);
        string[] approver = userId == officerId ? [Permissions.MedicalRequestsApprove] : [];
        var answer = await Queries(scope, [Permissions.MedicalRequestsView, .. approver, .. permissions]).PemesAsync(input, CancellationToken.None);
        return answer.View ?? throw new InvalidOperationException(JsonSerializer.Serialize(answer.Errors));
    }

    private sealed class Granted(params string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }

    private sealed class FixedClock(int daysLater) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now.AddDays(daysLater);
    }
}
