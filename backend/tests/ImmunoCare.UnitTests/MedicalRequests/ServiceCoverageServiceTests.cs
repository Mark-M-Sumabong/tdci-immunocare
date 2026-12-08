using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.ServiceCoverageValidatorTests;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>The Step 2 save, the lookup query, the package recommendation stub and the standard data.</summary>
public sealed class ServiceCoverageServiceTests
{
    private sealed class FakeStore : IServiceCoverageStore
    {
        public ServiceCoverageFacts? Facts { get; set; } = ServiceCoverageValidatorTests.Facts();

        public DraftUpdateOutcome UpdateOutcome { get; set; } = new(DraftSaveOutcome.Saved, new DraftSaved(7, "MR-2026-000007", MedicalRequestStage.Draft, 6));

        public int FactLookups { get; private set; }

        public ServiceCoverageDetails? Saved { get; private set; }

        public uint? SavedVersion { get; private set; }

        public Task<ServiceCoverageFacts?> GetFactsAsync(int draftId, ParsedServiceCoverage parsed, CancellationToken cancellationToken)
        {
            FactLookups++;
            return Task.FromResult(Facts);
        }

        public Task<DraftUpdateOutcome> UpdateAsync(int draftId, uint version, ServiceCoverageDetails details, CancellationToken cancellationToken)
        {
            SavedVersion = version;
            Saved = details;
            return Task.FromResult(UpdateOutcome);
        }

        public Task<ServiceCoverageView?> GetViewAsync(int draftId, CancellationToken cancellationToken) =>
            Task.FromResult<ServiceCoverageView?>(null);
    }

    [Fact]
    public async Task Update_SavesValidValues_WithTheVersion()
    {
        var store = new FakeStore();

        var result = await new ServiceCoverageDraftService(store).UpdateAsync(7, Input(), CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.Saved, result.Outcome);
        Assert.Equal(6u, result.Saved!.Version);
        Assert.Equal(5u, store.SavedVersion);
        Assert.Equal(PemePackage, store.Saved!.PackageId);
    }

    [Fact]
    public async Task Update_WorksOutTheOverride_FromThePolicy()
    {
        var store = new FakeStore
        {
            Facts = Facts(policy: new CoverageDefault(CoverageType.CompanyCovered, null, CoveragePolicySource.Client)),
        };

        await new ServiceCoverageDraftService(store).UpdateAsync(7, Input(coverage: "PartiallyCovered", share: 50), CancellationToken.None);

        Assert.True(store.Saved!.OverriddenFromPolicy);
    }

    [Fact]
    public async Task Update_WithShapeErrors_DoesNotLookAnythingUp()
    {
        var store = new FakeStore();

        var result = await new ServiceCoverageDraftService(store).UpdateAsync(7, Input(mode: null), CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.Invalid, result.Outcome);
        Assert.True(result.Errors!.ContainsKey(ServiceCoverageFields.Mode));
        Assert.Equal(0, store.FactLookups);
        Assert.Null(store.Saved);
    }

    [Fact]
    public async Task Update_OfAnInvisibleDraft_IsNotFound()
    {
        var store = new FakeStore { Facts = null };

        var result = await new ServiceCoverageDraftService(store).UpdateAsync(7, Input(), CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.NotFound, result.Outcome);
        Assert.Null(store.Saved);
    }

    [Fact]
    public async Task Update_WithRuleErrors_SavesNothing()
    {
        var store = new FakeStore();

        var result = await new ServiceCoverageDraftService(store).UpdateAsync(7, Input(serviceTypeIds: []), CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.Invalid, result.Outcome);
        Assert.True(result.Errors!.ContainsKey(ServiceCoverageFields.ServiceTypeIds));
        Assert.Null(store.Saved);
    }

    [Fact]
    public async Task Update_PassesOnAStaleVersion()
    {
        var store = new FakeStore { UpdateOutcome = new DraftUpdateOutcome(DraftSaveOutcome.StaleVersion) };

        var result = await new ServiceCoverageDraftService(store).UpdateAsync(7, Input(), CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.StaleVersion, result.Outcome);
    }

