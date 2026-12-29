using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.Application.CrewRecords;

// Request Renewal (crew-medical-records.md, decision 11): a new medical request that starts from a crew member's record.

/// <param name="PurposeId">The request purpose to start with; null when the company doesn't offer it any more.</param>
/// <param name="RecordId">The crew member's current record, sent back as <c>renewsRecordId</c>; null without one.</param>
public sealed record RecordRenewalView(CrewOption Crew, int? PurposeId, int? RecordId);

public interface IRecordRenewals
{
    /// <summary>Null for a crew member who isn't active in the viewer's company.</summary>
    Task<RecordRenewalView?> PrefillAsync(int crewId, CancellationToken cancellationToken);
}

public static class RenewalRules
{
    /// <summary>
    /// The request purpose that renews a record. A PEME renews a PEME; everything else is renewed by a periodic exam, so the
    /// purpose never tells that a record was about an illness.
    /// </summary>
    public static string PurposeCode(RecordPurpose? recordPurpose) =>
        CertificateValidity.RequestPurposeCode(recordPurpose) ?? FinalizedRecords.PeriodicCode;
}
