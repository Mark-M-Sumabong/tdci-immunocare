using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>
/// The Step 1 rules, in two passes, both reporting errors under the contract's field keys
/// (docs/architecture/medical-request-draft.md, section 5). The frontend form applies the same rules.
/// <list type="number">
/// <item><see cref="CheckShape"/>: what can be decided from the input alone (required, lengths, enum values, the date).</item>
/// <item><see cref="CheckReferences"/>: whether the chosen crew member, purpose, unit and deployment exist in the
/// client and fit together, from facts the store looked up.</item>
/// </list>
/// </summary>
public static class MedicalRequestDraftValidator
{
    public const string ChooseRequestType = "Choose a request type.";
    public const string DescribeRequestType = "Describe the request type.";
    public const string ChooseCrewMember = "Choose a crew member.";
    public const string CrewMemberUnavailable = "This crew member is not available.";
    public const string ChoosePurpose = "Choose a purpose.";
    public const string PurposeUnavailable = "This purpose is not available.";
    public const string RecordUnavailable = "This medical record can't be renewed.";
    public const string DeploymentMismatch = "This assignment does not belong to the selected crew member.";
    public const string ChoosePriority = "Choose a priority.";
    public const string ChooseRequestingUnit = "Choose who is requesting.";
    public const string RequestingUnitUnavailable = "This requesting unit is not available.";
    public const string ChooseTargetDate = "Choose a target date.";
    public const string TargetDateInPast = "The target date cannot be in the past.";
    public const string VersionRequired = "Reload the draft and try again.";

    public static string TooLong(int maximum) => $"At most {maximum} characters.";

    /// <summary>
    /// Checks everything that needs no data lookup. Returns the parsed draft when there are no errors, else null.
    /// </summary>
    /// <param name="clientToday">Today in the client's time zone (the target date may not be earlier).</param>
    /// <param name="requireVersion">True for an update, which must carry the draft's concurrency token.</param>
    public static ParsedDraft? CheckShape(MedicalRequestDraftInput input, DateOnly clientToday, bool requireVersion, FieldErrors errors)
    {
        var requestType = ParseEnum<MedicalRequestKind>(input.RequestType);
        if (requestType is null)
        {
            errors.Add(MedicalRequestFields.RequestType, ChooseRequestType);
        }

        // The description only counts for Other; for any other type it is ignored and stored as null.
        var otherText = requestType == MedicalRequestKind.Other ? MedicalRequestText.Normalize(input.RequestTypeOtherText) : null;
        if (requestType == MedicalRequestKind.Other)
        {
            if (otherText is null)
            {
                errors.Add(MedicalRequestFields.RequestTypeOtherText, DescribeRequestType);
            }
            else if (otherText.Length > MedicalRequest.RequestTypeOtherTextMaxLength)
            {
                errors.Add(MedicalRequestFields.RequestTypeOtherText, TooLong(MedicalRequest.RequestTypeOtherTextMaxLength));
            }
        }

        RequirePositive(input.CrewMemberId, MedicalRequestFields.CrewMemberId, ChooseCrewMember, errors);
        RequirePositive(input.PurposeId, MedicalRequestFields.PurposeId, ChoosePurpose, errors);
        RequirePositive(input.RequestingUnitId, MedicalRequestFields.RequestingUnitId, ChooseRequestingUnit, errors);
        if (input.DeploymentId is <= 0)
        {
            errors.Add(MedicalRequestFields.DeploymentId, DeploymentMismatch);
        }

        var priority = ParseEnum<MedicalRequestPriority>(input.Priority);
        if (priority is null)
        {
            errors.Add(MedicalRequestFields.Priority, ChoosePriority);
        }

        if (input.TargetCompletionDate is not { } targetDate)
        {
            errors.Add(MedicalRequestFields.TargetCompletionDate, ChooseTargetDate);
        }
        else if (targetDate < clientToday)
        {
            errors.Add(MedicalRequestFields.TargetCompletionDate, TargetDateInPast);
        }

        var remarks = MedicalRequestText.Normalize(input.Remarks);
        if (remarks?.Length > MedicalRequest.RemarksMaxLength)
        {
            errors.Add(MedicalRequestFields.Remarks, TooLong(MedicalRequest.RemarksMaxLength));
        }

        if (requireVersion && input.Version is null)
        {
            errors.Add(MedicalRequestFields.Version, VersionRequired);
        }

        return errors.IsEmpty
            ? new ParsedDraft(
                requestType!.Value,
                otherText,
                input.CrewMemberId!.Value,
                input.PurposeId!.Value,
                input.DeploymentId,
                priority!.Value,
                input.RequestingUnitId!.Value,
                input.TargetCompletionDate!.Value,
                remarks)
            {
                // The link is made once, with the draft; a later save doesn't send it.
                RenewsRecordId = requireVersion ? null : input.RenewsRecordId,
            }
            : null;
    }

