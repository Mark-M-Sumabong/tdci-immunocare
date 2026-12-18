using System.Text.Json;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.OverviewBaseline;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>Document verification (medical-request-document-verification.md): requirements, review rules, the tab's sections and notes.</summary>
public sealed class DocumentVerificationTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private const int Reviewer = 11;

    // ---- D1: the condition evaluator and the snapshot ----

    private static readonly ConditionRule PanamaFlag = new([new ConditionClause(ConditionInputs.FlagState, ConditionOperators.In, ["PA"])], "flag-state");

    private static RequirementInputs Inputs(string? flag = "PA", string? age = null) =>
        new("peme", "peme-std", ["peme", "drug-test"], "Urgent", flag, CrewAge: age is null ? null : int.Parse(age));

    [Fact]
    public void ACondition_Applies_WhenEveryClauseHolds_CaseInsensitively()
    {
        Assert.Equal(RequirementApplicability.Applies, ConditionEvaluator.Evaluate(PanamaFlag, Inputs("pa")));
    }

    [Fact]
    public void ACondition_DoesNotApply_WhenAClauseIsFalse_EvenIfAnotherIsUnknown()
    {
        var rule = new ConditionRule(
            [new ConditionClause(ConditionInputs.VesselType, ConditionOperators.In, ["tanker"]), new ConditionClause(ConditionInputs.Purpose, ConditionOperators.NotIn, ["peme"])],
            null);

        Assert.Equal(RequirementApplicability.DoesNotApply, ConditionEvaluator.Evaluate(rule, Inputs()));
        Assert.Equal(RequirementApplicability.DoesNotApply, ConditionEvaluator.Evaluate(PanamaFlag, Inputs("LR")));
    }

    [Fact]
    public void ACondition_IsUnknown_WithoutItsInput_AnUnknownOperator_OrNoRule()
    {
        Assert.Equal(RequirementApplicability.Unknown, ConditionEvaluator.Evaluate(PanamaFlag, Inputs(flag: null)));
        Assert.Equal(RequirementApplicability.Unknown, ConditionEvaluator.Evaluate(
            new ConditionRule([new ConditionClause(ConditionInputs.CrewAge, ConditionOperators.AtLeast, ["40"])], null), Inputs()));
        Assert.Equal(RequirementApplicability.Unknown, ConditionEvaluator.Evaluate(
            new ConditionRule([new ConditionClause(ConditionInputs.Purpose, "like", ["peme"])], null), Inputs()));
        Assert.Equal(RequirementApplicability.Unknown, ConditionEvaluator.Evaluate(null, Inputs()));
    }

    [Fact]
    public void Age_AndService_AreDecided_WhenKnown()
    {
        var over40 = new ConditionRule([new ConditionClause(ConditionInputs.CrewAge, ConditionOperators.AtLeast, ["40"])], null);
        Assert.Equal(RequirementApplicability.Applies, ConditionEvaluator.Evaluate(over40, Inputs(age: "45")));
        Assert.Equal(RequirementApplicability.DoesNotApply, ConditionEvaluator.Evaluate(over40, Inputs(age: "30")));

        var drugTest = new ConditionRule([new ConditionClause(ConditionInputs.Service, ConditionOperators.In, ["DRUG-TEST"])], null);
        Assert.Equal(RequirementApplicability.Applies, ConditionEvaluator.Evaluate(drugTest, Inputs()));
    }

    [Fact]
    public void ARule_RoundTrips_AndInvalidJson_IsNoRule()
    {
        Assert.Equal(PanamaFlag.ToJson(), ConditionRule.Parse(PanamaFlag.ToJson())!.ToJson());
        Assert.Null(ConditionRule.Parse("not json"));
        Assert.Null(ConditionRule.Parse(null));
    }

    [Fact]
    public void TheSnapshot_IsOrdered_DistinctByType_AndOnlyConditionalRowsAreEvaluated()
    {
        var rows = RequirementSnapshotBuilder.Build(
            [
                new RequirementRuleFacts(5, RequirementLevel.Conditional, PanamaFlag.ToJson(), 3),
                new RequirementRuleFacts(1, RequirementLevel.Required, null, 1),
                new RequirementRuleFacts(2, RequirementLevel.Optional, null, 2),
                new RequirementRuleFacts(1, RequirementLevel.Required, null, 1),
            ],
            Inputs(flag: null));

        Assert.Equal([1, 2, 5], rows.Select(r => r.DocumentTypeId));
        Assert.Equal(
            [RequirementApplicability.Applies, RequirementApplicability.Applies, RequirementApplicability.Unknown],
            rows.Select(r => r.Evaluation));
    }

    // ---- D2, D5: the domain transitions ----

    private static MedicalRequestAttachment Attachment(DocumentVerificationStatus? status = null) => new()
    {
        OriginalFileName = "id.pdf", ContentType = "application/pdf", Sha256 = new string('a', 64), StorageKey = "k", VerificationStatus = status,
    };

    [Fact]
    public void ADocument_PendingReview_IsVerified_OrRejected_Once()
    {
        var verified = Attachment();
        verified.StartReview();
        verified.Verify(Reviewer, Now, "Clear copy.");
        Assert.Equal((DocumentVerificationStatus.Verified, Reviewer, "Clear copy."), (verified.VerificationStatus, verified.ReviewedBy, verified.ReviewNote));
        Assert.Throws<InvalidOperationException>(() => verified.Reject(Reviewer, Now, "illegible", null));

        var rejected = Attachment(DocumentVerificationStatus.PendingReview);
        rejected.Reject(Reviewer, Now, "other", "Cut off.");
        Assert.Equal((DocumentVerificationStatus.Rejected, "other", "Cut off."), (rejected.VerificationStatus, rejected.RejectionReasonCode, rejected.ReviewNote));
        Assert.Throws<InvalidOperationException>(() => rejected.Verify(Reviewer, Now, null));
    }

    [Fact]
    public void ADocument_NotReviewed_OrDeleted_CannotBeVerified()
    {
        Assert.Throws<InvalidOperationException>(() => Attachment().Verify(Reviewer, Now, null));

        var deleted = Attachment(DocumentVerificationStatus.PendingReview);
        deleted.Delete(Now, Requester);
        Assert.Throws<InvalidOperationException>(() => deleted.Verify(Reviewer, Now, null));
    }

    [Fact]
    public void StartReview_KeepsAVerdict()
    {
        var verified = Attachment(DocumentVerificationStatus.Verified);
        verified.StartReview();
        Assert.Equal(DocumentVerificationStatus.Verified, verified.VerificationStatus);
    }

    [Fact]
    public void OnlyAConditionalRequirement_TakesAnOverride_WhichWinsOverTheEvaluation()
    {
        var conditional = new MedicalRequestDocumentRequirement { Level = RequirementLevel.Conditional, Evaluation = RequirementApplicability.Unknown };
        conditional.SetApplicability(true, "Flagged in Panama.", Reviewer, Now);
        Assert.Equal(RequirementApplicability.Applies, conditional.Applicability);

        var required = new MedicalRequestDocumentRequirement { Level = RequirementLevel.Required, Evaluation = RequirementApplicability.Applies };
        Assert.Throws<InvalidOperationException>(() => required.SetApplicability(false, "No.", Reviewer, Now));
        Assert.Throws<ArgumentException>(() => conditional.SetApplicability(false, " ", Reviewer, Now));
    }

    // ---- D3 to D5: the review rules ----

    private static ReviewDocumentData Doc(
        int id,
        int typeId,
        DocumentVerificationStatus? status = DocumentVerificationStatus.PendingReview,
        int? replaces = null,
        int? uploadedBy = Requester,
        DocumentSensitivity sensitivity = DocumentSensitivity.Standard,
        string stage = DocumentStage.RequestCreation) =>
        new(id, $"doc-{id}.pdf", typeId, TypeName(typeId), "application/pdf", 1024, stage, sensitivity, uploadedBy, Submitted.AddMinutes(id),
            status, status is DocumentVerificationStatus.Verified or DocumentVerificationStatus.Rejected ? Reviewer : null, null,
            status == DocumentVerificationStatus.Rejected ? "illegible" : null, status == DocumentVerificationStatus.Rejected ? "Illegible" : null,
            null, replaces, false, 100u + (uint)id);

    private static string TypeName(int typeId) => typeId switch
    {
        1 => "Request Form (PEME)",
        2 => "Valid ID",
        3 => "Previous Medical Record",
        4 => "Vaccination Record",
        _ => $"Type {typeId}",
    };

    private static RequirementData Req(
        int id, int typeId, RequirementLevel level = RequirementLevel.Required,
        RequirementApplicability evaluation = RequirementApplicability.Applies, bool? overrideApplies = null) =>
        new(id, typeId, TypeName(typeId), DocumentSensitivity.Standard, level,
            level == RequirementLevel.Conditional ? PanamaFlag.ToJson() : null, evaluation, overrideApplies,
            overrideApplies is null ? null : "Checked.", overrideApplies is null ? null : Reviewer, overrideApplies is null ? null : Now, id, 7u);

    private static readonly RequestViewerContext Verifier = AsApprover with { CanVerifyDocuments = true, CanUploadDocuments = true };

    [Fact]
    public void AReplacedOrRejectedDocument_DoesNotMeetItsRequirement()
    {
        var requirement = Req(1, 2);
        IReadOnlyList<ReviewDocumentData> replaced = [Doc(10, 2), Doc(11, 2, replaces: 10, status: DocumentVerificationStatus.Rejected)];

        Assert.False(DocumentReviewRules.Met(requirement, replaced, DocumentReviewRules.Superseded(replaced)));
        Assert.True(DocumentReviewRules.Met(requirement, [Doc(10, 2)], []));
        Assert.True(DocumentReviewRules.Met(requirement, [Doc(10, 2, DocumentVerificationStatus.Verified)], []));
    }

    [Fact]
    public void Unverified_ListsNeededRequirements_WithTheirState_AndSkipsOptionalAndToBeConfirmed()
    {
        IReadOnlyList<RequirementData> requirements =
        [
            Req(1, 1), Req(2, 2), Req(3, 3, RequirementLevel.Optional), Req(4, 4, RequirementLevel.Conditional, RequirementApplicability.Unknown),
            Req(5, 5), Req(6, 6),
        ];
        IReadOnlyList<ReviewDocumentData> documents =
        [
            Doc(20, 1, DocumentVerificationStatus.Verified),
            Doc(21, 2),
            Doc(22, 5, DocumentVerificationStatus.Rejected),
            Doc(23, 6, DocumentVerificationStatus.Verified), Doc(24, 6, replaces: 23),
        ];

        Assert.Equal(
            [
                new UnverifiedRequirement("Valid ID", UnverifiedStates.PendingReview),
                new UnverifiedRequirement("Type 5", UnverifiedStates.Rejected),
                new UnverifiedRequirement("Type 6", UnverifiedStates.PendingReview),
            ],
            DocumentReviewRules.Unverified(requirements, documents));
        Assert.Equal(
            [new UnverifiedRequirement("Vaccination Record", UnverifiedStates.Missing)],
            DocumentReviewRules.Unverified([Req(4, 4, RequirementLevel.Conditional, RequirementApplicability.Unknown, overrideApplies: true)], []));
    }

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, true)]
    [InlineData(MedicalRequestStage.Approved, true)]
    [InlineData(MedicalRequestStage.Scheduled, true)]
    [InlineData(MedicalRequestStage.InProgress, false)]
    [InlineData(MedicalRequestStage.Cancelled, false)]
    [InlineData(MedicalRequestStage.Draft, false)]
    public void ReviewIsOpen_FromPendingApproval_UntilCheckIn(MedicalRequestStage stage, bool open)
    {
        Assert.Equal(open, DocumentReviewRules.ReviewOpen(stage));
    }

    [Fact]
    public void NobodyReviews_TheirOwnUpload_ASupersededDocument_OrWithoutThePermission()
    {
        var pending = Doc(10, 2, uploadedBy: Requester);

        Assert.True(DocumentReviewRules.CanReview(pending, false, Verifier, Reviewer, MedicalRequestStage.PendingApproval));
        Assert.False(DocumentReviewRules.CanReview(pending, false, Verifier, Requester, MedicalRequestStage.PendingApproval));
        Assert.False(DocumentReviewRules.CanReview(pending, true, Verifier, Reviewer, MedicalRequestStage.PendingApproval));
        Assert.False(DocumentReviewRules.CanReview(pending, false, AsApprover, Reviewer, MedicalRequestStage.PendingApproval));
        Assert.False(DocumentReviewRules.CanReview(pending, false, Verifier, Reviewer, MedicalRequestStage.InProgress));
    }

    [Fact]
    public void Replace_IsForAPendingOrRejectedCurrentDocument()
    {
        Assert.True(DocumentReviewRules.CanReplace(Doc(10, 2), false, Verifier, MedicalRequestStage.Approved));
        Assert.True(DocumentReviewRules.CanReplace(Doc(10, 2, DocumentVerificationStatus.Rejected), false, Verifier, MedicalRequestStage.Approved));
        Assert.False(DocumentReviewRules.CanReplace(Doc(10, 2, DocumentVerificationStatus.Verified), false, Verifier, MedicalRequestStage.Approved));
        Assert.False(DocumentReviewRules.CanReplace(Doc(10, 2, status: null), false, Verifier, MedicalRequestStage.Approved));
        Assert.False(DocumentReviewRules.CanReplace(Doc(10, 2), true, Verifier, MedicalRequestStage.Approved));
    }

    // ---- The sections ----

    private static DocumentsTabSectionsView Build(
        IReadOnlyList<ReviewDocumentData> documents,
        IReadOnlyList<RequirementData> requirements,
        RequestViewerContext? viewer = null,
        MedicalRequestStage stage = MedicalRequestStage.PendingApproval,
        int viewerUserId = Reviewer,
        bool history = false,
        IReadOnlyList<string>? verifierRoles = null) =>
        DocumentsTabBuilder.Build(new DocumentsTabFacts(
            new OverviewFacts(Data(stage), viewer ?? Verifier, Calendar, Now, [], Names, ApproverRoles, []),
            viewerUserId, documents, requirements, verifierRoles ?? ["Medical Officer"], history));

    private static T Section<T>(DocumentsTabSectionsView view, string type) => (T)view.Sections.Single(s => s.Type == type).Data!;

    [Fact]
    public void TheTab_HasTheSevenSections_InOrder()
    {
        var view = Build([], []);

        Assert.Equal("default", view.Layout);
        Assert.Equal(DocumentsTabSectionTypes.Default, view.Sections.Select(s => s.Type));
        Assert.All(view.Sections, s => Assert.False(s.Error));
    }

    [Fact]
    public void ASectionThatFails_IsAnError_AndTheOthersStillBuild()
    {
        var failed = DocumentsTabBuilder.Section("boom", () => throw new InvalidOperationException("x"));

        Assert.Equal(new DocumentsTabSection("boom", null, Error: true), failed);
        Assert.DoesNotContain("data", JsonSerializer.Serialize(failed, Web));
    }

    [Fact]
    public void TheChecklist_ShowsLevel_Applicability_AndMet_WithActions()
    {
        var view = Build(
            [Doc(20, 1, DocumentVerificationStatus.Verified)],
            [Req(1, 1), Req(2, 2), Req(4, 4, RequirementLevel.Conditional, RequirementApplicability.Unknown)]);

        var rows = Section<RequiredDocumentsChecklistSection>(view, DocumentsTabSectionTypes.RequiredDocumentsChecklist).Requirements;
        Assert.Equal([true, false, false], rows.Select(r => r.Met));
        Assert.Equal(["Applies", "Applies", "ToBeConfirmed"], rows.Select(r => r.Applicability));
        Assert.Equal("flag-state", rows[2].ConditionNote);
        Assert.Empty(rows[0].AllowedActions);
        Assert.Equal([DocumentActions.Upload], rows[1].AllowedActions);
        Assert.Equal([DocumentActions.SetApplicability, DocumentActions.Upload], rows[2].AllowedActions);
    }

    [Fact]
    public void TheUploads_HideSupersededDocuments_UnlessHistoryIsOn_AndCarryBadgesAndActions()
    {
        IReadOnlyList<ReviewDocumentData> documents =
            [Doc(10, 2, DocumentVerificationStatus.Rejected), Doc(11, 2, replaces: 10), Doc(12, 1, uploadedBy: Reviewer)];

        var current = Section<UploadedDocumentsSection>(Build(documents, []), DocumentsTabSectionTypes.UploadedDocuments);
        Assert.Equal([11, 12], current.Documents.Select(d => d.Id));
        Assert.Equal(1, current.SupersededCount);
        Assert.Equal(
            [DocumentActions.View, DocumentActions.Download, DocumentActions.Verify, DocumentActions.Reject, DocumentActions.Replace],
            current.Documents[0].AllowedActions);
        Assert.Equal([DocumentActions.View, DocumentActions.Download, DocumentActions.Replace], current.Documents[1].AllowedActions);

        var all = Section<UploadedDocumentsSection>(Build(documents, [], history: true), DocumentsTabSectionTypes.UploadedDocuments);
        var old = all.Documents.Single(d => d.Id == 10);
        Assert.Equal(("Superseded", DocumentBadges.Superseded), (old.DocumentStatus, old.Badge));
        Assert.Equal([DocumentActions.View, DocumentActions.Download], old.AllowedActions);
        Assert.Equal(10, all.Documents.Single(d => d.Id == 11).ReplacesId);
    }

    [Fact]
    public void ALaterStageDocument_IsUploaded_NotReviewed()
    {
        var stageUpload = Doc(30, 9, status: null, stage: DocumentStage.ClinicScheduling, uploadedBy: MedicalOfficer);

        var view = Build([stageUpload], [], stage: MedicalRequestStage.Approved);

        Assert.Equal(DocumentBadges.Uploaded, Section<UploadedDocumentsSection>(view, DocumentsTabSectionTypes.UploadedDocuments).Documents.Single().Badge);
        Assert.Empty(Section<DocumentVerificationSection>(view, DocumentsTabSectionTypes.DocumentVerification).Rows);
    }

    [Fact]
    public void ClinicalDocuments_AreLeftOut_WithoutClinicalAccess_AndListedForTheAccessLog_WithIt()
    {
        IReadOnlyList<ReviewDocumentData> documents =
            [Doc(10, 2), Doc(40, 8, sensitivity: DocumentSensitivity.Clinical), Doc(41, 9, sensitivity: DocumentSensitivity.Clearance)];

        var without = Build(documents, [], Verifier);
        Assert.Equal([10], Section<UploadedDocumentsSection>(without, DocumentsTabSectionTypes.UploadedDocuments).Documents.Select(d => d.Id));
        Assert.Equal([10], Section<DocumentVerificationSection>(without, DocumentsTabSectionTypes.DocumentVerification).Rows.Select(r => r.AttachmentId));
        Assert.DoesNotContain("doc-40", JsonSerializer.Serialize(without, Web));
        Assert.DoesNotContain("doc-41", JsonSerializer.Serialize(without, Web));
        Assert.Empty(without.ClinicalAttachmentIds);

        var with = Build(documents, [], Verifier with { CanViewClinicalDocuments = true });
        Assert.Equal([10, 40, 41], Section<UploadedDocumentsSection>(with, DocumentsTabSectionTypes.UploadedDocuments).Documents.Select(d => d.Id));
        Assert.Equal([40, 41], with.ClinicalAttachmentIds);
        Assert.DoesNotContain("clinicalAttachmentIds", JsonSerializer.Serialize(with, Web), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void MissingAndPending_ListsMissing_ToBeConfirmed_Pending_AndRejected_WithoutADuplicateMissingRow()
    {
        var view = Build(
            [Doc(21, 2), Doc(22, 5, DocumentVerificationStatus.Rejected)],
            [Req(1, 1), Req(2, 2), Req(3, 3, RequirementLevel.Optional), Req(4, 4, RequirementLevel.Conditional, RequirementApplicability.Unknown), Req(5, 5)]);

        var rows = Section<MissingPendingDocumentsSection>(view, DocumentsTabSectionTypes.MissingPendingDocuments).Rows;
        Assert.Equal(
            [
                (MissingPendingKinds.Missing, 1, (string?)DocumentActions.Upload),
                (MissingPendingKinds.ToBeConfirmed, 4, DocumentActions.SetApplicability),
                (MissingPendingKinds.PendingReview, 2, "review"),
                (MissingPendingKinds.Rejected, 5, DocumentActions.Replace),
            ],
            rows.Select(r => (r.Kind, r.DocumentTypeId, r.Resolve)));
        Assert.Equal(RemarkKeys.Required, rows[0].Remark!.Key);
        Assert.Equal("Illegible", rows[3].Remark!.Params!["reason"]);
    }

    [Fact]
    public void WithoutPermissions_NoActionIsOffered()
    {
        var view = Build([Doc(21, 2)], [Req(1, 1), Req(4, 4, RequirementLevel.Conditional, RequirementApplicability.Unknown)], AsRequester);

        Assert.Empty(view.AllowedActions);
        Assert.All(Section<RequiredDocumentsChecklistSection>(view, DocumentsTabSectionTypes.RequiredDocumentsChecklist).Requirements, r => Assert.Empty(r.AllowedActions));
        Assert.All(Section<MissingPendingDocumentsSection>(view, DocumentsTabSectionTypes.MissingPendingDocuments).Rows, r => Assert.Null(r.Resolve));
    }

    [Fact]
    public void AClosedRequest_OffersNoUpload()
    {
        var view = Build([], [Req(1, 1)], stage: MedicalRequestStage.Cancelled);
        Assert.Empty(view.AllowedActions);
        Assert.Empty(Section<RequiredDocumentsChecklistSection>(view, DocumentsTabSectionTypes.RequiredDocumentsChecklist).Requirements.Single().AllowedActions);
    }

    [Fact]
    public void TheTimeline_AndNextAction_AreTheOverviews()
    {
        var view = Build([], []);
        var shared = new OverviewFacts(Data(MedicalRequestStage.PendingApproval), Verifier, Calendar, Now, [], Names, ApproverRoles, []);

        Assert.Equal(
            JsonSerializer.Serialize(RequestDetailBuilder.Timeline(shared.Data, Names), Web),
            JsonSerializer.Serialize(Section<WorkflowTimelineSection>(view, DocumentsTabSectionTypes.WorkflowTimeline).Timeline, Web));
        Assert.Equal(
            JsonSerializer.Serialize(OverviewBuilder.NextAction(shared), Web),
            JsonSerializer.Serialize(view.Sections.Single(s => s.Type == DocumentsTabSectionTypes.NextAction).Data, Web));
    }

    // ---- D6: the compliance notes ----

    private static ComplianceNoteFacts Notes(
        IReadOnlyList<string>? missing = null, int needed = 3, int verified = 0, int pending = 0, int rejected = 0, int toBeConfirmed = 0,
        IReadOnlyList<(string, string)>? conditional = null) =>
        new("PEME", missing ?? [], needed, verified, pending, rejected, conditional ?? [], toBeConfirmed, ["Medical Officer"]);

    [Fact]
    public void Notes_SayAllSubmitted_OrWhatIsMissing()
    {
        Assert.Equal([ComplianceNoteKeys.AllRequiredSubmitted], ComplianceNotes.Build(Notes()).Select(n => n.Key));
        var missing = ComplianceNotes.Build(Notes(["Valid ID", "Request Form (PEME)"])).Single();
        Assert.Equal((ComplianceNoteKeys.Missing, 2, "Valid ID, Request Form (PEME)"), (missing.Key, missing.Params!["count"], missing.Params["names"]));
    }

    [Fact]
    public void Notes_SayPending_Rejected_AllVerified_Conditional_AndToBeConfirmed()
    {
        Assert.Equal(
            [ComplianceNoteKeys.AllRequiredSubmitted, ComplianceNoteKeys.PendingVerification, ComplianceNoteKeys.RejectedReplace],
            ComplianceNotes.Build(Notes(pending: 2, rejected: 1)).Select(n => n.Key));
        Assert.Equal("Medical Officer", ComplianceNotes.Build(Notes(pending: 1))[1].Params!["roles"]);

        Assert.Equal(
            [ComplianceNoteKeys.AllRequiredSubmitted, ComplianceNoteKeys.AllVerified, ComplianceNoteKeys.ConditionalExplain, ComplianceNoteKeys.ToBeConfirmed],
            ComplianceNotes.Build(Notes(verified: 3, toBeConfirmed: 1, conditional: [("Vaccination Record", "flag-state")])).Select(n => n.Key));
    }

    [Fact]
    public void Notes_NeverSayAllVerified_WithNothingNeeded_OrWithAPendingOptionalDocument()
    {
        Assert.DoesNotContain(ComplianceNotes.Build(Notes(needed: 0)), n => n.Key == ComplianceNoteKeys.AllVerified);
        Assert.DoesNotContain(ComplianceNotes.Build(Notes(verified: 3, pending: 1)), n => n.Key == ComplianceNoteKeys.AllVerified);
    }

    // ---- The Overview and Request Details are unchanged by the new viewer flag ----

    [Fact]
    public void TheOverview_AndRequestDetails_AreTheSame_WithTheVerifyPermission()
    {
        foreach (var (_, data, viewer) in Cases())
        {
            var without = new OverviewFacts(data, viewer, Calendar, Now, [], Names, ApproverRoles, []);
            var with = without with { Viewer = viewer with { CanVerifyDocuments = true } };

            Assert.Equal(JsonSerializer.Serialize(OverviewBuilder.Build(without), Web), JsonSerializer.Serialize(OverviewBuilder.Build(with), Web));
            var extras = new RequestDetailsExtras("Demo Maritime Services", null, "Oiler", null, []);
            Assert.Equal(
                JsonSerializer.Serialize(RequestDetailsTabBuilder.Build(without, extras), Web),
                JsonSerializer.Serialize(RequestDetailsTabBuilder.Build(with, extras), Web));
        }
    }
}
