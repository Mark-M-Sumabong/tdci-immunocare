using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Dashboard;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Crew;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// P1-6's must: one client never sees or changes another client's data. Run as the API runs: the runtime
/// account, one scope per "request", the client set by the request context.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ClientSeparationTests(TestDatabase database) : IAsyncLifetime
{
    private ServiceProvider services = null!;

    public Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        return Task.CompletedTask;
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    [DatabaseFact]
    public async Task EachClient_SeesOnlyItsOwnCrew()
    {
        var number = await AddNewClientCrewMemberAsync();

        await using (var demo = TestDatabase.Request(services, database.DemoClientId))
        {
            var db = demo.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            Assert.Equal(await CountCrewAsync(database.DemoClientId), await db.CrewMembers.CountAsync());
            Assert.False(await db.CrewMembers.AnyAsync(c => c.EmployeeNumber == number));
        }

        await using (var newClient = TestDatabase.Request(services, database.NewClientId))
        {
            var db = newClient.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            var crew = await db.CrewMembers.ToListAsync();
            Assert.Equal(await CountCrewAsync(database.NewClientId), crew.Count);
            Assert.All(crew, c => Assert.Equal(database.NewClientId, c.ClientId));
            Assert.Contains(crew, c => c.EmployeeNumber == number);
        }
    }

    [DatabaseFact]
    public async Task WithoutAClient_NothingIsVisible()
    {
        await using var scope = TestDatabase.Request(services, clientId: null);
        var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();

        Assert.Equal(0, await db.CrewMembers.CountAsync());
        Assert.Equal(0, await db.Users.CountAsync());
        Assert.Equal(0, await db.Appointments.CountAsync());
    }

    [DatabaseFact]
    public async Task AnotherClientsRecord_CannotBeLoadedOrSaved()
    {
        var number = await AddNewClientCrewMemberAsync();
        var id = await database.ScalarAsync<int>($"""SELECT "Id" FROM "CrewMembers" WHERE "EmployeeNumber" = '{number}'""");

        await using var demo = TestDatabase.Request(services, database.DemoClientId);
        var db = demo.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
        Assert.Null(await db.CrewMembers.FindAsync(id));

        db.CrewMembers.Add(NewCrewMember($"X-{Guid.NewGuid():N}"[..20], clientId: database.NewClientId));
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
    }

    [DatabaseFact]
    public async Task TheDatabase_RefusesACrossClientRoleAssignment()
    {
        // Even bypassing the application: the composite foreign keys include ClientId (Module 11a).
        var newClientRole = await database.ScalarAsync<int>($"""SELECT min("Id") FROM "Roles" WHERE "ClientId" = {database.NewClientId}""");
        const string ForeignKeyViolation = "23503";

        Assert.Equal(ForeignKeyViolation, await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString, $"""
            INSERT INTO "UserRoles" ("ClientId", "UserId", "RoleId", "CreatedAt")
            VALUES ({database.DemoClientId}, {database.DemoUserId}, {newClientRole}, now())
            """));
        Assert.Equal(ForeignKeyViolation, await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString, $"""
            INSERT INTO "UserRoles" ("ClientId", "UserId", "RoleId", "CreatedAt")
            VALUES ({database.NewClientId}, {database.DemoUserId}, {newClientRole}, now())
            """));
    }

    [DatabaseFact]
    public async Task Dashboard_CountsOnlyTheClientsOwnCrew()
    {
        await AddNewClientCrewMemberAsync();

        foreach (var clientId in new[] { database.DemoClientId, database.NewClientId })
        {
            await using var scope = TestDatabase.Request(services, clientId);
            var dashboard = await scope.ServiceProvider.GetRequiredService<IDashboardQueries>().GetAsync(CancellationToken.None);
            var active = await database.ScalarAsync<long>($"""SELECT count(*) FROM "CrewMembers" WHERE "ClientId" = {clientId} AND "IsActive" """);
            Assert.Equal(active, dashboard.Summary.TotalCrew);
        }
    }

    [DatabaseFact]
    public async Task AuditTrail_AndPeopleSearch_StayWithinTheClient()
    {
        var number = await AddNewClientCrewMemberAsync();
        var id = await database.ScalarAsync<int>($"""SELECT "Id" FROM "CrewMembers" WHERE "EmployeeNumber" = '{number}'""");

        await using (var demo = TestDatabase.Request(services, database.DemoClientId))
        {
            var audit = demo.ServiceProvider.GetRequiredService<IAuditQueries>();
            var changes = await audit.ListChangesAsync(new ChangeFilter(EntityType: "CrewMembers", EntityId: id), CancellationToken.None);
            Assert.Empty(changes.Items);
            Assert.Empty(await audit.FindPeopleAsync(number, CancellationToken.None));
        }

        await using (var newClient = TestDatabase.Request(services, database.NewClientId))
        {
            var audit = newClient.ServiceProvider.GetRequiredService<IAuditQueries>();
            var changes = await audit.ListChangesAsync(new ChangeFilter(EntityType: "CrewMembers", EntityId: id), CancellationToken.None);
            Assert.Equal("Insert", Assert.Single(changes.Items).Action);
            Assert.Equal(id, Assert.Single(await audit.FindPeopleAsync(number, CancellationToken.None)).Id);
        }
    }

    [DatabaseFact]
    public async Task PeopleSearch_TreatsWildcardsAsText()
    {
        await using var demo = TestDatabase.Request(services, database.DemoClientId);
        var audit = demo.ServiceProvider.GetRequiredService<IAuditQueries>();

        Assert.Empty(await audit.FindPeopleAsync("%", CancellationToken.None));
        Assert.Empty(await audit.FindPeopleAsync("__", CancellationToken.None));
        Assert.NotEmpty(await audit.FindPeopleAsync("CRW-000", CancellationToken.None));
    }

    /// <summary>Adds a crew member to the (otherwise empty) NEWCO client, the way the API would; returns its number.</summary>
    private async Task<string> AddNewClientCrewMemberAsync()
    {
        var number = $"NEW-{Guid.NewGuid():N}"[..16];
        await using var scope = TestDatabase.Request(services, database.NewClientId, database.DemoUserId);
        var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
        db.CrewMembers.Add(NewCrewMember(number));
        await db.SaveChangesAsync();
        return number;
    }

    private Task<long> CountCrewAsync(int clientId) =>
        database.ScalarAsync<long>($"""SELECT count(*) FROM "CrewMembers" WHERE "ClientId" = {clientId}""");

    internal static CrewMember NewCrewMember(string number, int clientId = 0) => new()
    {
        ClientId = clientId,
        EmployeeNumber = number,
        FamilyName = "Separate",
        GivenName = "Test",
        Position = "Cook",
        Readiness = MedicalReadiness.Ready,
        JoinedOn = new DateOnly(2026, 1, 5),
    };
}

