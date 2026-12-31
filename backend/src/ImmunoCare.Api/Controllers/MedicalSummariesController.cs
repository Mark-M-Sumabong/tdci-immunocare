using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Api.Hosting;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Net.Http.Headers;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// Medical summaries (docs/architecture/crew-medical-records.md, sections 10 and 12, E4, E5 and E8): preview, generate,
/// read, save as PDF and share, and the user's templates. Everything needs <c>crew-records.view</c>. What a summary shows
/// follows the reader's own access, never that of who generated or shared it. The service decides every rule; this
/// controller answers and logs: a summary is written to the access log before it is sent.
/// </summary>
[ApiController]
[Route("api/crew-medical-records")]
[RequirePermission(Permissions.CrewRecordsView)]
public sealed class MedicalSummariesController(IMedicalSummaries summaries, IAccessLog accessLog, ILogger<MedicalSummariesController> logger) : ControllerBase
{
    /// <summary>
    /// The live preview: the summary as it would be now, the key details, and what the form can offer. Saves nothing. Every
    /// field may be left out: then it is a full summary of the last 12 months.
    /// </summary>
    [HttpPost("{crewId:int}/summaries/preview")]
    [RequirePermission(Permissions.CrewRecordsGenerateSummary)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SummaryPreviewView>> Preview(int crewId, SummaryInput? input, CancellationToken cancellationToken)
    {
        var result = await summaries.PreviewAsync(crewId, input ?? new SummaryInput(null, null, null, null), cancellationToken);
        if (await ProblemAsync(result, cancellationToken) is { } problem)
        {
            return problem;
        }

        await LogAsync(AccessEvents.MedicalSummaryPreviewed, result, "preview", cancellationToken);
        return Ok(result.Preview);
    }

    /// <summary>
    /// Generates the summary: a snapshot of the record as it is now, with its number, verification code and PDF. It never
    /// changes afterwards. Needs the <c>Idempotency-Key</c> header. 409 <c>idempotency-key-reused</c>.
    /// </summary>
    [HttpPost("{crewId:int}/summaries")]
    [RequirePermission(Permissions.CrewRecordsGenerateSummary)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<SummaryGeneratedView>> Generate(
        int crewId,
        SummaryInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var result = await summaries.GenerateAsync(crewId, input ?? new SummaryInput(null, null, null, null), idempotencyKey, cancellationToken);
        if (await ProblemAsync(result, cancellationToken) is { } problem)
        {
            return problem;
        }

        if (result.Outcome == RecordDraftOutcome.Done)
        {
            await LogAsync(AccessEvents.MedicalSummaryGenerated, result, Named(result.Generated!.Id), cancellationToken);
        }

        return Ok(result.Generated);
    }

    /// <summary>
    /// A generated summary. A reader without clinical access gets its status-level content, also when it was generated or
    /// shared by somebody who has it.
    /// </summary>
    [HttpGet("summaries/{id:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MedicalSummaryView>> Summary(int id, CancellationToken cancellationToken)
    {
        var result = await summaries.GetAsync(id, cancellationToken);
        if (await ProblemAsync(result, cancellationToken) is { } problem)
        {
            return problem;
        }

        await LogAsync(AccessEvents.MedicalSummaryViewed, result, Named(id), cancellationToken);
        return Ok(result.View);
    }

    /// <summary>
    /// Its PDF, at the reader's access level, as it was made with the summary. Needs <c>crew-records.generate-summary</c>,
    /// or that the summary was shared with the user. 409 <c>file-unavailable</c> when the stored file is gone or was changed.
    /// </summary>
    [HttpGet("summaries/{id:int}.pdf")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Pdf(int id, CancellationToken cancellationToken)
    {
        var result = await summaries.FileAsync(id, cancellationToken);
        if (await ProblemAsync(result, cancellationToken) is { } problem)
        {
            if (result.Code == SummaryConflicts.FileUnavailable)
            {
                logger.LogError("The stored file of medical summary {SummaryId} is missing or was changed.", id);
            }

            return problem;
        }

        // Fail closed: nothing is sent without a record of who saved it.
        await LogAsync(AccessEvents.MedicalSummaryDownloaded, result, Named(id), cancellationToken);
        var headers = Response.Headers;
        headers[HeaderNames.ContentDisposition] = ReviewAttachController.ContentDisposition(ReviewAttachController.Attachment, result.File!.FileName);
        headers[HeaderNames.XContentTypeOptions] = "nosniff";
        headers[HeaderNames.CacheControl] = "no-store";
        headers[HeaderNames.ContentSecurityPolicy] = SecurityHeaders.AttachmentContentSecurityPolicy;
        return File(result.File.Content, "application/pdf");
    }

    /// <summary>Who it can be shared with: active users who can view crew records, and whether each will see the clinical content.</summary>
    [HttpGet("summaries/{id:int}/share-options")]
    [RequirePermission(Permissions.CrewRecordsShareSummary)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SummaryShareOptionsView>> ShareOptions(int id, CancellationToken cancellationToken)
    {
        var result = await summaries.ShareOptionsAsync(id, cancellationToken);
        return await ProblemAsync(result, cancellationToken) ?? Ok(result.ShareOptions);
    }

    /// <summary>
    /// Shares it with 1 to 20 users, who get a notice in the app. It gives them no access they don't have. Sharing again with
    /// the same user changes nothing, so no <c>Idempotency-Key</c> is needed.
    /// </summary>
    [HttpPost("summaries/{id:int}/share")]
    [RequirePermission(Permissions.CrewRecordsShareSummary)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SummarySharedView>> Share(int id, SummaryShareInput? input, CancellationToken cancellationToken)
    {
        var result = await summaries.ShareAsync(id, input ?? new SummaryShareInput(null), cancellationToken);
        if (await ProblemAsync(result, cancellationToken) is { } problem)
        {
            return problem;
        }

        await accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.MedicalSummaryShared,
                SubjectType: SubjectTypes.CrewMember,
                SubjectIds: [result.CrewMemberId!.Value],
                Detail: string.Create(
                    CultureInfo.InvariantCulture, $"{Named(id)}, users {string.Join(", ", input!.UserIds!.Distinct().Order())}: {result.Shared!.Shared} new")),
            cancellationToken);
        return Ok(result.Shared);
    }

    // ---- Templates ----

    /// <summary>The user's own templates, without the sections they may no longer read.</summary>
    [HttpGet("me/summary-templates")]
    [RequirePermission(Permissions.CrewRecordsGenerateSummary)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<SummaryTemplatesView>> Templates(CancellationToken cancellationToken)
    {
        var result = await summaries.TemplatesAsync(cancellationToken);
        return await ProblemAsync(result, cancellationToken) ?? Ok(result.Templates);
    }

    /// <summary>
    /// Saves a template and answers the whole list. A name can be used once, so a repeat is refused and no
    /// <c>Idempotency-Key</c> is needed. 409 <c>template-limit</c> after 20.
    /// </summary>
    [HttpPost("me/summary-templates")]
    [RequirePermission(Permissions.CrewRecordsGenerateSummary)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<SummaryTemplatesView>> SaveTemplate(SummaryTemplateInput? input, CancellationToken cancellationToken)
    {
        var result = await summaries.SaveTemplateAsync(input ?? new SummaryTemplateInput(null, null, null, null), cancellationToken);
        return await ProblemAsync(result, cancellationToken) ?? Ok(result.Templates);
    }

    [HttpDelete("me/summary-templates/{templateId:int}")]
    [RequirePermission(Permissions.CrewRecordsGenerateSummary)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteTemplate(int templateId, CancellationToken cancellationToken) =>
        await ProblemAsync(await summaries.DeleteTemplateAsync(templateId, cancellationToken), cancellationToken) is { } problem ? problem : NoContent();

    // ---- Answers ----

    private static readonly Dictionary<string, (string Title, string Detail)> Conflicts = new(StringComparer.Ordinal)
    {
        [SummaryConflicts.KeyReused] = ("Key already used", "This Idempotency-Key was used for a different command. Send a new one."),
        [SummaryConflicts.TooManyTemplates] = ("Too many templates", "You already have 20 templates. Delete one first."),
        [SummaryConflicts.FileUnavailable] = ("File unavailable", "This summary's file can't be opened. Generate a new summary."),
    };

    private static string Named(int id) => string.Create(CultureInfo.InvariantCulture, $"medical summary {id}");

    private Task LogAsync(string accessEvent, MedicalSummaryResult result, string what, CancellationToken cancellationToken) => accessLog.RecordAsync(
        new AccessEntry(
            accessEvent, SubjectType: SubjectTypes.CrewMember, SubjectIds: [result.CrewMemberId!.Value], Detail: $"{what}, {(result.Clinical ? "clinical" : "status level")}"),
        cancellationToken);

    /// <summary>Null when the command did what was asked, or had done it before with the same key.</summary>
    private async Task<ObjectResult?> ProblemAsync(MedicalSummaryResult result, CancellationToken cancellationToken)
    {
        switch (result.Outcome)
        {
            case RecordDraftOutcome.Done:
                return null;
            case RecordDraftOutcome.Replayed:
                Response.Headers[SubmissionController.ReplayedHeader] = "true";
                return null;
            case RecordDraftOutcome.Invalid:
                return Validation(result.Errors!);
            case RecordDraftOutcome.NotFound:
                return Problem(title: "Not found", detail: "This medical summary is not available.", statusCode: StatusCodes.Status404NotFound);
            case RecordDraftOutcome.Refused:
                await LogRefusalAsync($"needs {result.MissingPermission}", result.CrewMemberId, cancellationToken);
                return Problem(title: "Forbidden", detail: "You don't have permission to do this.", statusCode: StatusCodes.Status403Forbidden);
            case RecordDraftOutcome.Conflict when Conflicts.TryGetValue(result.Code ?? "", out var text):
                var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, StatusCodes.Status409Conflict, text.Title, detail: text.Detail);
                problem.Extensions["code"] = result.Code;
                return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict, ContentTypes = { "application/problem+json" } };
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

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
            logger.LogError(e, "Could not record a refused medical summary command in the access log.");
        }
    }

    private ObjectResult Validation(IReadOnlyDictionary<string, string[]> errors)
    {
        var modelState = new ModelStateDictionary();
        foreach (var (field, message) in errors.SelectMany(e => e.Value.Select(m => (e.Key, m))))
        {
            modelState.AddModelError(field, message);
        }

        var problem = ProblemDetailsFactory.CreateValidationProblemDetails(HttpContext, modelState, StatusCodes.Status400BadRequest);
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest, ContentTypes = { "application/problem+json" } };
    }
}
