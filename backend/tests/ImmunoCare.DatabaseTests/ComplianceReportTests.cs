using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// The Compliance Report on a real PostgreSQL as the API's runtime account (crew-medical-records.md, H1 to H3): it agrees
/// with the records hub, and its reviews and shares reach the right people of one company.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ComplianceReportTests(TestDatabase database) : IAsyncLifetime
{
    private static readonly DateOnly Today = new(2031, 6, 16);
    private static readonly DateTimeOffset Now = new DateTimeOffset(2031, 6, 16, 9, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime();

    private readonly string code = $"CR{RandomNumberGenerator.GetHexString(8)}";
    private readonly Dictionary<string, int> crew = [];
    private ServiceProvider services = null!;
    private int clientId;
    private int plannerId;
    private int reviewerId;
    private int thirdId;
    private int officerId;
    private int outsiderId;
    private int aurora;
    private int clinicId;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        await SqlAsync($"""INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES ('{code}', 'Compliance Test', 'Asia/Manila', TRUE, now())""");
        clientId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "Clients" WHERE "Code" = '{code}'""");
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISystemRoleSync>().SyncAllClientsAsync(CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<IStandardLookupSync>().SyncClientAsync(clientId, CancellationToken.None);
        }

        await MaintainAsync();
        (plannerId, reviewerId, thirdId) = (await UserAsync(SystemRoles.Administrator), await UserAsync(SystemRoles.Administrator), await UserAsync(SystemRoles.Administrator));
        officerId = await UserAsync(SystemRoles.MedicalOfficer);
        // Only the Administrator and the Medical Officer may open the report.
        outsiderId = await UserAsync(SystemRoles.HrManager);
        await using (var scope = Request(plannerId))
        {
            var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            var vessel = new Vessel { ClientId = clientId, Name = "MV Aurora" };
            db.Vessels.Add(vessel);
            foreach (var name in new[] { "Alpha", "Bravo", "Charlie", "Delta", "Left" })
            {
                var member = ClientSeparationTests.NewCrewMember($"{code}-{name[0]}", clientId);
                (member.FamilyName, member.GivenName, member.IsActive) = (name, "Test", name != "Left");
                db.CrewMembers.Add(member);
                await db.SaveChangesAsync();
                crew[name] = member.Id;
            }

            aurora = vessel.Id;
            db.CrewDeployments.Add(new CrewDeployment
            {
                ClientId = clientId, CrewMemberId = crew["Alpha"], VesselId = aurora, Position = "Cook", JoiningDate = Today.AddDays(-9), Status = DeploymentStatus.Onboard,
            });
            var clinic = new Clinic { ClientId = clientId, Name = "Compliance Clinic", City = "Cebu", TimeZoneId = "Asia/Manila" };
            db.Clinics.Add(clinic);
            await db.SaveChangesAsync();
            clinicId = clinic.Id;
        }

        await RecordAsync("Alpha", 200, clinicId);
        await RecordAsync("Bravo", 30);
        await RecordAsync("Charlie", -1);
        await RecordAsync("Left", 10);
        await MaintainAsync();
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    [DatabaseFact]
    public async Task TheReport_AgreesWithTheHub()
    {
        await using var scope = Request(plannerId);
        var report = (await Reports(scope).ReportAsync(new ComplianceScope(), default)).Value!;
        var hub = await scope.ServiceProvider.GetRequiredService<ICrewRecordStore>().CountsAsync(Today, default);

        Assert.Equal((4, 1, 1, 0, 2), (report.TotalCrew, Count("compliant"), Count("expiring-soon"), Count("action-required"), Count("non-compliant")));
        Assert.Equal(
            (hub.Crew, hub.Compliant, hub.ActionRequired, hub.NonCompliant, hub.ValidClearances, hub.ExpiringSoon, hub.PendingUpdates, hub.TargetPercent),
            (report.TotalCrew, report.Compliant.Count, Count("expiring-soon") + Count("action-required"), Count("non-compliant"), report.ValidClearances.Count,
                report.ExpiringSoon.Count, report.PendingUpdates.Count, report.TargetPercent));
        int Count(string category) => report.Categories.Single(c => c.Category == category).Count;
    }

    [DatabaseFact]
    public async Task Filters_AtRisk_AndOneCrewMember()
    {
        await using var scope = Request(plannerId);
        var reports = Reports(scope);

        Assert.Equal(1, (await reports.ReportAsync(new ComplianceScope(Clinic: clinicId), default)).Value!.TotalCrew);
        Assert.Equal(1, (await reports.ReportAsync(new ComplianceScope(Vessel: $"{aurora}"), default)).Value!.TotalCrew);
        Assert.Equal(3, (await reports.ReportAsync(new ComplianceScope(Vessel: "none"), default)).Value!.TotalCrew);
        Assert.Equal([clinicId], (await reports.FilterOptionsAsync(default)).Clinics.Select(c => c.Id));

        // Two certificates each: Charlie's expired, Bravo's on the thirtieth day; who left isn't there.
        var first = (await reports.AtRiskAsync(new ComplianceScope(), 1, 3, default)).Value!;
        var second = (await reports.AtRiskAsync(new ComplianceScope(), 2, 3, default)).Value!;
        Assert.Equal(4, first.Total);
        Assert.Equal([-1, -1, 30, 30], first.Items.Concat(second.Items).Select(i => i.DaysLeft));

        var bravo = (await reports.CrewAsync(crew["Bravo"], default))!;
        Assert.Equal(("expiring-soon", 2, 2, Today.AddDays(30)), (bravo.Category, bravo.Valid, bravo.Required, bravo.NextExpiry!.Value));
        Assert.Null(await reports.CrewAsync(crew["Left"], default));
        await using var other = TestDatabase.Request(services, database.DemoClientId, database.DemoUserId);
        Assert.Null(await Reports(other).CrewAsync(crew["Alpha"], default));
    }

    [DatabaseFact]
    public async Task TheFiles_HoldReadinessOnly()
    {
        await using var scope = Request(plannerId);
        var csv = (await Reports(scope).CsvAsync(new ComplianceScope(Category: "non-compliant"), default)).File!;
        var text = Encoding.UTF8.GetString(csv.Content);

        Assert.Equal(("compliance-report-2031-06-16.csv", "compliance report, CSV, filters category: 2 crew"), (csv.FileName, csv.Detail));
        Assert.Equal(new[] { crew["Charlie"], crew["Delta"] }.Order(), csv.CrewIds);
        Assert.Contains("Charlie, Test", text, StringComparison.Ordinal);
        foreach (var word in new[] { "Alpha", "Test Physician", "TEST-1", "Harbor" })
        {
            Assert.DoesNotContain(word, text, StringComparison.Ordinal);
        }

        var pdf = (await Reports(scope).PdfAsync(new ComplianceScope(), default)).File!;
        Assert.StartsWith("%PDF", Encoding.ASCII.GetString(pdf.Content, 0, 4), StringComparison.Ordinal);
        Assert.Equal("compliance report, PDF: 2 crew named", pdf.Detail);
    }

    [DatabaseFact]
    public async Task AReview_ReachesItsReviewers_Once_AndIsClosedByThem()
    {
        var key = Guid.NewGuid().ToString("D");
        var input = new ReviewTaskInput("compliance", Today.AddDays(7), [plannerId, reviewerId], new ComplianceScope(Vessel: $"{aurora}"), "  Before the audit ");
        var made = await ScheduleAsync(input, key);

        Assert.Equal(RecordUpdateOutcome.Done, made.Outcome);
        Assert.Equal((RecordUpdateOutcome.Replayed, made.Id), ((await ScheduleAsync(input, key)) is var again ? (again.Outcome, again.Id) : default));
        Assert.Equal(RecordUpdateCodes.KeyReused, (await ScheduleAsync(input with { DueOn = Today.AddDays(8) }, key)).Code);

        // Whoever schedules it is a reviewer too, and needs no notice.
        Assert.Empty(await InboxAsync(plannerId));
        var notice = Assert.Single(await InboxAsync(reviewerId));
        Assert.Equal((NotificationKind.ComplianceReviewScheduled, made.Id, Today.AddDays(7), ReviewTaskStatus.Open), (notice.Kind, notice.ReviewTask!.Id, notice.ReviewTask.DueOn, notice.ReviewTask.Status));
        Assert.NotNull(notice.ByName);
        Assert.Empty(await InboxAsync(reviewerId, Permissions.CrewRecordsView));

        var listed = (await ListAsync(thirdId)).Next!;
        Assert.Equal((made.Id, false, false, "Before the audit", $"{aurora}", 2), (listed.Id, listed.CanClose, listed.Overdue, listed.Notes, listed.Scope.Vessel, listed.Reviewers.Count));
        Assert.Equal(RecordUpdateOutcome.Refused, (await CloseAsync(thirdId, listed.Id, listed.Version)).Outcome);
        Assert.Equal(RecordUpdateCodes.StaleVersion, (await CloseAsync(reviewerId, listed.Id, listed.Version + 1)).Code);
        Assert.Equal(RecordUpdateOutcome.Invalid, (await CloseAsync(reviewerId, listed.Id, null)).Outcome);
        await using (var other = TestDatabase.Request(services, database.DemoClientId, database.DemoUserId))
        {
            Assert.Equal(RecordUpdateOutcome.NotFound, (await Reviews(other).CloseAsync(listed.Id, listed.Version, true, default)).Outcome);
            Assert.DoesNotContain((await Reviews(other).ListAsync("compliance", default))!.Items, i => i.Id == listed.Id);
        }

        Assert.Equal(RecordUpdateOutcome.Done, (await CloseAsync(reviewerId, listed.Id, listed.Version)).Outcome);
        Assert.Equal(RecordUpdateCodes.Closed, (await CloseAsync(plannerId, listed.Id, listed.Version)).Code);
        var after = await ListAsync(plannerId);
        Assert.Null(after.Next);
        Assert.Equal(ReviewTaskStatus.Done, Assert.Single(after.Items).Status);

        // The notes might hold what they shouldn't, so the change history doesn't repeat them.
        Assert.Equal(0L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "AuditLogs" WHERE "ClientId" = {clientId} AND "Changes"::text LIKE '%Before the audit%'"""));
        Assert.True(await database.ScalarAsync<long>($"""SELECT count(*) FROM "AuditLogs" WHERE "ClientId" = {clientId} AND "EntityType" = 'ReviewTasks'""") >= 2);
    }

    [DatabaseFact]
    public async Task AReview_NeedsADate_AndReviewersWhoCanOpenTheReport()
    {
        async Task<IEnumerable<string>> Wrong(ReviewTaskInput input, string? key = null) => (await ScheduleAsync(input, key ?? Guid.NewGuid().ToString("D"))).Errors!.Keys.Order();
        var right = new ReviewTaskInput("compliance", Today, [reviewerId], null, null);

        Assert.Equal(["dueOn"], await Wrong(right with { DueOn = Today.AddDays(-1) }));
        Assert.Equal(["type"], await Wrong(right with { Type = "medical-history" }));
        Assert.Equal(["reviewerIds"], await Wrong(right with { ReviewerIds = [outsiderId] }));
        Assert.Equal(["reviewerIds"], await Wrong(right with { ReviewerIds = [database.DemoUserId] }));
        Assert.Equal(["reviewerIds"], await Wrong(right with { ReviewerIds = [.. Enumerable.Range(1, 11)] }));
        Assert.Equal(["notes", "vessel"], await Wrong(right with { Notes = new string('x', 501), Scope = new ComplianceScope(Vessel: "x") }));
        Assert.Equal(["idempotencyKey"], await Wrong(right, "not-a-key"));
        Assert.Empty((await ListAsync(plannerId)).Items);
        await using var scope = Request(plannerId);
        Assert.Equal(new[] { plannerId, reviewerId, thirdId, officerId }.Order(), (await Reviews(scope).ReviewersAsync(default)).Users.Select(u => u.Id).Order());
        Assert.DoesNotContain((await Reviews(scope).RecipientsAsync(default)).Users, u => u.Id == plannerId);
    }

    [DatabaseFact]
    public async Task AShare_IsForItsReaders()
    {
        await using var scope = Request(plannerId);
        var shared = await Reviews(scope).ShareAsync(new ComplianceShareInput([reviewerId], new ComplianceScope(Category: "non-compliant")), default);

        Assert.Equal(RecordUpdateOutcome.Done, shared.Outcome);
        Assert.Equal((NotificationKind.ComplianceReportShared, shared.Id), (await InboxAsync(reviewerId)) is [var notice] ? (notice.Kind, notice.ComplianceShareId) : default);
        async Task<string?> ReadAsync(int userId, int? client = null)
        {
            await using var reader = TestDatabase.Request(services, client ?? clientId, userId);
            return (await Reviews(reader).SharedAsync(shared.Id!.Value, default))?.Scope.Category;
        }

        Assert.Equal(("non-compliant", "non-compliant", null, null), (await ReadAsync(reviewerId), await ReadAsync(plannerId), await ReadAsync(thirdId), await ReadAsync(database.DemoUserId, database.DemoClientId)));
        foreach (var users in new int[][] { [], [plannerId], [outsiderId], [database.DemoUserId] })
        {
            Assert.Equal(["userIds"], (await Reviews(scope).ShareAsync(new ComplianceShareInput(users, null), default)).Errors!.Keys);
        }
    }

    // ---- Setup ----

    private AsyncServiceScope Request(int userId) => TestDatabase.Request(services, clientId, userId);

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
            new NewUser(code, $"compliance.{Guid.NewGuid():N}@demo.example", $"Compliance {role}", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private async Task RecordAsync(string name, int expiresIn, int? clinic = null)
    {
        await using var scope = Request(officerId);
        var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
        var types = await db.CrewCertificateTypes.ToListAsync();
        var examDate = Today.AddDays(expiresIn).AddYears(-1);
        var entry = new MedicalRecordEntry
        {
            ClientId = clientId, CrewMemberId = crew[name], Kind = RecordEntryKind.MedicalRecord, Source = RecordEntrySource.Manual, Purpose = RecordPurpose.Peme,
            ExamDate = examDate, ClinicId = clinic, ExternalProvider = clinic is null ? "Harbor Test Clinic" : null, PhysicianName = "Dr. Test Physician",
            Outcome = FitnessOutcome.FitToWork, Coverage = [RecordCoverage.MedicalHistoryExam, RecordCoverage.Certificates],
        };
        var certificates = new[] { StandardCrewRecords.MedicalCertificateCode, StandardCrewRecords.FitToWorkClearanceCode }.Select(type => new CrewCertificate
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

    private static ComplianceReportService Reports(AsyncServiceScope scope)
    {
        var provider = scope.ServiceProvider;
        return new ComplianceReportService(
            provider.GetRequiredService<ICrewRecordStore>(), provider.GetRequiredService<IComplianceStore>(), provider.GetRequiredService<ITrackingCountCache>(),
            provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentClient>(), provider.GetRequiredService<ICurrentUser>(),
            provider.GetRequiredService<ICompliancePdfWriter>(), new FixedClock());
    }

    private static ReviewTaskService Reviews(AsyncServiceScope scope)
    {
        var provider = scope.ServiceProvider;
        return new ReviewTaskService(
            provider.GetRequiredService<IComplianceStore>(), provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentClient>(),
            provider.GetRequiredService<ICurrentUser>(), new FixedClock());
    }

    private async Task<RecordUpdateResult> ScheduleAsync(ReviewTaskInput input, string key)
    {
        await using var scope = Request(plannerId);
        return await Reviews(scope).ScheduleAsync(input, key, default);
    }

    private async Task<RecordUpdateResult> CloseAsync(int userId, int id, uint? version)
    {
        await using var scope = Request(userId);
        return await Reviews(scope).CloseAsync(id, version, done: true, default);
    }

    private async Task<ReviewTaskListView> ListAsync(int userId)
    {
        await using var scope = Request(userId);
        return (await Reviews(scope).ListAsync("compliance", default))!;
    }

    private async Task<IReadOnlyList<InboxItemView>> InboxAsync(int userId, params string[] permissions)
    {
        await using var scope = Request(userId);
        var provider = scope.ServiceProvider;
        return (await ActivatorUtilities.CreateInstance<NotificationInboxService>(
            provider, new Granted(permissions.Length > 0 ? permissions : [Permissions.CrewRecordsView, Permissions.CrewRecordsViewCompliance]))
            .ReadAsync(null, default))!.Items;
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
