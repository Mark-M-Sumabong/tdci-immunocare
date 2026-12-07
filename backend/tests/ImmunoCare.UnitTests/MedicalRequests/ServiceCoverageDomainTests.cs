using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>Step 2's guarantees in the domain: the entity's invariants, package validity and the policy lookup.</summary>
public sealed class ServiceCoverageDomainTests
{
    private const int Peme = 1;
    private const int Vaccination = 4;
    private const int Other = 6;

    private static MedicalRequest Draft() =>
        MedicalRequest.CreateDraft("MR-2026-000123", MedicalRequestDraftTests.Details(), MedicalRequestDraftTests.Today);

    private static ServiceCoverageDetails Details(
        IReadOnlyList<SelectedService>? services = null,
        int? packageId = 3,
        CoverageType? coverage = CoverageType.CompanyCovered,
        int? share = null,
        bool overridden = false) =>
        new(services ?? [new SelectedService(Peme, null)], packageId, coverage, share, overridden);

    [Fact]
    public void UpdateServiceCoverage_SetsEveryValue()
    {
        var request = Draft();

        request.UpdateServiceCoverage(Details(
            [new SelectedService(Peme, null), new SelectedService(Other, "  Dental check  ")],
            coverage: CoverageType.PartiallyCovered,
            share: 70,
            overridden: true));

        Assert.Equal([Peme, Other], request.Services.Select(s => s.ServiceTypeId));
        Assert.Equal("Dental check", request.Services.Single(s => s.ServiceTypeId == Other).OtherText);
        Assert.Equal(3, request.PackageId);
        Assert.Equal(CoverageType.PartiallyCovered, request.CoverageType);
        Assert.Equal(70, request.CompanySharePercent);
        Assert.True(request.CoverageOverriddenFromPolicy);
    }

    [Fact]
    public void ADraft_MayBeIncomplete()
    {
        var request = Draft();

        request.UpdateServiceCoverage(Details([], packageId: null, coverage: null));

        Assert.Empty(request.Services);
        Assert.Null(request.PackageId);
        Assert.Null(request.CoverageType);
        Assert.False(request.CoverageOverriddenFromPolicy);
    }

    [Fact]
    public void ServicesThatStaySelected_KeepTheirRows()
    {
        var request = Draft();
        request.UpdateServiceCoverage(Details([new SelectedService(Peme, null), new SelectedService(Vaccination, null)]));
        var pemeRow = request.Services.Single(s => s.ServiceTypeId == Peme);

        request.UpdateServiceCoverage(Details([new SelectedService(Peme, null), new SelectedService(Other, "Dental")]));

        Assert.Same(pemeRow, request.Services.Single(s => s.ServiceTypeId == Peme));
        Assert.DoesNotContain(request.Services, s => s.ServiceTypeId == Vaccination);
        Assert.Contains(request.Services, s => s.ServiceTypeId == Other);
    }

    [Fact]
    public void NewServiceRows_BelongToTheRequestsClient()
    {
        var request = Draft();
        request.ClientId = 12;

        request.UpdateServiceCoverage(Details());

        Assert.Equal(12, Assert.Single(request.Services).ClientId);
    }

    [Theory]
    [InlineData(CoverageType.CompanyCovered)]
    [InlineData(CoverageType.SelfPay)]
    public void TheShare_IsKeptOnlyForPartialCoverage(CoverageType coverage)
    {
        var request = Draft();

        request.UpdateServiceCoverage(Details(coverage: coverage, share: 70));

        Assert.Null(request.CompanySharePercent);
    }

    [Fact]
    public void WithoutCoverage_ItIsNeverOverridden()
    {
        var request = Draft();

        request.UpdateServiceCoverage(Details(coverage: null, overridden: true));

        Assert.False(request.CoverageOverriddenFromPolicy);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void AShareOutsideOneTo99_IsRefused(int share)
    {
        var request = Draft();

        Assert.Throws<ArgumentException>(() => request.UpdateServiceCoverage(Details(coverage: CoverageType.PartiallyCovered, share: share)));
    }

    [Fact]
    public void InvalidValues_AreRefused()
    {
        var request = Draft();

        Assert.Throws<ArgumentException>(() => request.UpdateServiceCoverage(Details([new SelectedService(Peme, null), new SelectedService(Peme, null)])));
        Assert.Throws<ArgumentException>(() => request.UpdateServiceCoverage(Details([new SelectedService(0, null)])));
        Assert.Throws<ArgumentException>(() => request.UpdateServiceCoverage(Details([new SelectedService(Other, new string('x', 201))])));
        Assert.Throws<ArgumentException>(() => request.UpdateServiceCoverage(Details(packageId: 0)));
        Assert.Throws<ArgumentException>(() => request.UpdateServiceCoverage(Details(coverage: (CoverageType)42)));
    }

    [Fact]
    public void OnlyDrafts_CanBeChanged()
    {
        var request = Draft();
        request.Stage = MedicalRequestStage.PendingApproval;

        Assert.Throws<InvalidOperationException>(() => request.UpdateServiceCoverage(Details()));
    }

    [Fact]
    public void ThePackageIsValid_WhenAllItsServicesAreSelected_AndThePurposeFits()
    {
        Assert.True(MedicalPackage.IsValidFor(true, 1, [Peme], 1, [Peme]));
        Assert.True(MedicalPackage.IsValidFor(true, 1, [Peme], 1, [Peme, Vaccination]));
        Assert.True(MedicalPackage.IsValidFor(true, null, [Peme], 2, [Peme]));
    }

    [Fact]
    public void ThePackageIsInvalid_ForAnotherPurpose_MissingServices_OrWhenInactive()
    {
        Assert.False(MedicalPackage.IsValidFor(true, 1, [Peme], 2, [Peme]));
        Assert.False(MedicalPackage.IsValidFor(true, 1, [Peme, Vaccination], 1, [Peme]));
        Assert.False(MedicalPackage.IsValidFor(true, 1, [Peme], 1, []));
        Assert.False(MedicalPackage.IsValidFor(false, 1, [Peme], 1, [Peme]));
        Assert.False(MedicalPackage.IsValidFor(true, null, [], 1, [Peme]));
    }

    [Fact]
    public void ThePurposesOwnPolicy_WinsOverTheClientDefault()
    {
        CoveragePolicy[] policies =
        [
            new() { PurposeId = null, CoverageType = CoverageType.CompanyCovered },
            new() { PurposeId = 1, CoverageType = CoverageType.PartiallyCovered, CompanySharePercent = 60 },
        ];

        Assert.Equal(CoverageType.PartiallyCovered, CoveragePolicy.Resolve(policies, 1)!.CoverageType);
        Assert.Equal(CoverageType.CompanyCovered, CoveragePolicy.Resolve(policies, 2)!.CoverageType);
    }

    [Fact]
    public void InactivePolicies_AreIgnored_AndNoPolicyMeansNone()
    {
        CoveragePolicy[] policies =
        [
            new() { PurposeId = 1, CoverageType = CoverageType.SelfPay, IsActive = false },
        ];

        Assert.Null(CoveragePolicy.Resolve(policies, 1));
        Assert.Null(CoveragePolicy.Resolve([], 1));
    }
}
