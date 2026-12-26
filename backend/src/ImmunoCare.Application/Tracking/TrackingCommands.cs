using System.Globalization;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Tracking;

// Assign, Send Reminder to Crew and Link to Other Request (medical-request-tracking.md, decisions 2 and 8, section 4.3).
// They need the request in the user's scope and their own permission, not the right to act on it, so a team lead can
// assign a request they otherwise only read.

// ---- Inputs and answers ----

/// <summary>PUT .../{id}/assignee.</summary>
/// <param name="AssigneeUserId">Null unassigns.</param>
/// <param name="PreviousAssigneeUserId">Who the user saw as responsible: a different one now is refused as stale.</param>
public sealed record AssignInput(int? AssigneeUserId, int? PreviousAssigneeUserId, string? Note);

/// <summary>POST .../{id}/reminders/crew.</summary>
/// <param name="Template"><c>appointment</c>, <c>documents</c> or <c>contact-us</c>.</param>
public sealed record CrewReminderInput(string? Template, string? Note);

/// <summary>POST .../{id}/links.</summary>
/// <param name="RequestId">The other request.</param>
/// <param name="Type"><c>Related</c>, <c>FollowUp</c>, <c>Duplicate</c> or <c>Replaces</c>: what this request is to the other.</param>
public sealed record LinkInput(int? RequestId, string? Type);

public static class TrackingFields
{
    public const string Assignee = "assigneeUserId";
    public const string Note = "note";
    public const string Template = "template";
    public const string OtherRequest = "requestId";
    public const string LinkType = "type";
}

/// <summary>The <c>code</c> of a 409.</summary>
public static class TrackingCodes
{
    public const string Stale = "stale";
    public const string RequestClosed = ClosedRequests.Code;
    public const string ReminderLimit = "reminder-limit";
    public const string TemplateNotApplicable = "template-not-applicable";
    public const string AlreadyLinked = "already-linked";
}

public enum TrackingOutcome
{
    Done,

    /// <summary>The same key already did this: the same answer again.</summary>
    Replayed,

    Invalid,

    /// <summary>Missing, a draft, another company's, or outside the user's scope: all the same.</summary>
    NotFound,

    /// <summary>A permission is missing (<see cref="TrackingResult.MissingPermission"/>), for the access log's refusal entry.</summary>
    Refused,

    /// <summary>409 with <see cref="TrackingResult.Code"/>.</summary>
    Conflict,
}

/// <param name="Id">The assignment, reminder or link; null when unassigned.</param>
/// <param name="NextReminderAt">After a reminder, and with <c>reminder-limit</c>: when the next one is possible.</param>
/// <param name="LooksClinical">The reminder's note may hold a medical detail; a warning only, as for messages.</param>
public sealed record TrackingResult(
    TrackingOutcome Outcome,
    int? Id = null,
    string? Code = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? MissingPermission = null,
    DateTimeOffset? NextReminderAt = null,
    bool LooksClinical = false)
{
    public static readonly TrackingResult NotFound = new(TrackingOutcome.NotFound);

    public static TrackingResult Conflict(string code) => new(TrackingOutcome.Conflict, Code: code);

    public static TrackingResult Invalid(FieldErrors errors) => new(TrackingOutcome.Invalid, Errors: errors.ToDictionary());
}

/// <summary>Queued by Send Reminder to Crew. Payload: ids and the template's code only.</summary>
public sealed record CrewReminderRequestedEvent(int ClientId, int RequestId, int ThreadId, int MessageId, int CrewMemberId, string Template)
{
    public const string Type = "CrewReminderRequested";
    public const int PayloadVersion = 1;

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, CommunicationJson.Options));
}

// ---- Links ----

/// <summary>What a linked request is to the one being viewed: the browser's text keys.</summary>
public static class RequestLinkRelations
{
    public const string Related = "related";
    public const string FollowUpOf = "follow-up-of";
    public const string FollowedBy = "followed-by";
    public const string DuplicateOf = "duplicate-of";
    public const string DuplicatedBy = "duplicated-by";
    public const string Replaces = "replaces";
    public const string ReplacedBy = "replaced-by";

