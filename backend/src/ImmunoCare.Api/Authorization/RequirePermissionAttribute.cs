using ImmunoCare.Api.Authentication;
using Microsoft.AspNetCore.Authorization;

namespace ImmunoCare.Api.Authorization;

/// <summary>
/// Allows the action only to users whose access token carries the permission, e.g.
/// <c>[RequirePermission(Permissions.DashboardView)]</c>. Others get 403. This comes on top of the
/// fallback policy (signed in, with a client), which still applies.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequirePermissionAttribute(string permission) : AuthorizeAttribute, IAuthorizationRequirementData
{
    public string Permission { get; } = permission;

    public IEnumerable<IAuthorizationRequirement> GetRequirements() =>
        [new PermissionRequirement(Permission), ClientRequirement.Instance];
}

public sealed record PermissionRequirement(string Permission) : IAuthorizationRequirement;

/// <summary>A permission only means something within a client, so the client claim is required too.</summary>
public sealed class ClientRequirement : IAuthorizationRequirement
{
    public static readonly ClientRequirement Instance = new();
}

internal sealed class PermissionHandler : AuthorizationHandler<PermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, PermissionRequirement requirement)
    {
        if (context.User.HasClaim(ImmunoCareClaims.Permission, requirement.Permission))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

internal sealed class ClientHandler : AuthorizationHandler<ClientRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, ClientRequirement requirement)
    {
        if (context.User.HasClaim(c => c.Type == ImmunoCareClaims.Client))
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}
