using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Collections.Concurrent;
using ImmunoCare.Api.Authentication;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Hosts the API in the "Testing" environment so developer User Secrets
/// (loaded only in Development) never leak into test runs.
/// Requests carrying the <see cref="TestUser.Header"/> header are signed in as that test user;
/// all other requests go through the real access-token validation.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string FrontendOrigin = "http://localhost:5174";

    public ApiFactory()
    {
        // The sign-in cookie is Secure-only, so tests talk HTTPS like a browser would.
        ClientOptions.BaseAddress = new Uri("https://localhost");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Cors:AllowedOrigins:0", FrontendOrigin);
        // Placeholder only: tests resolve persistence services but never open a connection.
        builder.UseSetting("ConnectionStrings:ImmunoCare", "Host=localhost;Database=immunocare_tests;Username=test;Password=test");
        // Step 4: attachment files in memory, never on a disk.
        builder.UseSetting("Attachments:Storage:Provider", "InMemory");
        builder.ConfigureTestServices(services =>
        {
            // No database in tests: access events are kept in memory, where tests can read them.
            services.AddSingleton<RecordingAccessLog>();
            services.AddSingleton<IAccessLog>(sp => sp.GetRequiredService<RecordingAccessLog>());
            // Step 5: no request is submitted unless a test says so, so the draft endpoints' 404s never reach a database.
            services.AddScoped<ISubmissionStore, NoSubmissions>();

            services.AddAuthentication()
                .AddScheme<AuthenticationSchemeOptions, TestUser.Handler>(TestUser.Scheme, _ => { })
                .AddPolicyScheme(TestUser.SelectorScheme, TestUser.SelectorScheme, options => options.ForwardDefaultSelector = context =>
                    context.Request.Headers.ContainsKey(TestUser.Header)
                        ? TestUser.Scheme
                        : OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
            services.PostConfigure<AuthenticationOptions>(options => options.DefaultScheme = TestUser.SelectorScheme);
        });
    }
}

/// <summary>A signed-in user for tests, without a real token.</summary>
public static class TestUser
{
    public const string Header = "X-Test-User";
    public const string Scheme = "Test";
    public const string SelectorScheme = "TestOrAccessToken";

    /// <summary>
    /// Header value: "userId:clientId:permission,permission"; an empty client means a user without a client
    /// claim. The permissions are what the access token would carry (none unless given).
    /// </summary>
    public static HttpClient SignedInAs(this HttpClient client, int userId, int? clientId = 1, params string[] permissions)
    {
        client.DefaultRequestHeaders.Remove(Header);
        client.DefaultRequestHeaders.Add(Header, $"{userId}:{clientId}:{string.Join(",", permissions)}");
        return client;
    }

    internal sealed class Handler(IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder)
        : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
    {
        protected override Task<AuthenticateResult> HandleAuthenticateAsync()
        {
            if (!Request.Headers.TryGetValue(Header, out var value))
            {
                return Task.FromResult(AuthenticateResult.NoResult());
            }

            var parts = value.ToString().Split(':');
            var claims = new List<Claim> { new(Claims.Subject, parts[0]) };
            if (parts.Length > 1 && parts[1].Length > 0)
            {
                claims.Add(new Claim(ImmunoCareClaims.Client, parts[1]));
            }

            if (parts.Length > 2)
            {
                claims.AddRange(parts[2].Split(',', StringSplitOptions.RemoveEmptyEntries)
                    .Select(permission => new Claim(ImmunoCareClaims.Permission, permission)));
            }

            var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, TestUser.Scheme));
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(principal, TestUser.Scheme)));
        }
    }
}

/// <summary>The access log of a test host: entries are kept in memory instead of the database.</summary>
public sealed class RecordingAccessLog : IAccessLog
{
    private readonly ConcurrentQueue<AccessEntry> entries = new();

    public IReadOnlyList<AccessEntry> Entries => [.. entries];

    /// <summary>Set to make every write fail, as when the database is unreachable.</summary>
    public Exception? FailWith { get; set; }

    public Task RecordAsync(AccessEntry entry, CancellationToken cancellationToken)
    {
        if (FailWith is not null)
        {
            throw FailWith;
        }

        entries.Enqueue(entry);
        return Task.CompletedTask;
    }
}

/// <summary>The default submission store of a test host: no request is visible, so no draft is ever "submitted".</summary>
public sealed class NoSubmissions : ISubmissionStore
{
    public Task<SubmissionState?> FindAsync(int requestId, CancellationToken cancellationToken) => Task.FromResult<SubmissionState?>(null);

    public Task<ISubmissionSession?> BeginAsync(int requestId, CancellationToken cancellationToken) => Task.FromResult<ISubmissionSession?>(null);
}
