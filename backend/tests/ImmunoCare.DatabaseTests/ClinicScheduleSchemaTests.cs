using ImmunoCare.Application.Abstractions;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ImmunoCare.DatabaseTests;

/// <summary>Create Medical Request Step 3 (Clinic &amp; Schedule): the schema, its migration and the sample clinics.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ClinicScheduleSchemaTests(TestDatabase database)
{
    private const string CheckViolation = "23514";
    private const string ForeignKeyViolation = "23503";
    private const string UniqueViolation = "23505";
    private const string NotNullViolation = "23502";

    private static readonly string[] SampleClinics =
        ["HealthFirst Medical Center", "WellCare Family Medical Clinic", "MetroHealth Diagnostic Center"];

    private Task<int> ClinicIdAsync(string name) =>
        database.ScalarAsync<int>($"""SELECT "Id" FROM "Clinics" WHERE "ClientId" = {database.DemoClientId} AND "Name" = '{name}'""");

    private Task<long> CountAsync(string table, int clinicId) =>
        database.ScalarAsync<long>($"""SELECT count(*) FROM "{table}" WHERE "ClinicId" = {clinicId}""");

    private async Task<DemoClinicSeedResult> SeedClinicsAsync()
    {
        await using var services = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IDemoClinicSeeder>().SeedAsync(CancellationToken.None);
    }

    [DatabaseFact]
    public async Task TheDemoSeed_GivesTheSampleClinicsTheirDetails_AndLeavesTheOthersWithout()
    {
        var healthFirst = await ClinicIdAsync("HealthFirst Medical Center");
        // Weekdays twice (lunch break) and Saturday morning; five services; three accreditations and three holidays.
        Assert.Equal(11L, await CountAsync("ClinicOperatingHours", healthFirst));
        Assert.Equal(5L, await CountAsync("ClinicServiceTypes", healthFirst));
        Assert.Equal(3L, await CountAsync("ClinicAccreditations", healthFirst));
        Assert.Equal(3L, await CountAsync("ClinicClosures", healthFirst));
        Assert.Equal("Asia/Manila 30 4 True True", await database.ScalarAsync<string>($"""
            SELECT "TimeZoneId" || ' ' || "SlotLengthMinutes" || ' ' || "CapacityPerSlot" || ' ' || initcap("IsAccredited"::text) || ' ' || initcap("IsActive"::text)
            FROM "Clinics" WHERE "Id" = {healthFirst}
            """));

        // WellCare offers no PEME; MetroHealth works 20-minute slots without a lunch break.
        var wellCare = await ClinicIdAsync("WellCare Family Medical Clinic");
        Assert.Equal(0L, await database.ScalarAsync<long>($"""
            SELECT count(*) FROM "ClinicServiceTypes" c JOIN "MedicalServiceTypes" s ON s."Id" = c."ServiceTypeId"
            WHERE c."ClinicId" = {wellCare} AND s."Code" = 'PEME'
            """));
        var metroHealth = await ClinicIdAsync("MetroHealth Diagnostic Center");
        Assert.Equal(20, await database.ScalarAsync<int>($"""SELECT "SlotLengthMinutes" FROM "Clinics" WHERE "Id" = {metroHealth}"""));

        // The original names are gone; the other demo clinics keep the defaults and have no hours.
        Assert.Equal(0L, await database.ScalarAsync<long>("""SELECT count(*) FROM "Clinics" WHERE "Name" IN ('HealthFirst Clinic – Pasay', 'PrimeCare Medical Center', 'MetroHealth Clinic')"""));
        var harbor = await ClinicIdAsync("Harbor Medical Center");
        Assert.Equal(0L, await CountAsync("ClinicOperatingHours", harbor));
        Assert.Equal("Asia/Manila", await database.ScalarAsync<string>($"""SELECT "TimeZoneId" FROM "Clinics" WHERE "Id" = {harbor}"""));

        // The PEME package has its typical turnaround.
        Assert.Equal(4, await database.ScalarAsync<int>(
            $"""SELECT "TypicalTurnaroundWorkingDays" FROM "MedicalPackages" WHERE "ClientId" = {database.DemoClientId} AND "Code" = 'PEME-SEAFARER-STD'"""));
    }

    [DatabaseFact]
    public async Task SeedingTheClinicsAgain_ChangesNothing()
    {
        var result = await SeedClinicsAsync();

        Assert.True(result.DemoClientFound);
        Assert.Equal(SampleClinics, result.Clinics.Select(c => c.Name));
        Assert.All(result.Clinics, c => Assert.Equal(DemoClinicChange.Unchanged, c.Change));
    }

    [DatabaseFact]
    public async Task SeedingAgain_LeavesAClinicAloneThatSomebodyChanged()
    {
        var id = await ClinicIdAsync("MetroHealth Diagnostic Center");
        async Task SetAsync(string values) => Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "Clinics" SET {values} WHERE "Id" = {id}"""));
        try
        {
            await SetAsync($"\"City\" = 'Las Piñas', \"ModifiedBy\" = {database.DemoUserId}");

            var result = await SeedClinicsAsync();

            Assert.Equal([DemoClinicChange.Unchanged, DemoClinicChange.Unchanged, DemoClinicChange.KeptAsEdited], result.Clinics.Select(c => c.Change));
            Assert.Equal("Las Piñas", await database.ScalarAsync<string>($"""SELECT "City" FROM "Clinics" WHERE "Id" = {id}"""));
        }
        finally
        {
            await SetAsync("\"ModifiedBy\" = NULL");
            await SeedClinicsAsync();
        }

        Assert.Equal("Parañaque City", await database.ScalarAsync<string>($"""SELECT "City" FROM "Clinics" WHERE "Id" = {id}"""));
    }

    [DatabaseFact]
    public async Task ADatabaseSeededBeforeStep3_GetsTheSampleClinics_KeepingTheOriginalRows()
    {
        // As a database seeded earlier: the original name back, no details, and an extra closure.
        var id = await ClinicIdAsync("WellCare Family Medical Clinic");
        await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            DELETE FROM "ClinicOperatingHours" WHERE "ClinicId" = {id};
            DELETE FROM "ClinicServiceTypes" WHERE "ClinicId" = {id};
            DELETE FROM "ClinicAccreditations" WHERE "ClinicId" = {id};
            INSERT INTO "ClinicClosures" ("ClientId", "ClinicId", "Date", "CreatedAt") VALUES ({database.DemoClientId}, {id}, '2020-01-02', now());
            UPDATE "Clinics" SET "Name" = 'PrimeCare Medical Center', "City" = 'Makati', "Address" = NULL, "CapacityPerSlot" = 4 WHERE "Id" = {id};
            """);

        var result = await SeedClinicsAsync();

        Assert.Equal(DemoClinicChange.TakenOver, result.Clinics.Single(c => c.Name == "WellCare Family Medical Clinic").Change);
        Assert.Equal(id, await ClinicIdAsync("WellCare Family Medical Clinic"));
        Assert.Equal("Makati City 2", await database.ScalarAsync<string>($"""SELECT "City" || ' ' || "CapacityPerSlot" FROM "Clinics" WHERE "Id" = {id}"""));
        Assert.Equal(10L, await CountAsync("ClinicOperatingHours", id));
        Assert.Equal(4L, await CountAsync("ClinicServiceTypes", id));
        Assert.Equal(2L, await CountAsync("ClinicClosures", id));
        Assert.All((await SeedClinicsAsync()).Clinics, c => Assert.Equal(DemoClinicChange.Unchanged, c.Change));
    }

    [DatabaseFact]
    public async Task TheDatabase_RefusesInvalidClinicSettings_AndHours()
    {
        var id = await ClinicIdAsync("HealthFirst Medical Center");
        var rt = database.RuntimeConnectionString;

        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, $"""UPDATE "Clinics" SET "SlotLengthMinutes" = 5 WHERE "Id" = {id}"""));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, $"""UPDATE "Clinics" SET "CapacityPerSlot" = 0 WHERE "Id" = {id}"""));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, $"""UPDATE "Clinics" SET "TimeZoneId" = '' WHERE "Id" = {id}"""));
        // No default time zone: a clinic can't be added without one.
        Assert.Equal(NotNullViolation, await TestDatabase.TryExecuteAsync(rt, $"""
            INSERT INTO "Clinics" ("ClientId", "Name", "City", "CreatedAt") VALUES ({database.DemoClientId}, 'No Zone Clinic', 'Cebu', now())
            """));

        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, $"""
            INSERT INTO "ClinicOperatingHours" ("ClientId", "ClinicId", "DayOfWeek", "OpensAt", "ClosesAt", "CreatedAt")
            VALUES ({database.DemoClientId}, {id}, 'Sunday', '12:00', '08:00', now())
            """));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, $"""
            INSERT INTO "ClinicOperatingHours" ("ClientId", "ClinicId", "DayOfWeek", "OpensAt", "ClosesAt", "CreatedAt")
            VALUES ({database.DemoClientId}, {id}, 'Someday', '08:00', '12:00', now())
            """));
        Assert.Equal(UniqueViolation, await TestDatabase.TryExecuteAsync(rt, $"""
            INSERT INTO "ClinicClosures" ("ClientId", "ClinicId", "Date", "CreatedAt")
            SELECT "ClientId", "ClinicId", "Date", now() FROM "ClinicClosures" WHERE "ClinicId" = {id} LIMIT 1
            """));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, $"""
            INSERT INTO "ClinicAccreditations" ("ClientId", "ClinicId", "Code", "Name", "CreatedAt")
            VALUES ({database.DemoClientId}, {id}, 'lower case', 'Invalid', now())
            """));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt,
            $"""UPDATE "MedicalPackages" SET "TypicalTurnaroundWorkingDays" = 31 WHERE "ClientId" = {database.DemoClientId}"""));
    }

    [DatabaseFact]
    public async Task TheDatabase_RefusesLinksToAnotherClientsRows()
    {
        var id = await ClinicIdAsync("HealthFirst Medical Center");
        var otherClientsService = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "MedicalServiceTypes" WHERE "ClientId" = {database.NewClientId} AND "Code" = 'PEME'""");

        Assert.Equal(ForeignKeyViolation, await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString, $"""
            INSERT INTO "ClinicServiceTypes" ("ClientId", "ClinicId", "ServiceTypeId", "CreatedAt")
            VALUES ({database.DemoClientId}, {id}, {otherClientsService}, now())
            """));
        Assert.Equal(ForeignKeyViolation, await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString, $"""
            INSERT INTO "ClinicClosures" ("ClientId", "ClinicId", "Date", "CreatedAt")
            VALUES ({database.NewClientId}, {id}, '2030-01-01', now())
            """));
    }

    [DatabaseFact]
    public async Task TheDatabase_KeepsTheAppointmentWhole()
    {
        var clinic = await ClinicIdAsync("HealthFirst Medical Center");
        var draft = await database.ScalarAsync<int>($"""SELECT min("Id") FROM "MedicalRequests" WHERE "ClientId" = {database.DemoClientId} AND "Stage" <> 'Draft'""");
        var rt = database.RuntimeConnectionString;
        string Update(string set) => $"""UPDATE "MedicalRequests" SET {set} WHERE "Id" = {draft}""";

        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, Update(
            $"""
            "ClinicId" = {clinic}, "AppointmentDate" = '2030-01-07', "AppointmentStartTime" = NULL, "AppointmentTimeZoneId" = 'Asia/Manila'
            """)));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, Update(
            $"""
            "ClinicId" = {clinic}, "AppointmentDate" = '2030-01-07', "AppointmentStartTime" = '09:00', "AppointmentTimeZoneId" = NULL
            """)));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, Update(
            """
            "ClinicId" = NULL, "AppointmentDate" = '2030-01-07', "AppointmentStartTime" = '09:00', "AppointmentTimeZoneId" = 'Asia/Manila'
            """)));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, Update(
            """
            "AppointmentDate" = NULL, "AppointmentStartTime" = NULL, "AppointmentTimeZoneId" = NULL, "ScheduleWarningsAcknowledged" = TRUE
            """)));

        // A whole appointment is accepted (inside a transaction that is rolled back, so the demo data stays as seeded).
        Assert.Null(await TestDatabase.TryExecuteAsync(rt, $"""
            BEGIN;
            {Update($"""
                "ClinicId" = {clinic}, "AppointmentDate" = '2030-01-07', "AppointmentStartTime" = '09:00',
                "AppointmentTimeZoneId" = 'Asia/Manila', "ScheduleWarningsAcknowledged" = TRUE
                """)};
            ROLLBACK;
            """));
    }

    [DatabaseFact]
    public async Task TheIdempotentScript_MigratesExistingClinicsAndPackages_AndRunsTwice()
    {
        var name = $"{database.DatabaseName}_step3";
        var server = TestDatabase.ServerConnectionString!;
        await TestDatabase.TryExecuteAsync(server, $"""CREATE DATABASE "{name}";""");
        var fresh = new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString;
        try
        {
            string upToInitial, all;
            await using (var owner = TestDatabase.Services(fresh))
            await using (var scope = owner.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
                var migrator = db.GetService<IMigrator>();
                upToInitial = migrator.GenerateScript(toMigration: db.Database.GetMigrations().First(), options: MigrationsSqlGenerationOptions.Idempotent);
                all = migrator.GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
            }

            // A client in another zone with a clinic, from before Step 3 (and before Steps 1 and 2).
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, upToInitial));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, """
                INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES ('OLDCO', 'Old Co', 'Asia/Singapore', TRUE, now());
                INSERT INTO "Clinics" ("ClientId", "Name", "City", "CreatedAt") SELECT "Id", 'Old Clinic', 'Singapore', now() FROM "Clients";
                """));

            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, all));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, all));

            Assert.Equal("Asia/Singapore 30 4 true true", await database.ScalarAsync<string>("""
                SELECT "TimeZoneId" || ' ' || "SlotLengthMinutes" || ' ' || "CapacityPerSlot" || ' ' || "IsAccredited" || ' ' || "IsActive" FROM "Clinics"
                """, fresh));
            Assert.Equal(4, await database.ScalarAsync<int>("""SELECT "TypicalTurnaroundWorkingDays" FROM "MedicalPackages" """, fresh));
            Assert.Equal(NotNullViolation, await TestDatabase.TryExecuteAsync(fresh,
                """INSERT INTO "Clinics" ("ClientId", "Name", "City", "CreatedAt") SELECT "Id", 'New Clinic', 'Singapore', now() FROM "Clients" """));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await TestDatabase.TryExecuteAsync(server, $"""DROP DATABASE IF EXISTS "{name}" WITH (FORCE);""");
        }
    }
}
