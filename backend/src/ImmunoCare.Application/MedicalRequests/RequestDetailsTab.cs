using System.Text.Json.Serialization;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// The Request Details tab (medical-request-details-tab.md): GET /{id}/request-details. The page's own read
// (RequestDetailData) plus a few extras, built into seven panels. No result, restriction, clearance or procedure status
// is in it; documents are metadata only.

/// <summary>What the tab needs beyond the page's own read (section 3.1). Call only for a request the store returned.</summary>
/// <param name="Company">The client's name (Q4).</param>
/// <param name="Remarks">The request's remarks (Q2); null when empty.</param>
/// <param name="DeploymentPosition">The position on the request's deployment (Q3); null without one.</param>
/// <param name="DeploymentStatus">The deployment's status; null without one.</param>
/// <param name="PackageComponents">The package's inclusions without deliverables, in order (Q5); empty without a package.</param>
public sealed record RequestDetailsExtras(
    string Company,
    string? Remarks,
    string? DeploymentPosition,
    DeploymentStatus? DeploymentStatus,
    IReadOnlyList<RequestComponentView> PackageComponents);

/// <summary>A required component: its name and whether it is done only when required (Q5). Never a status.</summary>
public sealed record RequestComponentView(string Name, bool Conditional);

/// <summary>Where the components come from (Q5).</summary>
public static class RequestComponentSources
{
    public const string Package = "package";
    public const string Procedures = "procedures";
    public const string None = "none";
}

/// <summary>The scheduling panel's callout (section 3.1).</summary>
public static class SchedulingCalloutKeys
{
    public const string AwaitingConfirmation = "awaiting-confirmation";
    public const string Confirmed = "confirmed";
    public const string Closed = "closed";
}

public sealed record RequestProfileView(
    string RequestNumber,
    RequestTypeView RequestType,
    IReadOnlyList<string> Services,
    string Purpose,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    DateTimeOffset? RequestedAt,
    string RequestedBy,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestPriority>))] MedicalRequestPriority Priority,
    TargetCompletionView TargetCompletion,
    SlaStatus SlaStatus);

public sealed record CrewDeploymentView(
    string VesselName,
    DateOnly JoiningDate,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DeploymentStatus>))] DeploymentStatus? Status);

/// <param name="Employment"><c>Active</c> or <c>Inactive</c>.</param>
public sealed record CrewEmploymentView(
    string DisplayName,
    string EmployeeNumber,
    string Position,
    string Company,
    string Employment,
    CrewDeploymentView? Deployment);

/// <param name="ExaminationType">The package's name, or the purpose without a package.</param>
/// <param name="ComponentsSource">One of <see cref="RequestComponentSources"/>.</param>
public sealed record MedicalRequirementView(
    string ExaminationType,
    IReadOnlyList<string> Services,
    IReadOnlyList<RequestComponentView> Components,
    string ComponentsSource);

/// <param name="ReferenceNumber">Only for <c>confirmed</c>.</param>
/// <param name="ConfirmedAt">Only for <c>confirmed</c>.</param>
public sealed record SchedulingCalloutView(
    string Key,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReferenceNumber = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTimeOffset? ConfirmedAt = null);

/// <param name="StartTime"><c>HH:mm</c> on the clinic's clock.</param>
public sealed record SchedulingPreferenceView(
    ClinicSummaryView? Clinic,
    DateOnly? Date,
    string? StartTime,
    string? TimeZoneId,
    string? Remarks,
    SchedulingCalloutView Callout);

/// <summary>
/// A document attached at submission. A clinical one the viewer can't read keeps only its type and upload time, with
/// <paramref name="Restricted"/> true (M6).
/// </summary>
/// <param name="UploadedBy">The display name; null when restricted or when that user no longer exists.</param>
public sealed record SubmittedDocumentView(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Id,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FileName,
    string DocumentType,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ContentType,
    string? UploadedBy,
    DateTimeOffset UploadedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Restricted = false);

/// <param name="SubmittedBy">The display name; null when that user no longer exists.</param>
public sealed record SubmissionSummaryView(string? SubmittedBy, DateTimeOffset? SubmittedAt, int TotalDocuments);

/// <param name="CrewMemberId">For the access log only; not sent.</param>
public sealed record RequestDetailsTabView(
    RequestProfileView Profile,
    CrewEmploymentView Crew,
    MedicalRequirementView Requirement,
    SchedulingPreferenceView Scheduling,
    IReadOnlyList<SubmittedDocumentView> Documents,
    SubmissionSummaryView Submission,
    IReadOnlyList<OverviewTimelineItem> Timeline,
    NextActionView NextAction,
    [property: JsonIgnore] int CrewMemberId);

