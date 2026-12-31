using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Dashboard;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>Module 12a: access logging of personal data, and the read-only audit API.</summary>
public sealed class AuditTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const int CrewShown = 42;

    private readonly FakeAuditQueries audit = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IDashboardQueries, OneCaseDashboard>();
            services.AddScoped<IAuditQueries>(_ => audit);
            services.AddScoped<IUserAdministration, TwoUsers>();
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    [Fact]
    public async Task Dashboard_RecordsWhichCrewMembersWereShown_WithoutSendingTheirIds()
    {
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(7, 1, Permissions.DashboardView);

        var response = await client.GetAsync("/api/dashboard");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal(AccessEvents.DashboardViewed, entry.Event);
        Assert.Equal("CrewMember", entry.SubjectType);
        Assert.Equal([CrewShown], entry.SubjectIds!);
        // The id is for the log only; the browser gets the same JSON as before.
        Assert.DoesNotContain("crewMemberId", await response.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Dashboard_WhenTheAccessLogFails_ShowsNoData()
    {
        using var host = Host();
        Log(host).FailWith = new InvalidOperationException("log database unreachable");
        using var client = host.CreateClient().SignedInAs(7, 1, Permissions.DashboardView);

        var response = await client.GetAsync("/api/dashboard");

        // Fail closed: personal data is never shown without a record that it was shown.
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("Dela Cruz", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task UserList_IsRecorded()
    {
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(1, 1, Permissions.UsersManage);

        await client.GetAsync("/api/users");

        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.UsersViewed, "User"), (entry.Event, entry.SubjectType));
        Assert.Equal([1, 2], entry.SubjectIds!.Order());
    }

    [Theory]
    [InlineData("/api/audit/changes")]
    [InlineData("/api/audit/access")]
    [InlineData("/api/audit/people?search=ana")]
    public async Task Audit_WithoutAuditView_IsForbidden(string path)
    {
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(1, 1, Permissions.UsersManage, Permissions.DashboardView);

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, audit.Calls);
    }

    [Fact]
    public async Task AuditChanges_ReturnsAPage_AndRecordsWhoReadIt()
    {
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(1, 1, Permissions.AuditView);

        var page = await client.GetFromJsonAsync<JsonElement>("/api/audit/changes?entityType=UserRoles&limit=10");

        var item = page.GetProperty("items")[0];
        Assert.Equal("Insert", item.GetProperty("action").GetString());
        Assert.Equal("UserRoles", item.GetProperty("entityType").GetString());
        Assert.Equal(3, item.GetProperty("changes").GetProperty("RoleId").GetProperty("new").GetInt32());
        Assert.Equal(99, page.GetProperty("nextBefore").GetInt64());
        Assert.Equal(("UserRoles", 10), (audit.LastChanges!.EntityType, audit.LastChanges.Limit));

        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal(AccessEvents.AuditViewed, entry.Event);
        Assert.Contains("entityType=UserRoles", entry.Detail);
    }

    [Fact]
    public async Task AuditAccess_FiltersBySubject()
    {
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(1, 1, Permissions.AuditView);

        var page = await client.GetFromJsonAsync<JsonElement>("/api/audit/access?subjectType=CrewMember&subjectId=42&event=dashboard.viewed");

        Assert.Equal(JsonValueKind.Null, page.GetProperty("nextBefore").ValueKind);
        Assert.Equal(("CrewMember", 42, "dashboard.viewed"), (audit.LastAccess!.SubjectType, audit.LastAccess.SubjectId, audit.LastAccess.Event));
        Assert.Equal(CrewShown, page.GetProperty("items")[0].GetProperty("subjectIds")[0].GetInt32());
    }

    [Fact]
    public async Task AuditAccess_NamesTheCrewMembers_AndLogsThatTheyWereShown()
    {
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(1, 1, Permissions.AuditView);

        var page = await client.GetFromJsonAsync<JsonElement>("/api/audit/access");

        var subject = page.GetProperty("items")[0].GetProperty("subjects")[0];
        Assert.Equal("Dela Cruz, Mark (CRW-00042)", subject.GetProperty("name").GetString());
        // Showing the name is itself an access to that crew member's data.
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal(("CrewMember", AccessEvents.AuditViewed), (entry.SubjectType, entry.Event));
        Assert.Equal([CrewShown], entry.SubjectIds!);
    }

    [Fact]
    public async Task AuditChanges_OfOtherTables_RecordNoCrewMembers()
    {
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(1, 1, Permissions.AuditView);

        await client.GetAsync("/api/audit/changes");

        var entry = Assert.Single(Log(host).Entries);
        Assert.Null(entry.SubjectType);
        Assert.Null(entry.SubjectIds);
    }

    [Fact]
    public async Task People_FindsUsersAndCrew_LogsTheCrewFound_ButNotTheSearchText()
    {
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(1, 1, Permissions.AuditView);

        var people = await client.GetFromJsonAsync<JsonElement>("/api/audit/people?search=dela%20cruz");

        Assert.Equal("dela cruz", audit.LastSearch);
        Assert.Equal(["User", "CrewMember"], people.EnumerateArray().Select(p => p.GetProperty("type").GetString()));
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal([CrewShown], entry.SubjectIds!);
        Assert.DoesNotContain("dela", entry.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("/api/audit/people")]
    [InlineData("/api/audit/people?search=a")]
    [InlineData("/api/audit/changes?limit=0")]
    [InlineData("/api/audit/changes?limit=201")]
    [InlineData("/api/audit/access?from=not-a-date")]
    public async Task Audit_InvalidQuery_IsBadRequest(string path)
    {
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(1, 1, Permissions.AuditView);

        var response = await client.GetAsync(path);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, audit.Calls);
    }

    [Fact]
    public void Administrator_GetsAuditView_OtherRolesDoNot()
    {
        var holders = SystemRoles.All.Where(r => r.Permissions.Contains(Permissions.AuditView)).Select(r => r.Code);

        Assert.Equal([SystemRoles.Administrator], holders);
    }

    private sealed class OneCaseDashboard : IDashboardQueries
    {
        public Task<DashboardResponse> GetAsync(CancellationToken cancellationToken) => Task.FromResult(new DashboardResponse(
            new DashboardPeriod(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 4)),
            DateTimeOffset.UnixEpoch,
            new DashboardSummary(1, 1, 0, 1, 0, 0, 100, null, 95),
            new RequestPipelineCounts(0, 0, 0, 0, 0),
            [],
            new AppointmentDay(new DateOnly(2026, 12, 4), []),
            new CrewForAttention(1, [new AttentionCrewItem("CRW-00042", "Dela Cruz, Mark", "MV Test", new DateOnly(2026, 12, 6), 2, null, "none", CrewShown)]),
            [],
            [],
            new TurnaroundSummary(null, null, 30),
            []));
    }

    private sealed class TwoUsers : IUserAdministration
    {
        public Task<IReadOnlyList<UserSummary>> ListUsersAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<UserSummary>>(
            [
                new UserSummary(1, "admin@demo.example", "Admin", true, false, null, []),
                new UserSummary(2, "ana@demo.example", "Ana", true, false, null, []),
            ]);

        public Task<IReadOnlyList<RoleSummary>> ListRolesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<UserChangeOutcome> SetRolesAsync(int userId, IReadOnlyCollection<int> roleIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<UserChangeOutcome> SetActiveAsync(int userId, bool isActive, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<UserChangeOutcome> UnlockAsync(int userId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<UserChangeOutcome> SetTitleAsync(int userId, string? title, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeAuditQueries : IAuditQueries
    {
        public int Calls { get; private set; }

        public ChangeFilter? LastChanges { get; private set; }

        public AccessFilter? LastAccess { get; private set; }

        public Task<AuditPage<ChangeEntry>> ListChangesAsync(ChangeFilter filter, CancellationToken cancellationToken)
        {
            Calls++;
            LastChanges = filter;
            var changes = JsonDocument.Parse("""{"RoleId": {"new": 3}, "UserId": {"new": 2}}""").RootElement;
            return Task.FromResult(new AuditPage<ChangeEntry>(
                [new ChangeEntry(100, DateTimeOffset.UnixEpoch, 1, "Admin", "Insert", "UserRoles", 7, changes, null)],
                NextBefore: 99));
        }

        public string? LastSearch { get; private set; }

        public Task<IReadOnlyList<PersonMatch>> FindPeopleAsync(string search, CancellationToken cancellationToken)
        {
            Calls++;
            LastSearch = search;
            return Task.FromResult<IReadOnlyList<PersonMatch>>(
            [
                new PersonMatch(SubjectTypes.User, 2, "Ana Reyes", "ana@demo.example"),
                new PersonMatch(SubjectTypes.CrewMember, CrewShown, "Dela Cruz, Mark", "CRW-00042"),
            ]);
        }

        public Task<AuditPage<AccessEntryView>> ListAccessAsync(AccessFilter filter, CancellationToken cancellationToken)
        {
            Calls++;
            LastAccess = filter;
            return Task.FromResult(new AuditPage<AccessEntryView>(
                [new AccessEntryView(5, DateTimeOffset.UnixEpoch, 1, "Admin", AccessEvents.DashboardViewed, "CrewMember", [CrewShown], null, "127.0.0.1", null,
                    [new SubjectName(CrewShown, "Dela Cruz, Mark (CRW-00042)")])],
                NextBefore: null));
        }
    }
}
