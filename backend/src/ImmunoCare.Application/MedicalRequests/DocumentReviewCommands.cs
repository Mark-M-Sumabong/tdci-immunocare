using System.Globalization;
using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// Document verification's commands (medical-request-document-verification.md, D3 to D5; contract in
// medical-request-detail.md, section 14.3): verify, reject, replace, set applicability, and upload a missing requirement.

/// <summary>POST .../{id}/documents/{attachmentId}/verify. <paramref name="Version"/> is the attachment's.</summary>
public sealed record VerifyDocumentInput(uint? Version, string? Note);

/// <summary>POST .../{id}/documents/{attachmentId}/reject. <paramref name="Text"/> is required for <c>other</c>.</summary>
public sealed record RejectDocumentInput(uint? Version, string? ReasonCode, string? Text);

/// <summary>POST .../{id}/requirements/{requirementId}/applicability. <paramref name="Version"/> is the requirement's.</summary>
public sealed record SetApplicabilityInput(uint? Version, bool? Applies, string? Reason);

/// <summary>POST .../{id}/documents/{attachmentId}/replace as a multipart form: the file, and the attachment's version as text.</summary>
public sealed record ReplaceDocumentInput(Stream? Content, string? FileName, string? Version);

/// <summary>A rejection reason as the Reject dialog offers it.</summary>
public sealed record RejectionReasonView(string Code, string Name, bool RequiresText);

public static class ReviewFields
{
    public const string Version = "version";
    public const string Note = "note";
    public const string ReasonCode = "reasonCode";
    public const string Text = "text";
    public const string Applies = "applies";
    public const string Reason = "reason";
    public const string IdempotencyKey = "idempotencyKey";
}

/// <summary>The <c>code</c> of a refused review command (section 14.3). A closed request answers <see cref="ClosedRequests.Code"/>.</summary>
public static class ReviewCodes
{
    public const string IdempotencyKey = DecisionCodes.IdempotencyKey;
    public const string StaleVersion = DecisionCodes.StaleVersion;
    public const string IdempotencyKeyReused = DecisionCodes.IdempotencyKeyReused;

    /// <summary>The request is open but past the review window (D3): 409 with its status.</summary>
    public const string ReviewClosed = "review-closed";

    /// <summary>The viewer uploaded the document (D3): 403.</summary>
    public const string OwnUpload = "own-upload";

    /// <summary>Verify or reject a document that isn't pending review, or isn't reviewed at all: 409.</summary>
    public const string NotPendingReview = "not-pending-review";

    /// <summary>Replace a document that is verified or not reviewed: 409.</summary>
    public const string NotReplaceable = "not-replaceable";

    /// <summary>The document was replaced already: 409.</summary>
    public const string Superseded = "superseded";

    /// <summary>Set the applicability of a requirement that isn't Conditional: 409.</summary>
    public const string NotConditional = "not-conditional";

    /// <summary>Upload a type that isn't one of the request's requirements: 400 on <c>documentTypeId</c>.</summary>
    public const string NotRequirement = "not-requirement";
}

public enum ReviewOutcome
{
    Done,

    /// <summary>The same key already did the same command to the same document: the same answer again.</summary>
    Replayed,

    /// <summary>Field errors, or a missing or malformed key (<see cref="ReviewResult.Code"/>).</summary>
    Invalid,

    /// <summary>Not found, another client's, a request the viewer can't open, or a document they may not see (D7).</summary>
    NotFound,

    /// <summary>The viewer lacks the permission (<see cref="ReviewResult.Refusal"/>), or uploaded the document (<c>own-upload</c>).</summary>
    Forbidden,

    /// <summary>Closed, past the review window, or a document or requirement in the wrong state: 409.</summary>
    Conflict,

    StaleVersion,

    /// <summary>The key already did something else on this request.</summary>
    KeyReused,
}

/// <summary>What a review command changed: the document (the new one, for a replace) or the requirement, and its state.</summary>
/// <param name="State">The verification status, or the requirement's applicability.</param>
public sealed record ReviewDone(int Id, string State, uint Version);