    /// <summary>Read from <paramref name="requestId"/>'s side: one row, so the two sides can't disagree.</summary>
    public static string Of(MedicalRequestLink link, int requestId)
    {
        if (!link.Involves(requestId))
        {
            throw new ArgumentException($"The link doesn't involve request {requestId}.", nameof(requestId));
        }

        var from = link.FromRequestId == requestId;
        return link.Type switch
        {
            RequestLinkType.FollowUp => from ? FollowUpOf : FollowedBy,
            RequestLinkType.Duplicate => from ? DuplicateOf : DuplicatedBy,
            RequestLinkType.Replaces => from ? Replaces : ReplacedBy,
            _ => Related,
        };
    }

    /// <summary>Follow-ups, duplicates and replacements are about one crew member; related requests can be anyone's.</summary>
    public static bool NeedsSameCrew(RequestLinkType type) => type != RequestLinkType.Related;
}

// ---- Reminders ----

/// <summary>The reminder's templates: their codes, when each applies, and their fixed texts, which say nothing clinical.</summary>
public static class CrewReminderTemplates
{
    public static string Code(CrewReminderTemplate template) => template switch
    {
        CrewReminderTemplate.Appointment => "appointment",
        CrewReminderTemplate.Documents => "documents",
        _ => "contact-us",
    };

    public static CrewReminderTemplate? Parse(string? code) =>
        Enum.GetValues<CrewReminderTemplate>().Select(t => (CrewReminderTemplate?)t).FirstOrDefault(t => Code(t!.Value) == code);

    /// <param name="documentsOutstanding">A needed request document is missing or was rejected (<see cref="RequestIssueRules.Documents"/>).</param>
    public static bool Applies(CrewReminderTemplate template, MedicalRequestStage stage, bool documentsOutstanding) =>
        RequestActionPolicy.IsOpen(stage) && template switch
        {
            CrewReminderTemplate.Appointment => stage == MedicalRequestStage.Scheduled,
            CrewReminderTemplate.Documents => documentsOutstanding,
            _ => true,
        };

    /// <summary>The message: the template's text, then the note on its own line.</summary>
    public static string Body(CrewReminderTemplate template, TrackedRequest request, string? note)
    {
        var text = template switch
        {
            CrewReminderTemplate.Appointment => request is { AppointmentDate: { } date, ClinicName: { } clinic }
                ? string.Create(CultureInfo.InvariantCulture,
                    $"Reminder: your appointment at {clinic} is on {date:d MMMM yyyy}{(request.AppointmentTime is { } time ? $" at {time:HH:mm}" : "")}. Please arrive on time, and tell us early if you can't come.")
                : "Reminder: you have an appointment at the clinic. Please arrive on time, and tell us early if you can't come.",
            CrewReminderTemplate.Documents =>
                "Reminder: we still need one or more documents for your request. Please send them to us as soon as you can.",
            _ => "Reminder: please contact us about your request as soon as you can.",
        };
        return note is null ? text : $"{text}\n\n{note}";
    }
}

// ---- The store ----

/// <summary>A submitted request in the viewer's scope, as the commands read it under its lock.</summary>
public sealed record TrackedRequest(
    int Id,
    int ClientId,
    MedicalRequestStage Stage,
    int CrewMemberId,
    DateOnly? AppointmentDate = null,
    TimeOnly? AppointmentTime = null,
    string? ClinicName = null);

/// <summary>The commands' database work (Infrastructure), limited to the session's company by the query filter.</summary>
public interface ITrackingStore
{
    Task<ITrackingSession> BeginAsync(CancellationToken cancellationToken);
}

/// <summary>One transaction. Disposing without committing (on <see cref="Communication"/>) rolls back.</summary>
public interface ITrackingSession : IAsyncDisposable
{
    /// <summary>The same transaction for messages; its Add, Save and Commit serve every command here.</summary>
    ICommunicationSession Communication { get; }

    /// <summary>
    /// Locks the requests (<c>FOR UPDATE</c>, by ascending id, so two commands never wait for each other) and returns the
    /// ones in the viewer's <see cref="RequestScope.Accessible"/> scope, by id. The store completes the viewer's units.
    /// </summary>
    Task<IReadOnlyDictionary<int, TrackedRequest>> LockAsync(
        IReadOnlyCollection<int> requestIds, RequestScopeViewer viewer, CancellationToken cancellationToken);

