using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Messaging;

namespace ImmunoCare.Application.Approvals;

// Asking, answering and withdrawing a clarification (medical-request-actions.md, Part 3, decisions 5 and 8). Each command
// is one transaction under the request's row lock, which approve and reject also take: the first one wins. The texts are
// never logged, audited or put in the outbox.

/// <param name="RecipientUserIds">The people it is for; nobody is added by the server.</param>
/// <param name="CrewUpdate">Also queue the fixed update to the crew member; needs medical-requests.send-external-update.</param>
public sealed record ClarificationDraftInput(
    string? ReasonCode, string? Message, IReadOnlyList<int>? RecipientUserIds, IReadOnlyList<int>? AttachmentIds, bool? CrewUpdate);

/// <param name="Version">The request's version the question is about.</param>
public sealed record SendClarificationInput(
    uint? Version, string? ReasonCode, string? Message, IReadOnlyList<int>? RecipientUserIds, IReadOnlyList<int>? AttachmentIds, bool? CrewUpdate);

/// <param name="Version">The clarification's own version.</param>
/// <param name="Message">Optional when the request was revised since the question.</param>
public sealed record RespondClarificationInput(uint? Version, string? Message, IReadOnlyList<int>? AttachmentIds);

/// <param name="Version">The clarification's own version.</param>
public sealed record WithdrawClarificationInput(uint? Version);

public static class ClarificationFields
{
    public const string Version = "version";
    public const string Reason = "reasonCode";
    public const string Message = "message";
    public const string Recipients = "recipientUserIds";
    public const string Attachments = "attachmentIds";
    public const string IdempotencyKey = "idempotencyKey";
}

public enum ClarificationOutcome
{
    Done,

    /// <summary>The same key already did this: the same answer again.</summary>
    Replayed,

    /// <summary>400: field errors, some with a code.</summary>
    Invalid,

    /// <summary>Missing, a draft request, another company's, or one the user can't open: all the same.</summary>
    NotFound,

    /// <summary>403: a permission is missing (<see cref="ClarificationResult.MissingPermission"/>).</summary>
    Refused,

    /// <summary>403 with <see cref="ClarificationResult.Code"/>: the user's own request, or not theirs to answer.</summary>
    NotAllowed,

    /// <summary>409 with <see cref="ClarificationResult.Code"/>.</summary>
    Conflict,
}

/// <param name="Id">The clarification.</param>
/// <param name="Decision">With <c>already-decided</c>: whose decision came first.</param>
/// <param name="SuggestEscalation">With <c>clarification-limit</c>.</param>
/// <param name="LooksClinical">The text may hold a medical detail; a warning only, as for messages.</param>
/// <param name="Refusal">For <see cref="ClarificationOutcome.NotAllowed"/>: the access log's detail, ids and codes only.</param>
public sealed record ClarificationResult(
    ClarificationOutcome Outcome,
    int? Id = null,
    string? Code = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? MissingPermission = null,
    RequestDecisionFact? Decision = null,
    bool SuggestEscalation = false,
    bool LooksClinical = false,
    string? Refusal = null)
{
    public static readonly ClarificationResult NotFound = new(ClarificationOutcome.NotFound);

    public static ClarificationResult Conflict(string code) => new(ClarificationOutcome.Conflict, Code: code);

    public static ClarificationResult Invalid(FieldErrors errors, string? code = null) => new(ClarificationOutcome.Invalid, Code: code, Errors: errors.ToDictionary());
}

/// <summary>The clarifications' database work (Infrastructure), limited to the session's client.</summary>
public interface IClarificationStore
{
    /// <summary>
    /// Starts the transaction and locks the request's row until it ends; null when the viewer can't open the request, by
    /// <see cref="RequestAccessRules"/>, or it is a draft. Disposing without a commit rolls back.
    /// </summary>
    Task<IClarificationSession?> BeginAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken);
}

/// <summary>One clarification transaction. <see cref="Communication"/> adds, saves and commits everything in it.</summary>
public interface IClarificationSession : IAsyncDisposable
{
    ClarifiableRequest Request { get; }

    /// <summary>
    /// The same transaction, for the thread. "The request's approver thread" never finds a clarification's.
    /// </summary>
    ICommunicationSession Communication { get; }

