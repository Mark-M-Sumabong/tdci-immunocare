using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Common;
using ImmunoCare.Domain.Crew;

namespace ImmunoCare.Domain.Medical;

/// <summary>
/// A request for a medical exam or clearance, tracked from draft to completion. Drafts are created and changed
/// only through <see cref="CreateDraft"/> and <see cref="UpdateDraft"/>, which enforce the request's rules.
/// </summary>
public sealed class MedicalRequest : AuditableEntity, IClientOwned
{
    public const int RequestTypeOtherTextMaxLength = 200;
    public const int RemarksMaxLength = 500;

    public int ClientId { get; set; }

    /// <summary><c>MR-{yyyy}-{nnnnnn}</c>, unique within the client; see <see cref="Medical.RequestNumber"/>.</summary>
    public string RequestNumber { get; set; } = string.Empty;

    public int CrewMemberId { get; set; }

    public CrewMember CrewMember { get; set; } = null!;

    /// <summary>The kind of request (the wizard's "Request Type").</summary>
    public MedicalRequestKind RequestType { get; set; }

    /// <summary>What the request is, when <see cref="RequestType"/> is Other; otherwise null.</summary>
    public string? RequestTypeOtherText { get; set; }

    /// <summary>Why the request is raised (a client lookup).</summary>
    public int PurposeId { get; set; }

    /// <summary>Dashboard category; follows from the purpose (<see cref="MedicalRequestPurpose.ReportingType"/>).</summary>
    public MedicalRequestType Type { get; set; }

    public MedicalRequestStage Stage { get; set; }

    /// <summary>The crew member's vessel assignment the request is for, if any.</summary>
    public int? DeploymentId { get; set; }

    public MedicalRequestPriority Priority { get; set; }

    /// <summary>Who the request is raised for ("Requested By", a client lookup).</summary>
    public int RequestingUnitId { get; set; }

    /// <summary>When the request should be completed by (the client's calendar date).</summary>
    public DateOnly TargetCompletionDate { get; set; }

    public string? Remarks { get; set; }

    /// <summary>Clinic handling the request, once scheduled.</summary>
    public int? ClinicId { get; set; }

    public Clinic? Clinic { get; set; }

    /// <summary>When the request was submitted; null while it is a draft.</summary>
    public DateTimeOffset? RequestedAt { get; set; }

    /// <summary>When the crew member was cleared; set only when <see cref="Stage"/> is Completed.</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>
    /// The concurrency token (PostgreSQL's <c>xmin</c>). It changes on every save; an update that carries an older
    /// value is refused, so two people (or two browser tabs) cannot silently overwrite each other.
    /// </summary>
    public uint Version { get; set; }

    /// <summary>Starts a draft. <paramref name="clientToday"/> is today in the client's own time zone.</summary>
    public static MedicalRequest CreateDraft(string requestNumber, MedicalRequestDraftDetails details, DateOnly clientToday)
    {
        if (!Medical.RequestNumber.IsValid(requestNumber))
        {
            throw new ArgumentException($"'{requestNumber}' is not a valid request number.", nameof(requestNumber));
        }

        var request = new MedicalRequest { RequestNumber = requestNumber, Stage = MedicalRequestStage.Draft };
        request.Apply(details, clientToday);
        return request;
    }

    /// <summary>Replaces every Step 1 detail of a draft. Only drafts can be changed this way.</summary>
    public void UpdateDraft(MedicalRequestDraftDetails details, DateOnly clientToday)
    {
        if (Stage != MedicalRequestStage.Draft)
        {
            throw new InvalidOperationException($"Request {RequestNumber} is {Stage}, not a draft; it can no longer be edited.");
        }

        Apply(details, clientToday);
    }

    private void Apply(MedicalRequestDraftDetails details, DateOnly clientToday)
    {
        // The application validates first and reports field errors; these checks make an invalid draft impossible
        // even if a caller skips that step.
        var otherText = MedicalRequestText.Normalize(details.RequestTypeOtherText);
        var remarks = MedicalRequestText.Normalize(details.Remarks);
        if (!Enum.IsDefined(details.RequestType) || !Enum.IsDefined(details.Priority) || !Enum.IsDefined(details.ReportingType))
        {
            throw new ArgumentException("Unknown request type, priority or reporting type.", nameof(details));
        }

        if (details.RequestType == MedicalRequestKind.Other && otherText is null)
        {
            throw new ArgumentException("A request of type Other needs a description.", nameof(details));
        }

        if (otherText?.Length > RequestTypeOtherTextMaxLength || remarks?.Length > RemarksMaxLength)
        {
            throw new ArgumentException("A text detail is too long.", nameof(details));
        }

        if (details.TargetCompletionDate < clientToday)
        {
            throw new ArgumentException("The target completion date is in the past.", nameof(details));
        }

        if (details.CrewMemberId <= 0 || details.PurposeId <= 0 || details.RequestingUnitId <= 0 || details.DeploymentId <= 0)
        {
            throw new ArgumentException("A reference is missing.", nameof(details));
        }

        RequestType = details.RequestType;
        RequestTypeOtherText = details.RequestType == MedicalRequestKind.Other ? otherText : null;
        CrewMemberId = details.CrewMemberId;
        PurposeId = details.PurposeId;
        Type = details.ReportingType;
        DeploymentId = details.DeploymentId;
        Priority = details.Priority;
        RequestingUnitId = details.RequestingUnitId;
        TargetCompletionDate = details.TargetCompletionDate;
        Remarks = remarks;
    }
}

/// <summary>The Step 1 details of a draft, already validated against the client's data.</summary>
/// <param name="ReportingType">The chosen purpose's <see cref="MedicalRequestPurpose.ReportingType"/>.</param>
public sealed record MedicalRequestDraftDetails(
    MedicalRequestKind RequestType,
    string? RequestTypeOtherText,
    int CrewMemberId,
    int PurposeId,
    MedicalRequestType ReportingType,
    int? DeploymentId,
    MedicalRequestPriority Priority,
    int RequestingUnitId,
    DateOnly TargetCompletionDate,
    string? Remarks);

/// <summary>How free text is stored: trimmed, and empty text as null.</summary>
public static class MedicalRequestText
{
    public static string? Normalize(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