    /// <summary>The request's open assignment, for update.</summary>
    Task<MedicalRequestAssignment?> OpenAssignmentAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>The assignment a key made or ended.</summary>
    Task<MedicalRequestAssignment?> AssignmentByKeyAsync(Guid key, CancellationToken cancellationToken);

    /// <summary>An active user of the company who holds medical-requests.view.</summary>
    Task<bool> AssignableAsync(int userId, CancellationToken cancellationToken);

    /// <summary>The request's most recent reminder, whoever sent it.</summary>
    Task<MedicalRequestCrewReminder?> LastReminderAsync(int requestId, CancellationToken cancellationToken);

    Task<MedicalRequestCrewReminder?> ReminderByKeyAsync(Guid key, CancellationToken cancellationToken);

    /// <summary>The request's requirements snapshot and documents, for <see cref="RequestIssueRules.Documents"/>.</summary>
    Task<(IReadOnlyList<RequirementData> Requirements, IReadOnlyList<ReviewDocumentData> Documents)> DocumentsAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>The active link between two requests, in either direction.</summary>
    Task<MedicalRequestLink?> ActiveLinkAsync(int requestId, int otherRequestId, CancellationToken cancellationToken);

    /// <summary>The link as stored now, removed or not: read again under the locks, never from an earlier read.</summary>
    Task<MedicalRequestLink?> LinkAsync(int linkId, CancellationToken cancellationToken);

    /// <summary>The link a key made.</summary>
    Task<MedicalRequestLink?> LinkByKeyAsync(Guid key, CancellationToken cancellationToken);
}

// ---- The commands ----

