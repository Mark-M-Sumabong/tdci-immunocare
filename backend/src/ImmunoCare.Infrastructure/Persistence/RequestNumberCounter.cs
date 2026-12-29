using ImmunoCare.Domain.Common;

namespace ImmunoCare.Infrastructure.Persistence;

/// <summary>
/// The last number given out per client, series and year (unique on ClientId, Series and Year). Three series: <c>MR</c>,
/// the draft numbers; <c>IMC-REQ</c>, the final numbers given at submission (section 14.4); and <c>CMR</c>, the medical
/// records' (crew-medical-records.md, decision 9). Updated only by
/// <see cref="MedicalRequests.RequestNumbers"/>, with one atomic statement in the transaction that saves the
/// request; that statement sets the audit timestamps itself. Not in the change history (the request itself is).
/// </summary>
public sealed class RequestNumberCounter : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public const string DraftSeries = "MR";
    public const int SeriesMaxLength = 10;

    /// <summary><see cref="DraftSeries"/>, <see cref="Domain.Medical.SubmissionNumber.Series"/> or <see cref="Domain.CrewRecords.RecordNumber.Series"/>.</summary>
    public string Series { get; set; } = DraftSeries;

    public int Year { get; set; }

    public long LastNumber { get; set; }
}
