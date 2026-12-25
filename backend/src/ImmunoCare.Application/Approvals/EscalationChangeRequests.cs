using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;

namespace ImmunoCare.Application.Approvals;

// The Escalation kind (medical-request-actions.md, Part 2, decisions 10 to 12): what may be submitted, opening it, and
// what its recipients do. It has no approval: ChangeRequestService creates, submits and withdraws it, and
// EscalationService is the recipients' side. The request itself never changes.

/// <summary>Who may escalate: anyone who can open the request, with <c>medical-requests.escalate</c>.</summary>
public static class EscalationAccess
{
    public static readonly ChangeRequestAccess Access = new(Permissions.MedicalRequestsEscalate);
}

public sealed class EscalationChangeHandler(IChangeRequestReadStore reads) : IChangeRequestKindHandler
{
    public ChangeRequestKind Kind => ChangeRequestKind.Escalation;

    /// <summary>None: an escalation isn't approved.</summary>
    public ApprovalActionType? ActionType => null;

    public int PayloadVersion => 1;

    public ChangeRequestAccess AccessFor(ChangeRequestTarget target) => EscalationAccess.Access;

    public bool AllowsStage(MedicalRequestStage stage) => RequestActionPolicy.IsOpen(stage);

    public async Task<CheckedPayload?> CheckAsync(ChangeRequestDraft draft, FieldErrors errors, CancellationToken cancellationToken)
    {
        if (EscalationRequest.Parse(draft.Payload, errors) is not { } escalation)
        {
            return null;
        }

        if (draft.ForSubmit)
        {
            if (EscalationRules.Find(await reads.EscalationLevelsAsync(cancellationToken), escalation.Level) is null)
            {
                errors.Add(EscalationFields.Level, EscalationMessages.ChooseLevel);
            }

            if (draft.ReasonCode is not { } reason
                || (await reads.ReasonsAsync(ChangeReasonSet.Escalation, cancellationToken)).All(r => !string.Equals(r.Code, reason, StringComparison.Ordinal)))
            {
                errors.Add(ChangeRequestFields.ReasonCode, ChangeRequestService.ReasonCodeRequired);
            }

            // Always, not only for "other": it is what the recipient acts on.
            if (draft.ReasonText is null)
            {
                errors.Add(ChangeRequestFields.ReasonText, EscalationMessages.SummaryRequired);
            }
        }

        return errors.IsEmpty ? new CheckedPayload(escalation.ToJson(), new ApprovalFacts()) : null;
    }

    public Task<ApplyResult> ApplyAsync(
        IChangeRequestSession session, ChangeRequest changeRequest, ChangeRequestTarget target, int by, DateTimeOffset at, CancellationToken cancellationToken) =>
        throw new InvalidOperationException("An escalation changes nothing on the request, so it is never applied.");
}

/// <summary>What the requester's and the recipients' commands share: giving an escalation to a level, and who is told.</summary>
internal static class EscalationLifecycle
{
    /// <summary>
    /// Opens a submitted escalation at its level: the event with the level's recipients and deadline, their notices and,
    /// where the matrix says so, the outbox message. A conflict code when it can't be; nothing is saved then.
    /// </summary>
    public static async Task<string?> OpenAsync(
        IChangeRequestSession session, ChangeRequest escalation, ChangeRequestTarget target, int by, Guid? key, WorkingCalendar calendar, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var level = EscalationRules.Find(await session.EscalationLevelsAsync(cancellationToken), EscalationRequest.Stored(escalation.Payload).Level);
        if (level is null || await RecipientsAsync(session, level, by, cancellationToken) is not { Count: > 0 } recipients)
        {
            return EscalationCodes.NoRecipients;
        }

        escalation.Submit(by, at, key, escalationLevel: level.Level);
        escalation.ParentStepKey = ChangeRequestSubEvents.ParentKeyFor(target.Stage);
        await AssignAsync(session, escalation, EscalationEventKind.Opened, level, recipients, by, calendar, at, null, null, cancellationToken);
        return null;
    }

