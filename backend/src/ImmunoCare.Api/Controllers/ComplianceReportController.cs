using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Api.Hosting;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.Tracking;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// The Compliance Report, its scheduled reviews and its shares (docs/architecture/crew-medical-records.md, section 19, part
/// A). Status level only. Figures name no crew member and aren't logged; every answer or file that does is, before it is sent.
/// </summary>
[ApiController]
[Route("api/crew-medical-records")]
[RequirePermission(Permissions.CrewRecordsView)]
[RequirePermission(Permissions.CrewRecordsViewCompliance)]
public sealed class ComplianceReportController(
    IComplianceReports reports, IReviewTasks reviews, IAccessLog accessLog, ILogger<ComplianceReportController> logger) : ControllerBase
{
    /// <summary>
    /// Tiles, categories, certificates, vessels and insights for active crew. Every filter is optional: <c>vessel</c> is an id
    /// or <c>none</c>; <c>category=compliant|expiring-soon|action-required|non-compliant</c>. Kept for a minute.
    /// </summary>
    [HttpGet("compliance")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ComplianceReportView>> Report([FromQuery] ComplianceScope scope, CancellationToken cancellationToken)
    {
        var answer = await reports.ReportAsync(scope, cancellationToken);
        return answer.Value is { } view ? Ok(view) : Validation(answer.Errors!);
    }

    /// <summary>The filters' choices.</summary>
    [HttpGet("compliance/filters")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ComplianceFilterOptionsView>> Filters(CancellationToken cancellationToken) => Ok(await reports.FilterOptionsAsync(cancellationToken));

    /// <summary>Required certificates that have expired or expire within 30 days, expired ones first. 10 a page, at most 50.</summary>
    [HttpGet("compliance/at-risk")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<AtRiskListView>> AtRisk(
        [FromQuery] ComplianceScope scope, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken cancellationToken)
    {
        var answer = await reports.AtRiskAsync(scope, page, pageSize, cancellationToken);
        if (answer.Value is not { } view)
        {
            return Validation(answer.Errors!);
        }

        var shown = view.Items.Select(i => i.CrewId).Distinct().Order().ToList();
        await LogAsync(
            AccessEvents.CrewRecordsListed, shown,
            string.Create(CultureInfo.InvariantCulture, $"compliance report, at risk, page {view.Page}: {shown.Count} crew"), cancellationToken);
        return Ok(view);
    }

    /// <summary>One crew member's compliance.</summary>
    [HttpGet("compliance/crew/{crewId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CrewComplianceView>> Crew(int crewId, CancellationToken cancellationToken)
    {
        if (await reports.CrewAsync(crewId, cancellationToken) is not { } view)
        {
            return Missing("This crew member is not available.");
        }

        await LogAsync(AccessEvents.CrewRecordViewed, [crewId], "compliance report", cancellationToken);
        return Ok(view);
    }

    /// <summary>One row per crew member. Needs <c>crew-records.export-compliance</c>. 400 <c>export-too-large</c> above 5,000.</summary>
    [HttpGet("compliance/export.csv")]
    [RequirePermission(Permissions.CrewRecordsExportCompliance)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Csv([FromQuery] ComplianceScope scope, CancellationToken cancellationToken) =>
        await SendAsync(await reports.CsvAsync(scope, cancellationToken), "text/csv; charset=utf-8", cancellationToken);

    /// <summary>The report as a PDF, with the first 200 at-risk rows. Needs <c>crew-records.export-compliance</c>.</summary>
    [HttpGet("compliance/export.pdf")]
    [RequirePermission(Permissions.CrewRecordsExportCompliance)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Pdf([FromQuery] ComplianceScope scope, CancellationToken cancellationToken) =>
        await SendAsync(await reports.PdfAsync(scope, cancellationToken), "application/pdf", cancellationToken);

    // ---- Share Internally ----

    /// <summary>Who it can be shared with: the other active users who can open the report.</summary>
    [HttpGet("compliance/share-options")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ReviewPeopleView>> ShareOptions(CancellationToken cancellationToken) => Ok(await reviews.RecipientsAsync(cancellationToken));

    /// <summary>Sends 1 to 20 users a notice that opens the report with these filters. It gives them no access.</summary>
    [HttpPost("compliance/share")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<RecordUpdateChange>> Share(ComplianceShareInput? input, CancellationToken cancellationToken)
    {
        var result = await reviews.ShareAsync(input ?? new ComplianceShareInput(null, null), cancellationToken);
        if (result.Outcome == RecordUpdateOutcome.Done)
        {
            await accessLog.RecordAsync(
                new AccessEntry(
                    AccessEvents.ComplianceReportShared,
                    Detail: string.Create(CultureInfo.InvariantCulture, $"compliance report {result.Id}, users {string.Join(", ", input!.UserIds!.Distinct().Order())}")),
                cancellationToken);
        }

        return await AnswerAsync(result, cancellationToken);
    }

    /// <summary>A shared report's filters, for the users it was shared with and the one who shared it.</summary>
    [HttpGet("compliance/shares/{id:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ComplianceShareView>> Shared(int id, CancellationToken cancellationToken) =>
        await reviews.SharedAsync(id, cancellationToken) is { } share ? Ok(share) : Missing("This shared report is not available.");

    // ---- Scheduled reviews ----

    /// <summary>The open reviews by date, then the last 20 closed. <c>type=compliance</c>.</summary>
    [HttpGet("review-tasks")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ReviewTaskListView>> Reviews([FromQuery] string? type, CancellationToken cancellationToken) =>
        await reviews.ListAsync(type, cancellationToken) is { } list
            ? Ok(list)
            : Validation(new Dictionary<string, string[]> { [ReviewTaskFields.Type] = [ReviewTaskService.ChooseType] });

    /// <summary>Who can be a reviewer: every active user who can open the report.</summary>
    [HttpGet("review-tasks/options")]
    [RequirePermission(Permissions.CrewRecordsScheduleReview)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ReviewPeopleView>> ReviewOptions(CancellationToken cancellationToken) => Ok(await reviews.ReviewersAsync(cancellationToken));

    /// <summary>
    /// Plans a review and tells its reviewers in the app. Nothing runs on that day. Needs <c>crew-records.schedule-review</c>
    /// and the <c>Idempotency-Key</c> header. 409 <c>idempotency-key-reused</c>.
    /// </summary>
    [HttpPost("review-tasks")]
    [RequirePermission(Permissions.CrewRecordsScheduleReview)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordUpdateChange>> Schedule(
        ReviewTaskInput? input, [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey, CancellationToken cancellationToken) =>
        await AnswerAsync(await reviews.ScheduleAsync(input ?? new ReviewTaskInput(null, null, null, null, null), idempotencyKey, cancellationToken), cancellationToken);

    /// <summary>By a reviewer, or whoever scheduled it. 409 <c>update-request-closed</c>, <c>stale-version</c>.</summary>
    [HttpPost("review-tasks/{id:int}/complete")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordUpdateChange>> Complete(int id, RecordUpdateCloseInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(await reviews.CloseAsync(id, input?.Version, done: true, cancellationToken), cancellationToken);

    /// <summary>The same rules as completing it.</summary>
    [HttpPost("review-tasks/{id:int}/cancel")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordUpdateChange>> Cancel(int id, RecordUpdateCloseInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(await reviews.CloseAsync(id, input?.Version, done: false, cancellationToken), cancellationToken);

    // ---- Answers ----

    private static readonly Dictionary<string, (string Title, string Detail)> Conflicts = new(StringComparer.Ordinal)
    {
        [RecordUpdateCodes.Closed] = ("Already closed", "This review is already done or cancelled."),
        [RecordUpdateCodes.StaleVersion] = ("Changed meanwhile", "Someone else changed this review. Reload and try again."),
        [RecordUpdateCodes.KeyReused] = ("Key already used", "This Idempotency-Key was used for a different review. Send a new one."),
    };

    private async Task<ActionResult<RecordUpdateChange>> AnswerAsync(RecordUpdateResult result, CancellationToken cancellationToken)
    {
        switch (result.Outcome)
        {
            case RecordUpdateOutcome.Replayed:
                Response.Headers[SubmissionController.ReplayedHeader] = "true";
                goto case RecordUpdateOutcome.Done;
            case RecordUpdateOutcome.Done:
                return Ok(new RecordUpdateChange(result.Id!.Value));
            case RecordUpdateOutcome.Invalid:
                return Validation(result.Errors!);
            case RecordUpdateOutcome.NotFound:
                return Missing("This review is not available.");
            case RecordUpdateOutcome.Refused:
                return await RefusedAsync(result.Id!.Value, cancellationToken);
            case RecordUpdateOutcome.Conflict when Conflicts.TryGetValue(result.Code ?? "", out var text):
                var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, StatusCodes.Status409Conflict, text.Title, detail: text.Detail);
                problem.Extensions["code"] = result.Code;
                return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict, ContentTypes = { "application/problem+json" } };
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

    /// <summary>The refusal is already decided: failing to log it must not turn it into a 500.</summary>
    private async Task<ObjectResult> RefusedAsync(int id, CancellationToken cancellationToken)
    {
        try
        {
            await accessLog.RecordAsync(
                new AccessEntry(AccessEvents.CrewRecordRefused, Detail: string.Create(CultureInfo.InvariantCulture, $"review {id}: not a reviewer, nor scheduled by the user")),
                cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "A refused review command could not be written to the access log.");
        }

        return Problem(title: "Not allowed", detail: "Only a reviewer or the person who scheduled it can close this review.", statusCode: StatusCodes.Status403Forbidden);
    }

    private async Task<IActionResult> SendAsync(CrewRecordFileAnswer answer, string contentType, CancellationToken cancellationToken)
    {
        if (answer.TooLarge is { } count)
        {
            var problem = ProblemDetailsFactory.CreateProblemDetails(
                HttpContext, StatusCodes.Status400BadRequest, "Too many crew members to export",
                detail: string.Create(CultureInfo.InvariantCulture, $"This report has {count} crew members. A file can hold {TrackingExport.MaxRows}. Narrow the filters and try again."));
            problem.Extensions["code"] = TrackingExport.TooLargeCode;
            problem.Extensions["count"] = count;
            return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest, ContentTypes = { "application/problem+json" } };
        }

        if (answer.File is not { } file)
        {
            return Validation(answer.Errors!);
        }

        // Fail closed: no file leaves without a record of who is in it.
        await LogAsync(AccessEvents.ComplianceReportExported, file.CrewIds, file.Detail, cancellationToken);
        var headers = Response.Headers;
        headers[HeaderNames.XContentTypeOptions] = "nosniff";
        headers[HeaderNames.CacheControl] = "no-store";
        headers[HeaderNames.ContentSecurityPolicy] = SecurityHeaders.AttachmentContentSecurityPolicy;
        return File(file.Content, contentType, file.FileName);
    }

    private Task LogAsync(string accessEvent, IReadOnlyList<int> crewIds, string detail, CancellationToken cancellationToken) => accessLog.RecordAsync(
        new AccessEntry(accessEvent, SubjectType: crewIds.Count > 0 ? SubjectTypes.CrewMember : null, SubjectIds: crewIds.Count > 0 ? crewIds : null, Detail: detail),
        cancellationToken);

    private ObjectResult Missing(string detail) => Problem(title: "Not found", detail: detail, statusCode: StatusCodes.Status404NotFound);

    private ActionResult Validation(IReadOnlyDictionary<string, string[]> errors)
    {
        foreach (var (field, messages) in errors)
        {
            foreach (var message in messages)
            {
                ModelState.AddModelError(field, message);
            }
        }

        return ValidationProblem(ModelState);
    }
}
