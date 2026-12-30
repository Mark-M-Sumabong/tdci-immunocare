using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Dashboard;
using Microsoft.AspNetCore.Mvc;

namespace ImmunoCare.Api.Controllers;

/// <summary>Every figure on the dashboard, calculated from the current client's data.</summary>
[ApiController]
[Route("api/dashboard")]
[RequirePermission(Permissions.DashboardView)]
public sealed class DashboardController(IDashboardQueries queries, ICurrentClient currentClient, IAccessLog accessLog) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<DashboardResponse>> Get(CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is null)
        {
            return Problem(
                title: "No client selected",
                detail: "The request is not linked to a client, so there is no data to show.",
                statusCode: StatusCodes.Status403Forbidden);
        }

        var dashboard = await queries.GetAsync(cancellationToken);
        // The dashboard names crew members who need attention: record whose records were shown, before showing them.
        await accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.DashboardViewed,
                SubjectType: SubjectTypes.CrewMember,
                SubjectIds: (dashboard.Attention.Items ?? []).Select(c => c.CrewMemberId).Where(id => id > 0).ToList()),
            cancellationToken);
        return Ok(dashboard);
    }
}
