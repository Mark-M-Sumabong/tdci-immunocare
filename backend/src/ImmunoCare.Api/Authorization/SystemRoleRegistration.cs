using ImmunoCare.Application.Authorization;

namespace ImmunoCare.Api.Authorization;

/// <summary>
/// At startup, creates every client's standard roles and brings their permissions in step with the code
/// (<see cref="SystemRoles"/>). Skipped in automated tests, which run without a database.
/// </summary>
internal sealed class SystemRoleRegistration(
    IServiceProvider services,
    IHostEnvironment environment,
    ILogger<SystemRoleRegistration> logger) : IHostedService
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
            await scope.ServiceProvider.GetRequiredService<ISystemRoleSync>().SyncAllClientsAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            // The API still starts; users keep the permissions their roles already had.
            logger.LogError(exception, "Could not bring the standard roles in step with the code.");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
