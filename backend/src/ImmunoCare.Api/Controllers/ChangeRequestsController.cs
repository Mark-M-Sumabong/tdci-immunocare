using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ImmunoCare.Api.Controllers;

/// <summary>Body of <c>POST /api/approvals/{instanceId}/steps/{level}/approve</c>.</summary>
public sealed record ApproveStepInput(uint? Version, string? Note);

/// <summary>Body of <c>POST /api/approvals/{instanceId}/steps/{level}/reject</c>: a reason code, and a note for <c>other</c>.</summary>
public sealed record RejectStepInput(uint? Version, string? ReasonCode, string? Note);

/// <summary>
/// Body of <c>POST /api/approvals/{instanceId}/steps/{level}/acknowledge</c>. <c>source</c> (Email, Phone, InPerson) and
/// <c>contactId</c> when it is recorded on the clinic's behalf.
/// </summary>
public sealed record AcknowledgeStepInput(uint? Version, string? Source, int? ContactId, string? Note);

/// <summary>Body of <c>POST /api/escalations/{changeRequestId}/acknowledge</c>.</summary>
public sealed record AcknowledgeEscalationInput(uint? Version);

/// <summary>Body of <c>POST /api/escalations/{changeRequestId}/notes</c>.</summary>
public sealed record EscalationNoteInput(uint? Version, string? Text);

/// <summary>Body of <c>POST /api/escalations/{changeRequestId}/resolve</c>.</summary>
public sealed record ResolveEscalationInput(uint? Version, string? Summary);

/// <summary>Body of <c>POST /api/escalations/{changeRequestId}/escalate-further</c>; the note is optional.</summary>
public sealed record EscalateFurtherInput(uint? Version, string? Note);

/// <summary>Body of <c>POST /api/medical-requests/{id}/reopen</c>; <c>version</c> is the cancelled request's.</summary>
public sealed record ReopenRequestInput(string? ReasonCode, string? ReasonText, uint? Version);

