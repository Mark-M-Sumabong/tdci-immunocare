using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// The Request Full Details page's Audit Trail tab (medical-request-detail.md, section 18): the request's journal,
/// versions and access log. Who may open a request is decided by the service (decision 8), and so is ViewAuditTrail:
/// without it the answer is 404, as if the tab didn't exist, and the refusal is logged without the request id, as for
/// the Cost tab. Every read is written to the access log before anything is returned (fail closed); the first read of a
/// visit also writes the request's own journal row (A5).
/// </summary>
[ApiController]
[Route("api/medical-requests")]
[RequirePermission(Permissions.MedicalRequestsView)]
public sealed class AuditTrailController(IRequestAuditTrail auditTrail, IAccessLog accessLog) : ControllerBase
{
    /// <summary>The journal, rendered for the viewer, newest first (section 18.2).</summary>
    /// <param name="category">One of the A2 categories the answer's <c>categories</c> lists.</param>
    /// <param name="from">First day, on the client's calendar.</param>
    /// <param name="to">Last day, included.</param>
    /// <param name="q">Search; matched against the rows' standard text only.</param>
    [HttpGet("{id:int}/audit")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AuditPageView>> Events(
        int id,
        [FromQuery] string? category,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? q,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = AuditListQuery.DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var outcome = await auditTrail.GetEventsAsync(id, new AuditListFilter(category, from, to, q, page, pageSize), cancellationToken);
        if (outcome is { BadRequest: true })
        {
            return Problem(
                title: "Invalid filter",
                detail: "Choose one of the listed categories, and a start date on or before the end date.",
                statusCode: StatusCodes.Status400BadRequest);
        }

        if (await RefusedAsync(outcome, cancellationToken) is { } refused)
        {
            return refused;
        }

        await RecordAsync(id, "audit trail", RequestEventCodes.AccessAuditViewed, cancellationToken);
        return Ok(outcome!.Value);
    }

    /// <summary>Every version of the request, newest first (section 18.3).</summary>
    [HttpGet("{id:int}/versions")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<VersionsView>> Versions(int id, CancellationToken cancellationToken)
    {
        var outcome = await auditTrail.GetVersionsAsync(id, cancellationToken);
        if (await RefusedAsync(outcome, cancellationToken) is { } refused)
        {
            return refused;
        }

        // Part of the tab the audit list already journals: logged, not journalled again.
        await RecordAsync(id, "versions", journalCode: null, cancellationToken);
        return Ok(outcome!.Value);
    }

    /// <summary>Who did what on the request, per user, day and action; 10 groups a page (section 18.4). Needs ViewAccessLog.</summary>
    [HttpGet("{id:int}/access-log")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AccessLogView>> AccessLog(int id, [FromQuery] int page = 1, CancellationToken cancellationToken = default)
    {
        var outcome = await auditTrail.GetAccessLogAsync(id, page, cancellationToken);
        if (await RefusedAsync(outcome, cancellationToken) is { } refused)
        {
            return refused;
        }

        await RecordAsync(id, "access log", RequestEventCodes.AccessAccessLogViewed, cancellationToken);
        return Ok(outcome!.Value);
    }

    /// <summary>
    /// A refusal (a missing permission) is logged as any other, with the route and the permission but not the request,
    /// and answers 404; a request the caller can't open answers 404 too.
    /// </summary>
    private async Task<ActionResult?> RefusedAsync<T>(AuditOutcome<T>? outcome, CancellationToken cancellationToken)
        where T : class
    {
        if (outcome is { Refused: true })
        {
            await accessLog.RecordAsync(
                new AccessEntry(AccessEvents.AccessDenied, Detail: string.Create(CultureInfo.InvariantCulture, $"GET {Route()}: needs {outcome.MissingPermission}")),
                cancellationToken);
            return RequestNotFound();
        }

        return outcome?.Value is null ? RequestNotFound() : null;
    }

    private async Task RecordAsync(int id, string what, string? journalCode, CancellationToken cancellationToken)
    {
        var journal = journalCode is null ? null : await auditTrail.ViewEventAsync(id, journalCode, cancellationToken);
        await accessLog.RecordAsync(
            new AccessEntry(AccessEvents.AuditViewed, Detail: string.Create(CultureInfo.InvariantCulture, $"request {id}: {what}"), Journal: journal),
            cancellationToken);
    }

    private string Route() => (HttpContext.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? HttpContext.Request.Path.Value ?? string.Empty;

    private ObjectResult RequestNotFound() =>
        Problem(title: "Request not found", detail: "This request is not available.", statusCode: StatusCodes.Status404NotFound);
}

/// <summary>
/// The client's audit integrity (section 18.5, A4): the latest check of the request journal's hash chain, and running
/// one. A check covers the whole client, so it is logged in the access log with its outcome, not in a request's journal.
/// </summary>
[ApiController]
[Route("api/audit/integrity")]
public sealed class AuditIntegrityController(IRequestAuditTrail auditTrail, IAccessLog accessLog) : ControllerBase
{
    /// <summary>The latest check, and how many records were added since.</summary>
    [HttpGet]
    [RequirePermission(Permissions.MedicalRequestsViewAuditTrail)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<IntegrityView>> Get(CancellationToken cancellationToken)
    {
        var outcome = await auditTrail.GetIntegrityAsync(cancellationToken);
        if (outcome.Value is not { } view)
        {
            return Forbid();
        }

        await accessLog.RecordAsync(new AccessEntry(AccessEvents.AuditViewed, Detail: "integrity: latest check"), cancellationToken);
        return Ok(view);
    }

    /// <summary>Runs a check now and answers with the stored result. One at a time per client: 409 <c>check-running</c>.</summary>
    [HttpPost("verify")]
    [RequirePermission(Permissions.AuditVerifyIntegrity)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<IntegrityView>> Verify(CancellationToken cancellationToken)
    {
        var outcome = await auditTrail.VerifyAsync(cancellationToken);
        if (outcome.Refused)
        {
            return Forbid();
        }

        if (outcome.Value is not { } view)
        {
            var problem = ProblemDetailsFactory.CreateProblemDetails(
                HttpContext, StatusCodes.Status409Conflict, "Check running", detail: "An integrity check is already running. Try again in a moment.");
            problem.Extensions["code"] = IntegrityCodes.CheckRunning;
            return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict, ContentTypes = { "application/problem+json" } };
        }

        var latest = view.Latest!;
        var result = latest.FailedSeq is { } failed
            ? string.Create(CultureInfo.InvariantCulture, $"{latest.Outcome} at record {failed} ({latest.FailureKind}), {latest.RecordsChecked} records")
            : string.Create(CultureInfo.InvariantCulture, $"{latest.Outcome}, {latest.RecordsChecked} records");
        await accessLog.RecordAsync(new AccessEntry(AccessEvents.AuditViewed, Detail: $"integrity check: {result}"), cancellationToken);
        return Ok(view);
    }
}
