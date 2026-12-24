using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Approvals;

/// <summary>A reschedule's database work (Infrastructure), for the session's client and in the change request's unit of work.</summary>
public interface IRequestRescheduleStore
{
    /// <summary>The request as it stands; who may see it is the caller's check. Null when it isn't the client's.</summary>
    Task<ReschedulableRequest?> FindAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>A clinic of the client, whatever its status; null when it doesn't exist in the client.</summary>
    Task<ClinicFacts?> ClinicAsync(int clinicId, CancellationToken cancellationToken);

    /// <summary>Whether the code is one of the client's active reschedule reasons.</summary>
    Task<bool> IsActiveReasonAsync(string reasonCode, CancellationToken cancellationToken);

    /// <summary>Serialises bookings of one slot until the transaction ends (the same lock as submission and confirmation).</summary>
    Task LockSlotAsync(AppointmentSlot slot, CancellationToken cancellationToken);

    /// <summary>Requests holding the slot (<see cref="MedicalRequest.HoldsSlot"/>), not counting this one.</summary>
    Task<int> CountBookingsAsync(int requestId, AppointmentSlot slot, CancellationToken cancellationToken);

    /// <summary>The current estimate, and the one a move to the clinic would take; null without an estimate or with the same clinic. Saves nothing.</summary>
    Task<(MedicalRequestCostEstimate Before, MedicalRequestCostEstimate After)?> EstimateAtAsync(
        int requestId, int clinicId, DateTimeOffset at, int by, CancellationToken cancellationToken);

    /// <summary>
    /// Applies <see cref="MedicalRequest.MoveAppointment"/> with its outbox message, and prices the estimate again at
    /// another clinic. Part of the caller's transaction.
    /// </summary>
    Task ApplyAsync(int requestId, ScheduleChangeDetails change, int maxReschedules, OutboxEvent outbox, CancellationToken cancellationToken);
}

