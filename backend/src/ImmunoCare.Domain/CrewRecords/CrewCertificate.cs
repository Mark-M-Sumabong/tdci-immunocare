using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.CrewRecords;

/// <summary>
/// A certificate or clearance of a crew member (table <c>CrewCertificates</c>, decision 1). Its type, state and dates are
/// status level; its issuer, number, outcome and file are clinical. Not the dashboard's demo <c>MedicalCertificates</c>.
/// </summary>
public sealed class CrewCertificate : AuditableEntity, IClientOwned
{
    public const int IssuerMaxLength = 150;
    public const int NumberMaxLength = 60;
    public const int ReasonMaxLength = 40;

    public int ClientId { get; set; }

    public int CrewMemberId { get; set; }

    /// <summary>The entry that filed it.</summary>
    public int EntryId { get; set; }

    public MedicalRecordEntry Entry { get; set; } = null!;

    public int CertificateTypeId { get; set; }

    public string? Issuer { get; set; }

    public string? Number { get; set; }

    public DateOnly IssuedOn { get; set; }

    /// <summary>The last valid day; null when the certificate doesn't expire.</summary>
    public DateOnly? ExpiresOn { get; set; }

    /// <summary>Only for the types that have one (<see cref="CrewCertificateType.NeedsOutcome"/>).</summary>
    public CertificateOutcome? Outcome { get; set; }

    /// <summary>Its file here; null when the file belongs to a medical request, or there is none.</summary>
    public int? CrewRecordAttachmentId { get; set; }

    /// <summary>The medical request's document it points at: files aren't copied (decision 2).</summary>
    public int? MedicalRequestAttachmentId { get; set; }

    /// <summary>That document's request; set together with it.</summary>
    public int? MedicalRequestId { get; set; }

    /// <summary>The certificate in use that this one was chosen to replace, whatever their dates (decision 8).</summary>
    public int? ReplacesCertificateId { get; set; }

    public CertificateState State { get; private set; } = CertificateState.Draft;

    public int? ReplacedById { get; private set; }

    public CrewCertificate? ReplacedBy { get; private set; }

    public DateTimeOffset? WithdrawnAt { get; private set; }

    /// <summary>Who withdrew it, or whose record ended it.</summary>
    public int? WithdrawnBy { get; private set; }

    /// <summary>A <see cref="WithdrawalReasons"/> code.</summary>
    public string? WithdrawnReason { get; private set; }

    /// <summary>Concurrency token (PostgreSQL's xmin).</summary>
    public uint Version { get; set; }

    /// <summary>Whether it can meet a requirement: in use, and without a problem in its outcome.</summary>
    public bool IsUsable => State == CertificateState.Current && Outcome != CertificateOutcome.NotAcceptable;

    /// <summary>Draft → Current.</summary>
    public void File()
    {
        Require(CertificateState.Draft);
        State = CertificateState.Current;
    }

    /// <summary>Current → Replaced by <paramref name="later"/>, a certificate of the same crew member and type.</summary>
    public void ReplaceWith(CrewCertificate later)
    {
        Require(CertificateState.Current);
        if (ReferenceEquals(later, this) || later.ClientId != ClientId || later.CrewMemberId != CrewMemberId || later.CertificateTypeId != CertificateTypeId)
        {
            throw new ArgumentException("A certificate is replaced by another of the same crew member and type.", nameof(later));
        }

        State = CertificateState.Replaced;
        ReplacedBy = later;
    }

    /// <summary>Current → Withdrawn.</summary>
    public void Withdraw(string reason, int by, DateTimeOffset at)
    {
        Require(CertificateState.Current);
        if (!WithdrawalReasons.IsKnown(reason))
        {
            throw new ArgumentException("Not a withdrawal reason.", nameof(reason));
        }

        State = CertificateState.Withdrawn;
        WithdrawnReason = reason;
        WithdrawnBy = by;
        WithdrawnAt = at;
    }

    private void Require(CertificateState state)
    {
        if (State != state)
        {
            throw new InvalidOperationException($"The certificate is {State}, not {state}.");
        }
    }
}

/// <summary>
/// A draft of Update Record will withdraw this certificate (table <c>CrewCertificateWithdrawals</c>, decision 8). Only a
/// plan: creating the record withdraws the certificate and removes the row, so the certificate itself keeps the history.
/// </summary>
public sealed class CrewCertificateWithdrawal : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int CrewMemberId { get; set; }

    /// <summary>The draft.</summary>
    public int EntryId { get; set; }

    public int CertificateId { get; set; }

    /// <summary>One of <see cref="WithdrawalReasons.Choices"/>.</summary>
    public required string Reason { get; set; }
}

/// <summary>A certificate type (table <c>CrewCertificateTypes</c>), a client lookup. Codes are stored and never change.</summary>
public sealed class CrewCertificateType : AuditableEntity, IClientOwned
{
    public const int CodeMaxLength = 40;
    public const int NameMaxLength = 100;

    public int ClientId { get; set; }

    public required string Code { get; set; }

    public required string Name { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;

    public bool NeedsExpiry { get; set; }

    public bool NeedsOutcome { get; set; }

    /// <summary>Takes its months from the clearance validity rules (12 / 24) instead of the two columns below.</summary>
    public bool UsesClearanceValidity { get; set; }

    /// <summary>Several can be in use at once, so a new one doesn't replace the earlier: Other Certificates.</summary>
    public bool AllowsSeveral { get; set; }

    /// <summary>Suggests the expiry date; null for no suggestion.</summary>
    public int? DefaultMonths { get; set; }

    /// <summary>The longest validity from the issue date; null for no limit.</summary>
    public int? MaxMonths { get; set; }
}

/// <summary>
/// One row of the requirements matrix (table <c>CertificateRequirements</c>, decision 3): the type is required when the
/// condition holds. Seeded and marked for business and medical review.
/// </summary>
public sealed class CertificateRequirement : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int CertificateTypeId { get; set; }

    /// <summary>Missing or expired makes the crew member Non-Compliant; otherwise Action Required.</summary>
    public bool IsCritical { get; set; }

    /// <summary>A condition rule over rank, crew assignment, vessel type and flag state; null for everyone.</summary>
    public string? Condition { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>
/// A supporting file of a crew record (table <c>CrewRecordAttachments</c>). The file name and storage key are masked in the
/// change history and never logged; the key is never returned.
/// </summary>
public sealed class CrewRecordAttachment : AuditableEntity, IClientOwned
{
    public const int MaxPerRecord = 20;

    public int ClientId { get; set; }

    public int CrewMemberId { get; set; }

    public int EntryId { get; set; }

    public MedicalRecordEntry Entry { get; set; } = null!;

    public int DocumentTypeId { get; set; }

    /// <summary>The coverage item it documents; null for a certificate's file.</summary>
    public RecordCoverage? Coverage { get; set; }

    public required string OriginalFileName { get; set; }

    /// <summary>Detected from the content: application/pdf, image/jpeg or image/png.</summary>
    public required string ContentType { get; set; }

    public long SizeBytes { get; set; }

    public required string Sha256 { get; set; }

    public required string StorageKey { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public int? DeletedBy { get; set; }
}