/// <summary>
/// Change requests (medical-request-actions.md, Part 2, decision 3 and section 11). The services decide every rule: who
/// may open the request (X-7), the permissions of each kind, drafts, conflicts, versions and keys. This controller only
/// answers and logs: a missing permission and a 403 are logged as <c>access.denied</c> with the route and the reason, and
/// a change refused on a closed request as F2 does, each outside the command's transaction. Reasons and notes are never
/// logged.
/// </summary>
[ApiController]
[Route("api")]
[RequirePermission(Permissions.MedicalRequestsView)]
public sealed class ChangeRequestsController(
    IChangeRequestCommands commands,
    IChangeRequestQueries queries,
    IEditPreviews previews,
    IReschedulePreviews reschedules,
    IEscalationPreviews escalations,
    ICancellationPreviews cancellations,
    IAccessLog accessLog,
    ILogger<ChangeRequestsController> logger) : ChangeRequestAnswers(accessLog, logger)
{
    /// <summary>The request's change requests, newest first. Drafts are their author's only.</summary>
    /// <param name="kind"><c>Edit</c>, <c>Reschedule</c>, <c>Escalation</c>, <c>Cancellation</c> or <c>Reopen</c>; all when left out.</param>
    /// <param name="status">A change request status; all when left out.</param>
    [HttpGet("medical-requests/{id:int}/change-requests")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ChangeRequestListView>> List(int id, [FromQuery] string? kind, [FromQuery] string? status, CancellationToken cancellationToken) =>
        await queries.ListAsync(id, kind, status, cancellationToken) is { } list ? Ok(list) : NotFoundProblem();

    /// <summary>
    /// Creates a change request, as a draft or submitted at once (<c>submit</c>). Needs the kind's permission and the
    /// <c>Idempotency-Key</c> header; <c>requestVersion</c>, the request's version, is required when submitting.
    /// An edit of minor fields only is applied at once and answers <c>Applied</c>.
    /// </summary>
    [HttpPost("medical-requests/{id:int}/change-requests")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ChangeRequestChange>> Create(
        int id,
        CreateChangeRequestInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            await commands.CreateAsync(id, input ?? new CreateChangeRequestInput(null, null, null, null, false, null), idempotencyKey, cancellationToken),
            "change-request",
            cancellationToken);

    /// <summary>
    /// What an edit would do, without saving anything: each field's rule in the request's status, before and after, the
    /// target completion, the coverage and (with <c>medical-requests.view-cost</c>) the estimate's split. An empty
    /// payload describes the form. Refused as the edit itself would be.
    /// </summary>
    [HttpPost("medical-requests/{id:int}/edit/preview")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<EditPreviewView>> PreviewEdit(int id, EditPreviewInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(await previews.PreviewAsync(id, input ?? new EditPreviewInput(null), cancellationToken), "edit preview", cancellationToken);

    /// <summary>The Edit form's lists: the active requesting units and the crew member's deployments. Refused as the edit itself would be.</summary>
    [HttpGet("medical-requests/{id:int}/edit/options")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<EditOptionsView>> EditOptions(int id, CancellationToken cancellationToken) =>
        await AnswerAsync(await previews.OptionsAsync(id, cancellationToken), "edit options", cancellationToken);

    /// <summary>
    /// The impact check of a new slot, without saving anything (decision 9): each line passes, warns or fails, and a
    /// failed one stops the submission. For another clinic, with <c>medical-requests.view-cost</c>, the estimate there.
    /// Refused as the reschedule request itself would be.
    /// </summary>
    [HttpPost("medical-requests/{id:int}/reschedule/preview")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ReschedulePreviewView>> PreviewReschedule(int id, ReschedulePreviewInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(await reschedules.PreviewAsync(id, input ?? new ReschedulePreviewInput(null), cancellationToken), "reschedule preview", cancellationToken);

    /// <summary>The Reschedule form's calendar, clinics and reasons. Refused as the reschedule request itself would be.</summary>
    /// <param name="clinicId">The clinic whose calendar is shown; the request's own when left out.</param>
    /// <param name="month"><c>yyyy-MM</c>; the appointment's month, or the current one, when left out.</param>
    [HttpGet("medical-requests/{id:int}/reschedule/options")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<RescheduleOptionsView>> RescheduleOptions(int id, [FromQuery] int? clinicId, [FromQuery] string? month, CancellationToken cancellationToken) =>
        await AnswerAsync(await reschedules.OptionsAsync(id, clinicId, month, cancellationToken), "reschedule options", cancellationToken);

    /// <summary>
    /// What escalating would do, without saving anything (decisions 10 to 12): each level's recipients, CCs and deadline
    /// from now, the original against the projected completion, and the risks. Refused as the escalation itself would be.
    /// </summary>
    [HttpPost("medical-requests/{id:int}/escalate/preview")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<EscalationPreviewView>> PreviewEscalation(int id, CancellationToken cancellationToken) =>
        await AnswerAsync(await escalations.PreviewAsync(id, cancellationToken), "escalate preview", cancellationToken);

    /// <summary>
    /// What cancelling an approved request would do, without saving anything (decision 14): the five impact lines, the
    /// effective dates that can be chosen and the approval steps it would start. Refused as the cancellation itself would be.
    /// </summary>
    [HttpPost("medical-requests/{id:int}/cancel/preview")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CancellationPreviewView>> PreviewCancellation(int id, CancellationToken cancellationToken) =>
        await AnswerAsync(await cancellations.PreviewAsync(id, cancellationToken), "cancel preview", cancellationToken);

    /// <summary>
    /// Asks to reopen a cancelled request (decision 16): creates and submits a Reopen change request. Once approved, a new
    /// draft copied from it is the requester's to complete. Needs <c>medical-requests.reopen</c>,
    /// <c>medical-requests.create</c> and the <c>Idempotency-Key</c> header. 409 <c>reopen-expired</c> or
    /// <c>already-reopened</c> when it is too late.
    /// </summary>
    [HttpPost("medical-requests/{id:int}/reopen")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ChangeRequestChange>> Reopen(
        int id,
        ReopenRequestInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            await commands.CreateAsync(
                id,
                new CreateChangeRequestInput(nameof(ChangeRequestKind.Reopen), null, input?.ReasonCode, input?.ReasonText, Submit: true, input?.Version),
                idempotencyKey,
                cancellationToken),
            "reopen",
            cancellationToken);

    /// <summary>A change request with its approval progress, files and what the viewer may do.</summary>
    [HttpGet("change-requests/{changeRequestId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ChangeRequestView>> Get(int changeRequestId, CancellationToken cancellationToken) =>
        await queries.GetAsync(changeRequestId, cancellationToken) is { } view ? Ok(view) : NotFoundProblem();

    /// <summary>Changes the author's draft; <c>version</c> is the change request's.</summary>
    [HttpPatch("change-requests/{changeRequestId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ChangeRequestChange>> Update(int changeRequestId, UpdateChangeRequestInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(
            await commands.UpdateDraftAsync(changeRequestId, input ?? new UpdateChangeRequestInput(null, null, null, null), cancellationToken),
            "change-request update",
            cancellationToken);

    /// <summary>Submits the author's draft, starting its approval. Needs the kind's permission and the <c>Idempotency-Key</c> header.</summary>
    [HttpPost("change-requests/{changeRequestId:int}/submit")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ChangeRequestChange>> Submit(
        int changeRequestId,
        SubmitChangeRequestInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            await commands.SubmitAsync(changeRequestId, input ?? new SubmitChangeRequestInput(null, null), idempotencyKey, cancellationToken),
            "change-request submit",
            cancellationToken);

    /// <summary>Withdraws a draft or a pending change request: its author, or anyone with WithdrawChangeRequest.</summary>
    [HttpPost("change-requests/{changeRequestId:int}/withdraw")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ChangeRequestChange>> Withdraw(int changeRequestId, WithdrawChangeRequestInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(
            await commands.WithdrawAsync(changeRequestId, input ?? new WithdrawChangeRequestInput(null), cancellationToken),
            "change-request withdraw",
            cancellationToken);

    /// <summary>A reason list: <c>edit</c>, <c>reschedule</c>, <c>escalation</c>, <c>cancellation</c>, <c>reopen</c> or <c>rejection</c>, active reasons in order.</summary>
    [HttpGet("change-reasons/{set}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ChangeReasonsView>> Reasons(string set, CancellationToken cancellationToken) =>
        await queries.ReasonsAsync(set, cancellationToken) is { } reasons ? Ok(reasons) : NotFoundProblem();
}

/// <summary>
/// The approval engine's endpoints (decisions 1 and 4): deciding a step, and the approver's queue. Deciding needs no
/// permission of its own: the step's role (or name) and <c>medical-requests.view</c>.
/// </summary>
[ApiController]
[Route("api/approvals")]
[RequirePermission(Permissions.MedicalRequestsView)]
public sealed class ApprovalsController(
    IChangeRequestCommands commands,
    IApprovalQueueQueries queue,
    IAccessLog accessLog,
    ILogger<ApprovalsController> logger) : ChangeRequestAnswers(accessLog, logger)
{
    /// <summary>The approval steps and escalations waiting for the user (<c>pending</c>, the default), the earliest due first, or their last 50 decisions (<c>decided</c>).</summary>
    [HttpGet("mine")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApprovalQueuePage>> Mine([FromQuery] string? status, CancellationToken cancellationToken)
    {
        if (await queue.MineAsync(status, cancellationToken) is not { } page)
        {
            return NotFoundProblem();
        }

        // Fail closed, as the request lists (X-13): nothing is returned without a record of whose names were shown.
        var crew = page.Pending.Select(i => i.CrewId).Concat(page.Decided.Select(i => i.CrewId)).Distinct().Order().ToList();
        var name = status == ApprovalQueueService.Decided ? ApprovalQueueService.Decided : ApprovalQueueService.Pending;
        var count = page.Pending.Count + page.Decided.Count;
        await accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.RequestsListed,
                SubjectType: crew.Count > 0 ? SubjectTypes.CrewMember : null,
                SubjectIds: crew.Count > 0 ? crew : null,
                Detail: string.Create(CultureInfo.InvariantCulture, $"changes, {name}: {count} {(count == 1 ? "item" : "items")}")),
            cancellationToken);
        return Ok(page);
    }

    /// <summary>Approves the active step. <c>version</c> is the approval's; needs the <c>Idempotency-Key</c> header.</summary>
    [HttpPost("{instanceId:int}/steps/{level:int}/approve")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ChangeRequestChange>> Approve(
        int instanceId,
        int level,
        ApproveStepInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            await commands.DecideAsync(instanceId, level, ApprovalDecisionKind.Approved, new DecideStepInput(input?.Version, Note: input?.Note), idempotencyKey, cancellationToken),
            "approval step approve",
            cancellationToken);

    /// <summary>Rejects the active step, ending the approval. A reason code, and a note for <c>other</c>.</summary>
    [HttpPost("{instanceId:int}/steps/{level:int}/reject")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ChangeRequestChange>> Reject(
        int instanceId,
        int level,
        RejectStepInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            await commands.DecideAsync(
                instanceId, level, ApprovalDecisionKind.Rejected, new DecideStepInput(input?.Version, input?.ReasonCode, input?.Note), idempotencyKey, cancellationToken),
            "approval step reject",
            cancellationToken);

    /// <summary>Acknowledges the active Acknowledge step, optionally recording how the clinic answered.</summary>
    [HttpPost("{instanceId:int}/steps/{level:int}/acknowledge")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ChangeRequestChange>> Acknowledge(
        int instanceId,
        int level,
        AcknowledgeStepInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            await commands.DecideAsync(
                instanceId,
                level,
                ApprovalDecisionKind.Acknowledged,
                new DecideStepInput(input?.Version, Note: input?.Note, Source: input?.Source, ContactId: input?.ContactId),
                idempotencyKey,
                cancellationToken),
            "approval step acknowledge",
            cancellationToken);
}

/// <summary>
/// What an escalation's recipients do (decision 11). Each needs <c>medical-requests.resolve-escalation</c>, to be a recipient of the
/// escalation's current level, the change request's <c>version</c> and the <c>Idempotency-Key</c> header. Creating, submitting and
/// withdrawing one are the change request's own endpoints.
/// </summary>
[ApiController]
[Route("api/escalations")]
[RequirePermission(Permissions.MedicalRequestsView)]
public sealed class EscalationsController(
    IEscalationCommands commands,
    IAccessLog accessLog,
    ILogger<EscalationsController> logger) : ChangeRequestAnswers(accessLog, logger)
{
    /// <summary>Takes the escalation on: it is now being reviewed. The deadline stays.</summary>
    [HttpPost("{changeRequestId:int}/acknowledge")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ChangeRequestChange>> Acknowledge(
        int changeRequestId,
        AcknowledgeEscalationInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(await commands.AcknowledgeAsync(changeRequestId, input?.Version, idempotencyKey, cancellationToken), "escalation acknowledge", cancellationToken);

    /// <summary>Adds a note, up to 500 characters, for everyone who can open the request.</summary>
    [HttpPost("{changeRequestId:int}/notes")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ChangeRequestChange>> AddNote(
        int changeRequestId,
        EscalationNoteInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(await commands.AddNoteAsync(changeRequestId, input?.Version, input?.Text, idempotencyKey, cancellationToken), "escalation notes", cancellationToken);

    /// <summary>Resolves it, with a summary up to 500 characters. The request itself doesn't change.</summary>
    [HttpPost("{changeRequestId:int}/resolve")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ChangeRequestChange>> Resolve(
        int changeRequestId,
        ResolveEscalationInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(await commands.ResolveAsync(changeRequestId, input?.Version, input?.Summary, idempotencyKey, cancellationToken), "escalation resolve", cancellationToken);

    /// <summary>Moves it to the next level up, with that level's recipients and a new deadline.</summary>
    [HttpPost("{changeRequestId:int}/escalate-further")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ChangeRequestChange>> EscalateFurther(
        int changeRequestId,
        EscalateFurtherInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(await commands.EscalateFurtherAsync(changeRequestId, input?.Version, input?.Note, idempotencyKey, cancellationToken), "escalation escalate-further", cancellationToken);
}

/// <summary>How the change request and approval commands answer, and what they log.</summary>
public abstract class ChangeRequestAnswers(IAccessLog accessLog, ILogger logger) : ControllerBase
{
    private static readonly Dictionary<string, (string Title, string Detail)> Conflicts = new(StringComparer.Ordinal)
    {
        [ChangeRequestCodes.StaleVersion] = ("Changed meanwhile", "This was changed since you opened it. Reload it and try again."),
        [ChangeRequestCodes.RequestClosed] = ("Request closed", "This request is closed."),
        [ChangeRequestCodes.WrongStatus] = ("Not allowed now", "This request's status no longer allows this change. Reload it to see its status."),
        [ChangeRequestCodes.CannotApply] = ("Can't be applied", "The request has changed and this no longer fits it. Reject it, or ask the requester to withdraw it."),
        [ChangeRequestCodes.NoAppointment] = ("No appointment", "This request has no appointment to move."),
        [ChangeRequestCodes.ReopenExpired] = ("Too late to reopen", "This request was cancelled too long ago to reopen. Create a new request instead."),
        [ChangeRequestCodes.AlreadyReopened] = ("Already reopened", "This request was already reopened as a new one."),
        [SchedulingCodes.SlotTaken] = ("Slot taken", "This appointment is no longer available. Reject the request, or ask the requester to withdraw it and choose another."),
        [ChangeRequestCodes.NotDraft] = ("Already submitted", "Only a draft can be changed or submitted."),
        [ChangeRequestCodes.NotPending] = ("Already decided", "This change request can no longer be withdrawn."),
        [ChangeRequestCodes.DraftExists] = ("Draft exists", "You already have a draft of this kind for this request."),
        [ChangeRequestCodes.KeyReused] = ("Key already used", "This Idempotency-Key was used for something else."),
        [ChangeRequestCodes.ApprovalFinished] = ("Approval finished", "This approval has already finished."),
        [ChangeRequestCodes.StepNotActive] = ("Not this step", "This step isn't the one waiting for a decision."),
        [ChangeRequestConflicts.ChangePending] = ("Another change pending", "Another change to this request is waiting for approval."),
        [ChangeRequestConflicts.EscalationOpen] = ("Escalation open", "This request already has an open escalation."),
        [EscalationCodes.NoRecipients] = ("No recipients", "Nobody else holds this level's role, so no one would receive the escalation. Ask an administrator."),
        [EscalationCodes.TopLevel] = ("Highest level", "This escalation is already at the highest level."),
        [EscalationCodes.AlreadyAcknowledged] = ("Already acknowledged", "Someone has already acknowledged this escalation."),
        [EscalationCodes.Finished] = ("Escalation finished", "This escalation is no longer open."),
        [ApprovalEngine.NoPolicy] = ("No approval policy", "No approval policy covers this change. Ask an administrator."),
        [ApprovalEngine.ApproverNotFound] = ("No approver", "The approval policy names an approver that can't be found. Ask an administrator."),
    };

    private static readonly Dictionary<string, string> Forbidden = new(StringComparer.Ordinal)
    {
        [ChangeRequestCodes.OwnChangeRequest] = "You can't decide your own change request.",
        [ChangeRequestCodes.NotApprover] = "This step is for someone else.",
        [EscalationCodes.NotRecipient] = "This escalation is for someone else.",
        [ChangeRequestCodes.NotYours] = "Only its author can do this.",
    };

    protected async Task<ActionResult<T>> AnswerAsync<T>(ChangeRequestResult<T> result, string command, CancellationToken cancellationToken)
        where T : class
    {
        switch (result.Outcome)
        {
            case ChangeRequestOutcome.Done:
                return Ok(result.Value);
            case ChangeRequestOutcome.Replayed:
                Response.Headers[SubmissionController.ReplayedHeader] = "true";
                return Ok(result.Value);
            case ChangeRequestOutcome.Invalid:
                return Validation(result.Errors);
            case ChangeRequestOutcome.NotFound:
                return NotFoundProblem();
            case ChangeRequestOutcome.Refused:
                await DenyAsync($"needs {result.MissingPermission}", cancellationToken);
                return Problem(title: "Forbidden", detail: "You don't have permission to do this.", statusCode: StatusCodes.Status403Forbidden);
            case ChangeRequestOutcome.Forbidden:
                await DenyAsync(result.Code ?? "forbidden", cancellationToken);
                return Coded(StatusCodes.Status403Forbidden, "Forbidden", Forbidden.GetValueOrDefault(result.Code ?? string.Empty, "You can't do this."), result.Code);
            case ChangeRequestOutcome.Conflict:
                if (result.RequestId is { } requestId && ClosedRequestRefusals.EntryFor(requestId, command, result.Code) is { } closed)
                {
                    await TryRecordAsync(closed, cancellationToken);
                }
                else if (result is { RequestId: { } slotRequestId, Code: SchedulingCodes.SlotTaken })
                {
                    await TryRecordAsync(
                        new AccessEntry(AccessEvents.ScheduleRefused, Detail: string.Create(CultureInfo.InvariantCulture, $"request {slotRequestId}: {command} refused, {result.Code}")),
                        cancellationToken);
                }

                var (title, detail) = Conflicts.GetValueOrDefault(result.Code ?? string.Empty, ("Conflict", "This can't be done now. Reload and try again."));
                return Coded(StatusCodes.Status409Conflict, title, detail, result.Code);
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

    protected ObjectResult NotFoundProblem() =>
        Problem(title: "Not found", detail: "This is not available.", statusCode: StatusCodes.Status404NotFound);

    /// <summary>An <c>access.denied</c> row with the route and why, never the request's content; outside any transaction.</summary>
    private Task DenyAsync(string why, CancellationToken cancellationToken) =>
        TryRecordAsync(
            new AccessEntry(AccessEvents.AccessDenied, Detail: string.Create(CultureInfo.InvariantCulture, $"{HttpContext.Request.Method} {Route()}: {why}")),
            cancellationToken);

    /// <summary>The answer is already decided; failing to log must not turn it into a 500. Logged without the detail.</summary>
    private async Task TryRecordAsync(AccessEntry entry, CancellationToken cancellationToken)
    {
        try
        {
            await accessLog.RecordAsync(entry, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Could not record {Event} in the access log.", entry.Event);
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

    private ObjectResult Validation(IReadOnlyDictionary<string, string[]>? errors)
    {
        var modelState = new ModelStateDictionary();
        foreach (var (field, messages) in errors ?? new Dictionary<string, string[]>())
        {
            foreach (var message in messages)
            {
                modelState.AddModelError(field, message);
            }
        }

        var problem = ProblemDetailsFactory.CreateValidationProblemDetails(HttpContext, modelState, StatusCodes.Status400BadRequest);
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest, ContentTypes = { "application/problem+json" } };
    }
}