    [Fact]
    public void PackageQuery_NeedsAPurpose_AndValidIds()
    {
        var errors = new FieldErrors();

        Assert.Null(PackageQuery.Create([0], null, errors));
        Assert.True(errors.Has(ServiceCoverageFields.PurposeId));
        Assert.True(errors.Has(ServiceCoverageFields.ServiceTypeIds));
    }

    [Fact]
    public void PackageQuery_DropsDuplicates()
    {
        var query = PackageQuery.Create([Peme, Peme, Vaccination], 1, new FieldErrors());

        Assert.Equal([Peme, Vaccination], query!.ServiceTypeIds);
    }

    [Fact]
    public void CoverageDefault_FromPolicies_SaysWhereItComesFrom()
    {
        CoveragePolicy[] policies =
        [
            new() { PurposeId = null, CoverageType = CoverageType.CompanyCovered, CompanySharePercent = 40 },
            new() { PurposeId = 2, CoverageType = CoverageType.PartiallyCovered, CompanySharePercent = 60 },
        ];

        var client = CoverageDefault.From(policies, 1)!;
        var purpose = CoverageDefault.From(policies, 2)!;

        Assert.Equal(new CoverageDefault(CoverageType.CompanyCovered, null, CoveragePolicySource.Client), client);
        Assert.Equal(new CoverageDefault(CoverageType.PartiallyCovered, 60, CoveragePolicySource.Purpose), purpose);
        Assert.Equal("purpose", CoverageDefaultView.Of(purpose).Source);
        Assert.Equal(CoverageDefaultView.None, CoverageDefaultView.Of(null));
    }

    [Fact]
    public void PackageRecommendation_PemeGetsTheSeafarerPackage()
    {
        Assert.Equal(StandardServiceCoverage.SeafarerPemePackageCode, PackageRecommendationRules.PackageCodeFor(" peme "));
        Assert.Null(PackageRecommendationRules.PackageCodeFor(StandardLookups.VaccinationCode));

        var recommendation = PackageRecommendationRules.For(new PackageOption(3, StandardServiceCoverage.SeafarerPemePackageCode, "Standard PEME", [Peme]));

        Assert.Equal(new NamedReference(3, "Standard PEME"), recommendation.Package);
        Assert.Equal([Peme], recommendation.ServiceTypeIds);
        Assert.Equal(3, recommendation.Highlights.Count);
        Assert.Equal(PackageRecommendation.None, PackageRecommendationRules.For(null));
    }

    [Fact]
    public void StandardServiceTypes_UseThePurposeCodes()
    {
        Assert.Equal(
            StandardLookups.Purposes.Select(p => p.Code).Order(),
            StandardServiceCoverage.ServiceTypes.Select(s => s.Code).Order());
        Assert.Equal(StandardLookups.OtherCode, Assert.Single(StandardServiceCoverage.ServiceTypes, s => s.RequiresOtherText).Code);
    }

    [Fact]
    public void ThePemePackage_CoversPeme_AndMarksTheDrugTestConditional()
    {
        var package = Assert.Single(StandardServiceCoverage.Packages);

        Assert.Equal([StandardLookups.PemeCode], package.ServiceTypeCodes);
        Assert.Equal(StandardLookups.PemeCode, package.PurposeCode);
        Assert.Equal(9, package.Inclusions.Count);
        Assert.Equal("Drug & Alcohol Test", Assert.Single(package.Inclusions, i => i.IsConditional).Name);
    }

    [Fact]
    public void ThePemePackage_HasAKindPerInclusion_WithTheEvaluationAndTwoDeliverables()
    {
        var package = Assert.Single(StandardServiceCoverage.Packages);

        Assert.Equal(
            [
                ProcedureKind.Examination, ProcedureKind.Laboratory, ProcedureKind.Imaging, ProcedureKind.Diagnostic,
                ProcedureKind.Examination, ProcedureKind.DrugTest, ProcedureKind.Evaluation, ProcedureKind.Deliverable,
                ProcedureKind.Deliverable,
            ],
            package.Inclusions.Select(i => i.Kind));
        Assert.Equal(StandardServiceCoverage.FitToWorkEvaluation, Assert.Single(package.Inclusions, i => i.Kind == ProcedureKind.Evaluation).Name);
    }
}
