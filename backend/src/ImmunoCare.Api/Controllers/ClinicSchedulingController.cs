using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Api.Hosting;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// The Clinic Scheduled stage (docs/architecture/medical-request-detail.md, section 10.3): confirm the clinic's
/// schedule, reschedule it, the dialogs' options, and documents uploaded after submission. Visibility follows
/// decision 8 (anyone else gets 404). A missing permission is refused and logged by the filter.
/// <list type="bullet">
/// <item>A confirmation or reschedule is audited in its transaction (status history or schedule change, outbox,
/// change history). A refusal by a rule (slot taken, limit, started) is written to the access log on its own, after
/// the transaction, so a rollback can't lose it.</item>
/// <item>An upload is written to the access log against the crew member, never with the file name.</item>
/// </list>
/// </summary>
[ApiController]
[Route("api/medical-requests")]
[RequirePermission(Permissions.MedicalRequestsView)]
public sealed class ClinicSchedulingController(
    IRequestScheduling scheduling,
    IScheduleOptions scheduleOptions,
    IStageDocuments stageDocuments,
    IAccessLog accessLog,
    ILogger<ClinicSchedulingController> logger) : ControllerBase
{
    /// <summary>
    /// Approved → Scheduled. Leave the date and time out to confirm the requested slot. Needs the
    /// <c>Idempotency-Key</c> header; the same key answers the same again with <c>Idempotent-Replayed: true</c>.
    /// </summary>
    [HttpPost("{id:int}/confirm-schedule")]
    [RequirePermission(Permissions.MedicalRequestsSchedule)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DecisionResult>> ConfirmSchedule(
        int id,
        ConfirmScheduleInput? request,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            id,
            "confirm-schedule",
            await scheduling.ConfirmAsync(id, request ?? new ConfirmScheduleInput(null, null, null, null, null), idempotencyKey, cancellationToken),
            cancellationToken);

    /// <summary>Moves a confirmed appointment (stays Scheduled). Same key rules as the confirmation.</summary>
    [HttpPost("{id:int}/reschedule")]
    [RequirePermission(Permissions.MedicalRequestsSchedule)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DecisionResult>> Reschedule(
        int id,
        RescheduleInput? request,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            id,
            "reschedule",
            await scheduling.RescheduleAsync(id, request ?? new RescheduleInput(null, null, null, null, null, null, null), idempotencyKey, cancellationToken),
            cancellationToken);

    /// <summary>
    /// The dialogs' data: the clinic's month (<c>yyyy-MM</c>) with each day's slots, not counting this request's own
    /// booking; for a reschedule also the clinics and reasons. <c>clinicId</c> defaults to the request's clinic.
    /// </summary>
    [HttpGet("{id:int}/schedule-options")]
    [RequirePermission(Permissions.MedicalRequestsSchedule)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ScheduleOptionsView>> ScheduleOptions(
        int id,
        [FromQuery] int? clinicId,
        [FromQuery] string? month,
        CancellationToken cancellationToken)
    {
        var result = await scheduleOptions.GetAsync(id, clinicId, month, cancellationToken);
        return result.Outcome switch
        {
            ScheduleOptionsOutcome.Found => Ok(result.View),
            ScheduleOptionsOutcome.Invalid => Validation(result.Errors, code: null),
            ScheduleOptionsOutcome.NotFound => RequestNotFound(),
            ScheduleOptionsOutcome.Forbidden => Forbidden("You can't schedule clinic appointments."),
            ScheduleOptionsOutcome.WrongStatus => WithStatus(
                Coded(StatusCodes.Status409Conflict, "Not schedulable", "This request's schedule can't be changed now. Reload it to see its status.", result.Code),
                result.Status),
            _ => throw new InvalidOperationException($"Unexpected outcome {result.Outcome}."),
        };
    }

    /// <summary>The document types the upload dialog offers.</summary>
    [HttpGet("{id:int}/document-types")]
    [RequirePermission(Permissions.MedicalRequestsUploadDocuments)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<DocumentTypeView>>> DocumentTypes(int id, CancellationToken cancellationToken) =>
        await stageDocuments.DocumentTypesAsync(id, cancellationToken) is { } types ? Ok(types) : RequestNotFound();

    /// <summary>
    /// Uploads one document to an approved request or a confirmed schedule (<c>multipart/form-data</c>: <c>file</c>,
    /// <c>documentTypeId</c>), with Step 4's checks. A body over the limit answers 413 <c>file-too-large</c>.
    /// </summary>
    [HttpPost("{id:int}/documents")]
    [RequirePermission(Permissions.MedicalRequestsUploadDocuments)]
    [RequestSizeLimit(AttachmentRules.UploadRequestLimitBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AttachmentRules.UploadRequestLimitBytes)]
    [ReadsFormItself]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status413PayloadTooLarge)]
    public async Task<ActionResult<StageDocumentUploaded>> UploadDocument(int id, CancellationToken cancellationToken)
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
        var result = await stageDocuments.UploadAsync(
            id, new StageDocumentUploadInput(content, file?.FileName, form[AttachmentFields.DocumentTypeId].FirstOrDefault()), cancellationToken);
        switch (result.Outcome)
        {
            case StageUploadOutcome.Uploaded:
                var document = result.Document!;
                await RecordAsync(
                    new AccessEntry(
                        AccessEvents.DocumentUploaded,
                        SubjectType: SubjectTypes.CrewMember,
                        SubjectIds: [result.CrewMemberId!.Value],
                        Detail: string.Create(CultureInfo.InvariantCulture, $"request {id}, attachment {document.Id}, stage {document.Stage}")),
                    "an upload",
                    cancellationToken);
                return Ok(document);
            case StageUploadOutcome.Invalid:
                return Validation(result.Errors, result.Code);
            case StageUploadOutcome.NotFound:
                return RequestNotFound();
            case StageUploadOutcome.Forbidden:
                return Forbidden("You can't upload documents to submitted requests.");
            case StageUploadOutcome.DocumentsClosed:
                if (ClosedRequestRefusals.EntryFor(id, "documents", result.Code) is { } closed)
                {
                    await RecordAsync(closed, "a refused change to a closed request", cancellationToken);
                }

                return WithStatus(
                    Coded(StatusCodes.Status409Conflict, "Documents closed", "This request doesn't take documents at its current stage.", result.Code),
                    result.Status);
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

    private async Task<ActionResult<DecisionResult>> AnswerAsync(int id, string command, ScheduleResult result, CancellationToken cancellationToken)
    {
        if (ClosedRequestRefusals.EntryFor(id, command, result.Code) is { } closed)
        {
            await RecordAsync(closed, "a refused change to a closed request", cancellationToken);
        }
        else if (result.Refusal is { } refusal)
        {
            await RecordAsync(new AccessEntry(AccessEvents.ScheduleRefused, Detail: refusal), "a refused schedule change", cancellationToken);
        }

        switch (result.Outcome)
        {
            case ScheduleOutcome.Done:
                return Ok(result.Result);
            case ScheduleOutcome.Replayed:
                Response.Headers[SubmissionController.ReplayedHeader] = "true";
                return Ok(result.Result);
            case ScheduleOutcome.Invalid:
                return Validation(result.Errors, result.Code);
            case ScheduleOutcome.NotFound:
                return RequestNotFound();
            case ScheduleOutcome.Forbidden:
                return Forbidden("You can't schedule clinic appointments.");
            case ScheduleOutcome.WrongStatus:
                return WithStatus(
                    Coded(StatusCodes.Status409Conflict, "Status changed", "This request's status doesn't allow this. Reload it to see its status.", result.Code),
                    result.Status);
            case ScheduleOutcome.SlotTaken:
                return Coded(StatusCodes.Status409Conflict, "Slot not available", "This slot is no longer available. Choose another time.", result.Code);
            case ScheduleOutcome.StaleVersion:
                return Coded(StatusCodes.Status409Conflict, "Request changed", "This request was changed since you opened it. Reload it and try again.", result.Code);
            case ScheduleOutcome.KeyReused:
                return Coded(StatusCodes.Status409Conflict, "Key already used", "This Idempotency-Key was already used for another change.", result.Code);
            case ScheduleOutcome.RescheduleLimit:
                return Coded(StatusCodes.Status409Conflict, "Reschedule limit reached", "This appointment can't be moved again.", result.Code);
            case ScheduleOutcome.AppointmentStarted:
                return Coded(StatusCodes.Status409Conflict, "Appointment started", "The appointment time has passed.", result.Code);
            case ScheduleOutcome.DocumentNotOnRequest:
                return Coded(StatusCodes.Status409Conflict, "Document not on this request", "Choose a document uploaded to this request at this stage.", result.Code);
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

    /// <summary>The answer is already decided; failing to log must not turn it into a 500. Logged without the detail.</summary>
    private async Task RecordAsync(AccessEntry entry, string what, CancellationToken cancellationToken)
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

    private ObjectResult Coded(int status, string title, string detail, string? code)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, status, title, detail: detail);
        if (code is not null)
        {
            problem.Extensions["code"] = code;
        }

        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }

    private static ObjectResult WithStatus(ObjectResult result, Domain.Medical.MedicalRequestStage? status)
    {
        ((ProblemDetails)result.Value!).Extensions["status"] = status?.ToString();
        return result;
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
        Problem(title: "Request not found", detail: "This request is not available.", statusCode: StatusCodes.Status404NotFound);

    private ObjectResult Forbidden(string detail) =>
        Problem(title: "Forbidden", detail: detail, statusCode: StatusCodes.Status403Forbidden);
}
