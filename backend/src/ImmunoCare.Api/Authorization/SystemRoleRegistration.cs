using ImmunoCare.Api.Hosting;
using ImmunoCare.Application.Authorization;

namespace ImmunoCare.Api.Authorization;

/// <summary>
/// At startup, creates every client's standard roles and brings their permissions in step with the code
/// (<see cref="SystemRoles"/>). Skipped in automated tests, which run without a database.
/// </summary>
internal sealed class SystemRoleRegistration(
    IServiceProvider services,
    IHostEnvironment environment,
    ILogger<SystemRoleRegistration> logger) : IStartupTask
{
    public string Name => "standard roles";

    public bool IsEnabled => !environment.IsEnvironment("Testing");

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<ISystemRoleSync>().SyncAllClientsAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            // The API still starts; users keep the permissions their roles already had.
            logger.LogError(exception, "Could not bring the standard roles in step with the code.");
        }
    }
}