/// <param name="Status">For <see cref="ReviewOutcome.Conflict"/>: the request's current status.</param>
/// <param name="Refusal">For <see cref="ReviewOutcome.Forbidden"/>: the access log's detail, ids only.</param>
/// <param name="CrewMemberId">The request's crew member, for the access log (never with a file name).</param>
/// <param name="ClinicalAttachmentId">A clinical or clearance document the command acted on: the API logs it.</param>
public sealed record ReviewResult(
    ReviewOutcome Outcome,
    ReviewDone? Done = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? Code = null,
    MedicalRequestStage? Status = null,
    string? Refusal = null,
    int? CrewMemberId = null,
    int? ClinicalAttachmentId = null);

/// <summary>The request as read under the review command's row lock.</summary>
public sealed record ReviewState(int Id, MedicalRequestStage Stage, int ClientId, int CrewMemberId);

/// <summary>A document as a review command needs it; never its storage key or file name.</summary>
/// <param name="Superseded">Another document replaces it (D5).</param>
public sealed record ReviewAttachmentFacts(
    int Id,
    int DocumentTypeId,
    DocumentSensitivity Sensitivity,
    string Stage,
    int? UploadedBy,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DocumentVerificationStatus>))] DocumentVerificationStatus? Verification,
    bool Superseded,
    uint Version);

public sealed record ReviewRequirementFacts(int Id, int DocumentTypeId, RequirementLevel Level, RequirementApplicability Applicability, uint Version);

/// <summary>A review history row as the store finds it by key, for replays.</summary>
public sealed record ReviewByKey(DocumentReviewAction Action, int? AttachmentId, int? NewAttachmentId, int? RequirementId);

/// <summary>A verify or reject as the store applies it.</summary>
public sealed record DocumentVerdict(int AttachmentId, bool Verified, int By, DateTimeOffset At, string? ReasonCode, string? Text, Guid IdempotencyKey);

public sealed record ApplicabilityChange(int RequirementId, bool Applies, string Reason, int By, DateTimeOffset At, Guid IdempotencyKey);

public enum ReviewUploadOutcome
{
    Done,
    TooMany,
    Duplicate,
}

public sealed record ReviewUploadResult(ReviewUploadOutcome Outcome, int Id = 0, uint Version = 0);

/// <summary>
/// Review commands' database work (Infrastructure). Scoped to the session's client; visibility follows decision 8: an
/// approver opens any submitted request, everyone opens their own.
/// </summary>
public interface IDocumentReviewStore
{
    /// <summary>Starts the transaction and locks the request row until it ends; null when the viewer can't open it.</summary>
    Task<IDocumentReviewSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken);

    /// <summary>The client's active rejection reasons, in display order.</summary>
    Task<IReadOnlyList<RejectionReasonView>> RejectionReasonsAsync(CancellationToken cancellationToken);
}

/// <summary>One review transaction. Every commit writes its <see cref="MedicalRequestDocumentReview"/> row in it.</summary>
public interface IDocumentReviewSession : IAsyncDisposable
{
    ReviewState State { get; }

    /// <summary>The review this key already did on the request; null when none did.</summary>
    Task<ReviewByKey?> ReviewByKeyAsync(Guid idempotencyKey, CancellationToken cancellationToken);

    /// <summary>What this key already did through another command on the request; null when nothing did.</summary>
    Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken);

    /// <summary>A document of the request that isn't deleted; null otherwise.</summary>
    Task<ReviewAttachmentFacts?> AttachmentAsync(int attachmentId, CancellationToken cancellationToken);

    Task<ReviewRequirementFacts?> RequirementAsync(int requirementId, CancellationToken cancellationToken);

    /// <summary>Whether the type is in the request's requirements snapshot.</summary>
    Task<bool> IsRequirementTypeAsync(int documentTypeId, CancellationToken cancellationToken);

    Task<bool> RejectionReasonActiveAsync(string code, CancellationToken cancellationToken);

    /// <summary>A document type of the client, whatever its status; null when it doesn't exist in the client.</summary>
    Task<DocumentTypeFacts?> DocumentTypeAsync(int documentTypeId, CancellationToken cancellationToken);

    /// <summary>Applies <see cref="MedicalRequestAttachment.Verify"/> or <see cref="MedicalRequestAttachment.Reject"/>, saves and commits. Returns the new version.</summary>
    Task<uint> CommitVerdictAsync(DocumentVerdict verdict, CancellationToken cancellationToken);

    /// <summary>Applies <see cref="MedicalRequestDocumentRequirement.SetApplicability"/>, saves and commits.</summary>
    Task<uint> CommitApplicabilityAsync(ApplicabilityChange change, CancellationToken cancellationToken);

    /// <summary>
    /// Adds a request-creation document pending review, replacing <paramref name="replaces"/> when given (with a
    /// <see cref="DocumentReviewAction.Replaced"/> row under <paramref name="idempotencyKey"/>). Checks the file count
    /// and duplicates; saves and commits only when <see cref="ReviewUploadOutcome.Done"/>.
    /// </summary>
    Task<ReviewUploadResult> CommitUploadAsync(
        NewAttachment attachment, int? replaces, int by, DateTimeOffset at, Guid? idempotencyKey, int maxFiles, CancellationToken cancellationToken);
}

