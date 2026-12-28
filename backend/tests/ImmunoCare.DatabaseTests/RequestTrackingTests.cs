using System.Globalization;
using System.Security.Cryptography;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Team Requests, Module A2 (medical-request-tracking.md), on PostgreSQL as the API's runtime account: the scopes in every
/// list, count, search and preset; who can open and act; the commands. The world is one new requesting unit with a request
/// in each relation to its people, beside everything the other tests and the demo data left in the company.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class RequestTrackingTests(TestDatabase database) : IAsyncLifetime
{
    private static int next = 700_000;

    private ServiceProvider services = null!;
    private readonly string marker = Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
    private int purposeId;
    private int clinicId;
    private int unitId;
    private int otherUnitId;
    private int crewId;
    private int otherCrewId;

    // The people: a creator, a member of the unit, the assignee, and someone with no relation to any request.
    private int creator;
    private int member;
    private int assignee;
    private int stranger;

    // The unit's requests: created by the creator; submitted by the assignee's colleague; and one of another unit.
    private int ofUnit;
    private int assigned;
    private int elsewhere;
    private int draft;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString, s =>
        {
            s.AddScoped<Granted>();
            s.AddScoped<ICurrentPermissions>(sp => sp.GetRequiredService<Granted>());
        });
        var demo = database.DemoClientId;
        purposeId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        clinicId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "Clinics" WHERE "ClientId" = {demo} AND "Name" = 'HealthFirst Medical Center'""");
        unitId = await UnitAsync("A");
        otherUnitId = await UnitAsync("B");
        crewId = await CrewAsync("Tracker", "Ana");
        otherCrewId = await CrewAsync("Tracker", "Ben");
        creator = await UserAsync("Creator");
        member = await UserAsync("Member");
        assignee = await UserAsync("Assignee");
        stranger = await UserAsync("Stranger");
        await SqlAsync($"""INSERT INTO "RequestingUnitMembers" ("ClientId", "RequestingUnitId", "UserId", "CreatedAt") VALUES ({demo}, {unitId}, {member}, now())""");
        ofUnit = await RequestAsync(unitId, crewId, "PendingApproval", createdBy: creator);
        assigned = await RequestAsync(unitId, otherCrewId, "Scheduled", scheduleReference: $"Ref-{marker}");
        elsewhere = await RequestAsync(otherUnitId, crewId, "InProgress");
        draft = await RequestAsync(unitId, crewId, "Draft", createdBy: creator);
        await AssignRowAsync(assigned, assignee);
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    // ---- Helpers ----

    private sealed class Granted : ICurrentPermissions
    {
        public IReadOnlySet<string> Held { get; set; } = new HashSet<string>();

        public bool Has(string permission) => Held.Contains(permission);
    }

    private AsyncServiceScope As(int userId, params string[] permissions) => For(database.DemoClientId, userId, permissions);

    private AsyncServiceScope For(int clientId, int userId, params string[] permissions)
    {
        var scope = TestDatabase.Request(services, clientId, userId);
        scope.ServiceProvider.GetRequiredService<Granted>().Held = permissions.Append(Permissions.MedicalRequestsView).ToHashSet();
        return scope;
    }

    private async Task SqlAsync(string sql) => Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, sql));

    // Inactive, so the lookups other tests compare stay as they were; an inactive unit keeps its team.
    private Task<int> UnitAsync(string suffix) => database.ScalarAsync<int>($"""
        INSERT INTO "RequestingUnits" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "CreatedAt")
        VALUES ({database.DemoClientId}, 'TRK-{marker}-{suffix}', 'Tracking {marker} {suffix}', 900, FALSE, now()) RETURNING "Id"
        """);

    private Task<int> CrewAsync(string family, string given) => database.ScalarAsync<int>($"""
        INSERT INTO "CrewMembers" ("ClientId", "EmployeeNumber", "FamilyName", "GivenName", "Position", "Readiness", "AvailableForDeployment", "IsActive", "JoinedOn", "CreatedAt")
        VALUES ({database.DemoClientId}, 'T{marker}{given[0]}', '{family}{marker}', '{given}', 'Able Seaman', 'Ready', FALSE, FALSE, DATE '2020-01-01', now()) RETURNING "Id"
        """);

    private async Task<int> UserAsync(string name)
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser("DEMO", $"track.{Guid.NewGuid():N}@demo.example", $"Track {name} {marker}", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), SystemRoles.CrewingOfficer),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    /// <summary>A stored request, as a submission would leave it, submitted <paramref name="daysAgo"/> days ago.</summary>
    private async Task<int> RequestAsync(
        int unit, int crew, string stage, int? createdBy = null, int? submittedBy = null, string? scheduleReference = null, double daysAgo = 1,
        string? clearance = null, DateTimeOffset? recordedAt = null, DateOnly? validUntil = null, int? clinic = null)
    {
        var number = Interlocked.Increment(ref next).ToString("D6", CultureInfo.InvariantCulture);
        var isDraft = stage == "Draft";
        var demo = database.DemoClientId;
        string Sql(object? value) => value switch
        {
            null => "NULL",
            int id => id.ToString(CultureInfo.InvariantCulture),
            DateTimeOffset at => $"'{at.ToUniversalTime():O}'",
            DateOnly day => $"'{day:yyyy-MM-dd}'",
            _ => $"'{value}'",
        };
        var requested = DateTimeOffset.UtcNow.AddDays(-daysAgo);
        var booked = scheduleReference is not null || clearance is not null;
        var reference = scheduleReference ?? (booked ? $"R{number}" : null);
        var user = database.DemoUserId;
        var id = await database.ScalarAsync<int>($"""
            INSERT INTO "MedicalRequests" ("ClientId", "RequestNumber", "SubmissionNumber", "CrewMemberId", "RequestType", "PurposeId", "Type", "Stage", "Priority",
                "RequestingUnitId", "TargetCompletionDate", "CoverageOverriddenFromPolicy", "ScheduleWarningsAcknowledged", "SubmissionAttested", "RequestedAt",
                "CreatedAt", "CreatedBy", "SubmittedBy", "SubmissionIdempotencyKey", "ReadinessSnapshot", "RescheduleCount",
                "ClinicId", "AppointmentDate", "AppointmentStartTime", "AppointmentTimeZoneId", "ScheduleReference", "ScheduleConfirmedAt", "ScheduleConfirmedBy",
                "CheckedInAt", "CheckedInBy", "MedicalResult", "Clearance", "ClearanceValidUntil", "RestrictionSummary", "ResultsRecordedAt", "ResultsRecordedBy", "ResultsReleasedAt", "CompletedAt")
            VALUES ({demo}, 'MR-2031-{number}', {(isDraft ? "NULL" : $"'IMC-REQ-2031-{number}'")}, {crew}, 'MedicalService', {purposeId}, 'Peme', '{stage}', 'Standard',
                {unit}, DATE '2031-12-31', FALSE, FALSE, {(submittedBy is null ? "FALSE" : "TRUE")}, {(isDraft ? "NULL" : Sql(requested))},
                now(), {Sql(createdBy)}, {Sql(submittedBy)}, {(submittedBy is null ? "NULL" : $"'{Guid.NewGuid()}'")}, {(submittedBy is null ? "NULL" : "'{}'")}, 0,
                {Sql(clinic ?? (booked ? clinicId : null))}, {(booked ? "DATE '2031-12-01'" : "NULL")}, {(booked ? "'09:00'" : "NULL")}, {(booked ? "'Asia/Manila'" : "NULL")},
                {Sql(reference)}, {(booked ? Sql(requested) : "NULL")}, {(booked ? user : "NULL")},
                {(clearance is null ? "NULL" : Sql(requested))}, {(clearance is null ? "NULL" : user)},
                {Sql(clearance switch { "Cleared" => "FitToWork", "NotCleared" => "Unfit", "ConditionallyCleared" => "FitWithRestrictions", _ => null })},
                {Sql(clearance)}, {Sql(validUntil)}, {(clearance == "ConditionallyCleared" ? "'Light duty'" : "NULL")},
                {Sql(clearance is null ? null : recordedAt ?? requested)}, {(clearance is null ? "NULL" : user)}, {(clearance is null ? "NULL" : Sql(requested))},
                {(stage == "Completed" ? Sql(DateTimeOffset.UtcNow) : "NULL")})
            RETURNING "Id"
            """);
        if (!isDraft)
        {
            await SqlAsync($"""
                INSERT INTO "MedicalRequestStatusHistory" ("ClientId", "MedicalRequestId", "FromStatus", "ToStatus", "ChangedAt", "CreatedAt")
                VALUES ({demo}, {id}, 'Draft', 'PendingApproval', {Sql(requested)}, now())
                """);
        }

        return id;
    }

    private Task AssignRowAsync(int requestId, int userId) => SqlAsync($"""
        INSERT INTO "MedicalRequestAssignments" ("ClientId", "MedicalRequestId", "AssigneeUserId", "AssignedBy", "AssignedAt", "IdempotencyKey", "CreatedAt")
        VALUES ({database.DemoClientId}, {requestId}, {userId}, {database.DemoUserId}, now(), '{Guid.NewGuid()}', now())
        """);

    private Task EndAssignmentAsync(int requestId) => SqlAsync($"""
        UPDATE "MedicalRequestAssignments" SET "EndedAt" = now(), "EndedBy" = {database.DemoUserId}, "EndedIdempotencyKey" = '{Guid.NewGuid()}'
        WHERE "MedicalRequestId" = {requestId} AND "EndedAt" IS NULL
        """);

    private int[] World => [ofUnit, assigned, elsewhere, draft];

    /// <summary>This test's own requests in a list, whatever else the company holds; every page is read.</summary>
    private async Task<List<int>> ListedAsync(AsyncServiceScope scope, TrackingListInput input)
    {
        var listed = new List<int>();
        for (var page = 1; ; page++)
        {
            var answer = await scope.ServiceProvider.GetRequiredService<IRequestTracking>().ListAsync(input with { Page = page, PageSize = 50 }, CancellationToken.None);
            var view = answer.View ?? throw new InvalidOperationException(answer.MissingPermission ?? string.Join("; ", answer.Errors!.SelectMany(e => e.Value)));
            listed.AddRange(view.Items.Select(i => i.Id));
            if (page * 50 >= view.Total)
            {
                Assert.Equal(view.Total, listed.Count);
                Assert.Equal(listed.Count, listed.Distinct().Count());
                return listed;
            }
        }
    }

    private static async Task<TrackingSearchView> SearchAsync(AsyncServiceScope scope, string by, string value) =>
        (await scope.ServiceProvider.GetRequiredService<IRequestTracking>().SearchAsync(new TrackingSearchInput { By = by, Value = value }, CancellationToken.None)).View!;

    private Task<string> NumberAsync(int id) => database.ScalarAsync<string>($"""SELECT "SubmissionNumber" FROM "MedicalRequests" WHERE "Id" = {id}""");

    private static async Task<T> InAsync<T>(AsyncServiceScope scope, Func<IServiceProvider, Task<T>> act)
    {
        await using (scope)
        {
            return await act(scope.ServiceProvider);
        }
    }

    // ---- Scopes, in every place that lists or counts ----

    /// <summary>Everyone's scopes, by hand from decision 1.</summary>
    private IEnumerable<(string Who, int UserId, string[] Permissions, string Scope, int[] Sees)> Expected()
    {
        string[] none = [];
        string[] team = [Permissions.MedicalRequestsViewTeam];
        string[] all = [Permissions.MedicalRequestsViewAll];
        string[] approve = [Permissions.MedicalRequestsApprove];
        yield return ("creator", creator, none, "my", [ofUnit]);
        yield return ("creator", creator, none, "accessible", [ofUnit]);
        yield return ("assignee", assignee, none, "my", [assigned]);
        yield return ("assignee", assignee, none, "accessible", [assigned]);
        yield return ("member without view-team", member, none, "accessible", []);
        yield return ("member", member, team, "my", []);
        yield return ("member", member, team, "team", [ofUnit, assigned]);
        yield return ("member", member, team, "accessible", [ofUnit, assigned]);
        yield return ("stranger", stranger, none, "my", []);
        yield return ("stranger", stranger, none, "accessible", []);
        yield return ("stranger with view-team and no unit", stranger, team, "team", []);
        yield return ("stranger with view-team and no unit", stranger, team, "accessible", []);
        yield return ("view-all", stranger, all, "my", []);
        yield return ("view-all", stranger, all, "all", [ofUnit, assigned, elsewhere]);
        yield return ("view-all", stranger, all, "accessible", [ofUnit, assigned, elsewhere]);
        yield return ("approver", stranger, approve, "accessible", [ofUnit, assigned, elsewhere]);
    }

    [DatabaseFact]
    public async Task NoRequestOutsideTheScope_IsInAListACountAGroupASearchOrAPreset()
    {
        foreach (var (who, userId, permissions, scopeName, sees) in Expected())
        {
            var label = $"{who}, {scopeName}";
            await using var scope = As(userId, permissions);
            var tracking = scope.ServiceProvider.GetRequiredService<IRequestTracking>();

            // The list, as it is and through each filter.
            foreach (var input in new TrackingListInput[] { new(), new() { Q = marker }, new() { ServiceType = purposeId }, new() { From = new DateOnly(2026, 1, 1) } })
            {
                var listed = (await ListedAsync(scope, input with { Scope = scopeName })).Intersect(World);
                Assert.True(sees.Order().SequenceEqual(listed.Order()), $"{label}: {input}");
            }

            // Its total, by a text only this test's crew carries: a count reveals as much as a row.
            var only = (await tracking.ListAsync(new TrackingListInput { Scope = scopeName, Q = marker }, CancellationToken.None)).View!;
            Assert.True(sees.Length == only.Total, $"{label}: total {only.Total}");

            // The groups, and With Issues.
            var groups = (await tracking.ListAsync(new TrackingListInput { Scope = scopeName, Q = marker, GroupBy = "crew" }, CancellationToken.None)).View!.Groups!;
            Assert.True(sees.Length == groups.Sum(g => g.Total), $"{label}: groups");
            var issues = (await tracking.ListAsync(new TrackingListInput { Scope = scopeName, Q = marker, Status = "with-issues" }, CancellationToken.None)).View!;
            Assert.All(issues.Items, i => Assert.Contains(i.Id, sees));

            // The tiles and presets, against the company's own rows counted by hand.
            var total = await CountAsync(scopeName, userId, permissions, "TRUE");
            var dashboard = (await tracking.DashboardAsync(scopeName, new DateOnly(2025, 6, 1), new DateOnly(2027, 5, 31), CancellationToken.None)).View!;
            Assert.True(await CountAsync(scopeName, userId, permissions, "r.\"RequestedAt\" >= '2025-05-31T16:00:00Z' AND r.\"RequestedAt\" < '2027-05-31T16:00:00Z'") == dashboard.Total.Count, $"{label}: tiles");
            var presets = (await tracking.QuickTrackAsync(scopeName, CancellationToken.None)).View!.Presets.ToDictionary(p => p.Key, p => p.Count);
            Assert.True(await CountAsync(scopeName, userId, permissions, "r.\"Stage\" = 'InProgress'") == presets["pending-results"], $"{label}: preset");
            Assert.True(total >= sees.Length, label);
            Assert.False(presets.ContainsKey("ready-for-deployment"));

            // The search, for each of this test's requests in each way: found exactly when it may be opened.
            if (scopeName == "accessible")
            {
                // The filters offer the service types and clinics of exactly those requests.
                var options = (await tracking.FilterOptionsAsync(CancellationToken.None))!;
                Assert.True(await CountAsync(scopeName, userId, permissions, "TRUE", "DISTINCT r.\"PurposeId\"") == options.ServiceTypes.Count, $"{label}: service types");
                Assert.True(await CountAsync(scopeName, userId, permissions, "TRUE", "DISTINCT r.\"ClinicId\"") == options.Clinics.Count, $"{label}: clinics");
                Assert.True(sees.Length == 0 || options.ServiceTypes.Any(s => s.Id == purposeId), $"{label}: PEME");

                foreach (var id in new[] { ofUnit, assigned, elsewhere })
                {
                    var number = await NumberAsync(id);
                    int[] expected = sees.Contains(id) ? [id] : [];
                    Assert.True(expected.SequenceEqual((await SearchAsync(scope, "requestId", number)).Items.Select(i => i.Id)), $"{label}: {id} by number");
                    Assert.True(expected.SequenceEqual((await SearchAsync(scope, "requestId", number[^6..])).Items.Select(i => i.Id)), $"{label}: {id} by digits");
                }

                foreach (var (by, value) in new[] { ("crewId", $"t{marker}"), ("crewName", $"tracker{marker}, a"), ("crewName", $"Ana Tracker{marker}"), ("clinicRef", $"REF-{marker}") })
                {
                    Assert.All((await SearchAsync(scope, by, value)).Items, i => Assert.Contains(i.Id, sees));
                }
            }
        }
    }

    /// <summary>The scope counted in plain SQL, written apart from the code it checks.</summary>
    private Task<long> CountAsync(string scope, int userId, string[] permissions, string where, string what = "*")
    {
        var mine = $"""(r."CreatedBy" = {userId} OR r."SubmittedBy" = {userId} OR EXISTS (SELECT 1 FROM "MedicalRequestAssignments" a WHERE a."MedicalRequestId" = r."Id" AND a."AssigneeUserId" = {userId} AND a."EndedAt" IS NULL))""";
        var team = $"""EXISTS (SELECT 1 FROM "RequestingUnitMembers" m WHERE m."RequestingUnitId" = r."RequestingUnitId" AND m."UserId" = {userId})""";
        // A Crewing Officer may be named by role on other tests' approvals and escalations (X-7).
        var named = """
            (EXISTS (SELECT 1 FROM "ApprovalInstances" i WHERE i."MedicalRequestId" = r."Id" AND 'CrewingOfficer' = ANY (i."ApproverRoleCodes"))
             OR EXISTS (SELECT 1 FROM "EscalationEvents" e WHERE e."MedicalRequestId" = r."Id" AND (e."RecipientRoleCode" = 'CrewingOfficer' OR 'CrewingOfficer' = ANY (e."CcRoleCodes"))))
            """;
        var condition = scope switch
        {
            "my" => mine,
            "team" => team,
            "all" => "TRUE",
            _ when permissions.Contains(Permissions.MedicalRequestsApprove) || permissions.Contains(Permissions.MedicalRequestsViewAll) => "TRUE",
            _ => $"({mine} OR {named} OR ({(permissions.Contains(Permissions.MedicalRequestsViewTeam) ? "TRUE" : "FALSE")} AND {team}))",
        };
        return database.ScalarAsync<long>($"""
            SELECT count({what}) FROM "MedicalRequests" r WHERE r."ClientId" = {database.DemoClientId} AND r."Stage" <> 'Draft' AND {condition} AND {where}
            """);
    }

    [DatabaseFact]
    public async Task TeamAndAll_WithoutTheirPermission_AreRefused_EverywhereTheyCanBeAsked()
    {
        await using var scope = As(member, Permissions.MedicalRequestsApprove);
        var tracking = scope.ServiceProvider.GetRequiredService<IRequestTracking>();
        foreach (var (name, permission) in new[] { ("team", Permissions.MedicalRequestsViewTeam), ("all", Permissions.MedicalRequestsViewAll) })
        {
            Assert.Equal((null, permission), Of(await tracking.ListAsync(new TrackingListInput { Scope = name }, CancellationToken.None)));
            Assert.Equal((null, permission), Of(await tracking.DashboardAsync(name, null, null, CancellationToken.None)));
            Assert.Equal((null, permission), Of(await tracking.QuickTrackAsync(name, CancellationToken.None)));
        }

        static (object? View, string? Missing) Of<T>(TrackingAnswer<T> answer) where T : class => (answer.View, answer.MissingPermission);
    }

    [DatabaseFact]
    public async Task AnotherCompany_FindsNothing_WhateverItsUserHolds()
    {
        await using var scope = For(database.NewClientId, stranger, [.. Permissions.All.Select(p => p.Code)]);

        Assert.Empty((await ListedAsync(scope, new TrackingListInput { Scope = "all" })).Intersect(World));
        Assert.Empty((await SearchAsync(scope, "requestId", await NumberAsync(ofUnit))).Items);
        Assert.Null(await scope.ServiceProvider.GetRequiredService<IAssignableUsers>().FindAsync(
            ofUnit, new RequestScopeViewer(stranger, true, true, true, []), null, CancellationToken.None));
        Assert.Equal(TrackingOutcome.NotFound, (await scope.ServiceProvider.GetRequiredService<ITrackingCommands>()
            .AssignAsync(ofUnit, new AssignInput(stranger, null, null), Guid.NewGuid().ToString(), CancellationToken.None)).Outcome);
        Assert.Equal(TeamChangeOutcome.UserNotFound, await scope.ServiceProvider.GetRequiredService<IRequestingUnitTeams>().SetAsync(member, [], CancellationToken.None));
    }

    [DatabaseFact]
    public async Task ASearchOutsideTheScope_AnswersExactlyAsOneThatFindsNothing_AndADraftIsNeverFound()
    {
        await using var scope = As(stranger);
        var outside = await SearchAsync(scope, "requestId", await NumberAsync(ofUnit));
        var missing = await SearchAsync(scope, "requestId", "IMC-REQ-2031-999999999");
        Assert.Equal(System.Text.Json.JsonSerializer.Serialize(missing), System.Text.Json.JsonSerializer.Serialize(outside));

        await using var own = As(creator, Permissions.MedicalRequestsViewAll);
        var draftNumber = await database.ScalarAsync<string>($"""SELECT "RequestNumber" FROM "MedicalRequests" WHERE "Id" = {draft}""");
        Assert.Empty((await SearchAsync(own, "requestId", draftNumber)).Items);
        Assert.Empty((await SearchAsync(own, "requestId", draftNumber[^6..])).Items);
    }

    // ---- Searching, sorting, paging ----

    [DatabaseFact]
    public async Task EachSearch_FindsItsRequests_AndOneMatchComesWithItsPreview()
    {
        await using var scope = As(stranger, Permissions.MedicalRequestsViewAll);
        var number = await NumberAsync(assigned);

        var one = await SearchAsync(scope, "requestId", number.ToLowerInvariant());
        Assert.Equal([assigned], one.Items.Select(i => i.Id));
        Assert.Equal(($"Tracking {marker} A", "Able Seaman"), (one.Match!.RequestingUnit, one.Match.Position));
        Assert.Equal(6, one.Match.Steps.Count);
        Assert.Equal((MilestoneState.Completed, true), (one.Match.Steps[0].State, one.Match.Steps[0].At is not null));
        Assert.Equal(MilestoneState.Current, one.Match.Steps[3].State);
        Assert.Equal((assignee, $"Track Assignee {marker}"), (one.Items[0].Assignee!.Id, one.Items[0].Assignee!.Name));
        Assert.Equal((3, 6, 50), (one.Items[0].Progress.Completed, one.Items[0].Progress.Total, one.Items[0].Progress.Percent));
        Assert.Equal("09:00", one.Items[0].Clinic!.AppointmentTime);

        Assert.Equal(new[] { ofUnit, elsewhere }.Order(), (await SearchAsync(scope, "crewId", $"t{marker}a")).Items.Select(i => i.Id).Order());
        Assert.Null((await SearchAsync(scope, "crewId", $"T{marker}A")).Match);
        Assert.Equal(new[] { ofUnit, assigned, elsewhere }.Order(), (await SearchAsync(scope, "crewName", $"tracker{marker}")).Items.Select(i => i.Id).Order());
        Assert.Equal([assigned], (await SearchAsync(scope, "crewName", $"ben tracker{marker}")).Items.Select(i => i.Id));
        Assert.Equal([assigned], (await SearchAsync(scope, "clinicRef", $"REF-{marker}")).Items.Select(i => i.Id));
        // The whole reference only, and no pattern: these characters mean themselves.
        Assert.Empty((await SearchAsync(scope, "clinicRef", $"Ref-{marker[..4]}")).Items);
        Assert.Empty((await SearchAsync(scope, "crewId", "%" + marker)).Items);
        Assert.Empty((await SearchAsync(scope, "crewName", "tr_cker" + marker)).Items);

        // One crew member, chosen by name: only theirs, also beside a term, and still only what the viewer can open.
        Assert.Equal(new[] { ofUnit, elsewhere }.Order(), await ByCrewAsync(scope, new TrackingSearchInput { CrewId = crewId }));
        Assert.Empty(await ByCrewAsync(scope, new TrackingSearchInput { CrewId = crewId, By = "requestId", Value = number }));
        await using var outsider = As(stranger);
        Assert.Empty(await ByCrewAsync(outsider, new TrackingSearchInput { CrewId = crewId }));

        static async Task<IEnumerable<int>> ByCrewAsync(AsyncServiceScope scope, TrackingSearchInput input) =>
            (await scope.ServiceProvider.GetRequiredService<IRequestTracking>().SearchAsync(input, CancellationToken.None)).View!.Items.Select(i => i.Id).Order();
    }

    [DatabaseFact]
    public async Task EverySort_OrdersBothWays_AndThePagesMissAndRepeatNothing()
    {
        await RequestAsync(unitId, otherCrewId, "Approved", daysAgo: 5);
        await RequestAsync(unitId, crewId, "Cancelled", daysAgo: 3);
        await using var scope = As(member, Permissions.MedicalRequestsViewTeam);
        var tracking = scope.ServiceProvider.GetRequiredService<IRequestTracking>();

        async Task<List<TrackingItemView>> Pages(string sort)
        {
            var rows = new List<TrackingItemView>();
            for (var page = 1; page <= 4; page++)
            {
                var view = (await tracking.ListAsync(new TrackingListInput { Scope = "team", Sort = sort, Page = page, PageSize = 1 }, CancellationToken.None)).View!;
                Assert.Equal(4, view.Total);
                rows.Add(Assert.Single(view.Items));
            }

            Assert.Equal(4, rows.Select(r => r.Id).Distinct().Count());
            return rows;
        }

        var newest = await Pages("-requested");
        Assert.Equal(newest.OrderByDescending(r => r.RequestedAt).Select(r => r.Id), newest.Select(r => r.Id));
        Assert.Equal(newest.Select(r => r.Id).Reverse(), (await Pages("requested")).Select(r => r.Id));
        Assert.Equal(["PendingApproval", "Approved", "Scheduled", "Cancelled"], (await Pages("status")).Select(r => r.Status.ToString()));
        Assert.Equal(["Cancelled", "Scheduled", "Approved", "PendingApproval"], (await Pages("-status")).Select(r => r.Status.ToString()));
        Assert.Equal([crewId, crewId, otherCrewId, otherCrewId], (await Pages("crew")).Select(r => r.Crew.Id));
        Assert.Equal([otherCrewId, otherCrewId, crewId, crewId], (await Pages("-crew")).Select(r => r.Crew.Id));
        // The one with an appointment first, either way.
        Assert.Equal(assigned, (await Pages("appointment"))[0].Id);
        Assert.Equal(assigned, (await Pages("-appointment"))[0].Id);
        await Pages("target");
        await Pages("-target");
    }

    [DatabaseFact]
    public async Task TheFilters_NarrowTheList_AndGroupsAddUp()
    {
        await using var scope = As(member, Permissions.MedicalRequestsViewTeam);
        var closed = await RequestAsync(unitId, crewId, "Rejected", daysAgo: 40);
        async Task<IEnumerable<int>> Ids(TrackingListInput input) => (await ListedAsync(scope, input with { Scope = "team" })).Order();

        Assert.Equal(new[] { ofUnit }, await Ids(new() { Status = "in-progress" }));
        Assert.Equal(new[] { closed }, await Ids(new() { Status = "closed" }));
        Assert.Equal(new[] { assigned }, await Ids(new() { Status = "scheduled" }));
        Assert.Equal(new[] { assigned }, await Ids(new() { ClinicId = clinicId }));
        Assert.Equal(new[] { assigned }, await Ids(new() { CrewId = otherCrewId }));
        Assert.Equal(new[] { assigned }, await Ids(new() { Q = "healthfirst" }));
        Assert.Equal(new[] { closed }, await Ids(new() { To = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-20)) }));

        var tracking = scope.ServiceProvider.GetRequiredService<IRequestTracking>();
        var groups = (await tracking.ListAsync(new TrackingListInput { Scope = "team", GroupBy = "crew" }, CancellationToken.None)).View!;
        Assert.Equal((2, 0), (groups.Total, groups.Items.Count));
        Assert.Equal([(crewId, 2, 1, 0), (otherCrewId, 1, 0, 0)], groups.Groups!.Select(g => (g.Key, g.Total, g.InProgress, g.Completed)));
        var clinics = (await tracking.ListAsync(new TrackingListInput { Scope = "team", GroupBy = "clinic" }, CancellationToken.None)).View!;
        Assert.Equal([(clinicId, "HealthFirst Medical Center", 1)], clinics.Groups!.Select(g => (g.Key, g.Name, g.Total)));
    }

    [DatabaseFact]
    public async Task TheDays_AreTheCompanys_NotUtcs()
    {
        // 16:30 UTC on 10 March 2025 is already 11 March in Manila.
        await SqlAsync($"""UPDATE "MedicalRequests" SET "RequestedAt" = '2025-03-10T16:30:00Z' WHERE "Id" = {ofUnit}""");
        await using var scope = As(creator);

        Assert.Equal([ofUnit], await ListedAsync(scope, new TrackingListInput { From = new(2025, 3, 11), To = new(2025, 3, 11) }));
        Assert.Empty(await ListedAsync(scope, new TrackingListInput { From = new(2025, 3, 10), To = new(2025, 3, 10) }));
    }

    // ---- Tiles, issues, presets ----

    [DatabaseFact]
    public async Task TheTiles_MatchTheSeededDataCountedByHand_AndTheListsTheyOpen()
    {
        await using var scope = As(stranger, Permissions.MedicalRequestsViewAll);
        var tracking = scope.ServiceProvider.GetRequiredService<IRequestTracking>();
        var (from, to) = (new DateOnly(2025, 6, 1), new DateOnly(2027, 5, 31));
        var tiles = (await tracking.DashboardAsync("all", from, to, CancellationToken.None)).View!;

        Task<long> Count(string stages, string start = "2025-05-31T16:00:00Z", string end = "2027-05-31T16:00:00Z") => database.ScalarAsync<long>($"""
            SELECT count(*) FROM "MedicalRequests" WHERE "ClientId" = {database.DemoClientId} AND "Stage" IN ({stages})
              AND "RequestedAt" >= '{start}' AND "RequestedAt" < '{end}'
            """);
        const string Every = "'PendingApproval', 'Approved', 'Rejected', 'Scheduled', 'InProgress', 'ForReview', 'Completed', 'Cancelled'";
        Assert.Equal(await Count("'Scheduled'"), tiles.Scheduled);
        Assert.Equal(await Count("'PendingApproval', 'Approved', 'InProgress', 'ForReview'"), tiles.InProgress);
        Assert.Equal(await Count("'Completed'"), tiles.Completed);
        Assert.Equal(await Count("'Rejected', 'Cancelled'"), tiles.Closed);
        Assert.Equal(await Count(Every), tiles.Total.Count);
        Assert.True(tiles.Completed > 0 && tiles.InProgress > 0);
        Assert.Equal(await Count(Every, "2023-06-01T16:00:00Z", "2025-05-31T16:00:00Z"), tiles.Total.Previous);
        Assert.Equal(tiles.Total.Count, tiles.Scheduled + tiles.InProgress + tiles.Completed + tiles.Closed);

        var days = await database.ScalarAsync<string>($"""
            SELECT coalesce(round(avg(o."OverallDays"), 1)::text, '') || '/' || count(*) FROM "MedicalRequestSlaOutcomes" o JOIN "MedicalRequests" r ON r."Id" = o."MedicalRequestId"
            WHERE r."ClientId" = {database.DemoClientId} AND r."Stage" = 'Completed' AND o."OverallDays" IS NOT NULL
              AND r."RequestedAt" >= '2025-05-31T16:00:00Z' AND r."RequestedAt" < '2027-05-31T16:00:00Z'
            """);
        Assert.Equal(days, string.Create(CultureInfo.InvariantCulture, $"{tiles.Turnaround.AverageDays:0.0}/{tiles.Turnaround.Sample}"));

        // Each tile's filter lists as many as the tile says.
        foreach (var (status, tile) in new[] { ("scheduled", tiles.Scheduled), ("in-progress", tiles.InProgress), ("completed", tiles.Completed), ("closed", tiles.Closed), ("with-issues", tiles.WithIssues) })
        {
            var view = (await tracking.ListAsync(new TrackingListInput { Scope = "all", Status = status, From = from, To = to }, CancellationToken.None)).View!;
            Assert.True(tile == view.Total, $"{status}: tile {tile}, list {view.Total}");
        }
    }

    [DatabaseFact]
    public async Task OpeningAGroup_ListsAsManyAsItCounted()
    {
        await RequestAsync(unitId, crewId, "Completed", clearance: "Cleared", validUntil: new DateOnly(2032, 1, 1));
        await RequestAsync(unitId, crewId, "PendingApproval", daysAgo: 30);
        await using var scope = As(member, Permissions.MedicalRequestsViewTeam);
        var tracking = scope.ServiceProvider.GetRequiredService<IRequestTracking>();
        foreach (var by in new[] { "crew", "clinic" })
        {
            var groups = (await tracking.ListAsync(new TrackingListInput { Scope = "accessible", GroupBy = by, PageSize = 50 }, CancellationToken.None)).View!.Groups!;
            Assert.NotEmpty(groups);
            foreach (var group in groups)
            {
                var opened = new TrackingListInput { Scope = "accessible", CrewId = by == "crew" ? group.Key : null, ClinicId = by == "clinic" ? group.Key : null };
                async Task<int> Count(string? status) => (await ListedAsync(scope, opened with { Status = status })).Count;
                Assert.Equal((group.Total, group.InProgress, group.Completed, group.WithIssues), (await Count(null), await Count("in-progress"), await Count("completed"), await Count("with-issues")));
            }
        }
    }

    // ---- The export and the preview (Module B1) ----

    private static async Task<List<string>> ExportedAsync(AsyncServiceScope scope, TrackingListInput input, string? ids = null)
    {
        var file = (await scope.ServiceProvider.GetRequiredService<IRequestTracking>().ExportAsync(input, ids, CancellationToken.None)).File!;
        return [.. System.Text.Encoding.UTF8.GetString(file.Content).Split("\r\n", StringSplitOptions.RemoveEmptyEntries).Skip(1)];
    }

    [DatabaseFact]
    public async Task AnExport_HoldsTheListsRows_AndNoSelectedRowOutsideTheScope()
    {
        await using var scope = As(member, Permissions.MedicalRequestsViewTeam, Permissions.MedicalRequestsExport);
        var team = new TrackingListInput { Scope = "team", Sort = "requested" };

        var listed = await ListedAsync(scope, team);
        var rows = await ExportedAsync(scope, team);
        Assert.Equal(listed.Count, rows.Count);
        foreach (var (id, row) in listed.Zip(rows))
        {
            Assert.StartsWith($"\"{await NumberAsync(id)}\"", row);
        }

        var scheduled = rows.Single(r => r.Contains("Clinic Scheduled"));
        Assert.Contains($"\"Tracking {marker} A\",\"HealthFirst Medical Center\",\"2031-12-01\",\"09:00\"", scheduled);
        Assert.Contains("\"2031-12-31\"", scheduled);
        Assert.Contains($"\"Track Assignee {marker}\"", scheduled);

        // Another unit's request and a draft are left out without a word.
        Assert.StartsWith($"\"{await NumberAsync(ofUnit)}\"", Assert.Single(await ExportedAsync(scope, new TrackingListInput { Scope = "team" }, $"{ofUnit},{elsewhere},{draft}")));
        Assert.Empty(await ExportedAsync(scope, new TrackingListInput { Scope = "my" }, $"{ofUnit},{elsewhere}"));
        Assert.Equal(1, (await ExportedAsync(scope, new TrackingListInput { Scope = "team", CrewId = otherCrewId })).Count);

        await using var other = For(await database.ScalarAsync<int>($"""SELECT "Id" FROM "Clients" WHERE "Id" <> {database.DemoClientId} LIMIT 1"""), member, Permissions.MedicalRequestsViewAll, Permissions.MedicalRequestsExport);
        Assert.DoesNotContain(await ExportedAsync(other, new TrackingListInput { Scope = "all" }), r => r.Contains(marker));
    }

    [DatabaseFact]
    public async Task AnExport_SaysNothingOfTheOutcome()
    {
        var notCleared = await RequestAsync(unitId, crewId, "Completed", clearance: "NotCleared");
        var restricted = await RequestAsync(unitId, crewId, "Completed", clearance: "ConditionallyCleared", validUntil: new DateOnly(2032, 1, 1));
        await using var scope = As(
            member, Permissions.MedicalRequestsViewTeam, Permissions.MedicalRequestsExport, Permissions.MedicalRequestsViewClearance, Permissions.MedicalRequestsViewClinicalDocuments, Permissions.MedicalRequestsViewCost);
        var rows = await ExportedAsync(scope, new TrackingListInput { Scope = "team" }, $"{notCleared},{restricted}");
        Assert.Equal(2, rows.Count);
        foreach (var word in new[] { "Clear", "Fit", "Unfit", "duty", "2032", "PHP" })
        {
            Assert.DoesNotContain(rows, r => r.Contains(word, StringComparison.OrdinalIgnoreCase));
        }
    }

    [DatabaseFact]
    public async Task EveryPreviewTab_OpensForAReader_AndForNobodyElse()
    {
        foreach (var tab in Enum.GetValues<RequestPreviewTab>())
        {
            Task<RequestPreviewView?> Preview(int user, int request, params string[] permissions) => InAsync(
                As(user, permissions), s => s.GetRequiredService<IRequestPreviews>().GetAsync(request, tab, CancellationToken.None));

            Assert.Equal(assigned, (await Preview(member, assigned, Permissions.MedicalRequestsViewTeam))!.Header.Id);
            Assert.NotNull(await Preview(assignee, assigned));
            Assert.Null((await Preview(assignee, assigned, Permissions.MedicalRequestsViewAuditTrail))!.Restricted);
            Assert.Null(await Preview(stranger, assigned, Permissions.MedicalRequestsViewAuditTrail));
            Assert.Null(await Preview(member, elsewhere, Permissions.MedicalRequestsViewTeam));
            Assert.Null(await Preview(creator, draft));
        }
    }

    private Task<RequestTrackingView?> TrackAsync(int user, int request, params string[] permissions) =>
        InAsync(As(user, permissions), s => s.GetRequiredService<IRequestTrackingViews>().GetAsync(request, CancellationToken.None));

    [DatabaseFact]
    public async Task ViewTracking_OpensForAReader_InEveryStatus_AndForNobodyElse()
    {
        string[] team = [Permissions.MedicalRequestsViewTeam];
        foreach (var (stage, clearance) in new (string, string?)[]
        {
            ("PendingApproval", null), ("Approved", null), ("Scheduled", null), ("InProgress", null), ("ForReview", "NotCleared"),
            ("Completed", "ConditionallyCleared"), ("Rejected", null), ("Cancelled", null),
        })
        {
            var id = await RequestAsync(
                unitId, crewId, stage, clearance: clearance, validUntil: clearance == "ConditionallyCleared" ? new DateOnly(2032, 1, 1) : null);
            var view = (await TrackAsync(member, id, team))!;

            Assert.Equal((id, stage, 6), (view.Frame.Id, view.CurrentStatus.Status.ToString(), view.Steps!.Count));
            Assert.Null(view.Frame.Outcome);
            Assert.Null(view.Assignee);
            Assert.Empty(view.Shortcuts);
            Assert.NotNull(view.Activity.Steps);
            // The row in the hub's list says the same.
            var row = (await InAsync(As(member, team), s => s.GetRequiredService<IRequestTracking>()
                .ListAsync(new TrackingListInput { Scope = "team", Q = view.Frame.RequestNumber }, CancellationToken.None))).View!.Items.Single();
            Assert.Equal((row.Progress, string.Join(",", row.Issues)), (view.Progress, string.Join(",", view.Issues)));
        }

        Assert.NotNull((await TrackAsync(assignee, assigned, Permissions.MedicalRequestsViewAuditTrail))!.Activity.Events);
        Assert.Equal((assignee, $"Track Assignee {marker}"), (await TrackAsync(assignee, assigned))!.Assignee is { } a ? (a.UserId, a.Name) : default);
        Assert.Null(await TrackAsync(stranger, assigned, Permissions.MedicalRequestsViewAuditTrail));
        Assert.Null(await TrackAsync(member, elsewhere, team));
        Assert.Null(await TrackAsync(creator, draft));
        await using var other = For(database.DemoClientId + 1_000_000, stranger, Permissions.MedicalRequestsViewAll);
        Assert.Null(await other.ServiceProvider.GetRequiredService<IRequestTrackingViews>().GetAsync(assigned, CancellationToken.None));
    }

    [DatabaseFact]
    public async Task EveryTrackingTab_AndTheActions_OpenForAReader_InEveryStatus_AndForNobodyElse()
    {
        string[] team = [Permissions.MedicalRequestsViewTeam];
        Task<TrackingTabView?> Tab(int user, int request, string tab, params string[] permissions) =>
            InAsync(As(user, permissions), s => s.GetRequiredService<ITrackingTabs>().GetAsync(request, tab, CancellationToken.None));
        Task<RelatedActionsOutcome?> Actions(int user, int request, params string[] permissions) =>
            InAsync(As(user, permissions), s => s.GetRequiredService<IRelatedActions>().GetAsync(request, CancellationToken.None));

        foreach (var stage in new[] { "PendingApproval", "Approved", "Scheduled", "InProgress", "ForReview", "Completed", "Rejected", "Cancelled" })
        {
            var id = await RequestAsync(unitId, crewId, stage, clearance: stage == "ForReview" ? "NotCleared" : null);
            foreach (var tab in TrackingTabNames.All)
            {
                var view = (await Tab(member, id, tab, team))!;
                Assert.DoesNotContain(view.Sections, s => s.Error);
                Assert.False(view.ClinicalResultsRead);
                Assert.Empty(view.ClinicalAttachmentIds);
                Assert.False(view.AuditTrailRead);
            }

            Assert.Empty((await Actions(member, id, team))!.View.Actions);
        }

        Assert.True((await Tab(assignee, assigned, TrackingTabNames.ActivityHistory, Permissions.MedicalRequestsViewAuditTrail))!.AuditTrailRead);
        foreach (var tab in TrackingTabNames.All)
        {
            Assert.Null(await Tab(stranger, assigned, tab, Permissions.MedicalRequestsViewAuditTrail));
            Assert.Null(await Tab(member, elsewhere, tab, team));
            Assert.Null(await Tab(creator, draft, tab));
        }

        Assert.Null(await Actions(stranger, assigned));
        Assert.Null(await Actions(member, elsewhere, team));
        await using var other = For(database.DemoClientId + 1_000_000, stranger, Permissions.MedicalRequestsViewAll);
        Assert.Null(await other.ServiceProvider.GetRequiredService<ITrackingTabs>().GetAsync(assigned, TrackingTabNames.ActivityHistory, CancellationToken.None));
        Assert.Null(await other.ServiceProvider.GetRequiredService<IRelatedActions>().GetAsync(assigned, CancellationToken.None));
        // Another company's session reads neither the assignments nor the reminders themselves.
        Assert.Empty(await other.ServiceProvider.GetRequiredService<IRequestTrackingViewStore>().AssignmentsAsync(assigned, CancellationToken.None));
        Assert.Null(await other.ServiceProvider.GetRequiredService<IRequestTrackingViewStore>().LastReminderAtAsync(assigned, CancellationToken.None));
    }

    [DatabaseFact]
    public async Task ViewTracking_ShowsTheRequestsOwnProcess()
    {
        IReadOnlyList<ProcessStep> steps = [.. StandardProcessDefinition.Steps.Select(s => s with { Name = $"Vaccination: {s.Name}" })];
        await SqlAsync($"""
            INSERT INTO "MedicalRequestProcessSnapshots" ("ClientId", "MedicalRequestId", "DefinitionVersion", "Steps", "Backfilled", "CreatedAt")
            VALUES ({database.DemoClientId}, {ofUnit}, 7, '{ProcessSnapshotJson.Write(steps)}', FALSE, now())
            """);

        Assert.Equal(steps.Select(s => s.Name), (await TrackAsync(creator, ofUnit))!.Steps!.Select(s => s.Name));
        // Without a snapshot: the standard one.
        Assert.Equal(StandardProcessDefinition.Steps.Select(s => s.Name), (await TrackAsync(assignee, assigned))!.Steps!.Select(s => s.Name));
    }

    [DatabaseFact]
    public async Task ViewTracking_ShowsALink_FromItsOwnSide_OnlyWhenTheOtherRequestCanBeOpened()
    {
        string[] linker = [Permissions.MedicalRequestsViewAll, Permissions.MedicalRequestsLink];
        var made = await CommandAsync(stranger, linker, c => c.LinkAsync(elsewhere, new LinkInput(ofUnit, "FollowUp"), Key(), CancellationToken.None));

        var from = Assert.Single((await TrackAsync(stranger, elsewhere, linker))!.Links);
        Assert.Equal((made.Id, RequestLinkRelations.FollowUpOf, ofUnit, await NumberAsync(ofUnit)), ((int?)from.LinkId, from.Relation, from.RequestId, from.RequestNumber));
        var to = Assert.Single((await TrackAsync(stranger, ofUnit, linker))!.Links);
        Assert.Equal((RequestLinkRelations.FollowedBy, elsewhere, MedicalRequestStage.InProgress), (to.Relation, to.RequestId, to.Status));

        // The unit's member opens one of the two: no link, and nothing says there is one.
        Assert.Empty((await TrackAsync(member, ofUnit, Permissions.MedicalRequestsViewTeam))!.Links);

        await CommandAsync(stranger, linker, c => c.UnlinkAsync(ofUnit, made.Id!.Value, Key(), CancellationToken.None));
        Assert.Empty((await TrackAsync(stranger, elsewhere, linker))!.Links);
    }

    [DatabaseFact]
    public async Task Issues_ShowOnTheRow_AndUnderWithIssues()
    {
        // Pending for 30 days: past any approval target.
        var overdue = await RequestAsync(unitId, crewId, "PendingApproval", daysAgo: 30);
        // Scheduled for a day long gone, without a check-in.
        var passed = await RequestAsync(unitId, crewId, "Scheduled", scheduleReference: $"P-{marker}");
        await SqlAsync($"""UPDATE "MedicalRequests" SET "AppointmentDate" = DATE '2025-01-06' WHERE "Id" = {passed}""");
        await using var scope = As(member, Permissions.MedicalRequestsViewTeam);
        var view = (await scope.ServiceProvider.GetRequiredService<IRequestTracking>()
            .ListAsync(new TrackingListInput { Scope = "team", Status = "with-issues" }, CancellationToken.None)).View!;

        var issues = view.Items.ToDictionary(i => i.Id, i => i.Issues);
        Assert.Contains(RequestIssueCodes.ApprovalOverdue, issues[overdue]);
        Assert.Contains(RequestIssueCodes.AppointmentPassed, issues[passed]);
        Assert.All(view.Items, i => Assert.NotEmpty(i.Issues));
        Assert.Equal(view.Total, view.Items.Count);
    }

    [DatabaseFact]
    public async Task ReadyForDeployment_NeedsTheOutcome_AndANewerOneCanSayNo()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var ready = await RequestAsync(unitId, crewId, "Completed", clearance: "Cleared", validUntil: today.AddDays(90), daysAgo: 20);
        await RequestAsync(unitId, crewId, "Completed", clearance: "Cleared", validUntil: today.AddDays(-5), daysAgo: 30);
        // Cleared once, then not: the newer outcome is in a unit the viewer can't see, and still counts.
        await RequestAsync(unitId, otherCrewId, "Completed", clearance: "Cleared", validUntil: today.AddDays(90), daysAgo: 20);
        await RequestAsync(otherUnitId, otherCrewId, "ForReview", clearance: "NotCleared", daysAgo: 5);

        await using var without = As(member, Permissions.MedicalRequestsViewTeam);
        var hidden = await without.ServiceProvider.GetRequiredService<IRequestTracking>()
            .ListAsync(new TrackingListInput { Scope = "team", Preset = "ready-for-deployment" }, CancellationToken.None);
        Assert.Contains("preset", hidden.Errors!.Keys);

        await using var scope = As(member, Permissions.MedicalRequestsViewTeam, Permissions.MedicalRequestsViewClearance);
        Assert.Equal([ready], await ListedAsync(scope, new TrackingListInput { Scope = "team", Preset = "ready-for-deployment" }));
        var presets = (await scope.ServiceProvider.GetRequiredService<IRequestTracking>().QuickTrackAsync("team", CancellationToken.None)).View!.Presets;
        Assert.Equal(1, presets.Single(p => p.Key == "ready-for-deployment").Count);
    }

    [DatabaseFact]
    public async Task TheCounts_AreKeptForAMinute_PerViewer_AndTheListNever()
    {
        async Task<int> Tile(int userId) => (await InAsync(As(userId), p => p.GetRequiredService<IRequestTracking>().DashboardAsync("my", null, null, CancellationToken.None))).View!.Total.Count;
        Assert.Equal((1, 0), (await Tile(creator), await Tile(stranger)));

        await RequestAsync(unitId, crewId, "PendingApproval", createdBy: creator);

        Assert.Equal((1, 0), (await Tile(creator), await Tile(stranger)));
        await using var scope = As(creator);
        Assert.Equal(2, (await ListedAsync(scope, new TrackingListInput())).Count);
    }

    // ---- Opening and acting (T-1 to T-3) ----

    private async Task<string> AccessAsync(int userId, int requestId, params string[] permissions) =>
        await InAsync(As(userId, permissions), async p =>
        {
            var viewer = RequestScopeViewer.From(userId, p.GetRequiredService<ICurrentPermissions>());
            return await p.GetRequiredService<IRequestDetailStore>().FindAsync(requestId, viewer, CancellationToken.None) switch
            {
                null => "none",
                { ReadOnly: true } => "read",
                _ => "act",
            };
        });

    [DatabaseFact]
    public async Task Opening_FollowsTheScopes_AndTeamAndAllOnlyRead()
    {
        Assert.Equal("act", await AccessAsync(creator, ofUnit));
        Assert.Equal("act", await AccessAsync(creator, draft));
        Assert.Equal("act", await AccessAsync(assignee, assigned));
        Assert.Equal("act", await AccessAsync(stranger, ofUnit, Permissions.MedicalRequestsApprove));
        Assert.Equal("read", await AccessAsync(member, ofUnit, Permissions.MedicalRequestsViewTeam));
        Assert.Equal("read", await AccessAsync(stranger, ofUnit, Permissions.MedicalRequestsViewAll));
        Assert.Equal("none", await AccessAsync(member, ofUnit));
        Assert.Equal("none", await AccessAsync(member, elsewhere, Permissions.MedicalRequestsViewTeam));
        Assert.Equal("none", await AccessAsync(member, draft, Permissions.MedicalRequestsViewTeam, Permissions.MedicalRequestsViewAll, Permissions.MedicalRequestsApprove));
        Assert.Equal("none", await AccessAsync(stranger, ofUnit));
        Assert.Equal("none", await AccessAsync(assignee, ofUnit));

        // Submitting for someone else shows it to the submitter, to read.
        var submitted = await RequestAsync(otherUnitId, crewId, "PendingApproval", submittedBy: stranger);
        Assert.Equal("read", await AccessAsync(stranger, submitted));

        // Leaving works at once.
        await EndAssignmentAsync(assigned);
        await SqlAsync($"""DELETE FROM "RequestingUnitMembers" WHERE "UserId" = {member}""");
        Assert.Equal("none", await AccessAsync(assignee, assigned));
        Assert.Equal("none", await AccessAsync(member, ofUnit, Permissions.MedicalRequestsViewTeam));
    }

    [DatabaseFact]
    public async Task TheAssignee_CanUseTheCommandStores_AndATeamMemberCannot()
    {
        async Task<bool[]> Stores(int userId) => await InAsync<bool[]>(As(userId, Permissions.MedicalRequestsViewTeam, Permissions.MedicalRequestsViewAll), async p =>
        {
            var token = CancellationToken.None;
            async Task<bool> Opens<T>(Task<T?> begin) where T : class, IAsyncDisposable
            {
                await using var session = await begin;
                return session is not null;
            }

            return
            [
                await Opens(p.GetRequiredService<IRequestSchedulingStore>().BeginAsync(assigned, userId, false, token)),
                await Opens(p.GetRequiredService<IRequestExaminationStore>().BeginAsync(assigned, userId, false, token)),
                await Opens(p.GetRequiredService<IRequestResultsStore>().BeginAsync(assigned, userId, false, token)),
                await Opens(p.GetRequiredService<IRequestFinalizationStore>().BeginAsync(assigned, userId, false, token)),
                await Opens(p.GetRequiredService<IDocumentReviewStore>().BeginAsync(assigned, userId, false, token)),
                await p.GetRequiredService<IScheduleOptionsStore>().GetRequestAsync(assigned, userId, false, token) is not null,
                await p.GetRequiredService<IStageDocumentStore>().GetRequestAsync(assigned, userId, false, token) is not null,
                await p.GetRequiredService<IRequestExaminationStore>().WaiveReasonsAsync(assigned, userId, false, token) is not null,
                await p.GetRequiredService<IRequestResultsStore>().OptionsAsync(assigned, userId, false, token) is not null,
                await p.GetRequiredService<IRequestResultsStore>().CorrectionOptionsAsync(assigned, userId, false, token) is not null,
                await p.GetRequiredService<IRequestFinalizationStore>().OptionsAsync(assigned, userId, false, token) is not null,
                await p.GetRequiredService<Application.Approvals.IChangeRequestReadStore>().RequestAsync(assigned, userId, token) is not null,
            ];
        });

        Assert.All(await Stores(assignee), Assert.True);
        Assert.All(await Stores(member), Assert.False);
        // Cancelling while pending stays with the creator and approvers.
        Assert.False(await InAsync(As(assignee), p => p.GetRequiredService<IRequestActionStore>().CanOpenAsync(assigned, assignee, false, CancellationToken.None)));

        await EndAssignmentAsync(assigned);
        Assert.All(await Stores(assignee), Assert.False);
    }

    // ---- The commands ----

    private Task<TrackingResult> CommandAsync(int userId, string[] permissions, Func<ITrackingCommands, Task<TrackingResult>> act) =>
        InAsync(As(userId, permissions), p => act(p.GetRequiredService<ITrackingCommands>()));

    private static string Key() => Guid.NewGuid().ToString();

    [DatabaseFact]
    public async Task Assigning_KeepsTheHistory_TellsBothPeople_AndLeavesTheRequestsVersion()
    {
        string[] lead = [Permissions.MedicalRequestsViewTeam, Permissions.MedicalRequestsAssign];
        var version = await database.ScalarAsync<string>($"""SELECT xmin::text FROM "MedicalRequests" WHERE "Id" = {ofUnit}""");
        var key = Key();
        var first = await CommandAsync(member, lead, c => c.AssignAsync(ofUnit, new AssignInput(assignee, null, "Please call the clinic"), key, CancellationToken.None));
        Assert.Equal(TrackingOutcome.Done, first.Outcome);
        Assert.Equal("act", await AccessAsync(assignee, ofUnit));

        // The same key again is the same answer; from someone who still sees nobody, it is stale.
        Assert.Equal((TrackingOutcome.Replayed, first.Id), Of(await CommandAsync(member, lead, c => c.AssignAsync(ofUnit, new AssignInput(assignee, null, null), key, CancellationToken.None))));
        Assert.Equal(TrackingCodes.Stale, (await CommandAsync(member, lead, c => c.AssignAsync(ofUnit, new AssignInput(stranger, null, null), Key(), CancellationToken.None))).Code);

        var move = Key();
        Assert.Equal(TrackingOutcome.Done, (await CommandAsync(member, lead, c => c.AssignAsync(ofUnit, new AssignInput(stranger, assignee, null), move, CancellationToken.None))).Outcome);
        Assert.Equal(TrackingOutcome.Replayed, (await CommandAsync(member, lead, c => c.AssignAsync(ofUnit, new AssignInput(stranger, assignee, null), move, CancellationToken.None))).Outcome);
        Assert.Equal(TrackingOutcome.Done, (await CommandAsync(member, lead, c => c.AssignAsync(ofUnit, new AssignInput(null, stranger, null), Key(), CancellationToken.None))).Outcome);

        Assert.Equal("2/0", await database.ScalarAsync<string>(
            $"""SELECT count(*) || '/' || count(*) FILTER (WHERE "EndedAt" IS NULL) FROM "MedicalRequestAssignments" WHERE "MedicalRequestId" = {ofUnit}"""));
        Assert.Equal(version, await database.ScalarAsync<string>($"""SELECT xmin::text FROM "MedicalRequests" WHERE "Id" = {ofUnit}"""));
        Assert.Equal("RequestAssigned,RequestUnassigned", await database.ScalarAsync<string>(
            $"""SELECT string_agg("Kind", ',' ORDER BY "Id") FROM "InAppNotifications" WHERE "UserId" = {assignee} AND "MedicalRequestId" = {ofUnit}"""));
        Assert.Equal("assigned,reassigned,unassigned", await database.ScalarAsync<string>($"""
            SELECT string_agg("Parameters" ->> 'change', ',' ORDER BY "Id") FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {ofUnit} AND "ActionCode" = 'assignment.changed'
            """));
        // The note is on the assignment only.
        Assert.Equal(0L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {ofUnit} AND "Parameters"::text LIKE '%clinic%'"""));

        // Process Tracking shows the two assignments and the one that ended without a successor.
        var activities = (await InAsync(As(creator), p => p.GetRequiredService<IProcessTrackingStore>().ReadAsync(ofUnit, CancellationToken.None)))!.Activities;
        Assert.Equal(
            [(TrackingActivityKind.Assigned, $"Track Assignee {marker}"), (TrackingActivityKind.Assigned, $"Track Stranger {marker}"), (TrackingActivityKind.Unassigned, $"Track Stranger {marker}")],
            activities.OrderBy(a => a.At).ThenBy(a => a.Kind).Select(a => (a.Kind, a.PersonName!)));

        // Activity & History: newest first, each with who assigned and ended it, and the note.
        var history = await InAsync(As(creator), p => p.GetRequiredService<IRequestTrackingViewStore>().AssignmentsAsync(ofUnit, CancellationToken.None));
        Assert.Equal(
            [($"Track Stranger {marker}", $"Track Member {marker}", $"Track Member {marker}", null), ($"Track Assignee {marker}", $"Track Member {marker}", $"Track Member {marker}", "Please call the clinic")],
            history.Select(a => (a.Assignee!, a.AssignedBy!, a.EndedBy!, a.Note)));
        Assert.All(history, a => Assert.NotNull(a.EndedAt));

        static (TrackingOutcome, int?) Of(TrackingResult r) => (r.Outcome, r.Id);
    }

    [DatabaseFact]
    public async Task TwoPeopleAssigningAtOnce_OneWins_AndTheOtherIsToldItIsStale()
    {
        string[] lead = [Permissions.MedicalRequestsViewTeam, Permissions.MedicalRequestsAssign];
        var results = await Task.WhenAll(new[] { assignee, stranger, creator }.Select(id =>
            CommandAsync(member, lead, c => c.AssignAsync(ofUnit, new AssignInput(id, null, null), Key(), CancellationToken.None))));

        Assert.Single(results, r => r.Outcome == TrackingOutcome.Done);
        Assert.Equal(2, results.Count(r => r.Code == TrackingCodes.Stale));
    }

    [DatabaseFact]
    public async Task OnlyAnActiveUserWhoCanViewRequests_CanBeAssigned()
    {
        string[] lead = [Permissions.MedicalRequestsViewTeam, Permissions.MedicalRequestsAssign];
        Task<AssignableUsersView?> Found(int requestId) => InAsync(As(member, lead), p => p.GetRequiredService<IAssignableUsers>().FindAsync(
            requestId, RequestScopeViewer.From(member, p.GetRequiredService<ICurrentPermissions>()), $"track % {marker}", CancellationToken.None));
        Assert.Empty((await Found(ofUnit))!.Items);
        var people = await InAsync(As(member, lead), p => p.GetRequiredService<IAssignableUsers>().FindAsync(
            ofUnit, RequestScopeViewer.From(member, p.GetRequiredService<ICurrentPermissions>()), marker.ToLowerInvariant(), CancellationToken.None));
        Assert.Equal(new[] { assignee, creator, member, stranger }, people!.Items.Select(u => u.Id));
        Assert.Null(await Found(elsewhere));

        await SqlAsync($"""UPDATE "Users" SET "IsActive" = FALSE WHERE "Id" = {stranger}""");
        var refused = await CommandAsync(member, lead, c => c.AssignAsync(ofUnit, new AssignInput(stranger, null, null), Key(), CancellationToken.None));
        Assert.Equal((TrackingOutcome.Invalid, TrackingCommandService.NotAssignable), (refused.Outcome, refused.Errors![TrackingFields.Assignee].Single()));
    }

    [DatabaseFact]
    public async Task AReminder_IsQueuedOnce_AndTheNextWaits24Hours_EvenForTwoAtOnce()
    {
        string[] sender = [Permissions.MedicalRequestsViewTeam, Permissions.MedicalRequestsSendCrewReminder, Permissions.MedicalRequestsViewCommunication];
        var results = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ =>
            CommandAsync(member, sender, c => c.RemindCrewAsync(assigned, new CrewReminderInput("appointment", null), Key(), CancellationToken.None))));

        var sent = Assert.Single(results, r => r.Outcome == TrackingOutcome.Done);
        Assert.All(results.Where(r => r != sent), r => Assert.Equal((TrackingCodes.ReminderLimit, true), (r.Code, r.NextReminderAt > DateTimeOffset.UtcNow.AddHours(23))));
        Assert.Equal("1/1/1", await database.ScalarAsync<string>($"""
            SELECT (SELECT count(*) FROM "MedicalRequestCrewReminders" WHERE "MedicalRequestId" = {assigned}) || '/' ||
                   (SELECT count(*) FROM "CommunicationMessages" m JOIN "CommunicationThreads" t ON t."Id" = m."ThreadId" WHERE t."MedicalRequestId" = {assigned} AND t."Audience" = 'Crew') || '/' ||
                   (SELECT count(*) FROM "OutboxMessages" WHERE "Type" = 'CrewReminderRequested' AND "Payload"::jsonb ->> 'requestId' = '{assigned}')
            """));
        // Ids and the template only: no name, no text.
        var payload = await database.ScalarAsync<string>($"""SELECT "Payload"::text FROM "OutboxMessages" WHERE "Type" = 'CrewReminderRequested' AND "Payload"::jsonb ->> 'requestId' = '{assigned}'""");
        Assert.DoesNotContain("Tracker", payload);
        Assert.DoesNotContain("Reminder:", payload);

        // Related Actions says so before anyone tries.
        Task<RelatedActionsOutcome?> Related() => InAsync(As(member, sender), p => p.GetRequiredService<IRelatedActions>().GetAsync(assigned, CancellationToken.None));
        Assert.Equal(results.First(r => r != sent).NextReminderAt, (await Related())!.View.Reminder!.NextAt);

        await SqlAsync($"""UPDATE "MedicalRequestCrewReminders" SET "SentAt" = now() - interval '25 hours' WHERE "MedicalRequestId" = {assigned}""");
        Assert.Null((await Related())!.View.Reminder!.NextAt);
        Assert.Equal(TrackingOutcome.Done, (await CommandAsync(member, sender, c => c.RemindCrewAsync(assigned, new CrewReminderInput("contact-us", null), Key(), CancellationToken.None))).Outcome);
        Assert.Equal(TrackingCodes.TemplateNotApplicable,
            (await CommandAsync(member, sender, c => c.RemindCrewAsync(ofUnit, new CrewReminderInput("appointment", null), Key(), CancellationToken.None))).Code);
    }

    [DatabaseFact]
    public async Task ALink_JoinsTwoRequestsOnce_FromEitherSide_AndNeedsBothInScope()
    {
        string[] linker = [Permissions.MedicalRequestsViewAll, Permissions.MedicalRequestsLink];
        Task<TrackingResult> Link(int from, int to, string type, string[]? held = null, int? user = null) =>
            CommandAsync(user ?? stranger, held ?? linker, c => c.LinkAsync(from, new LinkInput(to, type), Key(), CancellationToken.None));

        // Both ways at once: one link.
        var results = await Task.WhenAll(Link(ofUnit, elsewhere, "FollowUp"), Link(elsewhere, ofUnit, "Related"));
        var made = Assert.Single(results, r => r.Outcome == TrackingOutcome.Done);
        Assert.Single(results, r => r.Code == TrackingCodes.AlreadyLinked);
        Assert.Equal(2L, await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" IN ({ofUnit}, {elsewhere}) AND "ActionCode" = 'link.created'"""));

        // Someone who opens only one of the two can neither make nor remove a link, and isn't told why.
        string[] teamLinker = [Permissions.MedicalRequestsViewTeam, Permissions.MedicalRequestsLink];
        Assert.Equal(TrackingCommandService.OtherNotFound, (await Link(ofUnit, elsewhere, "Related", teamLinker, member)).Errors![TrackingFields.OtherRequest].Single());
        Assert.Equal(TrackingCommandService.OtherNotFound, (await Link(ofUnit, draft, "Related")).Errors![TrackingFields.OtherRequest].Single());
        Assert.Equal(TrackingOutcome.NotFound, (await CommandAsync(member, teamLinker, c => c.UnlinkAsync(ofUnit, made.Id!.Value, Key(), CancellationToken.None))).Outcome);
        Assert.Equal(TrackingCommandService.SameCrewNeeded, (await Link(ofUnit, assigned, "Duplicate")).Errors![TrackingFields.OtherRequest].Single());

        // Removed from the other side, then linked again.
        var key = Key();
        Assert.Equal(TrackingOutcome.Done, (await CommandAsync(stranger, linker, c => c.UnlinkAsync(elsewhere, made.Id!.Value, key, CancellationToken.None))).Outcome);
        Assert.Equal(TrackingOutcome.Replayed, (await CommandAsync(stranger, linker, c => c.UnlinkAsync(elsewhere, made.Id!.Value, key, CancellationToken.None))).Outcome);
        Assert.Equal(TrackingOutcome.NotFound, (await CommandAsync(stranger, linker, c => c.UnlinkAsync(elsewhere, made.Id!.Value, Key(), CancellationToken.None))).Outcome);
        Assert.Equal(TrackingOutcome.Done, (await Link(elsewhere, ofUnit, "Replaces")).Outcome);
    }

    [DatabaseFact]
    public async Task TheDatabase_RefusesASecondOpenAssignment_ASecondLinkEitherWay_AndAnotherCompanysRows()
    {
        const string Unique = "23505";
        const string ForeignKey = "23503";
        string Assignment(int client, int request, int user) => $"""
            INSERT INTO "MedicalRequestAssignments" ("ClientId", "MedicalRequestId", "AssigneeUserId", "AssignedBy", "AssignedAt", "IdempotencyKey", "CreatedAt")
            VALUES ({client}, {request}, {user}, {user}, now(), '{Guid.NewGuid()}', now())
            """;
        string Link(int from, int to) => $"""
            INSERT INTO "MedicalRequestLinks" ("ClientId", "FromRequestId", "ToRequestId", "Type", "IdempotencyKey", "CreatedAt")
            VALUES ({database.DemoClientId}, {from}, {to}, 'Related', '{Guid.NewGuid()}', now())
            """;
        var runtime = database.RuntimeConnectionString;
        Assert.Equal(Unique, await TestDatabase.TryExecuteAsync(runtime, Assignment(database.DemoClientId, assigned, stranger)));
        Assert.Equal(ForeignKey, await TestDatabase.TryExecuteAsync(runtime, Assignment(database.NewClientId, ofUnit, stranger)));
        Assert.Null(await TestDatabase.TryExecuteAsync(runtime, Link(ofUnit, assigned)));
        Assert.Equal(Unique, await TestDatabase.TryExecuteAsync(runtime, Link(assigned, ofUnit)));
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(runtime, Link(ofUnit, ofUnit)));
    }

    // ---- Teams ----

    [DatabaseFact]
    public async Task AUsersTeams_AreReplaced_AndTheChangeHistoryKeepsIt()
    {
        Task<T> Teams<T>(Func<IRequestingUnitTeams, Task<T>> act) => InAsync(As(database.DemoUserId), p => act(p.GetRequiredService<IRequestingUnitTeams>()));

        Assert.Equal([unitId], (await Teams(t => t.OfUserAsync(member, CancellationToken.None)))!.RequestingUnitIds);
        Assert.Equal(TeamChangeOutcome.Done, await Teams(t => t.SetAsync(member, [otherUnitId, otherUnitId], CancellationToken.None)));
        // Where Team Requests opens (AuthenticatedUser.InTeam) follows at once.
        Task<bool> InTeam(int userId) => InAsync(As(database.DemoUserId), async p => (await p.GetRequiredService<IUserAccounts>().FindActiveAsync(userId, CancellationToken.None))!.InTeam);
        Assert.Equal((true, false), (await InTeam(member), await InTeam(stranger)));
        Assert.Equal([otherUnitId], (await Teams(t => t.OfUserAsync(member, CancellationToken.None)))!.RequestingUnitIds);
        Assert.Equal("read", await AccessAsync(member, elsewhere, Permissions.MedicalRequestsViewTeam));
        Assert.Equal("none", await AccessAsync(member, ofUnit, Permissions.MedicalRequestsViewTeam));

        Assert.Equal(TeamChangeOutcome.UnitNotFound, await Teams(t => t.SetAsync(member, [unitId, int.MaxValue], CancellationToken.None)));
        Assert.Equal(TeamChangeOutcome.UserNotFound, await Teams(t => t.SetAsync(int.MaxValue, [unitId], CancellationToken.None)));
        Assert.Null(await Teams(t => t.OfUserAsync(int.MaxValue, CancellationToken.None)));
        Assert.Contains(unitId, (await Teams(t => t.UnitsAsync(CancellationToken.None))).Select(u => u.Id));
        Assert.Equal("delete,insert", await database.ScalarAsync<string>($"""
            SELECT string_agg(lower("Action"), ',' ORDER BY "Id") FROM "AuditLogs"
            WHERE "EntityType" = 'RequestingUnitMembers' AND "UserId" = {database.DemoUserId} AND "Changes"::text LIKE '%"UserId"%{member}%'
            """));
    }
}
