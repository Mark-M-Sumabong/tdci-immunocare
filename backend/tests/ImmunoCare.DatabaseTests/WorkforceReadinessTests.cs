using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.Dashboard;
using ImmunoCare.Application.MedicalRequests;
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
/// Workforce Readiness, Module A2 (workforce-readiness.md), on a real PostgreSQL as the API's runtime account: a
/// hand-counted company with a fixed clock, who may open which request, the settings, and 5,000 crew.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class WorkforceReadinessTests(TestDatabase database, ITestOutputHelper output) : IAsyncLifetime
{
    private static readonly DateOnly Today = new(2031, 6, 16);
    private static readonly DateTimeOffset Now = new DateTimeOffset(2031, 6, 16, 9, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime();

    private readonly string code = $"WR{RandomNumberGenerator.GetHexString(8)}";
    private readonly Dictionary<string, int> crew = [];
    private ServiceProvider services = null!;
    private int clientId;
    private int officerId;
    private int crewingId;
    private int aurora;
    private int borealis;
    private int requestCount;

    /// <summary>Days are from today: "expires" is the certificates' last day, "joins" the planned joining.</summary>
    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        await SqlAsync($"""INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES ('{code}', 'Workforce Test', 'Asia/Manila', TRUE, now())""");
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
            var vessels = new[] { new Vessel { ClientId = clientId, Name = "MV Aurora" }, new Vessel { ClientId = clientId, Name = "MV Borealis" } };
            db.Vessels.AddRange(vessels);
            foreach (var name in new[] { "Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf", "Hotel", "India", "Juliet", "Kilo", "Lima" })
            {
                var member = ClientSeparationTests.NewCrewMember($"{code}-{name[0]}", clientId);
                (member.FamilyName, member.GivenName, member.IsActive) = (name, "Test", name != "Lima");
                db.CrewMembers.Add(member);
                await db.SaveChangesAsync();
                crew[name] = member.Id;
            }

            (aurora, borealis) = (vessels[0].Id, vessels[1].Id);
            void Plan(string name, int vessel, int days, DeploymentStatus status = DeploymentStatus.Planned) => db.CrewDeployments.Add(new CrewDeployment
            {
                ClientId = clientId, CrewMemberId = crew[name], VesselId = vessel, Position = "Cook", JoiningDate = Today.AddDays(days), Status = status,
            });
            Plan("Alpha", aurora, 10);
            Plan("Bravo", borealis, 20);
            Plan("Charlie", borealis, 20);
            Plan("Delta", aurora, 5);
            Plan("Echo", aurora, 3);
            Plan("Foxtrot", borealis, 4);
            Plan("Golf", borealis, 7);
            Plan("Hotel", aurora, -90, DeploymentStatus.Onboard);
            Plan("Hotel", borealis, 40);
            Plan("India", aurora, -3);
            Plan("Juliet", aurora, -50);
            Plan("Juliet", borealis, 15);
            Plan("Juliet", borealis, 2, DeploymentStatus.Cancelled);
            Plan("Lima", aurora, 1);
            await db.SaveChangesAsync();
        }

        await RecordAsync("Alpha", FitnessOutcome.FitToWork, 200);
        await RecordAsync("Bravo", FitnessOutcome.FitToWork, 19);
        await RecordAsync("Charlie", FitnessOutcome.FitToWork, 20);
        await RecordAsync("Delta", FitnessOutcome.FitWithRestrictions, 200);
        await RecordAsync("Echo", FitnessOutcome.Unfit, 200, withClearance: false);
        await RecordAsync("Foxtrot", FitnessOutcome.Pending, 200, withClearance: false);
        await RecordAsync("Hotel", FitnessOutcome.FitToWork, 200);
        await RecordAsync("India", FitnessOutcome.FitToWork, 200);
        await RecordAsync("Kilo", FitnessOutcome.FitToWork, -1);
        await RecordAsync("Lima", FitnessOutcome.FitToWork, 200);
        await MaintainAsync();

        // Foxtrot's finishes in time, Golf's two days late, and a vaccination doesn't help Juliet.
        await RequestAsync("Foxtrot", "FIT-TO-WORK", 2, crewingId);
        await RequestAsync("Golf", "PEME", 9, officerId);
        await RequestAsync("Juliet", "VACCINATION", 5, crewingId);
        await RequestAsync("Echo", "PEME", 1, crewingId, "Cancelled");
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    [DatabaseFact]
    public async Task TheList_TellsWhoCanJoin_AndWhatIsInTheWay()
    {
        var rows = (await ListAsync(new WorkforceListInput { Sort = "name", PageSize = 50 })).Items;

        Assert.Equal(
            [
                ("Alpha", "ready-for-onboarding", "ready-to-join", 10, null, null, "none", false),
                ("Bravo", "ready-for-onboarding", "expires-before-joining", 20, "expires-before-joining", Today.AddDays(19), "none", true),
                ("Charlie", "ready-for-onboarding", "ready-to-join", 20, null, null, "none", false),
                ("Delta", "ready-with-restrictions", "ready-with-restrictions", 5, null, null, "none", false),
                ("Echo", "not-ready", "not-ready", 3, "not-cleared", null, "none", true),
                ("Foxtrot", "not-ready", "not-ready", 4, "not-cleared", null, "in-time", false),
                ("Golf", "not-ready", "not-ready", 7, "no-record", null, "late", true),
                ("Hotel", "ready-for-onboarding", "ready-to-join", 40, null, null, "none", false),
                ("India", "ready-for-onboarding", "overdue", -3, null, null, "none", false),
                // The old plan of 50 days ago doesn't hide the joining in 15.
                ("Juliet", "not-ready", "not-ready", 15, "no-record", null, "none", true),
                ("Kilo", "expired", null, null, "certificate-expired", (DateOnly?)Today.AddDays(-1), "none", false),
            ],
            rows.Select(r => (r.Name.Split(',')[0], r.Readiness, r.Joining?.Readiness, r.Joining?.DaysToJoining, r.MainBlocker?.Code, r.MainBlocker?.ExpiresOn, r.Progress, r.NeedsAttention)));
        var hotel = rows.Single(r => r.CrewId == crew["Hotel"]);
        Assert.Equal((aurora, borealis), (hotel.Vessel!.Id, hotel.Joining!.Vessel.Id));
        Assert.Equal("Medical Certificate", rows[1].MainBlocker!.Certificate);
    }

    [DatabaseFact]
    public async Task EachTile_CountsTheRowsItOpens()
    {
        var summary = await SummaryAsync();

        Assert.Equal((11, 6, 8, 4, 4, 2, 1),
            (summary.Crew, summary.ReadyNow.Count, summary.JoiningSoon, summary.NeedsAttention, summary.Blockers.Count(b => b.Count > 0), summary.ExpiringSoon, summary.Overdue));
        async Task<int> Rows(WorkforceListInput input) => (await ListAsync(input)).Total;
        Assert.Equal(summary.ReadyNow.Count, await Rows(new WorkforceListInput { Preset = "ready-now" }));
        Assert.Equal(summary.JoiningSoon, await Rows(new WorkforceListInput { Preset = "joining-soon" }));
        Assert.Equal(summary.ReadyToJoin.Count, await Rows(new WorkforceListInput { Preset = "ready-to-join" }));
        Assert.Equal(summary.NeedsAttention, await Rows(new WorkforceListInput { Preset = "needs-attention" }));
        Assert.Equal(summary.ExpiringSoon, await Rows(new WorkforceListInput { Preset = "expiring-soon" }));
        Assert.Equal(summary.Overdue, await Rows(new WorkforceListInput { OnJoining = "overdue" }));
        foreach (var slice in summary.Readiness)
        {
            Assert.Equal(slice.Count, await Rows(new WorkforceListInput { Readiness = slice.Code }));
        }

        foreach (var bar in summary.Blockers)
        {
            Assert.Equal(bar.Count, await Rows(new WorkforceListInput { Blocker = bar.Code }));
        }

        foreach (var week in summary.Weeks)
        {
            Assert.Equal(week.Ready + week.NotReady, await Rows(new WorkforceListInput { JoiningFrom = week.From, JoiningTo = week.To }));
        }

        Assert.Equal(2, summary.Vessels.Count);
        foreach (var vessel in summary.Vessels)
        {
            Assert.Equal(vessel.JoiningSoon, await Rows(new WorkforceListInput { JoiningVessel = vessel.Vessel.Id, Preset = "joining-soon" }));
        }
    }

    [DatabaseFact]
    public async Task Pages_CoverEveryone_Once_StartingWithWhoNeedsAttention()
    {
        var names = new List<string>();
        for (var page = 1; page <= 4; page++)
        {
            names.AddRange((await ListAsync(new WorkforceListInput { Page = page, PageSize = 3 })).Items.Select(i => i.Name[..1]));
        }

        Assert.Equal("EGJBFDACHIK", string.Concat(names));
    }

    [DatabaseFact]
    public async Task ARequest_IsNamedOnlyToWhoMayOpenIt()
    {
        // The Crewing Officer raised Foxtrot's; Golf's is the Medical Officer's.
        var crewing = (await ListAsync(new WorkforceListInput { Sort = "name", PageSize = 50 }, crewingId, Permissions.MedicalRequestsView)).Items;
        Assert.StartsWith("IMC-REQ-2031-", crewing.Single(r => r.CrewId == crew["Foxtrot"]).Request!.RequestNumber, StringComparison.Ordinal);
        Assert.Equal(("late", null), (crewing.Single(r => r.CrewId == crew["Golf"]).Progress, crewing.Single(r => r.CrewId == crew["Golf"]).Request));

        var approver = (await ListAsync(new WorkforceListInput(), officerId, Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove)).Items;
        Assert.Equal(Today.AddDays(9), approver.Single(r => r.CrewId == crew["Golf"]).Request!.TargetDate);

        // Without the right to see requests at all, not even one's own.
        Assert.All((await ListAsync(new WorkforceListInput(), crewingId)).Items, r => Assert.Null(r.Request));
        var panel = await CrewAsync("Foxtrot", crewingId);
        Assert.Empty(panel!.Requests);
        Assert.Equal("in-time", panel.Crew.Progress);
    }

    [DatabaseFact]
    public async Task ThePanel_ListsEveryBlocker_AndNothingClinical()
    {
        var echo = (await CrewAsync("Echo", crewingId, Permissions.MedicalRequestsView))!;

        Assert.Equal(["not-cleared", "certificate-missing"], echo.Blockers.Select(b => b.Code));
        Assert.Equal(Today.AddDays(3), echo.CoverUntil);
        Assert.Contains(echo.Certificates, c => c is { Name: "Medical Certificate", Status: "valid", Critical: true });
        var text = JsonSerializer.Serialize(echo);
        Assert.DoesNotContain("Unfit", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Test Physician", text, StringComparison.Ordinal);
        Assert.Null((await CrewAsync("India", crewingId))!.CoverUntil);
    }

    [DatabaseFact]
    public async Task ARequestPastItsTarget_IsLate_UntilAnotherIsInTime()
    {
        async Task<(string, bool, DateOnly?)> EchoAsync()
        {
            var echo = (await ListAsync(new WorkforceListInput { PageSize = 50 }, crewingId, Permissions.MedicalRequestsView)).Items.Single(r => r.CrewId == crew["Echo"]);
            return (echo.Progress, echo.NeedsAttention, echo.Request?.TargetDate);
        }

        await RequestAsync("Echo", "FIT-TO-WORK", -5, crewingId);
        Assert.Equal(("late", true, (DateOnly?)Today.AddDays(-5)), await EchoAsync());

        await RequestAsync("Echo", "FIT-TO-WORK", 2, crewingId);
        Assert.Equal(("in-time", false, (DateOnly?)Today.AddDays(2)), await EchoAsync());
    }

    [DatabaseFact]
    public async Task SomeoneWhoLeft_AndAnotherCompany_AreNotFound()
    {
        Assert.Null(await CrewAsync("Lima", officerId));
        await using var scope = TestDatabase.Request(services, database.DemoClientId, database.DemoUserId);
        var queries = Queries(scope);
        Assert.Null(await queries.CrewAsync(crew["Alpha"], default));
        Assert.Null(await queries.RequestStartAsync(crew["Alpha"], default));
        Assert.Equal(0, (await queries.ListAsync(new WorkforceListInput { Q = code }, default)).View!.Total);
        Assert.DoesNotContain((await queries.FilterOptionsAsync(default)).Vessels, v => v.Id == aurora);
    }

    [DatabaseFact]
    public async Task ARequestsStart_HasThePurposeThatRenews()
    {
        await using var scope = Request(crewingId);
        var start = (await Queries(scope).RequestStartAsync(crew["Alpha"], default))!;

        Assert.Equal(crew["Alpha"], start.Crew.Id);
        Assert.Equal("PEME", await database.ScalarAsync<string>($"""SELECT "Code" FROM "MedicalRequestPurposes" WHERE "Id" = {start.PurposeId}"""));
    }

    [DatabaseFact]
    public async Task TheMargin_MovesTheLine_AndTheDatabaseChecksTheSettings()
    {
        async Task<string> Charlie() => (await ListAsync(new WorkforceListInput { Q = "Charlie" })).Items.Single().Joining!.Readiness;
        Assert.Equal("ready-to-join", await Charlie());
        await SqlAsync($"""UPDATE "Clients" SET "ReadinessMarginDays" = 1 WHERE "Id" = {clientId}""");
        Assert.Equal("expires-before-joining", await Charlie());

        const string CheckViolation = "23514";
        foreach (var wrong in new[] { "\"ReadinessMarginDays\" = -1", "\"ReadinessMarginDays\" = 731", "\"ReadinessTargetPercent\" = 0", "\"ReadinessTargetPercent\" = 101" })
        {
            Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "Clients" SET {wrong} WHERE "Id" = {clientId}"""));
        }
    }

    [DatabaseFact]
    public async Task TheDashboardsAttentionList_IsThisPages_AndNamesNobodyWithoutItsPermission()
    {
        await using var scope = Request(officerId);
        var page = await ListAsync(new WorkforceListInput { Preset = "needs-attention" });
        var attention = await Queries(scope).AttentionAsync(3, CancellationToken.None);

        Assert.Equal((4, 4), (page.Total, attention.Total));
        Assert.Equal(page.Items.Take(3).Select(r => r.CrewId), attention.Rows!.Select(r => r.CrewId));
        Assert.All(attention.Rows!, r => Assert.NotNull(r.Joining));

        var numberOnly = await ServiceFor(scope, Permissions.DashboardView).AttentionAsync(3, CancellationToken.None);
        Assert.Equal(4, numberOnly.Total);
        Assert.Null(numberOnly.Rows);
    }

    [DatabaseFact]
    public async Task TheDashboard_AgreesWithThisPage_AndTheRecordsHub()
    {
        var page = await SummaryAsync();
        await using var scope = Request(officerId);
        var figures = await scope.ServiceProvider.GetRequiredService<IDashboardReadiness>().GetAsync(Today, 6, CancellationToken.None);
        var hub = await scope.ServiceProvider.GetRequiredService<ICrewRecordStore>().CountsAsync(Today, CancellationToken.None);

        // Foxtrot, Golf and Juliet have an open request; Echo's was cancelled, and Kilo has none.
        Assert.Equal((page.Crew, page.ReadyNow.Count, 3, 2), (figures.TotalCrew, figures.ReadyCrew.Count, figures.InProcess, figures.ForAction));
        Assert.Equal(page.TargetPercent, figures.TargetPercent);
        Assert.Equal(DashboardMath.Percent(hub.Compliant, hub.Crew), figures.CompliantPercent);
        Assert.Equal(["medical-certificate", "fit-to-work-clearance"], figures.Certificates.Select(c => c.Key));
        Assert.Equal((6, "2031-06", figures.ReadyPercent), (figures.Trend.Count, figures.Trend[^1].Month, figures.Trend[^1].ReadyPercent));
    }

    /// <summary>In a transaction that is never committed: the demo company is shared with other tests.</summary>
    [DatabaseFact]
    public async Task DemoJoinings_AreGivenOnce_AndOnlyToCrewWithoutAnAssignment()
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
        var seeder = scope.ServiceProvider.GetRequiredService<IDemoJoiningSeeder>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        Task<List<CrewDeployment>> CurrentAsync() => db.CrewDeployments.IgnoreQueryFilters().AsNoTracking()
            .Where(d => d.ClientId == database.DemoClientId && (d.Status == DeploymentStatus.Planned || d.Status == DeploymentStatus.Onboard)).ToListAsync();

        var before = await CurrentAsync();
        var first = await seeder.SeedAsync(CancellationToken.None);
        var added = (await CurrentAsync()).ExceptBy(before.Select(d => d.Id), d => d.Id).ToList();

        Assert.True(first is { Ready: true, VesselsAdded: 0, Planned: > 0, Overdue: > 0, Onboard: > 0 });
        Assert.Equal(first.Planned + first.Overdue + first.Onboard, added.Count);
        Assert.Equal(added.Count, added.Select(d => d.CrewMemberId).Except(before.Select(d => d.CrewMemberId)).Count());
        var active = await db.CrewMembers.IgnoreQueryFilters().Where(c => c.ClientId == database.DemoClientId && c.IsActive).Select(c => c.Id).ToListAsync();
        Assert.Empty(added.Select(d => d.CrewMemberId).Except(active));

        Assert.Equal(new DemoJoiningSeedResult(true, 0, 0, 0, 0), await seeder.SeedAsync(CancellationToken.None));

        // A database seeded before the demo data had vessels.
        await db.MedicalRequests.IgnoreQueryFilters().Where(r => r.ClientId == database.DemoClientId && r.DeploymentId != null)
            .ExecuteUpdateAsync(r => r.SetProperty(x => x.DeploymentId, (int?)null));
        await db.CrewDeployments.IgnoreQueryFilters().Where(d => d.ClientId == database.DemoClientId).ExecuteDeleteAsync();
        await db.Vessels.IgnoreQueryFilters().Where(v => v.ClientId == database.DemoClientId).ExecuteDeleteAsync();
        db.ChangeTracker.Clear();
        Assert.True(await seeder.SeedAsync(CancellationToken.None) is { Ready: true, VesselsAdded: 6, Planned: > 0 });
    }

    [DatabaseFact]
    public async Task FiveThousandCrew_AreAnsweredQuickly()
    {
        await SqlAsync($"""
            INSERT INTO "CrewMembers" ("ClientId", "EmployeeNumber", "FamilyName", "GivenName", "Position", "Readiness", "IsActive", "AvailableForDeployment", "JoinedOn", "CreatedAt")
            SELECT {clientId}, '{code}-N' || n, 'Many' || n, 'Test', 'Oiler', (SELECT "Readiness" FROM "CrewMembers" WHERE "Id" = {crew["Alpha"]}), TRUE, FALSE, DATE '2030-01-01', now()
            FROM generate_series(1, 5000) n;
            INSERT INTO "CrewMedicalProfiles" ("ClientId", "CrewMemberId", "MedicalStatus", "CriticalMissing", "NonCriticalMissing", "CriticalExpiry", "RequiredTypeIds", "CreatedAt")
            SELECT "ClientId", "Id", CASE WHEN "Id" % 3 = 0 THEN 'Unfit' ELSE 'FitToWork' END, "Id" % 5 = 0, FALSE, DATE '2031-06-16' + ("Id" % 400)::int, ARRAY[]::integer[], now()
            FROM "CrewMembers" WHERE "ClientId" = {clientId} AND "FamilyName" LIKE 'Many%';
            INSERT INTO "CrewDeployments" ("ClientId", "CrewMemberId", "VesselId", "Position", "JoiningDate", "Status", "CreatedAt")
            SELECT "ClientId", "Id", {aurora}, 'Oiler', DATE '2031-06-16' + ("Id" % 90)::int, 'Planned', now()
            FROM "CrewMembers" WHERE "ClientId" = {clientId} AND "FamilyName" LIKE 'Many%';
            INSERT INTO "MedicalRequests" ("ClientId", "RequestNumber", "SubmissionNumber", "CrewMemberId", "RequestType", "PurposeId", "Type", "Stage", "Priority",
                "RequestingUnitId", "TargetCompletionDate", "CoverageOverriddenFromPolicy", "ScheduleWarningsAcknowledged", "SubmissionAttested", "RequestedAt", "CreatedAt", "CreatedBy", "RescheduleCount")
            SELECT c."ClientId", 'MR-2031-' || lpad((500000 + row_number() OVER ())::text, 6, '0'), 'IMC-REQ-2031-' || lpad((500000 + row_number() OVER ())::text, 6, '0'), c."Id", 'MedicalService',
                (SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {clientId} AND "Code" = 'PEME'), 'Peme', 'PendingApproval', 'Standard',
                (SELECT min("Id") FROM "RequestingUnits" WHERE "ClientId" = {clientId}), DATE '2031-07-01', FALSE, FALSE, FALSE, now(), now(), {officerId}, 0
            FROM "CrewMembers" c WHERE c."ClientId" = {clientId} AND c."FamilyName" LIKE 'Many%' AND c."Id" % 6 = 0;
            """);

        await ListAsync(new WorkforceListInput()); // Warm: compiled queries and open connections, as in a running API.
        var times = new List<double>();
        for (var i = 0; i < 5; i++)
        {
            var watch = Stopwatch.StartNew();
            Assert.Equal(5011, (await ListAsync(new WorkforceListInput())).Total);
            times.Add(watch.Elapsed.TotalMilliseconds);
        }

        // The target is 500 ms (section 7); this bound only catches a query per crew member, so a busy computer doesn't fail it.
        output.WriteLine($"5,000 crew: {string.Join(", ", times.Select(t => $"{t:0} ms"))}");
        Assert.True(times.Min() < 1500, $"The list took {times.Min():0} ms at best.");

        // The dashboard isn't kept for a minute like the summary, so it must be quick too.
        await using var scope = Request(officerId);
        var dashboard = scope.ServiceProvider.GetRequiredService<IDashboardReadiness>();
        await dashboard.GetAsync(Today, 6, CancellationToken.None);
        var second = Stopwatch.StartNew();
        await dashboard.GetAsync(Today, 6, CancellationToken.None);
        output.WriteLine($"The dashboard's readiness: {second.ElapsedMilliseconds} ms");
        Assert.True(second.ElapsedMilliseconds < 3000, $"The dashboard's readiness took {second.ElapsedMilliseconds} ms.");
    }

    // ---- Setup ----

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
            new NewUser(code, $"workforce.{Guid.NewGuid():N}@demo.example", $"Workforce {role}", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    /// <summary>An exam a year before the expiry, with its certificates.</summary>
    private async Task RecordAsync(string name, FitnessOutcome outcome, int expiresIn, bool withClearance = true)
    {
        await using var scope = Request(officerId);
        var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
        var types = await db.CrewCertificateTypes.ToListAsync();
        var examDate = Today.AddDays(expiresIn).AddYears(-1);
        var entry = new MedicalRecordEntry
        {
            ClientId = clientId, CrewMemberId = crew[name], Kind = RecordEntryKind.MedicalRecord, Source = RecordEntrySource.Manual, Purpose = RecordPurpose.Peme,
            ExamDate = examDate, ExternalProvider = "Harbor Test Clinic", PhysicianName = "Dr. Test Physician", Outcome = outcome,
            Coverage = [RecordCoverage.MedicalHistoryExam, RecordCoverage.Certificates],
            RestrictionSummary = outcome == FitnessOutcome.FitWithRestrictions ? "No work at heights, for the test." : null,
        };
        string[] held = withClearance
            ? [StandardCrewRecords.MedicalCertificateCode, StandardCrewRecords.FitToWorkClearanceCode]
            : [StandardCrewRecords.MedicalCertificateCode];
        var certificates = held.Select(type => new CrewCertificate
        {
            ClientId = clientId, CrewMemberId = crew[name], Entry = entry, CertificateTypeId = types.Single(t => t.Code == type).Id,
            Issuer = "Harbor Test Clinic", Number = "TEST-1", IssuedOn = examDate, ExpiresOn = Today.AddDays(expiresIn),
        }).ToList();
        entry.Activate(RecordNumber.Format(Today.Year, crew[name]), officerId, Now, Guid.NewGuid());
        RecordFiling.File(entry, certificates, [], [], types);
        db.MedicalRecordEntries.Add(entry);
        db.CrewCertificates.AddRange(certificates);
        await db.SaveChangesAsync();
    }

    private Task RequestAsync(string name, string purpose, int target, int createdBy, string stage = "PendingApproval")
    {
        var number = $"{++requestCount:000000}";
        return SqlAsync($"""
            INSERT INTO "MedicalRequests" ("ClientId", "RequestNumber", "SubmissionNumber", "CrewMemberId", "RequestType", "PurposeId", "Type", "Stage", "Priority",
                "RequestingUnitId", "TargetCompletionDate", "CoverageOverriddenFromPolicy", "ScheduleWarningsAcknowledged", "SubmissionAttested", "RequestedAt", "CreatedAt", "CreatedBy", "RescheduleCount")
            SELECT {clientId}, 'MR-2031-{number}', 'IMC-REQ-2031-{number}', {crew[name]}, 'MedicalService', p."Id", p."ReportingType", '{stage}', 'Standard',
                (SELECT min("Id") FROM "RequestingUnits" WHERE "ClientId" = {clientId}), DATE '{Today.AddDays(target):yyyy-MM-dd}', FALSE, FALSE, FALSE, now(), now(), {createdBy}, 0
            FROM "MedicalRequestPurposes" p WHERE p."ClientId" = {clientId} AND p."Code" = '{purpose}'
            """);
    }

    private static WorkforceQueryService Queries(AsyncServiceScope scope, params string[] permissions) => ServiceFor(scope, [Permissions.WorkforceView, .. permissions]);

    private static WorkforceQueryService ServiceFor(AsyncServiceScope scope, params string[] permissions)
    {
        var provider = scope.ServiceProvider;
        return new WorkforceQueryService(
            provider.GetRequiredService<IWorkforceStore>(), provider.GetRequiredService<IRecordRenewals>(), provider.GetRequiredService<ITrackingCountCache>(),
            provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentClient>(), provider.GetRequiredService<ICurrentUser>(),
            new Granted(permissions), new FixedClock());
    }

    private async Task<WorkforceListView> ListAsync(WorkforceListInput input, int? userId = null, params string[] permissions)
    {
        await using var scope = Request(userId ?? officerId);
        var answer = await Queries(scope, permissions).ListAsync(input, CancellationToken.None);
        return answer.View ?? throw new InvalidOperationException(JsonSerializer.Serialize(answer.Errors));
    }

    private async Task<WorkforceSummaryView> SummaryAsync()
    {
        await using var scope = Request(officerId);
        return await Queries(scope).SummaryAsync(CancellationToken.None);
    }

    private async Task<WorkforceCrewView?> CrewAsync(string name, int userId, params string[] permissions)
    {
        await using var scope = Request(userId);
        return await Queries(scope, permissions).CrewAsync(crew[name], CancellationToken.None);
    }

    private sealed class Granted(params string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
