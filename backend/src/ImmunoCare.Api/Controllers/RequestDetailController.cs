using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Api.Hosting;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Net.Http.Headers;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// The Request Full Details page (docs/architecture/medical-request-detail.md, section 3). Who may open a request is
/// decided by the service (decision 8); anyone else gets 404, as for a request that doesn't exist. Every view of
/// personal data is written to the access log before anything is returned (fail closed, decision 7).
/// </summary>
[ApiController]
[Route("api/medical-requests")]
[RequirePermission(Permissions.MedicalRequestsView)]
public sealed class RequestDetailController(IRequestDetails details, IRequestViewHistory viewHistory, IAccessLog accessLog) : ControllerBase
{
    /// <summary>A tab endpoint is audited only if this user hasn't viewed the request within this window (decision 7).</summary>
    public static readonly TimeSpan ViewAuditWindow = TimeSpan.FromMinutes(30);

    /// <summary>
    /// The page frame: header, summary strip, tracker, actions and tabs. A draft the caller created answers only its
    /// reference (<c>{ id, status: "Draft", draftNumber }</c>), so the browser can open it in the wizard; that shows no
    /// personal data and isn't logged.
    /// </summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(int id, CancellationToken cancellationToken)
    {
        var outcome = await details.GetAsync(id, cancellationToken);
        if (outcome is null)
        {
            return RequestNotFound();
        }

        if (outcome.Draft is { } draft)
        {
            return Ok(draft);
        }

        await RecordViewAsync(id, outcome.CrewMemberId, "detail", cancellationToken);
        return Ok(outcome.Detail);
    }

