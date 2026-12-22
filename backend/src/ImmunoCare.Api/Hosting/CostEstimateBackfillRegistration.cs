using ImmunoCare.Application.MedicalRequests;

namespace ImmunoCare.Api.Hosting;

/// <summary>
/// At startup, gives every submitted request with a package and no cost estimate its snapshot
/// (medical-request-cost-tab.md, Q8), with the same reads and calculation as Submit and Approve. Only adds what is
/// missing, so later starts change nothing. Skipped in automated tests, which run without a database.
/// </summary>
internal sealed class CostEstimateBackfillRegistration(
    IServiceProvider services,
    IHostEnvironment environment,
    ILogger<CostEstimateBackfillRegistration> logger) : IStartupTask
{
    public string Name => "Cost estimate backfill";

    public bool IsEnabled => !environment.IsEnvironment("Testing");

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ICostEstimateBackfill>().RunAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            // The API still starts; those requests show the tab's empty state until the next start.
            logger.LogError(exception, "Could not backfill the cost estimates of submitted requests.");
        }
    }
}
