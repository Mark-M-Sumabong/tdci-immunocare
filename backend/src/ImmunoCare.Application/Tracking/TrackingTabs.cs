using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Tracking;

// Step 3 of the tracking flow, Full Details: GET /{id}/tabs/{tab}?context=tracking (medical-request-tracking.md, decision 6).
// The layouts say which sections a tab has; the sections are the detail page's own, as its services answer this viewer.

// ---- Layouts: (context, tab, status) ----

public enum RequestLayoutContext
{
    /// <summary>The detail page. Its own code decides; this only passes the answer on.</summary>
    Detail,

    /// <summary>Step 3 of the tracking flow.</summary>
    Tracking,
}

public static class TrackingTabNames
{
    public const string RequestDetails = "request-details";
    public const string MedicalProcedures = "medical-procedures";
    public const string DocumentsResults = "documents-results";
    public const string SlaPerformance = "sla-performance";
    public const string ActivityHistory = "activity-history";

    /// <summary>The tabs answered here. Notes &amp; Communication has its own endpoints.</summary>
    public static readonly IReadOnlyList<string> All = [RequestDetails, MedicalProcedures, DocumentsResults, SlaPerformance, ActivityHistory];
}

/// <summary>The section types only the tracking tabs have; the others are the detail page's and the preview's.</summary>
public static class TrackingSectionTypes
{
    public const string TrackingInsight = "trackingInsight";
    public const string LinkedRequests = "linkedRequests";
    public const string AssignmentHistory = "assignmentHistory";
}

/// <summary>Which sections a tab shows, in order, by context, tab and status (decision 6). The one place this is decided.</summary>
public static class RequestTabLayouts
{
    /// <summary>Null for a tab the context doesn't have, or one that isn't made of sections (the detail page's Request Details).</summary>
    public static IReadOnlyList<string>? For(RequestLayoutContext context, string tab, RequestDetailData data, RequestViewerContext viewer) =>
        context == RequestLayoutContext.Tracking ? Tracking(tab, data, viewer) : tab switch
        {
            RequestDetailTabs.Overview => OverviewLayouts.Sections[OverviewLayouts.For(data)],
            RequestDetailTabs.Documents => DocumentsTabSectionTypes.Default,
            RequestDetailTabs.Sla => SlaTabBuilder.Types(viewer),
            _ => null,
        };

    private static IReadOnlyList<string>? Tracking(string tab, RequestDetailData data, RequestViewerContext viewer)
    {
        var (clinic, procedures) = Cards(OverviewLayouts.For(data));
        IReadOnlyList<string> results = data.Results is null ? [] : [OverviewSectionTypes.ResultsClearanceDetails];
        return tab switch
        {
            TrackingTabNames.RequestDetails =>
            [
                RequestPreviewSectionTypes.RequestInformation, OverviewSectionTypes.RequestTimeline, RequestPreviewSectionTypes.DocumentStatusList,
                clinic, .. procedures, TrackingSectionTypes.TrackingInsight,
            ],
            TrackingTabNames.MedicalProcedures => [.. procedures, .. results],
            TrackingTabNames.DocumentsResults =>
            [
                DocumentsTabSectionTypes.RequiredDocumentsChecklist, DocumentsTabSectionTypes.UploadedDocuments,
                DocumentsTabSectionTypes.MissingPendingDocuments, .. results,
            ],
            // The company's figures stay on the full SLA tab.
            TrackingTabNames.SlaPerformance => SlaTabSectionTypes.Request,
            TrackingTabNames.ActivityHistory =>
            [
                ProcessTrackingSectionTypes.ProcessTrackingDetails, TrackingSectionTypes.LinkedRequests, TrackingSectionTypes.AssignmentHistory,
                viewer.CanViewAuditTrail ? RequestPreviewSectionTypes.ActivityLog : OverviewSectionTypes.RequestTimeline,
            ],
            _ => null,
        };
    }

