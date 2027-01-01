namespace ImmunoCare.Domain.CrewRecords;

// Crew Medical Records (docs/architecture/crew-medical-records.md). Every enum here is stored by name: never rename a value.

/// <summary>What a record entry is (decision 1).</summary>
public enum RecordEntryKind
{
    /// <summary>An examination: from the wizard or from a finalized medical request.</summary>
    MedicalRecord,

    /// <summary>Upload Certificate: certificates only. It has no outcome and never changes the medical status.</summary>
    CertificateFiling,
}

public enum RecordEntrySource
{
    Manual,

    /// <summary>Written when a medical request was finalized (decision 2).</summary>
    MedicalRequest,

    /// <summary>Not written by anything yet.</summary>
    Import,
}

public enum RecordEntryStatus
{
    /// <summary>In the wizard; only its author sees it.</summary>
    Draft,

    Active,

    /// <summary>An update, or a finalized request about the same exam, took its place. Kept as history.</summary>
    Superseded,
}

/// <summary>Why the record is made (the wizard's Step 1).</summary>
public enum RecordPurpose
{
    Peme,
    Renewal,
    Periodic,
    PostIllness,

    /// <summary>With <see cref="MedicalRecordEntry.PurposeOtherText"/>.</summary>
    Other,
}

/// <summary>What the record covers (Step 1): what later steps ask for, and what completeness counts.</summary>
public enum RecordCoverage
{
    MedicalHistoryExam,
    Certificates,
    LaboratoryTests,
    SpecialExams,
    Diagnostics,
    TreatmentFollowUp,
    Vaccination,
    HospitalizationIncident,
    FitnessToWorkClearance,

    /// <summary>With <see cref="MedicalRecordEntry.CoverageOtherText"/>.</summary>
    Other,
}

/// <summary>The examination's outcome.</summary>
public enum FitnessOutcome
{
    FitToWork,
    FitWithRestrictions,
    Unfit,
    Pending,
}

/// <summary>A certificate's own outcome, for the types that have one, e.g. a drug and alcohol test.</summary>
public enum CertificateOutcome
{
    Acceptable,

    /// <summary>The certificate doesn't meet its requirement. Clinical: without clinical access it reads as missing.</summary>
    NotAcceptable,
}

/// <summary>Where a certificate stands. Whether it is valid, expiring or expired is worked out on read, never stored.</summary>
public enum CertificateState
{
    /// <summary>On a draft.</summary>
    Draft,

    /// <summary>The crew member's certificate of its type now.</summary>
    Current,

    /// <summary>A later certificate of the same type took its place.</summary>
    Replaced,

    /// <summary>Taken out of use, with a <see cref="WithdrawalReasons"/> code.</summary>
    Withdrawn,
}

/// <summary>The codes of <see cref="CrewCertificate.WithdrawnReason"/>. Stored: never rename one.</summary>
public static class WithdrawalReasons
{
    /// <summary>A later Unfit outcome ended the Fit-to-Work Clearance (decision 3).</summary>
    public const string LaterUnfit = "later-unfit";

    public const string EnteredInError = "entered-in-error";
    public const string RevokedByIssuer = "revoked-by-issuer";
    public const string NotApplicable = "not-applicable";

    /// <summary>The ones a person can choose; <see cref="LaterUnfit"/> is only set by the rule.</summary>
    public static readonly IReadOnlyList<string> Choices = [EnteredInError, RevokedByIssuer, NotApplicable];

    public static bool IsKnown(string? code) => code == LaterUnfit || Choices.Contains(code);
}

/// <summary>The crew member's medical status: the latest active examination's outcome (decision 1).</summary>
public enum CrewMedicalStatus
{
    NoRecord,
    FitToWork,
    FitWithRestrictions,
    Unfit,

    /// <summary>The latest outcome is Pending.</summary>
    PendingUpdate,
}

/// <summary>Worked out on read from the profile's dates (decision 3); never stored.</summary>
public enum RecordCompliance
{
    Compliant,
    ActionRequired,
    NonCompliant,
}

/// <summary>A certificate's status on the client's date (decision 3); never stored.</summary>
public enum CertificateStatus
{
    Valid,

    /// <summary>Expires today or within 30 days; it still counts as valid.</summary>
    Expiring,

    Expired,

    /// <summary>Required, and there is no usable certificate.</summary>
    Missing,
}

public enum RecordUpdateStatus
{
    Open,
    Fulfilled,
    Cancelled,
}

/// <summary>The Compliance Report's categories (crew-medical-records.md, H1). Exclusive: together they are all active crew.</summary>
public enum ComplianceCategory
{
    Compliant,

    /// <summary>Everything is valid, and a required certificate expires within 30 days.</summary>
    ExpiringSoon,

    /// <summary>A required certificate that isn't critical has expired or is missing.</summary>
    ActionRequired,

    NonCompliant,
}