public interface ITrackingCommands
{
    Task<TrackingResult> AssignAsync(int requestId, AssignInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<TrackingResult> RemindCrewAsync(int requestId, CrewReminderInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<TrackingResult> LinkAsync(int requestId, LinkInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<TrackingResult> UnlinkAsync(int requestId, int linkId, string? idempotencyKey, CancellationToken cancellationToken);
}

/// <summary>
/// The commands, each in one transaction: the permission; the input; the lock and the scope; the key (a replay answers
/// the same again); the status; the change with its journal row and notifications. Anything refused saves nothing.
/// </summary>
public sealed class TrackingCommandService(
    ITrackingStore store,
    IRequestJournal journal,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : ITrackingCommands
{
    public const string NoteTooLong = "Use at most 500 characters.";
    public const string NotAssignable = "Choose an active user who can view medical requests.";
    public const string ChooseTemplate = "Choose what the reminder is about.";
    public const string ChooseRequest = "Choose the request to link to.";
    public const string ChooseLinkType = "Choose how the requests are linked.";
    public const string OtherNotFound = "No request found in your access scope.";
    public const string SameRequest = "A request can't be linked to itself.";
    public const string SameCrewNeeded = "This link needs two requests of the same crew member.";
    public const string KeyUsed = "This Idempotency-Key was already used for another action. Send a new one.";

    public async Task<TrackingResult> AssignAsync(int requestId, AssignInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (Start([Permissions.MedicalRequestsAssign], out var userId) is { } refused)
        {
            return refused;
        }

        var errors = new FieldErrors();
        var key = Key(idempotencyKey, errors);
        var note = Note(input.Note, MedicalRequestAssignment.NoteMaxLength, errors);
        if (!errors.IsEmpty)
        {
            return TrackingResult.Invalid(errors);
        }

        await using var session = await store.BeginAsync(cancellationToken);
        if (await LockAsync(session, requestId, userId, cancellationToken) is not { } request)
        {
            return TrackingResult.NotFound;
        }

        if (await session.AssignmentByKeyAsync(key, cancellationToken) is { } earlier)
        {
            // A key that made a row assigned someone; one that only ended a row unassigned.
            int? madeFor = earlier.IdempotencyKey == key ? earlier.AssigneeUserId : null;
            return earlier.MedicalRequestId == requestId && madeFor == input.AssigneeUserId
                ? new TrackingResult(TrackingOutcome.Replayed, madeFor is null ? null : earlier.Id)
                : KeyReused(errors);
        }

        if (!RequestActionPolicy.IsOpen(request.Stage))
        {
            return TrackingResult.Conflict(TrackingCodes.RequestClosed);
        }

        var current = await session.OpenAssignmentAsync(requestId, cancellationToken);
        if (current?.AssigneeUserId != input.PreviousAssigneeUserId)
        {
            return TrackingResult.Conflict(TrackingCodes.Stale);
        }

        if (current?.AssigneeUserId == input.AssigneeUserId)
        {
            return new TrackingResult(TrackingOutcome.Done, current?.Id);
        }

        if (input.AssigneeUserId is { } chosen && !await session.AssignableAsync(chosen, cancellationToken))
        {
            errors.Add(TrackingFields.Assignee, NotAssignable);
            return TrackingResult.Invalid(errors);
        }

        var now = clock.GetUtcNow();
        if (current is not null)
        {
            current.End(userId, now, key);
            Notify(session, request, current.AssigneeUserId, NotificationKind.RequestUnassigned, userId);
            // Saved first: a request has one open assignment at a time.
            await session.Communication.SaveAsync(cancellationToken);
        }

        MedicalRequestAssignment? made = null;
        if (input.AssigneeUserId is { } assignee)
        {
            made = new MedicalRequestAssignment
            {
                ClientId = request.ClientId,
                MedicalRequestId = requestId,
                AssigneeUserId = assignee,
                AssignedBy = userId,
                AssignedAt = now,
                Note = note,
                IdempotencyKey = key,
            };
            session.Communication.Add(made);
            Notify(session, request, assignee, NotificationKind.RequestAssigned, userId);
        }

        var change = made is null ? "unassigned" : current is null ? "assigned" : "reassigned";
        journal.Append(RequestEventDraft.Of(requestId, RequestEventCodes.AssignmentChanged, (EventParams.Change, change)));
        await session.Communication.CommitAsync(cancellationToken);
        return new TrackingResult(TrackingOutcome.Done, made?.Id);
    }

    public async Task<TrackingResult> RemindCrewAsync(int requestId, CrewReminderInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        // It writes to the crew thread, so the sender must be able to read it.
        if (Start([Permissions.MedicalRequestsSendCrewReminder, Permissions.MedicalRequestsViewCommunication], out var userId) is { } refused)
        {
            return refused;
        }

        var errors = new FieldErrors();
        var key = Key(idempotencyKey, errors);
        var note = Note(input.Note, MedicalRequestCrewReminder.NoteMaxLength, errors);
        if (CrewReminderTemplates.Parse(input.Template) is not { } template)
        {
            errors.Add(TrackingFields.Template, ChooseTemplate);
            return TrackingResult.Invalid(errors);
        }

        if (!errors.IsEmpty)
        {
            return TrackingResult.Invalid(errors);
        }

        await using var session = await store.BeginAsync(cancellationToken);
        if (await LockAsync(session, requestId, userId, cancellationToken) is not { } request)
        {
            return TrackingResult.NotFound;
        }

        if (await session.ReminderByKeyAsync(key, cancellationToken) is { } earlier)
        {
            return earlier.MedicalRequestId == requestId && earlier.Template == template
                ? new TrackingResult(TrackingOutcome.Replayed, earlier.Id, NextReminderAt: earlier.NextAt)
                : KeyReused(errors);
        }

        if (!RequestActionPolicy.IsOpen(request.Stage))
        {
            return TrackingResult.Conflict(TrackingCodes.RequestClosed);
        }

        // Read under the request's lock, so two people sending at once can't both pass.
        var now = clock.GetUtcNow();
        if (await session.LastReminderAsync(requestId, cancellationToken) is { } last && now < last.NextAt)
        {
            return TrackingResult.Conflict(TrackingCodes.ReminderLimit) with { NextReminderAt = last.NextAt };
        }

        var outstanding = false;
        if (template == CrewReminderTemplate.Documents)
        {
            var (requirements, documents) = await session.DocumentsAsync(requestId, cancellationToken);
            var (rejected, missing) = RequestIssueRules.Documents(requirements, documents);
            outstanding = rejected || missing;
        }

        if (!CrewReminderTemplates.Applies(template, request.Stage, outstanding))
        {
            return TrackingResult.Conflict(TrackingCodes.TemplateNotApplicable);
        }

        // Always a Standard thread: the fixed text isn't clinical, and a Clinical thread would hide it from colleagues.
        var messages = session.Communication;
        var thread = await messages.ThreadForAsync(requestId, ThreadAudience.Crew, canViewClinical: false, cancellationToken)
            ?? await CommunicationService.StartOutgoingThreadAsync(
                messages, journal, request.ClientId, requestId, ThreadAudience.Crew, userId, request.CrewMemberId, cancellationToken);
        var message = await CommunicationService.AddMessageAsync(
            messages, journal, userId, thread, CrewReminderTemplates.Body(template, request, note), Domain.Auditing.MessageSource.Portal,
            recorded: null, attachmentIds: [], key, now, cancellationToken);
        var code = CrewReminderTemplates.Code(template);
        await CommunicationService.QueueAsync(
            messages, message, new CrewReminderRequestedEvent(request.ClientId, requestId, thread.Id, message.Id, request.CrewMemberId, code).ToOutbox(), now, cancellationToken);
        var reminder = new MedicalRequestCrewReminder
        {
            ClientId = request.ClientId,
            MedicalRequestId = requestId,
            Template = template,
            MessageId = message.Id,
            SentBy = userId,
            SentAt = now,
            IdempotencyKey = key,
        };
        messages.Add(reminder);
        journal.Append(RequestEventDraft.Of(requestId, RequestEventCodes.CrewReminderSent, (EventParams.Kind, code)));
        await messages.CommitAsync(cancellationToken);
        return new TrackingResult(TrackingOutcome.Done, reminder.Id, NextReminderAt: reminder.NextAt, LooksClinical: message.LooksClinical);
    }

    public async Task<TrackingResult> LinkAsync(int requestId, LinkInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (Start([Permissions.MedicalRequestsLink], out var userId) is { } refused)
        {
            return refused;
        }

        var errors = new FieldErrors();
        var key = Key(idempotencyKey, errors);
        // Names only: Enum.TryParse would also take numbers.
        var type = Enum.GetValues<RequestLinkType>().Select(t => (RequestLinkType?)t).FirstOrDefault(t => t.ToString() == input.Type);
        if (type is null)
        {
            errors.Add(TrackingFields.LinkType, ChooseLinkType);
        }

        if (input.RequestId is null)
        {
            errors.Add(TrackingFields.OtherRequest, ChooseRequest);
        }
        else if (input.RequestId == requestId)
        {
            errors.Add(TrackingFields.OtherRequest, SameRequest);
        }

        if (!errors.IsEmpty)
        {
            return TrackingResult.Invalid(errors);
        }

        var otherId = input.RequestId!.Value;
        await using var session = await store.BeginAsync(cancellationToken);
        var requests = await session.LockAsync([requestId, otherId], RequestScopeViewer.From(userId, permissions), cancellationToken);
        if (!requests.TryGetValue(requestId, out var request))
        {
            return TrackingResult.NotFound;
        }

        if (!requests.TryGetValue(otherId, out var other))
        {
            // Out of scope, a draft and missing all read the same.
            errors.Add(TrackingFields.OtherRequest, OtherNotFound);
            return TrackingResult.Invalid(errors);
        }

        if (await session.LinkByKeyAsync(key, cancellationToken) is { } earlier)
        {
            return earlier.FromRequestId == requestId && earlier.ToRequestId == otherId && earlier.Type == type
                ? new TrackingResult(TrackingOutcome.Replayed, earlier.Id)
                : KeyReused(errors);
        }

        if (RequestLinkRelations.NeedsSameCrew(type!.Value) && request.CrewMemberId != other.CrewMemberId)
        {
            errors.Add(TrackingFields.OtherRequest, SameCrewNeeded);
            return TrackingResult.Invalid(errors);
        }

        if (await session.ActiveLinkAsync(requestId, otherId, cancellationToken) is not null)
        {
            return TrackingResult.Conflict(TrackingCodes.AlreadyLinked);
        }

        var link = new MedicalRequestLink
        {
            ClientId = request.ClientId,
            FromRequestId = requestId,
            ToRequestId = otherId,
            Type = type.Value,
            IdempotencyKey = key,
        };
        session.Communication.Add(link);
        JournalBoth(link, RequestEventCodes.LinkCreated);
        await session.Communication.CommitAsync(cancellationToken);
        return new TrackingResult(TrackingOutcome.Done, link.Id);
    }

    public async Task<TrackingResult> UnlinkAsync(int requestId, int linkId, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (Start([Permissions.MedicalRequestsLink], out var userId) is { } refused)
        {
            return refused;
        }

        var errors = new FieldErrors();
        var key = Key(idempotencyKey, errors);
        if (!errors.IsEmpty)
        {
            return TrackingResult.Invalid(errors);
        }

        await using var session = await store.BeginAsync(cancellationToken);
        if (await session.LinkAsync(linkId, cancellationToken) is not { } found || !found.Involves(requestId))
        {
            return TrackingResult.NotFound;
        }

        // Both requests, as for linking: a link to a request the user can't open isn't shown to them.
        var requests = await session.LockAsync([found.FromRequestId, found.ToRequestId], RequestScopeViewer.From(userId, permissions), cancellationToken);
        if (requests.Count != 2)
        {
            return TrackingResult.NotFound;
        }

        // Read again under the locks: someone may have removed it meanwhile.
        if (await session.LinkAsync(linkId, cancellationToken) is not { } link)
        {
            return TrackingResult.NotFound;
        }

        if (!link.IsActive)
        {
            return link.RemovedIdempotencyKey == key ? new TrackingResult(TrackingOutcome.Replayed, link.Id) : TrackingResult.NotFound;
        }

        link.Remove(userId, clock.GetUtcNow(), key);
        JournalBoth(link, RequestEventCodes.LinkRemoved);
        await session.Communication.CommitAsync(cancellationToken);
        return new TrackingResult(TrackingOutcome.Done, link.Id);
    }

    /// <summary>A row on each request, from its own side, without the other's number: a reader of one may not open the other.</summary>
    private void JournalBoth(MedicalRequestLink link, string code)
    {
        foreach (var id in new[] { link.FromRequestId, link.ToRequestId })
        {
            journal.Append(RequestEventDraft.Of(id, code, (EventParams.Kind, RequestLinkRelations.Of(link, id))));
        }
    }

    private static void Notify(ITrackingSession session, TrackedRequest request, int toUserId, NotificationKind kind, int byUserId)
    {
        if (toUserId != byUserId)
        {
            session.Communication.Add(new InAppNotification { ClientId = request.ClientId, UserId = toUserId, Kind = kind, MedicalRequestId = request.Id });
        }
    }

    /// <summary>Checked before anything is read: a user, and the permissions.</summary>
    private TrackingResult? Start(IReadOnlyList<string> needed, out int userId)
    {
        userId = currentUser.UserId ?? 0;
        if (currentUser.UserId is null)
        {
            return TrackingResult.NotFound;
        }

        return needed.FirstOrDefault(p => !permissions.Has(p)) is { } missing
            ? new TrackingResult(TrackingOutcome.Refused, MissingPermission: missing)
            : null;
    }

    private async Task<TrackedRequest?> LockAsync(ITrackingSession session, int requestId, int userId, CancellationToken cancellationToken) =>
        (await session.LockAsync([requestId], RequestScopeViewer.From(userId, permissions), cancellationToken)).GetValueOrDefault(requestId);

    private static Guid Key(string? idempotencyKey, FieldErrors errors)
    {
        if (Guid.TryParseExact(idempotencyKey?.Trim(), "D", out var key) && key != Guid.Empty)
        {
            return key;
        }

        errors.Add(ActionFields.IdempotencyKey, CommunicationService.IdempotencyKeyRequired);
        return Guid.Empty;
    }

    private static TrackingResult KeyReused(FieldErrors errors)
    {
        errors.Add(ActionFields.IdempotencyKey, KeyUsed);
        return TrackingResult.Invalid(errors);
    }

    private static string? Note(string? input, int maxLength, FieldErrors errors)
    {
        var note = MessageText.Normalize(input);
        if (note?.Length > maxLength)
        {
            errors.Add(TrackingFields.Note, NoteTooLong);
        }

        return note;
    }
}
