namespace ImmunoCare.Domain.Common;

/// <summary>
/// Marks business data that belongs to exactly one client. Queries only ever see the
/// current client's rows, and the database rejects links between different clients' rows.
/// </summary>
public interface IClientOwned
{
    int ClientId { get; set; }
}
