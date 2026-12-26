using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Net.Http.Headers;

namespace ImmunoCare.Api.Controllers;

/// <summary>What a tracking command answers.</summary>
/// <param name="Id">The assignment, reminder or link; null when unassigned.</param>
/// <param name="NextReminderAt">After a reminder: when the next one is possible.</param>
/// <param name="LooksClinical">The reminder's note may hold a medical detail; a warning only.</param>
public sealed record TrackingChange(int? Id, DateTimeOffset? NextReminderAt, bool LooksClinical);

/// <summary>
/// Team Requests (docs/architecture/medical-request-tracking.md, section 4): the hub's list, tiles and Quick Track, the
/// search, and Assign, Send Reminder to Crew and Link to Other Request. The services decide every rule, the scope first;
/// this controller answers and logs:
/// <list type="bullet">
/// <item>A page of the list or the search is written to the access log before it is sent, with the crew members on it and
/// never the text searched for. Counts name nobody and aren't logged.</item>
/// <item>An export is written to the access log before the file is sent, with its filters, its number of rows and the crew
/// members in it (decision 9). A preview counts as a view.</item>
/// <item>A missing permission answers 403 and is logged with the route and the permission, never the request.</item>
/// <item>A request outside the user's scope answers 404, like one that doesn't exist.</item>
/// <item>The commands write their own journal rows (codes only).</item>
/// </list>
/// </summary>
[ApiController]
[Route("api/medical-requests")]
[RequirePermission(Permissions.MedicalRequestsView)]
public sealed class RequestTrackingController(
    IRequestTracking tracking,
    ITrackingCommands commands,
    IAssignableUsers assignable,
    IRequestPreviews previews,
    IRequestTrackingViews trackingViews,
    ITrackingTabs trackingTabs,
    IRelatedActions relatedActions,
    IRequestAuditTrail auditTrail,
    IRequestViewHistory viewHistory,
    IAccessLog accessLog,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    ILogger<RequestTrackingController> logger) : ControllerBase
{
    // ---- Lists ----

    /// <summary>
    /// One page of the hub's table. Every parameter is optional. <c>scope=my|team|all|accessible</c>;
    /// <c>status=</c> a status name, <c>in-progress</c>, <c>with-issues</c> or <c>closed</c>, or <c>preset=</c> a Quick Track
    /// preset; <c>from</c> and <c>to</c> are submission days; <c>sort=requested|appointment|crew|status|target</c>, with
    /// <c>-</c> first for descending; <c>groupBy=crew|clinic</c> answers <c>groups</c> instead of <c>items</c>.
    /// </summary>
    [HttpGet("tracking")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<TrackingListView>> List(
        [FromQuery] string? scope,
        [FromQuery] string? q,
        [FromQuery] int? serviceType,
        [FromQuery] int? clinicId,
        [FromQuery] int? crewId,
        [FromQuery] string? status,
        [FromQuery] string? preset,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? groupBy,
        [FromQuery] string? sort,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        var answer = await tracking.ListAsync(
            new TrackingListInput
            {
                Scope = scope,
                Q = q,
                ServiceType = serviceType,
                ClinicId = clinicId,
                CrewId = crewId,
                Status = status,
                Preset = preset,
                From = from,
                To = to,
                GroupBy = groupBy,
                Sort = sort,
                Page = page,
                PageSize = pageSize,
            },
            cancellationToken);
        if (answer.View is not { } view)
        {
            return await NoViewAsync(answer.Errors, answer.MissingPermission, cancellationToken);
        }

        // Grouped by crew, the groups name the crew members.
        var byCrew = string.Equals(groupBy?.Trim(), nameof(TrackingGroup.Crew), StringComparison.OrdinalIgnoreCase);
        var shown = view.Groups is null ? view.Items.Select(i => i.Crew.Id) : byCrew ? view.Groups.Select(g => g.Key) : [];
        await RecordListAsync(
            ListDetail(
                string.IsNullOrWhiteSpace(scope) ? "my" : scope,
                string.IsNullOrWhiteSpace(preset) ? status : preset,
                view.Groups is not null,
                view.Page,
                !string.IsNullOrWhiteSpace(q),
                view.Groups?.Count ?? view.Items.Count),
            shown, cancellationToken);
        return Ok(view);
    }

    /// <summary>The Service Type and Clinic filters' choices: those of the requests the user can open. It names no crew member, so it isn't logged.</summary>
    [HttpGet("tracking/filters")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<ActionResult<TrackingFilterOptionsView>> Filters(CancellationToken cancellationToken) =>
        await tracking.FilterOptionsAsync(cancellationToken) is { } view ? Ok(view) : Unauthorized();

    /// <summary>The tiles, counting the scope's requests submitted between <c>from</c> and <c>to</c> (the last 30 days when left out). Kept for a minute.</summary>
    [HttpGet("dashboard")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<RequestDashboardView>> Dashboard(
        [FromQuery] string? scope, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to, CancellationToken cancellationToken)
    {
        var answer = await tracking.DashboardAsync(scope, from, to, cancellationToken);
        return answer.View is { } view ? Ok(view) : await NoViewAsync(answer.Errors, answer.MissingPermission, cancellationToken);
    }

    /// <summary>The Quick Track presets the viewer may see, with their counts. Kept for a minute.</summary>
    [HttpGet("quick-track")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<QuickTrackView>> QuickTrack([FromQuery] string? scope, CancellationToken cancellationToken)
    {
        var answer = await tracking.QuickTrackAsync(scope, cancellationToken);
        return answer.View is { } view ? Ok(view) : await NoViewAsync(answer.Errors, answer.MissingPermission, cancellationToken);
    }

    /// <summary>
    /// "Track Another Request": <c>by=requestId|crewId|crewName|clinicRef</c> with <c>value</c>, or filters alone, among
    /// everything the viewer can open. Nothing found is an empty list, whether the request doesn't exist or isn't visible.
    /// With exactly one match, <c>match</c> holds its preview, which counts as a view.
    /// </summary>
    [HttpGet("search")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<TrackingSearchView>> Search(
        [FromQuery] string? by,
        [FromQuery] string? value,
        [FromQuery] bool? mine,
        [FromQuery] int? crewId,
        [FromQuery] int? serviceType,
        [FromQuery] int? clinicId,
        [FromQuery] string? status,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] int? page,
        CancellationToken cancellationToken)
    {
        var answer = await tracking.SearchAsync(
            new TrackingSearchInput
            {
                By = by,
                Value = value,
                Mine = mine,
                CrewId = crewId,
                ServiceType = serviceType,
                ClinicId = clinicId,
                Status = status,
                From = from,
                To = to,
                Page = page,
            },
            cancellationToken);
        if (answer.View is not { } view)
        {
            return await NoViewAsync(answer.Errors, answer.MissingPermission, cancellationToken);
        }

        await RecordListAsync(ListDetail("search", status, false, view.Page, !string.IsNullOrWhiteSpace(value), view.Items.Count), view.Items.Select(i => i.Crew.Id), cancellationToken);
        if (view is { Match: not null, Items: [var found] }
            && !await viewHistory.ViewedRecentlyAsync(found.Id, RequestDetailController.ViewAuditWindow, cancellationToken))
        {
            await accessLog.RecordAsync(
                new AccessEntry(
                    AccessEvents.MedicalRequestViewed,
                    SubjectType: SubjectTypes.CrewMember,
                    SubjectIds: [found.Crew.Id],
                    Detail: string.Create(CultureInfo.InvariantCulture, $"request {found.Id}: search")),
                cancellationToken);
        }

        return Ok(view);
    }

    /// <summary>
    /// The list as a CSV file: the list's filters, or <c>ids=1,2,3</c> for up to 200 selected rows (with <c>scope</c> and
    /// <c>sort</c>). Needs <c>medical-requests.export</c>. 400 <c>export-too-large</c> with the <c>count</c> above 5,000 rows.
    /// </summary>
    [HttpGet("export.csv")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Export(
        [FromQuery] string? scope,
        [FromQuery] string? q,
        [FromQuery] int? serviceType,
        [FromQuery] int? clinicId,
        [FromQuery] int? crewId,
        [FromQuery] string? status,
        [FromQuery] string? preset,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? sort,
        [FromQuery] string? ids,
        CancellationToken cancellationToken)
    {
        var answer = await tracking.ExportAsync(
            new TrackingListInput
            {
                Scope = scope,
                Q = q,
                ServiceType = serviceType,
                ClinicId = clinicId,
                CrewId = crewId,
                Status = status,
                Preset = preset,
                From = from,
                To = to,
                Sort = sort,
            },
            // An empty "ids=" arrives as null: a selection of nothing must not export the whole list.
            ids ?? (Request.Query.ContainsKey("ids") ? "" : null),
            cancellationToken);
        if (answer.TooLarge is { } count)
        {
            var problem = ProblemDetailsFactory.CreateProblemDetails(
                HttpContext, StatusCodes.Status400BadRequest, "Too many requests to export",
                detail: string.Create(CultureInfo.InvariantCulture, $"This list has {count} requests. An export can hold {TrackingExport.MaxRows}. Narrow the filters and try again."));
            problem.Extensions["code"] = TrackingExport.TooLargeCode;
            problem.Extensions["count"] = count;
            return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest, ContentTypes = { "application/problem+json" } };
        }

        if (answer.File is not { } file)
        {
            return await NoViewAsync(answer.Errors, answer.MissingPermission, cancellationToken);
        }

        // Fail closed: no file leaves without a record of whose rows are in it.
        await accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.RequestsExported,
                SubjectType: file.CrewIds.Count > 0 ? SubjectTypes.CrewMember : null,
                SubjectIds: file.CrewIds.Count > 0 ? file.CrewIds : null,
                Detail: file.Detail),
            cancellationToken);
        Response.Headers[HeaderNames.CacheControl] = "no-store";
        return File(file.Content, "text/csv; charset=utf-8", file.FileName);
    }

    // ---- One request ----

    /// <summary>
    /// The hub's side preview: <c>tab=tracking|details|documents|results|history</c>, each a shorter version of the full
    /// page's. <c>restricted</c> is <c>outcome</c> or <c>audit-trail</c> when the viewer's permissions leave something out.
    /// Logged as a view unless the user viewed the request in the last 30 minutes; clinical results, clinical documents
    /// and audit rows are logged every time.
    /// </summary>
    [HttpGet("{id:int}/preview")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RequestPreviewView>> Preview(int id, [FromQuery] string? tab, CancellationToken cancellationToken)
    {
        if (RequestPreviewTabs.Parse(tab) is not { } wanted)
        {
            return Validation(new Dictionary<string, string[]> { ["tab"] = [RequestPreviewTabs.Message] });
        }

        if (await previews.GetAsync(id, wanted, cancellationToken) is not { } preview)
        {
            return RequestNotFound();
        }

        // Fail closed, as the full page's tabs: ids only, never a value, a type or a file name.
        await RecordViewOnceAsync(id, preview.Header.Crew.Id, "preview", cancellationToken);

        if (preview.ClinicalResultsRead)
        {
            await RecordPreviewAsync(AccessEvents.ClinicalResultsRead, "results");
        }

        if (preview.ClinicalAttachmentIds.Count > 0)
        {
            await RecordPreviewAsync(AccessEvents.ClinicalDocumentsListed, $"attachments {string.Join(", ", preview.ClinicalAttachmentIds)}");
        }

        if (preview.AuditTrailRead)
        {
            await RecordAuditViewAsync(id, cancellationToken);
        }

        return Ok(preview);

        Task RecordPreviewAsync(string accessEvent, string what) => RecordRequestAsync(accessEvent, id, preview.Header.Crew.Id, what, cancellationToken);
    }

    /// <summary>
    /// View Tracking, step 2 of the tracking flow: the page frame, SLA, steps with actual or planned dates, next action,
    /// latest activity, documents, assignee, links, issues and what the viewer can do. Every load is logged as a view, as
    /// the page frame's; the clinical documents and audit rows in it are logged every time.
    /// </summary>
    [HttpGet("{id:int}/tracking")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RequestTrackingView>> Tracking(int id, CancellationToken cancellationToken)
    {
        if (await trackingViews.GetAsync(id, cancellationToken) is not { } view)
        {
            return RequestNotFound();
        }

        // Fail closed: ids only, never a value, a type or a file name.
        var crewId = view.Frame.Crew.Id;
        await RecordRequestAsync(AccessEvents.MedicalRequestViewed, id, crewId, "tracking", cancellationToken);
        if (view.ClinicalAttachmentIds.Count > 0)
        {
            await RecordRequestAsync(
                AccessEvents.ClinicalDocumentsListed, id, crewId, $"attachments {string.Join(", ", view.ClinicalAttachmentIds)}", cancellationToken);
        }

        if (view.Activity.Events is not null)
        {
            await RecordAuditViewAsync(id, cancellationToken);
        }

        return Ok(view);
    }

    /// <summary>
    /// Full Details, step 3 of the tracking flow: <c>request-details</c>, <c>medical-procedures</c>, <c>documents-results</c>,
    /// <c>sla-performance</c> or <c>activity-history</c>, made of the detail page's sections as it answers this viewer. Only
    /// <c>context=tracking</c>; the detail page keeps its own endpoints. Logged as the preview is.
    /// </summary>
    [HttpGet("{id:int}/tabs/{tab}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TrackingTabView>> Tab(int id, string tab, [FromQuery] string? context, CancellationToken cancellationToken)
    {
        if (context != TrackingTabService.Context)
        {
            return Validation(new Dictionary<string, string[]> { ["context"] = ["The context must be tracking."] });
        }

        if (await trackingTabs.GetAsync(id, tab, cancellationToken) is not { } view)
        {
            return RequestNotFound();
        }

        // Fail closed: ids only, never a value, a type or a file name.
        await RecordViewOnceAsync(id, view.CrewMemberId, $"tracking, {view.Tab}", cancellationToken);
        if (view.ClinicalResultsRead)
        {
            await RecordRequestAsync(AccessEvents.ClinicalResultsRead, id, view.CrewMemberId, "results", cancellationToken);
        }

        if (view.ClinicalAttachmentIds.Count > 0)
        {
            await RecordRequestAsync(
                AccessEvents.ClinicalDocumentsListed, id, view.CrewMemberId, $"attachments {string.Join(", ", view.ClinicalAttachmentIds)}", cancellationToken);
        }

        if (view.AuditTrailRead)
        {
            await RecordAuditViewAsync(id, cancellationToken);
        }

        return Ok(view);
    }

    /// <summary>
    /// Related Actions, step 4 of the tracking flow: what the viewer can do now and how each action opens, the reminders that
    /// fit, the latest activity and the recommended next actions. Logged as the preview is.
    /// </summary>
    [HttpGet("{id:int}/tracking/actions")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RelatedActionsView>> Actions(int id, CancellationToken cancellationToken)
    {
        if (await relatedActions.GetAsync(id, cancellationToken) is not { } outcome)
        {
            return RequestNotFound();
        }

        await RecordViewOnceAsync(id, outcome.CrewMemberId, "tracking, related-actions", cancellationToken);
        if (outcome.View.History.Events is not null)
        {
            await RecordAuditViewAsync(id, cancellationToken);
        }

        return Ok(outcome.View);
    }

    // ---- Commands ----

    /// <summary>Who the request can be assigned to, by name. Needs <c>medical-requests.assign</c>.</summary>
    [HttpGet("{id:int}/assignable-users")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AssignableUsersView>> AssignableTo(int id, [FromQuery] string? q, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return Unauthorized();
        }

        if (!permissions.Has(Permissions.MedicalRequestsAssign))
        {
            return await RefusedAsync(Permissions.MedicalRequestsAssign, cancellationToken);
        }

        return await assignable.FindAsync(id, RequestScopeViewer.From(userId, permissions), q, cancellationToken) is { } users ? Ok(users) : RequestNotFound();
    }

    /// <summary>
    /// Makes someone responsible for the request, or nobody (<c>assigneeUserId</c> null). Needs <c>medical-requests.assign</c>
    /// and the <c>Idempotency-Key</c> header. 409 <c>stale</c> when someone else assigned it meanwhile, <c>request-closed</c>.
    /// </summary>
    [HttpPut("{id:int}/assignee")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TrackingChange>> Assign(
        int id,
        AssignInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(id, "assignment", await commands.AssignAsync(id, input ?? new AssignInput(null, null, null), idempotencyKey, cancellationToken), cancellationToken);

    /// <summary>
    /// Queues a reminder to the crew member: <c>appointment</c>, <c>documents</c> or <c>contact-us</c>. Needs
    /// <c>medical-requests.send-crew-reminder</c>, <c>medical-requests.view-communication</c> and the <c>Idempotency-Key</c>
    /// header. 409 <c>reminder-limit</c> within 24 hours of the last one, <c>request-closed</c>, <c>template-not-applicable</c>.
    /// </summary>
    [HttpPost("{id:int}/reminders/crew")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TrackingChange>> RemindCrew(
        int id,
        CrewReminderInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(id, "crew reminder", await commands.RemindCrewAsync(id, input ?? new CrewReminderInput(null, null), idempotencyKey, cancellationToken), cancellationToken);

    /// <summary>
    /// Links the request to another one the user can open: <c>Related</c>, <c>FollowUp</c>, <c>Duplicate</c> or <c>Replaces</c>.
    /// Needs <c>medical-requests.link</c> and the <c>Idempotency-Key</c> header. 409 <c>already-linked</c>.
    /// </summary>
    [HttpPost("{id:int}/links")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<TrackingChange>> Link(
        int id,
        LinkInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(id, "link", await commands.LinkAsync(id, input ?? new LinkInput(null, null), idempotencyKey, cancellationToken), cancellationToken);

    /// <summary>Removes a link, on both requests. Needs <c>medical-requests.link</c> and the <c>Idempotency-Key</c> header.</summary>
    [HttpDelete("{id:int}/links/{linkId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<TrackingChange>> Unlink(
        int id,
        int linkId,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(id, "link removal", await commands.UnlinkAsync(id, linkId, idempotencyKey, cancellationToken), cancellationToken);

    // ---- Answers ----

    /// <summary>
    /// "tracking, team, in-progress, page 1, searched: 3 requests" or "tracking, all, grouped, page 1: 3 groups"; never the
    /// text searched for. The scope and the filter were checked against the known names.
    /// </summary>
    public static string ListDetail(string scope, string? filter, bool grouped, int page, bool searched, int count)
    {
        var noun = grouped ? count == 1 ? "group" : "groups" : count == 1 ? "request" : "requests";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"tracking, {scope.Trim().ToLowerInvariant()}{(string.IsNullOrWhiteSpace(filter) ? "" : ", " + filter.Trim().ToLowerInvariant())}{(grouped ? ", grouped" : "")}, page {page}{(searched ? ", searched" : "")}: {count} {noun}");
    }

    private Task RecordRequestAsync(string accessEvent, int id, int crewId, string what, CancellationToken cancellationToken) => accessLog.RecordAsync(
        new AccessEntry(
            accessEvent,
            SubjectType: SubjectTypes.CrewMember,
            SubjectIds: [crewId],
            Detail: string.Create(CultureInfo.InvariantCulture, $"request {id}: {what}")),
        cancellationToken);

    /// <summary>A view, unless this user viewed the request in the last 30 minutes.</summary>
    private async Task RecordViewOnceAsync(int id, int crewId, string what, CancellationToken cancellationToken)
    {
        if (!await viewHistory.ViewedRecentlyAsync(id, RequestDetailController.ViewAuditWindow, cancellationToken))
        {
            await RecordRequestAsync(AccessEvents.MedicalRequestViewed, id, crewId, what, cancellationToken);
        }
    }

    /// <summary>Audit rows were shown: logged as the Audit Trail tab, with the visit's journal row once.</summary>
    private async Task RecordAuditViewAsync(int id, CancellationToken cancellationToken)
    {
        var journal = await auditTrail.ViewEventAsync(id, RequestEventCodes.AccessAuditViewed, cancellationToken);
        await accessLog.RecordAsync(
            new AccessEntry(AccessEvents.AuditViewed, Detail: string.Create(CultureInfo.InvariantCulture, $"request {id}: audit trail"), Journal: journal),
            cancellationToken);
    }

    /// <summary>Fail closed: nothing is returned without a record of whose names were shown.</summary>
    private Task RecordListAsync(string detail, IEnumerable<int> crewIds, CancellationToken cancellationToken)
    {
        var shown = crewIds.Distinct().Order().ToList();
        return accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.RequestsListed,
                SubjectType: shown.Count > 0 ? SubjectTypes.CrewMember : null,
                SubjectIds: shown.Count > 0 ? shown : null,
                Detail: detail),
            cancellationToken);
    }

    private async Task<ActionResult> NoViewAsync(IReadOnlyDictionary<string, string[]>? errors, string? missingPermission, CancellationToken cancellationToken) =>
        errors is not null ? Validation(errors)
        : missingPermission is not null ? await RefusedAsync(missingPermission, cancellationToken)
        : Unauthorized();

    private async Task<ActionResult<TrackingChange>> AnswerAsync(int requestId, string command, TrackingResult result, CancellationToken cancellationToken)
    {
        switch (result.Outcome)
        {
            case TrackingOutcome.Replayed:
                Response.Headers[SubmissionController.ReplayedHeader] = "true";
                goto case TrackingOutcome.Done;
            case TrackingOutcome.Done:
                return Ok(new TrackingChange(result.Id, result.NextReminderAt, result.LooksClinical));
            case TrackingOutcome.Invalid:
                return Validation(result.Errors!);
            case TrackingOutcome.NotFound:
                return RequestNotFound();
            case TrackingOutcome.Refused when result.MissingPermission is { } missing:
                return await RefusedAsync(missing, cancellationToken);
            case TrackingOutcome.Refused:
                return Unauthorized();
            case TrackingOutcome.Conflict:
                if (ClosedRequestRefusals.EntryFor(requestId, command, result.Code) is { } closed)
                {
                    await TryRecordAsync(closed, "a refused change to a closed request", cancellationToken);
                }

                var (title, detail) = Conflicts.GetValueOrDefault(result.Code ?? "", ("Conflict", "This can't be done now. Reload and try again."));
                var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, StatusCodes.Status409Conflict, title, detail: detail);
                problem.Extensions["code"] = result.Code;
                if (result.NextReminderAt is { } next)
                {
                    problem.Extensions["nextReminderAt"] = next;
                }

                return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict, ContentTypes = { "application/problem+json" } };
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

    private static readonly Dictionary<string, (string Title, string Detail)> Conflicts = new(StringComparer.Ordinal)
    {
        [TrackingCodes.Stale] = ("Changed meanwhile", "Someone else changed who is responsible. Reload and try again."),
        [TrackingCodes.RequestClosed] = ("Request closed", "This request is closed, so this can't be done."),
        [TrackingCodes.ReminderLimit] = ("Already reminded", "A reminder was sent for this request in the last 24 hours."),
        [TrackingCodes.TemplateNotApplicable] = ("Not needed now", "This reminder doesn't fit the request as it is now."),
        [TrackingCodes.AlreadyLinked] = ("Already linked", "These two requests are already linked."),
    };

    /// <summary>A missing permission, logged with the route and the permission but not the request.</summary>
    private async Task<ObjectResult> RefusedAsync(string missingPermission, CancellationToken cancellationToken)
    {
        await TryRecordAsync(
            new AccessEntry(
                AccessEvents.AccessDenied,
                Detail: string.Create(CultureInfo.InvariantCulture, $"{HttpContext.Request.Method} {Route()}: needs {missingPermission}")),
            "a refused tracking request",
            cancellationToken);
        return Problem(title: "Forbidden", detail: "You don't have permission to do this.", statusCode: StatusCodes.Status403Forbidden);
    }

    /// <summary>The answer is already decided; failing to log must not turn it into a 500. Logged without the detail.</summary>
    private async Task TryRecordAsync(AccessEntry entry, string what, CancellationToken cancellationToken)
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

    private string Route() => (HttpContext.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? HttpContext.Request.Path.Value ?? string.Empty;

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

    private ObjectResult RequestNotFound() =>
        Problem(title: "Request not found", detail: "This request is not available.", statusCode: StatusCodes.Status404NotFound);
}
