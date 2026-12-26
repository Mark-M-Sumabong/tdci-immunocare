using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Tracking;

// The hub's side preview: GET /{id}/preview (medical-request-tracking.md, section 4.2). It has no data of its own: each tab
// is a shorter version of what the full page's services answer this viewer, so a preview never shows more than the page.

public enum RequestPreviewTab
{
    Tracking,
    Details,
    Documents,
    Results,
    History,
}

public static class RequestPreviewTabs
{
    public const string Message = "The tab must be tracking, details, documents, results or history.";

    /// <summary>The tab by its name; <c>tracking</c> when left out, null for any other name.</summary>
    public static RequestPreviewTab? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return RequestPreviewTab.Tracking;
        }

        foreach (var tab in Enum.GetValues<RequestPreviewTab>())
        {
            if (string.Equals(Name(tab), value.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return tab;
            }
        }

        return null;
    }

    public static string Name(RequestPreviewTab tab) => tab.ToString().ToLowerInvariant();
}

/// <summary>The section types the preview adds; the others are the full page's.</summary>
public static class RequestPreviewSectionTypes
{
    /// <summary>The Request Details tab's profile panel.</summary>
    public const string RequestInformation = "requestInformation";

    /// <summary>The Request Details tab's scheduling panel, without the remarks.</summary>
    public const string SchedulingPreference = "schedulingPreference";

    public const string DocumentStatusList = "documentStatusList";

    /// <summary>The latest rows of the Audit Trail tab.</summary>
    public const string ActivityLog = "activityLog";
}

/// <summary>What the viewer's permissions leave out of a tab.</summary>
public static class PreviewRestrictions
{
    public const string Outcome = "outcome";
    public const string AuditTrail = "audit-trail";
}

/// <param name="Clinic">Null without a clinic and an appointment.</param>
public sealed record RequestPreviewHeaderView(
    int Id,
    string RequestNumber,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    CrewSummaryView Crew,
    ServicePurposeView ServicePurpose,
    TrackingClinicView? Clinic);

/// <param name="Error">The section couldn't be built; the others are unaffected.</param>
public sealed record RequestPreviewSection(
    string Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object? Data,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Error = false);

/// <param name="Restricted">One of <see cref="PreviewRestrictions"/>; null when nothing is left out.</param>
/// <param name="ClinicalResultsRead">The answer holds per-test results or a restriction summary: logged every time. Not sent.</param>
/// <param name="ClinicalAttachmentIds">The clinical documents it names by type, in id order: logged every time. Not sent.</param>
/// <param name="AuditTrailRead">The answer holds audit rows: logged every time. Not sent.</param>
public sealed record RequestPreviewView(
    RequestPreviewHeaderView Header,
    string Tab,
    IReadOnlyList<RequestPreviewSection> Sections,
    string? Restricted)
{
    [JsonIgnore]
    public bool ClinicalResultsRead { get; init; }

    [JsonIgnore]
    public IReadOnlyList<int> ClinicalAttachmentIds { get; init; } = [];

    [JsonIgnore]
    public bool AuditTrailRead { get; init; }
}

/// <summary>One current document: where it belongs and how its review stands, never its file name.</summary>
/// <param name="Status">One of <see cref="DocumentBadges"/>.</param>
/// <param name="DocumentType">Left out when restricted, as is <paramref name="UploadedAt"/>.</param>
/// <param name="Restricted">A clinical or clearance document the viewer can't read: only its stage and status (decision 6).</param>
public sealed record DocumentStatusView(
    string Stage,
    string Status,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? DocumentType = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? UploadedAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Restricted = false);

