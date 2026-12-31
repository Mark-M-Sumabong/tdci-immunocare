using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.CrewRecords;

// Deployment clearances (crew-medical-records.md, E6). Every enum here is stored by name: never rename a value.

public enum DeploymentClearanceStatus
{
    /// <summary>Only its author sees it.</summary>
    Draft,

    PendingApproval,

    /// <summary>The chosen officer approved it. There is no document yet, so it clears nobody.</summary>
    Approved,

    Issued,
    Rejected,

    /// <summary>Taken back before it was issued.</summary>
    Withdrawn,

    Revoked,
}

/// <summary>What the crew member is cleared for. TODO(product-review): marked for review.</summary>
public enum DeploymentType
{
    CrewChangeOnboarding,
    VesselTransfer,
    ContractExtension,
    Other,
}

/// <summary>The approving officer as they were at approval. The document keeps this, whatever changes later.</summary>
public sealed record ClearanceSignatory(string Name, string Title);

/// <summary>
/// A deployment clearance (table <c>DeploymentClearances</c>): a crew member may deploy, signed by one medical officer who
/// approved it with their own login. Expired, and "medical readiness changed", are worked out on read.
/// </summary>
public sealed class DeploymentClearance : AuditableEntity, IClientOwned
{
    public const int VesselMaxLength = Deployments.Vessel.NameMaxLength;
    public const int PositionMaxLength = 100;
    public const int RestrictionsMaxLength = 500;
    public const int RevokeNoteMaxLength = 500;
    public const int ReasonCodeMaxLength = 50;

    public int ClientId { get; set; }

    public int CrewMemberId { get; set; }

    /// <summary>The issued clearance this one takes the place of. That one is revoked when this one is issued.</summary>
    public int? ReplacesId { get; set; }

    /// <summary>The crew member's assignment, when it is for one the system knows. The vessel and joining date are copied from it.</summary>
    public int? DeploymentId { get; set; }

    public DeploymentType DeploymentType { get; set; }

    public string? Vessel { get; set; }

    public string? Position { get; set; }

    public DateOnly? JoinDate { get; set; }

    /// <summary>When the deployment is planned to end; optional.</summary>
    public DateOnly? EndDate { get; set; }

    public DateOnly? ValidFrom { get; set; }

    /// <summary>The last valid day.</summary>
    public DateOnly? ValidUntil { get; set; }

    /// <summary>Clinical. Never on the document.</summary>
    public string? Restrictions { get; set; }

    /// <summary>Set at submission: the crew member was Fit with Restrictions.</summary>
    public bool WithRestrictions { get; private set; }

    /// <summary>The one officer who may decide it.</summary>
    public int? ApproverId { get; set; }

    public DeploymentClearanceStatus Status { get; private set; } = DeploymentClearanceStatus.Draft;

    public DateTimeOffset? SubmittedAt { get; private set; }

    public DateTimeOffset? ApprovedAt { get; private set; }

    /// <summary>The approver's name and title as they were then.</summary>
    public string? ApproverName { get; private set; }

    public string? ApproverTitle { get; private set; }

    /// <summary>Given when it is issued.</summary>
    public string? Number { get; private set; }

    public string? VerificationCode { get; private set; }

    public DateTimeOffset? IssuedAt { get; private set; }

    public int? IssuedBy { get; private set; }

    /// <summary>When Planning &amp; Deployment was told; once.</summary>
    public DateTimeOffset? NotifiedAt { get; private set; }

    /// <summary>Rejected, withdrawn or revoked.</summary>
    public DateTimeOffset? ClosedAt { get; private set; }

    public int? ClosedBy { get; private set; }

    /// <summary>A <see cref="ClearanceRevocation"/> code.</summary>
    public string? RevokeReasonCode { get; private set; }

    /// <summary>Clinical.</summary>
    public string? RevokeNote { get; private set; }

    /// <summary>Concurrency token (PostgreSQL's xmin).</summary>
    public uint Version { get; set; }

    public bool IsDraft => Status == DeploymentClearanceStatus.Draft;