    /// <summary>The request's clarifications with their recipients, oldest first, without drafts.</summary>
    Task<IReadOnlyList<RequestClarification>> SentAsync(CancellationToken cancellationToken);

    /// <summary>The user's draft for this request; null without one.</summary>
    Task<RequestClarification?> DraftAsync(int userId, CancellationToken cancellationToken);

    void Remove(RequestClarification draft);

    /// <summary>The decision on the new request; null without one.</summary>
    Task<RequestDecisionFact?> DecisionAsync(CancellationToken cancellationToken);

    /// <summary>Whether it is one of the company's active clarification reasons.</summary>
    Task<bool> ReasonExistsAsync(string reasonCode, CancellationToken cancellationToken);

    /// <summary>The company's users among <paramref name="userIds"/>; unknown ids are left out.</summary>
    Task<IReadOnlyList<ClarificationPerson>> PeopleAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken);

    /// <summary>Whether the details were edited, or a request document was added, since then.</summary>
    Task<bool> RevisedSinceAsync(DateTimeOffset since, CancellationToken cancellationToken);
}

public interface IClarificationCommands
{
    /// <summary>Saves the user's one draft for the request; the last save wins.</summary>
    Task<ClarificationResult> SaveDraftAsync(int requestId, ClarificationDraftInput input, CancellationToken cancellationToken);

    /// <summary>Deletes the user's draft; done as well when there is none.</summary>
    Task<ClarificationResult> DiscardDraftAsync(int requestId, CancellationToken cancellationToken);

    Task<ClarificationResult> SendAsync(int requestId, SendClarificationInput input, string? idempotencyKey, CancellationToken cancellationToken);

    /// <summary>The first answer wins; it gives the request back to everyone who can approve it.</summary>
    Task<ClarificationResult> RespondAsync(int requestId, int clarificationId, RespondClarificationInput input, string? idempotencyKey, CancellationToken cancellationToken);

    /// <summary>Anyone who could decide the request may take the question back, so it never waits for someone who is away.</summary>
    Task<ClarificationResult> WithdrawAsync(int requestId, int clarificationId, WithdrawClarificationInput input, string? idempotencyKey, CancellationToken cancellationToken);
}

