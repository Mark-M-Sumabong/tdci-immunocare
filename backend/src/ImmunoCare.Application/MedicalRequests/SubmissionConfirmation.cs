using System.Text.Json.Serialization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>"What's Next?": what comes next for the request (section 14.13; approval first since medical-request-detail.md, decision 1). Keys; the texts are the browser's.</summary>
public static class WhatsNextItems
{
    public static readonly IReadOnlyList<string> All = ["approval", "clinic-schedule-confirmation", "results-and-evaluation", "fit-to-work-clearance"];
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

/// <summary>Builds a request's Next Steps timeline (Step 5) from <see cref="RequestWorkflow"/>: the same six milestones as the request detail page.</summary>
public static class RequestTimeline
{
    /// <param name="stage">The request's current status.</param>
    /// <param name="submittedAt">
    /// <c>RequestedAt</c>: the "created" time for requests that predate the status history (demo data).
    /// </param>
    public static IReadOnlyList<TimelineItem> Build(MedicalRequestStage stage, DateTimeOffset? submittedAt, IReadOnlyList<StatusChangeView> history) =>
        RequestWorkflow.Build(stage, submittedAt, history)
            .Select(m => new TimelineItem(
                m.Key,
                m.State switch
                {
                    MilestoneState.Completed => TimelineState.Completed,
                    MilestoneState.Current => TimelineState.Current,
                    _ => TimelineState.Upcoming,
                },
                m.ActualAt))
            .ToList();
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