    /// <summary>Moves an open escalation to the next level up. A conflict code when it can't be.</summary>
    public static async Task<string?> MoveUpAsync(
        IChangeRequestSession session, ChangeRequest escalation, int by, string? note, Guid key, WorkingCalendar calendar, DateTimeOffset at, CancellationToken cancellationToken)
    {
        if (EscalationRules.Next(await session.EscalationLevelsAsync(cancellationToken), escalation.EscalationLevel!.Value) is not { } level)
        {
            return EscalationCodes.TopLevel;
        }

        if (await RecipientsAsync(session, level, escalation.Requester, cancellationToken) is not { Count: > 0 } recipients)
        {
            return EscalationCodes.NoRecipients;
        }

        escalation.EscalateTo(level.Level);
        await AssignAsync(session, escalation, EscalationEventKind.EscalatedFurther, level, recipients, by, calendar, at, note, key, cancellationToken);
        return null;
    }

    /// <summary>
    /// Tells people about a change: always the requester; when it ends the escalation, its recipients and CCs too.
    /// Never the person who made it.
    /// </summary>
    public static async Task NotifyAsync(
        IChangeRequestSession session, ChangeRequest escalation, EscalationAssignment? assignment, bool ended, int by, CancellationToken cancellationToken)
    {
        var told = new List<int?> { escalation.Requester };
        if (ended && assignment is not null)
        {
            foreach (var step in assignment.Cc.Prepend(assignment.Recipient))
            {
                told.AddRange((await session.ApproverUserIdsAsync(step, cancellationToken)).Cast<int?>());
            }
        }

        ChangeRequestService.Notify(session, escalation, NotificationKind.EscalationUpdated, told.Where(id => id != by));
    }

    /// <summary>The level's active people, leaving out the requester: an escalation only its author sees reaches nobody.</summary>
    private static async Task<IReadOnlyList<int>> RecipientsAsync(IChangeRequestSession session, EscalationLevel level, int? requester, CancellationToken cancellationToken) =>
        [.. (await session.ApproverUserIdsAsync(EscalationRules.Recipient(level), cancellationToken)).Where(id => id != requester)];

    private static async Task AssignAsync(
        IChangeRequestSession session,
        ChangeRequest escalation,
        EscalationEventKind kind,
        EscalationLevel level,
        IReadOnlyList<int> recipients,
        int by,
        WorkingCalendar calendar,
        DateTimeOffset at,
        string? note,
        Guid? key,
        CancellationToken cancellationToken)
    {
        session.Add(EscalationEvent.Assign(escalation, kind, level, EscalationRules.DueAt(level, calendar, at), by, at, note, key));
        var told = new List<int?>(recipients.Cast<int?>());
        foreach (var code in level.CcRoleCodes)
        {
            told.AddRange((await session.ApproverUserIdsAsync(EscalationRules.Step(level.Level, ApproverKind.Role, code, null), cancellationToken)).Cast<int?>());
        }

        ChangeRequestService.Notify(session, escalation, NotificationKind.EscalationRaised, told.Where(id => id != by && id != escalation.Requester));
        if (level.SendsOutboxEvent)
        {
            var outbox = new EscalationOpenedEvent(
                escalation.MedicalRequestId, escalation.ClientId, escalation.Id, level.Level, escalation.ReasonCode,
                EscalationRequest.Stored(escalation.Payload).Priority.ToString(), by, at).ToOutbox();
            session.Add(new OutboxMessage
            {
                ClientId = escalation.ClientId,
                Type = outbox.Type,
                PayloadVersion = outbox.PayloadVersion,
                Payload = outbox.Payload,
                OccurredAt = at,
            });
        }
    }
}

public interface IEscalationCommands
{
    Task<ChangeRequestResult<ChangeRequestChange>> AcknowledgeAsync(int changeRequestId, uint? version, string? idempotencyKey, CancellationToken cancellationToken);

    /// <param name="text">Up to 500 characters.</param>
    Task<ChangeRequestResult<ChangeRequestChange>> AddNoteAsync(int changeRequestId, uint? version, string? text, string? idempotencyKey, CancellationToken cancellationToken);

    /// <param name="summary">How it was resolved, up to 500 characters.</param>
    Task<ChangeRequestResult<ChangeRequestChange>> ResolveAsync(int changeRequestId, uint? version, string? summary, string? idempotencyKey, CancellationToken cancellationToken);

    /// <param name="note">Optional, up to 500 characters.</param>
    Task<ChangeRequestResult<ChangeRequestChange>> EscalateFurtherAsync(int changeRequestId, uint? version, string? note, string? idempotencyKey, CancellationToken cancellationToken);
}

