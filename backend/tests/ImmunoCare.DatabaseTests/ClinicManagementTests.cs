using ImmunoCare.Domain.Clinics;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ImmunoCare.DatabaseTests;

/// <summary>Clinic Management (clinic-management.md, section 7): the schema, its constraints and its migration.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ClinicManagementTests(TestDatabase database) : IAsyncLifetime
{
    private const string CheckViolation = "23514";
    private const string ForeignKeyViolation = "23503";
    private const string UniqueViolation = "23505";
    private const string Migration = "ClinicManagement";

    private ServiceProvider services = null!;
    private int clinicId;

    /// <summary>A clinic of its own, so no other test's figures change.</summary>
    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        clinicId = await InClientAsync(async db =>
        {
            var clinic = new Clinic
            {
                ClientId = database.DemoClientId, Name = $"Managed Clinic {Guid.NewGuid():N}", City = "Cebu", TimeZoneId = "Asia/Manila", IsAccredited = false,
                Accreditations = [new ClinicAccreditation { ClientId = database.DemoClientId, Code = "DOH", Name = "Department of Health", Number = "DOH-123", ExpiresOn = new(2031, 6, 30) }],
            };
            db.Clinics.Add(clinic);
            await db.SaveChangesAsync();
            return clinic.Id;
        });
    }

    public async Task DisposeAsync()
    {
        await services.DisposeAsync();
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            DELETE FROM "ClinicContracts" WHERE "ClinicId" = {clinicId};
            DELETE FROM "ClinicStatusChanges" WHERE "ClinicId" = {clinicId};
            DELETE FROM "Clinics" WHERE "Id" = {clinicId};
            """));
    }

    private async Task<T> InClientAsync<T>(Func<ImmunoCareDbContext, Task<T>> work, int? clientId = null)
    {
        await using var scope = TestDatabase.Request(services, clientId ?? database.DemoClientId, database.DemoUserId);
        return await work(scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>());
    }

    private string InsertContract(string reference, string starts, string ends, string ended = "NULL", string reason = "NULL", int? client = null) => $"""
        INSERT INTO "ClinicContracts" ("ClientId", "ClinicId", "Reference", "StartsOn", "EndsOn", "EndedOn", "EndReason", "CreatedAt")
        VALUES ({client ?? database.DemoClientId}, {clinicId}, '{reference}', {starts}, {ends}, {ended}, {reason}, now())
        """;

    private string InsertStatusChange(string switches, string reason) => $"""
        INSERT INTO "ClinicStatusChanges" ("ClientId", "ClinicId", "WasActive", "WasAccredited", "IsActive", "IsAccredited", "Reason", "CreatedAt")
        VALUES ({database.DemoClientId}, {clinicId}, {switches}, '{reason}', now())
        """;

    [DatabaseFact]
    public async Task ContractsStatusChangesAndAccreditationDates_AreStored_AndStayInTheirCompany()
    {
        await InClientAsync(async db =>
        {
            db.ClinicContracts.Add(new ClinicContract
            {
                ClientId = database.DemoClientId, ClinicId = clinicId, Reference = "MSA-1", StartsOn = new(2031, 1, 1), EndsOn = new(2031, 12, 31), EndedOn = new(2031, 5, 31), EndReason = "Moved",
            });
            db.ClinicStatusChanges.Add(new ClinicStatusChange
            {
                ClientId = database.DemoClientId, ClinicId = clinicId, WasActive = true, WasAccredited = false, IsActive = true, IsAccredited = true, Reason = "Visited",
            });
            return await db.SaveChangesAsync();
        });

        var (contract, change, accreditation) = await InClientAsync(async db => (
            await db.ClinicContracts.AsNoTracking().SingleAsync(c => c.ClinicId == clinicId),
            await db.ClinicStatusChanges.AsNoTracking().SingleAsync(c => c.ClinicId == clinicId),
            await db.ClinicAccreditations.AsNoTracking().SingleAsync(a => a.ClinicId == clinicId)));
        Assert.Equal((new DateOnly(2031, 5, 31), "Moved"), (contract.LastDay, contract.EndReason));
        Assert.Equal((true, "Visited", database.DemoUserId), (change.IsAccredited, change.Reason, change.CreatedBy));
        Assert.Equal(("DOH-123", new DateOnly(2031, 6, 30)), (accreditation.Number, accreditation.ExpiresOn));

        Assert.Equal((0, 0), await InClientAsync(
            async db => (await db.ClinicContracts.CountAsync(c => c.ClinicId == clinicId), await db.ClinicStatusChanges.CountAsync(c => c.ClinicId == clinicId)), database.NewClientId));
        Assert.Equal(ForeignKeyViolation, await TestDatabase.TryExecuteAsync(
            database.RuntimeConnectionString, InsertContract("OTHER", "'2032-01-01'", "'2032-12-31'", client: database.NewClientId)));
    }

    [DatabaseFact]
    public async Task TheDatabase_RefusesAContractOrStatusChangeThatMakesNoSense()
    {
        var rt = database.RuntimeConnectionString;
        Assert.Null(await TestDatabase.TryExecuteAsync(rt, InsertContract("A", "'2031-01-01'", "'2031-12-31'")));
        Assert.Equal(UniqueViolation, await TestDatabase.TryExecuteAsync(rt, InsertContract("A", "'2032-01-01'", "'2032-12-31'")));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, InsertContract(" ", "'2032-01-01'", "'2032-12-31'")));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, InsertContract("B", "'2032-01-02'", "'2032-01-01'")));
        // An early end needs its reason, and lies before the signed one.
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, InsertContract("B", "'2032-01-01'", "'2032-12-31'", "'2032-06-30'")));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, InsertContract("B", "'2032-01-01'", "'2032-12-31'", "'2032-12-31'", "'Moved'")));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, InsertContract("B", "'2032-01-01'", "'2032-12-31'", "'2031-12-30'", "'Moved'")));
        // The day before it starts: called off before it began.
        Assert.Null(await TestDatabase.TryExecuteAsync(rt, InsertContract("B", "'2032-01-01'", "'2032-12-31'", "'2031-12-31'", "'Moved'")));

        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, InsertStatusChange("TRUE, TRUE, TRUE, TRUE", "Nothing changed")));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, InsertStatusChange("TRUE, TRUE, FALSE, TRUE", " ")));
    }

    [DatabaseFact]
    public async Task AnOlderVersionOfAClinic_NeverOverwritesANewerOne()
    {
        var seen = await InClientAsync(db => db.Clinics.AsNoTracking().Where(c => c.Id == clinicId).Select(c => c.Version).SingleAsync());
        Task<int> SaveAsync(string city) => InClientAsync(async db =>
        {
            var clinic = await db.Clinics.SingleAsync(c => c.Id == clinicId);
            db.Entry(clinic).Property(c => c.Version).OriginalValue = seen;
            clinic.City = city;
            return await db.SaveChangesAsync();
        });

        Assert.Equal(1, await SaveAsync("Davao"));
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => SaveAsync("Iloilo"));
        Assert.Equal("Davao", await database.ScalarAsync<string>($"""SELECT "City" FROM "Clinics" WHERE "Id" = {clinicId}"""));
    }

    [DatabaseFact]
    public async Task TheMigration_KeepsExistingClinics_RunsTwice_AndCanBeTakenBack()
    {
        var name = $"{database.DatabaseName}_clinics";
        var server = TestDatabase.ServerConnectionString!;
        await TestDatabase.TryExecuteAsync(server, $"""CREATE DATABASE "{name}";""");
        var fresh = new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString;
        try
        {
            string before, script, back;
            await using (var owner = TestDatabase.Services(fresh))
            await using (var scope = owner.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
                var all = db.Database.GetMigrations().ToList();
                var at = all.FindIndex(m => m.EndsWith($"_{Migration}", StringComparison.Ordinal));
                var migrator = db.GetService<IMigrator>();
                before = migrator.GenerateScript(toMigration: all[at - 1], options: MigrationsSqlGenerationOptions.Idempotent);
                script = migrator.GenerateScript(all[at - 1], all[at], MigrationsSqlGenerationOptions.Idempotent);
                back = migrator.GenerateScript(all[at], all[at - 1], MigrationsSqlGenerationOptions.Idempotent);
            }

            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, before));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, """
                INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES ('OLDCO', 'Old Co', 'Asia/Manila', TRUE, now());
                INSERT INTO "Clinics" ("ClientId", "Name", "City", "TimeZoneId", "CreatedAt") SELECT "Id", 'Old Clinic', 'Cebu', 'Asia/Manila', now() FROM "Clients";
                INSERT INTO "ClinicAccreditations" ("ClientId", "ClinicId", "Code", "Name", "CreatedAt") SELECT "ClientId", "Id", 'DOH', 'Department of Health', now() FROM "Clinics";
                """));

            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, script));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, script));
            Assert.Equal("Old Clinic DOH true", await database.ScalarAsync<string>("""
                SELECT c."Name" || ' ' || a."Code" || ' ' || (a."Number" IS NULL AND a."ExpiresOn" IS NULL)
                FROM "Clinics" c JOIN "ClinicAccreditations" a ON a."ClinicId" = c."Id"
                """, fresh));
            Assert.Equal(0L, await database.ScalarAsync<long>("""SELECT count(*) FROM "ClinicContracts" """, fresh));

            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, back));
            Assert.Equal(1L, await database.ScalarAsync<long>("""SELECT count(*) FROM "ClinicAccreditations" """, fresh));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await TestDatabase.TryExecuteAsync(server, $"""DROP DATABASE IF EXISTS "{name}" WITH (FORCE);""");
        }
    }
}
