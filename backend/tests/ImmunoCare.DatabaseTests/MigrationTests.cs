using ImmunoCare.Application.Abstractions;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>The deployment path: migrations from an empty database, run again, and the runtime account's rights.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class MigrationTests(TestDatabase database)
{
    [DatabaseFact]
    public async Task AllMigrations_ApplyToAnEmptyDatabase_AndTheModelHasNoUnmigratedChanges()
    {
        await using var services = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = services.CreateAsyncScope();

        Assert.Empty(await scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>().GetPendingMigrationsAsync(CancellationToken.None));
        // A model change without a migration would fail here (the same check as "dotnet ef migrations has-pending-model-changes").
        Assert.False(scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>().Database.HasPendingModelChanges());
    }

    [DatabaseFact]
    public async Task MigrateAndGrant_CanRunAgain()
    {
        await using var services = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = services.CreateAsyncScope();
        var migrator = scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>();

        await migrator.MigrateAsync(CancellationToken.None);
        await migrator.GrantRuntimeAccessAsync(database.RuntimeRole, CancellationToken.None);

        Assert.Empty(await migrator.GetPendingMigrationsAsync(CancellationToken.None));
    }

    [DatabaseFact]
    public async Task ReadinessCheck_PassesOnTheRuntimeAccount()
    {
        // The running API checks for missing migrations with the runtime account (read-only on the history).
        await using var services = TestDatabase.Services(database.RuntimeConnectionString);
        await using var scope = services.CreateAsyncScope();

        await scope.ServiceProvider.GetRequiredService<IDatabaseConnectivityCheck>().CheckAsync(CancellationToken.None);
    }

    [DatabaseFact]
    public async Task Grant_RefusesTheOwner_AnUnknownRole_AndAnInvalidName()
    {
        await using var services = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = services.CreateAsyncScope();
        var migrator = scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>();
        var owner = await database.ScalarAsync<string>("SELECT current_user::text");

        await Assert.ThrowsAsync<RuntimeAccessException>(() => migrator.GrantRuntimeAccessAsync(owner, CancellationToken.None));
        await Assert.ThrowsAsync<RuntimeAccessException>(() => migrator.GrantRuntimeAccessAsync("no_such_role_42", CancellationToken.None));
        await Assert.ThrowsAsync<RuntimeAccessException>(() => migrator.GrantRuntimeAccessAsync("x\"; DROP TABLE \"Users", CancellationToken.None));
    }
}

/// <summary>What the API's own database account can and cannot do (P0-3: the runtime account can't change the schema).</summary>
[Collection(DatabaseCollection.Name)]
public sealed class RuntimeAccessTests(TestDatabase database)
{
    private const string InsufficientPrivilege = "42501";

    [DatabaseFact]
    public async Task RuntimeAccount_ReadsAndWritesData()
    {
        var runtime = database.RuntimeConnectionString;

        Assert.True(await database.ScalarAsync<long>("""SELECT count(*) FROM "CrewMembers" """, runtime) > 0);
        Assert.Null(await TestDatabase.TryExecuteAsync(runtime, """UPDATE "CrewMembers" SET "Position" = "Position" WHERE "Id" = (SELECT min("Id") FROM "CrewMembers")"""));
        Assert.Null(await TestDatabase.TryExecuteAsync(runtime, """
            INSERT INTO "AccessLogs" ("OccurredAt", "Event") VALUES (now(), 'test.runtime-insert')
            """));
    }

    [DatabaseFact]
    public async Task RuntimeAccount_CannotChangeTheSchema()
    {
        var runtime = database.RuntimeConnectionString;

        Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(runtime, """DROP TABLE "Clinics" """));
        Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(runtime, """ALTER TABLE "Users" ADD COLUMN "Sneaky" text"""));
        Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(runtime, """TRUNCATE "Appointments" """));
        Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(runtime, """CREATE TABLE "Sneaky" ("Id" int)"""));
        Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(runtime, """DELETE FROM "__EFMigrationsHistory" """));
    }

    [DatabaseFact]
    public async Task RuntimeAccount_CannotChangeOrEmptyTheLogs()
    {
        var runtime = database.RuntimeConnectionString;

        foreach (var table in new[] { "AuditLogs", "AccessLogs" })
        {
            Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(runtime, $"""UPDATE "{table}" SET "TraceId" = 'x'"""));
            Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(runtime, $"""DELETE FROM "{table}" """));
            Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(runtime, $"""TRUNCATE "{table}" """));
        }
    }

    [DatabaseFact]
    public async Task EvenTheOwner_CannotChangeALogEntry()
    {
        // The append-only trigger (Module 12a) holds for every account that can write the table.
        await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, """
            INSERT INTO "AccessLogs" ("OccurredAt", "Event") VALUES (now(), 'test.owner-insert')
            """);

        Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, """UPDATE "AccessLogs" SET "Event" = 'x'"""));
        Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, """DELETE FROM "AccessLogs" """));
    }
}
