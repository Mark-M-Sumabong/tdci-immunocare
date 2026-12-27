using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Approvals;

// Cancelling an approved request (medical-request-actions.md, Part 2, decisions 13 to 15). Before the approval, Part 1's
// immediate Cancel applies.

/// <summary>The request as a cancellation sees it.</summary>
/// <param name="AppointmentDate">On the clinic's calendar, as is the time; null without an appointment.</param>
public sealed record CancellableRequest(
    int RequestId,
    int ClientId,
    int CrewMemberId,
    MedicalRequestStage Stage,
    uint Version,
    string? ClinicName,
    DateOnly? AppointmentDate,
    TimeOnly? AppointmentStartTime);

/// <summary>A cancellation's database work (Infrastructure), for the session's client and in the change request's unit of work.</summary>
public interface IRequestCancellationStore
{
    /// <summary>The request as it stands; who may see it is the caller's check. Null when it isn't the client's.</summary>
    Task<CancellableRequest?> FindAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>Whether the code is one of the client's active cancel reasons.</summary>
    Task<bool> IsActiveReasonAsync(string reasonCode, CancellationToken cancellationToken);

    /// <summary>The client's cancellation policies with their steps.</summary>
    Task<IReadOnlyList<ApprovalPolicy>> PoliciesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Applies <see cref="MedicalRequest.Cancel"/> with everything Part 1's cancellation writes (decision 15): the status
    /// history, the open escalation closed, the outbox message and the SLA outcome. Part of the caller's transaction.
    /// </summary>
    Task ApplyAsync(int requestId, RequestCancellation cancellation, OutboxEvent outbox, CancellationToken cancellationToken);
}

public static class CancellationFields
{
    public const string Scope = "scope";
    public const string EffectiveDate = "effectiveDate";
    public const string ChargesAcknowledged = "chargesAcknowledged";
}

/// <summary>The impact analysis' keys (decision 14). Never rename one: the browser's texts use them.</summary>
public static class CancellationChecks
{
    public const string ClinicSchedule = "clinic-schedule";
    public const string Examination = "examination";
    public const string Cost = "cost";
    public const string Sla = "sla";
    public const string Resources = "resources";
}

public static class CancellationMessages
{
    public const string Required = "Send the cancellation.";
    public const string UnknownField = "A cancellation has only an effective date and the acknowledgement of charges.";
    public const string EntireOnly = "Only the entire request can be cancelled.";
    public const string ChooseDate = "Choose the effective date.";
    public const string DateInvalid = "Use a date like 2026-12-31.";
    public const string DateInPast = "Choose today or a later date.";
    public const string DateAfterAppointment = "Choose a date up to the appointment.";
    public const string ChargesInvalid = "Send true or false.";
    public const string AcknowledgeCharges = "Confirm that the clinic may charge for the examination already started.";
    public const string NoteRequired = "Say why the request is cancelled.";
    public const string NoteRequiredInProgress = "The examination has started: say why the request is cancelled.";
}

/// <summary>
/// The payload. <c>scope</c> is always <c>entire</c>: cancelling a part of a request is a design hook only (decision 13).
/// </summary>
/// <param name="EffectiveDate">Recorded and shown; the cancellation applies at its final approval, whatever the date.</param>
/// <param name="ChargesAcknowledged">The requester knows that the clinic may charge; needed once the examination has started.</param>
public sealed record CancellationChange(DateOnly? EffectiveDate, bool ChargesAcknowledged)
{
    public const string EntireRequest = "entire";

