using System.Globalization;
using System.Text;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Api.Hosting;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Net.Http.Headers;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// Create Medical Request Step 4, Review &amp; Attach (docs/architecture/medical-request-draft.md, section 13.10): the
/// document types, the draft's attachments and required documents, the remarks and the readiness check. Same base
/// path and permissions as <see cref="MedicalRequestsController"/>; the caller's own drafts only. Serving a file is
/// logged before anything is streamed (fail closed). File names are never logged.
/// </summary>
[ApiController]
[Route("api/medical-requests")]
[RequirePermission(Permissions.MedicalRequestsView)]
[RequirePermission(Permissions.MedicalRequestsCreate)]
public sealed class ReviewAttachController(
    IMedicalRequestAttachments attachments,
    IReviewDrafts review,
    ISubmissionReadiness readiness,
    ISubmittedRequests submittedRequests,
    IAccessLog accessLog) : ControllerBase
{
    public const string Inline = "inline";
    public const string Attachment = "attachment";

    [HttpGet("lookups/document-types")]
    public async Task<ActionResult<IReadOnlyList<DocumentTypeView>>> DocumentTypes(CancellationToken cancellationToken) =>
        Ok(await attachments.ListDocumentTypesAsync(cancellationToken));

    /// <summary>The package's required document types and whether an included attachment of each exists.</summary>
    [HttpGet("drafts/{id:int}/required-documents")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RequiredDocumentsView>> RequiredDocuments(int id, CancellationToken cancellationToken) =>
        await attachments.GetRequiredDocumentsAsync(id, cancellationToken) is { } required
            ? Ok(required)
            : await DraftProblems.MissingDraftAsync(this, submittedRequests, id, DraftNotFound, cancellationToken);

    /// <summary>The draft's attachments that aren't deleted, oldest first; never a storage key or a URL.</summary>
    [HttpGet("drafts/{id:int}/attachments")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<IReadOnlyList<AttachmentView>>> Attachments(int id, CancellationToken cancellationToken) =>
        await attachments.ListAsync(id, cancellationToken) is { } list
            ? Ok(list)
            : await DraftProblems.MissingDraftAsync(this, submittedRequests, id, DraftNotFound, cancellationToken);

    /// <summary>
    /// Uploads one file (<c>multipart/form-data</c>: <c>file</c>, <c>documentTypeId</c>, <c>includeInRequest</c>). Only
    /// this endpoint accepts a body over the global limit: 10 MB plus 64 KB for the form. A body over that answers 413
    /// with the same problem as a file over 10 MB (<c>file-too-large</c>).
    /// </summary>
    [HttpPost("drafts/{id:int}/attachments")]
    [RequestSizeLimit(AttachmentRules.UploadRequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentRules.UploadRequestLimitBytes)]
    [ReadsFormItself]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<AttachmentView>> Upload(int id, CancellationToken cancellationToken)
    {
        IFormCollection form;
        try
        {
            form = Request.HasFormContentType ? await Request.ReadFormAsync(cancellationToken) : FormCollection.Empty;
        }
        catch (Exception e) when (e is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } or InvalidDataException)
        {
            // The body is larger than the limit (Kestrel's 413, or the multipart reader's own limit).
            return Problem(StatusCodes.Status413PayloadTooLarge, AttachmentErrorCodes.FileTooLarge,
                new Dictionary<string, string[]> { [AttachmentFields.File] = [AttachmentMessages.FileTooLarge] });
        }

        var file = form.Files.GetFile(AttachmentFields.File);
        // The form framework keeps a file over 64 KB in a temporary file, which it deletes after the request; its
        // stream can seek, as the checks need.
        await using var content = file?.OpenReadStream();
        var result = await attachments.UploadAsync(
            id,
            new AttachmentUploadInput(content, file?.FileName, form[AttachmentFields.DocumentTypeId].FirstOrDefault(), form[AttachmentFields.IncludeInRequest].FirstOrDefault()),
            cancellationToken);
        return result.Outcome == AttachmentOutcome.Saved
            ? CreatedAtAction(nameof(Attachments), new { id }, result.Attachment)
            : Answer(result);
    }

    /// <summary>Changes the document type and/or the include flag. <c>version</c> is the attachment's own (from the list).</summary>
    [HttpPatch("drafts/{id:int}/attachments/{attachmentId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<AttachmentView>> UpdateAttachment(
        int id, int attachmentId, AttachmentChangeInput? request, CancellationToken cancellationToken)
    {
        var result = await attachments.UpdateAsync(id, attachmentId, request ?? new AttachmentChangeInput(null, null, null), cancellationToken);
        return result.Outcome == AttachmentOutcome.Saved ? Ok(result.Attachment) : Answer(result);
    }

    /// <summary>
    /// Streams the file, <c>inline</c> (the default; shown in the browser) or as an <c>attachment</c> (downloaded).
    /// The access event is written first; if that fails, nothing is served.
    /// </summary>
    [HttpGet("drafts/{id:int}/attachments/{attachmentId:int}/content")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Content(int id, int attachmentId, [FromQuery] string? disposition, CancellationToken cancellationToken)
    {
        var mode = disposition?.Trim().ToLowerInvariant() ?? Inline;
        if (mode is not (Inline or Attachment))
        {
            var modelState = new ModelStateDictionary();
            modelState.AddModelError("disposition", "Choose inline or attachment.");
            return ValidationProblem(modelState);
        }

        var content = await attachments.GetContentAsync(id, attachmentId, cancellationToken);
        if (content is null)
        {
            return await DraftProblems.MissingDraftAsync(this, submittedRequests, id, AttachmentNotFound, cancellationToken);
        }

        await accessLog.RecordAsync(
            new AccessEntry(
                mode == Inline ? AccessEvents.AttachmentViewed : AccessEvents.AttachmentDownloaded,
                SubjectType: SubjectTypes.CrewMember,
                SubjectIds: [content.CrewMemberId],
                Detail: string.Create(CultureInfo.InvariantCulture, $"draft {content.DraftId}, attachment {content.AttachmentId}")),
            cancellationToken);

        var stream = await content.OpenAsync(cancellationToken);
        if (stream is null)
        {
            // The row exists but its file doesn't (e.g. removed from the disk): nothing to serve.
            return AttachmentNotFound();
        }

        var headers = Response.Headers;
        headers[HeaderNames.ContentDisposition] = ContentDisposition(mode, content.FileName);
        headers[HeaderNames.XContentTypeOptions] = "nosniff";
        headers[HeaderNames.CacheControl] = "no-store";
        headers[HeaderNames.ContentSecurityPolicy] = SecurityHeaders.AttachmentContentSecurityPolicy;
        return File(stream, content.ContentType);
    }

    /// <summary>Soft-deletes the attachment: 204, also when it was deleted already.</summary>
    [HttpDelete("drafts/{id:int}/attachments/{attachmentId:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DeleteAttachment(int id, int attachmentId, CancellationToken cancellationToken) =>
        await attachments.DeleteAsync(id, attachmentId, cancellationToken) switch
        {
            AttachmentDeleteOutcome.Deleted => NoContent(),
            AttachmentDeleteOutcome.NotADraft => NotADraft(),
            _ => AttachmentNotFound(),
        };

    /// <summary>
    /// Saves the remarks (the request's <c>version</c>, like Steps 1–3). In <c>advance</c> mode every readiness rule
    /// must pass first, judged with these remarks; otherwise nothing is saved and the 400 carries <c>readiness</c>.
    /// </summary>
    [HttpPut("drafts/{id:int}/review")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ReviewSaved>> UpdateReview(int id, ReviewInput? request, CancellationToken cancellationToken)
    {
        var (result, check) = await review.UpdateAsync(id, request ?? new ReviewInput(null, null, null), cancellationToken);
        return result.Outcome switch
        {
            DraftSaveOutcome.Saved => Ok(ReviewSaved.Of(result.Saved!, check!)),
            DraftSaveOutcome.Invalid => Invalid(result.Errors!, check),
            DraftSaveOutcome.NotFound => DraftNotFound(),
            DraftSaveOutcome.StaleVersion => Conflict(
                MedicalRequestsController.StaleVersionCode,
                "Draft changed",
                "This draft was changed since you opened it. Reload it to see the latest version."),
            DraftSaveOutcome.NotADraft => NotADraft(),
            _ => throw new InvalidOperationException($"Unexpected outcome {result.Outcome}."),
        };
    }

    /// <summary>The submission readiness of the saved draft, worked out now (section 13.9).</summary>
    [HttpGet("drafts/{id:int}/readiness")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ReadinessResult>> Readiness(int id, CancellationToken cancellationToken) =>
        await readiness.CheckAsync(id, cancellationToken) is { } result
            ? Ok(result)
            : await DraftProblems.MissingDraftAsync(this, submittedRequests, id, DraftNotFound, cancellationToken);

    /// <summary>
    /// RFC 6266: <c>filename*</c> carries the cleaned name in UTF-8; <c>filename</c> is an ASCII fallback for old clients.
    /// </summary>
    internal static string ContentDisposition(string mode, string fileName)
    {
        var ascii = new StringBuilder(fileName.Length);
        foreach (var c in fileName.Normalize(NormalizationForm.FormD))
        {
            if (c is >= ' ' and <= '~' and not ('"' or '\\'))
            {
                ascii.Append(c);
            }
            else if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
            {
                ascii.Append('_');
            }
        }

        var header = new ContentDispositionHeaderValue(mode);
        // SetHttpFileName also sets an ASCII filename (every other character as "_"); the one above, without accents, replaces it.
        header.SetHttpFileName(fileName);
        header.FileName = ascii.ToString();
        return header.ToString();
    }

    private ActionResult Answer(AttachmentResult result) => result.Outcome switch
    {
        AttachmentOutcome.Invalid => Problem(StatusCodes.Status400BadRequest, result.Code!, result.Errors!),
        AttachmentOutcome.NotFound => AttachmentNotFound(),
        AttachmentOutcome.StaleVersion => Conflict(
            MedicalRequestsController.StaleVersionCode,
            "Attachment changed",
            "This file was changed since you loaded it. Reload the list to see the latest version."),
        AttachmentOutcome.NotADraft => NotADraft(),
        _ => throw new InvalidOperationException($"Unexpected outcome {result.Outcome}."),
    };

    /// <summary>A validation problem with <c>errors</c> and the upload's <c>code</c> (section 13.10).</summary>
    private ObjectResult Problem(int status, string code, IReadOnlyDictionary<string, string[]> errors)
    {
        var problem = ProblemDetailsFactory.CreateValidationProblemDetails(HttpContext, ToModelState(errors), status);
        problem.Extensions["code"] = code;
        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }

    /// <summary>A review 400: the field errors and, in advance mode, the <c>readiness</c> that failed.</summary>
    private ObjectResult Invalid(IReadOnlyDictionary<string, string[]> errors, ReadinessResult? check)
    {
        var problem = ProblemDetailsFactory.CreateValidationProblemDetails(HttpContext, ToModelState(errors), StatusCodes.Status400BadRequest);
        if (check is not null)
        {
            problem.Extensions["readiness"] = check;
        }

        return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
    }

    private static ModelStateDictionary ToModelState(IReadOnlyDictionary<string, string[]> errors)
    {
        var modelState = new ModelStateDictionary();
        foreach (var (field, messages) in errors)
        {
            foreach (var message in messages)
            {
                modelState.AddModelError(field, message);
            }
        }

        return modelState;
    }

    private ObjectResult DraftNotFound() =>
        Problem(title: "Draft not found", detail: "This draft is not available.", statusCode: StatusCodes.Status404NotFound);

    private ObjectResult AttachmentNotFound() =>
        Problem(title: "Not found", detail: "This draft or file is not available.", statusCode: StatusCodes.Status404NotFound);

    private ObjectResult NotADraft() => DraftProblems.NotADraft(this);

    private ObjectResult Conflict(string code, string title, string detail)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, StatusCodes.Status409Conflict, title, detail: detail);
        problem.Extensions["code"] = code;
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict, ContentTypes = { "application/problem+json" } };
    }
}