public sealed record DocumentStatusListSection(IReadOnlyList<DocumentStatusView> Documents)
{
    /// <summary>The current documents by stage, then upload time, and the ids of the clinical ones the viewer reads in it.</summary>
    public static (DocumentStatusListSection Section, IReadOnlyList<int> ClinicalIds) Build(IReadOnlyList<ReviewDocumentData> documents, RequestViewerContext viewer)
    {
        var superseded = DocumentReviewRules.Superseded(documents);
        var current = documents
            .Where(d => !superseded.Contains(d.Id))
            .OrderBy(d => DocumentsTabBuilder.StageOrder(d.Stage)).ThenBy(d => d.UploadedAt).ThenBy(d => d.Id)
            .ToList();
        return (
            new DocumentStatusListSection([.. current.Select(d => ClinicalAccess.CanRead(d.Sensitivity, viewer)
                ? new DocumentStatusView(d.Stage, DocumentsTabBuilder.Badge(d, superseded: false), d.DocumentType, d.UploadedAt)
                : new DocumentStatusView(d.Stage, DocumentsTabBuilder.Badge(d, superseded: false), Restricted: true))]),
            [.. current.Where(d => d.Sensitivity != DocumentSensitivity.Standard && ClinicalAccess.CanRead(d.Sensitivity, viewer)).Select(d => d.Id).Order()]);
    }
}

/// <param name="HasMore">The Audit Trail tab has older rows.</param>
public sealed record ActivityLogSection(IReadOnlyList<AuditEventView> Items, bool HasMore);

public interface IRequestPreviews
{
    /// <summary>The preview's tab; null when the viewer can't open the request or it is a draft (404). A pure read: the API writes the access log.</summary>
    Task<RequestPreviewView?> GetAsync(int requestId, RequestPreviewTab tab, CancellationToken cancellationToken);
}

