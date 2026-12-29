using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.CrewRecords;

// Filing a record's certificates, telling that two entries are about the same exam, and what a finalized medical request
// writes (crew-medical-records.md, decisions 1 to 3). Pure: the store loads the rows, calls these and saves.

public static class RecordFiling
{
    /// <summary>The same crew member, exam date and clinic (or external provider's name).</summary>
    public static bool IsSameExam(MedicalRecordEntry a, MedicalRecordEntry b) =>
        IsSameExamDate(a, b)
        && (a.ClinicId is not null || b.ClinicId is not null
            ? a.ClinicId == b.ClinicId
            : a.ExternalProvider is not null && string.Equals(a.ExternalProvider.Trim(), b.ExternalProvider?.Trim(), StringComparison.OrdinalIgnoreCase));

    public static bool IsSameExamDate(MedicalRecordEntry a, MedicalRecordEntry b) =>
        a.Kind == RecordEntryKind.MedicalRecord && b.Kind == RecordEntryKind.MedicalRecord
        && a.ClientId == b.ClientId && a.CrewMemberId == b.CrewMemberId
        && a.ExamDate is not null && a.ExamDate == b.ExamDate;

    /// <summary>
    /// Files an active entry's certificates. A new one replaces the crew member's current one of its type, unless the type
    /// allows several; one issued earlier than the current one goes straight to the history. Then a later Unfit outcome ends
    /// a Fit-to-Work Clearance (decision 3).
    /// </summary>
    /// <param name="entry">The entry just activated.</param>
    /// <param name="incoming">Its draft certificates.</param>
    /// <param name="existing">Every current certificate of the crew member.</param>
    /// <param name="exams">The crew member's entries, with or without <paramref name="entry"/>.</param>
    /// <param name="corrected">
    /// Certificates these ones correct, whatever their dates: the ones of a manual entry about the same exam. What the user
    /// chose to replace is on the new certificate (<see cref="CrewCertificate.ReplacesCertificateId"/>).
    /// </param>
    public static void File(
        MedicalRecordEntry entry,
        IReadOnlyCollection<CrewCertificate> incoming,
        IReadOnlyCollection<CrewCertificate> existing,
        IReadOnlyCollection<MedicalRecordEntry> exams,
        IReadOnlyCollection<CrewCertificateType> types,
        IReadOnlyCollection<CrewCertificate>? corrected = null)
    {
        if (entry is not { Status: RecordEntryStatus.Active, ConfirmedBy: { } by, ConfirmedAt: { } at })
        {
            throw new InvalidOperationException("Only an active entry's certificates are filed.");
        }

        var several = types.Where(t => t.AllowsSeveral).Select(t => t.Id).ToHashSet();
        var current = existing.Where(c => c.State == CertificateState.Current).ToList();
        foreach (var certificate in incoming.OrderBy(c => c.IssuedOn).ToList())
        {
            certificate.File();
            foreach (var earlier in current.Where(c => c.State == CertificateState.Current && c.CertificateTypeId == certificate.CertificateTypeId).ToList())
            {
                var isCorrection = corrected?.Contains(earlier) == true || certificate.ReplacesCertificateId == earlier.Id;
                if (several.Contains(certificate.CertificateTypeId) && !isCorrection)
                {
                    continue;
                }

                if (isCorrection || certificate.IssuedOn >= earlier.IssuedOn)
                {
                    earlier.ReplaceWith(certificate);
                }
                else if (certificate.State == CertificateState.Current)
                {
                    certificate.ReplaceWith(earlier);
                }
            }

            current.Add(certificate);
        }

        EndClearances(entry, incoming, current, exams, types, by, at);
    }

