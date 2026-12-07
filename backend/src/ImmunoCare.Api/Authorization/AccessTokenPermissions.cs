using ImmunoCare.Api.Authentication;
using ImmunoCare.Application.Abstractions;

namespace ImmunoCare.Api.Authorization;

/// <summary>
/// The signed-in user's permissions, as their access token carries them: the same claims
/// <see cref="RequirePermissionAttribute"/> checks. Without a request or a user, nothing is granted (fails closed).
/// </summary>
internal sealed class AccessTokenPermissions(IHttpContextAccessor httpContextAccessor) : ICurrentPermissions
{
    public bool Has(string permission) =>
        httpContextAccessor.HttpContext?.User is { } user
        && user.HasClaim(c => c.Type == ImmunoCareClaims.Client)
        && user.HasClaim(ImmunoCareClaims.Permission, permission);
}
