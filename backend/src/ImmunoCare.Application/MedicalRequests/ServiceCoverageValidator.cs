using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>
/// The Step 2 rules (docs/architecture/medical-request-draft.md, sections 11.4 and 11.6), in two passes like Step 1:
/// <list type="number">
/// <item><see cref="CheckShape"/>: what can be decided from the input alone, the same in both modes.</item>
/// <item><see cref="Check"/>: references and, in advance mode, completeness, from facts the store looked up.</item>
/// </list>
/// The frontend form applies the same rules.
/// </summary>
public static class ServiceCoverageValidator
{
    public const string ChooseMode = "Choose draft or advance.";
    public const string ChooseService = "Choose at least one medical service.";
    public const string ServiceUnavailable = "A selected service is not available.";
    public const string DescribeOtherService = "Describe the other medical service.";
    public const string ChoosePackage = "Choose a procedure or package.";
    public const string PackageMismatch = "This package does not match the selected services.";
    public const string PackageUnavailable = "This package is not available.";
    public const string ChooseCoverage = "Choose the coverage.";
    public const string EnterCompanyShare = "Enter the company share.";
    public const string CompanyShareRange = "The company share must be between 1 and 99%.";

    /// <summary>
    /// Checks everything that needs no data lookup. Duplicate service ids count once. Returns the parsed values
    /// when there are no errors, else null.
    /// </summary>
    public static ParsedServiceCoverage? CheckShape(ServiceCoverageInput input, FieldErrors errors)
    {
        var mode = input.Mode switch
        {
            "draft" => ServiceCoverageMode.Draft,
            "advance" => ServiceCoverageMode.Advance,
            _ => (ServiceCoverageMode?)null,
        };
        if (mode is null)
        {
            errors.Add(ServiceCoverageFields.Mode, ChooseMode);
        }

        if (input.Version is null)
        {
            errors.Add(ServiceCoverageFields.Version, MedicalRequestDraftValidator.VersionRequired);
        }

        var serviceTypeIds = (input.ServiceTypeIds ?? []).Distinct().ToList();
        if (serviceTypeIds.Any(id => id <= 0))
        {
            errors.Add(ServiceCoverageFields.ServiceTypeIds, ServiceUnavailable);
        }

        var otherText = MedicalRequestText.Normalize(input.OtherServiceText);
        if (otherText?.Length > MedicalRequestService.OtherTextMaxLength)
        {
            errors.Add(ServiceCoverageFields.OtherServiceText, MedicalRequestDraftValidator.TooLong(MedicalRequestService.OtherTextMaxLength));
        }

        if (input.PackageId is <= 0)
        {
            errors.Add(ServiceCoverageFields.PackageId, PackageUnavailable);
        }

        CoverageType? coverage = null;
        if (input.CoverageType is not null)
        {
            coverage = MedicalRequestDraftValidator.ParseEnum<CoverageType>(input.CoverageType);
            if (coverage is null)
            {
                errors.Add(ServiceCoverageFields.CoverageType, ChooseCoverage);
            }
        }

        // The share only counts for partial coverage; for any other coverage it is ignored and stored as null.
        var share = coverage == CoverageType.PartiallyCovered ? input.CompanySharePercent : null;
        if (share is < MedicalRequest.MinCompanySharePercent or > MedicalRequest.MaxCompanySharePercent)
        {
            errors.Add(ServiceCoverageFields.CompanySharePercent, CompanyShareRange);
        }

        return errors.IsEmpty
            ? new ParsedServiceCoverage(mode!.Value, serviceTypeIds, otherText, input.PackageId, coverage, share)
            : null;
    }

