using ImmunoCare.Application.Abstractions;

namespace ImmunoCare.Api;

/// <summary>
/// Handles <c>--check-database</c>: opens one connection, checks that no migration is missing, and exits
/// without starting the HTTP server.
/// Output is deliberately generic so credentials and connection details are never printed.
/// </summary>
internal static class DatabaseCheckCommand
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public static async Task<int> RunAsync(IServiceProvider services)
    {
        try
        {
            using var timeout = new CancellationTokenSource(Timeout);
            await using var scope = services.CreateAsyncScope();
            var check = scope.ServiceProvider.GetRequiredService<IDatabaseConnectivityCheck>();
            await check.CheckAsync(timeout.Token);

            Console.WriteLine("Database connectivity check succeeded.");
            return 0;
        }
        catch (DatabaseSchemaOutdatedException exception)
        {
            // Reachable: the message holds only a count, no connection details.
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
        catch (Exception)
        {
            Console.Error.WriteLine("Database connectivity check failed.");
            return 1;
        }
    }
}
