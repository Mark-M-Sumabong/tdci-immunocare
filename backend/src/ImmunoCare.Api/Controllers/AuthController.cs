using System.Globalization;
using System.Security.Claims;
using ImmunoCare.Api.Authentication;
using ImmunoCare.Api.Contracts;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace ImmunoCare.Api.Controllers;

[ApiController]
[Route("api/auth")]
public sealed class AuthController(IUserAccounts users) : ControllerBase
{
    /// <summary>
    /// Checks email and password and, on success, sets the sign-in cookie. The frontend then runs the
    /// OIDC authorization-code flow to get tokens. Wrong password, unknown email, locked or inactive
    /// account all get the same answer, so the response never reveals whether an account exists.
    /// </summary>
    [HttpPost("login")]
    [AllowAnonymous]
    [EnableRateLimiting(AuthenticationSetup.LoginRateLimit)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Login(LoginRequest request, CancellationToken cancellationToken)
    {
        var user = await users.ValidateCredentialsAsync(request.Email, request.Password, cancellationToken);
        if (user is null)
        {
            return Problem(
                title: "Sign-in failed",
                detail: "The email or password is incorrect, or the account is temporarily locked.",
                statusCode: StatusCodes.Status401Unauthorized);
        }

        var identity = new ClaimsIdentity(
            [new Claim(Claims.Subject, user.UserId.ToString(CultureInfo.InvariantCulture))],
            LoginSession.Scheme);
        await HttpContext.SignInAsync(LoginSession.Scheme, new ClaimsPrincipal(identity));
        return NoContent();
    }

    /// <summary>The signed-in user (from the access token), for the top bar.</summary>
    [HttpGet("me")]
    public async Task<ActionResult<CurrentUserResponse>> Me([FromServices] ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        var user = currentUser.UserId is { } id ? await users.FindActiveAsync(id, cancellationToken) : null;
        if (user is null)
        {
            return Problem(title: "Account not active", statusCode: StatusCodes.Status401Unauthorized);
        }

        // Permissions from the access token (what the API enforces now), roles from the database (for display).
        var permissions = User.FindAll(ImmunoCareClaims.Permission).Select(c => c.Value).Distinct().Order(StringComparer.Ordinal).ToList();
        return new CurrentUserResponse(user.UserId, user.Email, user.DisplayName, user.ClientId, user.ClientName, user.Roles, permissions, user.InTeam);
    }
}
