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
    /// <param name="certificateTypeCode">The certificate to renew, which decides the purpose; null renews the record itself.</param>
    Task<RecordRenewalView?> PrefillAsync(int crewId, string? certificateTypeCode, CancellationToken cancellationToken);
}

public static class RenewalRules
{
    /// <summary>
    /// The request purpose that renews a record. A PEME renews a PEME; everything else is renewed by a periodic exam, so the
    /// purpose never tells that a record was about an illness.
    /// </summary>
    public static string PurposeCode(RecordPurpose? recordPurpose) =>
        CertificateValidity.RequestPurposeCode(recordPurpose) ?? FinalizedRecords.PeriodicCode;

    /// <summary>
    /// The request purpose that gives a certificate of this type (peme-certificates.md, P-3); null when none does, as for a
    /// Drug &amp; Alcohol Test. It agrees with <see cref="FinalizedRecords.CertificateTypesFor"/>.
    /// </summary>
    /// <param name="recordPurpose">Their current record's: a PEME or a periodic exam gives the same certificates.</param>
    public static string? PurposeCodeFor(string certificateTypeCode, RecordPurpose? recordPurpose) => certificateTypeCode switch
    {
        StandardCrewRecords.MedicalCertificateCode or StandardCrewRecords.FitToWorkClearanceCode => PurposeCode(recordPurpose),
        StandardCrewRecords.VaccinationCode => FinalizedRecords.VaccinationCode,
        StandardCrewRecords.SpecialExamCode => FinalizedRecords.DiagnosticCode,
        StandardCrewRecords.OtherCode => StandardLookups.OtherCode,
        _ => null,
    };
}