    /// <summary>Reads what was sent. A malformed value is a field error and null; a missing one is left out.</summary>
    public static CancellationChange? Parse(JsonElement? payload, FieldErrors errors)
    {
        if (payload is not { ValueKind: JsonValueKind.Object } json)
        {
            errors.Add(ChangeRequestFields.Payload, CancellationMessages.Required);
            return null;
        }

        DateOnly? date = null;
        var charges = false;
        foreach (var property in json.EnumerateObject())
        {
            var value = property.Value;
            switch (property.Name)
            {
                case CancellationFields.Scope:
                    if (value.ValueKind != JsonValueKind.String || value.GetString() != EntireRequest)
                    {
                        errors.Add(CancellationFields.Scope, CancellationMessages.EntireOnly);
                    }

                    break;
                case CancellationFields.EffectiveDate when value.ValueKind == JsonValueKind.Null:
                    break;
                case CancellationFields.EffectiveDate:
                    if (value.ValueKind == JsonValueKind.String
                        && DateOnly.TryParseExact(value.GetString(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                    {
                        date = parsed;
                    }
                    else
                    {
                        errors.Add(CancellationFields.EffectiveDate, CancellationMessages.DateInvalid);
                    }

                    break;
                case CancellationFields.ChargesAcknowledged:
                    if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    {
                        charges = value.GetBoolean();
                    }
                    else
                    {
                        errors.Add(CancellationFields.ChargesAcknowledged, CancellationMessages.ChargesInvalid);
                    }

                    break;
                default:
                    errors.Add(ChangeRequestFields.Payload, CancellationMessages.UnknownField);
                    break;
            }
        }

        return errors.IsEmpty ? new CancellationChange(date, charges) : null;
    }

    public string ToJson() => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        [CancellationFields.Scope] = EntireRequest,
        [CancellationFields.EffectiveDate] = EffectiveDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        [CancellationFields.ChargesAcknowledged] = ChargesAcknowledged,
    });

    public static CancellationChange Stored(string json)
    {
        using var document = JsonDocument.Parse(json);
        return Parse(document.RootElement, new FieldErrors()) ?? throw new InvalidOperationException("A stored cancellation can't be read.");
    }
}

public static class CancellationRules
{
    /// <summary>
    /// The effective dates that can be chosen: today, up to the appointment. Once the appointment has passed (missed, or
    /// the examination has started), only today.
    /// </summary>
    public static (DateOnly Earliest, DateOnly? Latest) EffectiveDates(CancellableRequest request, DateOnly today) =>
        (today, request.AppointmentDate is { } appointment ? appointment < today ? today : appointment : null);

    /// <summary>The examination has started, so the clinic may charge: a note and the acknowledgement are needed.</summary>
    public static bool ChargesMayApply(MedicalRequestStage stage) => stage == MedicalRequestStage.InProgress;

    /// <summary>What the cancellation does, in the page's order (decision 14). Nothing here stops it, so nothing fails.</summary>
    public static IReadOnlyList<ImpactCheckView> Impact(CancellableRequest request, DateOnly today)
    {
        var slot = request is { ClinicName: { } clinic, AppointmentDate: { } date, AppointmentStartTime: { } time }
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["clinic"] = clinic,
                ["date"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                ["time"] = ClinicScheduleFormats.FormatTime(time),
            }
            : [];

        // Only a slot still to come helps anyone else.
        var free = slot.Count > 0 && !ChargesMayApply(request.Stage) && request.AppointmentDate >= today;
        return
        [
            new(CancellationChecks.ClinicSchedule, ImpactStatus.Pass, slot),
            Check(CancellationChecks.Examination, ChargesMayApply(request.Stage) ? ImpactStatus.Warn : ImpactStatus.Pass, "state", ChargesMayApply(request.Stage) ? "in-progress" : "not-started"),

            // The price list has no cancellation policy, so there is no amount to show, or to hide without ViewCost.
            Check(CancellationChecks.Cost, ImpactStatus.Warn, "charges", "not-available"),
            Check(CancellationChecks.Sla, ImpactStatus.Pass, "outcome", "cancelled"),
            Check(CancellationChecks.Resources, ImpactStatus.Pass, "slot", free ? "released" : "none"),
        ];
    }

    private static ImpactCheckView Check(string key, ImpactStatus status, string name, string value) =>
        new(key, status, new Dictionary<string, string>(StringComparer.Ordinal) { [name] = value });
}

/// <summary>Who may ask for a cancellation: anyone who can open the request, with <c>medical-requests.cancel</c>.</summary>
public static class CancellationAccess
{
    public static readonly ChangeRequestAccess Access = new(Permissions.MedicalRequestsCancel);
}

/// <summary>
/// The Cancellation kind: always approved, by the policy's levels and the clinic's acknowledgement. The request stays as
/// it is, slot included, until the final step.
/// </summary>
public sealed class CancellationChangeHandler(IRequestCancellationStore store, IWorkingCalendars calendars, TimeProvider clock) : IChangeRequestKindHandler
{
    public ChangeRequestKind Kind => ChangeRequestKind.Cancellation;

    public ApprovalActionType? ActionType => ApprovalActionType.Cancellation;

    public int PayloadVersion => 1;

    public ChangeRequestAccess AccessFor(ChangeRequestTarget target) => CancellationAccess.Access;

    public bool AllowsStage(MedicalRequestStage stage) => MedicalRequest.CanCancelWithApproval(stage);

