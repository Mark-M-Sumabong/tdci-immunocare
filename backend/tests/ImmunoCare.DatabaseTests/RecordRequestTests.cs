using System.Security.Cryptography;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Record Requests on a real PostgreSQL as the API's runtime account (record-requests.md): which rows each view and filter
/// has, in which order, for whom; and giving a request to someone else.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class RecordRequestTests(TestDatabase database) : IAsyncLifetime
{
    private static readonly DateOnly Today = new(2031, 6, 16);
    private static readonly DateTimeOffset Now = new DateTimeOffset(2031, 6, 16, 9, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime();
    private static readonly string[] Officer = [Permissions.CrewRecordsView, Permissions.CrewRecordsViewClinical, Permissions.CrewRecordsRequestUpdate, Permissions.CrewRecordsEdit];
    private static readonly string[] StatusOnly = [Permissions.CrewRecordsView];

    private readonly string code = $"RQ{RandomNumberGenerator.GetHexString(8)}";
    private readonly Dictionary<(string Kind, int Id), string> names = [];
    private ServiceProvider services = null!;
    private int clientId;
    private int anaId;
    private int omarId;
    private int clerkId;
    private int vesselId;
    private int numbers;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES ('{code}', 'Record Requests Test', 'Asia/Manila', TRUE, now())"""));
        clientId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "Clients" WHERE "Code" = '{code}'""");
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISystemRoleSync>().SyncAllClientsAsync(CancellationToken.None);
        }

        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ICrewRecordMaintenance>().RunAsync(CancellationToken.None);
        }

        anaId = await UserAsync("Ana", SystemRoles.MedicalOfficer);
        omarId = await UserAsync("Omar", SystemRoles.MedicalOfficer);
        clerkId = await UserAsync("Carla", SystemRoles.HrManager);

        int onBoard, ashore, third, left, examId, certificateId;
        await using (var scope = Request(anaId))
        {
            var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            var people = new[] { "Reyes", "Santos", "Torres", "Uy" }.Select((name, i) =>
            {
                var member = ClientSeparationTests.NewCrewMember($"{code}-{i}", clientId);
                member.FamilyName = name;
                member.IsActive = name != "Uy";
                return member;
            }).ToList();
            var vessel = new Vessel { ClientId = clientId, Name = "MV Aurora" };
            db.CrewMembers.AddRange(people);
            db.Vessels.Add(vessel);
            await db.SaveChangesAsync();
            (onBoard, ashore, third, left, vesselId) = (people[0].Id, people[1].Id, people[2].Id, people[3].Id, vessel.Id);
            db.CrewDeployments.Add(new CrewDeployment
            {
                ClientId = clientId, CrewMemberId = onBoard, VesselId = vesselId, Position = "Cook", JoiningDate = Today.AddDays(9), Status = DeploymentStatus.Planned,
            });
            var exam = new MedicalRecordEntry
            {
                ClientId = clientId, CrewMemberId = third, Kind = RecordEntryKind.MedicalRecord, Source = RecordEntrySource.Manual, Purpose = RecordPurpose.Peme,
                Coverage = [RecordCoverage.MedicalHistoryExam], ExamDate = Today.AddDays(-340), ExternalProvider = "Harbor Test Clinic", Outcome = FitnessOutcome.FitToWork,
            };
            var certificate = new CrewCertificate
            {
                ClientId = clientId, CrewMemberId = third, Entry = exam, Issuer = "Harbor Test Clinic", Number = "SECRET-1", IssuedOn = Today.AddDays(-340), ExpiresOn = Today.AddDays(20),
                CertificateTypeId = await db.CrewCertificateTypes.Where(t => t.Code == StandardCrewRecords.MedicalCertificateCode).Select(t => t.Id).SingleAsync(),
            };
            db.MedicalRecordEntries.Add(exam);
            db.CrewCertificates.Add(certificate);
            exam.Activate("CMR-2030-000900", anaId, Now.AddDays(-340), Guid.NewGuid());
            certificate.File();
            await db.SaveChangesAsync();
            (examId, certificateId) = (exam.Id, certificate.Id);
        }

        await AskedAsync("late", onBoard, anaId, Today.AddDays(-1), reason: "certificate-expiring");
        await AskedAsync("today", ashore, anaId, Today);
        await AskedAsync("undated", third, omarId, null);
        await AskedAsync("left", left, omarId, Today.AddDays(3));
        await AskedAsync("cancelled", onBoard, omarId, Today.AddDays(-9), close: r => r.Cancel(clerkId, Now.AddDays(-5)));
        await UpdateAsync("my draft", ashore, anaId, Today.AddDays(-2));
        await UpdateAsync("omar's draft", ashore, omarId, Today.AddDays(-2));
        await UpdateAsync("rejected", onBoard, anaId, Today.AddDays(-20), close: u => u.Reject(omarId, Now.AddDays(-10)));
        await UpdateAsync("rejected long ago", onBoard, anaId, null, close: u => u.Reject(omarId, Now.AddDays(-31)));
        await UpdateAsync("applied", onBoard, anaId, null, close: u => u.Apply(omarId, Now.AddDays(-20)));
        await UpdateAsync("waiting", third, omarId, Today.AddDays(1), certificate: certificateId, close: _ => { });
        await UpdateAsync("waiting examination", third, anaId, null, entry: examId, close: _ => { });
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    [DatabaseFact]
    public async Task EachView_HasItsRows_InOrder()
    {
        Assert.Equal(["my draft", "late", "today", "rejected"], await NamesAsync(new() { View = "mine" }));
        Assert.Equal(["my draft", "late", "today", "waiting", "left", "undated", "waiting examination"], await NamesAsync(new() { View = "open" }));
        Assert.Equal(["cancelled", "rejected", "applied", "rejected long ago"], await NamesAsync(new() { View = "closed" }));
        // Somebody else's draft is only theirs.
        Assert.Equal(["omar's draft", "left", "undated"], await NamesAsync(new() { View = "mine" }, omarId));

        var options = await OptionsAsync(anaId, Officer);
        Assert.Equal(new RecordRequestCountsView(4, 7, 2), options.Counts);
        Assert.Equal(["request", "update"], options.Kinds);
        Assert.Equal(["Ana", "Omar"], options.Assignees.Select(a => a.Name));
        Assert.Equal(["MV Aurora"], options.Vessels.Select(v => v.Name));
        Assert.Equal(5, options.Reasons.Count);
    }

    [DatabaseFact]
    public async Task Filters_AndPages_LeaveTheRightRows()
    {
        Task<List<string>> Open(RecordRequestInput input) => NamesAsync(input with { View = "open" });
        Assert.Equal(["my draft", "late"], await Open(new() { Overdue = true }));
        Assert.Empty(await NamesAsync(new() { View = "closed", Overdue = true }));
        Assert.Equal(["late", "today", "left", "undated"], await Open(new() { Kind = "request" }));
        Assert.Equal(["my draft", "waiting", "waiting examination"], await Open(new() { Kind = "update" }));
        Assert.Equal(["late"], await Open(new() { Reason = "certificate-expiring" }));
        Assert.Equal(["late", "today"], await Open(new() { Assignee = anaId }));
        Assert.Empty(await Open(new() { Assignee = anaId, Kind = "update" }));
        Assert.Equal(["late"], await Open(new() { Vessel = $"{vesselId}" }));
        Assert.Equal(["my draft", "today", "waiting", "left", "undated", "waiting examination"], await Open(new() { Vessel = "none" }));
        Assert.Equal(["my draft", "today"], await Open(new() { Q = "santos" }));
        Assert.Equal(["left"], await Open(new() { Q = $"{code}-3" }));
        Assert.Empty(await Open(new() { Q = "%%" }));

        List<string> paged = [];
        for (var page = 1; page <= 4; page++)
        {
            paged.AddRange(await Open(new() { Page = page, PageSize = 2 }));
        }

        Assert.Equal(await Open(new()), paged);
    }

    [DatabaseFact]
    public async Task ARow_SaysWhatAndWho_WithoutValues()
    {
        var rows = (await ListAsync(new() { View = "open" }, anaId, Officer)).View!.Items.ToDictionary(Name);

        Assert.Equal(("Reyes, Test", "MV Aurora", "Certificate is expiring", "Carla", "Ana", true), (rows["late"].CrewName, rows["late"].VesselName, rows["late"].ReasonName,
            rows["late"].RequestedByName, rows["late"].Assignee!.Name, rows["late"].Overdue));
        Assert.Equal(("certificate", "Medical Certificate", "update", "Omar"), (rows["waiting"].About, rows["waiting"].Subject, rows["waiting"].ChangeType, rows["waiting"].RequestedByName));
        Assert.Equal(("examination", null, "correct"), (rows["waiting examination"].About, rows["waiting examination"].Subject, rows["waiting examination"].ChangeType));
        Assert.Equal((null, false, false), (rows["my draft"].Number, rows["left"].CrewActive, rows["left"].CanStart));
        var closed = (await ListAsync(new() { View = "closed" }, anaId, Officer)).View!.Items.First();
        Assert.Equal(("cancelled", "Carla", Now.AddDays(-5)), (closed.Status, closed.ClosedByName, closed.ClosedAt));
        Assert.DoesNotContain("SECRET", System.Text.Json.JsonSerializer.Serialize(rows.Values), StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task WithoutClinicalAccess_RecordUpdatesArentThere()
    {
        Assert.Equal(["late", "today", "left", "undated"], await NamesAsync(new() { View = "open" }, clerkId, StatusOnly));
        Assert.Equal(["cancelled"], await NamesAsync(new() { View = "closed" }, clerkId, StatusOnly));
        Assert.Equal(Permissions.CrewRecordsViewClinical, (await ListAsync(new() { Kind = "update" }, clerkId, StatusOnly)).MissingPermission);
        var options = await OptionsAsync(clerkId, StatusOnly);
        Assert.Equal((new RecordRequestCountsView(0, 4, 1), 0), (options.Counts, options.WaitingForMyApproval));
        Assert.Equal(["request"], options.Kinds);
    }

    [DatabaseFact]
    public async Task AnotherCompany_SeesNoneOfThem()
    {
        await using var scope = TestDatabase.Request(services, database.DemoClientId, database.DemoUserId);
        foreach (var view in new[] { "open", "closed" })
        {
            var page = (await Queries(scope, Officer).ListAsync(new RecordRequestInput { View = view, Q = code }, default)).View!;
            Assert.Equal((0, 0), (page.Total, page.Items.Count));
        }

        var id = names.Single(n => n.Value == "late").Key.Id;
        Assert.Equal(RecordUpdateOutcome.NotFound, (await Commands(scope, Officer).ReassignAsync(id, new RecordUpdateReassignInput(database.DemoUserId, null, 1), default)).Outcome);
    }

    [DatabaseFact]
    public async Task Reassigning_MovesItToTheNewAssignee_AndTellsThemOnce()
    {
        var row = (await ListAsync(new() { View = "open" }, clerkId, StatusOnly)).View!.Items.Single(r => Name(r) == "late");
        await using (var scope = Request(omarId))
        {
            // Made by hand above, so Ana has no notice yet: hand it to Omar and back.
            Assert.Equal(RecordUpdateOutcome.Done, (await Commands(scope, Officer).ReassignAsync(row.Id, new RecordUpdateReassignInput(omarId, row.DueOn, row.Version), default)).Outcome);
        }

        Assert.Empty(await InboxAsync(omarId));
        row = (await ListAsync(new() { View = "open" }, clerkId, StatusOnly)).View!.Items.Single(r => Name(r) == "late");
        Assert.Equal("Omar", row.Assignee!.Name);
        Assert.Equal(RecordUpdateCodes.StaleVersion, (await ReassignAsync(row.Id, anaId, row.Version + 1)).Code);
        Assert.Equal([RecordUpdateFields.Assignee], (await ReassignAsync(row.Id, clerkId, row.Version)).Errors!.Keys);
        Assert.Equal(RecordUpdateOutcome.Done, (await ReassignAsync(row.Id, anaId, row.Version)).Outcome);
        Assert.Equal(new InboxCrewRecord(row.CrewId, row.EmployeeNumber, RecordUpdateStatus.Open, row.Id, true), Assert.Single(await InboxAsync(anaId)).CrewRecord);

        // Given on again: Ana's notice no longer needs her.
        row = (await ListAsync(new() { View = "open" }, clerkId, StatusOnly)).View!.Items.Single(r => Name(r) == "late");
        Assert.Equal(RecordUpdateOutcome.Done, (await ReassignAsync(row.Id, omarId, row.Version)).Outcome);
        Assert.False(Assert.Single(await InboxAsync(anaId)).CrewRecord!.ForYou);
        Assert.True(Assert.Single(await InboxAsync(omarId)).CrewRecord!.ForYou);
        Assert.DoesNotContain("late", await NamesAsync(new() { View = "mine" }));
        Assert.Contains("late", await NamesAsync(new() { View = "mine" }, omarId));

        Assert.Equal(3L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "OutboxMessages" WHERE "ClientId" = {clientId} AND "Type" = 'CrewRecordUpdateRequested'"""));
        Assert.Equal(3L, await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "AuditLogs" WHERE "ClientId" = {clientId} AND "EntityType" = 'RecordUpdateRequests' AND "Changes"::text LIKE '%AssigneeUserId%' AND "Action" = 'Update'"""));
    }

    [DatabaseFact]
    public async Task TwoPeopleAtOnce_ChangeItOnce()
    {
        var row = (await ListAsync(new() { View = "open" }, clerkId, StatusOnly)).View!.Items.Single(r => Name(r) == "today");
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => ReassignAsync(row.Id, omarId, row.Version))));

        Assert.Equal(1, results.Count(r => r.Outcome == RecordUpdateOutcome.Done));
        Assert.Equal(3, results.Count(r => r.Code == RecordUpdateCodes.StaleVersion));
        Assert.Single(await InboxAsync(omarId));
    }

    // ---- Setup ----

    private AsyncServiceScope Request(int userId) => TestDatabase.Request(services, clientId, userId);

    private async Task<int> UserAsync(string name, string role)
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser(code, $"requests.{Guid.NewGuid():N}@demo.example", name, Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role), CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private async Task AskedAsync(string name, int crewId, int assignee, DateOnly? due, string reason = "other", Action<RecordUpdateRequest>? close = null)
    {
        await using var scope = Request(clerkId);
        var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
        var request = new RecordUpdateRequest
        {
            ClientId = clientId, CrewMemberId = crewId, ReasonCode = reason, DueDate = due, RequestedBy = clerkId, RequestedAt = Now.AddHours(-40 + names.Count),
            AssigneeUserId = assignee, IdempotencyKey = Guid.NewGuid(),
        };
        close?.Invoke(request);
        db.RecordUpdateRequests.Add(request);
        await db.SaveChangesAsync();
        names[("request", request.Id)] = name;
    }

    /// <summary>A draft without <paramref name="close"/>; otherwise submitted first.</summary>
    private async Task UpdateAsync(string name, int crewId, int author, DateOnly? neededBy, int? certificate = null, int? entry = null, Action<RecordUpdate>? close = null)
    {
        await using var scope = Request(author);
        var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
        var update = new RecordUpdate
        {
            ClientId = clientId, CrewMemberId = crewId, ReasonCode = "other", NeededBy = neededBy, CertificateId = certificate, EntryId = entry,
            Type = certificate is not null ? RecordChangeType.Update : entry is not null ? RecordChangeType.Correct : RecordChangeType.Add,
        };
        if (close is not null)
        {
            update.Submit(RecordChangeNumber.Format(2031, ++numbers), [new RecordFieldChange("number", "SECRET-1", "SECRET-2")], Guid.NewGuid(), Now.AddHours(-1));
            close(update);
        }

        db.RecordUpdates.Add(update);
        await db.SaveChangesAsync();
        names[("update", update.Id)] = name;
    }

    private string Name(RecordRequestRowView row) => names[(row.Kind, row.Id)];

    private static RecordUpdateService Commands(AsyncServiceScope scope, string[] permissions)
    {
        var provider = scope.ServiceProvider;
        return new RecordUpdateService(
            provider.GetRequiredService<IRecordUpdateStore>(), provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentUser>(),
            new Granted(permissions), new FixedClock());
    }

    private static RecordRequestQueryService Queries(AsyncServiceScope scope, string[] permissions)
    {
        var provider = scope.ServiceProvider;
        var (granted, clock) = (new Granted(permissions), new FixedClock());
        var wizard = ActivatorUtilities.CreateInstance<RecordDraftService>(provider, granted, clock);
        return ActivatorUtilities.CreateInstance<RecordRequestQueryService>(
            provider, ActivatorUtilities.CreateInstance<RecordChangeService>(provider, wizard, granted, clock), granted, clock);
    }

    private async Task<RecordRequestAnswer> ListAsync(RecordRequestInput input, int userId, string[] permissions)
    {
        await using var scope = Request(userId);
        return await Queries(scope, permissions).ListAsync(input, default);
    }

    private async Task<List<string>> NamesAsync(RecordRequestInput input, int? userId = null, string[]? permissions = null)
    {
        var page = (await ListAsync(input, userId ?? anaId, permissions ?? Officer)).View!;
        if (input.PageSize is null)
        {
            Assert.Equal(page.Total, page.Items.Count);
        }

        return [.. page.Items.Select(Name)];
    }

    private async Task<RecordRequestOptionsView> OptionsAsync(int userId, string[] permissions)
    {
        await using var scope = Request(userId);
        return await Queries(scope, permissions).OptionsAsync(default);
    }

    /// <summary>The clerk who asked, without the right to edit.</summary>
    private async Task<RecordUpdateResult> ReassignAsync(int id, int assignee, uint version)
    {
        await using var scope = Request(clerkId);
        return await Commands(scope, StatusOnly).ReassignAsync(id, new RecordUpdateReassignInput(assignee, Today.AddDays(5), version), default);
    }

    private async Task<IReadOnlyList<InboxItemView>> InboxAsync(int userId)
    {
        await using var scope = Request(userId);
        return (await ActivatorUtilities.CreateInstance<NotificationInboxService>(scope.ServiceProvider, new Granted(StatusOnly)).ReadAsync(null, default))!.Items;
    }

    private sealed class Granted(string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
