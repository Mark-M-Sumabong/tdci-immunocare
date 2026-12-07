using System.Text.Json.Serialization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>A milestone of a request's Next Steps timeline: completed once the request has reached <see cref="ReachedAt"/>.</summary>
/// <param name="Key">The browser's text key, e.g. <c>clinic-confirmation</c>. Never rename one.</param>
public sealed record RequestMilestone(string Key, MedicalRequestStage ReachedAt);

/// <summary>
/// The Next Steps milestones (section 14.13), in order. Static config shared by the confirmation page and, later,
/// the request detail page; the texts are the browser's, by key.
/// </summary>
public static class RequestMilestones
{
    public const string Submitted = "submitted";
    public const string ClinicConfirmation = "clinic-confirmation";
    public const string MedicalProcedure = "medical-procedure";
    public const string ResultsClearance = "results-clearance";
    public const string Completion = "completion";

    public static readonly IReadOnlyList<RequestMilestone> All =
    [
        new(Submitted, MedicalRequestStage.Requested),
        new(ClinicConfirmation, MedicalRequestStage.Scheduled),
        new(MedicalProcedure, MedicalRequestStage.InProgress),
        new(ResultsClearance, MedicalRequestStage.ForReview),
        new(Completion, MedicalRequestStage.Completed),
    ];

    /// <summary>The order of the stages past Draft; Draft and Cancelled have no place in it.</summary>
    private static readonly MedicalRequestStage[] Progress =
    [
        MedicalRequestStage.Requested,
        MedicalRequestStage.Scheduled,
        MedicalRequestStage.InProgress,
        MedicalRequestStage.ForReview,
        MedicalRequestStage.Completed,
    ];

    /// <summary>The stage's place in <see cref="Progress"/>; -1 for Draft and Cancelled.</summary>
    public static int Rank(MedicalRequestStage stage) => Array.IndexOf(Progress, stage);
}

/// <summary>"What's Next?": what the requester will be notified about (section 14.13). Keys; the texts are the browser's.</summary>
public static class WhatsNextItems
{
    public static readonly IReadOnlyList<string> All = ["clinic-schedule-confirmation", "results-and-evaluation", "fit-to-work-clearance"];
}

[JsonConverter(typeof(JsonStringEnumConverter<TimelineState>))]
public enum TimelineState
{
    [JsonStringEnumMemberName("completed")]
    Completed,

    [JsonStringEnumMemberName("current")]
    Current,

    [JsonStringEnumMemberName("upcoming")]
    Upcoming,
}

/// <param name="At">When the milestone was reached; null until then.</param>
public sealed record TimelineItem(string Key, TimelineState State, DateTimeOffset? At);

/// <summary>One stored status transition, as the timeline reads it.</summary>
public sealed record StatusChangeView(MedicalRequestStage? FromStatus, MedicalRequestStage ToStatus, DateTimeOffset ChangedAt);

/// <summary>Builds a request's Next Steps timeline from its status history and <see cref="RequestMilestones"/>.</summary>
public static class RequestTimeline
{
    /// <param name="stage">The request's current status.</param>
    /// <param name="submittedAt">
    /// <c>RequestedAt</c>: the "submitted" time for requests that predate the status history (demo data).
    /// </param>
    public static IReadOnlyList<TimelineItem> Build(MedicalRequestStage stage, DateTimeOffset? submittedAt, IReadOnlyList<StatusChangeView> history)
    {
        // The furthest stage the request has reached: its own, or one in its history (a cancelled request keeps
        // the milestones it completed before it was cancelled).
        var reached = history.Select(h => RequestMilestones.Rank(h.ToStatus)).Append(RequestMilestones.Rank(stage)).Max();
        var hasCurrent = stage != MedicalRequestStage.Cancelled && stage != MedicalRequestStage.Draft;

        var items = new List<TimelineItem>(RequestMilestones.All.Count);
        var currentGiven = false;
        foreach (var milestone in RequestMilestones.All)
        {
            var rank = RequestMilestones.Rank(milestone.ReachedAt);
            if (rank <= reached)
            {
                var at = history.Where(h => h.ToStatus == milestone.ReachedAt).Select(h => (DateTimeOffset?)h.ChangedAt).Min()
                    ?? (milestone.ReachedAt == MedicalRequestStage.Requested ? submittedAt : null);
                items.Add(new TimelineItem(milestone.Key, TimelineState.Completed, at));
            }
            else if (hasCurrent && !currentGiven)
            {
                items.Add(new TimelineItem(milestone.Key, TimelineState.Current, null));
                currentGiven = true;
            }
            else
            {
                items.Add(new TimelineItem(milestone.Key, TimelineState.Upcoming, null));
            }
        }

        return items;
    }
}

