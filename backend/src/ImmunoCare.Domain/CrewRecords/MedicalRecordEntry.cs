using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.CrewRecords;

/// <summary>
/// One event in a crew member's medical record (table <c>MedicalRecordEntries</c>, decision 1): an examination, or
/// certificates filed on their own. An active entry never changes, except to become superseded: an update makes a new
/// entry (decision 8). Clinical: everything but the outcome needs clinical access to read.
/// </summary>
public sealed class MedicalRecordEntry : AuditableEntity, IClientOwned
{
    public const int OtherTextMaxLength = 100;
    public const int ProviderMaxLength = 150;
    public const int PhysicianMaxLength = 150;
    public const int LicenseMaxLength = 40;
    public const int RestrictionSummaryMaxLength = 500;
    public const int NotesMaxLength = 1000;

    public int ClientId { get; set; }

    public int CrewMemberId { get; set; }

    public RecordEntryKind Kind { get; set; }

    public RecordEntrySource Source { get; set; }

    public RecordEntryStatus Status { get; private set; } = RecordEntryStatus.Draft;

    /// <summary>Given when the record is created; null on a draft.</summary>
    public string? RecordNumber { get; private set; }

    public RecordPurpose? Purpose { get; set; }

    public string? PurposeOtherText { get; set; }

    public List<RecordCoverage> Coverage { get; set; } = [];

    public string? CoverageOtherText { get; set; }

    /// <summary>Answers the Hospitalization / Incident coverage without a file: "None to declare".</summary>
    public bool NoIncidentsDeclared { get; set; }

    public DateOnly? ExamDate { get; set; }

    /// <summary>A clinic of the client; null for an external provider.</summary>
    public int? ClinicId { get; set; }

    public string? ExternalProvider { get; set; }

    public string? PhysicianName { get; set; }

    public string? PhysicianLicense { get; set; }

    public FitnessOutcome? Outcome { get; set; }

    /// <summary>
    /// Whether its outcome sets the medical status. False for a vaccination or a diagnostic test that went well: it says
    /// nothing about fitness, so it must not hide an earlier Unfit.
    /// </summary>
    public bool DecidesStatus { get; set; } = true;

    public string? RestrictionSummary { get; set; }

    public string? Notes { get; set; }

    public string? ReviewNotes { get; private set; }

    /// <summary>The finalized medical request it came from or is linked to.</summary>
    public int? MedicalRequestId { get; set; }

    /// <summary>The entry this one took the place of; on a draft of Update Record, the entry it started from.</summary>
    public int? SupersedesEntryId { get; set; }

    /// <summary>The record update that prepared it (<see cref="RecordUpdate"/>); such a draft isn't one of the wizard's.</summary>
    public int? RecordUpdateId { get; set; }

    /// <summary>The crew member's vessel when the draft was started, to tell that the assignment changed since; null without one.</summary>
    public int? StartVesselId { get; set; }

    /// <summary>Who confirmed that the record is accurate and complete; for a finalized request, who finalized it.</summary>
    public int? ConfirmedBy { get; private set; }

    public DateTimeOffset? ConfirmedAt { get; private set; }

    /// <summary>The <c>Idempotency-Key</c> of the command that created the record.</summary>
    public Guid? IdempotencyKey { get; private set; }

    /// <summary>Concurrency token (PostgreSQL's xmin).</summary>
    public uint Version { get; set; }

    /// <summary>An active examination. It sets the medical status when it also <see cref="DecidesStatus"/>.</summary>
    public bool IsActiveExam => Kind == RecordEntryKind.MedicalRecord && Status == RecordEntryStatus.Active;

    /// <summary>Draft → Active. The caller has run the validation and taken the number in the same transaction.</summary>
    /// <exception cref="InvalidOperationException">It isn't a draft, or an examination has no date, outcome or needed restriction.</exception>
    public void Activate(string recordNumber, int confirmedBy, DateTimeOffset at, Guid idempotencyKey, string? reviewNotes = null)
    {
        if (Status != RecordEntryStatus.Draft)
        {
            throw new InvalidOperationException($"The entry is {Status}, not a draft.");
        }

        if (Kind == RecordEntryKind.MedicalRecord)
        {
            if (ExamDate is null || Outcome is not { } outcome || Purpose is null)
            {
                throw new InvalidOperationException("A medical record needs its purpose, exam date and outcome.");
            }

            if (RecordOutcomes.NeedsRestrictions(outcome) && string.IsNullOrWhiteSpace(RestrictionSummary))
            {
                throw new InvalidOperationException("Fit with Restrictions needs a restriction summary.");
            }
        }
        else if (Outcome is not null)
        {
            throw new InvalidOperationException("Filed certificates have no outcome of their own.");
        }

        if (!CrewRecords.RecordNumber.IsValid(recordNumber))
        {
            throw new ArgumentException("Not a record number.", nameof(recordNumber));
        }

        if (confirmedBy <= 0 || idempotencyKey == Guid.Empty)
        {
            throw new ArgumentException("Creating a record needs who confirmed it and an idempotency key.", nameof(confirmedBy));
        }

        Status = RecordEntryStatus.Active;
        RecordNumber = recordNumber;
        ConfirmedBy = confirmedBy;
        ConfirmedAt = at;
        IdempotencyKey = idempotencyKey;
        ReviewNotes = reviewNotes;
    }

    /// <summary>
    /// This draft takes <paramref name="earlier"/>'s place. The earlier entry stays as history; its certificates are
    /// replaced or withdrawn on their own.
    /// </summary>
    /// <exception cref="InvalidOperationException">This isn't a draft, or the earlier entry isn't active any more.</exception>
    /// <exception cref="ArgumentException">The earlier entry is another crew member's or another kind.</exception>
    public void Supersede(MedicalRecordEntry earlier)
    {
        if (Status != RecordEntryStatus.Draft || earlier.Status != RecordEntryStatus.Active)
        {
            throw new InvalidOperationException("Only a draft supersedes, and only an active entry.");
        }

        if (earlier.ClientId != ClientId || earlier.CrewMemberId != CrewMemberId || earlier.Kind != Kind)
        {
            throw new ArgumentException("The earlier entry must be the same crew member's, of the same kind.", nameof(earlier));
        }

        earlier.Status = RecordEntryStatus.Superseded;
        SupersedesEntryId = earlier.Id;
    }
}

public static class RecordOutcomes
{
    /// <summary>Only Fit with Restrictions must have a restriction summary.</summary>
    public static bool NeedsRestrictions(FitnessOutcome outcome) => outcome == FitnessOutcome.FitWithRestrictions;

    public static CrewMedicalStatus StatusOf(FitnessOutcome? outcome) => outcome switch
    {
        null => CrewMedicalStatus.NoRecord,
        FitnessOutcome.FitToWork => CrewMedicalStatus.FitToWork,
        FitnessOutcome.FitWithRestrictions => CrewMedicalStatus.FitWithRestrictions,
        FitnessOutcome.Unfit => CrewMedicalStatus.Unfit,
        _ => CrewMedicalStatus.PendingUpdate,
    };
}
