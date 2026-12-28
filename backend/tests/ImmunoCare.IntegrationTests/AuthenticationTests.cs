using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Api.Authentication;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OpenIddict.Server;

namespace ImmunoCare.IntegrationTests;

/// <summary>Module 10a: password sign-in, the OIDC server, and secure-by-default endpoints.</summary>
public sealed class AuthenticationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string GoodPassword = "correct horse battery staple";

    private static readonly AuthenticatedUser Alice = new(
        7, 1, "Demo Maritime Services (fictional)", "alice@demo.example", "Alice Reyes", ["Viewer"], [Permissions.DashboardView, Permissions.ReportsView]);

    private HttpClient CreateClient() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
                services.AddScoped<IUserAccounts, FakeUserAccounts>()))
            .CreateClient();

    [Fact]
    public async Task Login_WithCorrectPassword_SetsProtectedSignInCookie()
    {
        using var client = CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new { email = Alice.Email, password = GoodPassword });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"), c => c.StartsWith("ImmunoCare.Login=", StringComparison.Ordinal));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("alice@demo.example", "wrong password!!")]
    [InlineData("nobody@demo.example", GoodPassword)]
    public async Task Login_Failure_IsTheSameGenericAnswer(string email, string password)
    {
        using var client = CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Sign-in failed", json.RootElement.GetProperty("title").GetString());
        Assert.Equal(
            "The email or password is incorrect, or the account is temporarily locked.",
            json.RootElement.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task Login_WithMissingFields_IsBadRequest()
    {
        using var client = CreateClient();

        var response = await client.PostAsJsonAsync("/api/auth/login", new { email = Alice.Email });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Login_IsRateLimitedPerMinute()
    {
        using var client = CreateClient();
        const int limit = AuthenticationSetup.LoginAttemptsPerMinute;

        var statuses = new List<HttpStatusCode>();
        for (var attempt = 0; attempt <= limit; attempt++)
        {
            var response = await client.PostAsJsonAsync("/api/auth/login", new { email = Alice.Email, password = "wrong password!!" });
            statuses.Add(response.StatusCode);
        }

        Assert.All(statuses.Take(limit), status => Assert.Equal(HttpStatusCode.Unauthorized, status));
        Assert.Equal(HttpStatusCode.TooManyRequests, statuses[limit]);
    }

    [Fact]
    public async Task TokenRequests_DoNotUseUpPasswordAttempts()
    {
        using var client = CreateClient();
        for (var i = 0; i < AuthenticationSetup.LoginAttemptsPerMinute; i++)
        {
            await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "password" }));
        }

        var login = await client.PostAsJsonAsync("/api/auth/login", new { email = Alice.Email, password = GoodPassword });

        Assert.Equal(HttpStatusCode.NoContent, login.StatusCode);
    }

    [Fact]
    public async Task SignInCookie_IsNotAcceptedByTheApi()
    {
        using var client = CreateClient();
        await client.PostAsJsonAsync("/api/auth/login", new { email = Alice.Email, password = GoodPassword });

        // The cookie only proves the password to the authorization endpoint; API calls need an access token.
        var response = await client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task Me_ReturnsTheSignedInUser()
    {
        using var client = CreateClient().SignedInAs(Alice.UserId, Alice.ClientId, [.. Alice.Permissions]);

        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");

        Assert.Equal(Alice.UserId, me.GetProperty("userId").GetInt32());
        Assert.Equal("Alice Reyes", me.GetProperty("displayName").GetString());
        Assert.Equal("Demo Maritime Services (fictional)", me.GetProperty("clientName").GetString());
        Assert.Equal(["Viewer"], Strings(me, "roles"));
        Assert.Equal([Permissions.DashboardView, Permissions.ReportsView], Strings(me, "permissions"));
        Assert.False(me.GetProperty("inTeam").GetBoolean());
    }

    [Fact]
    public async Task Me_ShowsThePermissionsOfTheAccessToken()
    {
        // The token is what the API enforces; a role change shows here once the token is refreshed.
        using var client = CreateClient().SignedInAs(Alice.UserId, Alice.ClientId, Permissions.DashboardView);

        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");

        Assert.Equal([Permissions.DashboardView], Strings(me, "permissions"));
    }

    [Fact]
    public async Task Discovery_AdvertisesCodeFlowWithPkceOnly()
    {
        using var client = CreateClient();

        var discovery = await client.GetFromJsonAsync<JsonElement>("/.well-known/openid-configuration");

        Assert.EndsWith("/connect/authorize", discovery.GetProperty("authorization_endpoint").GetString());
        Assert.EndsWith("/connect/token", discovery.GetProperty("token_endpoint").GetString());
        Assert.EndsWith("/connect/endsession", discovery.GetProperty("end_session_endpoint").GetString());
        Assert.Equal(["code"], Strings(discovery, "response_types_supported"));
        Assert.Equal(["authorization_code", "refresh_token"], Strings(discovery, "grant_types_supported").Order());
        Assert.Contains("S256", Strings(discovery, "code_challenge_methods_supported"));
        Assert.DoesNotContain("plain", Strings(discovery, "code_challenge_methods_supported"));
    }

    [Fact]
    public async Task Discovery_WithPublicAddress_AdvertisesEndpointsThere()
    {
        // As behind the Vite dev proxy or a load balancer: the API is reached at another address.
        using var client = factory.WithWebHostBuilder(builder =>
                builder.UseSetting("Authentication:Issuer", "https://immunocare.example.com"))
            .CreateClient();

        var discovery = await client.GetFromJsonAsync<JsonElement>("/.well-known/openid-configuration");

        Assert.Equal("https://immunocare.example.com/", discovery.GetProperty("issuer").GetString());
        Assert.Equal("https://immunocare.example.com/connect/authorize", discovery.GetProperty("authorization_endpoint").GetString());
        Assert.Equal("https://immunocare.example.com/connect/token", discovery.GetProperty("token_endpoint").GetString());
        Assert.Equal("https://immunocare.example.com/connect/endsession", discovery.GetProperty("end_session_endpoint").GetString());
        Assert.Equal("https://immunocare.example.com/.well-known/jwks", discovery.GetProperty("jwks_uri").GetString());
    }

    [Fact]
    public async Task Token_WithPasswordGrant_IsRejected()
    {
        using var client = CreateClient();

        var response = await client.PostAsync("/connect/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["grant_type"] = "password",
            ["username"] = Alice.Email,
            ["password"] = GoodPassword,
            ["client_id"] = "immunocare-spa",
        }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("unsupported_grant_type", (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public void Session_EndsAfterOneShift_EvenWhenRefreshedContinuously()
    {
        var server = factory.Services.GetRequiredService<IOptionsMonitor<OpenIddictServerOptions>>().CurrentValue;

        Assert.Equal(TimeSpan.FromHours(8), server.RefreshTokenLifetime);
        // Without this, every refresh would push the expiry 8 hours further and an open tab would never sign out.
        Assert.True(server.DisableSlidingRefreshTokenExpiration);
    }

    /// <summary>
    /// Secure by default: every endpoint needs an access token, except this reviewed list.
    /// A new endpoint marked [AllowAnonymous] fails this test until it is added here on purpose.
    /// </summary>
    [Fact]
    public void OnlyReviewedEndpointsAllowAnonymousAccess()
    {
        var anonymous = factory.Services.GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(endpoint => endpoint.RoutePattern.RawText!.TrimStart('/'))
            .Distinct()
            .Order()
            .ToList();

        // openapi/{documentName}.json: Development and Testing only (OpenApiSetup.IsMapped, platform-hardening.md §3 item 3).
        Assert.Equal(
            ["api/auth/login", "api/health", "connect/authorize", "connect/endsession", "connect/token", "health/live", "health/ready",
             "openapi/{documentName}.json"],
            anonymous);
    }

    private static List<string> Strings(JsonElement element, string property) =>
        element.GetProperty(property).EnumerateArray().Select(e => e.GetString()!).ToList();

    private sealed class FakeUserAccounts : IUserAccounts
    {
        public Task<AuthenticatedUser?> ValidateCredentialsAsync(string email, string password, CancellationToken cancellationToken) =>
            Task.FromResult(email == Alice.Email && password == GoodPassword ? Alice : null);

        public Task<AuthenticatedUser?> FindActiveAsync(int userId, CancellationToken cancellationToken) =>
            Task.FromResult(userId == Alice.UserId ? Alice : null);

        public Task<CreateUserResult> CreateAsync(NewUser user, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
