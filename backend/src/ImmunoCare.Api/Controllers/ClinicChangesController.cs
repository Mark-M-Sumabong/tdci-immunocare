using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Clinics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// Changes of a clinic (docs/architecture/clinic-management.md, sections 3 and 6). They need <c>clinics.view</c> and
/// <c>clinics.manage</c>, prices <c>medical-requests.view-cost</c> too. Each sends the clinic's <c>version</c> and answers
/// with the new one; one that adds something also needs an <c>Idempotency-Key</c> header, and sending it again adds nothing.
/// 409 <c>stale-version</c> for every change made on an older version, <c>idempotency-key-reused</c> for a key that was
/// used for something else. The change history keeps what changed and who did it.
/// </summary>
[ApiController]
[Route("api/clinics")]
[RequirePermission(Permissions.ClinicsView)]
[RequirePermission(Permissions.ClinicsManage)]
[ProducesResponseType(StatusCodes.Status200OK)]
[ProducesResponseType(StatusCodes.Status400BadRequest)]
[ProducesResponseType(StatusCodes.Status403Forbidden)]
[ProducesResponseType(StatusCodes.Status404NotFound)]
[ProducesResponseType(StatusCodes.Status409Conflict)]
public sealed class ClinicChangesController(IClinicChanges clinics) : ControllerBase
{
    private static readonly Dictionary<string, (string Title, string Detail)> Conflicts = new()
    {
        [ClinicChangeCodes.StaleVersion] = ("Changed meanwhile", "Someone else changed this clinic. Reload it and try again."),
        [ClinicChangeCodes.NameTaken] = ("Name in use", "The company already has a clinic with this name."),
        [ClinicChangeCodes.AppointmentsAffected] = ("Appointments are affected", "Some appointments no longer fit after this change. Look at them, then confirm how many."),
        [ClinicChangeCodes.HasAppointments] = ("Appointments still to come", "The time zone can't change while the clinic has appointments still to come."),
        [ClinicChangeCodes.PriceOverlap] = ("Priced already", "Another price covers this at the same time, or a change is waiting already."),
        [ClinicChangeCodes.PriceStarted] = ("Price has started", "This price applies already or has ended, so it can't be taken back or ended."),
        [ClinicChangeCodes.ContractOverlap] = ("Contracts overlap", "The clinic already has a contract for part of this time."),
        [ClinicChangeCodes.ContractOver] = ("Contract is over", "This contract has ended or is in its last day, so it can't be ended early."),
        [ClinicChangeCodes.KeyReused] = ("Key already used", "This Idempotency-Key was used for a different change. Send a new one."),
    };

