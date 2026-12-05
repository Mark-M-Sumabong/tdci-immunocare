using ImmunoCare.Application.MedicalRequests;

namespace ImmunoCare.Api.Hosting;

/// <summary>
/// At startup, gives every client the standard medical request purposes and requesting units it is missing
/// (<see cref="StandardLookups"/>), then the standard service types and packages (<see cref="StandardServiceCoverage"/>).
/// Rows a client already has are never changed. Skipped in automated tests, which run without a database.
/// </summary>
internal sealed class StandardLookupRegistration(
    IServiceProvider services,
    IHostEnvironment environment,
    ILogger<StandardLookupRegistration> logger) : IHostedService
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
            await scope.ServiceProvider.GetRequiredService<IStandardLookupSync>().SyncAllClientsAsync(cancellationToken);
            // Step 2's service types and packages; after the purposes, which packages refer to.
            await scope.ServiceProvider.GetRequiredService<IStandardServiceCoverageSync>().SyncAllClientsAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            // The API still starts; a client without purposes or units can't create requests until the next start.
            logger.LogError(exception, "Could not add the standard medical request purposes, requesting units, service types and packages.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
