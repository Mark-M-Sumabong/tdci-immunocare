using ImmunoCare.Application.Abstractions;
using ImmunoCare.Infrastructure.Context;

namespace ImmunoCare.Api;

/// <summary>
/// DEVELOPMENT ONLY, until login exists (Module 10): every API request works in the client whose
/// code is configured in <c>Tenancy:DevelopmentClientCode</c>. Program.cs registers this only in
/// the Development environment; with login, the client comes from the signed-in user instead.
/// </summary>
internal sealed class DevelopmentClientSelectionMiddleware(
    RequestDelegate next,
    IConfiguration configuration,
    ILogger<DevelopmentClientSelectionMiddleware> logger)
{
    public const string ClientCodeSetting = "Tenancy:DevelopmentClientCode";

    public async Task InvokeAsync(HttpContext context, RequestContext requestContext, IClientDirectory clients)
    {
        var code = configuration[ClientCodeSetting];

        // The health check stays independent of the database.
        if (!string.IsNullOrWhiteSpace(code)
            && context.Request.Path.StartsWithSegments("/api")
            && !context.Request.Path.StartsWithSegments("/api/health"))
        {
            var clientId = await clients.FindActiveClientIdAsync(code, context.RequestAborted);
            if (clientId is { } id)
            {
                requestContext.SetClient(id);
            }
            else
            {
                logger.LogWarning("No active client with code {ClientCode}; requests have no client.", code);
            }
        }

        await next(context);
    }
}
