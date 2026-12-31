using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Api.Hosting;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Net.Http.Headers;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// Record updates (docs/architecture/crew-medical-records.md, sections 10 and 12, E2): prepare a change to a crew member's
/// record, then apply it or send it for approval. Not <c>update-requests</c>, which only ask somebody to update a record.
/// Everything here needs <c>crew-records.view</c> and <c>view-clinical</c>; preparing one also <c>request-update</c>. The
/// service decides every rule; this controller answers and logs:
/// <list type="bullet">
/// <item>Changes are in the change history, in their own transaction, without the values. Opening an update and its files
/// is written to the access log before they are sent.</item>
/// <item>An update the user may not read answers 404 like one that doesn't exist, and is logged as a refusal.</item>
/// </list>
/// </summary>
[ApiController]
[Route("api/crew-medical-records")]
[RequirePermission(Permissions.CrewRecordsView)]
public sealed class CrewRecordUpdatesController(IRecordChanges changes, IAccessLog accessLog, ILogger<CrewRecordUpdatesController> logger) : ControllerBase
{
    /// <summary>What can be updated for this crew member, the choices of every step, and the user's draft if there is one.</summary>
    [HttpGet("{crewId:int}/record-updates/options")]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [RequirePermission(Permissions.CrewRecordsRequestUpdate)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RecordChangeOptionsView>> Options(int crewId, CancellationToken cancellationToken)
    {
        var result = await changes.OptionsAsync(crewId, cancellationToken);
        if (await ProblemAsync(result, cancellationToken) is { } problem)
        {
            return problem;
        }

        await LogAsync(AccessEvents.CrewRecordClinicalViewed, crewId, "record update options", cancellationToken);
        return Ok(result.Options);
    }

    /// <summary>
    /// Starts an update: <c>type</c> <c>update</c>, <c>add</c>, <c>correct</c> or <c>end-use</c>, the certificate or the
    /// examination, and the reason; or <c>fromUpdateId</c>, a rejected or withdrawn one of the user's. A user has one draft
    /// per crew member: starting again answers the one there is, so no <c>Idempotency-Key</c> is needed. 409
    /// <c>update-pending</c>, <c>stale-record</c>.
    /// </summary>
    [HttpPost("{crewId:int}/record-updates")]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [RequirePermission(Permissions.CrewRecordsRequestUpdate)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordChangeView>> Start(int crewId, RecordChangeStartInput? input, CancellationToken cancellationToken) =>
        await OpenedAsync(await changes.StartAsync(crewId, input ?? new RecordChangeStartInput(null, null, null, null), cancellationToken), cancellationToken);

    /// <summary>
    /// The record updates waiting for the user's decision, or with <c>view=decided</c> the last 50 they decided. No values,
    /// only what is updated and why.
    /// </summary>
    [HttpGet("record-updates/approvals")]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<RecordChangeApprovalsView>> Approvals([FromQuery] string? view, CancellationToken cancellationToken)
    {
        var chosen = view?.Trim().ToLowerInvariant() ?? "pending";
        if (chosen is not ("pending" or "decided"))
        {
            return Validation(new Dictionary<string, string[]> { ["view"] = ["Use pending or decided."] });
        }

        var list = await changes.ApprovalsAsync(chosen == "decided", cancellationToken);
        if (list is { Items.Count: > 0 })
        {
            await accessLog.RecordAsync(
                new AccessEntry(
                    AccessEvents.CrewRecordsListed,
                    SubjectType: SubjectTypes.CrewMember,
                    SubjectIds: [.. list.Items.Select(i => i.CrewId).Distinct().Order()],
                    Detail: string.Create(CultureInfo.InvariantCulture, $"record updates to approve, {chosen}: {list.Items.Count}")),
                cancellationToken);
        }

        return list is null ? NotAvailable() : Ok(list);
    }

    /// <summary>
    /// One update: its values before and after, documents, checks, approval, and the crew member's status now. A draft only
    /// for its author; afterwards also for its approvers and users with <c>crew-records.edit</c>.
    /// </summary>
    [HttpGet("record-updates/{id:int}")]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RecordChangeView>> Update(int id, CancellationToken cancellationToken) =>
        await OpenedAsync(await changes.GetAsync(id, cancellationToken), cancellationToken);

    /// <summary>
    /// Saves one step of the draft: <c>request</c> or <c>information</c>. <c>values</c> has all of the step's fields; one
    /// that is left out is cleared. <c>complete: false</c> saves a draft with required fields still empty. 409
    /// <c>stale-version</c>, <c>stale-record</c>, <c>update-submitted</c>.
    /// </summary>
    [HttpPatch("record-updates/{id:int}")]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [RequirePermission(Permissions.CrewRecordsRequestUpdate)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordChangeView>> SaveStep(int id, RecordChangeStepInput? input, CancellationToken cancellationToken) =>
        await ChangedAsync(await changes.SaveStepAsync(id, input ?? new RecordChangeStepInput(null, null, null), cancellationToken), cancellationToken);

    /// <summary>Deletes the user's own draft with its files. A submitted update is withdrawn instead.</summary>
    [HttpDelete("record-updates/{id:int}")]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [RequirePermission(Permissions.CrewRecordsRequestUpdate)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Discard(int id, CancellationToken cancellationToken) =>
        await ProblemAsync(await changes.DiscardAsync(id, cancellationToken), cancellationToken) is { } problem ? problem : NoContent();

    // ---- Documents ----

    /// <summary>
    /// Adds a document (<c>multipart/form-data</c>: <c>file</c>, and <c>documentTypeId</c> for a supporting one). Without a
    /// type it is the certificate's own file and takes an earlier one's place. PDF, JPEG or PNG, 10 MB, at most 20. A body
    /// over the limit answers 413 <c>file-too-large</c>.
    /// </summary>
    [HttpPost("record-updates/{id:int}/documents")]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [RequirePermission(Permissions.CrewRecordsRequestUpdate)]
    [RequestSizeLimit(AttachmentRules.UploadRequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentRules.UploadRequestLimitBytes)]
    [ReadsFormItself]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<RecordChangeView>> AddDocument(int id, CancellationToken cancellationToken)
    {
        IFormCollection form;
        try
        {
            form = Request.HasFormContentType ? await Request.ReadFormAsync(cancellationToken) : FormCollection.Empty;
        }
        catch (Exception e) when (e is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } or InvalidDataException)
        {
            return Validation(
                new Dictionary<string, string[]> { [AttachmentFields.File] = [AttachmentMessages.FileTooLarge] },
                AttachmentErrorCodes.FileTooLarge,
                StatusCodes.Status413PayloadTooLarge);
        }

        var file = form.Files.GetFile(AttachmentFields.File);
        await using var content = file?.OpenReadStream();
        var input = new RecordChangeDocumentInput(content, file?.FileName, form[AttachmentFields.DocumentTypeId].FirstOrDefault());
        return await ChangedAsync(await changes.AddDocumentAsync(id, input, cancellationToken), cancellationToken);
    }

    [HttpDelete("record-updates/{id:int}/documents/{documentId:int}")]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [RequirePermission(Permissions.CrewRecordsRequestUpdate)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordChangeView>> RemoveDocument(int id, int documentId, CancellationToken cancellationToken) =>
        await ChangedAsync(await changes.RemoveDocumentAsync(id, documentId, cancellationToken), cancellationToken);

    /// <summary>A document of an update the user may read. <c>disposition</c> is <c>inline</c> or <c>attachment</c>.</summary>
    [HttpGet("record-updates/{id:int}/documents/{documentId:int}/content")]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DocumentContent(int id, int documentId, [FromQuery] string? disposition, CancellationToken cancellationToken)
    {
        var mode = disposition?.Trim().ToLowerInvariant() ?? ReviewAttachController.Inline;
        if (mode is not (ReviewAttachController.Inline or ReviewAttachController.Attachment))
        {
            return Validation(new Dictionary<string, string[]> { ["disposition"] = ["Choose inline or attachment."] });
        }

        var result = await changes.DocumentAsync(id, documentId, cancellationToken);
        if (await ProblemAsync(result, cancellationToken) is { } problem)
        {
            return problem;
        }

        var file = result.File!;

        // Fail closed: nothing is read from storage without a record of who opened it.
        await LogAsync(
            mode == ReviewAttachController.Inline ? AccessEvents.CrewRecordFileViewed : AccessEvents.CrewRecordFileDownloaded,
            result.CrewMemberId!.Value, string.Create(CultureInfo.InvariantCulture, $"record update {id}, file {documentId}"), cancellationToken);
        if (await file.OpenAsync(cancellationToken) is not { } stream)
        {
            return NotAvailable();
        }

        var headers = Response.Headers;
        headers[HeaderNames.ContentDisposition] = ReviewAttachController.ContentDisposition(mode, file.FileName);
        headers[HeaderNames.XContentTypeOptions] = "nosniff";
        headers[HeaderNames.CacheControl] = "no-store";
        headers[HeaderNames.ContentSecurityPolicy] = SecurityHeaders.AttachmentContentSecurityPolicy;
        return File(stream, file.ContentType);
    }

    // ---- Submit and decide ----

    /// <summary>
    /// Runs every rule over the draft and changes nothing. <c>compliance</c> and <c>readiness</c> are what the crew member
    /// will have once the update is applied; null while a check fails. 409 <c>stale-record</c>.
    /// </summary>
    [HttpPost("record-updates/{id:int}/validate")]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [RequirePermission(Permissions.CrewRecordsRequestUpdate)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordValidationView>> Validate(int id, CancellationToken cancellationToken)
    {
        var result = await changes.ValidateAsync(id, cancellationToken);
        return await ProblemAsync(result, cancellationToken) ?? Ok(result.Validation);
    }

    /// <summary>
    /// Applies the update (<c>status: applied</c>) or sends it for approval (<c>pending-approval</c>): with
    /// <c>crew-records.apply-update</c> it is applied, unless the fitness outcome, the restrictions or the exam date change.
    /// Needs <c>confirmed: true</c> and the <c>Idempotency-Key</c> header. 409 <c>validation-failed</c> (with the checks),
    /// <c>stale-version</c>, <c>stale-record</c>, <c>update-pending</c>, <c>update-submitted</c>, <c>no-approval-policy</c>,
    /// <c>idempotency-key-reused</c>.
    /// </summary>
    [HttpPost("record-updates/{id:int}/submit")]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [RequirePermission(Permissions.CrewRecordsRequestUpdate)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordChangeSubmittedView>> Submit(
        int id,
        RecordChangeSubmitInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var result = await changes.SubmitAsync(id, input ?? new RecordChangeSubmitInput(null, null), idempotencyKey, cancellationToken);
        return await ProblemAsync(result, cancellationToken) ?? Ok(result.Submitted);
    }

    /// <summary>Takes back the user's own update before it is decided. 409 <c>update-closed</c>, <c>stale-version</c>.</summary>
    [HttpPost("record-updates/{id:int}/withdraw")]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordChangeView>> Withdraw(int id, RecordChangeVersionInput? input, CancellationToken cancellationToken) =>
        await ChangedAsync(await changes.WithdrawAsync(id, input ?? new RecordChangeVersionInput(null), cancellationToken), cancellationToken);

    /// <summary>
    /// Approves the update, which is checked again and applied. Needs the <c>Idempotency-Key</c> header. 403
    /// <c>not-approver</c>, <c>own-request</c>. 409 <c>update-closed</c>, <c>stale-version</c>, <c>validation-failed</c>, and
    /// <c>stale-record</c> when the record changed meanwhile: then it can only be rejected.
    /// </summary>
    [HttpPost("record-updates/{id:int}/approve")]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordChangeView>> Approve(
        int id,
        RecordChangeDecisionInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await ChangedAsync(await changes.ApproveAsync(id, input ?? new RecordChangeDecisionInput(null, null, null), idempotencyKey, cancellationToken), cancellationToken);

    /// <summary>
    /// Rejects the update with one of the rejection reasons; <c>other</c> needs a note. The record stays as it is. Needs the
    /// <c>Idempotency-Key</c> header. 403 and 409 as when approving.
    /// </summary>
    [HttpPost("record-updates/{id:int}/reject")]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordChangeView>> Reject(
        int id,
        RecordChangeDecisionInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await ChangedAsync(await changes.RejectAsync(id, input ?? new RecordChangeDecisionInput(null, null, null), idempotencyKey, cancellationToken), cancellationToken);

    // ---- The next review ----

    /// <summary>
    /// Sets when the crew member's record is next reviewed: today or later, or <c>date: null</c> to clear it.
    /// <c>version</c> is the review's, null when there was none. 409 <c>stale-version</c>.
    /// </summary>
    [HttpPut("{crewId:int}/next-review")]
    [RequirePermission(Permissions.CrewRecordsEdit)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<NextReviewView>> SetNextReview(int crewId, NextReviewInput? input, CancellationToken cancellationToken)
    {
        var result = await changes.SetNextReviewAsync(crewId, input ?? new NextReviewInput(null, null), cancellationToken);
        return await ProblemAsync(result, cancellationToken) ?? Ok(result.Review);
    }

    // ---- Answers ----

    private static readonly Dictionary<string, (string Title, string Detail)> Conflicts = new(StringComparer.Ordinal)
    {
        [RecordChangeCodes.StaleVersion] = ("Changed meanwhile", "This was changed in another window. Reload it and try again."),
        [RecordChangeCodes.StaleRecord] = ("Record updated meanwhile", "The record changed since this update was started, so it can't be applied any more."),
        [RecordChangeCodes.UpdatePending] = ("Update pending", "Another update of this record is waiting for approval."),
        [RecordChangeCodes.Submitted] = ("Already submitted", "This update was submitted already and can't be changed."),
        [RecordChangeCodes.Closed] = ("Already decided", "This update isn't waiting for a decision any more."),
        [RecordChangeCodes.ValidationFailed] = ("Validation failed", "The update can't be applied until every failed check is resolved."),
        [ApprovalEngine.NoPolicy] = ("No approval policy", "No approval is set up for record updates. Ask your administrator."),
        [RecordChangeCodes.KeyReused] = ("Key already used", "This Idempotency-Key was used for a different command. Send a new one."),
    };

    private static readonly Dictionary<string, string> Refusals = new(StringComparer.Ordinal)
    {
        [RecordChangeCodes.NotApprover] = "You are not an approver of this update.",
        [RecordChangeCodes.OwnRequest] = "You can't decide your own update.",
    };

    private async Task<ActionResult<RecordChangeView>> ChangedAsync(RecordChangeResult result, CancellationToken cancellationToken) =>
        await ProblemAsync(result, cancellationToken) ?? Ok(result.View);

    /// <summary>The same for an update that is opened: logged first, as it shows the record's values.</summary>
    private async Task<ActionResult<RecordChangeView>> OpenedAsync(RecordChangeResult result, CancellationToken cancellationToken)
    {
        if (await ProblemAsync(result, cancellationToken) is { } problem)
        {
            return problem;
        }

        await LogAsync(
            AccessEvents.RecordUpdateViewed, result.CrewMemberId!.Value, string.Create(CultureInfo.InvariantCulture, $"record update {result.View!.Id}"), cancellationToken);
        return Ok(result.View);
    }

    /// <summary>Null when the command did what was asked, or had done it before with the same key.</summary>
    private async Task<ObjectResult?> ProblemAsync(RecordChangeResult result, CancellationToken cancellationToken)
    {
        switch (result.Outcome)
        {
            case RecordDraftOutcome.Done:
                return null;
            case RecordDraftOutcome.Replayed:
                Response.Headers[SubmissionController.ReplayedHeader] = "true";
                return null;
            case RecordDraftOutcome.Invalid:
                return Validation(result.Errors!, result.Code);
            case RecordDraftOutcome.NotFound:
                return NotAvailable();
            case RecordDraftOutcome.NotAuthor:
                await LogRefusalAsync("may not read this update", result.CrewMemberId, cancellationToken);
                return NotAvailable();
            case RecordDraftOutcome.Refused when result.Code is { } code:
                await LogRefusalAsync(code, result.CrewMemberId, cancellationToken);
                return Coded(StatusCodes.Status403Forbidden, "Forbidden", Refusals[code], code);
            case RecordDraftOutcome.Refused:
                await LogRefusalAsync($"needs {result.MissingPermission}", result.CrewMemberId, cancellationToken);
                return Problem(title: "Forbidden", detail: "You don't have permission to do this.", statusCode: StatusCodes.Status403Forbidden);
            case RecordDraftOutcome.Conflict when Conflicts.TryGetValue(result.Code ?? "", out var text):
                return Coded(StatusCodes.Status409Conflict, text.Title, text.Detail, result.Code!, result.Validation);
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

    private ObjectResult Coded(int status, string title, string detail, string code, RecordValidationView? validation = null)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, status, title, detail: detail);
        problem.Extensions["code"] = code;
        if (validation is not null)
        {
            problem.Extensions["validation"] = validation;
        }

        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }

    private Task LogAsync(string accessEvent, int crewId, string detail, CancellationToken cancellationToken) => accessLog.RecordAsync(
        new AccessEntry(accessEvent, SubjectType: SubjectTypes.CrewMember, SubjectIds: [crewId], Detail: detail), cancellationToken);

    /// <summary>The refusal is already decided: failing to log it must not turn it into a 500.</summary>
    private async Task LogRefusalAsync(string reason, int? crewId, CancellationToken cancellationToken)
    {
        var route = (HttpContext.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? string.Empty;
        try
        {
            await accessLog.RecordAsync(
                new AccessEntry(
                    AccessEvents.CrewRecordRefused,
                    SubjectType: crewId is null ? null : SubjectTypes.CrewMember,
                    SubjectIds: crewId is { } id ? [id] : null,
                    Detail: $"{HttpContext.Request.Method} {route}: {reason}"),
                cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Could not record a refused record update command in the access log.");
        }
    }

    /// <param name="code">For a refused file (<see cref="AttachmentErrorCodes"/>).</param>
    private ObjectResult Validation(IReadOnlyDictionary<string, string[]> errors, string? code = null, int status = StatusCodes.Status400BadRequest)
    {
        var modelState = new ModelStateDictionary();
        foreach (var (field, messages) in errors)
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

    private ObjectResult NotAvailable() =>
        Problem(title: "Not found", detail: "This record update is not available.", statusCode: StatusCodes.Status404NotFound);
}