    /// <summary>A new clinic, active and not accredited. No <c>version</c>. 409 <c>name-taken</c>.</summary>
    [HttpPost]
    public async Task<ActionResult<ClinicChangeView>> Create(
        NewClinicInput? input, [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey, CancellationToken cancellationToken) =>
        Answer(await clinics.CreateAsync(input ?? new(), idempotencyKey, cancellationToken));

    /// <summary>
    /// Name, city, address, phone, email and time zone, all of them. 409 <c>name-taken</c>; <c>has-appointments</c> with the
    /// <c>count</c> for another time zone while appointments are still to come.
    /// </summary>
    [HttpPatch("{id:int}")]
    public async Task<ActionResult<ClinicChangeView>> SetDetails(int id, ClinicDetailsInput? input, CancellationToken cancellationToken) =>
        Answer(await clinics.SetDetailsAsync(id, input ?? new(), cancellationToken));

    /// <summary>Its two switches, with the reason. Requests that have the clinic keep it.</summary>
    [HttpPut("{id:int}/status")]
    public async Task<ActionResult<ClinicChangeView>> SetStatus(int id, ClinicStatusInput? input, CancellationToken cancellationToken) =>
        Answer(await clinics.SetStatusAsync(id, input ?? new(), cancellationToken));

    /// <summary>The whole list of accreditations.</summary>
    [HttpPut("{id:int}/accreditations")]
    public async Task<ActionResult<ClinicChangeView>> SetAccreditations(int id, ClinicAccreditationsInput? input, CancellationToken cancellationToken) =>
        Answer(await clinics.SetAccreditationsAsync(id, input ?? new(), cancellationToken));

    /// <summary>
    /// The whole list of services. 409 <c>appointments-affected</c> with the <c>count</c> unless <c>affectedAppointments</c> is
    /// that number. No appointment is moved; the requesters get a notice.
    /// </summary>
    [HttpPut("{id:int}/services")]
    public async Task<ActionResult<ClinicChangeView>> SetServices(int id, ClinicServicesInput? input, CancellationToken cancellationToken) =>
        Answer(await clinics.SetServicesAsync(id, input ?? new(), cancellationToken));

    /// <summary>The week's hours, the slot length and how many people a slot takes. 409 <c>appointments-affected</c>, as for services.</summary>
    [HttpPut("{id:int}/schedule")]
    public async Task<ActionResult<ClinicChangeView>> SetSchedule(int id, ClinicWeekInput? input, CancellationToken cancellationToken) =>
        Answer(await clinics.SetScheduleAsync(id, input ?? new(), cancellationToken));

    /// <summary>
    /// Closes a day, or a range of up to 60 days; days that are closed already keep their reason. 409
    /// <c>appointments-affected</c>, as for services.
    /// </summary>
    [HttpPost("{id:int}/closures")]
    public async Task<ActionResult<ClinicChangeView>> AddClosure(
        int id, ClinicClosureInput? input, [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey, CancellationToken cancellationToken) =>
        Answer(await clinics.AddClosureAsync(id, input ?? new(), idempotencyKey, cancellationToken));

    /// <summary>Opens a closed day again, today or later.</summary>
    [HttpDelete("{id:int}/closures/{closureId:int}")]
    public async Task<ActionResult<ClinicChangeView>> RemoveClosure(int id, int closureId, [FromQuery] uint? version, CancellationToken cancellationToken) =>
        Answer(await clinics.RemoveClosureAsync(id, closureId, version, cancellationToken));

    [HttpPost("{id:int}/contacts")]
    public async Task<ActionResult<ClinicChangeView>> AddContact(
        int id, ClinicPersonInput? input, [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey, CancellationToken cancellationToken) =>
        Answer(await clinics.AddContactAsync(id, input ?? new(), idempotencyKey, cancellationToken));

    /// <summary>All of a contact's details. One who left is made inactive, never deleted: conversations may name them.</summary>
    [HttpPatch("{id:int}/contacts/{contactId:int}")]
    public async Task<ActionResult<ClinicChangeView>> SetContact(int id, int contactId, ClinicPersonInput? input, CancellationToken cancellationToken) =>
        Answer(await clinics.SetContactAsync(id, contactId, input ?? new(), cancellationToken));

    /// <summary>A new item: a bundle or a single price of a package. 409 <c>price-overlap</c>.</summary>
    [HttpPost("{id:int}/prices")]
    [RequirePermission(Permissions.MedicalRequestsViewCost)]
    public async Task<ActionResult<ClinicChangeView>> AddPrice(
        int id, NewClinicPriceInput? input, [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey, CancellationToken cancellationToken) =>
        Answer(await clinics.AddPriceAsync(id, input ?? new(), idempotencyKey, cancellationToken));

    /// <summary>
    /// A new price from a date, today or later; the one before ends that day. <c>itemId</c> is any version of the item. 409
    /// <c>price-overlap</c>, also while another change waits.
    /// </summary>
    [HttpPost("{id:int}/prices/{itemId:int}/versions")]
    [RequirePermission(Permissions.MedicalRequestsViewCost)]
    public async Task<ActionResult<ClinicChangeView>> ChangePrice(
        int id,
        int itemId,
        ClinicPriceVersionInput? input,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        Answer(await clinics.ChangePriceAsync(id, itemId, input ?? new(), idempotencyKey, cancellationToken));

    /// <summary>Stops offering an item; <c>from</c> is the first day without it. 409 <c>price-overlap</c> while a change waits, <c>price-started</c>.</summary>
    [HttpPost("{id:int}/prices/{itemId:int}/end")]
    [RequirePermission(Permissions.MedicalRequestsViewCost)]
    public async Task<ActionResult<ClinicChangeView>> EndPrice(int id, int itemId, ClinicPriceEndInput? input, CancellationToken cancellationToken) =>
        Answer(await clinics.EndPriceAsync(id, itemId, input ?? new(), cancellationToken));

    /// <summary>Takes back the price that hasn't started; the one before runs on. 409 <c>price-started</c>.</summary>
    [HttpPost("{id:int}/prices/{itemId:int}/withdraw")]
    [RequirePermission(Permissions.MedicalRequestsViewCost)]
    public async Task<ActionResult<ClinicChangeView>> WithdrawPrice(int id, int itemId, ClinicVersionInput? input, CancellationToken cancellationToken) =>
        Answer(await clinics.WithdrawPriceAsync(id, itemId, input?.Version, cancellationToken));

    /// <summary>A contract, or a renewal. 409 <c>contract-overlap</c>.</summary>
    [HttpPost("{id:int}/contracts")]
    public async Task<ActionResult<ClinicChangeView>> AddContract(
        int id, NewClinicContractInput? input, [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey, CancellationToken cancellationToken) =>
        Answer(await clinics.AddContractAsync(id, input ?? new(), idempotencyKey, cancellationToken));

    /// <summary>Ends a contract early, with a reason; one that hasn't begun is called off. 409 <c>contract-over</c>.</summary>
    [HttpPost("{id:int}/contracts/{contractId:int}/end")]
    public async Task<ActionResult<ClinicChangeView>> EndContract(int id, int contractId, ClinicContractEndInput? input, CancellationToken cancellationToken) =>
        Answer(await clinics.EndContractAsync(id, contractId, input ?? new(), cancellationToken));

    private ActionResult<ClinicChangeView> Answer(ClinicChangeResult result)
    {
        switch (result.Outcome)
        {
            case ClinicChangeOutcome.Replayed:
                Response.Headers[SubmissionController.ReplayedHeader] = "true";
                return Ok(result.View);
            case ClinicChangeOutcome.Done:
                return Ok(result.View);
            case ClinicChangeOutcome.NotFound:
                return Problem(title: "Not found", detail: "This is not available.", statusCode: StatusCodes.Status404NotFound);
            case ClinicChangeOutcome.Invalid:
                var modelState = new ModelStateDictionary();
                foreach (var (field, message) in result.Errors!.SelectMany(e => e.Value.Select(message => (e.Key, message))))
                {
                    modelState.AddModelError(field, message);
                }

                return ValidationProblem(modelState);
            case ClinicChangeOutcome.Conflict when Conflicts.TryGetValue(result.Code ?? "", out var text):
                var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, StatusCodes.Status409Conflict, text.Title, detail: text.Detail);
                problem.Extensions["code"] = result.Code;
                if (result.Count is { } count)
                {
                    problem.Extensions["count"] = count;
                }

                return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict, ContentTypes = { "application/problem+json" } };
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }
}
