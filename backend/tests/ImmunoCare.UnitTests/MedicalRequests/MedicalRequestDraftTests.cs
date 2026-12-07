using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>The entity's own guarantees: an invalid draft cannot exist even if validation is skipped.</summary>
public sealed class MedicalRequestDraftTests
{
    internal static readonly DateOnly Today = new(2026, 12, 5);

    internal static MedicalRequestDraftDetails Details(
        MedicalRequestKind type = MedicalRequestKind.MedicalService,
        string? otherText = null,
        DateOnly? target = null,
        string? remarks = null,
        int? deploymentId = 31) =>
        new(type, otherText, 458, 1, MedicalRequestType.Peme, deploymentId, MedicalRequestPriority.Urgent, 2, target ?? Today.AddDays(10), remarks);

    [Fact]
    public void CreateDraft_SetsEveryDetail_AsADraft()
    {
        var request = MedicalRequest.CreateDraft("MR-2026-000123", Details(remarks: "  For PEME.  "), Today);

        Assert.Equal(MedicalRequestStage.Draft, request.Stage);
        Assert.Equal("MR-2026-000123", request.RequestNumber);
        Assert.Equal(MedicalRequestKind.MedicalService, request.RequestType);
        Assert.Equal(458, request.CrewMemberId);
        Assert.Equal(1, request.PurposeId);
        Assert.Equal(MedicalRequestType.Peme, request.Type);
        Assert.Equal(31, request.DeploymentId);
        Assert.Equal(MedicalRequestPriority.Urgent, request.Priority);
        Assert.Equal(2, request.RequestingUnitId);
        Assert.Equal(Today.AddDays(10), request.TargetCompletionDate);
        Assert.Equal("For PEME.", request.Remarks);
        Assert.Null(request.RequestTypeOtherText);
    }

    [Fact]
    public void TheOtherText_IsKeptOnlyForTypeOther()
    {
        var other = MedicalRequest.CreateDraft("MR-2026-000001", Details(MedicalRequestKind.Other, " Drug test "), Today);
        var service = MedicalRequest.CreateDraft("MR-2026-000002", Details(MedicalRequestKind.MedicalService, "Drug test"), Today);

        Assert.Equal("Drug test", other.RequestTypeOtherText);
        Assert.Null(service.RequestTypeOtherText);
    }

    [Fact]
    public void TodayIsAllowed_ButNotThePast()
    {
        MedicalRequest.CreateDraft("MR-2026-000001", Details(target: Today), Today);

        Assert.Throws<ArgumentException>(() => MedicalRequest.CreateDraft("MR-2026-000002", Details(target: Today.AddDays(-1)), Today));
    }

    [Fact]
    public void InvalidDetails_AreRefused()
    {
        Assert.Throws<ArgumentException>(() => MedicalRequest.CreateDraft("MR-2026-000001", Details(MedicalRequestKind.Other, "  "), Today));
        Assert.Throws<ArgumentException>(() => MedicalRequest.CreateDraft("MR-2026-000001", Details(MedicalRequestKind.Other, new string('x', 201)), Today));
        Assert.Throws<ArgumentException>(() => MedicalRequest.CreateDraft("MR-2026-000001", Details(remarks: new string('x', 501)), Today));
        Assert.Throws<ArgumentException>(() => MedicalRequest.CreateDraft("MR-2026-000001", Details() with { RequestType = (MedicalRequestKind)42 }, Today));
        Assert.Throws<ArgumentException>(() => MedicalRequest.CreateDraft("MR-2026-000001", Details() with { CrewMemberId = 0 }, Today));
        Assert.Throws<ArgumentException>(() => MedicalRequest.CreateDraft("2026-1", Details(), Today));
    }

    [Fact]
    public void UpdateDraft_ReplacesTheDetails_ButKeepsTheNumber()
    {
        var request = MedicalRequest.CreateDraft("MR-2026-000123", Details(remarks: "First"), Today);

        request.UpdateDraft(Details(deploymentId: null, remarks: null) with { Priority = MedicalRequestPriority.Critical }, Today);

        Assert.Equal("MR-2026-000123", request.RequestNumber);
        Assert.Equal(MedicalRequestPriority.Critical, request.Priority);
        Assert.Null(request.DeploymentId);
        Assert.Null(request.Remarks);
    }

    [Fact]
    public void OnlyADraft_CanBeUpdated()
    {
        var request = MedicalRequest.CreateDraft("MR-2026-000123", Details(), Today);
        request.Stage = MedicalRequestStage.PendingApproval;

        Assert.Throws<InvalidOperationException>(() => request.UpdateDraft(Details(), Today));
    }
}