    /// <summary>
    /// Adds the errors the looked-up facts reveal (and, in advance mode, what is missing). Returns the values to
    /// save when there are none, else null.
    /// </summary>
    public static ServiceCoverageDetails? Check(ParsedServiceCoverage parsed, ServiceCoverageFacts facts, FieldErrors errors)
    {
        var advance = parsed.Mode == ServiceCoverageMode.Advance;

        if (parsed.ServiceTypeIds.Any(id => !facts.ActiveServiceTypes.ContainsKey(id)))
        {
            errors.Add(ServiceCoverageFields.ServiceTypeIds, ServiceUnavailable);
        }
        else if (advance && parsed.ServiceTypeIds.Count == 0)
        {
            errors.Add(ServiceCoverageFields.ServiceTypeIds, ChooseService);
        }

        // The description only counts when a service that needs one ("Other Medical") is selected.
        var needsOtherText = parsed.ServiceTypeIds.Any(id => facts.ActiveServiceTypes.GetValueOrDefault(id));
        var otherText = needsOtherText ? parsed.OtherServiceText : null;
        if (advance && needsOtherText && otherText is null)
        {
            errors.Add(ServiceCoverageFields.OtherServiceText, DescribeOtherService);
        }

        if (parsed.PackageId is not null)
        {
            if (facts.Package is not { } package || package.Id != parsed.PackageId)
            {
                errors.Add(ServiceCoverageFields.PackageId, PackageUnavailable);
            }
            else if (advance && !package.IsActive)
            {
                errors.Add(ServiceCoverageFields.PackageId, PackageUnavailable);
            }
            else if (advance && !MedicalPackage.IsValidFor(package.IsActive, package.PurposeId, package.ServiceTypeIds, facts.PurposeId, parsed.ServiceTypeIds))
            {
                errors.Add(ServiceCoverageFields.PackageId, PackageMismatch);
            }
        }
        else if (advance && facts.AnyValidPackage)
        {
            // A package is required only when one exists for these services and this purpose (11.10, question 2).
            errors.Add(ServiceCoverageFields.PackageId, ChoosePackage);
        }

        if (advance && parsed.CoverageType is null)
        {
            errors.Add(ServiceCoverageFields.CoverageType, ChooseCoverage);
        }
        else if (advance && parsed.CoverageType == CoverageType.PartiallyCovered && parsed.CompanySharePercent is null)
        {
            errors.Add(ServiceCoverageFields.CompanySharePercent, EnterCompanyShare);
        }

        if (!errors.IsEmpty)
        {
            return null;
        }

        var services = parsed.ServiceTypeIds
            .Select(id => new SelectedService(id, facts.ActiveServiceTypes[id] ? otherText : null))
            .ToList();
        return new ServiceCoverageDetails(
            services,
            parsed.PackageId,
            parsed.CoverageType,
            parsed.CompanySharePercent,
            IsOverridden(facts.Policy, parsed.CoverageType, parsed.CompanySharePercent));
    }

    /// <summary>
    /// Whether a draft's stored Step 2 values pass the advance rules (<c>serviceCoverageComplete</c> in GET .../drafts/{id}).
    /// </summary>
    public static bool IsComplete(ParsedServiceCoverage stored, ServiceCoverageFacts facts) =>
        Check(stored with { Mode = ServiceCoverageMode.Advance }, facts, new FieldErrors()) is not null;

    /// <summary>
    /// The chosen coverage differs from the client's policy default: another coverage type, or another company
    /// share for partial coverage. False when there is no policy or no coverage yet.
    /// </summary>
    public static bool IsOverridden(CoverageDefault? policy, CoverageType? coverage, int? companySharePercent) =>
        policy is not null
        && coverage is not null
        && (coverage != policy.CoverageType
            || (coverage == CoverageType.PartiallyCovered && companySharePercent != policy.CompanySharePercent));
}

/// <summary>Step 2 input that passed <see cref="ServiceCoverageValidator.CheckShape"/>; references not yet checked.</summary>
/// <param name="CompanySharePercent">Only with partial coverage; otherwise null.</param>
public sealed record ParsedServiceCoverage(
    ServiceCoverageMode Mode,
    IReadOnlyList<int> ServiceTypeIds,
    string? OtherServiceText,
    int? PackageId,
    CoverageType? CoverageType,
    int? CompanySharePercent);

/// <summary>What the store found about a draft and its Step 2 references, all within the current client.</summary>
/// <param name="PurposeId">The draft's purpose (Step 1).</param>
/// <param name="ActiveServiceTypes">
/// The requested service types that exist in the client and are active, each with whether it needs a description.
/// </param>
/// <param name="Package">The requested package, if one was requested and it exists in the client; otherwise null.</param>
/// <param name="AnyValidPackage">At least one package is valid for the selected services and the draft's purpose.</param>
/// <param name="Policy">The client's coverage policy for the draft's purpose, if any.</param>
public sealed record ServiceCoverageFacts(
    int PurposeId,
    IReadOnlyDictionary<int, bool> ActiveServiceTypes,
    PackageFacts? Package,
    bool AnyValidPackage,
    CoverageDefault? Policy);

/// <summary>A package as far as validation needs it.</summary>
public sealed record PackageFacts(int Id, bool IsActive, int? PurposeId, IReadOnlyList<int> ServiceTypeIds);