/// <summary>
/// What an escalation's recipients do (decision 11). Each needs <c>medical-requests.resolve-escalation</c> and to be a
/// recipient of the escalation's current level; a CC only reads, and the requester only withdraws. Every refusal saves nothing.
/// </summary>
public sealed class EscalationService(
    IChangeRequestStore store,
    IWorkingCalendars calendars,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IEscalationCommands
{
    public Task<ChangeRequestResult<ChangeRequestChange>> AcknowledgeAsync(int changeRequestId, uint? version, string? idempotencyKey, CancellationToken cancellationToken) =>
        ActAsync(changeRequestId, EscalationEventKind.Acknowledged, version, null, null, null, idempotencyKey, cancellationToken);

    public Task<ChangeRequestResult<ChangeRequestChange>> AddNoteAsync(int changeRequestId, uint? version, string? text, string? idempotencyKey, CancellationToken cancellationToken) =>
        ActAsync(changeRequestId, EscalationEventKind.NoteAdded, version, text, EscalationFields.Text, EscalationMessages.NoteRequired, idempotencyKey, cancellationToken);

    public Task<ChangeRequestResult<ChangeRequestChange>> ResolveAsync(int changeRequestId, uint? version, string? summary, string? idempotencyKey, CancellationToken cancellationToken) =>
        ActAsync(changeRequestId, EscalationEventKind.Resolved, version, summary, EscalationFields.Summary, EscalationMessages.ResolutionRequired, idempotencyKey, cancellationToken);

    public Task<ChangeRequestResult<ChangeRequestChange>> EscalateFurtherAsync(int changeRequestId, uint? version, string? note, string? idempotencyKey, CancellationToken cancellationToken) =>
        ActAsync(changeRequestId, EscalationEventKind.EscalatedFurther, version, note, ChangeRequestFields.Note, null, idempotencyKey, cancellationToken);

    /// <param name="requiredMessage">Set when the text is required.</param>
    private async Task<ChangeRequestResult<ChangeRequestChange>> ActAsync(
        int changeRequestId, EscalationEventKind kind, uint? version, string? text, string? textField, string? requiredMessage, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is null || currentUser.UserId is not { } userId)
        {
            return ChangeRequestResult<ChangeRequestChange>.NotFound;
        }

        var errors = new FieldErrors();
        var key = ChangeRequestService.Key(idempotencyKey, errors);
        var trimmed = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        if (trimmed is null && requiredMessage is not null)
        {
            errors.Add(textField!, requiredMessage);
        }
        else if (trimmed is { Length: > EscalationEvent.TextMaxLength })
        {
            errors.Add(textField!, ChangeRequestService.ReasonTextTooLong);
        }

        if (!errors.IsEmpty)
        {
            return ChangeRequestResult<ChangeRequestChange>.Invalid(errors);
        }

        await using var session = await store.BeginAsync(cancellationToken);
        var earlier = await session.EscalationEventByKeyAsync(key, cancellationToken);
        var escalation = await session.ChangeRequestAsync(changeRequestId, cancellationToken);
        if (escalation is not { IsEscalation: true, EscalationLevel: not null }
            || await session.RequestAsync(escalation.MedicalRequestId, userId, cancellationToken) is null)
        {
            return ChangeRequestResult<ChangeRequestChange>.NotFound;
        }

        if (!permissions.Has(Permissions.MedicalRequestsResolveEscalation))
        {
            return ChangeRequestResult<ChangeRequestChange>.RefusedFor(Permissions.MedicalRequestsResolveEscalation);
        }

        if (earlier is not null)
        {
            return earlier.ChangeRequestId == changeRequestId && earlier.Kind == kind && earlier.ActedBy == userId
                ? ChangeRequestResult<ChangeRequestChange>.Replay(ChangeRequestService.Change(escalation, null))
                : ChangeRequestResult<ChangeRequestChange>.Conflict(ChangeRequestCodes.KeyReused);
        }

        if (!escalation.IsOpen)
        {
            return ChangeRequestResult<ChangeRequestChange>.Conflict(EscalationCodes.Finished);
        }

        var assignment = EscalationAssignment.Current(await session.EscalationEventsAsync(changeRequestId, cancellationToken));
        if (assignment is null || !assignment.IsRecipient(new Approver(userId, await session.RoleCodesAsync(userId, cancellationToken)), escalation.Requester))
        {
            return ChangeRequestResult<ChangeRequestChange>.Forbidden(EscalationCodes.NotRecipient);
        }

        if (kind == EscalationEventKind.Acknowledged && escalation.Status == ChangeRequestStatus.InReview)
        {
            return ChangeRequestResult<ChangeRequestChange>.Conflict(EscalationCodes.AlreadyAcknowledged);
        }

        if (version != escalation.Version)
        {
            return ChangeRequestResult<ChangeRequestChange>.Conflict(ChangeRequestCodes.StaleVersion);
        }

        var now = clock.GetUtcNow();
        if (kind == EscalationEventKind.EscalatedFurther)
        {
            if (await EscalationLifecycle.MoveUpAsync(session, escalation, userId, trimmed, key, await calendars.GetAsync(cancellationToken), now, cancellationToken) is { } conflict)
            {
                return ChangeRequestResult<ChangeRequestChange>.Conflict(conflict);
            }
        }
        else
        {
            switch (kind)
            {
                case EscalationEventKind.Acknowledged:
                    escalation.Acknowledge();
                    break;
                case EscalationEventKind.Resolved:
                    escalation.Resolve(userId, now);
                    break;
            }

            session.Add(EscalationEvent.Of(escalation, kind, userId, now, trimmed, key));
        }

        await EscalationLifecycle.NotifyAsync(session, escalation, assignment, ended: kind == EscalationEventKind.Resolved, userId, cancellationToken);
        await session.CommitAsync(cancellationToken);
        return ChangeRequestResult<ChangeRequestChange>.Ok(ChangeRequestService.Change(escalation, null));
    }
}