/// <summary>Runs decision 9's impact check with what it needs read; shared by the preview and the submission.</summary>
public sealed class RescheduleImpact(
    IRequestRescheduleStore store, ISlaPerformanceStore sla, IWorkingCalendars calendars, SchedulingSettings settings, TimeProvider clock)
{
    /// <summary>
    /// The new slot with its clinic and checks; null, with field errors, when there is nothing to check: no appointment
    /// to move, an incomplete or unchanged slot, or a clinic the request can't go to.
    /// </summary>
    public async Task<(AppointmentSlot To, ClinicFacts Clinic, IReadOnlyList<ImpactCheckView> Checks)?> CheckAsync(
        ReschedulableRequest request, RescheduleChange change, FieldErrors errors, CancellationToken cancellationToken)
    {
        if (request.Held is not { } held)
        {
            errors.Add(ChangeRequestFields.Payload, RescheduleMessages.NoAppointment);
            return null;
        }

        if (change.Date is null)
        {
            errors.Add(RescheduleFields.AppointmentDate, ClinicScheduleValidator.ChooseDate);
        }

        if (change.StartTime is null)
        {
            errors.Add(RescheduleFields.AppointmentStartTime, ClinicScheduleValidator.ChooseTime);
        }

        var clinicId = change.ClinicId ?? held.ClinicId;
        var clinic = await store.ClinicAsync(clinicId, cancellationToken);
        if (clinic is null || (clinicId != held.ClinicId && !clinic.IsOffered))
        {
            errors.Add(RescheduleFields.ClinicId, ClinicScheduleValidator.ClinicUnavailable);
        }
        else if (clinicId != held.ClinicId && !Clinic.OffersAll(clinic.ServiceTypeIds, request.Slot.ServiceTypeIds))
        {
            errors.Add(RescheduleFields.ClinicId, ClinicScheduleValidator.ClinicMissingServices);
        }

        if (!errors.IsEmpty)
        {
            return null;
        }

        var to = new AppointmentSlot(clinicId, change.Date!.Value, change.StartTime!.Value);
        if (to == held)
        {
            errors.Add(RescheduleFields.AppointmentStartTime, RequestSchedulingService.SameSlot);
            return null;
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var facts = new RescheduleImpactFacts(
            request,
            to,
            clinic!,
            await store.CountBookingsAsync(request.Slot.Id, to, cancellationToken),
            calendar,
            await SlaAnalyticsReader.MediansAsync(sla, request.PurposeId, calendar, now, cancellationToken),
            await sla.SettingsAsync(cancellationToken),
            settings,
            now);
        return (to, clinic!, RescheduleRules.Evaluate(facts));
    }
}

/// <summary>
/// The Reschedule kind (decisions 7 to 9): always approved. Nothing is held while it waits; the slot is checked again,
/// under its lock, when it is applied.
/// </summary>
public sealed class RescheduleChangeHandler(IRequestRescheduleStore store, RescheduleImpact impact, SchedulingSettings settings) : IChangeRequestKindHandler
{
    public ChangeRequestKind Kind => ChangeRequestKind.Reschedule;

    public ApprovalActionType ActionType => ApprovalActionType.Reschedule;

    public int PayloadVersion => 1;

    public ChangeRequestAccess AccessFor(ChangeRequestTarget target) => RescheduleAccess.Access;

    public bool AllowsStage(MedicalRequestStage stage) => MedicalRequest.CanMoveAppointment(stage);

    public async Task<CheckedPayload?> CheckAsync(ChangeRequestDraft draft, FieldErrors errors, CancellationToken cancellationToken)
    {
        if (RescheduleChange.Parse(draft.Payload, errors) is not { } change)
        {
            return null;
        }

        if (!draft.ForSubmit)
        {
            return new CheckedPayload(change.ToJson(), new ApprovalFacts());
        }

        if (await store.FindAsync(draft.Target.RequestId, cancellationToken) is not { } request)
        {
            return null;
        }

        if (draft.ReasonCode is not { } reason)
        {
            errors.Add(ChangeRequestFields.ReasonCode, RequestSchedulingService.ReasonRequired);
        }
        else if (!await store.IsActiveReasonAsync(reason, cancellationToken))
        {
            errors.Add(ChangeRequestFields.ReasonCode, RequestSchedulingService.ReasonUnavailable);
        }
        else if (reason == ChangeReason.OtherCode && draft.ReasonText is null)
        {
            errors.Add(ChangeRequestFields.ReasonText, RescheduleMessages.NoteRequired);
        }

        // Its own errors, so a missing reason doesn't hide what is wrong with the slot.
        var slotErrors = new FieldErrors();
        var result = await impact.CheckAsync(request, change, slotErrors, cancellationToken);
        foreach (var (field, messages) in slotErrors.ToDictionary())
        {
            foreach (var message in messages)
            {
                errors.Add(field, message);
            }
        }

        foreach (var check in result?.Checks.Where(c => c.Status == ImpactStatus.Fail) ?? [])
        {
            errors.Add(RescheduleFields.Impact, check.Key);
        }

        // The clinic is stored even when it doesn't change: what is approved is this slot at this clinic.
        return errors.IsEmpty && result is { To: var to }
            ? new CheckedPayload(new RescheduleChange(to.ClinicId, to.Date, to.StartTime).ToJson(), new ApprovalFacts())
            : null;
    }

    public async Task<ApplyResult> ApplyAsync(
        IChangeRequestSession session, ChangeRequest changeRequest, ChangeRequestTarget target, int by, DateTimeOffset at, CancellationToken cancellationToken)
    {
        if (!AllowsStage(target.Stage)
            || Stored(changeRequest.Payload) is not { ClinicId: { } clinicId, Date: { } date, StartTime: { } time }
            || await store.FindAsync(target.RequestId, cancellationToken) is not { Held: { } held } request
            || request.Slot.RescheduleCount >= settings.MaxReschedules)
        {
            return ApplyResult.Refused(ChangeRequestCodes.CannotApply);
        }

        var to = new AppointmentSlot(clinicId, date, time);
        if (to == held)
        {
            return ApplyResult.Refused(ChangeRequestCodes.CannotApply);
        }

        await store.LockSlotAsync(to, cancellationToken);
        var clinic = await store.ClinicAsync(clinicId, cancellationToken);
        var check = RequestSlotRules.Check(
            clinic, request.Slot, date, time, await store.CountBookingsAsync(target.RequestId, to, cancellationToken), at,
            keepingHeldSlot: false, offerNeeded: clinicId != held.ClinicId);
        if (RescheduleRules.CannotTake(check) is { } code)
        {
            return ApplyResult.Refused(code);
        }

        var zone = clinic!.Calendar.TimeZoneId;
        var reason = changeRequest.ReasonCode ?? ChangeReason.OtherCode;
        var change = new ScheduleChangeDetails(clinicId, date, time, zone, reason, changeRequest.ReasonText, null, by, at, Guid.NewGuid());
        var outbox = new MedicalRequestRescheduledEvent(
            target.RequestId, target.ClientId, request.Slot.CrewMemberId, held.ClinicId, held.Date, held.StartTime, clinicId, date, time, zone, reason, by, at).ToOutbox();
        await store.ApplyAsync(target.RequestId, change, settings.MaxReschedules, outbox, cancellationToken);
        return ApplyResult.Applied(new RescheduleChange(held.ClinicId, held.Date, held.StartTime).ToJson());
    }

    /// <summary>The slots, old and new; the clinic only when it changes. A rejected or withdrawn one replaced nothing, so it has no before.</summary>
    public async Task<IReadOnlyList<ChangeRequestFieldView>> DescribeAsync(ChangeRequest changeRequest, CancellationToken cancellationToken)
    {
        var after = Stored(changeRequest.Payload);
        var before = changeRequest switch
        {
            { Before: { } replaced } => Stored(replaced),
            { Status: ChangeRequestStatus.Draft or ChangeRequestStatus.PendingApproval } =>
                (await store.FindAsync(changeRequest.MedicalRequestId, cancellationToken))?.Held is { } held
                    ? new RescheduleChange(held.ClinicId, held.Date, held.StartTime)
                    : null,
            _ => null,
        };

        var fields = new List<ChangeRequestFieldView>();
        if (after.ClinicId is not null && after.ClinicId != before?.ClinicId)
        {
            fields.Add(new(RescheduleFields.ClinicId, before is null ? null : await ClinicAsync(before.ClinicId), await ClinicAsync(after.ClinicId)));
        }

        fields.Add(new(RescheduleFields.AppointmentDate, before is null ? null : Date(before), Date(after)));
        fields.Add(new(RescheduleFields.AppointmentStartTime, before is null ? null : Time(before), Time(after)));
        return fields;

        async Task<EditValueView> ClinicAsync(int? id) =>
            new(id?.ToString(CultureInfo.InvariantCulture), id is { } known ? (await store.ClinicAsync(known, cancellationToken))?.Name : null);

        static EditValueView Date(RescheduleChange change) => new(change.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        static EditValueView Time(RescheduleChange change) => new(change.StartTime is { } time ? ClinicScheduleFormats.FormatTime(time) : null);
    }

    private static RescheduleChange Stored(string json)
    {
        using var document = JsonDocument.Parse(json);
        return RescheduleChange.Parse(document.RootElement, new FieldErrors()) ?? throw new InvalidOperationException("A stored reschedule can't be read.");
    }
}

/// <summary>Who may ask for a reschedule: anyone who can open the request, with <c>medical-requests.request-reschedule</c>.</summary>
public static class RescheduleAccess
{
    public static readonly ChangeRequestAccess Access = new(Permissions.MedicalRequestsRequestReschedule);
}

/// <summary>POST .../{id}/reschedule/preview: the same payload as the change request.</summary>
public sealed record ReschedulePreviewInput(JsonElement? Payload);

public sealed record RescheduleSlotView(int ClinicId, string? ClinicName, DateOnly AppointmentDate, string AppointmentStartTime);

/// <param name="Incomplete">Some components have no price, so the total is too low.</param>
public sealed record RescheduleEstimateSide(MoneyView Total, MoneyView Company, MoneyView Crew, bool Incomplete);

public sealed record RescheduleEstimateView(RescheduleEstimateSide Before, RescheduleEstimateSide After);

/// <param name="Version">The request's version, to send as <c>requestVersion</c>.</param>
/// <param name="CanSubmit">No check failed. Another pending change (<paramref name="ChangePending"/>) still stops a submission.</param>
/// <param name="NeedsReconfirmation">A confirmed schedule goes back to Approved: the new clinic must confirm it.</param>
/// <param name="Estimate">Only for another clinic, with <c>medical-requests.view-cost</c>, and only when there is one.</param>
public sealed record ReschedulePreviewView(
    int RequestId,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    uint Version,
    RescheduleSlotView Current,
    RescheduleSlotView New,
    IReadOnlyList<ImpactCheckView> Checks,
    bool CanSubmit,
    bool NeedsReconfirmation,
    bool ChangePending,
    RescheduleEstimateView? Estimate);

/// <param name="Schedule">The clinic's calendar for a month, the clinics it can move to and the reasons.</param>
/// <param name="EarliestDate">The first date the minimum notice allows.</param>
public sealed record RescheduleOptionsView(ScheduleOptionsView Schedule, DateOnly EarliestDate);

public interface IReschedulePreviews
{
    /// <summary>The form's calendar, clinics and reasons, for whoever may ask for a reschedule now.</summary>
    Task<ChangeRequestResult<RescheduleOptionsView>> OptionsAsync(int requestId, int? clinicId, string? month, CancellationToken cancellationToken);

    /// <summary>The impact check of a new slot. Saves nothing; refused as submitting it would be (who may, and the status).</summary>
    Task<ChangeRequestResult<ReschedulePreviewView>> PreviewAsync(int requestId, ReschedulePreviewInput input, CancellationToken cancellationToken);
}

public sealed class ReschedulePreviewService(
    IRequestRescheduleStore store,
    RescheduleImpact impact,
    IChangeRequestReadStore reads,
    IScheduleOptions options,
    IWorkingCalendars calendars,
    SchedulingSettings settings,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IReschedulePreviews
{
    public async Task<ChangeRequestResult<RescheduleOptionsView>> OptionsAsync(int requestId, int? clinicId, string? month, CancellationToken cancellationToken)
    {
        var (refusal, _, _) = await StartAsync<RescheduleOptionsView>(requestId, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        var result = await options.ForRescheduleAsync(requestId, clinicId, month, cancellationToken);
        return result switch
        {
            { Outcome: ScheduleOptionsOutcome.Found, View: { } view } => ChangeRequestResult<RescheduleOptionsView>.Ok(new RescheduleOptionsView(
                view, RescheduleRules.EarliestDate(await calendars.GetAsync(cancellationToken), settings, clock.GetUtcNow()))),
            { Outcome: ScheduleOptionsOutcome.Invalid } => new ChangeRequestResult<RescheduleOptionsView>(ChangeRequestOutcome.Invalid, Errors: result.Errors),
            _ => ChangeRequestResult<RescheduleOptionsView>.NotFound,
        };
    }

    public async Task<ChangeRequestResult<ReschedulePreviewView>> PreviewAsync(int requestId, ReschedulePreviewInput input, CancellationToken cancellationToken)
    {
        var (refusal, found, userId) = await StartAsync<ReschedulePreviewView>(requestId, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        var request = found!;
        var errors = new FieldErrors();
        if (RescheduleChange.Parse(input.Payload, errors) is not { } change
            || await impact.CheckAsync(request, change, errors, cancellationToken) is not { } result)
        {
            return ChangeRequestResult<ReschedulePreviewView>.Invalid(errors);
        }

        var held = request.Held!;
        var anotherClinic = result.To.ClinicId != held.ClinicId;
        var estimate = anotherClinic && permissions.Has(Permissions.MedicalRequestsViewCost)
            ? await store.EstimateAtAsync(requestId, result.To.ClinicId, clock.GetUtcNow(), userId, cancellationToken)
            : null;
        var open = (await reads.ForRequestAsync(requestId, cancellationToken)).Select(c => (c.Kind, c.Status));
        return ChangeRequestResult<ReschedulePreviewView>.Ok(new ReschedulePreviewView(
            requestId,
            request.Slot.Stage,
            request.Slot.Version,
            View(held, request.ClinicName),
            View(result.To, result.Clinic.Name),
            result.Checks,
            RescheduleRules.CanSubmit(result.Checks),
            anotherClinic && request.Slot.Stage == MedicalRequestStage.Scheduled,
            ChangeRequestConflicts.Check(ChangeRequestKind.Reschedule, open) is not null,
            estimate is { } e ? new RescheduleEstimateView(Side(e.Before), Side(e.After)) : null));
    }

    /// <summary>The request when the user may ask for a reschedule of it now; otherwise the answer submitting one would give.</summary>
    private async Task<(ChangeRequestResult<T>? Refusal, ReschedulableRequest? Request, int UserId)> StartAsync<T>(int requestId, CancellationToken cancellationToken)
        where T : class
    {
        if (currentClient.ClientId is null || currentUser.UserId is not { } userId
            || await reads.RequestAsync(requestId, userId, cancellationToken) is not { } target
            || target.Stage == MedicalRequestStage.Draft)
        {
            return (ChangeRequestResult<T>.NotFound, null, 0);
        }

        if (RescheduleAccess.Access.Refusal<T>(target, userId, permissions) is { } refusal)
        {
            return (refusal, null, userId);
        }

        if (!MedicalRequest.CanMoveAppointment(target.Stage))
        {
            return (ChangeRequestResult<T>.Conflict(target.Closed ? ChangeRequestCodes.RequestClosed : ChangeRequestCodes.WrongStatus), null, userId);
        }

        if (await store.FindAsync(requestId, cancellationToken) is not { } request)
        {
            return (ChangeRequestResult<T>.NotFound, null, userId);
        }

        return request.Held is null
            ? (ChangeRequestResult<T>.Conflict(ChangeRequestCodes.NoAppointment), null, userId)
            : (null, request, userId);
    }

    private static RescheduleSlotView View(AppointmentSlot slot, string? clinicName) =>
        new(slot.ClinicId, clinicName, slot.Date, ClinicScheduleFormats.FormatTime(slot.StartTime));

    private static RescheduleEstimateSide Side(MedicalRequestCostEstimate e) =>
        new(MoneyView.Of(e.Total, e.Currency), MoneyView.Of(e.CompanyTotal, e.Currency), MoneyView.Of(e.CrewTotal, e.Currency), e.Incomplete);
}