public sealed class RequestPreviewService(
    IRequestDetailStore requests,
    IRequestDetails details,
    IDocumentsTabStore documentsTab,
    IRequestAuditTrail auditTrail,
    ICurrentUser currentUser,
    ICurrentPermissions permissions) : IRequestPreviews
{
    /// <summary>How many audit rows History shows; the full tab has the rest.</summary>
    public const int HistoryRows = 10;

    private sealed record Content(IReadOnlyList<RequestPreviewSection> Sections, string? Restricted = null)
    {
        public bool ClinicalResultsRead { get; init; }

        public IReadOnlyList<int> ClinicalAttachmentIds { get; init; } = [];

        public bool AuditTrailRead { get; init; }
    }

    public async Task<RequestPreviewView?> GetAsync(int requestId, RequestPreviewTab tab, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return null;
        }

        var data = await requests.FindAsync(requestId, RequestScopeViewer.From(userId, permissions), cancellationToken);
        if (data is null || data.Stage == MedicalRequestStage.Draft)
        {
            return null;
        }

        var viewer = RequestDetailService.ViewerFor(data, userId, permissions);
        var content = tab switch
        {
            RequestPreviewTab.Tracking => await TrackingAsync(requestId, cancellationToken),
            RequestPreviewTab.Details => await DetailsAsync(requestId, cancellationToken),
            RequestPreviewTab.Documents => await DocumentsAsync(requestId, viewer, cancellationToken),
            RequestPreviewTab.Results => await ResultsAsync(requestId, cancellationToken),
            RequestPreviewTab.History => await HistoryAsync(requestId, viewer, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(tab), tab, null),
        };
        return content is null
            ? null
            : new RequestPreviewView(Header(data), RequestPreviewTabs.Name(tab), content.Sections, content.Restricted)
            {
                ClinicalResultsRead = content.ClinicalResultsRead,
                ClinicalAttachmentIds = content.ClinicalAttachmentIds,
                AuditTrailRead = content.AuditTrailRead,
            };
    }

    private static RequestPreviewHeaderView Header(RequestDetailData data) => new(
        data.Id,
        data.SubmissionNumber ?? data.DraftNumber,
        data.Stage,
        RequestDetailBuilder.Crew(data),
        new ServicePurposeView(data.Purpose.Name, [.. data.Services.Select(s => s.Name)]),
        data.ClinicName is null && data.AppointmentDate is null
            ? null
            : new TrackingClinicView(data.Schedule?.ClinicId, data.ClinicName, data.AppointmentDate, OverviewBuilder.StartTime(data)));

    /// <summary>What has happened, and the step the request is at: Process Tracking's rows that have a time.</summary>
    private async Task<Content?> TrackingAsync(int requestId, CancellationToken cancellationToken)
    {
        if (await details.GetProcessTrackingAsync(requestId, cancellationToken) is not { } tab)
        {
            return null;
        }

        var section = tab.Sections.Single(s => s.Type == ProcessTrackingSectionTypes.ProcessTrackingDetails);
        return new Content([new RequestPreviewSection(
            section.Type,
            section.Data is ProcessTrackingDetailsSection steps ? new ProcessTrackingDetailsSection([.. steps.Rows.Where(r => r.At is not null)]) : null,
            section.Error)]);
    }

    private async Task<Content?> DetailsAsync(int requestId, CancellationToken cancellationToken) =>
        await details.GetRequestDetailsAsync(requestId, cancellationToken) is { } tab
            ? new Content(
            [
                new RequestPreviewSection(RequestPreviewSectionTypes.RequestInformation, tab.Profile),
                new RequestPreviewSection(RequestPreviewSectionTypes.SchedulingPreference, tab.Scheduling with { Remarks = null }),
            ])
            : null;

    /// <summary>
    /// The current documents' status, and what is still missing. No file name, review text or action: those are on the
    /// Documents tab. Documents waiting for review or rejected are already in the first list.
    /// </summary>
    private async Task<Content?> DocumentsAsync(int requestId, RequestViewerContext viewer, CancellationToken cancellationToken)
    {
        if (await details.GetDocumentsAsync(requestId, history: false, cancellationToken) is not { } tab)
        {
            return null;
        }

        var (list, clinical) = DocumentStatusListSection.Build(await documentsTab.DocumentsAsync(requestId, cancellationToken), viewer);
        var missing = tab.Sections.Single(s => s.Type == DocumentsTabSectionTypes.MissingPendingDocuments);
        return new Content(
        [
            new RequestPreviewSection(RequestPreviewSectionTypes.DocumentStatusList, list),
            new RequestPreviewSection(
                missing.Type,
                missing.Data is MissingPendingDocumentsSection all
                    ? new MissingPendingDocumentsSection([.. all.Rows
                        .Where(r => r.Kind is MissingPendingKinds.Missing or MissingPendingKinds.ToBeConfirmed)
                        .Select(r => r with { Resolve = null })])
                    : null,
                missing.Error),
        ])
        {
            ClinicalAttachmentIds = clinical,
        };
    }

    /// <summary>
    /// The Overview's outcome and results cards, with its own rules (R3): the outcome with view-clearance or clinical
    /// access, the results only with clinical access. Empty until results are recorded.
    /// </summary>
    private async Task<Content?> ResultsAsync(int requestId, CancellationToken cancellationToken)
    {
        if (await details.GetOverviewAsync(requestId, cancellationToken) is not { } overview)
        {
            return null;
        }

        var sections = overview.Sections
            .Where(s => s.Type is OverviewSectionTypes.ResultsClearanceDetails or OverviewSectionTypes.ExaminationResults
                or OverviewSectionTypes.FinalDetails or OverviewSectionTypes.ExaminationSummary)
            .Select(s => new RequestPreviewSection(s.Type, s.Data is FinalDetailsView final ? final with { ClosingNote = null } : s.Data))
            .ToList();
        var outcomeHidden = sections.Any(s => s.Data is ResultsClearanceDetailsView { OutcomeRestricted: true } or FinalDetailsView { OutcomeRestricted: true });
        return new Content(sections, outcomeHidden ? PreviewRestrictions.Outcome : null) { ClinicalResultsRead = overview.ClinicalResultsRead };
    }

    /// <summary>The latest audit rows as this viewer may read them, or without view-audit-trail the status timeline everyone sees (decision 6).</summary>
    private async Task<Content?> HistoryAsync(int requestId, RequestViewerContext viewer, CancellationToken cancellationToken)
    {
        if (!viewer.CanViewAuditTrail)
        {
            return await details.GetOverviewAsync(requestId, cancellationToken) is { } overview
                ? new Content(
                    [.. overview.Sections.Where(s => s.Type == OverviewSectionTypes.RequestTimeline).Select(s => new RequestPreviewSection(s.Type, s.Data))],
                    PreviewRestrictions.AuditTrail)
                : null;
        }

        var outcome = await auditTrail.GetEventsAsync(requestId, new AuditListFilter(null, null, null, null, 1, HistoryRows), cancellationToken);
        return outcome?.Value is { } page
            ? new Content([new RequestPreviewSection(RequestPreviewSectionTypes.ActivityLog, new ActivityLogSection(page.Items, page.Total > HistoryRows))])
            {
                AuditTrailRead = true,
            }
            : null;
    }
}