    public bool IsPending => Status == DeploymentClearanceStatus.PendingApproval;

    /// <summary>Not issued and not closed: a crew member can have one of these.</summary>
    public bool IsOpen => Status is DeploymentClearanceStatus.Draft or DeploymentClearanceStatus.PendingApproval or DeploymentClearanceStatus.Approved;

    public void Submit(bool withRestrictions, DateTimeOffset at)
    {
        Require(DeploymentClearanceStatus.Draft);
        if (Vessel is null || JoinDate is null || ValidFrom is null || ValidUntil is null || ApproverId is null || (withRestrictions && Restrictions is null))
        {
            throw new InvalidOperationException("The clearance isn't complete.");
        }

        Status = DeploymentClearanceStatus.PendingApproval;
        WithRestrictions = withRestrictions;
        SubmittedAt = at;
    }

    public void Approve(int by, ClearanceSignatory signatory, DateTimeOffset at)
    {
        Require(DeploymentClearanceStatus.PendingApproval);
        if (by != ApproverId || by == CreatedBy)
        {
            throw new InvalidOperationException("Only the chosen officer approves a clearance, and never its author.");
        }

        Status = DeploymentClearanceStatus.Approved;
        ApprovedAt = at;
        ApproverName = signatory.Name;
        ApproverTitle = signatory.Title;
    }

    public void Reject(int by, DateTimeOffset at)
    {
        Require(DeploymentClearanceStatus.PendingApproval);
        Close(DeploymentClearanceStatus.Rejected, by, at);
    }

    public void Withdraw(int by, DateTimeOffset at)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException($"The clearance is {Status}: too late to withdraw it.");
        }

        Close(DeploymentClearanceStatus.Withdrawn, by, at);
    }

    /// <summary>Approved → Issued, never from anything else.</summary>
    public void Issue(string number, string verificationCode, int by, DateTimeOffset at)
    {
        Require(DeploymentClearanceStatus.Approved);
        if (!ClearanceNumber.IsValid(number) || !CrewRecords.VerificationCode.IsValid(verificationCode))
        {
            throw new ArgumentException("Issuing needs a clearance number and a verification code.", nameof(number));
        }

        Status = DeploymentClearanceStatus.Issued;
        Number = number;
        VerificationCode = verificationCode;
        IssuedBy = by;
        IssuedAt = at;
    }

    public void Notify(DateTimeOffset at)
    {
        Require(DeploymentClearanceStatus.Issued);
        if (NotifiedAt is not null)
        {
            throw new InvalidOperationException("Planning and Deployment was already told.");
        }

        NotifiedAt = at;
    }

    public void Revoke(string reasonCode, string? note, int by, DateTimeOffset at)
    {
        Require(DeploymentClearanceStatus.Issued);
        RevokeReasonCode = reasonCode;
        RevokeNote = note;
        Close(DeploymentClearanceStatus.Revoked, by, at);
    }

    private void Close(DeploymentClearanceStatus status, int by, DateTimeOffset at)
    {
        Status = status;
        ClosedBy = by;
        ClosedAt = at;
    }

    private void Require(DeploymentClearanceStatus status)
    {
        if (Status != status)
        {
            throw new InvalidOperationException($"The clearance is {Status}, not {status}.");
        }
    }
}

/// <summary>Why a clearance is revoked. TODO(product-review): marked for review.</summary>
public static class ClearanceRevocation
{
    /// <summary>A new clearance took its place. Set by the system only.</summary>
    public const string Reissued = "reissued";

    /// <summary>Needs a note.</summary>
    public const string Other = "other";

    public static readonly IReadOnlyList<(string Code, string Name)> Reasons =
    [
        ("medical-status-changed", "Medical status changed"),
        ("certificate-problem", "Problem with a certificate"),
        ("deployment-cancelled", "Deployment cancelled or changed"),
        ("issued-in-error", "Issued in error"),
        (Other, "Other"),
    ];

    public static string NameOf(string code) => code == Reissued ? "Replaced by a new clearance" : Reasons.FirstOrDefault(r => r.Code == code).Name ?? code;
}
