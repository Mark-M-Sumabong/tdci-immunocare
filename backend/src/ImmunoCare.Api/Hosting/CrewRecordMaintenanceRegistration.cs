using ImmunoCare.Application.CrewRecords;

namespace ImmunoCare.Api.Hosting;

/// <summary>
/// At startup, writes the medical record of every request finalized without one and works the crew's profiles out again
/// (crew-medical-records.md, decisions 2 and 3). Only adds or corrects what is missing. Skipped in automated tests,
/// which run without a database.
/// </summary>
internal sealed class CrewRecordMaintenanceRegistration(
    IServiceProvider services,
    IHostEnvironment environment,
    ILogger<CrewRecordMaintenanceRegistration> logger) : IStartupTask
{
    public string Name => "crew medical records";

    public bool IsEnabled => !environment.IsEnvironment("Testing");

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ICrewRecordMaintenance>().RunAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // The API still starts; the hub shows the profiles as they were until the next start.
            logger.LogError(exception, "Could not bring the crew medical records up to date.");
        }
    }
}
