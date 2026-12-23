using ImmunoCare.Application.Auditing;

namespace ImmunoCare.Api.Hosting;

/// <summary>
/// At startup, records in the request journal the history kept before it existed, and the missing request versions
/// (medical-request-audit-communication.md, Module 2). Only adds what is missing, so later starts change nothing. Runs
/// after the cost backfill, so the estimates it adds are recorded too. Skipped in automated tests, which run without a
/// database.
/// </summary>
internal sealed class RequestJournalBackfillRegistration(
    IServiceProvider services,
    IHostEnvironment environment,
    ILogger<RequestJournalBackfillRegistration> logger) : IStartupTask
{
    public string Name => "Request journal backfill";

    public bool IsEnabled => !environment.IsEnvironment("Testing");

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<IRequestJournalBackfill>().RunAsync(cancellationToken);
        }
        catch (Exception exception)
        {
            // The API still starts; the Audit Trail shows the older history from the next start that succeeds.
            logger.LogError(exception, "Could not backfill the request journal.");
        }
    }
}
