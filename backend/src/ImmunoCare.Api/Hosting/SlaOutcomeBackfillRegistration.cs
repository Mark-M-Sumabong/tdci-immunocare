using ImmunoCare.Application.MedicalRequests;

namespace ImmunoCare.Api.Hosting;

/// <summary>
/// At startup, gives every ended request without an SLA outcome its rows (medical-request-sla-tab.md, C2), with the
/// same calculation as Finalize, Reject and Cancel. Only adds what is missing, so later starts change nothing. Skipped
/// in automated tests, which run without a database.
/// </summary>
internal sealed class SlaOutcomeBackfillRegistration(
    IServiceProvider services,
    IHostEnvironment environment,
    ILogger<SlaOutcomeBackfillRegistration> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (environment.IsEnvironment("Testing"))
        {
            return;
        }

        try
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ISlaOutcomeBackfill>().RunAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            // The API still starts; the company figures miss those requests until the next start.
            logger.LogError(exception, "Could not backfill the SLA outcomes of ended requests.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
