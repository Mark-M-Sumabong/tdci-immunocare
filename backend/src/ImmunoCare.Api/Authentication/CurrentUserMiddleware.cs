using System.Globalization;
using ImmunoCare.Infrastructure.Context;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace ImmunoCare.Api.Authentication;

/// <summary>
/// Copies the signed-in user and their client from the validated access token into the
/// request context. From here on, every query sees only that client's data, and saves record the
/// user in the audit fields. Requests without a valid token have no user and no client.
/// </summary>
internal sealed class CurrentUserMiddleware(RequestDelegate next)
{
    public Task InvokeAsync(HttpContext context, RequestContext requestContext)
    {
        // For the access log. Behind a load balancer, forwarded headers (Module 9) make this the client's address.
        requestContext.SetIpAddress(context.Connection.RemoteIpAddress?.ToString());

        var user = context.User;
        if (user.Identity?.IsAuthenticated == true
            && int.TryParse(user.FindFirst(Claims.Subject)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var userId)
            && int.TryParse(user.FindFirst(ImmunoCareClaims.Client)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var clientId))
        {
            requestContext.SetUser(userId);
            requestContext.SetClient(clientId);
        }

        return next(context);
    }
}