/// <summary>Decision 12's figures with what they need read; shared by the preview and an open escalation's page.</summary>
public sealed class EscalationImpact(IRequestRescheduleStore store, ISlaPerformanceStore sla, IWorkingCalendars calendars, TimeProvider clock)
{
    /// <summary>The request's facts, version and impact now; null when it isn't the client's.</summary>
    public async Task<(SchedulingState Request, EscalationImpactView Impact)?> ReadAsync(int requestId, CancellationToken cancellationToken)
    {
        if (await store.FindAsync(requestId, cancellationToken) is not { } request)
        {
            return null;
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var medians = await SlaAnalyticsReader.MediansAsync(sla, request.PurposeId, calendar, now, cancellationToken);
        return (request.Slot, EscalationRules.Impact(request, medians, await sla.SettingsAsync(cancellationToken), calendar, now));
    }
}

/// <param name="NotifiedAt">When the app told them; null before submitting, for the requester, and for someone given the role since.</param>
/// <param name="AcknowledgedAt">When they acknowledged it at this level.</param>
public sealed record EscalationPersonView(string Name, DateTimeOffset? NotifiedAt, DateTimeOffset? AcknowledgedAt);

/// <param name="Label">The role's name, or the named user's.</param>
public sealed record EscalationPartyView(string Label, IReadOnlyList<EscalationPersonView> People);

/// <summary>A level as it would be if the request were escalated to it now.</summary>
/// <param name="DueAt">"Action required by", from now.</param>
/// <param name="CanReceive">Someone other than the viewer would be told; without it, submitting is refused.</param>
public sealed record EscalationLevelView(int Level, EscalationPartyView Recipient, IReadOnlyList<EscalationPartyView> Cc, int ResponseWorkingHours, DateTimeOffset DueAt, bool CanReceive);

/// <param name="Version">The request's version, to send as <c>requestVersion</c>.</param>
/// <param name="EscalationOpen">One is already open, which stops a submission.</param>
public sealed record EscalationPreviewView(
    int RequestId,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    uint Version,
    IReadOnlyList<EscalationLevelView> Levels,
    EscalationImpactView Impact,
    bool EscalationOpen);

public interface IEscalationPreviews
{
    /// <summary>Every level's recipients and deadline, and the SLA and risk impact. Saves nothing; refused as submitting would be.</summary>
    Task<ChangeRequestResult<EscalationPreviewView>> PreviewAsync(int requestId, CancellationToken cancellationToken);
}

public sealed class EscalationPreviewService(
    IChangeRequestReadStore reads,
    EscalationImpact impact,
    IWorkingCalendars calendars,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IEscalationPreviews
{
    public async Task<ChangeRequestResult<EscalationPreviewView>> PreviewAsync(int requestId, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is null || currentUser.UserId is not { } userId
            || await reads.RequestAsync(requestId, userId, cancellationToken) is not { } target
            || target.Stage == MedicalRequestStage.Draft)
        {
            return ChangeRequestResult<EscalationPreviewView>.NotFound;
        }

        if (EscalationAccess.Access.Refusal<EscalationPreviewView>(target, userId, permissions) is { } refusal)
        {
            return refusal;
        }

        if (!RequestActionPolicy.IsOpen(target.Stage))
        {
            return ChangeRequestResult<EscalationPreviewView>.Conflict(ChangeRequestCodes.RequestClosed);
        }

        if (await impact.ReadAsync(requestId, cancellationToken) is not { } read)
        {
            return ChangeRequestResult<EscalationPreviewView>.NotFound;
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var parties = new EscalationParties(reads);
        var levels = new List<EscalationLevelView>();
        foreach (var level in (await reads.EscalationLevelsAsync(cancellationToken)).Where(l => l.IsActive).OrderBy(l => l.Level))
        {
            var recipient = EscalationRules.Recipient(level);
            var cc = new List<EscalationPartyView>();
            foreach (var code in level.CcRoleCodes)
            {
                cc.Add(await parties.ViewAsync(EscalationRules.Step(level.Level, ApproverKind.Role, code, null), null, null, cancellationToken));
            }

            levels.Add(new EscalationLevelView(
                level.Level,
                await parties.ViewAsync(recipient, null, null, cancellationToken, except: userId),
                cc,
                level.ResponseWorkingHours,
                EscalationRules.DueAt(level, calendar, now),
                (await reads.ApproverUserIdsAsync(recipient, cancellationToken)).Any(id => id != userId)));
        }

        var open = (await reads.ForRequestAsync(requestId, cancellationToken)).Select(c => (c.Kind, c.Status));
        return ChangeRequestResult<EscalationPreviewView>.Ok(new EscalationPreviewView(
            requestId, read.Request.Stage, read.Request.Version, levels, read.Impact, ChangeRequestConflicts.Check(ChangeRequestKind.Escalation, open) is not null));
    }
}

/// <param name="Text">A note, or the resolution's summary.</param>
public sealed record EscalationEventView(
    [property: JsonConverter(typeof(JsonStringEnumConverter<EscalationEventKind>))] EscalationEventKind Kind, int Level, DateTimeOffset At, string? ByName, string? Text);

/// <summary>A submitted escalation: who has it, by when they must answer, and what happened (decision 11).</summary>
/// <param name="DueAt">"Action required by", for the current level.</param>
/// <param name="NextLevel">Where Escalate Further would take it; null at the top level or once it is finished.</param>
/// <param name="Impact">The SLA and risk impact now; null once it is finished.</param>
public sealed record EscalationView(
    int Level,
    [property: JsonConverter(typeof(JsonStringEnumConverter<EscalationPriority>))] EscalationPriority Priority,
    EscalationPartyView Recipient,
    IReadOnlyList<EscalationPartyView> Cc,
    DateTimeOffset AssignedAt,
    DateTimeOffset DueAt,
    bool Overdue,
    int? NextLevel,
    IReadOnlyList<EscalationEventView> Events,
    EscalationImpactView? Impact);

/// <summary>Who a level's steps are, by name. Role names are read once.</summary>
internal sealed class EscalationParties(IChangeRequestReadStore reads)
{
    private IReadOnlyDictionary<string, string>? _roles;

    /// <param name="notified">When each user was told; null when nobody has been yet.</param>
    /// <param name="acknowledged">When each user acknowledged it at this level.</param>
    /// <param name="except">The escalation's requester, who isn't one of its recipients.</param>
    public async Task<EscalationPartyView> ViewAsync(
        ApprovalStepSpec step, IReadOnlyDictionary<int, DateTimeOffset>? notified, IReadOnlyDictionary<int, DateTimeOffset>? acknowledged, CancellationToken cancellationToken, int? except = null)
    {
        _roles ??= await reads.RoleNamesAsync(cancellationToken);
        var ids = await reads.ApproverUserIdsAsync(step, cancellationToken);
        var names = await reads.UserNamesAsync(ids, cancellationToken);
        return new EscalationPartyView(
            step.RoleCode is { } code ? _roles.GetValueOrDefault(code, code) : step.UserId is { } id ? names.GetValueOrDefault(id, "—") : "—",
            [.. ids.Where(id => id != except && names.ContainsKey(id))
                .Select(user => new EscalationPersonView(names[user], At(notified, user), At(acknowledged, user)))
                .OrderBy(p => p.Name, StringComparer.Ordinal)]);
    }

    private static DateTimeOffset? At(IReadOnlyDictionary<int, DateTimeOffset>? times, int user) =>
        times is not null && times.TryGetValue(user, out var at) ? at : null;
}
