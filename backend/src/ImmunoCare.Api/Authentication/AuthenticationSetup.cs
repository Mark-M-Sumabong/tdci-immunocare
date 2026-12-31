using System.Security.Cryptography.X509Certificates;
using ImmunoCare.Infrastructure.Persistence;
using System.Threading.RateLimiting;
using ImmunoCare.Api.Authorization;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using OpenIddict.Validation.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace ImmunoCare.Api.Authentication;

/// <summary>
/// ImmunoCare's own login, built on the OpenID Connect standard (OpenIddict):
/// <list type="number">
/// <item>The frontend posts email and password to <c>/api/auth/login</c>; success sets an 8-hour sign-in cookie
/// that scripts cannot read.</item>
/// <item>The frontend runs the standard authorization-code flow with PKCE (<c>/connect/authorize</c>,
/// <c>/connect/token</c>) and receives a 15-minute access token (JWT) and an 8-hour refresh token.</item>
/// <item>Every API call carries the access token; the API trusts nothing else.</item>
/// </list>
/// Because steps 2 and 3 are plain OIDC, the API and frontend can later accept Microsoft Entra ID or
/// Amazon Cognito tokens with configuration changes instead of a rewrite.
/// </summary>
public static class AuthenticationSetup
{
    public const string LoginRateLimit = "login";
    public const string TokenRateLimit = "token";

    /// <summary>Password attempts per minute from one network address.</summary>
    public const int LoginAttemptsPerMinute = 20;

    /// <summary>Token requests (sign-in completions and refreshes) per minute from one network address.</summary>
    public const int TokenRequestsPerMinute = 60;

