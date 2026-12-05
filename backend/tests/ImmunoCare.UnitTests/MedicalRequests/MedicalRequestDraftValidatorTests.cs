using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.Application.MedicalRequests.MedicalRequestFields;

namespace ImmunoCare.UnitTests.MedicalRequests;

public sealed class MedicalRequestDraftValidatorTests
{
    private static readonly DateOnly Today = MedicalRequestDraftTests.Today;

    internal static MedicalRequestDraftInput Valid() => new(
        RequestType: "MedicalService",
        RequestTypeOtherText: null,
        CrewMemberId: 458,
        PurposeId: 1,
        DeploymentId: 31,
        Priority: "Standard",
        RequestingUnitId: 2,
        TargetCompletionDate: Today.AddDays(10),
        Remarks: "For PEME and regulatory clearance.");

    internal static readonly DraftReferenceFacts AllFound = new(true, MedicalRequestType.Peme, true, true);

    private static IReadOnlyDictionary<string, string[]> ShapeErrors(MedicalRequestDraftInput input, bool requireVersion = false)
    {
        var errors = new FieldErrors();
        var parsed = MedicalRequestDraftValidator.CheckShape(input, Today, requireVersion, errors);
        Assert.Equal(errors.IsEmpty, parsed is not null);
        return errors.ToDictionary();
    }

    [Fact]
    public void AValidDraft_HasNoErrors()
    {
        var errors = new FieldErrors();
        var parsed = MedicalRequestDraftValidator.CheckShape(Valid(), Today, requireVersion: false, errors);

        Assert.NotNull(parsed);
        var details = MedicalRequestDraftValidator.CheckReferences(parsed, AllFound, errors);
        Assert.True(errors.IsEmpty);
        Assert.Equal(MedicalRequestType.Peme, details!.ReportingType);
        Assert.Equal(MedicalRequestKind.MedicalService, details.RequestType);
    }

    [Fact]
    public void AnEmptyForm_ReportsEveryRequiredField_UnderTheContractKeys()
    {
        var errors = ShapeErrors(new MedicalRequestDraftInput(null, null, null, null, null, null, null, null, null), requireVersion: true);

        Assert.Equal(
            new[] { CrewMemberId, Priority, PurposeId, RequestType, RequestingUnitId, TargetCompletionDate, MedicalRequestFields.Version }.Order(),
            errors.Keys.Order());
        Assert.Equal(MedicalRequestDraftValidator.ChooseRequestType, Assert.Single(errors[RequestType]));
    }

    [Theory]
    [InlineData("medicalService")]
    [InlineData("0")]
    [InlineData("Emergency")]
    [InlineData("")]
    public void RequestType_MustBeAnExactName(string value) =>
        Assert.True(ShapeErrors(Valid() with { RequestType = value }).ContainsKey(RequestType));

    [Theory]
    [InlineData("urgent")]
    [InlineData("2")]
    [InlineData("High")]
    public void Priority_MustBeAnExactName(string value) =>
        Assert.True(ShapeErrors(Valid() with { Priority = value }).ContainsKey(Priority));

    [Fact]
    public void Other_NeedsADescription_OfAtMost200Characters()
    {
        Assert.Equal(
            MedicalRequestDraftValidator.DescribeRequestType,
            Assert.Single(ShapeErrors(Valid() with { RequestType = "Other", RequestTypeOtherText = "   " })[RequestTypeOtherText]));
        Assert.Equal(
            MedicalRequestDraftValidator.TooLong(200),
            Assert.Single(ShapeErrors(Valid() with { RequestType = "Other", RequestTypeOtherText = new string('x', 201) })[RequestTypeOtherText]));
        Assert.Empty(ShapeErrors(Valid() with { RequestType = "Other", RequestTypeOtherText = new string('x', 200) }));
    }

    [Fact]
    public void TheDescription_IsIgnoredForOtherTypes()
    {
        var errors = new FieldErrors();
        var parsed = MedicalRequestDraftValidator.CheckShape(
            Valid() with { RequestType = "FollowUp", RequestTypeOtherText = new string('x', 300) }, Today, false, errors);

        Assert.True(errors.IsEmpty);
        Assert.Null(parsed!.RequestTypeOtherText);
    }

    [Fact]
    public void TheTargetDate_MayBeToday_ButNotInThePast()
    {
        Assert.Empty(ShapeErrors(Valid() with { TargetCompletionDate = Today }));
        Assert.Equal(
            MedicalRequestDraftValidator.TargetDateInPast,
            Assert.Single(ShapeErrors(Valid() with { TargetCompletionDate = Today.AddDays(-1) })[TargetCompletionDate]));
    }

    [Fact]
    public void Remarks_AreAtMost500Characters_AfterTrimming()
    {
        Assert.Empty(ShapeErrors(Valid() with { Remarks = $"  {new string('x', 500)}  " }));
        Assert.True(ShapeErrors(Valid() with { Remarks = new string('x', 501) }).ContainsKey(Remarks));
    }

    [Fact]
    public void TheDeployment_IsOptional_ButNotZero()
    {
        Assert.Empty(ShapeErrors(Valid() with { DeploymentId = null }));
        Assert.True(ShapeErrors(Valid() with { DeploymentId = 0 }).ContainsKey(DeploymentId));
    }

    [Fact]
    public void AnUpdate_NeedsTheVersion()
    {
        Assert.True(ShapeErrors(Valid(), requireVersion: true).ContainsKey(MedicalRequestFields.Version));
        Assert.Empty(ShapeErrors(Valid() with { Version = 884213 }, requireVersion: true));
    }

    [Fact]
    public void References_ThatAreNotAvailable_AreReportedOnTheirFields()
    {
        var errors = new FieldErrors();
        var parsed = MedicalRequestDraftValidator.CheckShape(Valid(), Today, false, errors)!;

        var details = MedicalRequestDraftValidator.CheckReferences(parsed, new DraftReferenceFacts(false, null, false, false), errors);

        Assert.Null(details);
        Assert.Equal(
            new[] { CrewMemberId, DeploymentId, PurposeId, RequestingUnitId }.Order(),
            errors.ToDictionary().Keys.Order());
    }

    [Fact]
    public void NoDeployment_NeedsNoDeploymentMatch()
    {
        var errors = new FieldErrors();
        var parsed = MedicalRequestDraftValidator.CheckShape(Valid() with { DeploymentId = null }, Today, false, errors)!;

        Assert.NotNull(MedicalRequestDraftValidator.CheckReferences(parsed, AllFound with { DeploymentMatchesCrewMember = false }, errors));
    }
}
