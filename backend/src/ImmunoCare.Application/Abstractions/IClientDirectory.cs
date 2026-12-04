namespace ImmunoCare.Application.Abstractions;

/// <summary>Looks up registered clients.</summary>
public interface IClientDirectory
{
    /// <summary>The id of the active client with this code (case-insensitive), or null.</summary>
    Task<int?> FindActiveClientIdAsync(string code, CancellationToken cancellationToken);
}
