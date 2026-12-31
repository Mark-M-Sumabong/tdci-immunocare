using System.ComponentModel.DataAnnotations;
using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// Create Medical Request (docs/architecture/medical-request-draft.md): Step 1 (section 4) and Step 2, Service &amp;
/// Coverage (section 11.5); Step 3, Clinic &amp; Schedule (section 12.9); Step 4's endpoints are in
/// <see cref="ReviewAttachController"/> (section 13.10). The choices the form offers, recommendations, and the user's own drafts. Every endpoint
/// needs both medical-requests.view and medical-requests.create. Showing crew members is logged before the data is
/// returned (fail closed). Each save's change history is written in its transaction by the interceptor.
/// </summary>
[ApiController]
[Route("api/medical-requests")]
[RequirePermission(Permissions.MedicalRequestsView)]
[RequirePermission(Permissions.MedicalRequestsCreate)]
public sealed class MedicalRequestsController(
    IMedicalRequestDrafts drafts,
    IMedicalRequestLookups lookups,
    IMedicalRequestRecommendations recommendations,
    IServiceCoverageDrafts serviceCoverage,
    IServiceCoverageLookups serviceCoverageLookups,
    IPackageRecommendations packageRecommendations,
    IClinicScheduleDrafts clinicSchedule,
    IClinicLookups clinicLookups,
    IClinicAvailability clinicAvailability,
    IScheduleRecommendations scheduleRecommendations,
    IReviewDrafts review,
    ISubmittedRequests submittedRequests,
    IAccessLog accessLog) : ControllerBase
{
    public const string StaleVersionCode = "stale-version";
    public const string NotADraftCode = "not-a-draft";

    /// <summary>Active crew whose family name, given name or employee number contains <c>search</c>. The search text is not logged.</summary>
    [HttpGet("lookups/crew")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<CrewPage>> SearchCrew(
        [FromQuery] string? search,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (CrewSearch.Create(search, page, pageSize, errors) is not { } crewSearch)
        {
            return Invalid(errors);
        }

        var result = await lookups.SearchCrewAsync(crewSearch, cancellationToken);
        var shown = result.Items.Select(c => c.Id).Distinct().Order().ToList();
        await accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.CrewSearched,
                SubjectType: shown.Count > 0 ? SubjectTypes.CrewMember : null,
                SubjectIds: shown.Count > 0 ? shown : null,
                Detail: string.Create(CultureInfo.InvariantCulture, $"page {result.Page}: {shown.Count} {(shown.Count == 1 ? "crew member" : "crew members")}")),
            cancellationToken);
        return Ok(result);
    }

    [HttpGet("lookups/purposes")]
    public async Task<ActionResult<IReadOnlyList<LookupOption>>> Purposes(CancellationToken cancellationToken) =>
        Ok(await lookups.ListPurposesAsync(cancellationToken));

    [HttpGet("lookups/requesting-units")]
    public async Task<ActionResult<IReadOnlyList<LookupOption>>> RequestingUnits(CancellationToken cancellationToken) =>
        Ok(await lookups.ListRequestingUnitsAsync(cancellationToken));

    /// <summary>The crew member's Planned and Onboard deployments; empty for an unknown, inactive or other client's crew member.</summary>
    [HttpGet("lookups/deployments")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IReadOnlyList<DeploymentOption>>> Deployments(
        [FromQuery, Required] int? crewMemberId,
        CancellationToken cancellationToken) =>
        Ok(await lookups.ListDeploymentsAsync(crewMemberId!.Value, cancellationToken));

    /// <summary>TODO(recommendations): fixed rules per purpose. 404 when the crew member or purpose is not visible.</summary>
    [HttpGet("recommendations")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<Recommendation>> Recommendations(
        [FromQuery, Required] int? crewMemberId,
        [FromQuery, Required] int? purposeId,
        CancellationToken cancellationToken)
    {
        var recommendation = await recommendations.GetAsync(crewMemberId!.Value, purposeId!.Value, cancellationToken);
        return recommendation is null
            ? NotAvailable("The crew member or purpose is not available.")
            : Ok(recommendation);
    }

    /// <summary>Step 2: the active service types, by sort order.</summary>
    [HttpGet("lookups/service-types")]
    public async Task<ActionResult<IReadOnlyList<ServiceTypeOption>>> ServiceTypes(CancellationToken cancellationToken) =>
        Ok(await serviceCoverageLookups.ListServiceTypesAsync(cancellationToken));

    /// <summary>Step 2: the packages valid for the selected services and purpose. <c>serviceTypeIds</c> is comma-separated.</summary>
    [HttpGet("lookups/packages")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<IReadOnlyList<PackageOption>>> Packages(
        [FromQuery] string? serviceTypeIds,
        [FromQuery] int? purposeId,
        CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var ids = ParseIds(serviceTypeIds);
        if (ids is null)
        {
            errors.Add(ServiceCoverageFields.ServiceTypeIds, ServiceCoverageValidator.ServiceUnavailable);
        }

        var query = PackageQuery.Create(ids ?? [], purposeId, errors);
        return query is null ? Invalid(errors) : Ok(await serviceCoverageLookups.ListPackagesAsync(query, cancellationToken));
    }

    /// <summary>Step 2: one package with its inclusions. 404 when it isn't in the client.</summary>
    [HttpGet("lookups/packages/{id:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PackageDetails>> Package(int id, CancellationToken cancellationToken) =>
        await serviceCoverageLookups.GetPackageAsync(id, cancellationToken) is { } package
            ? Ok(package)
            : NotAvailable("This package is not available.");

    /// <summary>Step 2: the coverage the client's policy preselects. 404 when the crew member or purpose is not visible.</summary>
    [HttpGet("coverage-default")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CoverageDefaultView>> CoverageDefault(
        [FromQuery, Required] int? crewMemberId,
        [FromQuery, Required] int? purposeId,
        CancellationToken cancellationToken) =>
        await serviceCoverageLookups.GetCoverageDefaultAsync(crewMemberId!.Value, purposeId!.Value, cancellationToken) is { } coverage
            ? Ok(coverage)
            : NotAvailable("The crew member or purpose is not available.");

    /// <summary>
    /// Step 2, TODO(recommendations): fixed rules per purpose. 404 when the crew member or purpose is not visible, or
    /// the deployment isn't the crew member's.
    /// </summary>
    [HttpGet("recommendations/package")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<PackageRecommendation>> PackageRecommendation(
        [FromQuery, Required] int? crewMemberId,
        [FromQuery, Required] int? purposeId,
        [FromQuery] int? deploymentId,
        CancellationToken cancellationToken) =>
        await packageRecommendations.GetAsync(crewMemberId!.Value, purposeId!.Value, deploymentId, cancellationToken) is { } recommendation
            ? Ok(recommendation)
            : NotAvailable("The crew member, purpose or deployment is not available.");

    /// <summary>
    /// Step 3: the active, accredited clinics of the client that offer every service in <c>serviceTypeIds</c>
    /// (comma-separated) and the package's, by name. <c>filters</c> lists the cities and accreditations of all of them.
    /// </summary>
    [HttpGet("lookups/clinics")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ClinicPage>> Clinics(
        [FromQuery] string? search,
        [FromQuery] string? city,
        [FromQuery] string? accreditation,
        [FromQuery] string? serviceTypeIds,
        [FromQuery] int? packageId,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var ids = ParseIds(serviceTypeIds);
        if (ids is null)
        {
            errors.Add(ClinicScheduleFields.ServiceTypeIds, ServiceCoverageValidator.ServiceUnavailable);
        }

        var query = ClinicQuery.Create(search, city, accreditation, ids ?? [], packageId, page, pageSize, errors);
        return query is null ? Invalid(errors) : Ok(await clinicLookups.ListAsync(query, cancellationToken));
    }

    /// <summary>Step 3: an offered clinic's details. 404 for a clinic that isn't active and accredited in the client.</summary>
    [HttpGet("lookups/clinics/{id:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClinicDetails>> Clinic(int id, CancellationToken cancellationToken) =>
        await clinicLookups.GetAsync(id, cancellationToken) is { } clinic
            ? Ok(clinic)
            : NotAvailable(ClinicScheduleValidator.ClinicUnavailable);

    /// <summary>
    /// Step 3: every day of <c>month</c> (<c>yyyy-MM</c>) with its status. <c>draftId</c>, one of the caller's own
    /// drafts, adds its joining-date limit and leaves out its own booking.
    /// </summary>
    [HttpGet("lookups/clinics/{id:int}/availability")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MonthAvailabilityView>> ClinicAvailability(
        int id,
        [FromQuery] string? month,
        [FromQuery] int? draftId,
        CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var firstOfMonth = ClinicScheduleFormats.ParseMonth(month);
        if (firstOfMonth is not { } first || first.Year < MinYear || first.Year > MaxYear)
        {
            errors.Add(ClinicScheduleFields.Month, EnterValidMonth);
        }

        CheckDraftId(draftId, errors);
        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        return await clinicAvailability.GetMonthAsync(id, firstOfMonth!.Value, draftId, cancellationToken) is { } availability
            ? Ok(availability)
            : NotAvailable(ClinicUnavailableOrDraft);
    }

    /// <summary>Step 3: the slots of <c>date</c> with their status; empty when the clinic is closed that day.</summary>
    [HttpGet("lookups/clinics/{id:int}/slots")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DaySlotsView>> ClinicSlots(
        int id,
        [FromQuery] string? date,
        [FromQuery] int? draftId,
        CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var day = ParseDate(date);
        if (day is not { } valid || valid.Year < MinYear || valid.Year > MaxYear)
        {
            errors.Add(ClinicScheduleFields.Date, ClinicScheduleValidator.EnterValidDate);
        }

        CheckDraftId(draftId, errors);
        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        return await clinicAvailability.GetSlotsAsync(id, day!.Value, draftId, cancellationToken) is { } slots
            ? Ok(slots)
            : NotAvailable(ClinicUnavailableOrDraft);
    }

    /// <summary>
    /// Step 3, TODO(recommendations): the earliest suitable slot and the checklist for the draft's schedule. 404 when
    /// the draft isn't the caller's; an empty answer while Step 2 is incomplete.
    /// </summary>
    [HttpGet("recommendations/schedule")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ScheduleRecommendation>> ScheduleRecommendation(
        [FromQuery, Required] int? draftId,
        CancellationToken cancellationToken) =>
        await scheduleRecommendations.GetAsync(draftId!.Value, cancellationToken) is { } recommendation
            ? Ok(recommendation)
            : DraftNotFound();

    /// <summary>Creates a draft and gives it its request number. An empty body is answered with every missing field.</summary>
    [HttpPost("drafts")]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<DraftSaved>> CreateDraft(MedicalRequestDraftInput? request, CancellationToken cancellationToken)
    {
        var result = await drafts.CreateAsync(WithoutVersion(request), cancellationToken);
        return result.Outcome == DraftSaveOutcome.Saved
            ? CreatedAtAction(nameof(GetDraft), new { id = result.Saved!.Id }, result.Saved)
            : Answer(result);
    }

    /// <summary>Replaces every Step 1 field of the caller's own draft. <c>version</c> must be the one the draft was loaded with.</summary>
    [HttpPut("drafts/{id:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DraftSaved>> UpdateDraft(int id, MedicalRequestDraftInput? request, CancellationToken cancellationToken)
    {
        var result = await drafts.UpdateAsync(id, request ?? EmptyInput, cancellationToken);
        return result.Outcome == DraftSaveOutcome.Saved ? Ok(result.Saved) : Answer(result);
    }

    /// <summary>
    /// Replaces Step 2 (services, package, coverage) of the caller's own draft, checked in <c>mode</c>: <c>draft</c>
    /// (Save as Draft) or <c>advance</c> (Next). <c>version</c> must be the one the draft was loaded with.
    /// </summary>
    [HttpPut("drafts/{id:int}/service-coverage")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DraftSaved>> UpdateServiceCoverage(int id, ServiceCoverageInput? request, CancellationToken cancellationToken)
    {
        var result = await serviceCoverage.UpdateAsync(id, request ?? EmptyServiceCoverage, cancellationToken);
        return result.Outcome == DraftSaveOutcome.Saved ? Ok(result.Saved) : Answer(result);
    }

    /// <summary>
    /// Replaces Step 3 (clinic, appointment date and start time, warnings acknowledged) of the caller's own draft,
    /// checked in <c>mode</c>: <c>draft</c> (Save as Draft) or <c>advance</c> (Next). <c>version</c> must be the one
    /// the draft was loaded with. Both the 200 and a 400 carry the schedule's computed <c>warnings</c>.
    /// </summary>
    [HttpPut("drafts/{id:int}/clinic-schedule")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ClinicScheduleSaved>> UpdateClinicSchedule(int id, ClinicScheduleInput? request, CancellationToken cancellationToken)
    {
        var (result, warnings) = await clinicSchedule.UpdateAsync(id, request ?? EmptyClinicSchedule, cancellationToken);
        return result.Outcome switch
        {
            DraftSaveOutcome.Saved => Ok(ClinicScheduleSaved.Of(result.Saved!, warnings)),
            DraftSaveOutcome.Invalid => Invalid(result.Errors!, warnings),
            _ => Answer(result),
        };
    }

    /// <summary>
    /// The caller's own draft with display labels. Other users' drafts and other clients' requests are 404; the
    /// caller's own submitted request is 409 not-a-draft with <c>request</c>, so the wizard opens its submitted page.
    /// </summary>
    [HttpGet("drafts/{id:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<MedicalRequestDraftView>> GetDraft(int id, CancellationToken cancellationToken)
    {
        var draft = await drafts.GetAsync(id, cancellationToken);
        if (draft is null)
        {
            return await DraftProblems.MissingDraftAsync(this, submittedRequests, id, DraftNotFound, cancellationToken);
        }

        // Steps 2 to 4; empty if the draft stopped being visible in between (it is then gone or submitted).
        draft = draft.WithServiceCoverage(await serviceCoverage.GetAsync(id, cancellationToken) ?? ServiceCoverageView.Empty)
            .WithClinicSchedule(await clinicSchedule.GetAsync(id, cancellationToken) ?? ClinicScheduleView.Empty)
            .WithReviewAttach(await review.GetAsync(id, cancellationToken) ?? ReviewAttachView.Empty);
        await accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.MedicalRequestViewed,
                SubjectType: SubjectTypes.CrewMember,
                SubjectIds: [draft.CrewMember.Id],
                Detail: string.Create(CultureInfo.InvariantCulture, $"draft {draft.Id}")),
            cancellationToken);
        return Ok(draft);
    }

    /// <summary>Deletes the caller's own draft for good, with its files. A submitted request answers 409 not-a-draft: it is cancelled instead.</summary>
    [HttpDelete("drafts/{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> DiscardDraft(int id, CancellationToken cancellationToken)
    {
        var result = await drafts.DiscardAsync(id, cancellationToken);
        return result.Outcome == DraftSaveOutcome.Saved ? NoContent() : Answer(result);
    }

    private static readonly MedicalRequestDraftInput EmptyInput = new(null, null, null, null, null, null, null, null, null);

    private static readonly ServiceCoverageInput EmptyServiceCoverage = new(null, null, null, null, null, null, null);

    private static readonly ClinicScheduleInput EmptyClinicSchedule = new(null, null, null, null, null, null);

    // Months and dates outside these years are refused, so the date arithmetic behind them can't overflow.
    private const int MinYear = 2000;
    private const int MaxYear = 2100;
    private const string EnterValidMonth = "Enter a valid month.";
    private const string ClinicUnavailableOrDraft = "The clinic or draft is not available.";

    private static void CheckDraftId(int? draftId, FieldErrors errors)
    {
        if (draftId is <= 0)
        {
            errors.Add(ClinicScheduleFields.DraftId, "The draft is not available.");
        }
    }

    /// <summary>Reads <c>yyyy-MM-dd</c>; null when the text isn't exactly that.</summary>
    private static DateOnly? ParseDate(string? text) =>
        DateOnly.TryParseExact(text?.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    /// <summary>"1,4" as ids; empty for no value; null when a part isn't a whole number.</summary>
    private static List<int>? ParseIds(string? commaSeparated)
    {
        var ids = new List<int>();
        foreach (var part in (commaSeparated ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            {
                return null;
            }

            ids.Add(id);
        }

        return ids;
    }

    /// <summary>A create has no version; one sent anyway is ignored.</summary>
    private static MedicalRequestDraftInput WithoutVersion(MedicalRequestDraftInput? request) =>
        request is null ? EmptyInput : request with { Version = null };

    private ActionResult Answer(DraftSaveResult result) => result.Outcome switch
    {
        DraftSaveOutcome.Invalid => Invalid(result.Errors!),
        DraftSaveOutcome.NotFound => DraftNotFound(),
        DraftSaveOutcome.StaleVersion => Conflict(
            StaleVersionCode,
            "Draft changed",
            "This draft was changed since you opened it. Reload it to see the latest version."),
        DraftSaveOutcome.NotADraft => DraftProblems.NotADraft(this),
        _ => throw new ArgumentOutOfRangeException(nameof(result), result.Outcome, null),
    };

    private ActionResult Invalid(FieldErrors errors) => Invalid(errors.ToDictionary());

    /// <summary>A Step 3 400: the field errors plus the schedule's <c>warnings</c>, so the screen can list them.</summary>
    private ObjectResult Invalid(IReadOnlyDictionary<string, string[]> errors, IReadOnlyList<ScheduleWarning> warnings)
    {
        var modelState = new ModelStateDictionary();
        foreach (var (field, messages) in errors)
        {
            foreach (var message in messages)
            {
                modelState.AddModelError(field, message);
            }
        }

        var problem = ProblemDetailsFactory.CreateValidationProblemDetails(HttpContext, modelState, StatusCodes.Status400BadRequest);
        problem.Extensions["warnings"] = warnings;
        return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
    }

    private ActionResult Invalid(IReadOnlyDictionary<string, string[]> errors)
    {
        var modelState = new ModelStateDictionary();
        foreach (var (field, messages) in errors)
        {
            foreach (var message in messages)
            {
                modelState.AddModelError(field, message);
            }
        }

        return ValidationProblem(modelState);
    }

    private ObjectResult DraftNotFound() =>
        Problem(title: "Draft not found", detail: "This draft is not available.", statusCode: StatusCodes.Status404NotFound);

    private ObjectResult NotAvailable(string detail) =>
        Problem(title: "Not found", detail: detail, statusCode: StatusCodes.Status404NotFound);

    /// <summary>A 409 problem with a <c>code</c> the frontend can act on.</summary>
    private ObjectResult Conflict(string code, string title, string detail)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, StatusCodes.Status409Conflict, title, detail: detail);
        problem.Extensions["code"] = code;
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict, ContentTypes = { "application/problem+json" } };
    }
}
