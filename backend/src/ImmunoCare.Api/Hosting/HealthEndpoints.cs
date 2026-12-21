using ImmunoCare.Application.Abstractions;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace ImmunoCare.Api.Hosting;

/// <summary>
/// Probes for load balancers and container platforms (AWS ECS/App Runner, Azure App Service/Container Apps):
/// <list type="bullet">
/// <item><c>/health/live</c>: the process is running. Never touches the database, so a database outage
/// does not make the platform restart healthy containers.</item>
/// <item><c>/health/ready</c>: the instance can serve requests (database reachable, and every migration this
/// version needs applied). Traffic is only routed to ready instances.</item>
/// </list>
/// Responses are a plain "Healthy"/"Unhealthy" (503); no internal details are exposed.
/// </summary>
internal static class HealthEndpoints
{
    internal const string ReadyTag = "ready";

    public static void AddImmunoCareHealthChecks(this IServiceCollection services) =>
        services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("database", tags: [ReadyTag]);

    public static void MapImmunoCareHealthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        // Probes come from the platform, which has no user account.
        endpoints.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
        endpoints.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains(ReadyTag) })
            .AllowAnonymous();
    }

    private sealed class DatabaseHealthCheck(IDatabaseConnectivityCheck database) : IHealthCheck
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

        public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken)
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeout.CancelAfter(Timeout);
                await database.CheckAsync(timeout.Token);
                return HealthCheckResult.Healthy();
            }
            catch (DatabaseSchemaOutdatedException exception)
            {
                return HealthCheckResult.Unhealthy("Database schema outdated.", exception);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                // The exception is logged by the health-check service; the response stays generic.
                return HealthCheckResult.Unhealthy("Database unreachable.", exception);
            }
        }
    }
}
