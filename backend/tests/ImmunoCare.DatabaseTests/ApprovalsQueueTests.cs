using System.Globalization;
using System.Security.Cryptography;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// The Approvals queue's tabs, filters, counts and tiles on PostgreSQL, as the API's runtime account
/// (medical-request-actions.md, Part 3, Module A2). The world is one new requesting unit whose requests are found by a
/// marker in the crew member's name, beside everything the other tests left in the company. Deciding is in
/// <c>ApprovalsQueueDecisionTests.cs</c>.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class ApprovalsQueueTests(TestDatabase database) : IAsyncLifetime
{
    private static int next = 800_000;

    private readonly string marker = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
    private ServiceProvider services = null!;
    private int purposeId;
    private int otherPurposeId;
    private int clinicId;
    private int unitId;
    private int otherUnitId;
    private int crewId;

    // An approver; a member of the unit's team; the creator of one request; someone with no relation to any.
    private int approver;
    private int member;
    private int creator;
    private int stranger;

    private int standard;
    private int critical;
    private int urgent;
    private int own;
    private int approved;
    private int cancelledLater;
    private int undated;
    private int rejected;
    private int elsewhere;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString, s =>
        {
            s.AddScoped<Granted>();
            s.AddScoped<ICurrentPermissions>(sp => sp.GetRequiredService<Granted>());
        });
        var demo = database.DemoClientId;
        purposeId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        otherPurposeId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {demo} AND "Code" = 'PERIODIC'""");
        clinicId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "Clinics" WHERE "ClientId" = {demo} AND "Name" = 'HealthFirst Medical Center'""");
        unitId = await UnitAsync("A");
        otherUnitId = await UnitAsync("B");
        crewId = await database.ScalarAsync<int>($"""
            INSERT INTO "CrewMembers" ("ClientId", "EmployeeNumber", "FamilyName", "GivenName", "Position", "Readiness", "AvailableForDeployment", "IsActive", "JoinedOn", "CreatedAt")
            VALUES ({demo}, 'Q{marker}', 'Queue{marker}', 'Ana', 'Able Seaman', 'Ready', FALSE, FALSE, DATE '2020-01-01', now()) RETURNING "Id"
            """);
        approver = await UserAsync("Approver");
        member = await UserAsync("Member");
        creator = await UserAsync("Creator");
        stranger = await UserAsync("Stranger");
        await SqlAsync($"""INSERT INTO "RequestingUnitMembers" ("ClientId", "RequestingUnitId", "UserId", "CreatedAt") VALUES ({demo}, {unitId}, {member}, now())""");

        standard = await RequestAsync("PendingApproval", daysAgo: 30, createdBy: creator);
        critical = await RequestAsync("PendingApproval", "Critical", daysAgo: 1);
        urgent = await RequestAsync("PendingApproval", "Urgent", daysAgo: 20, purpose: otherPurposeId, clinic: clinicId);
        own = await RequestAsync("PendingApproval", "Critical", daysAgo: 2, createdBy: approver);
        approved = await RequestAsync("Approved", daysAgo: 12, decided: "Approved", decidedDaysAgo: 10);
        cancelledLater = await RequestAsync("Cancelled", "Urgent", daysAgo: 9, decided: "Approved", decidedDaysAgo: 3);
        undated = await RequestAsync("Scheduled", daysAgo: 40);
        rejected = await RequestAsync("Rejected", daysAgo: 8, decided: "Rejected", decidedDaysAgo: 5);
        elsewhere = await RequestAsync("PendingApproval", daysAgo: 13, unit: otherUnitId);
        await EscalateAsync(standard, open: true, daysAgo: 4);
        await EscalateAsync(approved, open: false, daysAgo: 4);
        await RequestAsync("Draft", daysAgo: 1, createdBy: approver);
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    private sealed class Granted : ICurrentPermissions
    {
        public IReadOnlySet<string> Held { get; set; } = new HashSet<string>();

        public bool Has(string permission) => Held.Contains(permission);
    }

    private const string Approve = Permissions.MedicalRequestsApprove;
    private const string Team = Permissions.MedicalRequestsViewTeam;

    private AsyncServiceScope As(int userId, params string[] permissions) => For(database.DemoClientId, userId, permissions);

    private AsyncServiceScope For(int clientId, int userId, params string[] permissions)
    {
        var scope = TestDatabase.Request(services, clientId, userId);
        scope.ServiceProvider.GetRequiredService<Granted>().Held = permissions.Append(Permissions.MedicalRequestsView).ToHashSet();
        return scope;
    }

    private async Task SqlAsync(string sql) => Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, sql));

    // Inactive, so the lookups other tests compare stay as they were.
    private Task<int> UnitAsync(string suffix) => database.ScalarAsync<int>($"""
        INSERT INTO "RequestingUnits" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "CreatedAt")
        VALUES ({database.DemoClientId}, 'APQ-{marker}-{suffix}', 'Approvals {marker} {suffix}', 900, FALSE, now()) RETURNING "Id"
        """);

    private async Task<int> UserAsync(string name)
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser("DEMO", $"queue.{Guid.NewGuid():N}@demo.example", $"Queue {name} {marker}", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), SystemRoles.Viewer),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private async Task<int> RequestAsync(
        string stage, string priority = "Standard", int daysAgo = 1, int? createdBy = null, int? unit = null, int? purpose = null, int? clinic = null,
        string? decided = null, int decidedDaysAgo = 0)
    {
        var number = Interlocked.Increment(ref next).ToString("D6", CultureInfo.InvariantCulture);
        var draft = stage == "Draft";
        var id = await database.ScalarAsync<int>($"""
            INSERT INTO "MedicalRequests" ("ClientId", "RequestNumber", "SubmissionNumber", "CrewMemberId", "RequestType", "PurposeId", "Type", "Stage", "Priority",
                "RequestingUnitId", "TargetCompletionDate", "CoverageOverriddenFromPolicy", "ScheduleWarningsAcknowledged", "SubmissionAttested", "RequestedAt",
                "CreatedAt", "CreatedBy", "RescheduleCount", "ClinicId")
            VALUES ({database.DemoClientId}, 'MR-2032-{number}', {(draft ? "NULL" : $"'IMC-REQ-2032-{number}'")}, {crewId}, 'MedicalService', {purpose ?? purposeId}, 'Peme', '{stage}', '{priority}',
                {unit ?? unitId}, DATE '2032-12-31', FALSE, FALSE, FALSE, {(draft ? "NULL" : $"now() - interval '{daysAgo} days'")},
                now(), {createdBy?.ToString(CultureInfo.InvariantCulture) ?? "NULL"}, 0, {clinic?.ToString(CultureInfo.InvariantCulture) ?? "NULL"})
            RETURNING "Id"
            """);
        if (decided is not null)
        {
            await SqlAsync($"""
                INSERT INTO "MedicalRequestStatusHistory" ("ClientId", "MedicalRequestId", "FromStatus", "ToStatus", "ChangedAt", "ChangedBy", "CreatedAt")
                VALUES ({database.DemoClientId}, {id}, 'PendingApproval', '{decided}', now() - interval '{decidedDaysAgo} days', {approver}, now())
                """);
        }

        return id;
    }

    private Task EscalateAsync(int requestId, bool open, int daysAgo) => SqlAsync($"""
        INSERT INTO "ChangeRequests" ("ClientId", "MedicalRequestId", "Kind", "Status", "PayloadVersion", "Payload", "EscalationLevel", "SubmittedAt", "SubmittedBy", "FinishedAt", "FinishedBy", "CreatedAt")
        VALUES ({database.DemoClientId}, {requestId}, 'Escalation', '{(open ? "Open" : "Resolved")}', 1, '{"{}"}', 1, now() - interval '{daysAgo} days', {database.DemoUserId},
            {(open ? "NULL, NULL" : $"now(), {database.DemoUserId}")}, now())
        """);

    /// <summary>The queue narrowed to this test's crew member.</summary>
    private async Task<ApprovalsListView> ListAsync(int userId, ApprovalsListInput input, params string[] permissions)
    {
        await using var scope = As(userId, permissions);
        var answer = await scope.ServiceProvider.GetRequiredService<IApprovalWorklistQueries>()
            .ListAsync(input with { Q = input.Q ?? $"Queue{marker}", PageSize = input.PageSize ?? 50 }, CancellationToken.None);
        return answer.View ?? throw new InvalidOperationException(string.Join("; ", answer.Errors!.SelectMany(e => e.Value)));
    }

    private async Task<int[]> IdsAsync(int userId, ApprovalsListInput input, params string[] permissions) =>
        [.. (await ListAsync(userId, input, permissions)).Items.Select(i => i.RequestId)];

    // ---- The tabs ----

    /// <summary>By hand from decision 1: nothing outside the scope is in any tab or count.</summary>
    [DatabaseFact]
    public async Task EveryTab_HoldsExactlyWhatTheViewerMaySee_AndItsCountAgrees()
    {
        (string Who, int User, string[] Permissions, int[] Pending, int[] Approved, int[] Rejected, int[] Escalated, int[] All)[] expected =
        [
            // Someone who approves opens every submitted request; their own isn't theirs to decide.
            ("approver", approver, [Approve], [critical, urgent, standard, elsewhere], [cancelledLater, approved, undated], [rejected], [standard],
                [critical, own, rejected, cancelledLater, approved, elsewhere, urgent, standard, undated]),
            ("member", member, [Team], [], [cancelledLater, approved, undated], [rejected], [standard],
                [critical, own, rejected, cancelledLater, approved, urgent, standard, undated]),
            ("member without view-team", member, [], [], [], [], [], []),
            ("creator", creator, [], [], [], [], [standard], [standard]),
            ("stranger", stranger, [Team], [], [], [], [], []),
        ];
        foreach (var e in expected)
        {
            foreach (var (tab, ids) in new[] { ("pending", e.Pending), ("approved", e.Approved), ("rejected", e.Rejected), ("escalated", e.Escalated), ("all", e.All) })
            {
                var view = await ListAsync(e.User, new ApprovalsListInput { Tab = tab }, e.Permissions);
                Assert.True(ids.SequenceEqual(view.Items.Select(i => i.RequestId)), $"{e.Who}, {tab}: {string.Join(",", view.Items.Select(i => i.RequestId))}, expected {string.Join(",", ids)}");
                Assert.Equal(ids.Length, view.Total);
                Assert.Equal(new ApprovalsCounts(e.Pending.Length, e.Approved.Length, e.Rejected.Length, e.Escalated.Length, e.All.Length), view.Counts);
            }
        }
    }

    [DatabaseFact]
    public async Task ARow_SaysWhatHappenedAndWhatMayBeDone()
    {
        var all = (await ListAsync(approver, new ApprovalsListInput { Tab = "all" }, Approve, Permissions.MedicalRequestsEscalate)).Items.ToDictionary(i => i.RequestId);

        Assert.Equal((ApprovalItemStatus.Pending, true, $"Queue Creator {marker}"), (all[standard].Status, all[standard].Escalated, all[standard].SubmittedByName));
        Assert.Equal(["approve", "reject"], all[standard].AllowedActions); // already escalated
        Assert.Equal(["escalate"], all[own].AllowedActions);
        Assert.True(all[standard].Time!.Overdue);
        Assert.Equal((ApprovalItemStatus.Approved, $"Queue Approver {marker}"), (all[cancelledLater].Status, all[cancelledLater].DecidedByName));
        Assert.Equal((ApprovalItemStatus.Approved, null), (all[undated].Status, all[undated].DecidedAt));
        Assert.Equal(($"Queue{marker}, Ana", $"Q{marker}", $"Approvals {marker} A", "HealthFirst Medical Center"),
            (all[urgent].Crew.Name, all[urgent].Crew.Code, all[urgent].Department.Name, all[urgent].Clinic!.Name));

        // A reader through the team can do nothing, whatever else they hold.
        var read = await ListAsync(member, new ApprovalsListInput { Tab = "all" }, Team, Permissions.MedicalRequestsEscalate);
        Assert.All(read.Items, i => Assert.Empty(i.AllowedActions));
    }

    [DatabaseFact]
    public async Task AnotherCompany_SeesNothing()
    {
        await using var scope = For(database.NewClientId, approver, Approve, Permissions.MedicalRequestsViewAll);
        var queue = scope.ServiceProvider.GetRequiredService<IApprovalWorklistQueries>();
        foreach (var tab in Enum.GetNames<ApprovalsTab>())
        {
            var view = (await queue.ListAsync(new ApprovalsListInput { Tab = tab }, CancellationToken.None)).View!;
            Assert.Empty(view.Items);
            Assert.Equal(new ApprovalsCounts(0, 0, 0, 0, 0), view.Counts);
        }

        var summaries = scope.ServiceProvider.GetRequiredService<IApprovalSummaries>();
        Assert.Equal(ApprovalSummaryOutcome.NotFound, (await summaries.GetAsync(standard, CancellationToken.None)).Outcome);
        Assert.Null(await summaries.InfoAsync(standard, CancellationToken.None));
        var bulk = await scope.ServiceProvider.GetRequiredService<IBulkDecisions>().DecideAsync(
            new BulkDecisionInput("reject", [new BulkDecisionItem(standard, 1)], "No."), Guid.NewGuid().ToString(), CancellationToken.None);
        Assert.Equal(BulkCodes.NotFound, Assert.Single(bulk.View!.Results).Code);
        Assert.Empty((await queue.FilterOptionsAsync(CancellationToken.None))!.Departments);
    }

    // ---- Filters, order and pages ----

    [DatabaseFact]
    public async Task EveryFilter_NarrowsTheTabsAndTheirCounts()
    {
        Task<int[]> Pending(ApprovalsListInput input) => IdsAsync(approver, input, Approve);
        Assert.Equal([elsewhere], await Pending(new ApprovalsListInput { Department = otherUnitId }));
        Assert.Equal([urgent], await Pending(new ApprovalsListInput { ServiceType = otherPurposeId }));
        Assert.Equal([urgent], await Pending(new ApprovalsListInput { ClinicId = clinicId }));
        Assert.Equal([critical], await Pending(new ApprovalsListInput { Priority = "critical" }));
        Assert.Equal([critical, urgent], await Pending(new ApprovalsListInput { Priority = "urgent-or-critical" }));
        var number = await database.ScalarAsync<string>($"""SELECT "SubmissionNumber" FROM "MedicalRequests" WHERE "Id" = {standard}""");
        Assert.Equal([standard], await Pending(new ApprovalsListInput { Q = number }));

        var view = await ListAsync(approver, new ApprovalsListInput { Tab = "approved", Priority = "urgent" }, Approve);
        Assert.Equal([cancelledLater], view.Items.Select(i => i.RequestId));
        Assert.Equal(new ApprovalsCounts(1, 1, 0, 0, 2), view.Counts);
    }

    [DatabaseFact]
    public async Task TheDates_AreTheDecisionsInApprovedAndRejected_AndTheSubmissionsElsewhere()
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);
        ApprovalsListInput Days(string tab, int from, int to) => new() { Tab = tab, From = today.AddDays(-from), To = today.AddDays(-to) };

        // Decided 10 and 3 days ago; submitted 12 and 9 days ago. A request without a recorded decision has no date.
        Assert.Equal([approved], await IdsAsync(approver, Days("approved", 10, 10), Approve));
        Assert.Equal([cancelledLater, approved], await IdsAsync(approver, Days("approved", 50, 0), Approve));
        Assert.Equal([rejected], await IdsAsync(approver, Days("rejected", 5, 5), Approve));
        Assert.Equal([cancelledLater], await IdsAsync(approver, Days("all", 9, 9), Approve));
        Assert.Equal([standard], await IdsAsync(approver, Days("pending", 30, 25), Approve));
        Assert.Equal([standard], await IdsAsync(approver, Days("escalated", 30, 25), Approve));
    }

    [DatabaseFact]
    public async Task EverySort_AndItsPages_MissAndRepeatNothing()
    {
        Assert.Equal([critical, elsewhere, urgent, standard], await IdsAsync(approver, new ApprovalsListInput { Sort = "submitted" }, Approve));
        Assert.Equal([standard, urgent, elsewhere, critical], await IdsAsync(approver, new ApprovalsListInput { Sort = "due" }, Approve));
        Assert.Equal([own, critical, urgent, cancelledLater, undated, standard, elsewhere, approved, rejected],
            await IdsAsync(approver, new ApprovalsListInput { Tab = "all", Sort = "priority" }, Approve));

        foreach (var tab in new[] { "pending", "approved", "all" })
        {
            var whole = await IdsAsync(approver, new ApprovalsListInput { Tab = tab }, Approve);
            var paged = new List<int>();
            for (var page = 1; paged.Count < whole.Length; page++)
            {
                paged.AddRange(await IdsAsync(approver, new ApprovalsListInput { Tab = tab, Page = page, PageSize = 2 }, Approve));
            }

            Assert.Equal(whole, paged);
        }
    }

    [DatabaseFact]
    public async Task TheFiltersChoices_ComeFromTheScope()
    {
        await using var scope = As(member, Team);
        var options = await scope.ServiceProvider.GetRequiredService<IApprovalWorklistQueries>().FilterOptionsAsync(CancellationToken.None);

        Assert.Equal([unitId], options!.Departments.Select(d => d.Id));
        Assert.Equal(new[] { purposeId, otherPurposeId }.Order(), options.ServiceTypes.Select(s => s.Id).Order());
        Assert.Equal([clinicId], options.Clinics.Select(c => c.Id));
    }

    // ---- The tiles ----

    [DatabaseFact]
    public async Task TheTiles_CountTheScope_AndAreKeptForAMinute()
    {
        async Task<ApprovalsDashboardView> Tiles(int user, params string[] permissions)
        {
            await using var scope = As(user, permissions);
            return (await scope.ServiceProvider.GetRequiredService<IApprovalsDashboard>().GetAsync(fresh: false, CancellationToken.None))!;
        }

        var justNow = await RequestAsync("Approved", daysAgo: 1, decided: "Approved");
        var view = await Tiles(member, Team);

        // The member's team: escalated since four days, one approval today and one in the last seven days before it.
        Assert.Equal(new PendingCountView(0, 0, 0, 0), view.Pending);
        Assert.Equal((1, 1, 2), (view.ApprovedToday.Count, view.Escalated.Count, view.Escalated.Previous));
        Assert.Equal(2, view.ApprovalTime.Sample);
        // The clock also runs for a request without a recorded approval, from its submission.
        Assert.Equal((RequestScope.Team, 3), (view.TeamSla!.Scope, view.TeamSla.Running));
        Assert.True(view.TeamSla.OnTrack is 1 or 2); // the ten-day-old one depends on the holidays between

        await SqlAsync($"""UPDATE "MedicalRequests" SET "Stage" = 'Cancelled' WHERE "Id" = {justNow}""");
        Assert.Equal(view.CalculatedAt, (await Tiles(member, Team)).CalculatedAt);
        Assert.Null((await Tiles(stranger)).TeamSla);
        Assert.Null((await Tiles(stranger)).ApprovalTime.Minutes);
    }

    [DatabaseFact]
    public async Task ThePendingTile_IsThePendingTab_AndTheDayStartCountsWhatWaitedThen()
    {
        await using var scope = As(approver, Approve);
        var view = (await scope.ServiceProvider.GetRequiredService<IApprovalsDashboard>().GetAsync(fresh: false, CancellationToken.None))!;
        var tab = (await scope.ServiceProvider.GetRequiredService<IApprovalWorklistQueries>().ListAsync(new ApprovalsListInput(), CancellationToken.None)).View!;
        Assert.Equal(tab.Counts.Pending, view.Pending.Count);

        // Decided today, so it waited this morning; submitted today, so it didn't.
        await RequestAsync("Approved", daysAgo: 2, decided: "Approved");
        await RequestAsync("PendingApproval", daysAgo: 0);
        await using var later = As(approver, Approve, Team);
        var after = (await later.ServiceProvider.GetRequiredService<IApprovalsDashboard>().GetAsync(fresh: false, CancellationToken.None))!;
        Assert.Equal((view.Pending.Count + 1, view.Pending.Previous + 1), (after.Pending.Count, after.Pending.Previous));

        // The first visit's minute isn't over; asking for fresh tiles counts again, and that answer is kept.
        var tiles = scope.ServiceProvider.GetRequiredService<IApprovalsDashboard>();
        Assert.Equal(view.CalculatedAt, (await tiles.GetAsync(fresh: false, CancellationToken.None))!.CalculatedAt);
        var fresh = (await tiles.GetAsync(fresh: true, CancellationToken.None))!;
        Assert.Equal(view.Pending.Count + 1, fresh.Pending.Count);
        Assert.Equal(fresh.CalculatedAt, (await tiles.GetAsync(fresh: false, CancellationToken.None))!.CalculatedAt);
    }
}
