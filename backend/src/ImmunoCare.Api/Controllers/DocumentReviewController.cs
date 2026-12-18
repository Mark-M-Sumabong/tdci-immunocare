using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Api.Hosting;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// Document verification on the Documents tab (docs/architecture/medical-request-detail.md, section 14.3): verify,
/// reject or replace a request-creation document, set whether a Conditional requirement applies, upload a missing
/// requirement, and the rejection reasons. Visibility follows decision 8 (anyone else gets 404). A missing permission
/// is refused and logged by the filter.
/// <list type="bullet">
/// <item>The change and its review row are written in one transaction by the service. The access log entry is written
/// after it, with ids and codes only: never a file name, a note, a rejection text or a reason.</item>
/// <item>A refusal (own upload, closed request) is written to the access log on its own, so a rollback can't lose it.</item>
/// <item>A replayed key answers the first result again with <c>Idempotent-Replayed: true</c> and isn't logged again.</item>
/// </list>
/// </summary>
[ApiController]
[Route("api/medical-requests")]
[RequirePermission(Permissions.MedicalRequestsView)]
public sealed class DocumentReviewController(IDocumentReviews reviews, IAccessLog accessLog, ILogger<DocumentReviewController> logger) : ControllerBase
{
    /// <summary>Verifies a document pending review. Needs the <c>Idempotency-Key</c> header; <c>version</c> is the document's.</summary>
    [HttpPost("{id:int}/documents/{attachmentId:int}/verify")]
    [RequirePermission(Permissions.MedicalRequestsVerifyDocuments)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ReviewDone>> Verify(
        int id,
        int attachmentId,
        VerifyDocumentInput? request,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var result = await reviews.VerifyAsync(id, attachmentId, request ?? new VerifyDocumentInput(null, null), idempotencyKey, cancellationToken);
        return await AnswerAsync(
            id, "verify-document", result,
            done => Entry(AccessEvents.DocumentVerified, result, $"request {id}, attachment {attachmentId}"),
            cancellationToken);
    }

    /// <summary>Rejects a document pending review with a reason (text required for <c>other</c>). Same key and version rules as verify.</summary>
    [HttpPost("{id:int}/documents/{attachmentId:int}/reject")]
    [RequirePermission(Permissions.MedicalRequestsVerifyDocuments)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ReviewDone>> Reject(
        int id,
        int attachmentId,
        RejectDocumentInput? request,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var input = request ?? new RejectDocumentInput(null, null, null);
        var result = await reviews.RejectAsync(id, attachmentId, input, idempotencyKey, cancellationToken);

        // The code was checked against the client's active reasons before anything was saved.
        return await AnswerAsync(
            id, "reject-document", result,
            done => Entry(AccessEvents.DocumentRejected, result, $"request {id}, attachment {attachmentId}, reason {input.ReasonCode?.Trim()}"),
            cancellationToken);
    }

    /// <summary>
    /// Replaces a document pending review or rejected (<c>multipart/form-data</c>: <c>file</c>, <c>version</c>), with
    /// Step 4's file checks. Needs the <c>Idempotency-Key</c> header. Answers the new document. A body over the limit
    /// answers 413 <c>file-too-large</c>.
    /// </summary>
    [HttpPost("{id:int}/documents/{attachmentId:int}/replace")]
    [RequirePermission(Permissions.MedicalRequestsUploadDocuments)]
    [RequestSizeLimit(AttachmentRules.UploadRequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentRules.UploadRequestLimitBytes)]
    [ReadsFormItself]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<ReviewDone>> Replace(
        int id,
        int attachmentId,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (await ReadFormAsync(cancellationToken) is not { } form)
        {
            return TooLarge();
        }

        var file = form.Files.GetFile(AttachmentFields.File);
        await using var content = file?.OpenReadStream();
        var result = await reviews.ReplaceAsync(
            id, attachmentId, new ReplaceDocumentInput(content, file?.FileName, form[ReviewFields.Version].FirstOrDefault()), idempotencyKey, cancellationToken);
        return await AnswerAsync(
            id, "replace-document", result,
            done => Entry(AccessEvents.DocumentReplaced, result, $"request {id}, attachment {attachmentId} replaced by {done.Id}"),
            cancellationToken);
    }

    /// <summary>Sets whether a Conditional requirement applies, with a reason. Needs the <c>Idempotency-Key</c> header; <c>version</c> is the requirement's.</summary>
    [HttpPost("{id:int}/requirements/{requirementId:int}/applicability")]
    [RequirePermission(Permissions.MedicalRequestsVerifyDocuments)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ReviewDone>> SetApplicability(
        int id,
        int requirementId,
        SetApplicabilityInput? request,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var result = await reviews.SetApplicabilityAsync(id, requirementId, request ?? new SetApplicabilityInput(null, null, null), idempotencyKey, cancellationToken);
        return await AnswerAsync(
            id, "set-applicability", result,
            done => Entry(
                AccessEvents.RequirementApplicabilitySet, result,
                $"request {id}, requirement {requirementId}, {(done.State == nameof(RequirementApplicability.Applies) ? "applies" : "does-not-apply")}"),
            cancellationToken);
    }

    /// <summary>
    /// Uploads a missing requirement while review is open (<c>multipart/form-data</c>: <c>file</c>,
    /// <c>documentTypeId</c>, a type in the request's requirements), as a request-creation document pending review.
    /// The frame's stage upload (<c>POST {id}/documents</c>) is unchanged.
    /// </summary>
    [HttpPost("{id:int}/requirements/documents")]
    [RequirePermission(Permissions.MedicalRequestsUploadDocuments)]
    [RequestSizeLimit(AttachmentRules.UploadRequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentRules.UploadRequestLimitBytes)]
    [ReadsFormItself]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<ReviewDone>> UploadRequirement(int id, CancellationToken cancellationToken)
    {
        if (await ReadFormAsync(cancellationToken) is not { } form)
        {
            return TooLarge();
        }

        var file = form.Files.GetFile(AttachmentFields.File);
        await using var content = file?.OpenReadStream();
        var result = await reviews.UploadRequirementAsync(
            id, new StageDocumentUploadInput(content, file?.FileName, form[AttachmentFields.DocumentTypeId].FirstOrDefault()), cancellationToken);
        return await AnswerAsync(
            id, "upload-requirement", result,
            done => Entry(AccessEvents.DocumentUploaded, result, $"request {id}, attachment {done.Id}, stage {DocumentStage.RequestCreation}"),
            cancellationToken);
    }

    /// <summary>The reasons the Reject dialog offers, in display order.</summary>
    [HttpGet("rejection-reasons")]
    [RequirePermission(Permissions.MedicalRequestsVerifyDocuments)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<RejectionReasonView>>> RejectionReasons(CancellationToken cancellationToken) =>
        await reviews.RejectionReasonsAsync(cancellationToken) is { } reasons
            ? Ok(reasons)
            : Problem(title: "Forbidden", detail: "You can't verify documents.", statusCode: StatusCodes.Status403Forbidden);

    private async Task<ActionResult<ReviewDone>> AnswerAsync(
        int id, string command, ReviewResult result, Func<ReviewDone, AccessEntry> done, CancellationToken cancellationToken)
    {
        if (ClosedRequestRefusals.EntryFor(id, command, result.Code) is { } closed)
        {
            await RecordAsync(closed, "a refused change to a closed request", cancellationToken);
        }
        else if (result.Refusal is { } refusal)
        {
            await RecordAsync(new AccessEntry(AccessEvents.AccessDenied, Detail: refusal), "a refused document review", cancellationToken);
        }

        switch (result.Outcome)
        {
            case ReviewOutcome.Done:
                await RecordAsync(done(result.Done!), "a document review", cancellationToken);
                return Ok(result.Done);
            case ReviewOutcome.Replayed:
                Response.Headers[SubmissionController.ReplayedHeader] = "true";
                return Ok(result.Done);
            case ReviewOutcome.Invalid:
                return Validation(result.Errors, result.Code);
            case ReviewOutcome.NotFound:
                return Problem(title: "Not found", detail: "This request or document is not available.", statusCode: StatusCodes.Status404NotFound);
            case ReviewOutcome.Forbidden when result.Code == ReviewCodes.OwnUpload:
                return Coded(StatusCodes.Status403Forbidden, "Your own upload", "You uploaded this document, so someone else must review it.", result);
            case ReviewOutcome.Forbidden:
                return Problem(title: "Forbidden", detail: "You can't change this request's documents.", statusCode: StatusCodes.Status403Forbidden);
            case ReviewOutcome.Conflict:
                return Coded(StatusCodes.Status409Conflict, ConflictTitle(result.Code), "Reload the request to see its documents and status.", result);
            case ReviewOutcome.StaleVersion:
                return Coded(StatusCodes.Status409Conflict, "Changed since you opened it", "This was changed since you opened it. Reload it and try again.", result);
            case ReviewOutcome.KeyReused:
                return Coded(StatusCodes.Status409Conflict, "Key already used", "This Idempotency-Key was already used for another change.", result);
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

    private static string ConflictTitle(string? code) => code switch
    {
        ClosedRequests.Code => "Request closed",
        ReviewCodes.ReviewClosed => "Review closed",
        ReviewCodes.NotPendingReview => "Not pending review",
        ReviewCodes.NotReplaceable => "Can't be replaced",
        ReviewCodes.Superseded => "Already replaced",
        ReviewCodes.NotConditional => "Not conditional",
        _ => "Conflict",
    };

    /// <summary>The success entry: against the crew member, ids and codes only; marked when the document is clinical.</summary>
    private static AccessEntry Entry(string accessEvent, ReviewResult result, FormattableString detail) => new(
        accessEvent,
        SubjectType: SubjectTypes.CrewMember,
        SubjectIds: result.CrewMemberId is { } crew ? [crew] : null,
        Detail: FormattableString.Invariant(detail) + (result.ClinicalAttachmentId is not null ? ", clinical" : ""));

    /// <summary>The form, or null when the body is over the limit.</summary>
    private async Task<IFormCollection?> ReadFormAsync(CancellationToken cancellationToken)
    {
        try
        {
            return Request.HasFormContentType ? await Request.ReadFormAsync(cancellationToken) : FormCollection.Empty;
        }
        catch (Exception e) when (e is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } or InvalidDataException)
        {
            return null;
        }
    }

    private ObjectResult TooLarge() => Validation(
        new Dictionary<string, string[]> { [AttachmentFields.File] = [AttachmentMessages.FileTooLarge] },
        AttachmentErrorCodes.FileTooLarge,
        StatusCodes.Status413PayloadTooLarge);

    /// <summary>The answer is already decided; failing to log must not turn it into a 500. Logged without the detail.</summary>
    private async Task RecordAsync(AccessEntry entry, string what, CancellationToken cancellationToken)
    {
        try
        {
            await accessLog.RecordAsync(entry, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Could not record {What} in the access log.", what);
        }
    }

    private ObjectResult Coded(int status, string title, string detail, ReviewResult result)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, status, title, detail: detail);
        if (result.Code is { } code)
        {
            problem.Extensions["code"] = code;
        }

        if (result.Status is { } stage)
        {
            problem.Extensions["status"] = stage.ToString();
        }

        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }

    private ObjectResult Validation(IReadOnlyDictionary<string, string[]>? errors, string? code, int status = StatusCodes.Status400BadRequest)
    {
        var modelState = new ModelStateDictionary();
        foreach (var (field, messages) in errors ?? new Dictionary<string, string[]>())
        {
            foreach (var message in messages)
            {
                modelState.AddModelError(field, message);
            }
        }

        var problem = ProblemDetailsFactory.CreateValidationProblemDetails(HttpContext, modelState, status);
        if (code is not null)
        {
            problem.Extensions["code"] = code;
        }

        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }
}
