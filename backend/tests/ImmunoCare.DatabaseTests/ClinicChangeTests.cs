using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Clinics;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Clinic Management's changes, Module B1 (clinic-management.md, sections 3 and 6), on a real PostgreSQL as the API's runtime
/// account. The officer makes them.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ClinicChangeTests(TestDatabase shared) : ClinicCompanyTests(shared)
{
    private int Harbor => clinics["Harbor"];

    private static string Key() => Guid.NewGuid().ToString("D");

    private async Task<ClinicChangeResult> DoAsync(Func<IClinicChanges, uint, Task<ClinicChangeResult>> change, uint? version = null, int? clinicId = null)
    {
        var current = version ?? await VersionAsync(clinicId);
        await using var scope = TestDatabase.Request(services, clientId, officerId);
        var provider = scope.ServiceProvider;
        return await change(
            new ClinicChangeService(
                provider.GetRequiredService<IClinicChangeStore>(), provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentUser>(), new FixedClock()),
            current);
    }

    private async Task<uint> VersionAsync(int? clinicId = null) =>
        uint.Parse(await database.ScalarAsync<string>($"""SELECT xmin::text FROM "Clinics" WHERE "Id" = {clinicId ?? Harbor}"""));

    private Task<string> TextAsync(string sql) => database.ScalarAsync<string>(sql);

    /// <summary>The notices of this kind: request and who was told.</summary>
    private Task<string> NoticesAsync() => TextAsync($"""
        SELECT coalesce(string_agg("MedicalRequestId" || '>' || "UserId", ' ' ORDER BY "MedicalRequestId"), '')
        FROM "InAppNotifications" WHERE "ClientId" = {clientId} AND "Kind" = 'AppointmentAffected'
        """);

    private static void AssertDone(ClinicChangeResult result) =>
        Assert.True(result.Outcome == ClinicChangeOutcome.Done, $"{result.Outcome} {result.Code} {string.Join("; ", result.Errors?.SelectMany(e => e.Value) ?? [])}");

    private static void AssertRefused(string code, ClinicChangeResult result, int? count = null) => Assert.Equal((code, count), (result.Code, result.Count));

    private static ClinicPeriodInput[] Weekdays(string opens, string closes) =>
        [.. new[] { "monday", "tuesday", "wednesday", "thursday", "friday" }.Select(d => new ClinicPeriodInput(d, opens, closes))];

    [DatabaseFact]
    public async Task ANewClinic_StartsNotAccredited_AndTheSameKeyAddsItOnce()
    {
        var input = new NewClinicInput(" Pier Clinic ", "Cebu", Email: "desk@pier.example", TimeZoneId: "Asia/Manila", ServiceTypeIds: [pemeId], Hours: Weekdays("08:00", "12:00"));
        var key = Key();

        var added = await DoAsync((c, _) => c.CreateAsync(input, key, default));
        AssertDone(added);
        var again = await DoAsync((c, _) => c.CreateAsync(input, key, default));
        Assert.Equal((ClinicChangeOutcome.Replayed, added.View), (again.Outcome, again.View));
        AssertRefused(ClinicChangeCodes.KeyReused, await DoAsync((c, _) => c.CreateAsync(input with { City = "Davao" }, key, default)));
        AssertRefused(ClinicChangeCodes.NameTaken, await DoAsync((c, _) => c.CreateAsync(input with { Name = "PIER clinic" }, Key(), default)));

        await using var scope = TestDatabase.Request(services, clientId, officerId);
        var clinic = (await Directory(scope).GetAsync(added.View!.ClinicId, default))!;
        Assert.Equal(("Pier Clinic", "not-accredited", 30, 4, 5), (clinic.Clinic.Name, clinic.Clinic.Status, clinic.SlotLengthMinutes, clinic.CapacityPerSlot, clinic.Hours.Count));
        Assert.Equal(added.View.Version, clinic.Version);
    }

    [DatabaseFact]
    public async Task AClosure_AsksAboutTheAppointmentsItAffects_AndTellsTheirRequesters()
    {
        var closure = new ClinicClosureInput(Today.AddDays(1), Today.AddDays(3), "Typhoon");
        var version = await VersionAsync();

        // Wednesday's two didn't fit before, so only Tuesday's is asked about.
        AssertRefused(ClinicChangeCodes.AppointmentsAffected, await DoAsync((c, v) => c.AddClosureAsync(Harbor, closure with { Version = v }, Key(), default)), 1);
        AssertRefused(ClinicChangeCodes.AppointmentsAffected, await DoAsync((c, v) => c.AddClosureAsync(Harbor, closure with { Version = v, AffectedAppointments = 3 }, Key(), default)), 1);
        Assert.Equal((version, ""), (await VersionAsync(), await NoticesAsync()));

        var saved = await DoAsync((c, v) => c.AddClosureAsync(Harbor, closure with { Version = v, AffectedAppointments = 1 }, Key(), default));
        AssertDone(saved);
        Assert.NotEqual(version, saved.View!.Version);
        Assert.Equal(saved.View.Version, await VersionAsync());
        // Wednesday keeps the reason it had, and nothing was moved.
        Assert.Equal("Typhoon Fiesta Typhoon", await TextAsync($"""SELECT string_agg("Reason", ' ' ORDER BY "Date") FROM "ClinicClosures" WHERE "ClinicId" = {Harbor} AND "Date" >= DATE '2031-06-16'"""));
        Assert.Equal($"{requests["tuesday"]}>{crewingId}", await NoticesAsync());
        Assert.Equal("Scheduled 2031-06-17", await TextAsync($"""SELECT "Stage" || ' ' || "AppointmentDate" FROM "MedicalRequests" WHERE "Id" = {requests["tuesday"]}"""));
        Assert.Equal(ClinicChangeOutcome.Invalid, (await DoAsync((c, v) => c.AddClosureAsync(Harbor, closure with { Version = v }, Key(), default))).Outcome);

        // Opening a day again asks nothing.
        var tuesday = await database.ScalarAsync<int>($"""SELECT "Id" FROM "ClinicClosures" WHERE "ClinicId" = {Harbor} AND "Date" = DATE '2031-06-17'""");
        AssertDone(await DoAsync((c, v) => c.RemoveClosureAsync(Harbor, tuesday, v, default)));
        Assert.Equal(ClinicChangeOutcome.NotFound, (await DoAsync((c, v) => c.RemoveClosureAsync(Harbor, tuesday, v, default))).Outcome);
        var past = await database.ScalarAsync<int>($"""SELECT "Id" FROM "ClinicClosures" WHERE "ClinicId" = {Harbor} AND "Date" < DATE '2031-06-16'""");
        Assert.Equal(ClinicChangeOutcome.Invalid, (await DoAsync((c, v) => c.RemoveClosureAsync(Harbor, past, v, default))).Outcome);
    }

    [DatabaseFact]
    public async Task WhoMakesTheChange_IsNotToldAboutTheirOwnRequest()
    {
        await RequestAsync("own", "Harbor", 4, 9, officerId);

        AssertDone(await DoAsync((c, v) => c.SetServicesAsync(Harbor, new([], 2, v), default)));

        Assert.Equal($"{requests["tuesday"]}>{crewingId}", await NoticesAsync());
    }

    [DatabaseFact]
    public async Task LookingAtAChange_CountsWhatSavingItCounts()
    {
        var hours = Weekdays("10:00", "12:00");
        async Task<ClinicImpactView> LookAsync(ClinicImpactInput input, params string[] permissions)
        {
            await using var scope = TestDatabase.Request(services, clientId, crewingId);
            return (await Directory(scope, permissions).ImpactAsync(Harbor, input, default)).View!;
        }

        await RequestAsync("theirs too", "Harbor", 4, 9, officerId);
        var look = await LookAsync(new(new(hours, 60, 1)), Permissions.MedicalRequestsView);
        Assert.Equal((2, 1, 0, null), (look.Affected, look.Hidden, look.OverbookedSlots, look.OpenRequests));
        Assert.Equal((requests["tuesday"], "not-a-slot"), (Assert.Single(look.Items).RequestId, look.Items[0].Problem));
        Assert.Equal((2, 0), ((await LookAsync(new(new(hours, 60, 1)))).Hidden, (await LookAsync(new(new(hours, 60, 1)))).Items.Count));
        AssertRefused(ClinicChangeCodes.AppointmentsAffected, await DoAsync((c, v) => c.SetScheduleAsync(Harbor, new(hours, 60, 1, null, v), default)), 2);

        // Begun, Tuesday's, both of Wednesday and Friday's; not the draft or the cancelled one.
        Assert.Equal(5, (await LookAsync(new(Status: new(false, true)))).OpenRequests);
        AssertDone(await DoAsync((c, v) => c.SetScheduleAsync(Harbor, new(hours, 60, 1, 2, v), default)));
        Assert.Equal("10:00:00 5", await TextAsync($"""SELECT min("OpensAt") || ' ' || count(*) FROM "ClinicOperatingHours" WHERE "ClinicId" = {Harbor}"""));
        Assert.Equal(0, (await LookAsync(new(new(hours, 60, 1)))).Affected);
    }

    [DatabaseFact]
    public async Task OfTwoPeopleAtOnce_OnlyOneChangesTheClinic()
    {
        await SqlAsync($"""DELETE FROM "ClinicContracts" WHERE "ClinicId" = {Harbor}""");
        var version = await VersionAsync();

        var results = await Task.WhenAll(Enumerable.Range(1, 4).Select(n => Task.Run(() =>
            DoAsync((c, v) => c.AddContractAsync(Harbor, new($"MSA-{n}", Today, Today.AddYears(1), null, v), Key(), default), version))));

        Assert.Single(results, r => r.Outcome == ClinicChangeOutcome.Done);
        Assert.Equal(3, results.Count(r => r.Code == ClinicChangeCodes.StaleVersion));
        Assert.Equal(1L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "ClinicContracts" WHERE "ClinicId" = {Harbor}"""));
    }

    [DatabaseFact]
    public async Task TheSameKeyTwiceAtOnce_AddsOneContact()
    {
        var (version, key) = (await VersionAsync(), Key());

        var results = await Task.WhenAll(Enumerable.Range(1, 4).Select(_ => Task.Run(() =>
            DoAsync((c, v) => c.AddContactAsync(Harbor, new("Dan Desk", "Front desk", "dan@harbor.example", null, null, v), key, default), version))));

        Assert.Equal(1, results.Count(r => r.Outcome == ClinicChangeOutcome.Done));
        Assert.Equal(3, results.Count(r => r.Outcome == ClinicChangeOutcome.Replayed));
        Assert.Single(results.Select(r => r.View).Distinct());
    }

    [DatabaseFact]
    public async Task DetailsStatusAccreditationsAndContacts_AreSaved_WithTheirHistory()
    {
        var details = new ClinicDetailsInput("Harbor", "Mandaue", "1 Pier Road", null, null, "Asia/Manila");
        AssertRefused(ClinicChangeCodes.HasAppointments, await DoAsync((c, v) => c.SetDetailsAsync(Harbor, details with { TimeZoneId = "Asia/Tokyo", Version = v }, default)), 3);
        AssertRefused(ClinicChangeCodes.NameTaken, await DoAsync((c, v) => c.SetDetailsAsync(Harbor, details with { Name = "closed", Version = v }, default)));
        AssertDone(await DoAsync((c, v) => c.SetDetailsAsync(Harbor, details with { Version = v }, default)));
        AssertDone(await DoAsync((c, v) => c.SetDetailsAsync(clinics["New"], details with { Name = "New", TimeZoneId = "Asia/Tokyo", Version = v }, default), clinicId: clinics["New"]));

        AssertDone(await DoAsync((c, v) => c.SetStatusAsync(Harbor, new(true, false, "Audit pending", v), default)));
        AssertDone(await DoAsync((c, v) => c.SetAccreditationsAsync(Harbor, new([new("DOH", "Department of Health", "DOH-9"), new("ISO-9001", "ISO 9001")], v), default)));
        var contact = await database.ScalarAsync<int>($"""SELECT "Id" FROM "ClinicContacts" WHERE "ClinicId" = {Harbor}""");
        AssertDone(await DoAsync((c, v) => c.SetContactAsync(Harbor, contact, new("Cara Contact", IsActive: false, Version: v), default)));

        await using var scope = TestDatabase.Request(services, clientId, officerId);
        var harbor = (await Directory(scope).GetAsync(Harbor, default))!;
        Assert.Equal(("Mandaue", "1 Pier Road", "not-accredited"), (harbor.Clinic.City, harbor.Address, harbor.Clinic.Status));
        Assert.Equal(("active", "not-accredited", "Audit pending"), (harbor.StatusChanges[0].From, harbor.StatusChanges[0].To, harbor.StatusChanges[0].Reason));
        Assert.Equal([("DOH", "DOH-9"), ("ISO-9001", null)], harbor.Clinic.Accreditations.Select(a => (a.Code, a.Number)));
        Assert.False(Assert.Single(harbor.Contacts).IsActive);
        // Each change in the history, by who made it; the key table isn't part of it.
        Assert.Equal("ClinicAccreditations ClinicContacts ClinicStatusChanges Clinics", await TextAsync($"""
            SELECT string_agg(DISTINCT "EntityType"::text COLLATE "C", ' ' ORDER BY "EntityType"::text COLLATE "C") FROM "AuditLogs"
            WHERE "ClientId" = {clientId} AND "UserId" = {officerId} AND "Action" = 'Update' OR ("ClientId" = {clientId} AND "EntityType" IN ('ClinicStatusChanges', 'ClinicChangeKeys'))
            """));
    }

    [DatabaseFact]
    public async Task Prices_ChangeFromADate_AreWithdrawnAndEnd()
    {
        var (packageId, ids) = await PackageAsync();
        var bundle = new NewClinicPriceInput("PEME-BASIC", "PEME, basic", "bundle", packageId, ids[..2], "2500.50", Today);
        var key = Key();
        var version = await VersionAsync();
        var added = await DoAsync((c, v) => c.AddPriceAsync(Harbor, bundle with { Version = v }, key, default), version);
        AssertDone(added);
        Assert.Equal(ClinicChangeOutcome.Replayed, (await DoAsync((c, v) => c.AddPriceAsync(Harbor, bundle with { Version = v }, key, default), version)).Outcome);
        var item = added.View!.Id!.Value;
        AssertRefused(ClinicChangeCodes.PriceOverlap, await DoAsync((c, v) => c.AddPriceAsync(Harbor, bundle with { ItemCode = "OTHER", Version = v }, Key(), default)));
        AssertDone(await DoAsync((c, v) => c.AddPriceAsync(Harbor, new("SINGLE", "Single", "inclusion", packageId, [ids[0]], "300", Today, v), Key(), default)));

        var july = new DateOnly(2031, 7, 1);
        Assert.Equal(ClinicChangeOutcome.Invalid, (await DoAsync((c, v) => c.ChangePriceAsync(Harbor, item, new("2,600.00", july, v), Key(), default))).Outcome);
        var changed = await DoAsync((c, v) => c.ChangePriceAsync(Harbor, item, new("2600", july, v), Key(), default));
        AssertDone(changed);
        Assert.Equal("1: 2500.50 2031-06-16 2031-07-01, 2: 2600.00 2031-07-01 open", await VersionsAsync());
        AssertRefused(ClinicChangeCodes.PriceOverlap, await DoAsync((c, v) => c.ChangePriceAsync(Harbor, item, new("2700", july.AddDays(1), v), Key(), default)));
        AssertRefused(ClinicChangeCodes.PriceOverlap, await DoAsync((c, v) => c.EndPriceAsync(Harbor, item, new(july, v), default)));

        // Any version's id means the item.
        AssertDone(await DoAsync((c, v) => c.WithdrawPriceAsync(Harbor, changed.View!.Id!.Value, v, default)));
        Assert.Equal("1: 2500.50 2031-06-16 open", await VersionsAsync());
        AssertRefused(ClinicChangeCodes.PriceStarted, await DoAsync((c, v) => c.WithdrawPriceAsync(Harbor, item, v, default)));
        AssertDone(await DoAsync((c, v) => c.EndPriceAsync(Harbor, item, new(july, v), default)));
        Assert.Equal("1: 2500.50 2031-06-16 2031-07-01", await VersionsAsync());
        Assert.Equal(ClinicChangeOutcome.NotFound, (await DoAsync((c, v) => c.EndPriceAsync(clinics["New"], item, new(july, v), default), clinicId: clinics["New"])).Outcome);
    }

    [DatabaseFact]
    public async Task OfSeveralNewPricesAtOnce_OnlyOneIsSaved()
    {
        var (packageId, ids) = await PackageAsync();
        var added = await DoAsync((c, v) => c.AddPriceAsync(Harbor, new("PEME-BASIC", "PEME, basic", "bundle", packageId, ids[..2], "2500", Today, v), Key(), default));
        AssertDone(added);
        var version = await VersionAsync();

        var results = await Task.WhenAll(Enumerable.Range(1, 4).Select(n => Task.Run(() =>
            DoAsync((c, v) => c.ChangePriceAsync(Harbor, added.View!.Id!.Value, new($"{2600 + n}", Today.AddDays(n), v), Key(), default), version))));

        Assert.Single(results, r => r.Outcome == ClinicChangeOutcome.Done);
        Assert.Equal(3, results.Count(r => r.Code == ClinicChangeCodes.StaleVersion));
        // The first version ends on the day the second begins.
        Assert.Equal("2 1 0", await TextAsync($"""
            SELECT count(*) || ' ' || count(*) FILTER (WHERE p."EffectiveTo" IS NULL) || ' ' || count(*) FILTER (WHERE p."EffectiveTo" IS NOT NULL
                AND NOT EXISTS (SELECT 1 FROM "ClinicPriceListItems" n WHERE n."ClinicId" = p."ClinicId" AND n."ItemCode" = p."ItemCode" AND n."EffectiveFrom" = p."EffectiveTo"))
            FROM "ClinicPriceListItems" p WHERE p."ClinicId" = {Harbor} AND p."ItemCode" = 'PEME-BASIC'
            """));
    }

    private Task<string> VersionsAsync() => TextAsync($"""
        SELECT string_agg("Version" || ': ' || "Price" || ' ' || "EffectiveFrom" || ' ' || coalesce("EffectiveTo"::text, 'open'), ', ' ORDER BY "Version")
        FROM "ClinicPriceListItems" WHERE "ClinicId" = {Harbor} AND "ItemCode" = 'PEME-BASIC'
        """);

    private async Task<(int PackageId, int[] InclusionIds)> PackageAsync()
    {
        var text = await TextAsync($"""
            SELECT p."Id" || ' ' || string_agg(i."Id"::text, ' ' ORDER BY i."Id") FROM "MedicalPackages" p JOIN "MedicalPackageInclusions" i ON i."PackageId" = p."Id"
            WHERE p."ClientId" = {clientId} AND p."Code" = 'PEME-SEAFARER-STD' GROUP BY p."Id"
            """);
        var ids = text.Split(' ').Select(int.Parse).ToArray();
        return (ids[0], ids[1..]);
    }

    [DatabaseFact]
    public async Task Contracts_NeverOverlap_AndEndEarlyWithAReason()
    {
        // MSA-1 runs until 300 days from today.
        var renewal = new NewClinicContractInput("MSA-2", Today.AddDays(200), Today.AddDays(500));
        AssertRefused(ClinicChangeCodes.ContractOverlap, await DoAsync((c, v) => c.AddContractAsync(Harbor, renewal with { Version = v }, Key(), default)));
        var first = await database.ScalarAsync<int>($"""SELECT "Id" FROM "ClinicContracts" WHERE "ClinicId" = {Harbor}""");
        Assert.Equal(ClinicChangeOutcome.Invalid, (await DoAsync((c, v) => c.EndContractAsync(Harbor, first, new(Today.AddDays(199), null, v), default))).Outcome);
        AssertDone(await DoAsync((c, v) => c.EndContractAsync(Harbor, first, new(Today.AddDays(199), "New terms", v), default)));
        AssertRefused(ClinicChangeCodes.ContractOver, await DoAsync((c, v) => c.EndContractAsync(Harbor, first, new(Today.AddDays(100), "Again", v), default)));
        var second = await DoAsync((c, v) => c.AddContractAsync(Harbor, renewal with { Version = v }, Key(), default));
        AssertDone(second);

        // Not begun: called off without a day.
        AssertDone(await DoAsync((c, v) => c.EndContractAsync(Harbor, second.View!.Id!.Value, new(null, "Signed by mistake", v), default)));
        await using var scope = TestDatabase.Request(services, clientId, officerId);
        Assert.Equal(["called-off", "current"], (await Directory(scope).ContractsAsync(Harbor, default))!.Items.Select(c => c.Status));
    }

    [DatabaseFact]
    public async Task AnotherCompanysClinic_CantBeChanged_NorItsKeysAnswered()
    {
        var key = Key();
        AssertDone(await DoAsync((c, v) => c.AddContactAsync(Harbor, new("Dan Desk", Version: v), key, default)));
        var version = await VersionAsync();

        await using var other = TestDatabase.Request(services, database.DemoClientId, database.DemoUserId);
        var changes = other.ServiceProvider.GetRequiredService<IClinicChanges>();
        Assert.Equal(ClinicChangeOutcome.NotFound, (await changes.AddContactAsync(Harbor, new("Dan Desk", Version: version), key, default)).Outcome);
        Assert.Equal(ClinicChangeOutcome.NotFound, (await changes.SetStatusAsync(Harbor, new(false, true, "No", version), default)).Outcome);
        Assert.Equal(version, await VersionAsync());
    }

    [DatabaseFact]
    public async Task ABooking_DoesntWaitForAChange()
    {
        await using var scope = TestDatabase.Request(services, clientId, officerId);
        await using var session = await scope.ServiceProvider.GetRequiredService<IClinicChangeStore>().BeginAsync(default);
        Assert.NotNull(await session.LockAsync(Harbor, default));

        // Refers to the clinic, which takes a share of its row's lock.
        await RequestAsync("booked meanwhile", "Harbor", 4, 9, crewingId).WaitAsync(TimeSpan.FromSeconds(20));
    }
}
