namespace ImmunoCare.Application.MedicalRequests;

/// <summary>
/// Step 1 of the Create Medical Request wizard, as the browser sends it (POST and PUT .../drafts). Everything is
/// optional here so that a missing or malformed value becomes a field error with the contract's key instead of
/// a JSON error: enums arrive as text and are checked by <see cref="MedicalRequestDraftValidator"/>.
/// </summary>
/// <param name="Version">PUT only: the concurrency token the draft had when it was loaded.</param>
/// <param name="RenewsRecordId">
/// POST only: the medical record that this request renews (crew-medical-records.md, C-3); one of the crew member's.
/// </param>
public sealed record MedicalRequestDraftInput(
    string? RequestType,
    string? RequestTypeOtherText,
    int? CrewMemberId,
    int? PurposeId,
    int? DeploymentId,
    string? Priority,
    int? RequestingUnitId,
    DateOnly? TargetCompletionDate,
    string? Remarks,
    uint? Version = null,
    int? RenewsRecordId = null);

/// <summary>
/// Field keys of validation errors: the camelCase JSON names of <see cref="MedicalRequestDraftInput"/> and of the
/// crew search parameters. The Step 1 form maps server errors onto its fields with these keys.
/// </summary>
public static class MedicalRequestFields
{
    public const string RequestType = "requestType";
    public const string RequestTypeOtherText = "requestTypeOtherText";
    public const string CrewMemberId = "crewMemberId";
    public const string PurposeId = "purposeId";
    public const string DeploymentId = "deploymentId";
    public const string Priority = "priority";
    public const string RequestingUnitId = "requestingUnitId";
    public const string TargetCompletionDate = "targetCompletionDate";
    public const string Remarks = "remarks";
    public const string Version = "version";
    public const string RenewsRecordId = "renewsRecordId";

    public const string Search = "search";
    public const string Page = "page";
    public const string PageSize = "pageSize";
}

/// <summary>Field errors keyed by <see cref="MedicalRequestFields"/>; the shape of <c>ValidationProblemDetails.errors</c>.</summary>
public sealed class FieldErrors
{
    private readonly Dictionary<string, List<string>> errors = new(StringComparer.Ordinal);

    public bool IsEmpty => errors.Count == 0;

    public bool Has(string field) => errors.ContainsKey(field);

    public void Add(string field, string message)
    {
        if (!errors.TryGetValue(field, out var messages))
        {
            errors[field] = messages = [];
        }

        messages.Add(message);
    }

    public IReadOnlyDictionary<string, string[]> ToDictionary() =>
        errors.ToDictionary(e => e.Key, e => e.Value.ToArray(), StringComparer.Ordinal);
}
