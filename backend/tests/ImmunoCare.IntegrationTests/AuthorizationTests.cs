using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Api.Authentication;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>Module 11a: permissions on every endpoint, and user administration within the own client.</summary>
public sealed class AuthorizationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const int AdminId = 1;
    private const int OtherUserId = 2;

    private readonly FakeAdministration administration = new();
    private readonly FakeSessions sessions = new();

    private HttpClient CreateClient() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            {
                services.AddScoped<IUserAdministration>(_ => administration);
                services.AddScoped<ISessionRevocation>(_ => sessions);
            }))
            .CreateClient();

    private HttpClient Administrator() => CreateClient().SignedInAs(AdminId, 1, Permissions.DashboardView, Permissions.UsersManage);

    [Fact]
    public async Task Dashboard_WithoutItsPermission_IsForbidden()
    {
        using var client = CreateClient().SignedInAs(7, 1, Permissions.ReportsView);

        var response = await client.GetAsync("/api/dashboard");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Theory]
    [InlineData("GET", "/api/users")]
    [InlineData("GET", "/api/roles")]
    [InlineData("GET", "/api/permissions")]
    [InlineData("PUT", "/api/users/2/roles")]
    [InlineData("PUT", "/api/users/2/active")]
    [InlineData("POST", "/api/users/2/unlock")]
    public async Task Administration_WithoutUsersManage_IsForbiddenAndChangesNothing(string method, string path)
    {
        using var client = CreateClient().SignedInAs(7, 1, Permissions.DashboardView, Permissions.ReportsView);
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (method == "PUT")
        {
            request.Content = JsonContent.Create(new { roleIds = new[] { 1 }, isActive = false });
        }

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, administration.Calls);
    }

    [Fact]
    public async Task Administration_WithUsersManageButNoClient_IsForbidden()
    {
        using var client = CreateClient().SignedInAs(AdminId, null, Permissions.UsersManage);

        var response = await client.GetAsync("/api/users");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Users_ListsTheClientsUsersWithRoles()
    {
        using var client = Administrator();

        var users = await client.GetFromJsonAsync<JsonElement>("/api/users");

        var user = users[0];
        Assert.Equal("ana@demo.example", user.GetProperty("email").GetString());
        Assert.Equal("Viewer", user.GetProperty("roles")[0].GetProperty("name").GetString());
        Assert.False(user.TryGetProperty("passwordHash", out _));
    }

    [Fact]
    public async Task Permissions_ListsEveryPermissionWithItsModule()
    {
        using var client = Administrator();

        var permissions = await client.GetFromJsonAsync<JsonElement>("/api/permissions");

        Assert.Equal(Permissions.All.Count, permissions.GetArrayLength());
        Assert.Equal("dashboard.view", permissions[0].GetProperty("code").GetString());
        Assert.Equal("Dashboard", permissions[0].GetProperty("module").GetString());
    }

    [Theory]
    [InlineData(UserChangeOutcome.Done, HttpStatusCode.NoContent)]
    [InlineData(UserChangeOutcome.UserNotFound, HttpStatusCode.NotFound)]
    [InlineData(UserChangeOutcome.RoleNotFound, HttpStatusCode.BadRequest)]
    [InlineData(UserChangeOutcome.LastAdministrator, HttpStatusCode.Conflict)]
    public async Task SetRoles_AnswersEachOutcome(UserChangeOutcome outcome, HttpStatusCode expected)
    {
        administration.Outcome = outcome;
        using var client = Administrator();

        var response = await client.PutAsJsonAsync("/api/users/2/roles", new { roleIds = new[] { 3, 4 } });

        Assert.Equal(expected, response.StatusCode);
        Assert.Equal(OtherUserId, administration.LastUserId);
        Assert.Equal([3, 4], administration.LastRoleIds!);
        if (expected != HttpStatusCode.NoContent)
        {
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        }
    }

    [Fact]
    public async Task SetRoles_WithoutBody_IsBadRequest()
    {
        using var client = Administrator();

        var response = await client.PutAsJsonAsync("/api/users/2/roles", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(0, administration.Calls);
    }

    [Fact]
    public async Task Deactivate_EndsAllOfTheUsersSessions()
    {
        using var client = Administrator();

        var response = await client.PutAsJsonAsync("/api/users/2/active", new { isActive = false });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal([OtherUserId], sessions.Revoked);
    }

    [Theory]
    [InlineData(UserChangeOutcome.OwnAccount)]
    [InlineData(UserChangeOutcome.LastAdministrator)]
    public async Task Deactivate_WhenRefused_IsConflictAndEndsNoSession(UserChangeOutcome outcome)
    {
        administration.Outcome = outcome;
        using var client = Administrator();

        var response = await client.PutAsJsonAsync("/api/users/2/active", new { isActive = false });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Empty(sessions.Revoked);
    }

    [Fact]
    public async Task Reactivate_EndsNoSession()
    {
        using var client = Administrator();

        var response = await client.PutAsJsonAsync("/api/users/2/active", new { isActive = true });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(sessions.Revoked);
    }

    [Fact]
    public async Task ATitle_IsSetByAnAdministrator_AndNotTooLong()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Administrator().PutAsJsonAsync($"/api/users/{OtherUserId}/title", new { title = "Company Medical Officer" })).StatusCode);
        Assert.Equal((OtherUserId, "Company Medical Officer"), (administration.LastUserId, administration.LastTitle));
        Assert.Equal(HttpStatusCode.BadRequest, (await Administrator().PutAsJsonAsync($"/api/users/{OtherUserId}/title", new { title = new string('x', 101) })).StatusCode);
        Assert.Equal(1, administration.Calls);
    }

    /// <summary>
    /// Every API endpoint needs a permission, except this reviewed list (each still needs a signed-in user).
    /// A new endpoint without [RequirePermission] fails this test until it gets one or is added here on purpose.
    /// </summary>
    [Fact]
    public void EveryApiEndpoint_RequiresAPermission_ExceptReviewedOnes()
    {
        var withoutPermission = factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.RoutePattern.RawText!.TrimStart('/').StartsWith("api/", StringComparison.Ordinal))
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is null)
            .Where(endpoint => !endpoint.Metadata.OfType<RequirePermissionAttribute>().Any())
            // Or one of several, where each of them opens a part of it (the header bell).
            .Where(endpoint => !endpoint.Metadata.OfType<RequireAnyPermissionAttribute>().Any(any => any.Permissions.Count > 0))
            .Select(endpoint => endpoint.RoutePattern.RawText!.TrimStart('/'))
            .Distinct()
            .Order()
            .ToList();

        // "Who am I" must work for every signed-in user, whatever their roles.
        Assert.Equal(["api/auth/me"], withoutPermission);
    }

    private sealed class FakeAdministration : IUserAdministration
    {
        public UserChangeOutcome Outcome { get; set; } = UserChangeOutcome.Done;

        public int Calls { get; private set; }

        public int? LastUserId { get; private set; }

        public int[]? LastRoleIds { get; private set; }

        public string? LastTitle { get; private set; }

        public Task<IReadOnlyList<UserSummary>> ListUsersAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<UserSummary>>(
            [
                new UserSummary(OtherUserId, "ana@demo.example", "Ana Santos", true, false, null, [new RoleReference(4, SystemRoles.Viewer, "Viewer")]),
            ]);
        }

        public Task<IReadOnlyList<RoleSummary>> ListRolesAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<RoleSummary>>([]);
        }

        public Task<UserChangeOutcome> SetRolesAsync(int userId, IReadOnlyCollection<int> roleIds, CancellationToken cancellationToken)
        {
            Calls++;
            (LastUserId, LastRoleIds) = (userId, roleIds.ToArray());
            return Task.FromResult(Outcome);
        }

        public Task<UserChangeOutcome> SetActiveAsync(int userId, bool isActive, CancellationToken cancellationToken)
        {
            Calls++;
            LastUserId = userId;
            return Task.FromResult(Outcome);
        }

        public Task<UserChangeOutcome> SetTitleAsync(int userId, string? title, CancellationToken cancellationToken)
        {
            Calls++;
            (LastUserId, LastTitle) = (userId, title);
            return Task.FromResult(Outcome);
        }

        public Task<UserChangeOutcome> UnlockAsync(int userId, CancellationToken cancellationToken)
        {
            Calls++;
            LastUserId = userId;
            return Task.FromResult(Outcome);
        }
    }

    private sealed class FakeSessions : ISessionRevocation
    {
        public List<int> Revoked { get; } = [];

        public Task RevokeAllAsync(int userId, CancellationToken cancellationToken)
        {
            Revoked.Add(userId);
            return Task.CompletedTask;
        }
    }
}