    /// <summary>
    /// The clinic's and the procedures' card for the Overview's layout, which already falls back for older requests without
    /// a schedule, check-in or results record. No procedures card until the schedule is confirmed.
    /// </summary>
    private static (string Clinic, IReadOnlyList<string> Procedures) Cards(string layout) => layout switch
    {
        OverviewLayouts.Scheduled => (OverviewSectionTypes.ClinicScheduleDetails, [OverviewSectionTypes.ScheduledProcedures]),
        OverviewLayouts.InProgress => (OverviewSectionTypes.ClinicScheduleDetails, [OverviewSectionTypes.ExaminationProgress]),
        OverviewLayouts.ResultsClearance => (OverviewSectionTypes.ClinicScheduleDetails, [OverviewSectionTypes.ExaminationResults]),
        OverviewLayouts.FitToWorkFinal => (OverviewSectionTypes.ClinicScheduleDetails, [OverviewSectionTypes.ExaminationSummary]),
        _ => (OverviewSectionTypes.RequestedSchedule, []),
    };
}

// ---- What is answered ----

/// <param name="Layout">One of <see cref="OverviewLayouts"/>: the status, as the Overview reads it.</param>
/// <param name="AllowedActions">The Documents tab's own actions (<c>upload</c>); left out on the other tabs.</param>
/// <param name="Restricted">One of <see cref="PreviewRestrictions"/>; null when nothing is left out.</param>
public sealed record TrackingTabView(
    string Context,
    string Tab,
    string Layout,
    IReadOnlyList<RequestPreviewSection> Sections,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? AllowedActions,
    string? Restricted)
{
    /// <summary>For the access log only, as are the three below; not sent.</summary>
    [JsonIgnore]
    public int CrewMemberId { get; init; }

    /// <summary>Per-test results or a restriction summary: logged every time.</summary>
    [JsonIgnore]
    public bool ClinicalResultsRead { get; init; }

    /// <summary>The clinical documents it names, in id order: logged every time.</summary>
    [JsonIgnore]
    public IReadOnlyList<int> ClinicalAttachmentIds { get; init; } = [];

    /// <summary>Audit rows: logged every time.</summary>
    [JsonIgnore]
    public bool AuditTrailRead { get; init; }
}

public sealed record LinkedRequestsSection(IReadOnlyList<TrackingLinkView> Links);

/// <param name="Assignee">The display name; null when that user no longer exists, as for the other names.</param>
/// <param name="EndedAt">Null while they are responsible.</param>
/// <param name="Note">Only with <c>view-communication</c>: it is one colleague's words to another. Left out otherwise.</param>
public sealed record AssignmentHistoryRowView(
    string? Assignee,
    DateTimeOffset AssignedAt,
    string? AssignedBy,
    DateTimeOffset? EndedAt,
    string? EndedBy,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note);

public sealed record AssignmentHistorySection(IReadOnlyList<AssignmentHistoryRowView> Rows);

// ---- Insight - Request Analysis ----

/// <summary>A sentence as a text key with numbers, codes and step names only.</summary>
/// <param name="Source"><c>sla</c>: a key of the SLA tab's insights; <c>request</c>: one of <see cref="RequestAnalysisKeys"/>.</param>
/// <param name="Tone">One of <see cref="SlaInsightTones"/>.</param>
public sealed record RequestAnalysisItemView(string Source, string Key, string Tone, IReadOnlyDictionary<string, string> Params);

public sealed record TrackingInsightSection(IReadOnlyList<RequestAnalysisItemView> Items);

/// <summary>Besides these, every <see cref="RequestIssueCodes"/> that isn't about the SLA.</summary>
public static class RequestAnalysisKeys
{
    public const string ChangePending = "change-pending";
    public const string Progress = "progress";
    public const string AllStepsDone = "all-steps-done";
    public const string Ended = "ended";
    public const string NoIssues = "no-issues";
}

/// <summary>The rule-based analysis: what the page already shows this viewer, most urgent first. It says nothing of the outcome.</summary>
public static class RequestAnalysisRules
{
    public const string SlaSource = "sla";
    public const string RequestSource = "request";
    public const int MaxItems = 6;

    /// <summary>The rest are on the SLA tab.</summary>
    public const int SlaItems = 2;

    private static readonly string[] ByUrgency = [SlaInsightTones.Danger, SlaInsightTones.Warning, SlaInsightTones.Info, SlaInsightTones.Success];

