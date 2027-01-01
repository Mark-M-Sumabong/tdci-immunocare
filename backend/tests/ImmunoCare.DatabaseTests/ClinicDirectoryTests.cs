using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Clinics;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Clinic Management's reads, Module A2 (clinic-management.md), on a real PostgreSQL as the API's runtime account: a
/// hand-counted company with a fixed clock, the wizard's own calendar beside this one, other companies, and the speed.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ClinicDirectoryTests(TestDatabase shared, ITestOutputHelper output) : ClinicCompanyTests(shared)
{
    [DatabaseFact]
    public async Task TheDirectory_IsWhatWasCountedByHand()
    {
        var list = await ListAsync(new ClinicListInput());

        Assert.Equal(["Closed", "Harbor", "New"], list.Items.Select(i => i.Name));
        var harbor = list.Items[1];
        // Today's second slot, then 21 weekdays without the closure: 1 + 20 × 2 slots, 3 of them booked.
        Assert.Equal(("active", 3, 7.3m, Today, Today.AddDays(300)), (harbor.Status, harbor.Booked, harbor.BookedPercent!.Value, harbor.NextOpenDay!.Value, harbor.ContractUntil!.Value));
        Assert.Equal(["appointments-affected", "accreditation-expiring"], harbor.Attention);
        Assert.Equal(["PEME"], await ServiceCodesAsync(harbor));
        Assert.Equal(["appointments-affected"], list.Items[0].Attention);
        Assert.Equal(["no-services", "no-hours", "no-contract"], list.Items[2].Attention);

        await using var scope = TestDatabase.Request(services, clientId, officerId);
        var summary = await Directory(scope).SummaryAsync(default);
        Assert.Equal(new ClinicTilesView(3, 1, 4, 2, 7.3m, 3, 0), summary);
        Assert.Equal(["Closed", "Harbor"], (await ListAsync(new ClinicListInput { Preset = "booked" })).Items.Select(i => i.Name));
    }

    [DatabaseFact]
    public async Task AMissingPrice_IsOnlyToldToThoseWhoSeeCosts()
    {
        Assert.Contains("no-prices", (await ListAsync(new ClinicListInput { Q = "Harbor" }, Permissions.MedicalRequestsViewCost)).Items.Single().Attention);

        // Every package Harbor can deliver gets a price: one from before today, one from today on.
        await SqlAsync($"""
            INSERT INTO "ClinicPriceListItems" ("ClientId", "ClinicId", "ItemCode", "ItemName", "Kind", "PackageId", "InclusionId", "Price", "Currency", "EffectiveFrom", "Version", "SortOrder", "CreatedAt")
            SELECT p."ClientId", {clinics["Harbor"]}, 'P' || p."Id", p."Name", 'Inclusion', p."Id", (SELECT min(i."Id") FROM "MedicalPackageInclusions" i WHERE i."PackageId" = p."Id"),
                1250.5, 'PHP', DATE '{Today:yyyy-MM-dd}', 1, 1, now()
            FROM "MedicalPackages" p WHERE p."ClientId" = {clientId} AND EXISTS (SELECT 1 FROM "MedicalPackageInclusions" i WHERE i."PackageId" = p."Id");
            """);
        Assert.DoesNotContain("no-prices", (await ListAsync(new ClinicListInput { Q = "Harbor" }, Permissions.MedicalRequestsViewCost)).Items.Single().Attention);

        await using var scope = TestDatabase.Request(services, clientId, officerId);
        var prices = (await Directory(scope, Permissions.MedicalRequestsViewCost).PricesAsync(clinics["Harbor"], default))!;
        Assert.All(prices.Items, i => Assert.Equal(("1250.50", "current", 1), (i.Versions.Single().Price, i.Status, i.Covers.Count)));
        Assert.Empty(prices.UnpricedPackages);
        // What a new price can cover is what the change will accept.
        Assert.All(prices.Items, i => Assert.Subset(prices.Packages.Single(p => p.Id == i.Package.Id).Inclusions.ToHashSet(), i.Covers.ToHashSet()));
    }

    [DatabaseFact]
    public async Task Appointments_NameTheOnesTheViewerMayOpen_AndCountTheRest()
    {
        async Task<ClinicAppointmentsView> AsAsync(int userId, bool affected, params string[] permissions)
        {
            await using var scope = TestDatabase.Request(services, clientId, userId);
            return (await Directory(scope, permissions).AppointmentsAsync(clinics["Harbor"], affected, null, null, default)).View!;
        }

        var own = await AsAsync(crewingId, false, Permissions.MedicalRequestsView);
        Assert.Equal([requests["mine"], requests["tuesday"]], own.Items.Select(i => i.RequestId));
        Assert.Equal(("closed", null, 1), (own.Items[0].Problem, own.Items[1].Problem, own.Hidden));

        var all = await AsAsync(officerId, true, Permissions.MedicalRequestsView, Permissions.MedicalRequestsViewAll);
        Assert.Equal([requests["mine"], requests["theirs"]], all.Items.Select(i => i.RequestId));
        Assert.Equal((crewId, 0), (all.Items[0].CrewId, all.Hidden));

        var none = await AsAsync(crewingId, false);
        Assert.Equal((0, 3), (none.Total, none.Hidden));
    }

    [DatabaseFact]
    public async Task TheCalendar_IsTheOneOfCreateMedicalRequest()
    {
        await using var scope = TestDatabase.Request(services, clientId, crewingId);
        var wizard = new ClinicAvailabilityService(scope.ServiceProvider.GetRequiredService<IClinicScheduleStore>(), new FixedClock());
        var month = (await Directory(scope).CalendarAsync(clinics["Harbor"], "2031-06", default)).View!;

        Assert.True(month.Offered);
        Assert.Equal((await wizard.GetMonthAsync(clinics["Harbor"], new(2031, 6, 1), null, default))!.Days.Select(d => (d.Date, d.Status)), month.Days.Select(d => (d.Date, d.Status)));
        foreach (var day in month.Days)
        {
            Assert.Equal((await wizard.GetSlotsAsync(clinics["Harbor"], day.Date, null, default))!.Slots.Select(s => (s.StartTime, s.Status)), day.Slots.Select(s => (s.StartTime, s.Status)));
        }

        var wednesday = month.Days[17];
        Assert.Equal((Today.AddDays(2), "closed", "Fiesta", 2, 2), (wednesday.Date, wednesday.Status, wednesday.ClosureReason, wednesday.Booked, wednesday.Affected));
        // The one that began today still counts in its day.
        Assert.Equal((1, 2), (month.Days[15].Booked, month.Days[15].Capacity));
    }

    [DatabaseFact]
    public async Task OneClinic_HasItsDetails_AndNoOtherCompanySeesIt()
    {
        await using (var scope = TestDatabase.Request(services, clientId, crewingId))
        {
            var harbor = (await Directory(scope).GetAsync(clinics["Harbor"], default))!;
            Assert.Equal((3, 2), (harbor.UpcomingAppointments, harbor.AffectedAppointments));
            Assert.Equal("Fiesta", Assert.Single(harbor.Closures).Reason);
            Assert.Equal("Cara Contact", Assert.Single(harbor.Contacts).Name);
            var change = Assert.Single(harbor.StatusChanges);
            Assert.Equal(("not-accredited", "active", $"Clinic {SystemRoles.MedicalOfficer}"), (change.From, change.To, change.By));
            Assert.Equal(await database.ScalarAsync<string>($"""SELECT xmin::text FROM "Clinics" WHERE "Id" = {clinics["Harbor"]}"""), harbor.Version.ToString());
            Assert.Equal("current", Assert.Single((await Directory(scope).ContractsAsync(clinics["Harbor"], default))!.Items).Status);
        }

        await using var other = TestDatabase.Request(services, database.DemoClientId, database.DemoUserId);
        string[] everything = [.. Permissions.All.Select(p => p.Code)];
        var directory = Directory(other, everything);
        Assert.Null(await directory.GetAsync(clinics["Harbor"], default));
        Assert.Null((await directory.CalendarAsync(clinics["Harbor"], null, default)).View);
        Assert.Null((await directory.AppointmentsAsync(clinics["Harbor"], false, null, null, default)).View);
        Assert.Null(await directory.PricesAsync(clinics["Harbor"], default));
        Assert.Null(await directory.ContractsAsync(clinics["Harbor"], default));
        Assert.DoesNotContain((await directory.ListAsync(new ClinicListInput { PageSize = 50 }, default)).View!.Items, i => clinics.ContainsValue(i.Id));
    }

    [DatabaseFact]
    public async Task TwoHundredClinics_WithTwentyThousandAppointments_AreAnsweredQuickly()
    {
        await SqlAsync($"""
            INSERT INTO "Clinics" ("ClientId", "Name", "City", "TimeZoneId", "SlotLengthMinutes", "CapacityPerSlot", "IsAccredited", "IsActive", "CreatedAt")
            SELECT {clientId}, 'Many ' || lpad(n::text, 3, '0'), 'City ' || n % 9, 'Asia/Manila', 30, 4, TRUE, TRUE, now() FROM generate_series(1, 200) n;
            INSERT INTO "ClinicOperatingHours" ("ClientId", "ClinicId", "DayOfWeek", "OpensAt", "ClosesAt", "CreatedAt")
            SELECT c."ClientId", c."Id", h."DayOfWeek", TIME '08:00', TIME '17:00', now()
            FROM "Clinics" c, "ClinicOperatingHours" h WHERE c."ClientId" = {clientId} AND c."Name" LIKE 'Many%' AND h."ClinicId" = {clinics["Harbor"]};
            INSERT INTO "ClinicServiceTypes" ("ClientId", "ClinicId", "ServiceTypeId", "CreatedAt")
            SELECT "ClientId", "Id", {pemeId}, now() FROM "Clinics" WHERE "ClientId" = {clientId} AND "Name" LIKE 'Many%';
            WITH clinic AS (SELECT "Id", row_number() OVER (ORDER BY "Id") - 1 AS place FROM "Clinics" WHERE "ClientId" = {clientId} AND "Name" LIKE 'Many%')
            INSERT INTO "MedicalRequests" ({RequestColumns})
            SELECT {clientId}, 'MR-2031-' || 500000 + n, 'IMC-REQ-2031-' || 500000 + n, {crewId}, 'MedicalService', p."Id", p."ReportingType", 'Scheduled', 'Standard',
                (SELECT min("Id") FROM "RequestingUnits" WHERE "ClientId" = {clientId}), DATE '2031-09-01', FALSE, FALSE, FALSE, now(), now(), {officerId}, 0,
                clinic."Id", DATE '2031-06-17' + (n % 60)::int, TIME '08:00' + (n / 200 % 18) * INTERVAL '30 minutes', 'Asia/Manila'
            FROM generate_series(0, 19999) n JOIN clinic ON clinic.place = n % 200 JOIN "MedicalRequestPurposes" p ON p."ClientId" = {clientId} AND p."Code" = 'PEME';
            INSERT INTO "MedicalRequestServices" ("ClientId", "MedicalRequestId", "ServiceTypeId", "CreatedAt")
            SELECT "ClientId", "Id", {pemeId}, now() FROM "MedicalRequests" WHERE "ClientId" = {clientId} AND "SubmissionNumber" LIKE 'IMC-REQ-2031-5%';
            ANALYZE "MedicalRequests"; ANALYZE "MedicalRequestServices";
            """);

        await ListAsync(new ClinicListInput(), Permissions.MedicalRequestsViewCost); // Warm, as in a running API.
        var times = new List<double>();
        for (var i = 0; i < 5; i++)
        {
            var watch = Stopwatch.StartNew();
            Assert.Equal(203, (await ListAsync(new ClinicListInput { Sort = "-booked" }, Permissions.MedicalRequestsViewCost)).Total);
            times.Add(watch.Elapsed.TotalMilliseconds);
        }

        // The target is 500 ms (section 7); this bound only catches a query per clinic, so a busy computer doesn't fail it.
        output.WriteLine($"200 clinics, 20,000 appointments: {string.Join(", ", times.Select(t => $"{t:0} ms"))}");
        Assert.True(times.Min() < 1500, $"The list took {times.Min():0} ms at best.");
    }

    [Fact]
    public async Task ANewClinic_CanBeGivenEveryActiveService_NotOnlyThoseOffered()
    {
        await SqlAsync($"""UPDATE "MedicalServiceTypes" SET "IsActive" = FALSE WHERE "ClientId" = {clientId} AND "Id" = (SELECT max("Id") FROM "MedicalServiceTypes" WHERE "ClientId" = {clientId} AND "Id" <> {pemeId})""");
        await using var scope = TestDatabase.Request(services, clientId, officerId);

        var options = await Directory(scope).FilterOptionsAsync(CancellationToken.None);

        Assert.Equal([pemeId], options.Services.Select(s => s.Id));
        Assert.Equal(
            await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalServiceTypes" WHERE "ClientId" = {clientId} AND "IsActive" """),
            options.AddableServices.Count);
        Assert.Contains(pemeId, options.AddableServices.Select(s => s.Id));
    }

    // ---- Setup ----

    private async Task<string[]> ServiceCodesAsync(ClinicListItemView clinic) =>
        [await database.ScalarAsync<string>($"""SELECT "Code" FROM "MedicalServiceTypes" WHERE "Id" = {clinic.Services.Single().Id}""")];

    private async Task<ClinicListView> ListAsync(ClinicListInput input, params string[] permissions)
    {
        await using var scope = TestDatabase.Request(services, clientId, officerId);
        var answer = await Directory(scope, permissions).ListAsync(input, CancellationToken.None);
        return answer.View ?? throw new InvalidOperationException(JsonSerializer.Serialize(answer.Errors));
    }
}