    public async Task<CheckedPayload?> CheckAsync(ChangeRequestDraft draft, FieldErrors errors, CancellationToken cancellationToken)
    {
        if (CancellationChange.Parse(draft.Payload, errors) is not { } change)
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
            errors.Add(ChangeRequestFields.ReasonCode, RequestActionService.ChooseReason);
        }
        else if (!await store.IsActiveReasonAsync(reason, cancellationToken))
        {
            errors.Add(ChangeRequestFields.ReasonCode, RequestActionService.ReasonUnavailable);
        }

        var charges = CancellationRules.ChargesMayApply(draft.Target.Stage);
        if (draft.ReasonText is null && (charges || CancelReason.NeedsNote(draft.ReasonCode)))
        {
            errors.Add(ChangeRequestFields.ReasonText, charges ? CancellationMessages.NoteRequiredInProgress : CancellationMessages.NoteRequired);
        }

        if (charges && !change.ChargesAcknowledged)
        {
            errors.Add(CancellationFields.ChargesAcknowledged, CancellationMessages.AcknowledgeCharges);
        }

        var (earliest, latest) = CancellationRules.EffectiveDates(request, (await calendars.GetAsync(cancellationToken)).DateOf(clock.GetUtcNow()));
        if (change.EffectiveDate is not { } date)
        {
            errors.Add(CancellationFields.EffectiveDate, CancellationMessages.ChooseDate);
        }
        else if (date < earliest)
        {
            errors.Add(CancellationFields.EffectiveDate, CancellationMessages.DateInPast);
        }
        else if (date > latest)
        {
            errors.Add(CancellationFields.EffectiveDate, CancellationMessages.DateAfterAppointment);
        }

        return errors.IsEmpty ? new CheckedPayload(change.ToJson(), new ApprovalFacts()) : null;
    }

    public async Task<ApplyResult> ApplyAsync(
        IChangeRequestSession session, ChangeRequest changeRequest, ChangeRequestTarget target, int by, DateTimeOffset at, CancellationToken cancellationToken)
    {
        // Checked in while it waited: the approvers saw a cancellation without charges, and its requester never
        // acknowledged them. It is asked for again.
        var charges = CancellationRules.ChargesMayApply(target.Stage);
        if (!AllowsStage(target.Stage)
            || (charges && (changeRequest.ReasonText is null || !CancellationChange.Stored(changeRequest.Payload).ChargesAcknowledged))
            || await store.FindAsync(target.RequestId, cancellationToken) is not { } request)
        {
            return ApplyResult.Refused(ChangeRequestCodes.CannotApply);
        }

        var reason = changeRequest.ReasonCode ?? CancelReason.OtherCode;
        var outbox = new MedicalRequestCancelledEvent(target.RequestId, target.ClientId, request.CrewMemberId, target.Stage.ToString(), reason, by, at, changeRequest.Id).ToOutbox();
        await store.ApplyAsync(
            target.RequestId, new RequestCancellation(by, at, reason, changeRequest.ReasonText, Guid.NewGuid(), Approved: true), outbox, cancellationToken);
        return ApplyResult.Applied(JsonSerializer.Serialize(new { stage = target.Stage.ToString() }));
    }

    /// <summary>
    /// The impact analysis for whoever opens it: now while it waits, or as it was when it was applied. None once it was
    /// rejected or withdrawn, or while the request is past the statuses that can be cancelled.
    /// </summary>
    public async Task<IReadOnlyList<ImpactCheckView>?> ImpactAsync(ChangeRequest changeRequest, CancellationToken cancellationToken)
    {
        if (changeRequest.Status is not (ChangeRequestStatus.PendingApproval or ChangeRequestStatus.Applied)
            || await store.FindAsync(changeRequest.MedicalRequestId, cancellationToken) is not { } request)
        {
            return null;
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        if (changeRequest is { Status: ChangeRequestStatus.Applied, Before: { } before, FinishedAt: { } appliedAt })
        {
            return CancellationRules.Impact(request with { Stage = StageBefore(before) }, calendar.DateOf(appliedAt));
        }

        return AllowsStage(request.Stage) ? CancellationRules.Impact(request, calendar.DateOf(clock.GetUtcNow())) : null;
    }

    private static MedicalRequestStage StageBefore(string before)
    {
        using var document = JsonDocument.Parse(before);
        return Enum.Parse<MedicalRequestStage>(document.RootElement.GetProperty("stage").GetString()!);
    }
}

/// <summary>One step of the approval a cancellation would start.</summary>
/// <param name="ApproverLabel">The role's name, or the named user's.</param>
/// <param name="HasApprover">Someone other than the viewer can decide it now.</param>
public sealed record CancellationStepView(
    int Level,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ApprovalStepKind>))] ApprovalStepKind Kind,
    string ApproverLabel,
    int DueWorkingHours,
    bool HasApprover);

