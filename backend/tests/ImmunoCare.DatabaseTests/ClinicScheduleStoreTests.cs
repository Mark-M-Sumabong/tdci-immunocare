using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Create Medical Request Step 3, Module 3: the clinic store and lookups on a real PostgreSQL, as the API's runtime
/// account, over the demo seed's sample clinics.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ClinicScheduleStoreTests(TestDatabase database) : IAsyncLifetime
{
    private ServiceProvider services = null!;
    private int crewMemberId;
    private int pemePurposeId;
    private int unitId;
    private int pemeServiceId;
    private int pemePackageId;
    private int healthFirstId;
    private int wellCareId;
    private int metroHealthId;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        var demo = database.DemoClientId;
        crewMemberId = await database.ScalarAsync<int>($"""SELECT min("Id") FROM "CrewMembers" WHERE "ClientId" = {demo} AND "IsActive" """);
        pemePurposeId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        unitId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "RequestingUnits" WHERE "ClientId" = {demo} AND "Code" = 'HR-MANNING'""");
        pemeServiceId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalServiceTypes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        pemePackageId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "MedicalPackages" WHERE "ClientId" = {demo} AND "Code" = '{StandardServiceCoverage.SeafarerPemePackageCode}'""");
        healthFirstId = await ClinicIdAsync("HealthFirst Medical Center");
        wellCareId = await ClinicIdAsync("WellCare Family Medical Clinic");
        metroHealthId = await ClinicIdAsync("MetroHealth Diagnostic Center");
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    private Task<int> ClinicIdAsync(string name) =>
        database.ScalarAsync<int>($"""SELECT "Id" FROM "Clinics" WHERE "ClientId" = {database.DemoClientId} AND "Name" = '{name}'""");

    private AsyncServiceScope Demo(int? userId = null) => TestDatabase.Request(services, database.DemoClientId, userId ?? database.DemoUserId);

    private static DateOnly ManilaToday() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);

    /// <summary>A Monday at least a week ahead that isn't one of HealthFirst's holiday closures.</summary>
    private static DateOnly OpenMonday()
    {
        var date = ManilaToday().AddDays(7);
        while (date.DayOfWeek != DayOfWeek.Monday || (date.Month, date.Day) is (12, 25) or (12, 30) or (1, 1))
        {
            date = date.AddDays(1);
        }

        return date;
    }

    /// <summary>A draft of the demo user with Step 2 complete (PEME, the PEME package, company covered).</summary>
    private async Task<DraftSaved> CreateDraftAsync()
    {
        await using var scope = Demo();
        var created = await scope.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>().CreateAsync(
            new MedicalRequestDraftInput("MedicalService", null, crewMemberId, pemePurposeId, null, "Standard", unitId, ManilaToday().AddDays(60), null),
            CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, created.Outcome);
        var coverage = await scope.ServiceProvider.GetRequiredService<IServiceCoverageDrafts>().UpdateAsync(
            created.Saved!.Id,
            new ServiceCoverageInput(created.Saved.Version, "advance", [pemeServiceId], null, pemePackageId, "CompanyCovered", null),
            CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, coverage.Outcome);
        return coverage.Saved!;
    }

    private async Task<ClinicScheduleSaveResult> SaveAsync(int draftId, ClinicScheduleInput input, int? userId = null)
    {
        await using var scope = Demo(userId);
        return await scope.ServiceProvider.GetRequiredService<IClinicScheduleDrafts>().UpdateAsync(draftId, input, CancellationToken.None);
    }

    private async Task<ClinicPage> ListAsync(int? clientId, string? search = null, string? city = null, string? accreditation = null, int[]? services = null, int? packageId = null, int pageSize = 10)
    {
        await using var scope = TestDatabase.Request(this.services, clientId ?? database.DemoClientId, database.DemoUserId);
        var query = ClinicQuery.Create(search, city, accreditation, services ?? [], packageId, 1, pageSize, new FieldErrors())!;
        return await scope.ServiceProvider.GetRequiredService<IClinicLookups>().ListAsync(query, CancellationToken.None);
    }

    private static string[] Names(ClinicPage page) => page.Items.Select(c => c.Name).ToArray();

    [DatabaseFact]
    public async Task TheClinicList_OffersOnlyClinicsWithTheServices_WithItsFilters()
    {
        var peme = await ListAsync(null, services: [pemeServiceId]);
        Assert.Equal(["HealthFirst Medical Center", "MetroHealth Diagnostic Center"], Names(peme));
        Assert.Equal(["Parañaque City", "Pasay City"], peme.Filters.Cities);
        Assert.Equal(["DOH", "ISO-9001", "MARINA"], peme.Filters.Accreditations.Select(a => a.Code));
        Assert.Equal(["DOH", "ISO-9001", "MARINA"], peme.Items[0].Accreditations.Select(a => a.Code));
        Assert.Equal(5, peme.Items[0].ServiceTypes.Count);

        // The package's service types count as selected.
        Assert.Equal(Names(peme), Names(await ListAsync(null, packageId: pemePackageId)));

        Assert.Equal(["HealthFirst Medical Center", "MetroHealth Diagnostic Center"], Names(await ListAsync(null, search: "maritime")));
        Assert.Equal(["WellCare Family Medical Clinic"], Names(await ListAsync(null, search: "WELLCARE")));
        Assert.Equal(["WellCare Family Medical Clinic"], Names(await ListAsync(null, city: "Makati City", accreditation: "DOH")));
        Assert.Empty(Names(await ListAsync(null, search: "100%")));

        var first = await ListAsync(null, services: [pemeServiceId], pageSize: 1);
        Assert.True(first.HasMore);
        Assert.Equal(["HealthFirst Medical Center"], Names(first));
    }

    [DatabaseFact]
    public async Task AnotherClient_SeesNoneOfTheDemoClinics()
    {
        var other = await ListAsync(database.NewClientId);
        Assert.DoesNotContain(other.Items, c => c.Id == healthFirstId || c.Id == wellCareId || c.Id == metroHealthId);

        await using var scope = TestDatabase.Request(services, database.NewClientId, database.DemoUserId);
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IClinicLookups>().GetAsync(healthFirstId, CancellationToken.None));
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IClinicAvailability>().GetSlotsAsync(healthFirstId, OpenMonday(), null, CancellationToken.None));
    }

    [DatabaseFact]
    public async Task AClinicThatIsntAccredited_IsNeverOffered()
    {
        await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "Clinics" SET "IsAccredited" = false WHERE "Id" = {metroHealthId}""");
        try
        {
            Assert.Equal(["HealthFirst Medical Center"], Names(await ListAsync(null, services: [pemeServiceId])));
            await using var scope = Demo();
            Assert.Null(await scope.ServiceProvider.GetRequiredService<IClinicLookups>().GetAsync(metroHealthId, CancellationToken.None));
            var offered = await scope.ServiceProvider.GetRequiredService<IClinicScheduleStore>().ListOfferedClinicsAsync([pemeServiceId], CancellationToken.None);
            Assert.Equal([healthFirstId], offered.Select(c => c.Id));

            var draft = await CreateDraftAsync();
            var result = await SaveAsync(draft.Id, new ClinicScheduleInput(draft.Version, "advance", metroHealthId, OpenMonday(), "09:00", null));
            Assert.Equal([ClinicScheduleValidator.ClinicUnavailable], result.Result.Errors![ClinicScheduleFields.ClinicId]);
        }
        finally
        {
            await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "Clinics" SET "IsAccredited" = true WHERE "Id" = {metroHealthId}""");
        }
    }

    [DatabaseFact]
    public async Task ClinicDetails_ListTheHoursByWeekday()
    {
        await using var scope = Demo();
        var details = (await scope.ServiceProvider.GetRequiredService<IClinicLookups>().GetAsync(healthFirstId, CancellationToken.None))!;

        Assert.Equal(("Asia/Manila", 30), (details.TimeZoneId, details.SlotLengthMinutes));
        Assert.Equal(11, details.Hours.Count);
        Assert.Equal(new OpeningHoursView(1, "08:00", "12:00"), details.Hours[0]);
        Assert.Equal(new OpeningHoursView(6, "08:00", "12:00"), details.Hours[^1]);
        Assert.EndsWith("(fictional)", details.Address);
    }

    [DatabaseFact]
    public async Task Slots_CountTheClientsSubmittedRequests_NotDrafts()
    {
        var day = OpenMonday();
        var draft = await CreateDraftAsync();
        var otherDraft = await CreateDraftAsync();
        var demo = database.DemoClientId;
        // Four of HealthFirst's submitted demo requests at 09:00 (it takes 4 a slot) and two at 09:30.
        var booked = $"""
            SELECT "Id" FROM "MedicalRequests"
            WHERE "ClientId" = {demo} AND "ClinicId" = {healthFirstId} AND "Stage" <> 'Draft' AND "AppointmentDate" IS NULL
            ORDER BY "Id" LIMIT 6
            """;
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            CREATE TEMP TABLE picked AS {booked};
            UPDATE "MedicalRequests" r SET "AppointmentDate" = '{day:yyyy-MM-dd}',
                "AppointmentStartTime" = CASE WHEN r."Id" IN (SELECT "Id" FROM picked ORDER BY "Id" LIMIT 4) THEN '09:00'::time ELSE '09:30'::time END,
                "AppointmentTimeZoneId" = 'Asia/Manila'
            WHERE r."Id" IN (SELECT "Id" FROM picked);
            UPDATE "MedicalRequests" SET "ClinicId" = {healthFirstId}, "AppointmentDate" = '{day:yyyy-MM-dd}',
                "AppointmentStartTime" = '10:00', "AppointmentTimeZoneId" = 'Asia/Manila'
            WHERE "Id" = {otherDraft.Id};
            """));
        try
        {
            await using (var scope = Demo())
            {
                var slots = (await scope.ServiceProvider.GetRequiredService<IClinicAvailability>()
                    .GetSlotsAsync(healthFirstId, day, draft.Id, CancellationToken.None))!.Slots.ToDictionary(s => s.StartTime, s => s.Status);
                Assert.Equal(16, slots.Count);
                Assert.Equal("full", slots["09:00"]);
                Assert.Equal("available", slots["09:30"]);
                // Another draft holds nothing.
                Assert.Equal("available", slots["10:00"]);

                var store = scope.ServiceProvider.GetRequiredService<IClinicScheduleStore>();
                var counted = await store.CountBookingsAsync([healthFirstId], day, day, null, CancellationToken.None);
                Assert.Equal((4, 2, 0), (counted.Count(healthFirstId, day, new TimeOnly(9, 0)), counted.Count(healthFirstId, day, new TimeOnly(9, 30)), counted.Count(healthFirstId, day, new TimeOnly(10, 0))));
            }

            var full = await SaveAsync(draft.Id, new ClinicScheduleInput(draft.Version, "advance", healthFirstId, day, "09:00", null));
            Assert.Equal([ClinicScheduleValidator.SlotTaken], full.Result.Errors![ClinicScheduleFields.AppointmentStartTime]);

            var saved = await SaveAsync(draft.Id, new ClinicScheduleInput(draft.Version, "advance", healthFirstId, day, "09:30", null));
            Assert.Equal(DraftSaveOutcome.Saved, saved.Result.Outcome);
            Assert.Empty(saved.Warnings);
            Assert.True(saved.Result.Saved!.Version != draft.Version);
            Assert.Equal(1L, await database.ScalarAsync<long>($"""
                SELECT count(*) FROM "MedicalRequests" WHERE "Id" = {draft.Id} AND "ClinicId" = {healthFirstId}
                    AND "AppointmentDate" = '{day:yyyy-MM-dd}' AND "AppointmentStartTime" = '09:30' AND "AppointmentTimeZoneId" = 'Asia/Manila'
                    AND NOT "ScheduleWarningsAcknowledged"
                """));
            // The save is in the change history, in its transaction.
            Assert.True(await database.ScalarAsync<long>($"""
                SELECT count(*) FROM "AuditLogs" WHERE "EntityType" = 'MedicalRequests' AND "EntityId" = {draft.Id}
                    AND "Changes" ? 'AppointmentStartTime'
                """) >= 1);

            // The draft's own booking doesn't count against it, and reopening it shows Step 3 as complete.
            await using (var scope = Demo())
            {
                var view = (await scope.ServiceProvider.GetRequiredService<IClinicScheduleDrafts>().GetAsync(draft.Id, CancellationToken.None))!;
                Assert.Equal(("HealthFirst Medical Center", "09:30", true), (view.Clinic!.Name, view.AppointmentStartTime, view.ClinicScheduleComplete));
                var recommendation = (await scope.ServiceProvider.GetRequiredService<IScheduleRecommendations>().GetAsync(draft.Id, CancellationToken.None))!;
                Assert.Equal(3, recommendation.Checks.Count);
                Assert.True(recommendation.Checks.Single(c => c.Code == ScheduleRecommendationRules.AccreditedForServices).Ok);
            }
        }
        finally
        {
            await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
                UPDATE "MedicalRequests" SET "AppointmentDate" = NULL, "AppointmentStartTime" = NULL, "AppointmentTimeZoneId" = NULL,
                    "ScheduleWarningsAcknowledged" = false
                WHERE "ClinicId" = {healthFirstId} AND "AppointmentDate" = '{day:yyyy-MM-dd}';
                """);
        }
    }

    [DatabaseFact]
    public async Task AnotherUsersDraft_AndAnotherClientsClinic_AreRefused()
    {
        var draft = await CreateDraftAsync();
        var otherUser = database.DemoUserId + 1_000_000;
        Assert.Equal(DraftSaveOutcome.NotFound, (await SaveAsync(draft.Id, new ClinicScheduleInput(draft.Version, "draft", healthFirstId, null, null, null), otherUser)).Result.Outcome);

        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            INSERT INTO "Clinics" ("ClientId", "Name", "City", "TimeZoneId", "CreatedAt")
            VALUES ({database.NewClientId}, 'Step 3 Store Test Clinic', 'Cebu City', 'Asia/Manila', now())
            ON CONFLICT DO NOTHING
            """));
        var otherClinic = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "Clinics" WHERE "ClientId" = {database.NewClientId} AND "Name" = 'Step 3 Store Test Clinic'""");
        var result = await SaveAsync(draft.Id, new ClinicScheduleInput(draft.Version, "draft", otherClinic, null, null, null));
        Assert.Equal([ClinicScheduleValidator.ClinicUnavailable], result.Result.Errors![ClinicScheduleFields.ClinicId]);

        var stale = await SaveAsync(draft.Id, new ClinicScheduleInput(draft.Version - 1, "draft", healthFirstId, null, null, null));
        Assert.Equal(DraftSaveOutcome.StaleVersion, stale.Result.Outcome);
    }
}
