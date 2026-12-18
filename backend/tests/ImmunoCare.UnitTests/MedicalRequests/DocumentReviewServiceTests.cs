using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>The review commands (medical-request-document-verification.md, D3 to D5): checks, their order, and what is saved.</summary>
public sealed class DocumentReviewServiceTests
{
    private const int RequestId = 1924;
    private const int Uploader = 7;
    private const int Reviewer = 11;
    private const string KeyText = "3f0c8a52-9d1e-4b7a-a2f4-5c6d7e8f9a01";
    private static readonly Guid Key = Guid.Parse(KeyText);

    private static readonly string[] VerifyAll =
        [Permissions.MedicalRequestsVerifyDocuments, Permissions.MedicalRequestsUploadDocuments];

    private static ReviewAttachmentFacts Pending(int id = 21, int typeId = 2, int? uploadedBy = Uploader) =>
        new(id, typeId, DocumentSensitivity.Standard, DocumentStage.RequestCreation, uploadedBy, DocumentVerificationStatus.PendingReview, false, 5);

    private static (DocumentReviewService Service, FakeStore Store, AttachmentServiceTests.FakeStorage Storage) Service(
        MedicalRequestStage stage = MedicalRequestStage.PendingApproval, int userId = Reviewer, string[]? granted = null)
    {
        var store = new FakeStore(new ReviewState(RequestId, stage, 3, 458));
        store.Attachments[21] = Pending();
        store.Requirements[4] = new ReviewRequirementFacts(4, 4, RequirementLevel.Conditional, RequirementApplicability.Unknown, 7);
        store.Requirements[1] = new ReviewRequirementFacts(1, 1, RequirementLevel.Required, RequirementApplicability.Applies, 7);
        var storage = new AttachmentServiceTests.FakeStorage();
        var service = new DocumentReviewService(
            store, storage, new AcceptAllScanner(), new FakeUser(userId), new FakePermissions(granted ?? VerifyAll), new ClinicScheduleTestData.FixedClock());
        return (service, store, storage);
    }

    // ---- Verify and reject ----

    [Fact]
    public async Task Verify_CommitsTheVerdict_WithItsKey()
    {
        var (service, store, _) = Service();

        var result = await service.VerifyAsync(RequestId, 21, new VerifyDocumentInput(5, "  Clear. "), KeyText, CancellationToken.None);

        Assert.Equal(new ReviewDone(21, "Verified", 6), result.Done);
        Assert.Equal(new DocumentVerdict(21, true, Reviewer, ClinicScheduleTestData.Now, null, "Clear.", Key), store.Verdict);
    }

    [Fact]
    public async Task NobodyVerifies_TheirOwnUpload()
    {
        var (service, store, _) = Service(userId: Uploader);

        var result = await service.VerifyAsync(RequestId, 21, new VerifyDocumentInput(5, null), KeyText, CancellationToken.None);

        Assert.Equal((ReviewOutcome.Forbidden, ReviewCodes.OwnUpload), (result.Outcome, result.Code));
        Assert.Equal($"request {RequestId}: verify-document 21 refused, own-upload", result.Refusal);
        Assert.Null(store.Verdict);
    }

    [Fact]
    public async Task WithoutThePermission_VerifyIsRefused_BeforeTheRowLock()
    {
        var (service, store, _) = Service(granted: [Permissions.MedicalRequestsUploadDocuments]);

        var result = await service.VerifyAsync(RequestId, 21, new VerifyDocumentInput(5, null), KeyText, CancellationToken.None);

        Assert.Equal(ReviewOutcome.Forbidden, result.Outcome);
        Assert.False(store.Began);
    }

    [Theory]
    [InlineData(MedicalRequestStage.InProgress, ReviewCodes.ReviewClosed)]
    [InlineData(MedicalRequestStage.Cancelled, ClosedRequests.Code)]
    public async Task Verify_OutsideTheWindow_IsAConflict(MedicalRequestStage stage, string code)
    {
        var (service, _, _) = Service(stage);

        var result = await service.VerifyAsync(RequestId, 21, new VerifyDocumentInput(5, null), KeyText, CancellationToken.None);

        Assert.Equal((ReviewOutcome.Conflict, code, stage), (result.Outcome, result.Code, result.Status!.Value));
    }