/// <summary>Builds the Request Details tab. Pure. The timeline and next action are the Overview's own (Q9).</summary>
public static class RequestDetailsTabBuilder
{
    /// <param name="shared">
    /// The Overview's facts: the request, the viewer, the calendar, the included documents, user names (history,
    /// submitter and uploaders), approver roles and the request's procedures.
    /// </param>
    public static RequestDetailsTabView Build(OverviewFacts shared, RequestDetailsExtras extras)
    {
        var data = shared.Data;
        var sla = RequestDetailBuilder.Sla(data, shared.Calendar, shared.Now);
        var documents = Documents(shared);
        return new RequestDetailsTabView(
            new RequestProfileView(
                data.SubmissionNumber ?? data.DraftNumber,
                new RequestTypeView(data.RequestType, data.RequestTypeOtherText),
                Services(data),
                data.Purpose.Name,
                data.Stage,
                data.RequestedAt,
                data.RequestingUnit,
                data.Priority,
                RequestDetailBuilder.Target(data, shared.Calendar),
                sla.Status),
            Crew(data, extras),
            Requirement(data, extras, shared.Procedures ?? []),
            Scheduling(data, extras),
            documents,
            new SubmissionSummaryView(Name(shared, data.SubmittedBy ?? data.CreatedBy), data.RequestedAt, documents.Count),
            RequestDetailBuilder.Timeline(data, shared.UserNames),
            OverviewBuilder.NextAction(shared),
            data.Crew.Id);
    }

    /// <summary>The users whose names the tab shows besides the Overview's: the submitter and the uploaders.</summary>
    public static IEnumerable<int> NamedUsers(RequestDetailData data, IReadOnlyList<RequestDocumentData> documents) =>
        documents.Where(d => d.Stage == DocumentStage.RequestCreation && d.UploadedBy is not null).Select(d => d.UploadedBy!.Value)
            .Concat((data.SubmittedBy ?? data.CreatedBy) is { } submitter ? [submitter] : []);

    private static List<string> Services(RequestDetailData data) => data.Services.Select(s => s.Name).ToList();

    private static CrewEmploymentView Crew(RequestDetailData data, RequestDetailsExtras extras)
    {
        var crew = data.Crew;
        return new CrewEmploymentView(
            $"{crew.FamilyName}, {crew.GivenName}",
            crew.EmployeeNumber,
            // Q3: the rank on the request's vessel when there is one.
            string.IsNullOrWhiteSpace(extras.DeploymentPosition) ? crew.Position : extras.DeploymentPosition,
            extras.Company,
            crew.IsActive ? "Active" : "Inactive",
            data.Deployment is { } deployment ? new CrewDeploymentView(deployment.VesselName, deployment.JoiningDate, extras.DeploymentStatus) : null);
    }

    /// <summary>Q5: the clinic's confirmed procedures once there are any, otherwise the package's inclusions.</summary>
    private static MedicalRequirementView Requirement(RequestDetailData data, RequestDetailsExtras extras, IReadOnlyList<ScheduledProcedureView> procedures)
    {
        var (components, source) = procedures.Count > 0
            ? (procedures.Select(p => new RequestComponentView(p.Name, p.Conditional)).ToList(), RequestComponentSources.Procedures)
            : extras.PackageComponents.Count > 0
                ? (extras.PackageComponents.ToList(), RequestComponentSources.Package)
                : ([], RequestComponentSources.None);
        return new MedicalRequirementView(data.Schedule?.PackageName ?? data.Purpose.Name, Services(data), components, source);
    }

    private static SchedulingPreferenceView Scheduling(RequestDetailData data, RequestDetailsExtras extras)
    {
        var schedule = data.Schedule;
        var callout = MedicalRequest.IsClosed(data.Stage)
            ? new SchedulingCalloutView(SchedulingCalloutKeys.Closed)
            : data.Confirmation is { } confirmation
                ? new SchedulingCalloutView(SchedulingCalloutKeys.Confirmed, confirmation.ReferenceNumber, confirmation.ConfirmedAt)
                : new SchedulingCalloutView(SchedulingCalloutKeys.AwaitingConfirmation);
        return new SchedulingPreferenceView(
            data.ClinicName is { } clinic ? new ClinicSummaryView(clinic, schedule?.ClinicAddress, schedule?.ClinicCity) : null,
            data.AppointmentDate,
            OverviewBuilder.StartTime(data),
            schedule?.TimeZoneId,
            string.IsNullOrWhiteSpace(extras.Remarks) ? null : extras.Remarks,
            callout);
    }

    /// <summary>Q6: the documents attached at submission; a clinical one the viewer can't read says only its type (M6).</summary>
    private static List<SubmittedDocumentView> Documents(OverviewFacts shared) => shared.Documents
        .Where(d => d.Stage == DocumentStage.RequestCreation)
        .Select(d => ClinicalAccess.CanRead(d.Sensitivity, shared.Viewer)
            ? new SubmittedDocumentView(d.Id, d.FileName, d.DocumentType, d.ContentType, Name(shared, d.UploadedBy), d.UploadedAt)
            : new SubmittedDocumentView(null, null, d.DocumentType, null, null, d.UploadedAt, Restricted: true))
        .ToList();

    private static string? Name(OverviewFacts shared, int? userId) =>
        userId is { } id && shared.UserNames.TryGetValue(id, out var name) ? name : null;
}
