using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>The Step 2 rules in both modes (docs/architecture/medical-request-draft.md, sections 11.4 and 11.6).</summary>
public sealed class ServiceCoverageValidatorTests
{
    internal const int Purpose = 1;
    internal const int Peme = 1;
    internal const int Vaccination = 4;
    internal const int Other = 6;
    internal const int PemePackage = 3;

    internal static ServiceCoverageInput Input(
        string? mode = "advance",
        IReadOnlyList<int>? serviceTypeIds = null,
        string? otherText = null,
        int? packageId = PemePackage,
        string? coverage = "CompanyCovered",
        int? share = null,
        uint? version = 5) =>
        new(version, mode, serviceTypeIds ?? [Peme], otherText, packageId, coverage, share);

    /// <summary>Every service type exists; the PEME package is valid for PEME and the purpose; no policy.</summary>
    internal static ServiceCoverageFacts Facts(
        PackageFacts? package = null,
        bool anyValidPackage = true,
        CoverageDefault? policy = null) =>
        new(
            Purpose,
            new Dictionary<int, bool> { [Peme] = false, [Vaccination] = false, [Other] = true },
            package ?? new PackageFacts(PemePackage, true, Purpose, [Peme]),
            anyValidPackage,
            policy);

    private static (ServiceCoverageDetails? Details, FieldErrors Errors) Run(ServiceCoverageInput input, ServiceCoverageFacts? facts = null)
    {
        var errors = new FieldErrors();
        var parsed = ServiceCoverageValidator.CheckShape(input, errors);
        if (parsed is null)
        {
            return (null, errors);
        }

        return (ServiceCoverageValidator.Check(parsed, facts ?? Facts(), errors), errors);
    }

    private static string[] ErrorsFor(FieldErrors errors, string field) =>
        errors.ToDictionary().TryGetValue(field, out var messages) ? messages : [];

    [Fact]
    public void ACompleteStep2_PassesInAdvanceMode()
    {
        var (details, errors) = Run(Input());

        Assert.True(errors.IsEmpty);
        Assert.Equal(Peme, Assert.Single(details!.Services).ServiceTypeId);
        Assert.Equal(PemePackage, details.PackageId);
        Assert.Equal(CoverageType.CompanyCovered, details.CoverageType);
    }

    [Fact]
    public void AnEmptyStep2_PassesInDraftMode()
    {
        var (details, errors) = Run(Input(mode: "draft", serviceTypeIds: [], packageId: null, coverage: null));

        Assert.True(errors.IsEmpty);
        Assert.Empty(details!.Services);
        Assert.Null(details.CoverageType);
    }