/// <param name="Version">The request's version, to send as <c>requestVersion</c>.</param>
/// <param name="ChargesMayApply">The examination has started: a note and <c>chargesAcknowledged</c> are needed.</param>
/// <param name="LatestEffectiveDate">Null without an appointment: any later date.</param>
/// <param name="Steps">The approval it would start; empty when no policy covers it, and it can't be submitted.</param>
/// <param name="ChangePending">Another change waits for approval, which stops a submission.</param>
public sealed record CancellationPreviewView(
    int RequestId,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    uint Version,
    IReadOnlyList<ImpactCheckView> Checks,
    bool ChargesMayApply,
    DateOnly EarliestEffectiveDate,
    DateOnly? LatestEffectiveDate,
    IReadOnlyList<CancellationStepView> Steps,
    bool ChangePending);

public interface ICancellationPreviews
{
    /// <summary>What cancelling would do and who would approve it. Saves nothing; refused as submitting it would be.</summary>
    Task<ChangeRequestResult<CancellationPreviewView>> PreviewAsync(int requestId, CancellationToken cancellationToken);
}

public sealed class CancellationPreviewService(
    IRequestCancellationStore store,
    IChangeRequestReadStore reads,
    IWorkingCalendars calendars,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : ICancellationPreviews
{
    public async Task<ChangeRequestResult<CancellationPreviewView>> PreviewAsync(int requestId, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is null || currentUser.UserId is not { } userId
            || await reads.RequestAsync(requestId, userId, cancellationToken) is not { } target
            || target.Stage == MedicalRequestStage.Draft)
        {
            return ChangeRequestResult<CancellationPreviewView>.NotFound;
        }

        if (CancellationAccess.Access.Refusal<CancellationPreviewView>(target, userId, permissions) is { } refusal)
        {
            return refusal;
        }

        if (!MedicalRequest.CanCancelWithApproval(target.Stage))
        {
            return ChangeRequestResult<CancellationPreviewView>.Conflict(target.Closed ? ChangeRequestCodes.RequestClosed : ChangeRequestCodes.WrongStatus);
        }

        if (await store.FindAsync(requestId, cancellationToken) is not { } request)
        {
            return ChangeRequestResult<CancellationPreviewView>.NotFound;
        }

        var today = (await calendars.GetAsync(cancellationToken)).DateOf(clock.GetUtcNow());
        var (earliest, latest) = CancellationRules.EffectiveDates(request, today);
        var open = (await reads.ForRequestAsync(requestId, cancellationToken)).Select(c => (c.Kind, c.Status));
        return ChangeRequestResult<CancellationPreviewView>.Ok(new CancellationPreviewView(
            requestId,
            request.Stage,
            request.Version,
            CancellationRules.Impact(request, today),
            CancellationRules.ChargesMayApply(request.Stage),
            earliest,
            latest,
            await StepsAsync(target, userId, cancellationToken),
            ChangeRequestConflicts.Check(ChangeRequestKind.Cancellation, open) is not null));
    }

    private async Task<IReadOnlyList<CancellationStepView>> StepsAsync(ChangeRequestTarget target, int userId, CancellationToken cancellationToken)
    {
        var policy = ApprovalEngine.Resolve(
            await store.PoliciesAsync(cancellationToken), ApprovalActionType.Cancellation, new ApprovalFacts { RequestApproved = target.Approved });
        if (policy is null || ApprovalEngine.CannotStart(policy) is not null)
        {
            return [];
        }

        var parties = new EscalationParties(reads);
        var steps = new List<CancellationStepView>();
        foreach (var step in policy.Steps.OrderBy(s => s.Level).Select(s => s.ToSpec()))
        {
            var party = await parties.ViewAsync(step, notified: null, acknowledged: null, cancellationToken);
            var others = (await reads.ApproverUserIdsAsync(step, cancellationToken)).Any(id => id != userId);
            steps.Add(new CancellationStepView(step.Level, step.Kind, party.Label, step.DueWorkingHours, others));
        }

        return steps;
    }
}
