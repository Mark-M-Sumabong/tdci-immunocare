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
/// Create Medical Request, Step 1 (docs/architecture/medical-request-draft.md, section 4): the choices the form
/// offers, recommendations, and the user's own drafts. Every endpoint needs both medical-requests.view and
/// medical-requests.create. Showing crew members is logged before the data is returned (fail closed).
/// </summary>
[ApiController]
[Route("api/medical-requests")]
[RequirePermission(Permissions.MedicalRequestsView)]
[RequirePermission(Permissions.MedicalRequestsCreate)]
public sealed class MedicalRequestsController(
    IMedicalRequestDrafts drafts,
    IMedicalRequestLookups lookups,
    IMedicalRequestRecommendations recommendations,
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
            ? Problem(title: "Not found", detail: "The crew member or purpose is not available.", statusCode: StatusCodes.Status404NotFound)
            : Ok(recommendation);
    }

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

    /// <summary>The caller's own draft with display labels. Other users' drafts and other clients' requests are 404.</summary>
    [HttpGet("drafts/{id:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<MedicalRequestDraftView>> GetDraft(int id, CancellationToken cancellationToken)
    {
        var draft = await drafts.GetAsync(id, cancellationToken);
        if (draft is null)
        {
            return DraftNotFound();
        }

        await accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.MedicalRequestViewed,
                SubjectType: SubjectTypes.CrewMember,
                SubjectIds: [draft.CrewMember.Id],
                Detail: string.Create(CultureInfo.InvariantCulture, $"draft {draft.Id}")),
            cancellationToken);
        return Ok(draft);
    }

    private static readonly MedicalRequestDraftInput EmptyInput = new(null, null, null, null, null, null, null, null, null);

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
        DraftSaveOutcome.NotADraft => Conflict(
            NotADraftCode,
            "Not a draft",
            "This request has already been submitted, so it can no longer be changed as a draft."),
        _ => throw new ArgumentOutOfRangeException(nameof(result), result.Outcome, null),
    };

    private ActionResult Invalid(FieldErrors errors) => Invalid(errors.ToDictionary());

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

    /// <summary>A 409 problem with a <c>code</c> the frontend can act on.</summary>
    private ObjectResult Conflict(string code, string title, string detail)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, StatusCodes.Status409Conflict, title, detail: detail);
        problem.Extensions["code"] = code;
        return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict, ContentTypes = { "application/problem+json" } };
    }
}
