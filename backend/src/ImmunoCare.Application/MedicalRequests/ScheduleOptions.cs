using System.Globalization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// GET /api/medical-requests/{id}/schedule-options?clinicId=&month= (medical-request-detail.md, section 10.3): what the
// Confirm Schedule and Reschedule dialogs need, in one read. The same availability as Step 3, from the request's point
// of view: its own booking isn't counted, days after its joining date are unavailable.

/// <summary>The schedule-options query's field keys.</summary>
public static class ScheduleOptionsFields
{
    public const string ClinicId = "clinicId";
    public const string Month = "month";
}

/// <summary>The appointment the request holds now.</summary>
/// <param name="AppointmentStartTime"><c>HH:mm</c> on the clinic's clock.</param>
public sealed record HeldSlotView(int ClinicId, DateOnly AppointmentDate, string AppointmentStartTime, string TimeZoneId);

/// <summary>The clinic whose calendar is shown.</summary>
public sealed record ScheduleOptionsClinicView(int Id, string Name, string City, string TimeZoneId);

/// <summary>A day of the month: its status as in Step 3, and its slots when it has any to choose from.</summary>
/// <param name="Status"><c>available</c>, <c>full</c>, <c>closed</c>, <c>past</c> or <c>unavailable</c>.</param>
/// <param name="Slots">Only for <c>available</c> and <c>full</c> days; empty otherwise.</param>
public sealed record ScheduleDayView(DateOnly Date, string Status, IReadOnlyList<SlotView> Slots);

/// <summary>A clinic the request may move to (reschedule only).</summary>
public sealed record ScheduleClinicOptionView(int Id, string Name, string City);

/// <summary>A reschedule reason of the client.</summary>
public sealed record RescheduleReasonView(string Code, string Name);

/// <summary>The dialogs' data.</summary>
/// <param name="Action"><c>confirm-schedule</c> (Approved) or <c>reschedule</c> (a confirmed schedule).</param>
/// <param name="Current">The slot the request holds; null for an older request without one.</param>
/// <param name="Clinics">Reschedule: every active, accredited clinic offering the request's services. Confirm: empty (only the time can change).</param>
/// <param name="Reasons">Reschedule: the client's active reasons. Confirm: empty.</param>
/// <param name="TargetCompletionDate">With the turnaround, joining date and minimum days before joining: the browser works out the Step 3 warnings, which don't block.</param>
public sealed record ScheduleOptionsView(
    int RequestId,
    string Action,
    HeldSlotView? Current,
    ScheduleOptionsClinicView Clinic,
    string Month,
    IReadOnlyList<ScheduleDayView> Days,
    IReadOnlyList<ScheduleClinicOptionView> Clinics,
    IReadOnlyList<RescheduleReasonView> Reasons,
    DateOnly TargetCompletionDate,
    int? TurnaroundWorkingDays,
    DateOnly? JoiningDate,
    int MinDaysBeforeJoining,
    int RescheduleCount,
    int MaxReschedules);

/// <summary>A request as the dialogs need it, read within the client and decision 8's visibility.</summary>
public sealed record ScheduleOptionsRequest(
    int Id,
    MedicalRequestStage Stage,
    bool ScheduleConfirmed,
    int? ClinicId,
    DateOnly? AppointmentDate,
    TimeOnly? AppointmentStartTime,
    string? TimeZoneId,
    IReadOnlyList<int> ServiceTypeIds,
    ScheduleWarningFacts WarningFacts,
    int RescheduleCount);

public enum ScheduleOptionsOutcome
{
    Found,

    /// <summary>Field errors (month, clinic).</summary>
    Invalid,

    NotFound,

    /// <summary>The viewer can't schedule (the API's filter normally answers first).</summary>
    Forbidden,

    /// <summary>Neither approved nor a confirmed schedule: 409 <c>not-schedulable</c>, with the current status.</summary>
    WrongStatus,
}

public sealed record ScheduleOptionsResult(
    ScheduleOptionsOutcome Outcome,
    ScheduleOptionsView? View = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? Code = null,
    MedicalRequestStage? Status = null);

