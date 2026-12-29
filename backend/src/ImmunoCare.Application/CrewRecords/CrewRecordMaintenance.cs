namespace ImmunoCare.Application.CrewRecords;

/// <param name="RecordsAdded">Records written for requests finalized earlier.</param>
/// <param name="RecordsFailed">Requests whose record couldn't be written; the server log names them.</param>
/// <param name="ProfilesChanged">Profiles whose status or dates moved.</param>
public sealed record CrewRecordMaintenanceResult(int RecordsAdded, int RecordsFailed, int ProfilesChanged);

/// <summary>
/// Brings every client's crew records up to date (crew-medical-records.md, decisions 2 and 3): the standard lookups, the
/// records of requests finalized before the module existed, then every profile. Only adds or corrects what is missing, so
/// running it again changes nothing. Runs after <c>--migrate</c>, at start-up, and as <c>--rebuild-crew-profiles</c>.
/// </summary>
public interface ICrewRecordMaintenance
{
    Task<CrewRecordMaintenanceResult> RunAsync(CancellationToken cancellationToken);
}
