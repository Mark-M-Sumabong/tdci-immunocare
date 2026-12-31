using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Api.Hosting;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Net.Http.Headers;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// Deployment clearances (docs/architecture/crew-medical-records.md, sections 10 and 12, E6): readiness, prepare, submit,
/// approve or reject, issue, revoke, the PDF, "Notify Planning &amp; Deployment", and the internal verification of a clearance
/// or medical summary by its number and code. The service decides every rule; this controller answers and logs.
/// Every command is guarded by the clearance's state and version, so none needs an <c>Idempotency-Key</c>.
/// </summary>
[ApiController]
[Route("api/crew-medical-records")]
public sealed class DeploymentClearancesController(IDeploymentClearances clearances, IAccessLog accessLog, ILogger<DeploymentClearancesController> logger)
    : ControllerBase
{
    /// <summary>Whether the crew member can be cleared now, and what the form can offer.</summary>
    [HttpGet("{crewId:int}/clearance-readiness")]
    [RequirePermission(Permissions.CrewRecordsView)]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [RequirePermission(Permissions.CrewRecordsCreateClearance)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClearanceReadinessView>> Readiness(int crewId, CancellationToken cancellationToken)
    {
        var result = await clearances.ReadinessAsync(crewId, cancellationToken);
        if (await ProblemAsync(result, cancellationToken) is { } problem)
        {
            return problem;
        }

        await LogAsync(AccessEvents.DeploymentClearanceViewed, result, $"readiness, {Level(result)}", cancellationToken);
        return Ok(result.Readiness);
    }

    /// <summary>
    /// Starts a draft. When the crew member already has the user's own draft, that is the answer, unchanged. 409
    /// <c>clearance-open</c> when somebody else's isn't issued yet, <c>not-ready</c>.
    /// </summary>
    [HttpPost("{crewId:int}/deployment-clearances")]
    [RequirePermission(Permissions.CrewRecordsView)]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [RequirePermission(Permissions.CrewRecordsCreateClearance)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DeploymentClearanceView>> Start(int crewId, ClearanceInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(await clearances.StartAsync(crewId, input ?? new ClearanceInput(), cancellationToken), cancellationToken);

    /// <summary>A clearance. A draft is only its author's; the restrictions need clinical access, the verification code the right to its PDF.</summary>
    [HttpGet("deployment-clearances/{id:int}")]
    [RequirePermission(Permissions.CrewRecordsView)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DeploymentClearanceView>> Clearance(int id, CancellationToken cancellationToken) =>
        await AnswerAsync(await clearances.GetAsync(id, cancellationToken), cancellationToken);

    /// <summary>Saves the author's draft: the whole form. 409 <c>stale-version</c>, <c>clearance-closed</c>.</summary>
    [HttpPatch("deployment-clearances/{id:int}")]
    [RequirePermission(Permissions.CrewRecordsView)]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [RequirePermission(Permissions.CrewRecordsCreateClearance)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DeploymentClearanceView>> Save(int id, ClearanceInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(await clearances.SaveAsync(id, input ?? new ClearanceInput(), cancellationToken), cancellationToken);

    /// <summary>
    /// Sends it to the chosen officer. 409 <c>not-ready</c>, <c>valid-until-too-late</c>, <c>approver-not-available</c>,
    /// <c>no-approval-policy</c>.
    /// </summary>
    [HttpPost("deployment-clearances/{id:int}/submit")]
    [RequirePermission(Permissions.CrewRecordsView)]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [RequirePermission(Permissions.CrewRecordsCreateClearance)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DeploymentClearanceView>> Submit(int id, ClearanceVersionInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(await clearances.SubmitAsync(id, input ?? new ClearanceVersionInput(null), cancellationToken), cancellationToken);

    /// <summary>Takes it back before it is issued: its author, or a holder of <c>crew-records.revoke-clearance</c>.</summary>
    [HttpPost("deployment-clearances/{id:int}/withdraw")]
    [RequirePermission(Permissions.CrewRecordsView)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DeploymentClearanceView>> Withdraw(int id, ClearanceVersionInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(await clearances.WithdrawAsync(id, input ?? new ClearanceVersionInput(null), cancellationToken), cancellationToken);

    /// <summary>
    /// The chosen officer's approval: their name and title go on the document. 403 <c>own-request</c>, <c>not-approver</c>;
    /// 409 <c>not-ready</c>, <c>valid-until-too-late</c>, <c>clearance-closed</c>.
    /// </summary>
    [HttpPost("deployment-clearances/{id:int}/approve")]
    [RequirePermission(Permissions.CrewRecordsView)]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [RequirePermission(Permissions.CrewRecordsApproveClearance)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DeploymentClearanceView>> Approve(int id, ClearanceDecisionInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(await clearances.ApproveAsync(id, input ?? new ClearanceDecisionInput(null), cancellationToken), cancellationToken);

    /// <summary>The chosen officer's rejection, with a reason.</summary>
    [HttpPost("deployment-clearances/{id:int}/reject")]
    [RequirePermission(Permissions.CrewRecordsView)]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [RequirePermission(Permissions.CrewRecordsApproveClearance)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DeploymentClearanceView>> Reject(int id, ClearanceDecisionInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(await clearances.RejectAsync(id, input ?? new ClearanceDecisionInput(null), cancellationToken), cancellationToken);

    /// <summary>
    /// Issues an approved clearance: its number, verification code and PDF. Its author or its officer. 409
    /// <c>not-approved</c>, <c>already-issued</c>, <c>not-ready</c>, <c>valid-until-too-late</c>.
    /// </summary>
    [HttpPost("deployment-clearances/{id:int}/issue")]
    [RequirePermission(Permissions.CrewRecordsView)]
    [RequireAnyPermission(Permissions.CrewRecordsCreateClearance, Permissions.CrewRecordsApproveClearance)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DeploymentClearanceView>> Issue(int id, ClearanceVersionInput? input, CancellationToken cancellationToken)
    {
        var result = await clearances.IssueAsync(id, input ?? new ClearanceVersionInput(null), cancellationToken);
        if (await ProblemAsync(result, cancellationToken) is { } problem)
        {
            return problem;
        }

        await LogAsync(AccessEvents.DeploymentClearanceIssued, result, Named(id), cancellationToken);
        return Ok(result.View);
    }

    /// <summary>Revokes an issued clearance, with a reason. Whoever was told about it is told this too.</summary>
    [HttpPost("deployment-clearances/{id:int}/revoke")]
    [RequirePermission(Permissions.CrewRecordsView)]
    [RequirePermission(Permissions.CrewRecordsRevokeClearance)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DeploymentClearanceView>> Revoke(int id, ClearanceDecisionInput? input, CancellationToken cancellationToken) =>
        await AnswerAsync(await clearances.RevokeAsync(id, input ?? new ClearanceDecisionInput(null), cancellationToken), cancellationToken);

    /// <summary>
    /// "Notify Planning &amp; Deployment": a notice in the app for every other user with <c>crew-records.verify-clearance</c>.
    /// Once per clearance, by its author. 409 <c>already-notified</c>, <c>not-valid</c>.
    /// </summary>
    [HttpPost("deployment-clearances/{id:int}/notify")]
    [RequirePermission(Permissions.CrewRecordsView)]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [RequirePermission(Permissions.CrewRecordsCreateClearance)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ClearanceNotifiedView>> Notify(int id, CancellationToken cancellationToken)
    {
        var result = await clearances.NotifyAsync(id, cancellationToken);
        return await ProblemAsync(result, cancellationToken) ?? Ok(result.Notified);
    }

    /// <summary>The PDF of an issued clearance, as it was made. 409 <c>not-approved</c>, <c>not-valid</c> when revoked, <c>file-unavailable</c>.</summary>
    [HttpGet("deployment-clearances/{id:int}.pdf")]
    [RequirePermission(Permissions.CrewRecordsView)]
    [RequireAnyPermission(Permissions.CrewRecordsCreateClearance, Permissions.CrewRecordsApproveClearance, Permissions.CrewRecordsRevokeClearance)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Pdf(int id, CancellationToken cancellationToken)
    {
        var result = await clearances.FileAsync(id, cancellationToken);
        if (await ProblemAsync(result, cancellationToken) is { } problem)
        {
            if (result.Code == ClearanceCodes.FileUnavailable)
            {
                logger.LogError("The stored file of deployment clearance {ClearanceId} is missing or was changed.", id);
            }

            return problem;
        }

        // Fail closed: nothing is sent without a record of who saved it.
        await LogAsync(AccessEvents.DeploymentClearanceDownloaded, result, Named(id), cancellationToken);
        var headers = Response.Headers;
        headers[HeaderNames.ContentDisposition] = ReviewAttachController.ContentDisposition(ReviewAttachController.Attachment, result.File!.FileName);
        headers[HeaderNames.XContentTypeOptions] = "nosniff";
        headers[HeaderNames.CacheControl] = "no-store";
        headers[HeaderNames.ContentSecurityPolicy] = SecurityHeaders.AttachmentContentSecurityPolicy;
        return File(result.File.Content, "application/pdf");
    }

    /// <summary>The clearances waiting for the user (<c>pending</c>), or the last 50 they decided (<c>decided</c>).</summary>
    [HttpGet("deployment-clearances/approvals")]
    [RequirePermission(Permissions.CrewRecordsView)]
    [RequirePermission(Permissions.CrewRecordsViewClinical)]
    [RequirePermission(Permissions.CrewRecordsApproveClearance)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ClearanceApprovalsView>> Approvals([FromQuery] string? view, CancellationToken cancellationToken)
    {
        if (view is not (null or "pending" or "decided"))
        {
            return Validation(new Dictionary<string, string[]> { ["view"] = ["Use pending or decided."] });
        }

        if (await clearances.ApprovalsAsync(view == "decided", cancellationToken) is not { } approvals)
        {
            return Problem(title: "Forbidden", detail: "You don't have permission to do this.", statusCode: StatusCodes.Status403Forbidden);
        }

        await accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.CrewRecordsListed, SubjectType: SubjectTypes.CrewMember, SubjectIds: [.. approvals.Items.Select(i => i.CrewId).Distinct()],
                Detail: "clearance approvals"),
            cancellationToken);
        return Ok(approvals);
    }

    /// <summary>The reasons for rejecting and for revoking a clearance.</summary>
    [HttpGet("deployment-clearances/reasons")]
    [RequirePermission(Permissions.CrewRecordsView)]
    [RequireAnyPermission(Permissions.CrewRecordsApproveClearance, Permissions.CrewRecordsRevokeClearance)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ClearanceReasonsView>> Reasons(CancellationToken cancellationToken) => Ok(await clearances.ReasonsAsync(cancellationToken));

    // ---- Verify ----

    /// <summary>
    /// What a number and code belong to. Both are in the body, so no address holds them. A wrong code and an unknown number
    /// get the same 404. Ten tries a minute for each user, then 429. Both answers are logged.
    /// </summary>
    [HttpPost("verify")]
    [RequirePermission(Permissions.CrewRecordsVerifyClearance)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<VerificationView>> Verify(
        ClearanceVerifyInput? input, [FromServices] VerifyAttempts attempts, [FromServices] ICurrentUser currentUser, CancellationToken cancellationToken)
    {
        if (!attempts.TryUse(currentUser.UserId ?? 0))
        {
            await accessLog.RecordAsync(new AccessEntry(AccessEvents.DeploymentClearanceVerifyFailed, Detail: "too many tries"), cancellationToken);
            Response.Headers.RetryAfter = "60";
            return Problem(title: "Too many tries", detail: "Wait a minute, then try again.", statusCode: StatusCodes.Status429TooManyRequests);
        }

        var result = await clearances.VerifyAsync(input ?? new ClearanceVerifyInput(null, null), cancellationToken);
        if (result.Outcome == RecordDraftOutcome.NotFound)
        {
            // Without what was typed: it may be a real code with one wrong character.
            await accessLog.RecordAsync(new AccessEntry(AccessEvents.DeploymentClearanceVerifyFailed, Detail: "no match"), cancellationToken);
            return Problem(title: "No match", detail: "No document has this number and code.", statusCode: StatusCodes.Status404NotFound);
        }

        return await VerifiedAsync(result, cancellationToken);
    }

    /// <summary>The same answer for an issued clearance the user was told about.</summary>
    [HttpGet("deployment-clearances/{id:int}/verification")]
    [RequirePermission(Permissions.CrewRecordsVerifyClearance)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<VerificationView>> Verification(int id, CancellationToken cancellationToken) =>
        await VerifiedAsync(await clearances.VerificationAsync(id, cancellationToken), cancellationToken);

    private async Task<ActionResult<VerificationView>> VerifiedAsync(DeploymentClearanceResult result, CancellationToken cancellationToken)
    {
        if (await ProblemAsync(result, cancellationToken) is { } problem)
        {
            return problem;
        }

        var answer = result.Verification!;
        var id = result.ClearanceId!.Value;
        await LogAsync(
            AccessEvents.DeploymentClearanceVerified, result,
            answer.Kind == ClearanceNames.Summary ? string.Create(CultureInfo.InvariantCulture, $"medical summary {id}") : $"{Named(id)}: {answer.Validity}", cancellationToken);
        return Ok(answer);
    }

    // ---- Answers ----

    private static readonly Dictionary<string, (string Title, string Detail)> Conflicts = new(StringComparer.Ordinal)
    {
        [ClearanceCodes.StaleVersion] = ("Changed meanwhile", "Someone changed this clearance after you opened it. Reload it and try again."),
        [ClearanceCodes.Open] = ("Clearance in progress", "This crew member already has a clearance that isn't issued yet."),
        [ClearanceCodes.NotReady] = ("Not ready", "This crew member's medical readiness doesn't allow this clearance."),
        [ClearanceCodes.ValidUntilTooLate] = ("Dates not possible", "Valid until is past, or later than a required certificate or the company's limit allows."),
        [ClearanceCodes.ApproverNotAvailable] = ("Officer not available", "The chosen officer can't approve clearances any more. Withdraw this one and choose another officer."),
        [ClearanceCodes.Closed] = ("No longer possible", "This clearance is past this step."),
        [ClearanceCodes.NotApproved] = ("Not approved", "This clearance isn't approved yet."),
        [ClearanceCodes.AlreadyIssued] = ("Already issued", "This clearance was already issued."),
        [ClearanceCodes.AlreadyNotified] = ("Already sent", "Planning and Deployment was already told about this clearance."),
        [ClearanceCodes.NotValid] = ("Not valid", "This clearance isn't valid any more."),
        [ClearanceCodes.FileUnavailable] = ("File unavailable", "This clearance's file can't be opened. Issue a new clearance."),
        [ApprovalEngine.NoPolicy] = ("No approval policy", "There is no approval policy for deployment clearances. Ask an administrator."),
    };

    private static readonly Dictionary<string, string> Refusals = new(StringComparer.Ordinal)
    {
        [ClearanceCodes.OwnRequest] = "You can't approve a clearance you asked for.",
        [ClearanceCodes.NotApprover] = "Only the officer chosen for this clearance can decide it.",
        [ClearanceCodes.NotYours] = "Only the person who asked for this clearance can do this.",
    };

    private static string Named(int id) => string.Create(CultureInfo.InvariantCulture, $"deployment clearance {id}");

    private static string Level(DeploymentClearanceResult result) => result.ClinicalContent ? "clinical" : "status level";

    private async Task<ActionResult<DeploymentClearanceView>> AnswerAsync(DeploymentClearanceResult result, CancellationToken cancellationToken)
    {
        if (await ProblemAsync(result, cancellationToken) is { } problem)
        {
            return problem;
        }

        await LogAsync(AccessEvents.DeploymentClearanceViewed, result, $"{Named(result.ClearanceId!.Value)}, {Level(result)}", cancellationToken);
        return Ok(result.View);
    }

    private Task LogAsync(string accessEvent, DeploymentClearanceResult result, string detail, CancellationToken cancellationToken) => accessLog.RecordAsync(
        new AccessEntry(accessEvent, SubjectType: SubjectTypes.CrewMember, SubjectIds: [result.CrewMemberId!.Value], Detail: detail), cancellationToken);

    /// <summary>Null when the command did what was asked.</summary>
    private async Task<ObjectResult?> ProblemAsync(DeploymentClearanceResult result, CancellationToken cancellationToken)
    {
        switch (result.Outcome)
        {
            case RecordDraftOutcome.Done:
                return null;
            case RecordDraftOutcome.Invalid:
                return Validation(result.Errors!);
            case RecordDraftOutcome.NotFound:
                return NotAvailable();
            case RecordDraftOutcome.NotAuthor:
                await LogRefusalAsync($"{Named(result.ClearanceId!.Value)} is someone else's draft", result.CrewMemberId, cancellationToken);
                return NotAvailable();
            case RecordDraftOutcome.Refused when result.Code is { } code:
                await LogRefusalAsync($"{Named(result.ClearanceId!.Value)}, {code}", result.CrewMemberId, cancellationToken);
                return Coded(StatusCodes.Status403Forbidden, code, "Forbidden", Refusals[code]);
            case RecordDraftOutcome.Refused:
                await LogRefusalAsync($"needs {result.MissingPermission}", result.CrewMemberId, cancellationToken);
                return Problem(title: "Forbidden", detail: "You don't have permission to do this.", statusCode: StatusCodes.Status403Forbidden);
            case RecordDraftOutcome.Conflict when Conflicts.TryGetValue(result.Code ?? "", out var text):
                return Coded(StatusCodes.Status409Conflict, result.Code!, text.Title, text.Detail);
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome} {result.Code}.");
        }
    }

    private ObjectResult NotAvailable() => Problem(title: "Not found", detail: "This deployment clearance is not available.", statusCode: StatusCodes.Status404NotFound);

    private ObjectResult Coded(int status, string code, string title, string detail)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, status, title, detail: detail);
        problem.Extensions["code"] = code;
        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }

    /// <summary>The refusal is already decided: failing to log it must not turn it into a 500.</summary>
    private async Task LogRefusalAsync(string reason, int? crewId, CancellationToken cancellationToken)
    {
        var route = (HttpContext.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? string.Empty;
        try
        {
            await accessLog.RecordAsync(
                new AccessEntry(
                    AccessEvents.CrewRecordRefused,
                    SubjectType: crewId is null ? null : SubjectTypes.CrewMember,
                    SubjectIds: crewId is { } id ? [id] : null,
                    Detail: $"{HttpContext.Request.Method} {route}: {reason}"),
                cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Could not record a refused deployment clearance command in the access log.");
        }
    }

    private ObjectResult Validation(IReadOnlyDictionary<string, string[]> errors)
    {
        var modelState = new ModelStateDictionary();
        foreach (var (field, message) in errors.SelectMany(e => e.Value.Select(m => (e.Key, m))))
        {
            modelState.AddModelError(field, message);
        }

        var problem = ProblemDetailsFactory.CreateValidationProblemDetails(HttpContext, modelState, StatusCodes.Status400BadRequest);
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest, ContentTypes = { "application/problem+json" } };
    }
}
