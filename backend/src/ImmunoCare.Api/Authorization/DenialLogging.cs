using System.Globalization;
using ImmunoCare.Application.Auditing;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Authorization.Policy;

namespace ImmunoCare.Api.Authorization;

/// <summary>
/// Records every 403 a signed-in user receives (<see cref="AccessEvents.AccessDenied"/>): the endpoint's route
/// template (no ids or query values) and the permission that was missing. A failed write is logged and the user still
/// gets 403: a refusal shows no data, so it does not need to fail closed. Requests that are not signed in (401) are
/// not recorded here; failed sign-ins have their own events.
/// </summary>
internal sealed class DenialLogging(ILogger<DenialLogging> logger) : IAuthorizationMiddlewareResultHandler
{
    private readonly AuthorizationMiddlewareResultHandler defaultHandler = new();

    public async Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy, PolicyAuthorizationResult authorizeResult)
    {
        if (authorizeResult.Forbidden && context.User.Identity?.IsAuthenticated == true)
        {
            try
            {
                var accessLog = context.RequestServices.GetRequiredService<IAccessLog>();
                await accessLog.RecordAsync(new AccessEntry(AccessEvents.AccessDenied, Detail: Describe(context, authorizeResult)), context.RequestAborted);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                logger.LogError(exception, "Could not record a refused request.");
            }
        }

        await defaultHandler.HandleAsync(next, context, policy, authorizeResult);
    }

    /// <summary>"GET api/users: needs users.manage", or "…: needs a client" when the token has no client.</summary>
    internal static string Describe(HttpContext context, PolicyAuthorizationResult result)
    {
        var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? context.Request.Path.Value ?? "";
        var failed = result.AuthorizationFailure?.FailedRequirements.ToList() ?? [];
        var needs = failed.OfType<PermissionRequirement>().Select(r => r.Permission)
            .Concat(failed.OfType<AnyPermissionRequirement>().Select(r => string.Join(" or ", r.Permissions)))
            .Distinct().Order(StringComparer.Ordinal).ToList();
        if (failed.Any(r => r is ClientRequirement || r is ClaimsAuthorizationRequirement))
        {
            needs.Add("a client");
        }

        var what = needs.Count > 0 ? string.Join(", ", needs) : "access";
        return string.Create(CultureInfo.InvariantCulture, $"{context.Request.Method} {route}: needs {what}");
    }
}
