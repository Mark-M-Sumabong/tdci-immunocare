using System.Text.Json;
using System.Text.Json.Nodes;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.OverviewBaseline;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>
/// The Documents tab's uploads section (medical-request-detail.md, section 14.2): what the shipped tab did (stage order,
/// metadata, uploader names, Final, clinical access), kept under document verification. The review rules and the other
/// sections are in <see cref="DocumentVerificationTests"/>.
/// </summary>
public sealed class DocumentsTabBuilderTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static ReviewDocumentData Document(
        int id,
        string fileName,
        string type,
        DateTimeOffset at,
        string stage = DocumentStage.RequestCreation,
        DocumentSensitivity sensitivity = DocumentSensitivity.Standard,
        int? uploadedBy = Requester) =>
        new(id, fileName, id, type, "application/pdf", 1024, stage, sensitivity, uploadedBy, at,
            stage == DocumentStage.RequestCreation ? DocumentVerificationStatus.Verified : null, null, null, null, null, null, null, true, 7u);

    private static readonly ReviewDocumentData Passport = Document(31, "passport.pdf", "Passport", Submitted.AddMinutes(-20));

    private static readonly ReviewDocumentData Referral = Document(32, "referral.png", "Referral Letter", Submitted.AddMinutes(-10));

    private static readonly ReviewDocumentData ClinicUpload =
        Document(40, "schedule.pdf", "Schedule Confirmation", Submitted.AddDays(1), DocumentStage.ClinicScheduling, uploadedBy: MedicalOfficer);

    private static readonly ReviewDocumentData ExamReport = Document(
        50, "exam-report.pdf", "Medical Examination Report", Submitted.AddDays(2), DocumentStage.MedicalExamination, DocumentSensitivity.Clinical, MedicalOfficer);

    private static readonly ReviewDocumentData Certificate = Document(
        60, "certificate.pdf", "Fit-to-Work Certificate", Submitted.AddDays(3), DocumentStage.ResultsClearance, DocumentSensitivity.Clearance, MedicalOfficer);

    private static readonly RequestViewerContext Clinical = AsApprover with { CanViewClinicalDocuments = true, CanViewClearance = true };

    // In upload order, as the store reads them; the certificate before the report on purpose, to test the stage order.
    private static readonly IReadOnlyList<ReviewDocumentData> All = [Passport, Certificate, Referral, ClinicUpload, ExamReport];

    private static DocumentsTabSectionsView Tab(RequestViewerContext viewer, IReadOnlyList<ReviewDocumentData>? documents = null, RequestDetailData? data = null) =>
        DocumentsTabBuilder.Build(new DocumentsTabFacts(
            new OverviewFacts(data ?? Completed(), viewer, Calendar, Now, [], Names, ApproverRoles, []), MedicalOfficer, documents ?? All, [], [], History: false));

    private static UploadedDocumentsSection Uploads(DocumentsTabSectionsView tab) =>
        (UploadedDocumentsSection)tab.Sections.Single(s => s.Type == DocumentsTabSectionTypes.UploadedDocuments).Data!;

    private static IReadOnlyList<UploadedDocumentView> Rows(RequestViewerContext viewer, IReadOnlyList<ReviewDocumentData>? documents = null, RequestDetailData? data = null) =>
        Uploads(Tab(viewer, documents, data)).Documents;

    /// <summary>A completed request whose results link the examination report and the certificate as final (R12).</summary>
    private static RequestDetailData Completed() => Data(MedicalRequestStage.Completed) with
    {
        Results = new ResultsData(
            MedicalResult.FitToWork, MedicalClearance.Cleared, null, Submitted.AddDays(3), null, Submitted.AddDays(3), MedicalOfficer,
            [ExamReport.Id, Certificate.Id], Certificate.Id),
    };

    [Fact]
    public void TheDocuments_AreInStageOrder_ThenUploadOrder()
    {
        var rows = Rows(Clinical);

        Assert.Equal([31, 32, 40, 50, 60], rows.Select(d => d.Id));
        Assert.Equal(
            [DocumentStage.RequestCreation, DocumentStage.RequestCreation, DocumentStage.ClinicScheduling, DocumentStage.MedicalExamination, DocumentStage.ResultsClearance],
            rows.Select(d => d.Stage));
    }

    [Fact]
    public void AReadableDocument_HasItsMetadata_AndItsUploadersName()
    {
        var passport = Rows(AsRequester)[0];

        Assert.Equal(
            (31, "passport.pdf", "Passport", "application/pdf", 1024L, DocumentStage.RequestCreation, "Ana Reyes", Passport.UploadedAt),
            (passport.Id, passport.FileName, passport.DocumentType, passport.ContentType, passport.SizeBytes, passport.Stage, passport.UploadedBy, passport.UploadedAt));
    }

    [Fact]
    public void AnUnknownUploader_HasNoName()
    {
        Assert.Null(Rows(AsRequester, [Passport with { UploadedBy = 999 }]).Single().UploadedBy);
        Assert.Null(Rows(AsRequester, [Passport with { UploadedBy = null }]).Single().UploadedBy);
    }

    [Fact]
    public void ADocumentLinkedToTheResults_OrUploadedAtResultsClearance_IsFinal()
    {
        Assert.Equal([false, false, false, true, true], Rows(Clinical).Select(d => d.Final));
    }

    [Fact]
    public void WithoutResults_OnlyTheResultsClearanceStage_IsFinal()
    {
        Assert.Equal([false, false, false, false, true], Rows(Clinical, data: Data(MedicalRequestStage.InProgress)).Select(d => d.Final));
    }

    [Fact]
    public void ADocumentTheViewerCantRead_IsLeftOut_WithItsName()
    {
        // D7: the requester has neither clinical nor clearance access (M6, R3); the shipped tab's restricted rows are gone.
        var tab = Tab(AsRequester);

        Assert.Equal([31, 32, 40], Uploads(tab).Documents.Select(d => d.Id));
        var json = JsonSerializer.Serialize(tab, Web);
        Assert.DoesNotContain("exam-report.pdf", json, StringComparison.Ordinal);
        Assert.DoesNotContain("certificate.pdf", json, StringComparison.Ordinal);
        Assert.DoesNotContain("restricted", json, StringComparison.OrdinalIgnoreCase);
        Assert.Empty(tab.ClinicalAttachmentIds);
    }

    [Fact]
    public void ClearanceAccess_ListsTheCertificate_ButNotTheClinicalReport_AndOnlyItIsLogged()
    {
        var tab = Tab(AsApprover with { CanViewClearance = true });

        Assert.Equal([31, 32, 40, 60], Uploads(tab).Documents.Select(d => d.Id));
        Assert.Equal([60], tab.ClinicalAttachmentIds);
        Assert.Equal([50, 60], Tab(Clinical).ClinicalAttachmentIds);
    }

    [Fact]
    public void ARequestWithoutDocuments_HasEmptySections()
    {
        var tab = Tab(AsRequester, []);

        Assert.Empty(Uploads(tab).Documents);
        Assert.Equal(0, Uploads(tab).SupersededCount);
        Assert.Empty(((DocumentVerificationSection)tab.Sections.Single(s => s.Type == DocumentsTabSectionTypes.DocumentVerification).Data!).Rows);
    }

    [Fact]
    public void AStageThisCodeDoesntKnow_GoesLast()
    {
        var odd = Passport with { Id = 99, Stage = "future-stage", UploadedAt = Submitted.AddDays(-1) };

        Assert.Equal([31, 99], Rows(AsRequester, [odd, Passport]).Select(d => d.Id));
    }

    [Fact]
    public void TheNamedUsers_AreUploaders_Reviewers_AndWhoeverOverrodeARequirement()
    {
        IReadOnlyList<RequirementData> requirements =
        [
            new(1, 4, "Vaccination Record", DocumentSensitivity.Standard, RequirementLevel.Conditional, null, RequirementApplicability.Unknown,
                true, "Panama flag.", 77, Now, 1, 7u),
        ];

        Assert.Equal(
            [Requester, 55, Requester, MedicalOfficer, 77],
            DocumentsTabBuilder.NamedUsers([Passport with { ReviewedBy = 55 }, Referral, ClinicUpload with { UploadedBy = null, ReviewedBy = MedicalOfficer }], requirements));
    }

    [Fact]
    public void TheCrewMember_AndTheLoggedIds_AreNeverSent()
    {
        var tab = Tab(Clinical);
        var json = JsonNode.Parse(JsonSerializer.Serialize(tab, Web))!.AsObject();

        Assert.Equal(458, tab.CrewMemberId);
        Assert.Equal(["layout", "allowedActions", "sections"], json.Select(p => p.Key));
    }
}