    private static void EndClearances(
        MedicalRecordEntry entry,
        IReadOnlyCollection<CrewCertificate> incoming,
        List<CrewCertificate> current,
        IReadOnlyCollection<MedicalRecordEntry> exams,
        IReadOnlyCollection<CrewCertificateType> types,
        int by,
        DateTimeOffset at)
    {
        var clearanceType = types.FirstOrDefault(t => t.Code == StandardCrewRecords.FitToWorkClearanceCode)?.Id;
        foreach (var clearance in current.Where(c => c.State == CertificateState.Current && c.CertificateTypeId == clearanceType).ToList())
        {
            var decidedOn = clearance.Entry?.ExamDate ?? clearance.IssuedOn;

            // The new entry ends what was decided up to its own day; an earlier-made entry only what came before its day,
            // so a second exam on the same day can clear the crew member again.
            var endedByThis = entry is { IsActiveExam: true, Outcome: FitnessOutcome.Unfit } && entry.ExamDate >= decidedOn;
            var endedByAnother = incoming.Contains(clearance)
                && exams.Any(e => !ReferenceEquals(e, entry) && e is { IsActiveExam: true, Outcome: FitnessOutcome.Unfit } && e.ExamDate > decidedOn);
            if (endedByThis || endedByAnother)
            {
                clearance.Withdraw(WithdrawalReasons.LaterUnfit, by, at);
            }
        }
    }
}

/// <summary>A finalized medical request as the record needs it (decision 2).</summary>
/// <param name="ExamDate">The examination's day on the client's clock.</param>
/// <param name="ReleasedOn">The results' release day on the client's clock: the certificates' issue date.</param>
/// <param name="CertificateDocumentId">The request's clearance certificate.</param>
/// <param name="AssessmentDocumentId">The request's Fit-to-Work assessment.</param>
public sealed record FinalizedRequestFacts(
    int ClientId,
    int CrewMemberId,
    int MedicalRequestId,
    string PurposeCode,
    string PurposeName,
    MedicalClearance Clearance,
    string? RestrictionSummary,
    DateOnly ExamDate,
    DateOnly ReleasedOn,
    DateOnly? ValidUntil,
    int? ClinicId,
    string? ClinicName,
    int? CertificateDocumentId,
    int? AssessmentDocumentId,
    int FinalizedBy,
    DateTimeOffset FinalizedAt,
    Guid IdempotencyKey);

/// <param name="Superseded">The manual entries about the same exam that it took the place of.</param>
public sealed record FinalizedRecord(MedicalRecordEntry Entry, IReadOnlyList<CrewCertificate> Certificates, IReadOnlyList<MedicalRecordEntry> Superseded);

/// <summary>Turns a finalized medical request into an active entry with its certificates.</summary>
public static class FinalizedRecords
{
    public const string PeriodicCode = "PERIODIC";
    public const string FitToWorkCode = "FIT-TO-WORK";
    public const string VaccinationCode = "VACCINATION";
    public const string DiagnosticCode = "DIAGNOSTIC";