    /// <param name="sla">The SLA tab's insights, most important first.</param>
    public static IReadOnlyList<RequestAnalysisItemView> Evaluate(RequestTrackingView view, IReadOnlyList<SlaInsightView> sla)
    {
        var items = sla.Take(SlaItems).Select(i => new RequestAnalysisItemView(SlaSource, i.Key, i.Tone, i.Params)).ToList();
        items.AddRange(view.Issues
            .Where(code => code is not (RequestIssueCodes.SlaBreached or RequestIssueCodes.SlaAtRisk))
            .Select(code => Item(code, SlaInsightTones.Warning)));
        if (view.Frame.PendingChange is { } change)
        {
            items.Add(Item(RequestAnalysisKeys.ChangePending, SlaInsightTones.Info, ("change", change.ToString())));
        }

        if (view is { Steps: { } steps, Progress: { } progress })
        {
            if (steps.FirstOrDefault(s => s.Status == ProcessStepStatus.Cancelled) is { } stopped)
            {
                items.Add(Item(RequestAnalysisKeys.Ended, SlaInsightTones.Info, ("step", stopped.Name)));
            }
            else if (steps.FirstOrDefault(s => s.Status == ProcessStepStatus.InProgress) is { } current)
            {
                items.Add(Item(
                    RequestAnalysisKeys.Progress, SlaInsightTones.Info,
                    ("completed", SlaInsightRules.Count(progress.Completed)), ("total", SlaInsightRules.Count(progress.Total)), ("step", current.Name)));
            }
            else if (progress.Completed == progress.Total)
            {
                items.Add(Item(RequestAnalysisKeys.AllStepsDone, SlaInsightTones.Success, ("total", SlaInsightRules.Count(progress.Total))));
            }
        }

        if (RequestActionPolicy.IsOpen(view.CurrentStatus.Status) && view.Issues.Count == 0)
        {
            items.Add(Item(RequestAnalysisKeys.NoIssues, SlaInsightTones.Success));
        }

        return [.. items.OrderBy(i => Array.IndexOf(ByUrgency, i.Tone)).Take(MaxItems)];
    }

    private static RequestAnalysisItemView Item(string key, string tone, params (string Name, string Value)[] values) =>
        new(RequestSource, key, tone, values.ToDictionary(v => v.Name, v => v.Value));
}

// ---- The service ----

public interface ITrackingTabs
{
    /// <summary>The tab; null for an unknown one, and when the viewer can't open the request or it is a draft (404). A pure read: the API writes the access log.</summary>
    Task<TrackingTabView?> GetAsync(int requestId, string tab, CancellationToken cancellationToken);
}

