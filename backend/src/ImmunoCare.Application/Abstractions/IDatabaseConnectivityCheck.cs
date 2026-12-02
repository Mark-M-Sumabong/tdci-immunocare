namespace ImmunoCare.Application.Abstractions;

/// <summary>
/// Verifies that the configured database can be reached. Implemented in Infrastructure.
/// </summary>
public interface IDatabaseConnectivityCheck
{
    Task CheckAsync(CancellationToken cancellationToken);
}