    /// <summary>
    /// Writes nothing itself: the store adds the entry and its certificates in the finalize transaction. A manual entry
    /// about the same exam is superseded and its certificates replaced, so finalizing never fails because of one.
    /// </summary>
    /// <param name="recordNumber">Taken in the same transaction.</param>
    /// <param name="entries">The crew member's entries.</param>
    /// <param name="certificates">The crew member's current certificates.</param>
    /// <exception cref="InvalidOperationException">The request already has an active entry, or a certificate type is missing.</exception>
    public static FinalizedRecord Create(
        FinalizedRequestFacts request,
        string recordNumber,
        IReadOnlyCollection<MedicalRecordEntry> entries,
        IReadOnlyCollection<CrewCertificate> certificates,
        IReadOnlyCollection<CrewCertificateType> types)
    {
        var linked = entries.Where(e => e.Status == RecordEntryStatus.Active && e.MedicalRequestId == request.MedicalRequestId).ToList();
        if (linked.Any(e => e.Source == RecordEntrySource.MedicalRequest))
        {
            throw new InvalidOperationException($"Request {request.MedicalRequestId} already has its medical record.");
        }

        var (purpose, otherText) = PurposeOf(request);
        var outcome = OutcomeOf(request.Clearance);
        var entry = new MedicalRecordEntry
        {
            ClientId = request.ClientId,
            CrewMemberId = request.CrewMemberId,
            Kind = RecordEntryKind.MedicalRecord,
            Source = RecordEntrySource.MedicalRequest,
            Purpose = purpose,
            PurposeOtherText = otherText,
            ExamDate = request.ExamDate,
            ClinicId = request.ClinicId,
            Outcome = outcome,
            DecidesStatus = DecidesStatus(request.PurposeCode, outcome),
            RestrictionSummary = request.RestrictionSummary,
            MedicalRequestId = request.MedicalRequestId,
        };

        var superseded = entries
            .Where(e => e.IsActiveExam && e.Source != RecordEntrySource.MedicalRequest
                && (linked.Contains(e) || (e.DecidesStatus == entry.DecidesStatus && RecordFiling.IsSameExam(e, entry))))
            .OrderByDescending(e => e.ConfirmedAt)
            .ToList();
        foreach (var earlier in superseded)
        {
            entry.Supersede(earlier);
        }

        entry.Activate(recordNumber, request.FinalizedBy, request.FinalizedAt, request.IdempotencyKey);
        var issued = TypesOf(request).Select(code =>
        {
            var document = code == StandardCrewRecords.FitToWorkClearanceCode
                ? request.AssessmentDocumentId ?? request.CertificateDocumentId
                : request.CertificateDocumentId;
            return new CrewCertificate
            {
                ClientId = request.ClientId,
                CrewMemberId = request.CrewMemberId,
                Entry = entry,
                CertificateTypeId = types.FirstOrDefault(t => t.Code == code)?.Id
                    ?? throw new InvalidOperationException($"The client has no certificate type {code}."),
                Issuer = request.ClinicName,
                IssuedOn = request.ReleasedOn,
                ExpiresOn = request.ValidUntil,
                MedicalRequestAttachmentId = document,
                MedicalRequestId = document is null ? null : request.MedicalRequestId,
            };
        }).ToList();
        var corrected = certificates.Where(c => superseded.Any(e => ReferenceEquals(c.Entry, e) || (e.Id != 0 && c.EntryId == e.Id))).ToList();
        RecordFiling.File(entry, issued, certificates, entries, types, corrected);
        return new FinalizedRecord(entry, issued, superseded);
    }

    /// <summary>
    /// A vaccination or a diagnostic test isn't a fitness exam: when it went well, the medical status stays as it was. A
    /// Not Cleared one still counts, because ignoring it could send an unfit person to sea.
    /// </summary>
    public static bool DecidesStatus(string purposeCode, FitnessOutcome outcome) =>
        outcome == FitnessOutcome.Unfit || purposeCode is not (VaccinationCode or DiagnosticCode);

    /// <summary>Not Cleared is Unfit, also for a crew member who is fit with restrictions but wasn't cleared for the job.</summary>
    public static FitnessOutcome OutcomeOf(MedicalClearance clearance) => clearance switch
    {
        MedicalClearance.Cleared => FitnessOutcome.FitToWork,
        MedicalClearance.ConditionallyCleared => FitnessOutcome.FitWithRestrictions,
        MedicalClearance.NotCleared => FitnessOutcome.Unfit,
        _ => throw new ArgumentOutOfRangeException(nameof(clearance), clearance, "A pending clearance isn't finalized."),
    };

    private static (RecordPurpose Purpose, string? OtherText) PurposeOf(FinalizedRequestFacts request) => request.PurposeCode switch
    {
        StandardLookups.PemeCode => (RecordPurpose.Peme, null),
        PeriodicCode or FitToWorkCode => (RecordPurpose.Periodic, null),
        _ => (RecordPurpose.Other, request.PurposeName),
    };

    /// <summary>The certificates a request gives; none when not cleared.</summary>
    private static IReadOnlyList<string> TypesOf(FinalizedRequestFacts request) =>
        ClearanceRules.NeedsCertificate(request.Clearance) ? CertificateTypesFor(request.PurposeCode) : [];

    /// <summary>The certificate types a cleared request of this purpose gives. TODO(product-review).</summary>
    public static IReadOnlyList<string> CertificateTypesFor(string purposeCode) => purposeCode switch
    {
        StandardLookups.PemeCode or PeriodicCode => [StandardCrewRecords.MedicalCertificateCode, StandardCrewRecords.FitToWorkClearanceCode],
        FitToWorkCode => [StandardCrewRecords.FitToWorkClearanceCode],
        VaccinationCode => [StandardCrewRecords.VaccinationCode],
        DiagnosticCode => [StandardCrewRecords.SpecialExamCode],
        _ => [StandardCrewRecords.OtherCode],
    };
}
