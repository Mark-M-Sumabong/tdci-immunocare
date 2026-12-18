using System.Text.Json;
using System.Text.Json.Nodes;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.OverviewBaseline;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>The Documents tab (medical-request-documents-tab.md): its builder.</summary>
public sealed class DocumentsTabBuilderTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static readonly RequestDocumentData Passport =
        new(31, "passport.pdf", "Passport", "application/pdf", 2048, Submitted.AddMinutes(-20), UploadedBy: Requester);

    private static readonly RequestDocumentData Referral =
        new(32, "referral.png", "Referral Letter", "image/png", 512, Submitted.AddMinutes(-10), UploadedBy: Requester);

    private static readonly RequestDocumentData ClinicUpload =
        new(40, "schedule.pdf", "Schedule Confirmation", "application/pdf", 1024, Submitted.AddDays(1), DocumentStage.ClinicScheduling, UploadedBy: MedicalOfficer);

    private static readonly RequestDocumentData ExamReport = new(
        50, "exam-report.pdf", "Medical Examination Report", "application/pdf", 4096, Submitted.AddDays(2),
        DocumentStage.MedicalExamination, DocumentSensitivity.Clinical, MedicalOfficer);

    private static readonly RequestDocumentData Certificate = new(
        60, "certificate.pdf", "Fit-to-Work Certificate", "application/pdf", 3072, Submitted.AddDays(3),
        DocumentStage.ResultsClearance, DocumentSensitivity.Clearance, MedicalOfficer);

    private static readonly RequestViewerContext Clinical = AsApprover with { CanViewClinicalDocuments = true };

    // In upload order, as the store reads them; the certificate before the report on purpose, to test the stage order.
    private static readonly IReadOnlyList<RequestDocumentData> All = [Passport, Certificate, Referral, ClinicUpload, ExamReport];

    private static DocumentsTabView Build(
        RequestViewerContext viewer, IReadOnlyList<RequestDocumentData>? documents = null, RequestDetailData? data = null) =>
        DocumentsTabBuilder.Build(data ?? Completed(), viewer, documents ?? All, Names);

    /// <summary>A completed request whose results link the examination report as final (R12).</summary>
    private static RequestDetailData Completed() => Data(MedicalRequestStage.Completed) with
    {
        Results = new ResultsData(
            MedicalResult.FitToWork, MedicalClearance.Cleared, null, Submitted.AddDays(3), null, Submitted.AddDays(3), MedicalOfficer,
            [ExamReport.Id, Certificate.Id], Certificate.Id),
    };

    [Fact]
    public void TheDocuments_AreInStageOrder_ThenUploadOrder()
    {
        var tab = Build(Clinical);

        Assert.Equal([31, 32, 40, 50, 60], tab.Documents.Select(d => d.Id!.Value));
        Assert.Equal(
            [DocumentStage.RequestCreation, DocumentStage.RequestCreation, DocumentStage.ClinicScheduling, DocumentStage.MedicalExamination, DocumentStage.ResultsClearance],
            tab.Documents.Select(d => d.Stage));
    }

    [Fact]
    public void AReadableDocument_HasItsMetadata_AndItsUploadersName()
    {
        var passport = Build(AsRequester).Documents[0];

        Assert.Equal(
            new RequestDocumentView(31, "passport.pdf", "Passport", "application/pdf", 2048, DocumentStage.RequestCreation, "Ana Reyes", Passport.UploadedAt),
            passport);
    }

    [Fact]
    public void AnUnknownUploader_HasNoName()
    {
        var orphan = Passport with { UploadedBy = 999 };

        Assert.Null(Build(AsRequester, [orphan]).Documents.Single().UploadedBy);
        Assert.Null(Build(AsRequester, [Passport with { UploadedBy = null }]).Documents.Single().UploadedBy);
    }

    [Fact]
    public void ADocumentLinkedToTheResults_OrUploadedAtResultsClearance_IsFinal()
    {
        var tab = Build(Clinical);

        Assert.Equal([false, false, false, true, true], tab.Documents.Select(d => d.Final));
    }

    [Fact]
    public void WithoutResults_OnlyTheResultsClearanceStage_IsFinal()
    {
        var tab = Build(Clinical, data: Data(MedicalRequestStage.InProgress));

        Assert.Equal([false, false, false, false, true], tab.Documents.Select(d => d.Final));
    }

    [Fact]
    public void ADocumentTheViewerCantRead_KeepsOnlyItsType_StageAndTime()
    {
        // The requester has neither clinical nor clearance access (M6, R3).
        var tab = Build(AsRequester);

        var report = tab.Documents[3];
        Assert.Equal(
            new RequestDocumentView(null, null, "Medical Examination Report", null, null, DocumentStage.MedicalExamination, null, ExamReport.UploadedAt, Restricted: true),
            report);
        var certificate = tab.Documents[4];
        Assert.True(certificate.Restricted);
        Assert.False(certificate.Final);
        Assert.Null(certificate.UploadedBy);
    }

    [Fact]
    public void ClearanceAccess_OpensTheCertificate_ButNotTheClinicalReport()
    {
        var tab = Build(AsApprover with { CanViewClearance = true });

        Assert.True(tab.Documents[3].Restricted);
        Assert.False(tab.Documents[4].Restricted);
        Assert.Equal("certificate.pdf", tab.Documents[4].FileName);
    }

    [Fact]
    public void ARestrictedRow_SendsNoFileName_Size_UploaderOrFinal()
    {
        var json = JsonSerializer.Serialize(Build(AsRequester), Web);

        Assert.DoesNotContain("exam-report.pdf", json, StringComparison.Ordinal);
        Assert.DoesNotContain("certificate.pdf", json, StringComparison.Ordinal);
        var restricted = JsonNode.Parse(json)!["documents"]!.AsArray().Where(d => d!["restricted"] is not null).ToList();
        Assert.Equal(2, restricted.Count);
        Assert.All(restricted, d => Assert.Equal(
            ["documentType", "stage", "uploadedBy", "uploadedAt", "restricted"],
            d!.AsObject().Select(p => p.Key)));
        Assert.All(restricted, d => Assert.Null(d!["uploadedBy"]));
    }

    [Fact]
    public void AReadableRow_LeavesOutFinalAndRestricted_WhenFalse_AndNeverSendsTheCrewMember()
    {
        var json = JsonNode.Parse(JsonSerializer.Serialize(Build(AsRequester, [Passport]), Web))!;

        Assert.Equal(
            ["id", "fileName", "documentType", "contentType", "sizeBytes", "stage", "uploadedBy", "uploadedAt"],
            json["documents"]![0]!.AsObject().Select(p => p.Key));
        Assert.Equal(["documents", "summary"], json.AsObject().Select(p => p.Key));
    }

    [Fact]
    public void TheSummary_CountsByStage_FinalAndRestricted()
    {
        var summary = Build(AsRequester).Summary;

        Assert.Equal(5, summary.Total);
        Assert.Equal(
            [new(DocumentStage.RequestCreation, 2), new(DocumentStage.ClinicScheduling, 1), new(DocumentStage.MedicalExamination, 1), new DocumentStageCountView(DocumentStage.ResultsClearance, 1)],
            summary.ByStage);
        Assert.Equal(0, summary.Final);
        Assert.Equal(2, summary.Restricted);
        Assert.Equal(Certificate.UploadedAt, summary.LastUploadedAt);
    }

    [Fact]
    public void TheSummary_WithClinicalAccess_CountsTheFinalDocuments()
    {
        var summary = Build(Clinical).Summary;

        Assert.Equal((2, 0), (summary.Final, summary.Restricted));
    }

    [Fact]
    public void ARequestWithoutDocuments_HasAnEmptyListAndSummary()
    {
        var tab = Build(AsRequester, []);

        Assert.Empty(tab.Documents);
        Assert.Equal((0, 0, 0, (DateTimeOffset?)null), (tab.Summary.Total, tab.Summary.Final, tab.Summary.Restricted, tab.Summary.LastUploadedAt));
        Assert.Empty(tab.Summary.ByStage);
    }

    [Fact]
    public void AStageThisCodeDoesntKnow_GoesLast()
    {
        var odd = Passport with { Id = 99, Stage = "future-stage", UploadedAt = Submitted.AddDays(-1) };

        var tab = Build(AsRequester, [odd, Passport]);

        Assert.Equal([31, 99], tab.Documents.Select(d => d.Id!.Value));
    }

    [Fact]
    public void TheUploaders_AreEveryDocumentsUploader()
    {
        Assert.Equal([Requester, MedicalOfficer, Requester, MedicalOfficer, MedicalOfficer], DocumentsTabBuilder.Uploaders(All));
        Assert.Empty(DocumentsTabBuilder.Uploaders([Passport with { UploadedBy = null }]));
    }

    [Fact]
    public void TheCrewMember_IsKeptForTheAccessLog()
    {
        Assert.Equal(458, Build(AsRequester).CrewMemberId);
    }
}