    public static void AddImmunoCareAuthentication(this WebApplicationBuilder builder)
    {
        var settings = builder.Configuration.GetSection(AuthenticationSettings.SectionName).Get<AuthenticationSettings>() ?? new();
        var services = builder.Services;
        services.Configure<AuthenticationSettings>(builder.Configuration.GetSection(AuthenticationSettings.SectionName));

        services.AddAuthentication(options =>
            {
                // API requests are authenticated by access token only.
                options.DefaultScheme = OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme;
            })
            .AddCookie(LoginSession.Scheme, options =>
            {
                // Used only between the login form and the authorization endpoint; never accepted by the API.
                options.Cookie.Name = LoginSession.CookieName;
                options.Cookie.HttpOnly = true;
                options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
                options.Cookie.SameSite = SameSiteMode.Lax;
                options.ExpireTimeSpan = TimeSpan.FromHours(8);
                options.SlidingExpiration = false;
                options.Events.OnRedirectToLogin = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                    return Task.CompletedTask;
                };
                options.Events.OnRedirectToAccessDenied = context =>
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return Task.CompletedTask;
                };
            });

        // The session cookie's keys: in the database, shared by every instance (environments.md, G2). The API tests have
        // no database; Development keeps them unencrypted in the local database.
        var environment = builder.Environment;
        var keysInDatabase = !environment.IsEnvironment("Testing");
        var encryptKeys = keysInDatabase && !environment.IsDevelopment();
        services.AddImmunoCareDataProtection(
            keysInDatabase, encryptKeys ? LoadCertificate(settings.EncryptionCertificate, "EncryptionCertificate") : null);

        services.AddOpenIddict()
            .AddServer(options =>
            {
                options.SetAuthorizationEndpointUris(EndpointUris(settings, "connect/authorize"))
                    .SetTokenEndpointUris(EndpointUris(settings, "connect/token"))
                    .SetEndSessionEndpointUris(EndpointUris(settings, "connect/endsession"))
                    .SetJsonWebKeySetEndpointUris(EndpointUris(settings, ".well-known/jwks"));

                options.AllowAuthorizationCodeFlow()
                    .RequireProofKeyForCodeExchange()
                    .AllowRefreshTokenFlow();
                // PKCE with SHA-256 only; "plain" would offer no protection against a stolen code.
                options.Configure(server => server.CodeChallengeMethods.Remove(CodeChallengeMethods.Plain));

                options.RegisterScopes(Scopes.OpenId, Scopes.Profile, Scopes.Email, Scopes.OfflineAccess);

                options.SetAuthorizationCodeLifetime(TimeSpan.FromMinutes(2))
                    .SetAccessTokenLifetime(TimeSpan.FromMinutes(15))
                    .SetIdentityTokenLifetime(TimeSpan.FromMinutes(15))
                    .SetRefreshTokenLifetime(TimeSpan.FromHours(8));
                // One working shift: each new refresh token keeps the first one's expiry, so an open tab
                // cannot extend the session forever; after 8 hours the user signs in again.
                options.DisableSlidingRefreshTokenExpiration();

                if (!string.IsNullOrWhiteSpace(settings.Issuer))
                {
                    options.SetIssuer(new Uri(settings.Issuer, UriKind.Absolute));
                }

                // Access tokens are signed, standard JWTs (not encrypted), like Entra ID and Cognito tokens.
                options.DisableAccessTokenEncryption();
                AddKeys(options, builder.Environment, settings);

                options.UseAspNetCore()
                    .EnableAuthorizationEndpointPassthrough()
                    .EnableTokenEndpointPassthrough()
                    .EnableEndSessionEndpointPassthrough();
            })
            .AddValidation(options =>
            {
                options.UseLocalServer();
                options.AddAudiences(ImmunoCareClaims.ApiAudience);
                options.UseAspNetCore();
            });

        services.AddAuthorization(options =>
        {
            // Secure by default: every endpoint needs a signed-in user with a client, unless it is
            // explicitly marked [AllowAnonymous] (health probes, login, the OIDC endpoints, the app's files).
            options.FallbackPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .RequireClaim(ImmunoCareClaims.Client)
                .Build();
        });
        // [RequirePermission(...)] on top of that: the access token must carry the permission.
        services.AddSingleton<IAuthorizationHandler, PermissionHandler>();
        services.AddSingleton<IAuthorizationHandler, AnyPermissionHandler>();
        services.AddSingleton<IAuthorizationHandler, ClientHandler>();
        // Every 403 to a signed-in user is recorded in the access log (access.denied).
        services.AddSingleton<IAuthorizationMiddlewareResultHandler, DenialLogging>();
        services.AddScoped<ISessionRevocation, SessionRevocation>();

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            // Per network address, with separate budgets so routine token refreshes never use up
            // password attempts. Generous enough for an office behind one shared address; account
            // lockout (5 wrong passwords) stops guessing against one account from many addresses.
            options.AddPolicy(LoginRateLimit, context => PerAddress(context, LoginAttemptsPerMinute));
            options.AddPolicy(TokenRateLimit, context => PerAddress(context, TokenRequestsPerMinute));
            options.OnRejected = (context, _) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString();
                }

                return ValueTask.CompletedTask;
            };
        });
    }

    public static void UseImmunoCareAuthentication(this WebApplication app)
    {
        app.UseRateLimiter();
        app.UseAuthentication();
        app.UseMiddleware<CurrentUserMiddleware>();
        app.UseAuthorization();
    }

    /// <summary>
    /// An endpoint's addresses. Requests are matched by the relative path. With a configured issuer (the
    /// public address), the absolute address under it is listed first, so that is what discovery advertises
    /// even when the API is reached through a proxy (the Vite dev server, a load balancer) at another address.
    /// </summary>
    private static Uri[] EndpointUris(AuthenticationSettings settings, string path)
    {
        var relative = new Uri(path, UriKind.Relative);
        if (string.IsNullOrWhiteSpace(settings.Issuer))
        {
            return [relative];
        }

        // "https://host/app" and "https://host/app/" both mean the folder, so paths are added below it.
        var issuer = new Uri(settings.Issuer.EndsWith('/') ? settings.Issuer : settings.Issuer + "/", UriKind.Absolute);
        return [new Uri(issuer, path), relative];
    }

    private static RateLimitPartition<string> PerAddress(HttpContext context, int permitsPerMinute) =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = permitsPerMinute, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 });

    private static void AddKeys(OpenIddictServerBuilder options, IWebHostEnvironment environment, AuthenticationSettings settings)
    {
        if (environment.IsEnvironment("Testing"))
        {
            options.AddEphemeralEncryptionKey().AddEphemeralSigningKey();
        }
        else if (environment.IsDevelopment())
        {
            // Self-signed certificates kept in the developer's certificate store, so tokens survive restarts.
            options.AddDevelopmentEncryptionCertificate().AddDevelopmentSigningCertificate();
        }
        else
        {
            // Staging and production: certificates from the secret store (AWS Secrets Manager, Azure Key Vault).
            options.AddSigningCertificate(LoadCertificate(settings.SigningCertificate, "SigningCertificate"))
                .AddEncryptionCertificate(LoadCertificate(settings.EncryptionCertificate, "EncryptionCertificate"));
        }
    }

    private static X509Certificate2 LoadCertificate(CertificateSettings certificate, string name)
    {
        if (string.IsNullOrWhiteSpace(certificate.Base64))
        {
            throw new InvalidOperationException(
                $"'{AuthenticationSettings.SectionName}:{name}:Base64' is not configured. Outside Development, " +
                "token signing and encryption certificates must come from the secret store.");
        }

        return X509CertificateLoader.LoadPkcs12(
            Convert.FromBase64String(certificate.Base64),
            certificate.Password,
            X509KeyStorageFlags.EphemeralKeySet);
    }
}

/// <summary>The cookie that proves a password sign-in to the authorization endpoint (one working shift).</summary>
internal static class LoginSession
{
    public const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;
    public const string CookieName = "ImmunoCare.Login";
}