/// <summary>The review commands. Implemented by <see cref="DocumentReviewService"/>.</summary>
public interface IDocumentReviews
{
    Task<ReviewResult> VerifyAsync(int requestId, int attachmentId, VerifyDocumentInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<ReviewResult> RejectAsync(int requestId, int attachmentId, RejectDocumentInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<ReviewResult> ReplaceAsync(int requestId, int attachmentId, ReplaceDocumentInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<ReviewResult> SetApplicabilityAsync(
        int requestId, int requirementId, SetApplicabilityInput input, string? idempotencyKey, CancellationToken cancellationToken);

    /// <summary>Upload a missing requirement while review is open (D3), as a request-creation document pending review.</summary>
    Task<ReviewResult> UploadRequirementAsync(int requestId, StageDocumentUploadInput input, CancellationToken cancellationToken);

    /// <summary>The reasons the Reject dialog offers; null when the viewer can't verify.</summary>
    Task<IReadOnlyList<RejectionReasonView>?> RejectionReasonsAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Verifies, rejects or replaces a document, or sets a requirement's applicability, in one transaction: row lock; then
/// the key (a replay answers the same again), who may, the request's status, the target's state and its version; then
/// the change with its review row. Anything refused saves nothing; a file stored for a refused upload is deleted again.
/// </summary>
public sealed class DocumentReviewService(
    IDocumentReviewStore store,
    IFileStorage storage,
    IAttachmentScanner scanner,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IDocumentReviews
{
    public const string IdempotencyKeyRequired = "Send an Idempotency-Key header (a UUID) with the change.";
    public const string ChooseReason = "Choose why the document is rejected.";
    public const string ReasonUnavailable = "This reason is not available.";
    public const string TextRequired = "Say why the document is rejected.";
    public const string ChooseApplies = "Choose whether the document is required.";
    public const string ApplicabilityReasonRequired = "Say why.";
    public const string TextTooLong = "Use at most 500 characters.";

    public async Task<ReviewResult> VerifyAsync(
        int requestId, int attachmentId, VerifyDocumentInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        var note = MedicalRequestText.Normalize(input.Note);
        var errors = new FieldErrors();
        RequireVersion(input.Version, errors);
        if (note?.Length > MedicalRequestAttachment.ReviewTextMaxLength)
        {
            errors.Add(ReviewFields.Note, TextTooLong);
        }

        return await VerdictAsync(requestId, attachmentId, input.Version, errors, verified: true, null, note, idempotencyKey, cancellationToken);
    }

    public async Task<ReviewResult> RejectAsync(
        int requestId, int attachmentId, RejectDocumentInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        var code = input.ReasonCode?.Trim();
        var text = MedicalRequestText.Normalize(input.Text);
        var errors = new FieldErrors();
        RequireVersion(input.Version, errors);
        if (string.IsNullOrEmpty(code))
        {
            errors.Add(ReviewFields.ReasonCode, ChooseReason);
        }
        else if (code == DocumentRejectionReason.OtherCode && text is null)
        {
            errors.Add(ReviewFields.Text, TextRequired);
        }

        if (text?.Length > MedicalRequestAttachment.ReviewTextMaxLength)
        {
            errors.Add(ReviewFields.Text, TextTooLong);
        }

        return await VerdictAsync(requestId, attachmentId, input.Version, errors, verified: false, code, text, idempotencyKey, cancellationToken);
    }

    private async Task<ReviewResult> VerdictAsync(
        int requestId,
        int attachmentId,
        uint? version,
        FieldErrors errors,
        bool verified,
        string? code,
        string? text,
        string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var command = verified ? "verify-document" : "reject-document";
        if (ParseKey(idempotencyKey) is not { } key)
        {
            return KeyMissing();
        }

        if (currentUser.UserId is not { } userId)
        {
            return new ReviewResult(ReviewOutcome.NotFound);
        }

        if (!permissions.Has(Permissions.MedicalRequestsVerifyDocuments))
        {
            return Forbidden(requestId, command, "not allowed");
        }

        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        await using var session = await store.BeginAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken);
        if (session is null)
        {
            return new ReviewResult(ReviewOutcome.NotFound);
        }

        var state = session.State;
        var action = verified ? DocumentReviewAction.Verified : DocumentReviewAction.Rejected;
        if (await ReplayAsync(session, key, action, attachmentId, null, cancellationToken) is { } replay)
        {
            return replay;
        }

        var attachment = await session.AttachmentAsync(attachmentId, cancellationToken);
        if (attachment is null || !ClinicalAccess.CanRead(attachment.Sensitivity, Viewer()))
        {
            return new ReviewResult(ReviewOutcome.NotFound, CrewMemberId: state.CrewMemberId);
        }

        if (attachment.UploadedBy == userId)
        {
            return new ReviewResult(
                ReviewOutcome.Forbidden, Code: ReviewCodes.OwnUpload, Refusal: $"request {requestId}: {command} {attachmentId} refused, {ReviewCodes.OwnUpload}",
                CrewMemberId: state.CrewMemberId);
        }

        if (WindowRefused(state) is { } closed)
        {
            return closed;
        }

        if (attachment.Superseded)
        {
            return Conflict(state, ReviewCodes.Superseded);
        }

        if (attachment.Verification != DocumentVerificationStatus.PendingReview)
        {
            return Conflict(state, ReviewCodes.NotPendingReview);
        }

        if (attachment.Version != version)
        {
            return Stale(state);
        }

        if (!verified && !await session.RejectionReasonActiveAsync(code!, cancellationToken))
        {
            errors.Add(ReviewFields.ReasonCode, ReasonUnavailable);
            return Invalid(errors);
        }

        var newVersion = await session.CommitVerdictAsync(
            new DocumentVerdict(attachmentId, verified, userId, clock.GetUtcNow(), code, text, key), cancellationToken);
        var status = verified ? DocumentVerificationStatus.Verified : DocumentVerificationStatus.Rejected;
        return new ReviewResult(
            ReviewOutcome.Done, new ReviewDone(attachmentId, status.ToString(), newVersion),
            CrewMemberId: state.CrewMemberId, ClinicalAttachmentId: Clinical(attachment));
    }

    public async Task<ReviewResult> ReplaceAsync(
        int requestId, int attachmentId, ReplaceDocumentInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (ParseKey(idempotencyKey) is not { } key)
        {
            return KeyMissing();
        }

        if (currentUser.UserId is not { } userId)
        {
            return new ReviewResult(ReviewOutcome.NotFound);
        }

        if (!permissions.Has(Permissions.MedicalRequestsUploadDocuments))
        {
            return Forbidden(requestId, "replace-document", "not allowed");
        }

        var version = uint.TryParse(input.Version, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : (uint?)null;
        var errors = new FieldErrors();
        RequireVersion(version, errors);
        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        if (UploadChecks.Size(input.Content) is { } sizeError)
        {
            return Invalid(sizeError);
        }

        await using var session = await store.BeginAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken);
        if (session is null)
        {
            return new ReviewResult(ReviewOutcome.NotFound);
        }

        var state = session.State;
        if (await ReplayAsync(session, key, DocumentReviewAction.Replaced, attachmentId, null, cancellationToken) is { } replay)
        {
            return replay;
        }

        var old = await session.AttachmentAsync(attachmentId, cancellationToken);
        if (old is null || !ClinicalAccess.CanRead(old.Sensitivity, Viewer()))
        {
            return new ReviewResult(ReviewOutcome.NotFound, CrewMemberId: state.CrewMemberId);
        }

        if (WindowRefused(state) is { } closed)
        {
            return closed;
        }

        if (old.Superseded)
        {
            return Conflict(state, ReviewCodes.Superseded);
        }

        if (old.Verification is not (DocumentVerificationStatus.PendingReview or DocumentVerificationStatus.Rejected))
        {
            return Conflict(state, ReviewCodes.NotReplaceable);
        }

        if (old.Version != version)
        {
            return Stale(state);
        }

        var stored = await StoreAsync(session, state, input.Content!, input.FileName, old.DocumentTypeId, attachmentId, userId, key, cancellationToken);
        return stored with { ClinicalAttachmentId = stored.Outcome == ReviewOutcome.Done ? Clinical(old) : null };
    }

    public async Task<ReviewResult> UploadRequirementAsync(int requestId, StageDocumentUploadInput input, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return new ReviewResult(ReviewOutcome.NotFound);
        }

        if (!permissions.Has(Permissions.MedicalRequestsUploadDocuments))
        {
            return Forbidden(requestId, "upload-requirement", "not allowed");
        }

        if (UploadChecks.Size(input.Content) is { } sizeError)
        {
            return Invalid(sizeError);
        }

        await using var session = await store.BeginAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken);
        if (session is null)
        {
            return new ReviewResult(ReviewOutcome.NotFound);
        }

        var state = session.State;
        if (WindowRefused(state) is { } closed)
        {
            return closed;
        }

        var typeId = int.TryParse(input.DocumentTypeId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : (int?)null;
        var type = typeId is { } t ? await session.DocumentTypeAsync(t, cancellationToken) : null;
        if (type is not { IsActive: true } || !type.OfferedAt(DocumentStage.RequestCreation))
        {
            var message = string.IsNullOrEmpty(input.DocumentTypeId) ? AttachmentMessages.ChooseDocumentType : AttachmentMessages.DocumentTypeUnavailable;
            return Invalid(AttachmentResult.Invalid(AttachmentFields.DocumentTypeId, message, AttachmentErrorCodes.DocumentType), state.CrewMemberId);
        }

        if (!await session.IsRequirementTypeAsync(type.Id, cancellationToken))
        {
            return Invalid(
                AttachmentResult.Invalid(AttachmentFields.DocumentTypeId, AttachmentMessages.DocumentTypeUnavailable, ReviewCodes.NotRequirement),
                state.CrewMemberId);
        }

        return await StoreAsync(session, state, input.Content!, input.FileName, type.Id, replaces: null, userId, key: null, cancellationToken);
    }

    public async Task<ReviewResult> SetApplicabilityAsync(
        int requestId, int requirementId, SetApplicabilityInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (ParseKey(idempotencyKey) is not { } key)
        {
            return KeyMissing();
        }

        if (currentUser.UserId is not { } userId)
        {
            return new ReviewResult(ReviewOutcome.NotFound);
        }

        if (!permissions.Has(Permissions.MedicalRequestsVerifyDocuments))
        {
            return Forbidden(requestId, "set-applicability", "not allowed");
        }

        var reason = MedicalRequestText.Normalize(input.Reason);
        var errors = new FieldErrors();
        RequireVersion(input.Version, errors);
        if (input.Applies is null)
        {
            errors.Add(ReviewFields.Applies, ChooseApplies);
        }

        if (reason is null)
        {
            errors.Add(ReviewFields.Reason, ApplicabilityReasonRequired);
        }
        else if (reason.Length > MedicalRequestDocumentRequirement.OverrideReasonMaxLength)
        {
            errors.Add(ReviewFields.Reason, TextTooLong);
        }

        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        await using var session = await store.BeginAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken);
        if (session is null)
        {
            return new ReviewResult(ReviewOutcome.NotFound);
        }

        var state = session.State;
        if (await ReplayAsync(session, key, DocumentReviewAction.ApplicabilitySet, null, requirementId, cancellationToken) is { } replay)
        {
            return replay;
        }

        var requirement = await session.RequirementAsync(requirementId, cancellationToken);
        if (requirement is null)
        {
            return new ReviewResult(ReviewOutcome.NotFound, CrewMemberId: state.CrewMemberId);
        }

        if (WindowRefused(state) is { } closed)
        {
            return closed;
        }

        if (requirement.Level != RequirementLevel.Conditional)
        {
            return Conflict(state, ReviewCodes.NotConditional);
        }

        if (requirement.Version != input.Version)
        {
            return Stale(state);
        }

        var applies = input.Applies!.Value;
        var newVersion = await session.CommitApplicabilityAsync(
            new ApplicabilityChange(requirementId, applies, reason!, userId, clock.GetUtcNow(), key), cancellationToken);
        var applicability = applies ? RequirementApplicability.Applies : RequirementApplicability.DoesNotApply;
        return new ReviewResult(
            ReviewOutcome.Done, new ReviewDone(requirementId, DocumentsTabBuilder.ApplicabilityText(applicability), newVersion),
            CrewMemberId: state.CrewMemberId);
    }

    public async Task<IReadOnlyList<RejectionReasonView>?> RejectionReasonsAsync(CancellationToken cancellationToken) =>
        permissions.Has(Permissions.MedicalRequestsVerifyDocuments) ? await store.RejectionReasonsAsync(cancellationToken) : null;

    /// <summary>Step 4's file checks (section 13.3), then the file is stored and recorded; a file not recorded is deleted again.</summary>
    private async Task<ReviewResult> StoreAsync(
        IDocumentReviewSession session,
        ReviewState state,
        Stream content,
        string? fileName,
        int documentTypeId,
        int? replaces,
        int userId,
        Guid? key,
        CancellationToken cancellationToken)
    {
        var (fileError, inspected, kind, contentType) = await UploadChecks.ContentAsync(content, scanner, cancellationToken);
        if (fileError is not null)
        {
            return Invalid(fileError, state.CrewMemberId);
        }

        var now = clock.GetUtcNow();
        var storageKey = StorageKeys.New(state.ClientId, now);
        var attachment = new NewAttachment(
            documentTypeId, AttachmentFileName.Clean(fileName, kind!.Value), contentType!, inspected!.Length, inspected.Sha256, storageKey, IncludeInRequest: true);

        await storage.SaveAsync(storageKey, content, cancellationToken);
        ReviewUploadResult stored;
        try
        {
            stored = await session.CommitUploadAsync(attachment, replaces, userId, now, key, AttachmentRules.MaxFilesPerRequest, cancellationToken);
        }
        catch
        {
            await storage.TryDeleteAsync(storageKey, CancellationToken.None);
            throw;
        }

        if (stored.Outcome != ReviewUploadOutcome.Done)
        {
            await storage.TryDeleteAsync(storageKey, CancellationToken.None);
        }

        return stored.Outcome switch
        {
            ReviewUploadOutcome.Done => new ReviewResult(
                ReviewOutcome.Done, new ReviewDone(stored.Id, nameof(DocumentVerificationStatus.PendingReview), stored.Version), CrewMemberId: state.CrewMemberId),
            ReviewUploadOutcome.TooMany => Invalid(
                AttachmentResult.Invalid(AttachmentFields.File, AttachmentMessages.TooManyFiles, AttachmentErrorCodes.TooManyFiles), state.CrewMemberId),
            _ => Invalid(AttachmentResult.Invalid(AttachmentFields.File, AttachmentMessages.FileDuplicate, AttachmentErrorCodes.FileDuplicate), state.CrewMemberId),
        };
    }

    /// <summary>A key already used: the same command on the same target replays; anything else is a reused key.</summary>
    private static async Task<ReviewResult?> ReplayAsync(
        IDocumentReviewSession session, Guid key, DocumentReviewAction action, int? attachmentId, int? requirementId, CancellationToken cancellationToken)
    {
        if (await session.ReviewByKeyAsync(key, cancellationToken) is { } earlier)
        {
            if (earlier.Action != action || earlier.AttachmentId != attachmentId || earlier.RequirementId != requirementId)
            {
                return new ReviewResult(ReviewOutcome.KeyReused, Code: ReviewCodes.IdempotencyKeyReused, CrewMemberId: session.State.CrewMemberId);
            }

            // The answer is the original change's target; its state and version are read as they stand now.
            var id = earlier.NewAttachmentId ?? earlier.AttachmentId ?? earlier.RequirementId!.Value;
            var done = earlier.RequirementId is { } r
                ? await session.RequirementAsync(r, cancellationToken) is { } requirement
                    ? new ReviewDone(id, DocumentsTabBuilder.ApplicabilityText(requirement.Applicability), requirement.Version)
                    : null
                : await session.AttachmentAsync(id, cancellationToken) is { } document
                    ? new ReviewDone(id, document.Verification?.ToString() ?? "", document.Version)
                    : null;
            return new ReviewResult(ReviewOutcome.Replayed, done, CrewMemberId: session.State.CrewMemberId);
        }

        return await session.KeyUseAsync(key, cancellationToken) is not null
            ? new ReviewResult(ReviewOutcome.KeyReused, Code: ReviewCodes.IdempotencyKeyReused, CrewMemberId: session.State.CrewMemberId)
            : null;
    }

    /// <summary>D3: closed (<c>request-closed</c>), or open but past the review window (<c>review-closed</c>).</summary>
    private static ReviewResult? WindowRefused(ReviewState state) =>
        ClosedRequests.IsClosed(state.Stage)
            ? new ReviewResult(ReviewOutcome.Conflict, Code: ClosedRequests.Code, Status: state.Stage, CrewMemberId: state.CrewMemberId)
            : DocumentReviewRules.ReviewOpen(state.Stage)
                ? null
                : new ReviewResult(ReviewOutcome.Conflict, Code: ReviewCodes.ReviewClosed, Status: state.Stage, CrewMemberId: state.CrewMemberId);

    /// <summary>The viewer's clinical access, the one input <see cref="ClinicalAccess"/> needs here.</summary>
    private RequestViewerContext Viewer() => new(
        IsCreator: false, IsSubmitter: false, CanCreate: false, CanApprove: false, CanViewAuditTrail: false,
        CanViewClinicalDocuments: permissions.Has(Permissions.MedicalRequestsViewClinicalDocuments),
        CanViewClearance: permissions.Has(Permissions.MedicalRequestsViewClearance));

    private static int? Clinical(ReviewAttachmentFacts attachment) => attachment.Sensitivity == DocumentSensitivity.Standard ? null : attachment.Id;

    private static Guid? ParseKey(string? idempotencyKey) =>
        Guid.TryParseExact(idempotencyKey?.Trim(), "D", out var key) && key != Guid.Empty ? key : null;

    private static void RequireVersion(uint? version, FieldErrors errors)
    {
        if (version is null)
        {
            errors.Add(ReviewFields.Version, MedicalRequestDraftValidator.VersionRequired);
        }
    }

    private static ReviewResult KeyMissing()
    {
        var errors = new FieldErrors();
        errors.Add(ReviewFields.IdempotencyKey, IdempotencyKeyRequired);
        return new ReviewResult(ReviewOutcome.Invalid, Errors: errors.ToDictionary(), Code: ReviewCodes.IdempotencyKey);
    }

    private static ReviewResult Invalid(FieldErrors errors) => new(ReviewOutcome.Invalid, Errors: errors.ToDictionary());

    private static ReviewResult Invalid(AttachmentResult error, int? crewMemberId = null) =>
        new(ReviewOutcome.Invalid, Errors: error.Errors, Code: error.Code, CrewMemberId: crewMemberId);

    private static ReviewResult Conflict(ReviewState state, string code) =>
        new(ReviewOutcome.Conflict, Code: code, Status: state.Stage, CrewMemberId: state.CrewMemberId);

    private static ReviewResult Stale(ReviewState state) =>
        new(ReviewOutcome.StaleVersion, Code: ReviewCodes.StaleVersion, CrewMemberId: state.CrewMemberId);

    private static ReviewResult Forbidden(int requestId, string command, string why) =>
        new(ReviewOutcome.Forbidden, Refusal: $"request {requestId}: {command} refused, {why}");
}