    /// <summary>
    /// The Overview tab (section 3.2). Logged unless the page frame was logged for this user in the last 30 minutes;
    /// an answer with clinical results (per-test results or the restriction summary, R3) is logged every time.
    /// </summary>
    [HttpGet("{id:int}/overview")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RequestOverviewView>> Overview(int id, CancellationToken cancellationToken)
    {
        var overview = await details.GetOverviewAsync(id, cancellationToken);
        if (overview is null)
        {
            return RequestNotFound();
        }

        if (!await viewHistory.ViewedRecentlyAsync(id, ViewAuditWindow, cancellationToken))
        {
            await RecordViewAsync(id, overview.CrewMemberId, "overview", cancellationToken);
        }

        if (overview.ClinicalResultsRead)
        {
            // Fail closed: no clinical results without a record that they were shown. The request only, never a value.
            await accessLog.RecordAsync(
                new AccessEntry(
                    AccessEvents.ClinicalResultsRead,
                    SubjectType: SubjectTypes.CrewMember,
                    SubjectIds: [overview.CrewMemberId],
                    Detail: string.Create(CultureInfo.InvariantCulture, $"request {id}: results")),
                cancellationToken);
        }

        return Ok(overview);
    }

    /// <summary>
    /// The Request Details tab (medical-request-details-tab.md, section 3.1). Logged as the Overview is: unless this
    /// user viewed the request in the last 30 minutes (decision 7). It has no clinical results, so nothing more is logged.
    /// </summary>
    [HttpGet("{id:int}/request-details")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RequestDetailsTabView>> RequestDetails(int id, CancellationToken cancellationToken)
    {
        var tab = await details.GetRequestDetailsAsync(id, cancellationToken);
        if (tab is null)
        {
            return RequestNotFound();
        }

        if (!await viewHistory.ViewedRecentlyAsync(id, ViewAuditWindow, cancellationToken))
        {
            await RecordViewAsync(id, tab.CrewMemberId, "request-details", cancellationToken);
        }

        return Ok(tab);
    }

    /// <summary>
    /// The Documents tab with document verification (medical-request-detail.md, section 14.2): the requirements
    /// checklist, the documents with their review, what is missing or pending, the compliance notes, the timeline and
    /// Next Action. Superseded documents only with <c>history=true</c>. Metadata only; opening a file goes through
    /// <see cref="DocumentContent"/>. Logged as the other tabs are (decision 7); an answer that lists clinical or
    /// clearance documents is also logged every time, with their ids (D7). Never with a file name.
    /// </summary>
    [HttpGet("{id:int}/documents")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DocumentsTabSectionsView>> Documents(int id, [FromQuery] bool history, CancellationToken cancellationToken)
    {
        var tab = await details.GetDocumentsAsync(id, history, cancellationToken);
        if (tab is null)
        {
            return RequestNotFound();
        }

        if (!await viewHistory.ViewedRecentlyAsync(id, ViewAuditWindow, cancellationToken))
        {
            await RecordViewAsync(id, tab.CrewMemberId, "documents", cancellationToken);
        }

        if (tab.ClinicalAttachmentIds.Count > 0)
        {
            // Fail closed: no clinical rows without a record that they were listed. Ids only, never a file name.
            await accessLog.RecordAsync(
                new AccessEntry(
                    AccessEvents.ClinicalDocumentsListed,
                    SubjectType: SubjectTypes.CrewMember,
                    SubjectIds: [tab.CrewMemberId],
                    Detail: string.Create(CultureInfo.InvariantCulture, $"request {id}: attachments {string.Join(", ", tab.ClinicalAttachmentIds)}")),
                cancellationToken);
        }

        return Ok(tab);
    }

    /// <summary>
    /// The Process Tracking tab (medical-request-detail.md, section 15.3): workflow progress, the steps with their
    /// owners and remarks, the current step and the milestone targets. Logged as the other tabs are (decision 7), so
    /// opening it after the page frame adds no entry. It carries no clinical detail (D5), so nothing more is logged.
    /// Read-only: there are no actions on this tab.
    /// </summary>
    [HttpGet("{id:int}/process-tracking")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ProcessTrackingView>> ProcessTracking(int id, CancellationToken cancellationToken)
    {
        var tab = await details.GetProcessTrackingAsync(id, cancellationToken);
        if (tab is null)
        {
            return RequestNotFound();
        }

        if (!await viewHistory.ViewedRecentlyAsync(id, ViewAuditWindow, cancellationToken))
        {
            await RecordViewAsync(id, tab.CrewMemberId, "process-tracking", cancellationToken);
        }

        return Ok(tab);
    }

    /// <summary>
    /// The SLA &amp; Performance tab (medical-request-detail.md, section 16.4): the request's SLA, its steps against their
    /// targets, the projection and the insights; with <c>medical-requests.view-sla-analytics</c>, also the company's
    /// figures (aggregates of the session's client only, never a request or a crew member). Logged as the other tabs
    /// are (decision 7, S8). Read-only.
    /// </summary>
    [HttpGet("{id:int}/sla")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SlaTabView>> Sla(int id, CancellationToken cancellationToken)
    {
        var tab = await details.GetSlaAsync(id, cancellationToken);
        if (tab is null)
        {
            return RequestNotFound();
        }

        if (!await viewHistory.ViewedRecentlyAsync(id, ViewAuditWindow, cancellationToken))
        {
            await RecordViewAsync(id, tab.CrewMemberId, "sla", cancellationToken);
        }

        return Ok(tab);
    }

    /// <summary>
    /// The Cost &amp; Coverage tab (medical-request-detail.md, section 17.3): the request's estimate snapshot, its split,
    /// breakdown and insights. Needs <c>medical-requests.view-cost</c>; without it the answer is 404, as if the tab didn't
    /// exist, and the refusal is logged as any other (route and permission, no id). Logged as the other tabs are
    /// (decision 7), and every answer also as <c>medical-request.cost-viewed</c> (Q-M3-1). Read-only; every amount was
    /// worked out on the server.
    /// </summary>
    [HttpGet("{id:int}/cost-coverage")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CostTabView>> CostCoverage(int id, CancellationToken cancellationToken)
    {
        var outcome = await details.GetCostCoverageAsync(id, cancellationToken);
        if (outcome is { Refused: true })
        {
            var route = (HttpContext.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "api/medical-requests/{id:int}/cost-coverage";
            await accessLog.RecordAsync(
                new AccessEntry(
                    AccessEvents.AccessDenied,
                    Detail: string.Create(CultureInfo.InvariantCulture, $"GET {route}: needs {Permissions.MedicalRequestsViewCost}")),
                cancellationToken);
            return RequestNotFound();
        }

        if (outcome?.Tab is not { } tab)
        {
            return RequestNotFound();
        }

        if (!await viewHistory.ViewedRecentlyAsync(id, ViewAuditWindow, cancellationToken))
        {
            await RecordViewAsync(id, tab.CrewMemberId, "cost-coverage", cancellationToken);
        }

        // Fail closed, on every answer (Q-M3-1): no amounts without a record that they were shown. The request only.
        await accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.CostViewed,
                SubjectType: SubjectTypes.CrewMember,
                SubjectIds: [tab.CrewMemberId],
                Detail: string.Create(CultureInfo.InvariantCulture, $"request {id}: cost")),
            cancellationToken);
        return Ok(tab);
    }

    /// <summary>
    /// An initial document's file (section 3.3), <c>inline</c> (the default) or as an <c>attachment</c>. Always logged
    /// first, never with the file name; if logging fails, nothing is served.
    /// </summary>
    [HttpGet("{id:int}/documents/{attachmentId:int}/content")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DocumentContent(int id, int attachmentId, [FromQuery] string? disposition, CancellationToken cancellationToken)
    {
        var mode = disposition?.Trim().ToLowerInvariant() ?? ReviewAttachController.Inline;
        if (mode is not (ReviewAttachController.Inline or ReviewAttachController.Attachment))
        {
            var modelState = new ModelStateDictionary();
            modelState.AddModelError("disposition", "Choose inline or attachment.");
            return ValidationProblem(modelState);
        }

        var outcome = await details.GetDocumentAsync(id, attachmentId, cancellationToken);
        if (outcome is null)
        {
            return DocumentNotFound();
        }

        if (outcome.Content is not { } content)
        {
            // A clinical document without the permission (M6): not found, as any document the viewer can't see, and
            // logged independently of the request's own transaction. Ids only, never the file name.
            await accessLog.RecordAsync(
                new AccessEntry(
                    AccessEvents.ClinicalDocumentRefused,
                    SubjectType: SubjectTypes.CrewMember,
                    SubjectIds: [outcome.CrewMemberId],
                    Detail: string.Create(CultureInfo.InvariantCulture, $"request {outcome.RequestId}, attachment {outcome.AttachmentId}")),
                cancellationToken);
            return DocumentNotFound();
        }

        await accessLog.RecordAsync(
            new AccessEntry(
                mode == ReviewAttachController.Inline ? AccessEvents.AttachmentViewed : AccessEvents.AttachmentDownloaded,
                SubjectType: SubjectTypes.CrewMember,
                SubjectIds: [content.CrewMemberId],
                Detail: string.Create(CultureInfo.InvariantCulture, $"request {content.DraftId}, attachment {content.AttachmentId}")),
            cancellationToken);

        var stream = await content.OpenAsync(cancellationToken);
        if (stream is null)
        {
            // The row exists but its file doesn't: nothing to serve.
            return DocumentNotFound();
        }

        var headers = Response.Headers;
        headers[HeaderNames.ContentDisposition] = ReviewAttachController.ContentDisposition(mode, content.FileName);
        headers[HeaderNames.XContentTypeOptions] = "nosniff";
        headers[HeaderNames.CacheControl] = "no-store";
        headers[HeaderNames.ContentSecurityPolicy] = SecurityHeaders.AttachmentContentSecurityPolicy;
        return File(stream, content.ContentType);
    }

    private Task RecordViewAsync(int requestId, int crewMemberId, string part, CancellationToken cancellationToken) =>
        accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.MedicalRequestViewed,
                SubjectType: SubjectTypes.CrewMember,
                SubjectIds: [crewMemberId],
                Detail: string.Create(CultureInfo.InvariantCulture, $"request {requestId}: {part}")),
            cancellationToken);

    private ObjectResult RequestNotFound() =>
        Problem(title: "Request not found", detail: "This request is not available.", statusCode: StatusCodes.Status404NotFound);

    private ObjectResult DocumentNotFound() =>
        Problem(title: "Not found", detail: "This request or document is not available.", statusCode: StatusCodes.Status404NotFound);
}
