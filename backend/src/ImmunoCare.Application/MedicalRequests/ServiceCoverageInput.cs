namespace ImmunoCare.Application.MedicalRequests;

/// <summary>
/// Step 2 of the Create Medical Request wizard, as the browser sends it (PUT .../drafts/{id}/service-coverage).
/// Everything is optional here so that a missing or malformed value becomes a field error with the contract's key;
/// <see cref="Mode"/> and <see cref="CoverageType"/> arrive as text and are checked by <see cref="ServiceCoverageValidator"/>.
/// </summary>
/// <param name="Version">The concurrency token the draft had when it was loaded.</param>
/// <param name="Mode"><c>draft</c> (Save as Draft) or <c>advance</c> (Next): see <see cref="ServiceCoverageMode"/>.</param>
public sealed record ServiceCoverageInput(
    uint? Version,
    string? Mode,
    IReadOnlyList<int>? ServiceTypeIds,
    string? OtherServiceText,
    int? PackageId,
    string? CoverageType,
    int? CompanySharePercent);

/// <summary>How strictly Step 2 is checked (docs/architecture/medical-request-draft.md, section 11.4).</summary>
public enum ServiceCoverageMode
{
    /// <summary>Save as Draft: Step 2 may be incomplete; only types, lengths and references are checked.</summary>
    Draft,

    /// <summary>Next: Step 2 must be complete and consistent.</summary>
    Advance,
}

/// <summary>Field keys of Step 2's validation errors: the camelCase JSON names of <see cref="ServiceCoverageInput"/>.</summary>
public static class ServiceCoverageFields
{
    public const string Version = "version";
    public const string Mode = "mode";
    public const string ServiceTypeIds = "serviceTypeIds";
    public const string OtherServiceText = "otherServiceText";
    public const string PackageId = "packageId";
    public const string CoverageType = "coverageType";
    public const string CompanySharePercent = "companySharePercent";
    public const string PurposeId = "purposeId";
}
