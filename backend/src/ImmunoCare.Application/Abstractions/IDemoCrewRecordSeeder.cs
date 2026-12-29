namespace ImmunoCare.Application.Abstractions;

/// <summary>
/// Gives the fictional demo client's active crew made-up medical records (crew-medical-records.md, section 5).
/// Development seed data only. One in five is left without a record, and anyone who has one is left alone, so running it
/// again changes nothing.
/// </summary>
public interface IDemoCrewRecordSeeder
{
    Task<DemoCrewRecordSeedResult> SeedAsync(CancellationToken cancellationToken);
}

/// <param name="Ready">False when the database has no demo client with an active user, so nothing was written.</param>
public sealed record DemoCrewRecordSeedResult(bool Ready, int RecordsAdded, int WithoutRecord);
