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

/// <summary>A company of its own with three clinics and a few appointments, for the tests of Clinic Management.</summary>
public abstract class ClinicCompanyTests(TestDatabase shared) : IAsyncLifetime
{
    protected readonly TestDatabase database = shared;

    // A Monday, 09:00 in Manila.
    protected static readonly DateOnly Today = new(2031, 6, 16);
    protected static readonly DateTimeOffset Now = new DateTimeOffset(2031, 6, 16, 9, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime();

    private readonly string code = $"CL{RandomNumberGenerator.GetHexString(8)}";
    protected readonly Dictionary<string, int> clinics = [];
    protected readonly Dictionary<string, int> requests = [];
    protected ServiceProvider services = null!;
    protected int clientId;
    protected int officerId;
    protected int crewingId;
    protected int crewId;
    protected int pemeId;

    /// <summary>
    /// Harbor opens on weekdays 09:00–11:00 for one person an hour and is closed on Wednesday. Its appointments: one begun
    /// today, Tuesday 09:00, and two on the closed Wednesday, one of them the officer's.
    /// </summary>
    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        await SqlAsync($"""INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES ('{code}', 'Clinic Test', 'Asia/Manila', TRUE, now())""");
        clientId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "Clients" WHERE "Code" = '{code}'""");
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISystemRoleSync>().SyncAllClientsAsync(CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<IStandardLookupSync>().SyncClientAsync(clientId, CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<IStandardServiceCoverageSync>().SyncClientAsync(clientId, CancellationToken.None);
        }

        officerId = await UserAsync(SystemRoles.MedicalOfficer);
        crewingId = await UserAsync(SystemRoles.CrewingOfficer);
        pemeId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalServiceTypes" WHERE "ClientId" = {clientId} AND "Code" = 'PEME'""");
        await using (var scope = TestDatabase.Request(services, clientId, officerId))
        {
            var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            var member = ClientSeparationTests.NewCrewMember($"{code}-1", clientId);
            db.CrewMembers.Add(member);
            var harbor = New("Harbor", accredited: true);
            harbor.ServiceTypes = [new() { ClientId = clientId, ServiceTypeId = pemeId }];
            harbor.OperatingHours = [.. Enumerable.Range(1, 5).Select(day => new ClinicOperatingHours { ClientId = clientId, DayOfWeek = (DayOfWeek)day, OpensAt = new(9, 0), ClosesAt = new(11, 0) })];
            harbor.Closures = [new() { ClientId = clientId, Date = Today.AddDays(2), Reason = "Fiesta" }, new() { ClientId = clientId, Date = Today.AddDays(-3) }];
            harbor.Accreditations = [new() { ClientId = clientId, Code = "DOH", Name = "Department of Health", ExpiresOn = Today.AddDays(30) }];
            var closed = New("Closed", accredited: true);
            closed.IsActive = false;
            var added = New("New", accredited: false);
            db.Clinics.AddRange(harbor, closed, added);
            await db.SaveChangesAsync();
            crewId = member.Id;
            (clinics["Harbor"], clinics["Closed"], clinics["New"]) = (harbor.Id, closed.Id, added.Id);
            db.ClinicContracts.Add(new() { ClientId = clientId, ClinicId = harbor.Id, Reference = "MSA-1", StartsOn = Today.AddDays(-30), EndsOn = Today.AddDays(300) });
            db.ClinicContacts.Add(new() { ClientId = clientId, ClinicId = harbor.Id, Name = "Cara Contact" });
            db.ClinicStatusChanges.Add(new() { ClientId = clientId, ClinicId = harbor.Id, WasActive = true, IsActive = true, IsAccredited = true, Reason = "Visited" });
            await db.SaveChangesAsync();
        }

        await RequestAsync("begun", "Harbor", 0, 9, crewingId);
        await RequestAsync("tuesday", "Harbor", 1, 9, crewingId);
        await RequestAsync("mine", "Harbor", 2, 9, crewingId, "PendingApproval");
        await RequestAsync("theirs", "Harbor", 2, 10, officerId, "Approved");
        await RequestAsync("cancelled", "Harbor", 1, 10, crewingId, "Cancelled");
        await RequestAsync("draft", "Harbor", 1, 10, crewingId, "Draft");
        await RequestAsync("closed", "Closed", 3, 9, officerId);
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    // ---- Setup ----

    protected const string RequestColumns = """
        "ClientId", "RequestNumber", "SubmissionNumber", "CrewMemberId", "RequestType", "PurposeId", "Type", "Stage", "Priority",
        "RequestingUnitId", "TargetCompletionDate", "CoverageOverriddenFromPolicy", "ScheduleWarningsAcknowledged", "SubmissionAttested", "RequestedAt", "CreatedAt", "CreatedBy", "RescheduleCount",
        "ClinicId", "AppointmentDate", "AppointmentStartTime", "AppointmentTimeZoneId"
        """;

    protected Clinic New(string name, bool accredited) => new() { ClientId = clientId, Name = name, City = "Cebu", TimeZoneId = "Asia/Manila", SlotLengthMinutes = 60, CapacityPerSlot = 1, IsAccredited = accredited };

    protected async Task RequestAsync(string name, string clinic, int days, int hour, int createdBy, string stage = "Scheduled")
    {
        var number = $"{requests.Count + 1:000000}";
        await SqlAsync($"""
            INSERT INTO "MedicalRequests" ({RequestColumns})
            SELECT {clientId}, 'MR-2031-{number}', {(stage == "Draft" ? "NULL" : $"'IMC-REQ-2031-{number}'")}, {crewId}, 'MedicalService', p."Id", p."ReportingType", '{stage}', 'Standard',
                (SELECT min("Id") FROM "RequestingUnits" WHERE "ClientId" = {clientId}), DATE '2031-09-01', FALSE, FALSE, FALSE, {(stage == "Draft" ? "NULL" : "now()")}, now(), {createdBy}, 0,
                {clinics[clinic]}, DATE '{Today.AddDays(days):yyyy-MM-dd}', TIME '{hour:00}:00', 'Asia/Manila'
            FROM "MedicalRequestPurposes" p WHERE p."ClientId" = {clientId} AND p."Code" = 'PEME';
            INSERT INTO "MedicalRequestServices" ("ClientId", "MedicalRequestId", "ServiceTypeId", "CreatedAt")
            SELECT "ClientId", "Id", {pemeId}, now() FROM "MedicalRequests" WHERE "ClientId" = {clientId} AND "RequestNumber" = 'MR-2031-{number}';
            """);
        requests[name] = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequests" WHERE "ClientId" = {clientId} AND "RequestNumber" = 'MR-2031-{number}'""");
    }

    protected async Task SqlAsync(string sql) => Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, sql));

    protected async Task<int> UserAsync(string role)
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser(code, $"clinics.{Guid.NewGuid():N}@demo.example", $"Clinic {role}", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    protected static ClinicDirectoryService Directory(AsyncServiceScope scope, params string[] permissions)
    {
        var provider = scope.ServiceProvider;
        return new ClinicDirectoryService(
            provider.GetRequiredService<IClinicDirectoryStore>(), provider.GetRequiredService<ITrackingCountCache>(), provider.GetRequiredService<IWorkingCalendars>(),
            provider.GetRequiredService<ICurrentClient>(), provider.GetRequiredService<ICurrentUser>(), new Granted(permissions), new FixedClock());
    }

    protected sealed class Granted(params string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }

    protected sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
