using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Api.Hosting;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Net.Http.Headers;

namespace ImmunoCare.Api.Controllers;

/// <summary>Body of <c>POST /api/threads/{threadId}/read</c>.</summary>
public sealed record MarkReadInput(int? LastMessageId);

/// <summary>
/// The Notes &amp; Communication tab (medical-request-detail.md, section 19; decisions B1 to B10). The services decide
/// every rule: who may open the request, ViewCommunication, the thread's sensitivity, the closed-request rules and the
/// versions. This controller only answers and logs:
/// <list type="bullet">
/// <item>Without ViewCommunication every endpoint answers 404, as if the tab didn't exist; a missing write permission
/// (PostMessage, RecordExternalMessage, ManageNoteItems, SendExternalUpdate) answers 403. Both are logged as
/// <c>access.denied</c> with the route and the permission, never the request.</item>
/// <item>A change refused because the request is closed is logged as F2 does for every other command.</item>
/// <item>Commands write their own journal rows (codes and counts, never text); a message file's read and upload are
/// logged against the crew member, never with the file name.</item>
/// </list>
/// Message bodies and note text are never logged here.
/// </summary>
[ApiController]
[Route("api")]
[RequirePermission(Permissions.MedicalRequestsView)]
public sealed class CommunicationController(
    ICommunicationCommands commands,
    ICommunicationQueries queries,
    ICommunicationFiles files,
    IAccessLog accessLog,
    ILogger<CommunicationController> logger) : ControllerBase
{
    // ---- Threads ----

    /// <summary>The threads the viewer can see, newest activity first, with unread counts per audience (B1, B3).</summary>
    /// <param name="audience"><c>InternalTeam</c>, <c>Clinic</c>, <c>Crew</c> or <c>Approver</c>; all when left out.</param>
    [HttpGet("medical-requests/{id:int}/threads")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ThreadsView>> Threads(int id, [FromQuery] string? audience, CancellationToken cancellationToken) =>
        await ReadAsync(await queries.ThreadsAsync(id, audience, cancellationToken), cancellationToken);

    /// <summary>Starts a thread with its participants and first message. Needs PostMessage and the <c>Idempotency-Key</c> header.</summary>
    [HttpPost("medical-requests/{id:int}/threads")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CommunicationChange>> CreateThread(
        int id,
        CreateThreadInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            await commands.CreateThreadAsync(id, input ?? new CreateThreadInput(null, null, null, null, null, null), idempotencyKey, cancellationToken),
            "thread",
            cancellationToken);

    /// <summary>Renames, closes or reopens a thread, or raises it to Clinical (never lowers it). Its creator or Administrator; <c>version</c> is the thread's.</summary>
    [HttpPatch("threads/{threadId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CommunicationChange>> UpdateThread(int threadId, UpdateThreadInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(
            await commands.UpdateThreadAsync(threadId, input ?? new UpdateThreadInput(null, null, null, null), cancellationToken), "thread update", cancellationToken);

    /// <summary>
    /// A page of the thread's messages, oldest first in the page: the newest page, or older ones with <c>before</c>, or the
    /// poll's new ones with <c>after</c> (B7). A retracted message has no body or files.
    /// </summary>
    [HttpGet("threads/{threadId:int}/messages")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MessagesView>> Messages(
        int threadId, [FromQuery] int? before, [FromQuery] int? after, [FromQuery] int? pageSize, CancellationToken cancellationToken) =>
        await ReadAsync(await queries.MessagesAsync(threadId, before, after, pageSize, cancellationToken), cancellationToken);

    /// <summary>
    /// Posts a message, or records one on a clinic contact's or the crew member's behalf (<c>recorded</c>, which also needs
    /// RecordExternalMessage). Needs PostMessage and the <c>Idempotency-Key</c> header.
    /// </summary>
    [HttpPost("threads/{threadId:int}/messages")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CommunicationChange>> PostMessage(
        int threadId,
        PostMessageInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            await commands.PostMessageAsync(threadId, input ?? new PostMessageInput(null, null, null), idempotencyKey, cancellationToken), "message", cancellationToken);

    /// <summary>Marks the thread read up to a message (B1). Journalled once per visit.</summary>
    [HttpPost("threads/{threadId:int}/read")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CommunicationChange>> MarkRead(int threadId, MarkReadInput? input, CancellationToken cancellationToken)
    {
        if (input?.LastMessageId is not { } lastMessageId)
        {
            return Validation(new Dictionary<string, string[]> { ["lastMessageId"] = ["Send the last message read."] }, null);
        }

        return await AnswerAsync(await commands.MarkThreadReadAsync(threadId, lastMessageId, cancellationToken), "read", cancellationToken);
    }

    // ---- Messages ----

    /// <summary>Edits your own message within 15 minutes (B4); the earlier text is kept. <c>version</c> is the message's.</summary>
    [HttpPatch("messages/{messageId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CommunicationChange>> EditMessage(int messageId, EditMessageInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(await commands.EditMessageAsync(messageId, input ?? new EditMessageInput(null, null), cancellationToken), "message edit", cancellationToken);

    /// <summary>Retracts your own message (B4): it shows "Message retracted"; its text stays in the database for audit.</summary>
    [HttpPost("messages/{messageId:int}/retract")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CommunicationChange>> RetractMessage(int messageId, VersionInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(await commands.RetractMessageAsync(messageId, input ?? new VersionInput(null), cancellationToken), "retraction", cancellationToken);

    /// <summary>
    /// Uploads one file for a message (<c>multipart/form-data</c>: <c>file</c>, <c>documentTypeId</c>), with Step 4's
    /// checks. Send its id in the message's <c>attachmentIds</c>; until then nobody can read it. Needs PostMessage. A body
    /// over the limit answers 413 <c>file-too-large</c>.
    /// </summary>
    [HttpPost("medical-requests/{id:int}/message-files")]
    [RequestSizeLimit(AttachmentRules.UploadRequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentRules.UploadRequestLimitBytes)]
    [ReadsFormItself]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<MessageFileUploaded>> UploadFile(int id, CancellationToken cancellationToken)
    {
        IFormCollection form;
        try
        {
            form = Request.HasFormContentType ? await Request.ReadFormAsync(cancellationToken) : FormCollection.Empty;
        }
        catch (Exception e) when (e is BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } or InvalidDataException)
        {
            return Validation(
                new Dictionary<string, string[]> { [AttachmentFields.File] = [AttachmentMessages.FileTooLarge] },
                AttachmentErrorCodes.FileTooLarge,
                StatusCodes.Status413PayloadTooLarge);
        }

        var file = form.Files.GetFile(AttachmentFields.File);
        await using var content = file?.OpenReadStream();
        var result = await files.UploadAsync(
            id, new MessageFileUploadInput(content, file?.FileName, form[AttachmentFields.DocumentTypeId].FirstOrDefault()), cancellationToken);
        switch (result.Outcome)
        {
            case MessageFileOutcome.Uploaded:
                var uploaded = result.File!;
                await TryRecordAsync(
                    new AccessEntry(
                        AccessEvents.DocumentUploaded,
                        SubjectType: SubjectTypes.CrewMember,
                        SubjectIds: [result.CrewMemberId!.Value],
                        Detail: string.Create(CultureInfo.InvariantCulture, $"request {id}, attachment {uploaded.Id}, stage {Domain.Medical.DocumentStage.Communication}")),
                    "a message file upload",
                    cancellationToken);
                return Ok(uploaded);
            case MessageFileOutcome.Invalid:
                return Validation(result.Errors, result.Code);
            case MessageFileOutcome.Refused:
                return await RefusedAsync(result.MissingPermission!, cancellationToken);
            default:
                return RequestNotFound();
        }
    }

    /// <summary>The document types a message file may have: clinical ones only with clinical access. Needs PostMessage.</summary>
    [HttpGet("medical-requests/{id:int}/message-files/document-types")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<DocumentTypeView>>> FileDocumentTypes(int id, CancellationToken cancellationToken) =>
        await ReadAsync(await files.DocumentTypesAsync(id, cancellationToken), cancellationToken);

    /// <summary>
    /// A message's file, <c>inline</c> (the default) or as an <c>attachment</c>. Not found when the thread isn't visible
    /// or the message was retracted. Always logged first, never with the file name; if logging fails, nothing is served.
    /// </summary>
    [HttpGet("messages/{messageId:int}/attachments/{attachmentId:int}/content")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> FileContent(int messageId, int attachmentId, [FromQuery] string? disposition, CancellationToken cancellationToken)
    {
        var mode = disposition?.Trim().ToLowerInvariant() ?? ReviewAttachController.Inline;
        if (mode is not (ReviewAttachController.Inline or ReviewAttachController.Attachment))
        {
            var modelState = new ModelStateDictionary();
            modelState.AddModelError("disposition", "Choose inline or attachment.");
            return ValidationProblem(modelState);
        }

        var read = await files.ContentAsync(messageId, attachmentId, cancellationToken);
        if (read is { MissingPermission: { } missing })
        {
            return await RefusedAsync(missing, cancellationToken);
        }

        if (read?.Value is not { } outcome)
        {
            return FileNotFound();
        }

        if (outcome.Content is not { } content)
        {
            // A clinical document type without the permission (M6): not found, and logged, ids only.
            await accessLog.RecordAsync(
                new AccessEntry(
                    AccessEvents.ClinicalDocumentRefused,
                    SubjectType: SubjectTypes.CrewMember,
                    SubjectIds: [outcome.CrewMemberId],
                    Detail: string.Create(CultureInfo.InvariantCulture, $"request {outcome.RequestId}, message {messageId}, attachment {outcome.AttachmentId}")),
                cancellationToken);
            return FileNotFound();
        }

        await accessLog.RecordAsync(
            new AccessEntry(
                mode == ReviewAttachController.Inline ? AccessEvents.AttachmentViewed : AccessEvents.AttachmentDownloaded,
                SubjectType: SubjectTypes.CrewMember,
                SubjectIds: [content.CrewMemberId],
                Detail: string.Create(CultureInfo.InvariantCulture, $"request {content.DraftId}, message {messageId}, attachment {content.AttachmentId}")),
            cancellationToken);

        var stream = await content.OpenAsync(cancellationToken);
        if (stream is null)
        {
            return FileNotFound();
        }

        var headers = Response.Headers;
        headers[HeaderNames.ContentDisposition] = ReviewAttachController.ContentDisposition(mode, content.FileName);
        headers[HeaderNames.XContentTypeOptions] = "nosniff";
        headers[HeaderNames.CacheControl] = "no-store";
        headers[HeaderNames.ContentSecurityPolicy] = SecurityHeaders.AttachmentContentSecurityPolicy;
        return File(stream, content.ContentType);
    }

    // ---- Notes, actions and decisions ----

    /// <summary>The request's key notes, actions and decisions, newest first, with counts per kind. Items from hidden threads are absent.</summary>
    /// <param name="kind"><c>KeyNote</c>, <c>Action</c> or <c>Decision</c>; all when left out.</param>
    [HttpGet("medical-requests/{id:int}/note-items")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<NoteItemsView>> NoteItems(int id, [FromQuery] string? kind, CancellationToken cancellationToken) =>
        await ReadAsync(await queries.NoteItemsAsync(id, kind, cancellationToken), cancellationToken);

    /// <summary>Adds a key note, action or decision, directly or from a message. Needs ManageNoteItems and the <c>Idempotency-Key</c> header.</summary>
    [HttpPost("medical-requests/{id:int}/note-items")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CommunicationChange>> CreateNoteItem(
        int id,
        NoteItemInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            await commands.CreateNoteItemAsync(id, input ?? new NoteItemInput(null, null, null, null, null), idempotencyKey, cancellationToken), "note item", cancellationToken);

    /// <summary>Changes a note item's text, or an action's assignee, due date or done state. Needs ManageNoteItems; <c>version</c> is the item's.</summary>
    [HttpPatch("note-items/{itemId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CommunicationChange>> UpdateNoteItem(int itemId, UpdateNoteItemInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(
            await commands.UpdateNoteItemAsync(itemId, input ?? new UpdateNoteItemInput(null, null, null, null, null), cancellationToken), "note item update", cancellationToken);

    // ---- Outgoing updates (B6): in the app for approvers and the team, "Queued" for crew ----

    /// <summary>Posts to the request's Crew thread (started on first use) and queues <c>CrewUpdateRequested</c>. Needs SendExternalUpdate.</summary>
    [HttpPost("medical-requests/{id:int}/updates/crew")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CommunicationChange>> SendUpdateToCrew(
        int id,
        OutgoingInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            await commands.SendUpdateToCrewAsync(id, input ?? new OutgoingInput(null), idempotencyKey, cancellationToken), "update to crew", cancellationToken);

    /// <summary>Posts to the Approver thread, notifies the request's approvers in the app, and queues <c>ApproverNotified</c>.</summary>
    [HttpPost("medical-requests/{id:int}/notify-approver")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CommunicationChange>> NotifyApprover(
        int id,
        OutgoingInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            await commands.NotifyApproverAsync(id, input ?? new OutgoingInput(null), idempotencyKey, cancellationToken), "approver notification", cancellationToken);

    /// <summary>Posts to the Internal Team thread, notifies its participants in the app, and queues <c>TeamBroadcast</c>.</summary>
    [HttpPost("medical-requests/{id:int}/broadcast")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CommunicationChange>> Broadcast(
        int id,
        OutgoingInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(await commands.BroadcastAsync(id, input ?? new OutgoingInput(null), idempotencyKey, cancellationToken), "broadcast", cancellationToken);

    // ---- Mentions, notifications and System Notifications ----

    /// <summary>
    /// Users the viewer may mention (B5), names and roles only: on <paramref name="threadId"/>, or in a new thread of
    /// <paramref name="sensitivity"/>. Needs PostMessage.
    /// </summary>
    [HttpGet("medical-requests/{id:int}/mentionable-users")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<PersonView>>> MentionableUsers(
        int id, [FromQuery] string? q, [FromQuery] int? threadId, [FromQuery] string? sensitivity, CancellationToken cancellationToken) =>
        await ReadAsync(await queries.MentionableUsersAsync(id, threadId, sensitivity, q, cancellationToken), cancellationToken);

    /// <summary>
    /// The clinic contacts and crew member a Clinic or Crew thread can include, or a message be recorded from: names and
    /// titles with their ids. Needs PostMessage or RecordExternalMessage.
    /// </summary>
    [HttpGet("medical-requests/{id:int}/contacts")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<PersonView>>> Contacts(int id, CancellationToken cancellationToken) =>
        await ReadAsync(await queries.ContactsAsync(id, cancellationToken), cancellationToken);

    /// <summary>The current user's mentions and notifications for the request, newest first.</summary>
    [HttpGet("me/notifications")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<NotificationView>>> Notifications([FromQuery] int? requestId, CancellationToken cancellationToken)
    {
        if (requestId is not { } id)
        {
            return Validation(new Dictionary<string, string[]> { ["requestId"] = ["Choose a request."] }, null);
        }

        return await ReadAsync(await queries.NotificationsAsync(id, cancellationToken), cancellationToken);
    }

    /// <summary>Marks one of your notifications read.</summary>
    [HttpPost("me/notifications/{notificationId:int}/read")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<NotificationReadChange>> MarkNotificationRead(int notificationId, CancellationToken cancellationToken) =>
        await AnswerAsync(await commands.MarkNotificationReadAsync(notificationId, cancellationToken), "notification read", cancellationToken);

    /// <summary>System Notifications (B9): the request's own events, rendered as on the Audit Trail. Read-only.</summary>
    [HttpGet("medical-requests/{id:int}/system-notifications")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<AuditEventView>>> SystemNotifications(int id, CancellationToken cancellationToken) =>
        await ReadAsync(await queries.SystemNotificationsAsync(id, cancellationToken), cancellationToken);

    // ---- Answers ----

    private async Task<ActionResult<T>> ReadAsync<T>(CommunicationRead<T>? read, CancellationToken cancellationToken)
        where T : class
    {
        if (read is { MissingPermission: { } missing })
        {
            return await RefusedAsync(missing, cancellationToken);
        }

        return read?.Value is { } value ? Ok(value) : RequestNotFound();
    }

    private async Task<ActionResult<T>> AnswerAsync<T>(CommunicationResult<T> result, string command, CancellationToken cancellationToken)
        where T : class
    {
        switch (result.Outcome)
        {
            case CommunicationOutcome.Done:
                return Ok(result.Value);
            case CommunicationOutcome.Replayed:
                Response.Headers[SubmissionController.ReplayedHeader] = "true";
                return Ok(result.Value);
            case CommunicationOutcome.Invalid:
                return Validation(result.Errors, null);
            case CommunicationOutcome.NotFound:
                return RequestNotFound();
            case CommunicationOutcome.Refused:
                return await RefusedAsync(result.MissingPermission!, cancellationToken);
            case CommunicationOutcome.NotYours:
                return Coded(StatusCodes.Status403Forbidden, "Not yours", "Only its author (or the thread's creator) can change this.", result.Code);
            case CommunicationOutcome.Conflict:
                if (result.RequestId is { } requestId && ClosedRequestRefusals.EntryFor(requestId, command, result.Code) is { } closed)
                {
                    await TryRecordAsync(closed, "a refused change to a closed request", cancellationToken);
                }

                var (title, detail) = Conflicts.GetValueOrDefault(result.Code ?? string.Empty, ("Conflict", "This can't be done now. Reload and try again."));
                return Coded(StatusCodes.Status409Conflict, title, detail, result.Code);
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

    private static readonly Dictionary<string, (string Title, string Detail)> Conflicts = new(StringComparer.Ordinal)
    {
        [CommunicationCodes.RequestClosed] = ("Request closed", "This request is closed: only internal posts, recorded messages and notes can be added."),
        [CommunicationCodes.ThreadClosed] = ("Thread closed", "This thread is closed. Reopen it to post."),
        [CommunicationCodes.Stale] = ("Changed meanwhile", "This was changed since you opened it. Reload it and try again."),
        [CommunicationCodes.EditWindowPassed] = ("Edit window passed", "A message can be edited for 15 minutes after it is posted."),
        [CommunicationCodes.Retracted] = ("Message retracted", "This message was retracted."),
        [CommunicationCodes.SensitivityLowered] = ("Sensitivity can't be lowered", "A Clinical thread stays Clinical."),
        [CommunicationCodes.NoRecipients] = ("No one to notify", "There is nobody to send this to yet."),
    };

    /// <summary>
    /// A missing permission, logged with the route and the permission but not the request. Without ViewCommunication the
    /// tab doesn't exist for the caller (404); without a write permission they see it but can't do this (403).
    /// </summary>
    private async Task<ObjectResult> RefusedAsync(string missingPermission, CancellationToken cancellationToken)
    {
        await accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.AccessDenied,
                Detail: string.Create(CultureInfo.InvariantCulture, $"{HttpContext.Request.Method} {Route()}: needs {missingPermission}")),
            cancellationToken);
        return missingPermission == Permissions.MedicalRequestsViewCommunication
            ? RequestNotFound()
            : Problem(title: "Forbidden", detail: "You don't have permission to do this.", statusCode: StatusCodes.Status403Forbidden);
    }

    /// <summary>The answer is already decided; failing to log must not turn it into a 500. Logged without the detail.</summary>
    private async Task TryRecordAsync(AccessEntry entry, string what, CancellationToken cancellationToken)
    {
        try
        {
            await accessLog.RecordAsync(entry, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Could not record {What} in the access log.", what);
        }
    }

    private string Route() => (HttpContext.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? HttpContext.Request.Path.Value ?? string.Empty;

    private ObjectResult Coded(int status, string title, string detail, string? code)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, status, title, detail: detail);
        if (code is not null)
        {
            problem.Extensions["code"] = code;
        }

        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }

    private ObjectResult Validation(IReadOnlyDictionary<string, string[]>? errors, string? code, int status = StatusCodes.Status400BadRequest)
    {
        var modelState = new ModelStateDictionary();
        foreach (var (field, messages) in errors ?? new Dictionary<string, string[]>())
        {
            foreach (var message in messages)
            {
                modelState.AddModelError(field, message);
            }
        }

        var problem = ProblemDetailsFactory.CreateValidationProblemDetails(HttpContext, modelState, status);
        if (code is not null)
        {
            problem.Extensions["code"] = code;
        }

        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }

    private ObjectResult RequestNotFound() =>
        Problem(title: "Not found", detail: "This is not available.", statusCode: StatusCodes.Status404NotFound);

    private ObjectResult FileNotFound() =>
        Problem(title: "File not found", detail: "This file is not available.", statusCode: StatusCodes.Status404NotFound);
}