    [Fact]
    public void AnEmptyStep2_FailsInAdvanceMode_WithEveryKey()
    {
        var (details, errors) = Run(Input(serviceTypeIds: [], packageId: null, coverage: null));

        Assert.Null(details);
        Assert.Equal([ServiceCoverageValidator.ChooseService], ErrorsFor(errors, ServiceCoverageFields.ServiceTypeIds));
        Assert.Equal([ServiceCoverageValidator.ChoosePackage], ErrorsFor(errors, ServiceCoverageFields.PackageId));
        Assert.Equal([ServiceCoverageValidator.ChooseCoverage], ErrorsFor(errors, ServiceCoverageFields.CoverageType));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Advance")]
    [InlineData("submit")]
    public void TheMode_MustBeDraftOrAdvance(string? mode)
    {
        var (_, errors) = Run(Input(mode: mode));

        Assert.Equal([ServiceCoverageValidator.ChooseMode], ErrorsFor(errors, ServiceCoverageFields.Mode));
    }

    [Fact]
    public void TheVersion_IsRequired()
    {
        var (_, errors) = Run(Input(version: null));

        Assert.True(errors.Has(ServiceCoverageFields.Version));
    }

    [Theory]
    [InlineData("draft")]
    [InlineData("advance")]
    public void TypesAndLengths_AreCheckedInBothModes(string mode)
    {
        var (_, errors) = Run(Input(mode: mode, serviceTypeIds: [0], otherText: new string('x', 201), packageId: -1, coverage: "Free"));

        Assert.Equal([ServiceCoverageValidator.ServiceUnavailable], ErrorsFor(errors, ServiceCoverageFields.ServiceTypeIds));
        Assert.Equal(["At most 200 characters."], ErrorsFor(errors, ServiceCoverageFields.OtherServiceText));
        Assert.Equal([ServiceCoverageValidator.PackageUnavailable], ErrorsFor(errors, ServiceCoverageFields.PackageId));
        Assert.Equal([ServiceCoverageValidator.ChooseCoverage], ErrorsFor(errors, ServiceCoverageFields.CoverageType));
    }

    [Theory]
    [InlineData("draft")]
    [InlineData("advance")]
    public void UnknownServicesAndPackages_AreRefusedInBothModes(string mode)
    {
        var facts = Facts() with { ActiveServiceTypes = new Dictionary<int, bool> { [Vaccination] = false } };
        var (_, errors) = Run(Input(mode: mode, serviceTypeIds: [Peme], packageId: 99), facts);

        Assert.Equal([ServiceCoverageValidator.ServiceUnavailable], ErrorsFor(errors, ServiceCoverageFields.ServiceTypeIds));
        Assert.Equal([ServiceCoverageValidator.PackageUnavailable], ErrorsFor(errors, ServiceCoverageFields.PackageId));
    }

    [Fact]
    public void DuplicateServices_CountOnce()
    {
        var (details, errors) = Run(Input(serviceTypeIds: [Peme, Peme]));

        Assert.True(errors.IsEmpty);
        Assert.Single(details!.Services);
    }

    [Fact]
    public void OtherMedical_NeedsItsText_OnlyInAdvanceMode()
    {
        var (_, advance) = Run(Input(serviceTypeIds: [Peme, Other], otherText: "   "));
        var (draft, draftErrors) = Run(Input(mode: "draft", serviceTypeIds: [Peme, Other], otherText: null));

        Assert.Equal([ServiceCoverageValidator.DescribeOtherService], ErrorsFor(advance, ServiceCoverageFields.OtherServiceText));
        Assert.True(draftErrors.IsEmpty);
        Assert.NotNull(draft);
    }

    [Fact]
    public void TheOtherText_IsStoredOnlyOnTheOtherService()
    {
        var (details, _) = Run(Input(serviceTypeIds: [Peme, Other], otherText: "  Dental check  "));
        var (withoutOther, _) = Run(Input(serviceTypeIds: [Peme], otherText: "Dental check"));

        Assert.Equal("Dental check", details!.Services.Single(s => s.ServiceTypeId == Other).OtherText);
        Assert.Null(details.Services.Single(s => s.ServiceTypeId == Peme).OtherText);
        Assert.All(withoutOther!.Services, s => Assert.Null(s.OtherText));
    }

    [Fact]
    public void APackageForOtherServices_IsAMismatchInAdvanceMode_ButAllowedInADraft()
    {
        var (_, advance) = Run(Input(serviceTypeIds: [Vaccination]));
        var (draft, draftErrors) = Run(Input(mode: "draft", serviceTypeIds: [Vaccination]));

        Assert.Equal([ServiceCoverageValidator.PackageMismatch], ErrorsFor(advance, ServiceCoverageFields.PackageId));
        Assert.True(draftErrors.IsEmpty);
        Assert.Equal(PemePackage, draft!.PackageId);
    }

    [Fact]
    public void APackageForAnotherPurpose_IsAMismatch()
    {
        var (_, errors) = Run(Input(), Facts(new PackageFacts(PemePackage, true, Purpose + 1, [Peme])));

        Assert.Equal([ServiceCoverageValidator.PackageMismatch], ErrorsFor(errors, ServiceCoverageFields.PackageId));
    }

    [Fact]
    public void AnInactivePackage_IsUnavailableInAdvanceMode()
    {
        var (_, errors) = Run(Input(), Facts(new PackageFacts(PemePackage, false, Purpose, [Peme])));

        Assert.Equal([ServiceCoverageValidator.PackageUnavailable], ErrorsFor(errors, ServiceCoverageFields.PackageId));
    }

    [Fact]
    public void WithoutAnyValidPackage_NoPackageIsRequired()
    {
        var (details, errors) = Run(Input(serviceTypeIds: [Vaccination], packageId: null), Facts(anyValidPackage: false));

        Assert.True(errors.IsEmpty);
        Assert.Null(details!.PackageId);
    }

    [Fact]
    public void PartialCoverage_NeedsTheShare_InAdvanceMode()
    {
        var (_, errors) = Run(Input(coverage: "PartiallyCovered", share: null));
        var (draft, draftErrors) = Run(Input(mode: "draft", coverage: "PartiallyCovered", share: null));

        Assert.Equal([ServiceCoverageValidator.EnterCompanyShare], ErrorsFor(errors, ServiceCoverageFields.CompanySharePercent));
        Assert.True(draftErrors.IsEmpty);
        Assert.NotNull(draft);
    }

    [Theory]
    [InlineData("draft", 0)]
    [InlineData("draft", 100)]
    [InlineData("advance", -5)]
    [InlineData("advance", 150)]
    public void TheShare_MustBeOneTo99_InBothModes(string mode, int share)
    {
        var (_, errors) = Run(Input(mode: mode, coverage: "PartiallyCovered", share: share));

        Assert.Equal([ServiceCoverageValidator.CompanyShareRange], ErrorsFor(errors, ServiceCoverageFields.CompanySharePercent));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(99)]
    public void TheShareLimits_AreAllowed(int share)
    {
        var (details, errors) = Run(Input(coverage: "PartiallyCovered", share: share));

        Assert.True(errors.IsEmpty);
        Assert.Equal(share, details!.CompanySharePercent);
    }

    [Fact]
    public void TheShare_IsIgnoredForOtherCoverage()
    {
        var (details, errors) = Run(Input(coverage: "SelfPay", share: 500));

        Assert.True(errors.IsEmpty);
        Assert.Null(details!.CompanySharePercent);
    }

    [Fact]
    public void ChoosingThePolicyDefault_IsNotAnOverride()
    {
        var policy = new CoverageDefault(CoverageType.CompanyCovered, null, CoveragePolicySource.Client);

        var (details, _) = Run(Input(coverage: "CompanyCovered"), Facts(policy: policy));

        Assert.False(details!.OverriddenFromPolicy);
    }

    [Fact]
    public void ChoosingOtherwiseThanThePolicy_IsAnOverride()
    {
        var policy = new CoverageDefault(CoverageType.CompanyCovered, null, CoveragePolicySource.Purpose);

        var (details, _) = Run(Input(coverage: "SelfPay"), Facts(policy: policy));

        Assert.True(details!.OverriddenFromPolicy);
    }

    [Fact]
    public void OverrideRules()
    {
        var partial60 = new CoverageDefault(CoverageType.PartiallyCovered, 60, CoveragePolicySource.Purpose);

        Assert.False(ServiceCoverageValidator.IsOverridden(partial60, CoverageType.PartiallyCovered, 60));
        Assert.True(ServiceCoverageValidator.IsOverridden(partial60, CoverageType.PartiallyCovered, 70));
        Assert.True(ServiceCoverageValidator.IsOverridden(partial60, CoverageType.CompanyCovered, null));
        Assert.False(ServiceCoverageValidator.IsOverridden(partial60, null, null));
        Assert.False(ServiceCoverageValidator.IsOverridden(null, CoverageType.SelfPay, null));
    }

    [Fact]
    public void IsComplete_AppliesTheAdvanceRules_ToStoredValues()
    {
        var complete = new ParsedServiceCoverage(ServiceCoverageMode.Draft, [Peme], null, PemePackage, CoverageType.CompanyCovered, null);
        var withoutCoverage = complete with { CoverageType = null };

        Assert.True(ServiceCoverageValidator.IsComplete(complete, Facts()));
        Assert.False(ServiceCoverageValidator.IsComplete(withoutCoverage, Facts()));
    }
}
