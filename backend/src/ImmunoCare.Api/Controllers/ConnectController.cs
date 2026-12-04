using System.Collections.Immutable;
using System.Globalization;
using System.Security.Claims;
using ImmunoCare.Api.Authentication;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authentication;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// The OpenID Connect endpoints. OpenIddict has already validated each request (client, redirect
/// address, PKCE, scopes) before these actions run; they only decide who the user is.
/// </summary>
[AllowAnonymous]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class ConnectController(IUserAccounts users, IOptions<AuthenticationSettings> settings) : ControllerBase
{
    private const string ServerScheme = OpenIddictServerAspNetCoreDefaults.AuthenticationScheme;

    [HttpGet("~/connect/authorize")]
    [HttpPost("~/connect/authorize")]
    public async Task<IActionResult> Authorize(CancellationToken cancellationToken)
    {
        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");

        var session = await HttpContext.AuthenticateAsync(LoginSession.Scheme);
        var user = session.Succeeded && TryGetUserId(session.Principal, out var userId)
            ? await users.FindActiveAsync(userId, cancellationToken)
            : null;

        if (user is null)
        {
            if (session.Succeeded)
            {
                // Signed in, but the account has since been deactivated.
                await HttpContext.SignOutAsync(LoginSession.Scheme);
            }

            if (request.HasPromptValue(PromptValues.None))
            {
                return Forbid(ErrorProperties(Errors.LoginRequired, "The user is not signed in."), ServerScheme);
            }

            // Show the frontend's sign-in page; after signing in it returns to this same request.
            var returnUrl = Request.PathBase + Request.Path + QueryString.Create(
                Request.HasFormContentType ? Request.Form : Request.Query);
            return Redirect($"{settings.Value.LoginPath}?returnUrl={Uri.EscapeDataString(returnUrl)}");
        }

        return SignIn(CreatePrincipal(user, request.GetScopes()), ServerScheme);
    }

    [HttpPost("~/connect/token")]
    [EnableRateLimiting(AuthenticationSetup.TokenRateLimit)]
    public async Task<IActionResult> Token(CancellationToken cancellationToken)
    {
        var request = HttpContext.GetOpenIddictServerRequest()
            ?? throw new InvalidOperationException("The OpenID Connect request cannot be retrieved.");
        if (!request.IsAuthorizationCodeGrantType() && !request.IsRefreshTokenGrantType())
        {
            return Forbid(ErrorProperties(Errors.UnsupportedGrantType, "The grant type is not supported."), ServerScheme);
        }

        // The code or refresh token was already validated; check the account is still allowed in,
        // and rebuild the claims so name changes and deactivation take effect at the next refresh.
        var granted = await HttpContext.AuthenticateAsync(ServerScheme);
        var user = TryGetUserId(granted.Principal, out var userId)
            ? await users.FindActiveAsync(userId, cancellationToken)
            : null;
        if (user is null)
        {
            return Forbid(ErrorProperties(Errors.InvalidGrant, "The account is no longer active."), ServerScheme);
        }

        return SignIn(CreatePrincipal(user, granted.Principal!.GetScopes()), ServerScheme);
    }

    [HttpGet("~/connect/endsession")]
    [HttpPost("~/connect/endsession")]
    public async Task<IActionResult> EndSession(
        [FromServices] IOpenIddictTokenManager tokens,
        [FromServices] IOpenIddictAuthorizationManager authorizations,
        [FromServices] IAccessLog accessLog,
        CancellationToken cancellationToken)
    {
        // Who is signing out: from the ID token the app sends (id_token_hint, validated by OpenIddict),
        // or else from this browser's sign-in cookie.
        var hint = await HttpContext.AuthenticateAsync(ServerScheme);
        var session = await HttpContext.AuthenticateAsync(LoginSession.Scheme);
        var subject = hint.Principal?.GetClaim(Claims.Subject) ?? session.Principal?.GetClaim(Claims.Subject);

        if (subject is not null)
        {
            // Revoke every refresh token of the user, so tabs or devices still open cannot renew their
            // access tokens: a shared computer is safe once anyone signs out. Their current access token
            // (15 minutes at most) is the only thing left.
            await tokens.RevokeBySubjectAsync(subject, cancellationToken);
            await authorizations.RevokeBySubjectAsync(subject, cancellationToken);

            if (int.TryParse(subject, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
            {
                // The client comes from the ID token; without one, the access log takes the user's own client.
                int? clientId = int.TryParse(hint.Principal?.GetClaim(ImmunoCareClaims.Client), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                    ? id
                    : null;
                await accessLog.RecordAsync(new AccessEntry(AccessEvents.SignedOut, userId, clientId), cancellationToken);
            }
        }

        await HttpContext.SignOutAsync(LoginSession.Scheme);
        // OpenIddict redirects to the validated post_logout_redirect_uri, or to "/" without one.
        return SignOut(new AuthenticationProperties { RedirectUri = "/" }, ServerScheme);
    }

    private static ClaimsPrincipal CreatePrincipal(AuthenticatedUser user, ImmutableArray<string> scopes)
    {
        var identity = new ClaimsIdentity(ServerScheme, Claims.Name, Claims.Role);
        identity.SetClaim(Claims.Subject, user.UserId.ToString(CultureInfo.InvariantCulture))
            .SetClaim(Claims.Name, user.DisplayName)
            .SetClaim(Claims.Email, user.Email)
            .SetClaim(ImmunoCareClaims.Client, user.ClientId.ToString(CultureInfo.InvariantCulture))
            .SetClaims(ImmunoCareClaims.Permission, [.. user.Permissions]);
        identity.SetScopes(scopes);
        identity.SetResources(ImmunoCareClaims.ApiAudience);
        identity.SetDestinations(claim => claim.Type switch
        {
            Claims.Name when identity.HasScope(Scopes.Profile) => [Destinations.AccessToken, Destinations.IdentityToken],
            Claims.Email when identity.HasScope(Scopes.Email) => [Destinations.AccessToken, Destinations.IdentityToken],
            ImmunoCareClaims.Client => [Destinations.AccessToken, Destinations.IdentityToken],
            // Permissions (like everything else not listed) go only into the access token, which only the API reads.
            _ => [Destinations.AccessToken],
        });
        return new ClaimsPrincipal(identity);
    }

    private static bool TryGetUserId(ClaimsPrincipal? principal, out int userId) =>
        int.TryParse(principal?.FindFirst(Claims.Subject)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out userId);

    private static AuthenticationProperties ErrorProperties(string error, string description) =>
        new(new Dictionary<string, string?>
        {
            [OpenIddictServerAspNetCoreConstants.Properties.Error] = error,
            [OpenIddictServerAspNetCoreConstants.Properties.ErrorDescription] = description,
        });
}
