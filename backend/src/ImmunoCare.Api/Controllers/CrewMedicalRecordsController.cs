using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Api.Hosting;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.Tracking;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Net.Http.Headers;

namespace ImmunoCare.Api.Controllers;

/// <summary>What an update request command answers.</summary>
public sealed record RecordUpdateChange(int Id);

/// <param name="Version">The version of the update request the user is looking at.</param>
public sealed record RecordUpdateCloseInput(uint? Version);

/// <summary>
/// The Crew Medical Records hub (docs/architecture/crew-medical-records.md, section 4): the list, the tiles, the preview
/// and Request Record Update. The services decide every rule and leave clinical fields out for viewers without clinical
/// access; this controller answers and logs:
/// <list type="bullet">
/// <item>A page of the list and a preview are written to the access log before they are sent; if that fails, nothing is
/// sent. The text searched for is never logged. Counts and filter choices name no crew member and aren't logged.</item>
/// <item>A crew member of another company answers 404, like one that doesn't exist.</item>
/// <item>A command's rows are in the change history, in its own transaction.</item>
/// </list>
/// </summary>
[ApiController]
[Route("api/crew-medical-records")]
[RequirePermission(Permissions.CrewRecordsView)]
public sealed class CrewMedicalRecordsController(
    ICrewRecordQueries records,
    IRecordUpdateCommands updates,
    IRecordRenewals renewals,
    IAccessLog accessLog,
    ILogger<CrewMedicalRecordsController> logger) : ControllerBase
{
    private static readonly Dictionary<string, CrewRecordTab> Tabs = new(StringComparer.OrdinalIgnoreCase)
    {
        ["certificates"] = CrewRecordTab.Certificates,
        ["history"] = CrewRecordTab.History,
        ["examinations"] = CrewRecordTab.Examinations,
        ["attachments"] = CrewRecordTab.Attachments,
    };

    /// <summary>
    /// One page of active crew with their medical status. Every parameter is optional. <c>status=fit-to-work|
    /// fit-with-restrictions|unfit|pending-update|no-record</c>; <c>expiryWithin=expired|30|60|90</c>;
    /// <c>compliance=compliant|action-required|non-compliant</c>; <c>preset=valid-clearances|expiring-soon|pending-updates|
    /// fit-to-work</c>; <c>sort=name|crewId|rank|vessel|status|nextExpiry|compliance</c>, with <c>-</c> first for descending.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<CrewRecordListView>> List(
        [FromQuery] string? q,
        [FromQuery] string? status,
        [FromQuery] int? vessel,
        [FromQuery] string? certificateType,
        [FromQuery] string? expiryWithin,
        [FromQuery] string? compliance,
        [FromQuery] string? preset,
        [FromQuery] string? sort,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        var answer = await records.ListAsync(
            new CrewRecordListInput
            {
                Q = q,
                Status = status,
                Vessel = vessel,
                CertificateType = certificateType,
                ExpiryWithin = expiryWithin,
                Compliance = compliance,
                Preset = preset,
                Sort = sort,
                Page = page,
                PageSize = pageSize,
            },
            cancellationToken);
        if (answer.View is not { } view)
        {
            return Validation(answer.Errors!);
        }

        var shown = view.Items.Select(i => i.CrewId).Order().ToList();
        await accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.CrewRecordsListed,
                SubjectType: shown.Count > 0 ? SubjectTypes.CrewMember : null,
                SubjectIds: shown.Count > 0 ? shown : null,
                Detail: string.Create(
                    CultureInfo.InvariantCulture,
                    $"crew records, page {view.Page}{(string.IsNullOrWhiteSpace(q) ? "" : ", searched")}: {shown.Count} crew")),
            cancellationToken);
        return Ok(view);
    }

    /// <summary>The Vessel and Certificate Type filters' choices.</summary>
    [HttpGet("filters")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<CrewRecordFilterOptionsView>> Filters(CancellationToken cancellationToken) =>
        Ok(await records.FilterOptionsAsync(cancellationToken));

    /// <summary>
    /// The tiles, compliance and certificate bars as they are today, counting active crew. The trends compare the last day
    /// of <c>from</c>–<c>to</c> with the last day of the same number of days before; the renewal gap compares both periods.
    /// Without days, the last 30; at most 366, never in the future. Kept for a minute.
    /// </summary>
    [HttpGet("dashboard")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<CrewRecordDashboardView>> Dashboard(
        [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken cancellationToken)
    {
        var answer = await records.DashboardAsync(from, to, cancellationToken);
        return answer.View is { } view ? Ok(view) : Validation(answer.Errors!);
    }

    /// <summary>
    /// One crew member's preview: <c>tab=certificates</c> (the default), <c>history</c>, <c>examinations</c> or
    /// <c>attachments</c>. Without <c>crew-records.view-clinical</c>, certificates have no clinical part and the other tabs
    /// are <c>{ "restricted": true }</c>.
    /// </summary>
    [HttpGet("{crewId:int}/preview")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CrewRecordPreviewView>> Preview(int crewId, [FromQuery] string? tab, CancellationToken cancellationToken)
    {
        var name = string.IsNullOrWhiteSpace(tab) ? "certificates" : tab.Trim();
        if (!Tabs.TryGetValue(name, out var wanted))
        {
            return Validation(new Dictionary<string, string[]> { ["tab"] = [$"Use one of: {string.Join(", ", Tabs.Keys)}."] });
        }

        if (await records.PreviewAsync(crewId, wanted, cancellationToken) is not { } view)
        {
            return CrewNotFound();
        }

        await accessLog.RecordAsync(
            new AccessEntry(
                view.Clinical ? AccessEvents.CrewRecordClinicalViewed : AccessEvents.CrewRecordViewed,
                SubjectType: SubjectTypes.CrewMember,
                SubjectIds: [crewId],
                Detail: $"preview: {name.ToLowerInvariant()}"),
            cancellationToken);
        return Ok(view);
    }

    /// <summary>
    /// What Request Renewal fills in on a new medical request: the crew member, the purpose and the record it renews. Also
    /// needs <c>medical-requests.create</c>. It shows no clinical detail.
    /// </summary>
    [HttpGet("{crewId:int}/renewal")]
    [RequirePermission(Permissions.MedicalRequestsCreate)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RecordRenewalView>> Renewal(int crewId, CancellationToken cancellationToken)
    {
        if (await renewals.PrefillAsync(crewId, null, cancellationToken) is not { } view)
        {
            return CrewNotFound();
        }

        await accessLog.RecordAsync(
            new AccessEntry(AccessEvents.CrewRecordViewed, SubjectType: SubjectTypes.CrewMember, SubjectIds: [crewId], Detail: "renewal"), cancellationToken);
        return Ok(view);
    }

    /// <summary>
    /// A file uploaded to the record, <c>inline</c> (the default) or as an <c>attachment</c>. Needs
    /// <c>crew-records.view-clinical</c>. Logged before it is sent, never with its name.
    /// </summary>
    [HttpGet("{crewId:int}/files/{fileId:int}/content")]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<IActionResult> FileContent(int crewId, int fileId, [FromQuery] string? disposition, CancellationToken cancellationToken) =>
        SendFileAsync(crewId, RecordFileSource.Record, fileId, disposition, cancellationToken);

    /// <summary>A certificate's file, also when it belongs to a medical request. Otherwise like the record's files.</summary>
    [HttpGet("{crewId:int}/certificates/{certificateId:int}/content")]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public Task<IActionResult> CertificateContent(int crewId, int certificateId, [FromQuery] string? disposition, CancellationToken cancellationToken) =>
        SendFileAsync(crewId, RecordFileSource.Certificate, certificateId, disposition, cancellationToken);

    // ---- Exports and reports ----

    /// <summary>
    /// The list as a CSV file: the list's filters, or <c>ids=1,2,3</c> for up to 200 selected crew members. Needs
    /// <c>crew-records.export</c>. Status level only, with or without clinical access. 400 <c>export-too-large</c> with the
    /// <c>count</c> above 5,000 rows.
    /// </summary>
    [HttpGet("export.csv")]
    [RequirePermission(Permissions.CrewRecordsExport)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Export(
        [FromQuery] string? q,
        [FromQuery] string? status,
        [FromQuery] int? vessel,
        [FromQuery] string? certificateType,
        [FromQuery] string? expiryWithin,
        [FromQuery] string? compliance,
        [FromQuery] string? preset,
        [FromQuery] string? sort,
        [FromQuery] string? ids,
        CancellationToken cancellationToken) =>
        await SendCsvAsync(
            await records.ExportAsync(
                new CrewRecordListInput
                {
                    Q = q,
                    Status = status,
                    Vessel = vessel,
                    CertificateType = certificateType,
                    ExpiryWithin = expiryWithin,
                    Compliance = compliance,
                    Preset = preset,
                    Sort = sort,
                },
                // An empty "ids=" arrives as null: a selection of nothing must not export the whole list.
                ids ?? (Request.Query.ContainsKey("ids") ? "" : null),
                cancellationToken),
            AccessEvents.CrewRecordsExported,
            cancellationToken);

    /// <summary>The dashboard's figures for <c>from</c>–<c>to</c> as a CSV file, without any name. Needs <c>crew-records.export</c>.</summary>
    [HttpGet("compliance-report")]
    [RequirePermission(Permissions.CrewRecordsExport)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Report([FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken cancellationToken) =>
        await SendCsvAsync(await records.ComplianceReportAsync(from, to, cancellationToken), AccessEvents.CrewRecordsReportExported, cancellationToken);

    /// <summary>
    /// One crew member's medical summary, for the print view. Needs <c>crew-records.export</c>. The history and examinations
    /// are <c>{ "restricted": true }</c> without <c>crew-records.view-clinical</c>.
    /// </summary>
    [HttpGet("{crewId:int}/summary")]
    [RequirePermission(Permissions.CrewRecordsExport)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CrewMedicalSummaryView>> Summary(int crewId, CancellationToken cancellationToken)
    {
        if (await records.SummaryAsync(crewId, cancellationToken) is not { } view)
        {
            return CrewNotFound();
        }

        await accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.CrewRecordSummaryGenerated,
                SubjectType: SubjectTypes.CrewMember,
                SubjectIds: [crewId],
                Detail: view.Clinical ? "medical summary, clinical" : "medical summary"),
            cancellationToken);
        Response.Headers[HeaderNames.CacheControl] = "no-store";
        return Ok(view);
    }

    // ---- Request Record Update ----

    /// <summary>The reasons to choose from, and who can be asked. Needs <c>crew-records.request-update</c>.</summary>
    [HttpGet("update-request-options")]
    [RequirePermission(Permissions.CrewRecordsRequestUpdate)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<RecordUpdateOptionsView>> UpdateOptions(CancellationToken cancellationToken) =>
        Ok(await records.UpdateOptionsAsync(cancellationToken));

    /// <summary>
    /// Asks someone to update the crew member's record. Needs <c>crew-records.request-update</c> and the
    /// <c>Idempotency-Key</c> header. 409 <c>update-request-open</c> when one is open already, <c>idempotency-key-reused</c>.
    /// </summary>
    [HttpPost("{crewId:int}/update-requests")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordUpdateChange>> RequestUpdate(
        int crewId,
        RecordUpdateInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(await updates.CreateAsync(crewId, input ?? new RecordUpdateInput(null, null, null), idempotencyKey, cancellationToken), cancellationToken);

    /// <summary>By the person who asked, or anyone with <c>crew-records.edit</c>. 409 <c>update-request-closed</c>, <c>stale-version</c>.</summary>
    [HttpPost("update-requests/{id:int}/cancel")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordUpdateChange>> CancelUpdate(int id, RecordUpdateCloseInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(await updates.CancelAsync(id, input?.Version, cancellationToken), cancellationToken);

    /// <summary>Marks it done. Needs <c>crew-records.edit</c>. 409 <c>update-request-closed</c>, <c>stale-version</c>.</summary>
    [HttpPost("update-requests/{id:int}/fulfil")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RecordUpdateChange>> FulfilUpdate(int id, RecordUpdateCloseInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(await updates.FulfilAsync(id, input?.Version, cancellationToken), cancellationToken);

    // ---- Files ----

    private async Task<IActionResult> SendFileAsync(int crewId, RecordFileSource source, int id, string? disposition, CancellationToken cancellationToken)
    {
        var mode = disposition?.Trim().ToLowerInvariant() ?? ReviewAttachController.Inline;
        if (mode is not (ReviewAttachController.Inline or ReviewAttachController.Attachment))
        {
            return Validation(new Dictionary<string, string[]> { ["disposition"] = ["Choose inline or attachment."] });
        }

        if (await records.FileAsync(crewId, source, id, cancellationToken) is not { } file)
        {
            return FileNotFound();
        }

        // Fail closed: nothing is read from storage without a record of who opened it.
        await accessLog.RecordAsync(
            new AccessEntry(
                mode == ReviewAttachController.Inline ? AccessEvents.CrewRecordFileViewed : AccessEvents.CrewRecordFileDownloaded,
                SubjectType: SubjectTypes.CrewMember,
                SubjectIds: [crewId],
                Detail: string.Create(CultureInfo.InvariantCulture, $"{(source == RecordFileSource.Record ? "file" : "certificate")} {id}")),
            cancellationToken);
        if (await file.OpenAsync(cancellationToken) is not { } stream)
        {
            return FileNotFound();
        }

        var headers = Response.Headers;
        headers[HeaderNames.ContentDisposition] = ReviewAttachController.ContentDisposition(mode, file.FileName);
        headers[HeaderNames.XContentTypeOptions] = "nosniff";
        headers[HeaderNames.CacheControl] = "no-store";
        headers[HeaderNames.ContentSecurityPolicy] = SecurityHeaders.AttachmentContentSecurityPolicy;
        return File(stream, file.ContentType);
    }

    private async Task<IActionResult> SendCsvAsync(CrewRecordFileAnswer answer, string accessEvent, CancellationToken cancellationToken)
    {
        if (answer.TooLarge is { } count)
        {
            var problem = ProblemDetailsFactory.CreateProblemDetails(
                HttpContext, StatusCodes.Status400BadRequest, "Too many crew members to export",
                detail: string.Create(CultureInfo.InvariantCulture, $"This list has {count} crew members. An export can hold {TrackingExport.MaxRows}. Narrow the filters and try again."));
            problem.Extensions["code"] = TrackingExport.TooLargeCode;
            problem.Extensions["count"] = count;
            return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest, ContentTypes = { "application/problem+json" } };
        }

        if (answer.File is not { } file)
        {
            return Validation(answer.Errors!);
        }

        // Fail closed: no file leaves without a record of what is in it.
        await accessLog.RecordAsync(
            new AccessEntry(
                accessEvent,
                SubjectType: file.CrewIds.Count > 0 ? SubjectTypes.CrewMember : null,
                SubjectIds: file.CrewIds.Count > 0 ? file.CrewIds : null,
                Detail: file.Detail),
            cancellationToken);
        Response.Headers[HeaderNames.CacheControl] = "no-store";
        return File(file.Content, "text/csv; charset=utf-8", file.FileName);
    }

    private ObjectResult FileNotFound() =>
        Problem(title: "Not found", detail: "This file is not available.", statusCode: StatusCodes.Status404NotFound);

    // ---- Answers ----

    private static readonly Dictionary<string, (string Title, string Detail)> Conflicts = new(StringComparer.Ordinal)
    {
        [RecordUpdateCodes.AlreadyOpen] = ("Already requested", "An update of this record has already been requested."),
        [RecordUpdateCodes.Closed] = ("Already closed", "This update request is already closed."),
        [RecordUpdateCodes.StaleVersion] = ("Changed meanwhile", "Someone else changed this update request. Reload and try again."),
        [RecordUpdateCodes.KeyReused] = ("Key already used", "This Idempotency-Key was used for a different request. Send a new one."),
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
                return CrewNotFound();
            case RecordUpdateOutcome.Refused when result.MissingPermission is { } missing:
                return await RefusedAsync(missing, result.CrewMemberId, cancellationToken);
            case RecordUpdateOutcome.Conflict when Conflicts.TryGetValue(result.Code ?? "", out var text):
                var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, StatusCodes.Status409Conflict, text.Title, detail: text.Detail);
                problem.Extensions["code"] = result.Code;
                return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict, ContentTypes = { "application/problem+json" } };
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

    /// <summary>The refusal is already decided: failing to log it must not turn it into a 500.</summary>
    private async Task<ObjectResult> RefusedAsync(string missingPermission, int? crewId, CancellationToken cancellationToken)
    {
        var route = (HttpContext.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? string.Empty;
        try
        {
            await accessLog.RecordAsync(
                new AccessEntry(
                    AccessEvents.CrewRecordRefused,
                    SubjectType: crewId is null ? null : SubjectTypes.CrewMember,
                    SubjectIds: crewId is { } id ? [id] : null,
                    Detail: $"{HttpContext.Request.Method} {route}: needs {missingPermission}"),
                cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Could not record a refused crew record command in the access log.");
        }

        return Problem(title: "Forbidden", detail: "You don't have permission to do this.", statusCode: StatusCodes.Status403Forbidden);
    }

    private ActionResult Validation(IReadOnlyDictionary<string, string[]> errors)
    {
        var modelState = new ModelStateDictionary();
        foreach (var (field, messages) in errors)
        {
            foreach (var message in messages)
            {
                modelState.AddModelError(field, message);
            }
        }

        return ValidationProblem(modelState);
    }

    private ObjectResult CrewNotFound() =>
        Problem(title: "Not found", detail: "This record is not available.", statusCode: StatusCodes.Status404NotFound);
}
