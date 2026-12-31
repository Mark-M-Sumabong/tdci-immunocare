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

/// <summary>
/// Allows the action to users with at least one of the permissions, where several lead to it. The service behind it
/// decides what each of them opens. Use it beside <see cref="RequirePermissionAttribute"/>, which names the module.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true)]
public sealed class RequireAnyPermissionAttribute(params string[] permissions) : AuthorizeAttribute, IAuthorizationRequirementData
{
    public IReadOnlyList<string> Permissions { get; } = permissions;

    public IEnumerable<IAuthorizationRequirement> GetRequirements() =>
        [new AnyPermissionRequirement(Permissions), ClientRequirement.Instance];
}

public sealed record AnyPermissionRequirement(IReadOnlyList<string> Permissions) : IAuthorizationRequirement;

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

internal sealed class AnyPermissionHandler : AuthorizationHandler<AnyPermissionRequirement>
{
    protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, AnyPermissionRequirement requirement)
    {
        if (requirement.Permissions.Any(p => context.User.HasClaim(ImmunoCareClaims.Permission, p)))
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