public sealed class TrackingTabService(
    IRequestDetailStore requests,
    IRequestDetails details,
    IRequestTrackingViews trackingViews,
    IRequestTrackingViewStore store,
    IRequestAuditTrail auditTrail,
    ICurrentUser currentUser,
    ICurrentPermissions permissions) : ITrackingTabs
{
    /// <summary>How many audit rows Activity &amp; History shows; the Audit Trail tab has the rest.</summary>
    public const int ActivityRows = 10;

    public const string Context = "tracking";

    public async Task<TrackingTabView?> GetAsync(int requestId, string tab, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId || !TrackingTabNames.All.Contains(tab))
        {
            return null;
        }

        var scope = RequestScopeViewer.From(userId, permissions);
        var data = await requests.FindAsync(requestId, scope, cancellationToken);
        if (data is null || data.Stage == MedicalRequestStage.Draft)
        {
            return null;
        }

        var viewer = RequestDetailService.ViewerFor(data, userId, permissions);
        var types = RequestTabLayouts.For(RequestLayoutContext.Tracking, tab, data, viewer)!;
        var built = new Dictionary<string, RequestPreviewSection>(StringComparer.Ordinal);
        void Add(string type, object? section, bool error = false) => built[type] = new RequestPreviewSection(type, section, error);

        // Each source is read once, and only for the sections it gives. One that no longer opens the request ends the answer.
        var clinicalResults = false;
        var clinicalDocuments = new SortedSet<int>();
        IReadOnlyList<string>? allowedActions = null;

        if (types.Any(OverviewSectionTypes.All.Contains))
        {
            // Chosen again from the request as that read finds it: its status may have changed meanwhile.
            var overview = await details.GetOverviewAsync(
                requestId,
                (now, by) => [.. RequestTabLayouts.For(RequestLayoutContext.Tracking, tab, now, by)!.Where(OverviewSectionTypes.All.Contains)],
                cancellationToken);
            if (overview is null)
            {
                return null;
            }

            overview.Sections.ToList().ForEach(s => Add(s.Type, s.Data));
            clinicalResults = overview.ClinicalResultsRead;
        }

        if (types.Any(DocumentsTabSectionTypes.Default.Contains))
        {
            if (await details.GetDocumentsAsync(requestId, history: false, cancellationToken) is not { } documents)
            {
                return null;
            }

            documents.Sections.Where(s => types.Contains(s.Type)).ToList().ForEach(s => Add(s.Type, s.Data, s.Error));
            clinicalDocuments.UnionWith(documents.ClinicalAttachmentIds);
            allowedActions = documents.AllowedActions;
        }

        if (types.Contains(ProcessTrackingSectionTypes.ProcessTrackingDetails))
        {
            if (await details.GetProcessTrackingAsync(requestId, cancellationToken) is not { } process)
            {
                return null;
            }

            process.Sections.Where(s => types.Contains(s.Type)).ToList().ForEach(s => Add(s.Type, s.Data, s.Error));
        }

        SlaTabView? sla = null;
        if (types.Any(t => t == TrackingSectionTypes.TrackingInsight || SlaTabSectionTypes.Request.Contains(t)))
        {
            sla = await details.GetSlaAsync(requestId, cancellationToken);
            if (sla is null)
            {
                return null;
            }

            sla.Sections.Where(s => types.Contains(s.Type)).ToList().ForEach(s => Add(s.Type, s.Data, s.Error));
        }

        if (types.Contains(RequestPreviewSectionTypes.RequestInformation))
        {
            if (await details.GetRequestDetailsAsync(requestId, cancellationToken) is not { } information
                || await trackingViews.GetAsync(requestId, cancellationToken) is not { } view)
            {
                return null;
            }

            Add(RequestPreviewSectionTypes.RequestInformation, information.Profile);
            Add(RequestPreviewSectionTypes.DocumentStatusList, new DocumentStatusListSection(view.Documents.Documents));
            clinicalDocuments.UnionWith(view.ClinicalAttachmentIds);
            var insights = sla?.Sections.Select(s => s.Data).OfType<SlaInsightsSection>().FirstOrDefault()?.Items ?? [];
            Add(TrackingSectionTypes.TrackingInsight, new TrackingInsightSection(RequestAnalysisRules.Evaluate(view, insights)));
        }

        if (types.Contains(TrackingSectionTypes.LinkedRequests))
        {
            Add(TrackingSectionTypes.LinkedRequests, new LinkedRequestsSection(await store.LinksAsync(requestId, scope, cancellationToken)));
            var assignments = await store.AssignmentsAsync(requestId, cancellationToken);
            Add(TrackingSectionTypes.AssignmentHistory, new AssignmentHistorySection(
                viewer.CanViewCommunication ? assignments : [.. assignments.Select(a => a with { Note = null })]));
        }

        var audit = types.Contains(RequestPreviewSectionTypes.ActivityLog);
        if (audit)
        {
            var outcome = await auditTrail.GetEventsAsync(
                requestId, new AuditListFilter(null, null, null, null, 1, ActivityRows, WithoutAccess: true), cancellationToken);
            if (outcome?.Value is not { } page)
            {
                return null;
            }

            Add(RequestPreviewSectionTypes.ActivityLog, new ActivityLogSection(page.Items, page.Total > ActivityRows));
        }

        return new TrackingTabView(
            Context,
            tab,
            OverviewLayouts.For(data),
            // A card the request has only just lost or gained waits for the next load.
            [.. types.Where(built.ContainsKey).Select(t => built[t])],
            allowedActions,
            tab == TrackingTabNames.ActivityHistory && !audit ? PreviewRestrictions.AuditTrail
                : built.Values.Any(s => s.Data is ResultsClearanceDetailsView { OutcomeRestricted: true }) ? PreviewRestrictions.Outcome : null)
        {
            CrewMemberId = data.Crew.Id,
            ClinicalResultsRead = clinicalResults,
            ClinicalAttachmentIds = [.. clinicalDocuments],
            AuditTrailRead = audit,
        };
    }
}