/// <summary>The change history is part of the same transaction as the change (Module 12a).</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ChangeHistoryTests(TestDatabase database)
{
    [DatabaseFact]
    public async Task ASave_WritesItsHistory()
    {
        await using var services = TestDatabase.Services(database.RuntimeConnectionString);
        await using var scope = TestDatabase.Request(services, database.NewClientId, database.DemoUserId);
        var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
        var clinic = new Clinic { Name = "History Test Clinic", City = "Cebu", TimeZoneId = "Asia/Manila" };
        db.Clinics.Add(clinic);

        await db.SaveChangesAsync();

        var row = await database.ScalarAsync<string>($"""
            SELECT "Action" || ' ' || "ClientId" || ' ' || "UserId" || ' ' || ("Changes" -> 'Name' ->> 'new')
            FROM "AuditLogs" WHERE "EntityType" = 'Clinics' AND "EntityId" = {clinic.Id}
            """);
        Assert.Equal($"Insert {database.NewClientId} {database.DemoUserId} History Test Clinic", row);
    }

    [DatabaseFact]
    public async Task AFailedSave_LeavesNoHistory()
    {
        var before = await database.ScalarAsync<long>("""SELECT count(*) FROM "AuditLogs" """);
        var number = $"DUP-{Guid.NewGuid():N}"[..16];
        await using var services = TestDatabase.Services(database.RuntimeConnectionString);
        await using var scope = TestDatabase.Request(services, database.NewClientId, database.DemoUserId);
        var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
        // Employee numbers are unique within a client: the second insert fails, so the whole save is undone.
        db.Clinics.Add(new Clinic { Name = "Rolled Back Clinic", City = "Cebu", TimeZoneId = "Asia/Manila" });
        db.CrewMembers.Add(ClientSeparationTests.NewCrewMember(number));
        db.CrewMembers.Add(ClientSeparationTests.NewCrewMember(number));

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());

        Assert.Equal(before, await database.ScalarAsync<long>("""SELECT count(*) FROM "AuditLogs" """));
        Assert.Equal(0L, await database.ScalarAsync<long>("""SELECT count(*) FROM "Clinics" WHERE "Name" = 'Rolled Back Clinic'"""));
    }
}
