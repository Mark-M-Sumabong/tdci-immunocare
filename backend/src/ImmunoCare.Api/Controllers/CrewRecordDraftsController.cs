using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Api.Hosting;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// The Create Medical Record wizard (docs/architecture/crew-medical-records.md, section 4): its choices, drafts,
/// validation and create. Everything here needs <c>crew-records.view</c>, <c>view-clinical</c> and <c>edit</c>. Upload
/// Certificate (<c>mode=certificates</c>, section 10, E1) accepts <c>upload-certificate</c> instead of <c>edit</c>. The
/// service decides every rule; this controller answers and logs:
/// <list type="bullet">
/// <item>Changes are in the change history, in their own transaction. Opening a draft and the lookups that name a crew
/// member are written to the access log before they are sent.</item>
/// <item>Someone else's draft answers 404 like one that doesn't exist, and is logged as a refusal.</item>
/// </list>
/// </summary>
[ApiController]
[Route("api/crew-medical-records")]
[RequirePermission(Permissions.CrewRecordsView)]
[RequirePermission(Permissions.CrewRecordsViewClinical)]
[RequireAnyPermission(Permissions.CrewRecordsEdit, Permissions.CrewRecordsUploadCertificate)]
public sealed class CrewRecordDraftsController(
    IRecordDrafts drafts,
    IMedicalRequestLookups lookups,
    IAccessLog accessLog,
    ILogger<CrewRecordDraftsController> logger) : ControllerBase
{
    /// <summary>
    /// The wizard's choices: purposes, coverage, outcomes, certificate types with their validity, accredited clinics,
    /// document types, withdrawal reasons and the upload limits.
    /// </summary>
    [HttpGet("wizard-options")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<RecordWizardOptionsView>> Options(CancellationToken cancellationToken) => Ok(await drafts.OptionsAsync(cancellationToken));

    /// <summary>Active crew by name or crew ID, a page at a time.</summary>
    [HttpGet("crew-search")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<CrewPage>> SearchCrew([FromQuery] string? q, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (CrewSearch.Create(q, page, pageSize, errors) is not { } search)
        {
            return Validation(errors.ToDictionary().ToDictionary(e => e.Key == MedicalRequestFields.Search ? "q" : e.Key, e => e.Value));
        }

        var result = await lookups.SearchCrewAsync(search, cancellationToken);
        var shown = result.Items.Select(c => c.Id).Order().ToList();
        await accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.CrewSearched,
                SubjectType: shown.Count > 0 ? SubjectTypes.CrewMember : null,
                SubjectIds: shown.Count > 0 ? shown : null,
                Detail: string.Create(CultureInfo.InvariantCulture, $"medical record wizard, page {result.Page}: {shown.Count} crew")),
            cancellationToken);
        return Ok(result);
    }

    /// <summary>
    /// The newest 20 finalized medical requests of the crew member that the user may open, by request number with <c>q</c>.
    /// One that has a record already names it: it can be updated, not linked again.
    /// </summary>
    [HttpGet("linkable-requests")]
    [RequirePermission(Permissions.CrewRecordsEdit)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<IReadOnlyList<LinkableRequestView>>> LinkableRequests([FromQuery] int? crewId, [FromQuery] string? q, CancellationToken cancellationToken)
    {
        if (crewId is not { } crew)
        {
            return Validation(new Dictionary<string, string[]> { [RecordDraftFields.CrewId] = [RecordDraftService.ChooseCrew] });
        }

        if (q?.Trim().Length > CrewSearch.MaxTextLength)
        {
            return Validation(new Dictionary<string, string[]> { ["q"] = [RecordDraftRules.TooLong(CrewSearch.MaxTextLength)] });
        }

        var requests = await drafts.LinkableRequestsAsync(crew, q, cancellationToken);
        if (requests.Count > 0)
        {
            // They show the outcome of each.
            await LogClinicalAsync(crew, string.Create(CultureInfo.InvariantCulture, $"finalized requests: {requests.Count}"), cancellationToken);
        }

        return Ok(requests);
    }

    // ---- The draft ----

    /// <summary>
    /// Starts a draft: <c>mode=create</c>, <c>update</c> (from the crew member's current record, or <c>entryId</c>) or
    /// <c>certificates</c>. A user has one draft per crew member and mode: starting again answers the one there is, so no
    /// <c>Idempotency-Key</c> is needed.
    /// </summary>
    [HttpPost("drafts")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordDraftView>> Start(RecordDraftStartInput? input, CancellationToken cancellationToken) =>
        await OpenedAsync(await drafts.StartAsync(input ?? new RecordDraftStartInput(null, null, null), cancellationToken), cancellationToken);

    /// <summary>The user's own draft. 409 <c>record-exists</c> when it was created already.</summary>
    [HttpGet("drafts/{draftId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordDraftView>> Draft(int draftId, CancellationToken cancellationToken) =>
        await OpenedAsync(await drafts.GetAsync(draftId, cancellationToken), cancellationToken);

    /// <summary>
    /// Saves one step: <c>crew</c>, <c>details</c>, <c>certificates</c> or <c>attachments</c>. <c>values</c> has all of the
    /// step's fields; one that is left out is cleared. <c>complete: false</c> saves a draft with required fields still
    /// empty. 409 <c>stale-version</c>, or <c>record-exists</c> when the medical request has a record already.
    /// </summary>
    [HttpPatch("drafts/{draftId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordDraftView>> SaveStep(int draftId, RecordDraftStepInput? input, CancellationToken cancellationToken) =>
        await DraftAsync(await drafts.SaveStepAsync(draftId, input ?? new RecordDraftStepInput(null, null, null), cancellationToken), cancellationToken);

    /// <summary>Deletes the draft with its certificates and files.</summary>
    [HttpDelete("drafts/{draftId:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Discard(int draftId, CancellationToken cancellationToken) =>
        await ProblemAsync(await drafts.DiscardAsync(draftId, cancellationToken), cancellationToken) is { } problem ? problem : NoContent();

    // ---- Certificates ----

    /// <summary>
    /// Adds a certificate (<c>multipart/form-data</c>: <c>typeCode</c>, <c>issuer</c>, <c>number</c>, <c>issuedOn</c>,
    /// <c>expiresOn</c>, <c>outcome</c>, <c>replacesCertificateId</c> and an optional <c>file</c>). Dates are
    /// <c>yyyy-MM-dd</c>. Without an expiry date, a type that needs one gets it from the validity rules. A body over the
    /// limit answers 413 <c>file-too-large</c>.
    /// </summary>
    [HttpPost("drafts/{draftId:int}/certificates")]
    [RequestSizeLimit(AttachmentRules.UploadRequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentRules.UploadRequestLimitBytes)]
    [ReadsFormItself]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    public Task<ActionResult<RecordDraftView>> AddCertificate(int draftId, CancellationToken cancellationToken) =>
        WithFormAsync((form, file, content) => drafts.AddCertificateAsync(draftId, Certificate(form, file, content), cancellationToken), cancellationToken);

    /// <summary>
    /// Changes a certificate of the draft: the same form, whole, with the certificate's <c>version</c>. Its file stays
    /// unless another is sent or <c>removeFile</c> is <c>true</c>.
    /// </summary>
    [HttpPatch("drafts/{draftId:int}/certificates/{certificateId:int}")]
    [RequestSizeLimit(AttachmentRules.UploadRequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentRules.UploadRequestLimitBytes)]
    [ReadsFormItself]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    public Task<ActionResult<RecordDraftView>> ChangeCertificate(int draftId, int certificateId, CancellationToken cancellationToken) =>
        WithFormAsync(
            (form, file, content) => drafts.ChangeCertificateAsync(draftId, certificateId, Certificate(form, file, content), cancellationToken), cancellationToken);

    /// <summary>Removes a certificate of the draft, with its file.</summary>
    [HttpDelete("drafts/{draftId:int}/certificates/{certificateId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordDraftView>> RemoveCertificate(int draftId, int certificateId, CancellationToken cancellationToken) =>
        await DraftAsync(await drafts.RemoveCertificateAsync(draftId, certificateId, cancellationToken), cancellationToken);

    // ---- Supporting files ----

    /// <summary>
    /// Adds a supporting file (<c>multipart/form-data</c>: <c>file</c>, <c>documentTypeId</c>, optional <c>coverage</c>):
    /// PDF, JPEG or PNG, 10 MB, at most 20 files a record. A body over the limit answers 413 <c>file-too-large</c>.
    /// </summary>
    [HttpPost("drafts/{draftId:int}/attachments")]
    [RequestSizeLimit(AttachmentRules.UploadRequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentRules.UploadRequestLimitBytes)]
    [ReadsFormItself]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    public Task<ActionResult<RecordDraftView>> AddAttachment(int draftId, CancellationToken cancellationToken) =>
        WithFormAsync(
            (form, file, content) => drafts.AddAttachmentAsync(
                draftId,
                new RecordAttachmentInput(content, file?.FileName, Field(form, AttachmentFields.DocumentTypeId), Field(form, RecordDraftFields.Coverage)),
                cancellationToken),
            cancellationToken);

    /// <summary>Removes a supporting file.</summary>
    [HttpDelete("drafts/{draftId:int}/attachments/{attachmentId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordDraftView>> RemoveAttachment(int draftId, int attachmentId, CancellationToken cancellationToken) =>
        await DraftAsync(await drafts.RemoveAttachmentAsync(draftId, attachmentId, cancellationToken), cancellationToken);

    // ---- Validate and create ----

    /// <summary>
    /// Runs every rule over the draft and changes nothing. <c>compliance</c> and <c>readiness</c> are what the crew member
    /// will have once the record is created; null while a check fails. 409 <c>stale-record</c>, <c>record-exists</c>.
    /// </summary>
    [HttpPost("drafts/{draftId:int}/validate")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordValidationView>> Validate(int draftId, CancellationToken cancellationToken)
    {
        var result = await drafts.ValidateAsync(draftId, cancellationToken);
        return await ProblemAsync(result, cancellationToken) ?? Ok(result.Validation);
    }

    /// <summary>
    /// Creates the medical record from the draft. Needs <c>confirmed: true</c>, no failed check, and the
    /// <c>Idempotency-Key</c> header. 409 <c>validation-failed</c> (with the checks), <c>stale-version</c>,
    /// <c>stale-record</c>, <c>record-exists</c>, <c>update-request-closed</c>, <c>idempotency-key-reused</c>.
    /// </summary>
    [HttpPost("drafts/{draftId:int}/create")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordCreatedView>> Create(
        int draftId,
        RecordCreateInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var result = await drafts.CreateAsync(draftId, input ?? new RecordCreateInput(null, null, null, null), idempotencyKey, cancellationToken);
        if (await ProblemAsync(result, cancellationToken) is { } problem)
        {
            return problem;
        }

        if (result.Outcome == RecordDraftOutcome.Replayed)
        {
            Response.Headers[SubmissionController.ReplayedHeader] = "true";
        }

        return Ok(result.Created);
    }

    // ---- Forms ----

    private async Task<ActionResult<RecordDraftView>> WithFormAsync(
        Func<IFormCollection, IFormFile?, Stream?, Task<RecordDraftResult>> act, CancellationToken cancellationToken)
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
        return await DraftAsync(await act(form, file, content), cancellationToken);
    }

    private static RecordCertificateInput Certificate(IFormCollection form, IFormFile? file, Stream? content) => new(
        content,
        file?.FileName,
        Field(form, RecordDraftFields.TypeCode),
        Field(form, RecordDraftFields.Issuer),
        Field(form, RecordDraftFields.Number),
        Field(form, RecordDraftFields.IssuedOn),
        Field(form, RecordDraftFields.ExpiresOn),
        Field(form, RecordDraftFields.Outcome),
        Field(form, RecordDraftFields.ReplacesCertificateId),
        Field(form, RecordDraftFields.RemoveFile),
        Field(form, RecordDraftFields.Version));

    private static string? Field(IFormCollection form, string name) => form[name].FirstOrDefault();

    // ---- Answers ----

    private static readonly Dictionary<string, (string Title, string Detail)> Conflicts = new(StringComparer.Ordinal)
    {
        [RecordDraftCodes.StaleVersion] = ("Changed meanwhile", "This draft was changed in another window. Reload it and try again."),
        [RecordDraftCodes.StaleRecord] = ("Record updated meanwhile", "Another record took the place of the one you are updating. Discard this draft and start the update again."),
        [RecordDraftCodes.RecordExists] = ("Record exists", "There is a medical record for this already. Update that record instead."),
        [RecordDraftCodes.ValidationFailed] = ("Validation failed", "The record can't be created until every failed check is resolved."),
        [RecordDraftCodes.UpdateRequestClosed] = ("Already closed", "This update request is already closed."),
        [RecordDraftCodes.KeyReused] = ("Key already used", "This Idempotency-Key was used for a different record. Send a new one."),
    };

    private async Task<ActionResult<RecordDraftView>> DraftAsync(RecordDraftResult result, CancellationToken cancellationToken) =>
        await ProblemAsync(result, cancellationToken) ?? Ok(result.Draft);

    /// <summary>The same for a draft that is opened: logged first, as it shows the crew member's certificates.</summary>
    private async Task<ActionResult<RecordDraftView>> OpenedAsync(RecordDraftResult result, CancellationToken cancellationToken)
    {
        if (await ProblemAsync(result, cancellationToken) is { } problem)
        {
            return problem;
        }

        await LogClinicalAsync(
            result.CrewMemberId!.Value, string.Create(CultureInfo.InvariantCulture, $"draft {result.Draft!.Id}: {result.Draft.Mode}"), cancellationToken);
        return Ok(result.Draft);
    }

    /// <summary>Null when the command did what was asked.</summary>
    private async Task<ObjectResult?> ProblemAsync(RecordDraftResult result, CancellationToken cancellationToken)
    {
        switch (result.Outcome)
        {
            case RecordDraftOutcome.Done or RecordDraftOutcome.Replayed:
                return null;
            case RecordDraftOutcome.Invalid:
                return Validation(result.Errors!, result.Code);
            case RecordDraftOutcome.NotFound:
                return NotAvailable();
            case RecordDraftOutcome.NotAuthor:
                await LogRefusalAsync("not the draft's author", result.CrewMemberId, cancellationToken);
                return NotAvailable();
            case RecordDraftOutcome.Refused:
                await LogRefusalAsync($"needs {result.MissingPermission}", result.CrewMemberId, cancellationToken);
                return Problem(title: "Forbidden", detail: "You don't have permission to do this.", statusCode: StatusCodes.Status403Forbidden);
            case RecordDraftOutcome.Conflict when Conflicts.TryGetValue(result.Code ?? "", out var text):
                var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, StatusCodes.Status409Conflict, text.Title, detail: text.Detail);
                problem.Extensions["code"] = result.Code;
                if (result.Existing is { } existing)
                {
                    problem.Extensions["entryId"] = existing.EntryId;
                    problem.Extensions["recordNumber"] = existing.RecordNumber;
                }

                if (result.Validation is { } validation)
                {
                    problem.Extensions["validation"] = validation;
                }

                return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict, ContentTypes = { "application/problem+json" } };
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

    private Task LogClinicalAsync(int crewId, string detail, CancellationToken cancellationToken) => accessLog.RecordAsync(
        new AccessEntry(AccessEvents.CrewRecordClinicalViewed, SubjectType: SubjectTypes.CrewMember, SubjectIds: [crewId], Detail: detail), cancellationToken);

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
            logger.LogError(e, "Could not record a refused medical record draft command in the access log.");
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
        Problem(title: "Not found", detail: "This record is not available.", statusCode: StatusCodes.Status404NotFound);
}