    [Fact]
    public async Task Verify_ADocumentNotPending_Superseded_OrStale_IsRefused()
    {
        var (service, store, _) = Service();

        store.Attachments[21] = Pending() with { Verification = DocumentVerificationStatus.Verified };
        Assert.Equal(ReviewCodes.NotPendingReview, (await service.VerifyAsync(RequestId, 21, new VerifyDocumentInput(5, null), KeyText, CancellationToken.None)).Code);

        store.Attachments[21] = Pending() with { Superseded = true };
        Assert.Equal(ReviewCodes.Superseded, (await service.VerifyAsync(RequestId, 21, new VerifyDocumentInput(5, null), KeyText, CancellationToken.None)).Code);

        store.Attachments[21] = Pending();
        Assert.Equal(ReviewOutcome.StaleVersion, (await service.VerifyAsync(RequestId, 21, new VerifyDocumentInput(4, null), KeyText, CancellationToken.None)).Outcome);
        Assert.Null(store.Verdict);
    }

    [Fact]
    public async Task AClinicalDocument_TheViewerCannotRead_IsNotFound()
    {
        var (service, store, _) = Service();
        store.Attachments[21] = Pending() with { Sensitivity = DocumentSensitivity.Clinical };

        var result = await service.VerifyAsync(RequestId, 21, new VerifyDocumentInput(5, null), KeyText, CancellationToken.None);

        Assert.Equal(ReviewOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public async Task Reject_NeedsAnActiveReason_AndTextForOther()
    {
        var (service, store, _) = Service();

        var noReason = await service.RejectAsync(RequestId, 21, new RejectDocumentInput(5, null, null), KeyText, CancellationToken.None);
        Assert.Contains(ReviewFields.ReasonCode, noReason.Errors!.Keys);

        var otherWithoutText = await service.RejectAsync(RequestId, 21, new RejectDocumentInput(5, "other", " "), KeyText, CancellationToken.None);
        Assert.Contains(ReviewFields.Text, otherWithoutText.Errors!.Keys);

        var inactive = await service.RejectAsync(RequestId, 21, new RejectDocumentInput(5, "retired", null), KeyText, CancellationToken.None);
        Assert.Equal([DocumentReviewService.ReasonUnavailable], inactive.Errors![ReviewFields.ReasonCode]);
        Assert.Null(store.Verdict);

        var done = await service.RejectAsync(RequestId, 21, new RejectDocumentInput(5, "illegible", null), KeyText, CancellationToken.None);
        Assert.Equal(new ReviewDone(21, "Rejected", 6), done.Done);
        Assert.Equal(("illegible", false), (store.Verdict!.ReasonCode, store.Verdict.Verified));
    }

    [Fact]
    public async Task AMissingKey_IsAFieldError()
    {
        var (service, _, _) = Service();

        var result = await service.VerifyAsync(RequestId, 21, new VerifyDocumentInput(5, null), "nope", CancellationToken.None);

        Assert.Equal((ReviewOutcome.Invalid, ReviewCodes.IdempotencyKey), (result.Outcome, result.Code));
    }

    [Fact]
    public async Task TheSameKey_Replays_AndAnotherCommandWithIt_IsReused()
    {
        var (service, store, _) = Service();
        store.Reviews[Key] = new ReviewByKey(DocumentReviewAction.Verified, 21, null, null);
        store.Attachments[21] = Pending() with { Verification = DocumentVerificationStatus.Verified, Version = 6 };

        var replay = await service.VerifyAsync(RequestId, 21, new VerifyDocumentInput(5, null), KeyText, CancellationToken.None);
        Assert.Equal((ReviewOutcome.Replayed, new ReviewDone(21, "Verified", 6)), (replay.Outcome, replay.Done));

        var reused = await service.RejectAsync(RequestId, 21, new RejectDocumentInput(6, "illegible", null), KeyText, CancellationToken.None);
        Assert.Equal(ReviewOutcome.KeyReused, reused.Outcome);

        store.Reviews.Clear();
        store.OtherKeys.Add(Key);
        Assert.Equal(ReviewOutcome.KeyReused, (await service.VerifyAsync(RequestId, 21, new VerifyDocumentInput(5, null), KeyText, CancellationToken.None)).Outcome);
        Assert.Null(store.Verdict);
    }

    // ---- Replace (D5) ----

    private static ReplaceDocumentInput Replacement(uint version = 5) =>
        new(new MemoryStream(AttachmentFileTests.Pdf()), "valid-id.pdf", version.ToString(System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public async Task Replace_StoresTheFile_AndRecordsItAsReplacingTheOld()
    {
        var (service, store, storage) = Service(MedicalRequestStage.Approved, userId: Uploader);
        store.Attachments[21] = Pending() with { Verification = DocumentVerificationStatus.Rejected };

        var result = await service.ReplaceAsync(RequestId, 21, Replacement(), KeyText, CancellationToken.None);

        Assert.Equal(new ReviewDone(90, "PendingReview", 1), result.Done);
        var (attachment, replaces, key) = store.Upload!.Value;
        Assert.Equal((2, 21, (Guid?)Key), (attachment.DocumentTypeId, replaces, key));
        Assert.Single(storage.Files);
    }

    [Fact]
    public async Task Replace_AVerifiedDocument_IsRefused_AndStoresNothing()
    {
        var (service, store, storage) = Service();
        store.Attachments[21] = Pending() with { Verification = DocumentVerificationStatus.Verified };

        var result = await service.ReplaceAsync(RequestId, 21, Replacement(), KeyText, CancellationToken.None);

        Assert.Equal(ReviewCodes.NotReplaceable, result.Code);
        Assert.Null(store.Upload);
        Assert.Empty(storage.Files);
    }

    [Fact]
    public async Task Replace_RefusedByTheStore_DeletesTheStoredFile()
    {
        var (service, store, storage) = Service();
        store.UploadOutcome = ReviewUploadOutcome.Duplicate;

        var result = await service.ReplaceAsync(RequestId, 21, Replacement(), KeyText, CancellationToken.None);

        Assert.Equal(AttachmentErrorCodes.FileDuplicate, result.Code);
        Assert.Empty(storage.Files);
        Assert.Single(storage.Deleted);
    }

    // ---- Upload a missing requirement (D3) ----

    [Fact]
    public async Task UploadRequirement_AtPendingApproval_IsARequirementType_Only()
    {
        var (service, store, _) = Service(userId: Uploader);

        var notRequired = await service.UploadRequirementAsync(
            RequestId, new StageDocumentUploadInput(new MemoryStream(AttachmentFileTests.Pdf()), "x.pdf", "8"), CancellationToken.None);
        Assert.Equal(ReviewCodes.NotRequirement, notRequired.Code);

        var done = await service.UploadRequirementAsync(
            RequestId, new StageDocumentUploadInput(new MemoryStream(AttachmentFileTests.Pdf()), "id.pdf", "2"), CancellationToken.None);
        Assert.Equal(ReviewOutcome.Done, done.Outcome);
        Assert.Equal((2, (int?)null, (Guid?)null), (store.Upload!.Value.Attachment.DocumentTypeId, store.Upload.Value.Replaces, store.Upload.Value.Key));
    }

    [Fact]
    public async Task UploadRequirement_AfterCheckIn_IsClosed()
    {
        var (service, _, _) = Service(MedicalRequestStage.InProgress, userId: Uploader);

        var result = await service.UploadRequirementAsync(
            RequestId, new StageDocumentUploadInput(new MemoryStream(AttachmentFileTests.Pdf()), "id.pdf", "2"), CancellationToken.None);

        Assert.Equal(ReviewCodes.ReviewClosed, result.Code);
    }

    // ---- Applicability (D1) ----

    [Fact]
    public async Task SetApplicability_OnAConditionalRequirement_NeedsAReason()
    {
        var (service, store, _) = Service();

        var noReason = await service.SetApplicabilityAsync(RequestId, 4, new SetApplicabilityInput(7, true, null), KeyText, CancellationToken.None);
        Assert.Contains(ReviewFields.Reason, noReason.Errors!.Keys);

        var required = await service.SetApplicabilityAsync(RequestId, 1, new SetApplicabilityInput(7, false, "No."), KeyText, CancellationToken.None);
        Assert.Equal(ReviewCodes.NotConditional, required.Code);

        var done = await service.SetApplicabilityAsync(RequestId, 4, new SetApplicabilityInput(7, true, "Flagged in Panama."), KeyText, CancellationToken.None);
        Assert.Equal(new ReviewDone(4, "Applies", 8), done.Done);
        Assert.Equal(new ApplicabilityChange(4, true, "Flagged in Panama.", Reviewer, ClinicScheduleTestData.Now, Key), store.Applicability);
    }

    private sealed class FakeStore(ReviewState state) : IDocumentReviewStore, IDocumentReviewSession
    {
        public Dictionary<int, ReviewAttachmentFacts> Attachments { get; } = [];

        public Dictionary<int, ReviewRequirementFacts> Requirements { get; } = [];

        public Dictionary<Guid, ReviewByKey> Reviews { get; } = [];

        public HashSet<Guid> OtherKeys { get; } = [];

        public ReviewUploadOutcome UploadOutcome { get; set; } = ReviewUploadOutcome.Done;

        public bool Began { get; private set; }

        public DocumentVerdict? Verdict { get; private set; }

        public ApplicabilityChange? Applicability { get; private set; }

        public (NewAttachment Attachment, int? Replaces, Guid? Key)? Upload { get; private set; }

        public ReviewState State => state;

        public Task<IDocumentReviewSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
        {
            Began = true;
            return Task.FromResult<IDocumentReviewSession?>(requestId == state.Id ? this : null);
        }

        public Task<IReadOnlyList<RejectionReasonView>> RejectionReasonsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<RejectionReasonView>>([new("illegible", "Illegible", false), new("other", "Other", true)]);

        public Task<ReviewByKey?> ReviewByKeyAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(Reviews.TryGetValue(idempotencyKey, out var review) ? review : null);

        public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(OtherKeys.Contains(idempotencyKey) ? KeyUse.Cancel : (KeyUse?)null);

        public Task<ReviewAttachmentFacts?> AttachmentAsync(int attachmentId, CancellationToken cancellationToken) =>
            Task.FromResult(Attachments.TryGetValue(attachmentId, out var a) ? a : null);

        public Task<ReviewRequirementFacts?> RequirementAsync(int requirementId, CancellationToken cancellationToken) =>
            Task.FromResult(Requirements.TryGetValue(requirementId, out var r) ? r : null);

        public Task<bool> IsRequirementTypeAsync(int documentTypeId, CancellationToken cancellationToken) =>
            Task.FromResult(Requirements.Values.Any(r => r.DocumentTypeId == documentTypeId) || documentTypeId == 2);

        public Task<bool> RejectionReasonActiveAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult(code is "illegible" or "other");

        public Task<DocumentTypeFacts?> DocumentTypeAsync(int documentTypeId, CancellationToken cancellationToken) =>
            Task.FromResult<DocumentTypeFacts?>(new DocumentTypeFacts(documentTypeId, $"type-{documentTypeId}", $"Type {documentTypeId}", true));

        public Task<uint> CommitVerdictAsync(DocumentVerdict verdict, CancellationToken cancellationToken)
        {
            Verdict = verdict;
            return Task.FromResult(Attachments[verdict.AttachmentId].Version + 1);
        }

        public Task<uint> CommitApplicabilityAsync(ApplicabilityChange change, CancellationToken cancellationToken)
        {
            Applicability = change;
            return Task.FromResult(Requirements[change.RequirementId].Version + 1);
        }

        public Task<ReviewUploadResult> CommitUploadAsync(
            NewAttachment attachment, int? replaces, int by, DateTimeOffset at, Guid? idempotencyKey, int maxFiles, CancellationToken cancellationToken)
        {
            if (UploadOutcome != ReviewUploadOutcome.Done)
            {
                return Task.FromResult(new ReviewUploadResult(UploadOutcome));
            }

            Upload = (attachment, replaces, idempotencyKey);
            return Task.FromResult(new ReviewUploadResult(ReviewUploadOutcome.Done, 90, 1));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeUser(int? userId) : ICurrentUser
    {
        public int? UserId => userId;
    }

    private sealed class FakePermissions(params string[] granted) : ICurrentPermissions
    {
        public bool Has(string permission) => granted.Contains(permission);
    }
}