/// <summary>The dialogs' reads (Infrastructure). Clinics and bookings come from <see cref="IClinicScheduleStore"/>.</summary>
public interface IScheduleOptionsStore
{
    /// <summary>Null when the request doesn't exist in the client, is a draft, or the viewer can't open it (decision 8).</summary>
    Task<ScheduleOptionsRequest?> GetRequestAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken);

    /// <summary>The client's active reschedule reasons, in their order.</summary>
    Task<IReadOnlyList<RescheduleReasonView>> ListReasonsAsync(CancellationToken cancellationToken);
}

public interface IScheduleOptions
{
    /// <param name="clinicId">Null: the request's clinic.</param>
    /// <param name="month"><c>yyyy-MM</c>; null: the month of the request's appointment, else the current month.</param>
    Task<ScheduleOptionsResult> GetAsync(int requestId, int? clinicId, string? month, CancellationToken cancellationToken);

    /// <summary>
    /// The same for a reschedule request, which can also move an appointment the clinic hasn't confirmed. The caller has
    /// already checked that the user may open the request and ask for one, and its status.
    /// </summary>
    Task<ScheduleOptionsResult> ForRescheduleAsync(int requestId, int? clinicId, string? month, CancellationToken cancellationToken);
}

public sealed class ScheduleOptionsService(
    IScheduleOptionsStore store,
    IClinicScheduleStore clinics,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    SchedulingSettings settings,
    ClinicScheduleSettings scheduleSettings,
    TimeProvider clock) : IScheduleOptions
{
    public const string NotSchedulable = "not-schedulable";
    public const string ConfirmAction = "confirm-schedule";
    public const string RescheduleAction = "reschedule";
    public const string EnterValidMonth = "Enter a valid month.";
    public const string OnlyTimeChanges = "Only the time can change until the schedule is confirmed.";
    public const string NoClinic = "This request has no clinic. Choose one.";

    private const int MinYear = 2000;
    private const int MaxYear = 2100;

    public async Task<ScheduleOptionsResult> GetAsync(int requestId, int? clinicId, string? month, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return new ScheduleOptionsResult(ScheduleOptionsOutcome.NotFound);
        }

        if (!permissions.Has(Permissions.MedicalRequestsSchedule))
        {
            return new ScheduleOptionsResult(ScheduleOptionsOutcome.Forbidden);
        }

        return await LoadAsync(
            requestId, clinicId, month,
            () => store.GetRequestAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken),
            forRequest: false, cancellationToken);
    }

    public Task<ScheduleOptionsResult> ForRescheduleAsync(int requestId, int? clinicId, string? month, CancellationToken cancellationToken) =>
        currentUser.UserId is { } userId
            ? LoadAsync(
                requestId, clinicId, month, () => store.GetRequestAsync(requestId, userId, viewerCanApprove: true, cancellationToken), forRequest: true, cancellationToken)
            : Task.FromResult(new ScheduleOptionsResult(ScheduleOptionsOutcome.NotFound));

    /// <param name="forRequest">For a reschedule request: an Approved request's appointment can move to another clinic too.</param>
    private async Task<ScheduleOptionsResult> LoadAsync(
        int requestId, int? clinicId, string? month, Func<Task<ScheduleOptionsRequest?>> load, bool forRequest, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        DateOnly? firstOfMonth = null;
        if (month is not null)
        {
            firstOfMonth = ClinicScheduleFormats.ParseMonth(month);
            if (firstOfMonth is not { } parsed || parsed.Year < MinYear || parsed.Year > MaxYear)
            {
                errors.Add(ScheduleOptionsFields.Month, EnterValidMonth);
            }
        }

        if (clinicId is <= 0)
        {
            errors.Add(ScheduleOptionsFields.ClinicId, ClinicScheduleValidator.ClinicUnavailable);
        }

        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        var request = await load();
        if (request is null)
        {
            return new ScheduleOptionsResult(ScheduleOptionsOutcome.NotFound);
        }

        var rescheduling = request is { Stage: MedicalRequestStage.Scheduled, ScheduleConfirmed: true }
            || (forRequest && request.Stage == MedicalRequestStage.Approved);
        if (request.Stage != MedicalRequestStage.Approved && !rescheduling)
        {
            return new ScheduleOptionsResult(ScheduleOptionsOutcome.WrongStatus, Code: NotSchedulable, Status: request.Stage);
        }

        var targetClinicId = clinicId ?? request.ClinicId;
        if (targetClinicId is not { } chosenId)
        {
            errors.Add(ScheduleOptionsFields.ClinicId, NoClinic);
            return Invalid(errors);
        }

        // At confirmation only the time can change (S3); another clinic is a reschedule (S5).
        if (!rescheduling && request.ClinicId is { } heldClinic && chosenId != heldClinic)
        {
            errors.Add(ScheduleOptionsFields.ClinicId, OnlyTimeChanges);
            return Invalid(errors);
        }

        var clinic = await clinics.GetClinicAsync(chosenId, cancellationToken);
        var isHeldClinic = chosenId == request.ClinicId;
        if (clinic is null || (!isHeldClinic && !clinic.IsOffered))
        {
            errors.Add(ScheduleOptionsFields.ClinicId, ClinicScheduleValidator.ClinicUnavailable);
            return Invalid(errors);
        }

        if (!isHeldClinic && !Clinic.OffersAll(clinic.ServiceTypeIds, request.ServiceTypeIds))
        {
            errors.Add(ScheduleOptionsFields.ClinicId, ClinicScheduleValidator.ClinicMissingServices);
            return Invalid(errors);
        }

        var now = LocalNow.In(clinic.Calendar.TimeZoneId, clock.GetUtcNow());
        var first = firstOfMonth ?? FirstOfMonth(request.ClinicId == chosenId ? request.AppointmentDate : null, now.Today);
        var last = first.AddMonths(1).AddDays(-1);
        var joiningDate = request.WarningFacts.JoiningDate;

        // The request's own booking isn't counted: moving within its slot's capacity is always possible.
        var bookings = await clinics.CountBookingsAsync([clinic.Id], first, last, request.Id, cancellationToken);
        var days = ClinicAvailabilityCalculator.Month(clinic.Id, clinic.Calendar, first, bookings, now, joiningDate)
            .Select(d => new ScheduleDayView(
                d.Date,
                ClinicAvailabilityCalculator.Name(d.Status),
                d.Status is DayStatus.Available or DayStatus.Full
                    ? ClinicAvailabilityCalculator.Slots(clinic.Id, clinic.Calendar, d.Date, bookings, now)
                        .Select(s => new SlotView(ClinicScheduleFormats.FormatTime(s.StartTime), ClinicAvailabilityCalculator.Name(s.Status)))
                        .ToList()
                    : []))
            .ToList();

        IReadOnlyList<ScheduleClinicOptionView> clinicOptions = [];
        IReadOnlyList<RescheduleReasonView> reasons = [];
        if (rescheduling)
        {
            clinicOptions = (await clinics.ListOfferedClinicsAsync(request.ServiceTypeIds, cancellationToken))
                .Select(c => new ScheduleClinicOptionView(c.Id, c.Name, c.City))
                .ToList();
            reasons = await store.ListReasonsAsync(cancellationToken);
        }

        var current = request is { ClinicId: { } held, AppointmentDate: { } date, AppointmentStartTime: { } time, TimeZoneId: { } zone }
            ? new HeldSlotView(held, date, ClinicScheduleFormats.FormatTime(time), zone)
            : null;
        return new ScheduleOptionsResult(
            ScheduleOptionsOutcome.Found,
            new ScheduleOptionsView(
                request.Id,
                rescheduling ? RescheduleAction : ConfirmAction,
                current,
                new ScheduleOptionsClinicView(clinic.Id, clinic.Name, clinic.City, clinic.Calendar.TimeZoneId),
                first.ToString(ClinicScheduleFormats.Month, CultureInfo.InvariantCulture),
                days,
                clinicOptions,
                reasons,
                request.WarningFacts.TargetCompletionDate,
                request.WarningFacts.TurnaroundWorkingDays,
                joiningDate,
                scheduleSettings.MinDaysBeforeJoining,
                request.RescheduleCount,
                settings.MaxReschedules));
    }

    /// <summary>The held appointment's month when it hasn't passed, else the clinic's current month.</summary>
    private static DateOnly FirstOfMonth(DateOnly? appointmentDate, DateOnly today)
    {
        var date = appointmentDate is { } held && held >= today ? held : today;
        return new DateOnly(date.Year, date.Month, 1);
    }

    private static ScheduleOptionsResult Invalid(FieldErrors errors) =>
        new(ScheduleOptionsOutcome.Invalid, Errors: errors.ToDictionary());
}