    /// <summary>Adds the errors the looked-up facts reveal. Returns the details to save when there are none, else null.</summary>
    public static MedicalRequestDraftDetails? CheckReferences(ParsedDraft draft, DraftReferenceFacts facts, FieldErrors errors)
    {
        if (!facts.CrewMemberAvailable)
        {
            errors.Add(MedicalRequestFields.CrewMemberId, CrewMemberUnavailable);
        }

        if (facts.PurposeReportingType is null)
        {
            errors.Add(MedicalRequestFields.PurposeId, PurposeUnavailable);
        }

        if (!facts.RequestingUnitAvailable)
        {
            errors.Add(MedicalRequestFields.RequestingUnitId, RequestingUnitUnavailable);
        }

        // An unknown deployment, another crew member's, or a finished one: all the same answer.
        if (draft.DeploymentId is not null && !facts.DeploymentMatchesCrewMember)
        {
            errors.Add(MedicalRequestFields.DeploymentId, DeploymentMismatch);
        }

        // Missing, another crew member's, or not the user's to see: all the same answer.
        if (draft.RenewsRecordId is not null && !facts.RenewedRecordAvailable)
        {
            errors.Add(MedicalRequestFields.RenewsRecordId, RecordUnavailable);
        }

        return errors.IsEmpty
            ? new MedicalRequestDraftDetails(
                draft.RequestType,
                draft.RequestTypeOtherText,
                draft.CrewMemberId,
                draft.PurposeId,
                facts.PurposeReportingType!.Value,
                draft.DeploymentId,
                draft.Priority,
                draft.RequestingUnitId,
                draft.TargetCompletionDate,
                draft.Remarks)
            {
                RenewsRecordId = draft.RenewsRecordId,
            }
            : null;
    }

    /// <summary>Exact, case-sensitive enum names only ("Urgent"); numbers and unknown names are refused.</summary>
    internal static TEnum? ParseEnum<TEnum>(string? value)
        where TEnum : struct, Enum =>
        value is not null && Enum.GetNames<TEnum>().Contains(value, StringComparer.Ordinal)
            ? Enum.Parse<TEnum>(value)
            : null;

    private static void RequirePositive(int? value, string field, string message, FieldErrors errors)
    {
        if (value is not > 0)
        {
            errors.Add(field, message);
        }
    }
}

/// <summary>Step 1 input that passed <see cref="MedicalRequestDraftValidator.CheckShape"/>; references not yet checked.</summary>
public sealed record ParsedDraft(
    MedicalRequestKind RequestType,
    string? RequestTypeOtherText,
    int CrewMemberId,
    int PurposeId,
    int? DeploymentId,
    MedicalRequestPriority Priority,
    int RequestingUnitId,
    DateOnly TargetCompletionDate,
    string? Remarks)
{
    /// <summary>Only when the draft is first saved.</summary>
    public int? RenewsRecordId { get; init; }
}

/// <summary>What the store found about a draft's references, all within the current client.</summary>
/// <param name="CrewMemberAvailable">The crew member exists in the client and is active.</param>
/// <param name="PurposeReportingType">The active purpose's reporting type; null when the purpose is unknown or inactive.</param>
/// <param name="RequestingUnitAvailable">The unit exists in the client and is active.</param>
/// <param name="DeploymentMatchesCrewMember">
/// The deployment belongs to that crew member and is Planned or Onboard. True when no deployment was chosen.
/// </param>
public sealed record DraftReferenceFacts(
    bool CrewMemberAvailable,
    MedicalRequestType? PurposeReportingType,
    bool RequestingUnitAvailable,
    bool DeploymentMatchesCrewMember)
{
    /// <summary>The record to renew is the crew member's, and the user may see crew medical records.</summary>
    public bool RenewedRecordAvailable { get; init; } = true;
}