/// <summary>The appointment on the clinic's clock (section 12.5).</summary>
/// <param name="StartTime"><c>HH:mm</c>.</param>
public sealed record AppointmentView(DateOnly Date, string StartTime, string TimeZoneId);

public sealed record CoverageView(
    [property: JsonConverter(typeof(JsonStringEnumConverter<CoverageType>))] CoverageType Type,
    int? CompanySharePercent);

/// <summary>What the store reads for the confirmation page: the caller's own request past Draft.</summary>
public sealed record ConfirmationData(
    int Id,
    string? SubmissionNumber,
    string DraftNumber,
    MedicalRequestStage Stage,
    DateTimeOffset? SubmittedAt,
    CrewReference CrewMember,
    NamedReference Purpose,
    IReadOnlyList<NamedReference> Services,
    NamedReference? Package,
    ClinicReference? Clinic,
    DateOnly? AppointmentDate,
    TimeOnly? AppointmentStartTime,
    string? AppointmentTimeZoneId,
    CoverageType? CoverageType,
    int? CompanySharePercent,
    string? ReadinessSnapshot,
    IReadOnlyList<StatusChangeView> History);

/// <summary>GET .../medical-requests/{id}/confirmation (section 14.12).</summary>
/// <param name="RequestNumber">The final <c>IMC-REQ-…</c> number (the draft number for a request without one).</param>
/// <param name="WhatsNext">Keys of <see cref="WhatsNextItems"/>.</param>
public sealed record SubmissionConfirmationView(
    int Id,
    string RequestNumber,
    string DraftNumber,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    DateTimeOffset? SubmittedAt,
    CrewReference CrewMember,
    NamedReference Purpose,
    IReadOnlyList<NamedReference> Services,
    NamedReference? Package,
    ClinicReference? Clinic,
    AppointmentView? Appointment,
    CoverageView? Coverage,
    IReadOnlyList<TimelineItem> Timeline,
    SubmissionReadinessSnapshot? Readiness,
    IReadOnlyList<string> WhatsNext)
{
    public static SubmissionConfirmationView From(ConfirmationData data) => new(
        data.Id,
        data.SubmissionNumber ?? data.DraftNumber,
        data.DraftNumber,
        data.Stage,
        data.SubmittedAt,
        data.CrewMember,
        data.Purpose,
        data.Services,
        data.Package,
        data.Clinic,
        data is { AppointmentDate: { } date, AppointmentStartTime: { } time, AppointmentTimeZoneId: { } zone }
            ? new AppointmentView(date, ClinicScheduleFormats.FormatTime(time), zone)
            : null,
        data.CoverageType is { } coverage ? new CoverageView(coverage, data.CompanySharePercent) : null,
        RequestTimeline.Build(data.Stage, data.SubmittedAt, data.History),
        SubmissionReadinessSnapshot.FromJson(data.ReadinessSnapshot),
        WhatsNextItems.All);
}

/// <summary>Reads the confirmation data (Infrastructure); limited to the caller's own requests past Draft.</summary>
public interface ISubmissionConfirmationStore
{
    /// <summary>Null for a draft, or a request that isn't the caller's own.</summary>
    Task<ConfirmationData?> GetAsync(int requestId, CancellationToken cancellationToken);
}

/// <summary>GET .../{id}/confirmation. Implemented by <see cref="SubmissionConfirmationService"/>.</summary>
public interface ISubmissionConfirmations
{
    Task<SubmissionConfirmationView?> GetAsync(int requestId, CancellationToken cancellationToken);
}

public sealed class SubmissionConfirmationService(ISubmissionConfirmationStore store) : ISubmissionConfirmations
{
    public async Task<SubmissionConfirmationView?> GetAsync(int requestId, CancellationToken cancellationToken) =>
        await store.GetAsync(requestId, cancellationToken) is { } data ? SubmissionConfirmationView.From(data) : null;
}