public sealed class ClarificationCommandService(
    IClarificationStore store,
    IWorkingCalendars calendars,
    IRequestJournal journal,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    ClarificationSettings settings,
    TimeProvider clock) : IClarificationCommands
{
    public const int MaxRecipients = 20;
    public const string ReasonRequired = "Choose what needs clarification.";
    public const string MessageRequired = "Write the message.";
    public const string RecipientsRequired = "Choose at least one person.";
    public const string NobodyCanAnswer = "Choose at least one person who can answer clarifications.";
    public const string RecipientNotAllowed = "One of these people can't receive this clarification.";
    public const string AnswerRequired = "Write an answer, or revise the request first.";
    public const string AttachmentsNeedMessage = "Write a message to go with the files.";
    public const string KeyUsed = "This key was already used for something else.";
    public static readonly string MessageTooLong = $"Use at most {RequestClarification.MessageMaxLength} characters.";
    public static readonly string TooManyRecipients = $"Choose at most {MaxRecipients} people.";
    public static readonly string TooManyAttachments = $"Attach at most {CommunicationMessageAttachment.MaxPerMessage} files.";

    private static readonly string[] AskPermissions = [Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewCommunication];

    public async Task<ClarificationResult> SaveDraftAsync(int requestId, ClarificationDraftInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (Start(AskPermissions, out var userId) is { } refused)
        {
            return refused;
        }

        var errors = new FieldErrors();
        var content = Read(input.ReasonCode, input.Message, input.RecipientUserIds, input.AttachmentIds, errors);
        if (!errors.IsEmpty)
        {
            return ClarificationResult.Invalid(errors);
        }

        await using var session = await store.BeginAsync(requestId, Viewer(userId), cancellationToken);
        if (session is null)
        {
            return ClarificationResult.NotFound;
        }

        if (ClarificationRules.WhyNotDecide(session.Request, userId) is { } why)
        {
            return await CannotAskAsync(session, why, "save a clarification draft", cancellationToken);
        }

        if (await CheckAsync(session, content, userId, complete: false, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var draft = await session.DraftAsync(userId, cancellationToken);
        if (draft is null)
        {
            draft = RequestClarification.StartDraft(session.Request.ClientId, requestId, userId);
            session.Communication.Add(draft);
        }

        draft.SaveDraft(content.ReasonCode, content.Message, content.Recipients, content.Attachments, input.CrewUpdate == true);
        await session.Communication.CommitAsync(cancellationToken);
        return new ClarificationResult(ClarificationOutcome.Done, draft.Id, LooksClinical: LooksClinical(content.Message));
    }

    public async Task<ClarificationResult> DiscardDraftAsync(int requestId, CancellationToken cancellationToken)
    {
        if (Start(AskPermissions, out var userId) is { } refused)
        {
            return refused;
        }

        await using var session = await store.BeginAsync(requestId, Viewer(userId), cancellationToken);
        if (session is null)
        {
            return ClarificationResult.NotFound;
        }

        // Possible whatever became of the request: a draft is only its writer's.
        if (await session.DraftAsync(userId, cancellationToken) is { } draft)
        {
            session.Remove(draft);
            await session.Communication.CommitAsync(cancellationToken);
        }

        return new ClarificationResult(ClarificationOutcome.Done);
    }

    public async Task<ClarificationResult> SendAsync(int requestId, SendClarificationInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var crewUpdate = input.CrewUpdate == true;
        if (Start(crewUpdate ? [.. AskPermissions, Permissions.MedicalRequestsSendExternalUpdate] : AskPermissions, out var userId) is { } refused)
        {
            return refused;
        }

        var errors = new FieldErrors();
        var key = Key(idempotencyKey, errors);
        RequireVersion(input.Version, errors);
        var content = Read(input.ReasonCode, input.Message, input.RecipientUserIds, input.AttachmentIds, errors);
        if (content.ReasonCode is null)
        {
            errors.Add(ClarificationFields.Reason, ReasonRequired);
        }

        if (content.Message is null)
        {
            errors.Add(ClarificationFields.Message, MessageRequired);
        }

        if (content.Recipients.Count == 0)
        {
            errors.Add(ClarificationFields.Recipients, RecipientsRequired);
        }

        if (!errors.IsEmpty)
        {
            return ClarificationResult.Invalid(errors, content.Recipients.Count == 0 ? ClarificationCodes.NoRecipients : null);
        }

        await using var session = await store.BeginAsync(requestId, Viewer(userId), cancellationToken);
        if (session is null)
        {
            return ClarificationResult.NotFound;
        }

        var request = session.Request;
        var sent = await session.SentAsync(cancellationToken);
        if (UsedKey(sent, key) is { } earlier)
        {
            return earlier.IdempotencyKey == key && earlier.RequestedBy == userId
                ? new ClarificationResult(ClarificationOutcome.Replayed, earlier.Id)
                : KeyReused();
        }

        if (ClarificationRules.WhyNot(request, userId, sent, settings) is { } why)
        {
            return await CannotAskAsync(session, why, "request a clarification", cancellationToken);
        }

        if (request.Version != input.Version)
        {
            return ClarificationResult.Conflict(ClarificationCodes.StaleVersion);
        }

        if (await CheckAsync(session, content, userId, complete: true, cancellationToken) is { } invalid)
        {
            return invalid;
        }

        var now = clock.GetUtcNow();
        foreach (var answered in sent.Where(c => c.Status == ClarificationStatus.Answered))
        {
            journal.Append(ClarificationRules.Close(answered, userId, now, ClarificationEnd.NewRound));
        }

        var messages = session.Communication;
        var round = ClarificationRules.RoundsUsed(sent) + 1;
        var thread = await StartThreadAsync(messages, request, round, [userId, .. content.Recipients], cancellationToken);
        var message = await CommunicationService.AddMessageAsync(
            messages, journal, userId, thread, content.Message!, MessageSource.Portal, recorded: null, content.Attachments, key: null, now, cancellationToken);

        var clarification = await session.DraftAsync(userId, cancellationToken);
        if (clarification is null)
        {
            clarification = RequestClarification.StartDraft(request.ClientId, requestId, userId);
            messages.Add(clarification);
        }

        var dueAt = WorkingHours.Add(await calendars.GetAsync(cancellationToken), now, settings.ResponseWorkingHours);
        clarification.Send(round, content.ReasonCode!, content.Recipients, thread.Id, message.Id, now, dueAt, key);
        await messages.SaveAsync(cancellationToken);

        foreach (var recipient in content.Recipients)
        {
            Notify(messages, clarification, recipient, NotificationKind.ClarificationRequested, message.Id);
        }

        Queue(messages, request.ClientId, new ClarificationRequestedEvent(request.ClientId, requestId, clarification.Id, thread.Id, message.Id, content.Recipients).ToOutbox(), now);
        journal.Append(ClarificationRules.Event(
            clarification,
            RequestEventCodes.ClarificationRequested,
            (EventParams.ReasonCode, clarification.ReasonCode),
            (EventParams.Recipients, content.Recipients.Count)));
        if (crewUpdate)
        {
            await UpdateCrewAsync(messages, request, userId, now, cancellationToken);
        }

        await messages.CommitAsync(cancellationToken);
        return new ClarificationResult(ClarificationOutcome.Done, clarification.Id, LooksClinical: message.LooksClinical);
    }

    public async Task<ClarificationResult> RespondAsync(
        int requestId, int clarificationId, RespondClarificationInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (Start([Permissions.MedicalRequestsRespondClarification, Permissions.MedicalRequestsViewCommunication], out var userId) is { } refused)
        {
            return refused;
        }

        var errors = new FieldErrors();
        var key = Key(idempotencyKey, errors);
        RequireVersion(input.Version, errors);
        var text = MessageText.Normalize(input.Message);
        var attachments = Attachments(input.AttachmentIds, errors);
        if (text?.Length > CommunicationMessage.BodyMaxLength)
        {
            errors.Add(ClarificationFields.Message, CommunicationService.BodyTooLong);
        }
        else if (text is null && attachments.Count > 0)
        {
            errors.Add(ClarificationFields.Message, AttachmentsNeedMessage);
        }

        if (!errors.IsEmpty)
        {
            return ClarificationResult.Invalid(errors);
        }

        await using var session = await store.BeginAsync(requestId, Viewer(userId), cancellationToken);
        if (session is null || (await session.SentAsync(cancellationToken)) is not { } sent
            || sent.FirstOrDefault(c => c.Id == clarificationId) is not { } clarification)
        {
            return ClarificationResult.NotFound;
        }

        if (!ClarificationRules.MayAnswer(userId, session.Request.Submitter, clarification.Recipients.Select(r => r.UserId)))
        {
            return NotAllowed(requestId, "answer a clarification", ClarificationCodes.NotRecipient);
        }

        if (UsedKey(sent, key) is { } earlier)
        {
            return earlier == clarification && clarification.AnswerIdempotencyKey == key && clarification.AnsweredBy == userId
                ? new ClarificationResult(ClarificationOutcome.Replayed, clarification.Id)
                : KeyReused();
        }

        if (WhyNotOpen(session.Request, clarification, input.Version) is { } conflict)
        {
            return conflict;
        }

        var revised = await session.RevisedSinceAsync(clarification.SentAt!.Value, cancellationToken);
        if (text is null && !revised)
        {
            errors.Add(ClarificationFields.Message, AnswerRequired);
            return ClarificationResult.Invalid(errors);
        }

        var messages = session.Communication;
        if (!await AttachmentsUsableAsync(messages, requestId, userId, attachments, errors, cancellationToken))
        {
            return ClarificationResult.Invalid(errors);
        }

        var now = clock.GetUtcNow();
        CommunicationMessage? message = null;
        if (text is not null)
        {
            if (await messages.ThreadAsync(clarification.ThreadId!.Value, cancellationToken) is not { } thread)
            {
                return ClarificationResult.NotFound;
            }

            // The requester can answer without having been chosen in Send To.
            if (!(await messages.ParticipantUserIdsAsync(thread.Id, cancellationToken)).Contains(userId))
            {
                messages.Add(CommunicationParticipant.ForUser(thread.ClientId, thread.Id, userId));
            }

            // An answer always counts, even in a thread someone closed.
            if (thread.Status == ThreadStatus.Closed)
            {
                thread.Reopen();
            }

            message = await CommunicationService.AddMessageAsync(
                messages, journal, userId, thread, text, MessageSource.Portal, recorded: null, attachments, key: null, now, cancellationToken);
        }

        clarification.Answer(userId, now, message?.Id, revised, key);
        Notify(messages, clarification, clarification.RequestedBy, NotificationKind.ClarificationAnswered, message?.Id);
        Queue(
            messages,
            clarification.ClientId,
            new ClarificationAnsweredEvent(clarification.ClientId, requestId, clarification.Id, clarification.ThreadId!.Value, message?.Id, userId).ToOutbox(),
            now);
        journal.Append(ClarificationRules.Event(
            clarification, RequestEventCodes.ClarificationAnswered, (EventParams.Change, revised ? message is null ? "revised" : "replied-and-revised" : "replied")));
        await messages.CommitAsync(cancellationToken);
        return new ClarificationResult(ClarificationOutcome.Done, clarification.Id, LooksClinical: message?.LooksClinical == true);
    }

    public async Task<ClarificationResult> WithdrawAsync(
        int requestId, int clarificationId, WithdrawClarificationInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        if (Start([Permissions.MedicalRequestsApprove], out var userId) is { } refused)
        {
            return refused;
        }

        var errors = new FieldErrors();
        var key = Key(idempotencyKey, errors);
        RequireVersion(input.Version, errors);
        if (!errors.IsEmpty)
        {
            return ClarificationResult.Invalid(errors);
        }

        await using var session = await store.BeginAsync(requestId, Viewer(userId), cancellationToken);
        if (session is null || (await session.SentAsync(cancellationToken)) is not { } sent
            || sent.FirstOrDefault(c => c.Id == clarificationId) is not { } clarification)
        {
            return ClarificationResult.NotFound;
        }

        if (session.Request.Submitter == userId)
        {
            return NotAllowed(requestId, "withdraw a clarification", ClarificationCodes.OwnRequest);
        }

        if (UsedKey(sent, key) is { } earlier)
        {
            return earlier == clarification && clarification.WithdrawIdempotencyKey == key && clarification.EndedBy == userId
                ? new ClarificationResult(ClarificationOutcome.Replayed, clarification.Id)
                : KeyReused();
        }

        if (WhyNotOpen(session.Request, clarification, input.Version) is { } conflict)
        {
            return conflict;
        }

        var now = clock.GetUtcNow();
        clarification.Withdraw(userId, now, key);
        foreach (var person in clarification.Recipients.Select(r => r.UserId).Append(clarification.RequestedBy).Distinct().Where(id => id != userId))
        {
            Notify(session.Communication, clarification, person, NotificationKind.ClarificationWithdrawn, null);
        }

        Queue(
            session.Communication,
            clarification.ClientId,
            new ClarificationWithdrawnEvent(clarification.ClientId, requestId, clarification.Id, clarification.ThreadId!.Value, userId).ToOutbox(),
            now);
        journal.Append(ClarificationRules.Event(clarification, RequestEventCodes.ClarificationWithdrawn));
        await session.Communication.CommitAsync(cancellationToken);
        return new ClarificationResult(ClarificationOutcome.Done, clarification.Id);
    }

    // ---- What is asked ----

    private sealed record Content(string? ReasonCode, string? Message, IReadOnlyList<int> Recipients, IReadOnlyList<int> Attachments);

    private static Content Read(string? reasonCode, string? message, IReadOnlyList<int>? recipientUserIds, IReadOnlyList<int>? attachmentIds, FieldErrors errors)
    {
        var text = MessageText.Normalize(message);
        if (text?.Length > RequestClarification.MessageMaxLength)
        {
            errors.Add(ClarificationFields.Message, MessageTooLong);
        }

        var recipients = (recipientUserIds ?? []).Distinct().ToList();
        if (recipients.Count > MaxRecipients)
        {
            errors.Add(ClarificationFields.Recipients, TooManyRecipients);
        }

        return new Content(string.IsNullOrWhiteSpace(reasonCode) ? null : reasonCode.Trim(), text, recipients, Attachments(attachmentIds, errors));
    }

    private static List<int> Attachments(IReadOnlyList<int>? ids, FieldErrors errors)
    {
        var attachments = (ids ?? []).Distinct().ToList();
        if (attachments.Count > CommunicationMessageAttachment.MaxPerMessage)
        {
            errors.Add(ClarificationFields.Attachments, TooManyAttachments);
        }

        return attachments;
    }

    /// <summary>The reason, the people and the files against the database; null when all is well.</summary>
    /// <param name="complete">For sending: someone among the people must be able to answer.</param>
    private static async Task<ClarificationResult?> CheckAsync(
        IClarificationSession session, Content content, int userId, bool complete, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        string? code = null;
        if (content.ReasonCode is { } reason && !await session.ReasonExistsAsync(reason, cancellationToken))
        {
            errors.Add(ClarificationFields.Reason, ReasonRequired);
        }

        if (content.Recipients.Count > 0)
        {
            var people = await session.PeopleAsync(content.Recipients, cancellationToken);
            if (people.Count(p => ClarificationRules.MayReceive(p, session.Request, userId)) != content.Recipients.Count)
            {
                errors.Add(ClarificationFields.Recipients, RecipientNotAllowed);
                code = ClarificationCodes.RecipientNotAllowed;
            }
            else if (complete && !people.Any(p => p.CanRespond))
            {
                errors.Add(ClarificationFields.Recipients, NobodyCanAnswer);
                code = ClarificationCodes.NoRecipients;
            }
        }

        await AttachmentsUsableAsync(session.Communication, session.Request.Id, userId, content.Attachments, errors, cancellationToken);
        return errors.IsEmpty ? null : ClarificationResult.Invalid(errors, code);
    }

    /// <summary>The thread is Standard, so a clinical document can't be attached.</summary>
    private static async Task<bool> AttachmentsUsableAsync(
        ICommunicationSession messages, int requestId, int userId, IReadOnlyList<int> attachments, FieldErrors errors, CancellationToken cancellationToken)
    {
        if (attachments.Count == 0
            || (await messages.UsableAttachmentIdsAsync(requestId, userId, allowClinical: false, attachments, cancellationToken)).Count == attachments.Count)
        {
            return true;
        }

        errors.Add(ClarificationFields.Attachments, CommunicationService.AttachmentsUnusable);
        return false;
    }

    // ---- Refusals ----

    private async Task<ClarificationResult> CannotAskAsync(IClarificationSession session, string code, string command, CancellationToken cancellationToken)
    {
        switch (code)
        {
            case ClarificationCodes.OwnRequest:
                return NotAllowed(session.Request.Id, command, code);
            case ClarificationCodes.Limit:
                return new ClarificationResult(ClarificationOutcome.Conflict, Code: code, SuggestEscalation: true);
            case ClarificationCodes.Open:
                return ClarificationResult.Conflict(code);
            default:
                // Closed or past approval: "Already decided by {name}" when someone did.
                return await session.DecisionAsync(cancellationToken) is { } decision
                    ? new ClarificationResult(ClarificationOutcome.Conflict, Code: ClarificationCodes.AlreadyDecided, Decision: decision)
                    : ClarificationResult.Conflict(code);
        }
    }

    private static ClarificationResult? WhyNotOpen(ClarifiableRequest request, RequestClarification clarification, uint? version) =>
        ClosedRequests.IsClosed(request.Stage) ? ClarificationResult.Conflict(ClosedRequests.Code)
        : clarification.Status != ClarificationStatus.Open ? ClarificationResult.Conflict(ClarificationCodes.NotOpen)
        : clarification.Version != version ? ClarificationResult.Conflict(ClarificationCodes.StaleVersion)
        : null;

    private static ClarificationResult NotAllowed(int requestId, string command, string code) =>
        new(ClarificationOutcome.NotAllowed, Code: code, Refusal: $"request {requestId}: {command} refused, {code}");

    private static RequestClarification? UsedKey(IEnumerable<RequestClarification> sent, Guid key) =>
        sent.FirstOrDefault(c => c.IdempotencyKey == key || c.AnswerIdempotencyKey == key || c.WithdrawIdempotencyKey == key);

    private static ClarificationResult KeyReused()
    {
        var errors = new FieldErrors();
        errors.Add(ClarificationFields.IdempotencyKey, KeyUsed);
        return ClarificationResult.Invalid(errors);
    }

    // ---- What is written ----

    private async Task<CommunicationThread> StartThreadAsync(
        ICommunicationSession messages, ClarifiableRequest request, int round, IReadOnlyList<int> userIds, CancellationToken cancellationToken)
    {
        var thread = new CommunicationThread
        {
            ClientId = request.ClientId,
            MedicalRequestId = request.Id,
            Subject = $"Clarification {round}",
            Audience = ThreadAudience.Approver,
            Kind = ThreadKind.Clarification,
            Sensitivity = ThreadSensitivity.Standard,
            Status = ThreadStatus.Open,
        };
        messages.Add(thread);
        await messages.SaveAsync(cancellationToken);
        foreach (var userId in userIds.Distinct())
        {
            messages.Add(CommunicationParticipant.ForUser(request.ClientId, thread.Id, userId));
        }

        CommunicationService.Journal(
            journal, thread, RequestEventCodes.ThreadCreated, (EventParams.Audience, thread.Audience), (EventParams.ThreadSensitivity, thread.Sensitivity));
        return thread;
    }

    /// <summary>Send Update to Crew with a fixed text, as that command writes it; it stays queued until crew can be reached.</summary>
    private async Task UpdateCrewAsync(ICommunicationSession messages, ClarifiableRequest request, int userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var thread = await messages.ThreadForAsync(request.Id, ThreadAudience.Crew, permissions.Has(Permissions.MedicalRequestsViewClinicalDocuments), cancellationToken)
            ?? await CommunicationService.StartOutgoingThreadAsync(
                messages, journal, request.ClientId, request.Id, ThreadAudience.Crew, userId, request.CrewMemberId, cancellationToken);
        var message = await CommunicationService.AddMessageAsync(
            messages, journal, userId, thread, ClarificationTemplates.CrewUpdate(request.RequestNumber), MessageSource.Portal, recorded: null, [], key: null, now, cancellationToken);
        await CommunicationService.QueueAsync(
            messages, message, new CrewUpdateRequestedEvent(request.ClientId, request.Id, thread.Id, message.Id, request.CrewMemberId).ToOutbox(), now, cancellationToken);
        CommunicationService.Journal(journal, thread, RequestEventCodes.CrewUpdateSent, (EventParams.Recipients, 1));
    }

    private static void Notify(ICommunicationSession messages, RequestClarification clarification, int userId, NotificationKind kind, int? messageId) =>
        messages.Add(new InAppNotification
        {
            ClientId = clarification.ClientId,
            UserId = userId,
            Kind = kind,
            MedicalRequestId = clarification.MedicalRequestId,
            ThreadId = clarification.ThreadId,
            MessageId = messageId,
        });

    private static void Queue(ICommunicationSession messages, int clientId, OutboxEvent outbox, DateTimeOffset now) =>
        messages.Add(new OutboxMessage
        {
            ClientId = clientId,
            Type = outbox.Type,
            PayloadVersion = outbox.PayloadVersion,
            Payload = outbox.Payload,
            OccurredAt = now,
        });

    // ---- Shared checks ----

    private ClarificationResult? Start(IReadOnlyList<string> needed, out int userId)
    {
        userId = currentUser.UserId ?? 0;
        if (currentUser.UserId is null)
        {
            return ClarificationResult.NotFound;
        }

        return needed.FirstOrDefault(p => !permissions.Has(p)) is { } missing
            ? new ClarificationResult(ClarificationOutcome.Refused, MissingPermission: missing)
            : null;
    }

    private RequestScopeViewer Viewer(int userId) => RequestScopeViewer.From(userId, permissions);

    private static bool LooksClinical(string? text) => text is not null && CommunicationRules.LooksClinical(ThreadSensitivity.Standard, text);

    private static void RequireVersion(uint? version, FieldErrors errors)
    {
        if (version is null)
        {
            errors.Add(ClarificationFields.Version, MedicalRequestDraftValidator.VersionRequired);
        }
    }

    private static Guid Key(string? idempotencyKey, FieldErrors errors)
    {
        if (Guid.TryParseExact(idempotencyKey?.Trim(), "D", out var key) && key != Guid.Empty)
        {
            return key;
        }

        errors.Add(ClarificationFields.IdempotencyKey, CommunicationService.IdempotencyKeyRequired);
        return Guid.Empty;
    }
}
