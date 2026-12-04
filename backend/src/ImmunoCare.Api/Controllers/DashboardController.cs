using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Dashboard;
using Microsoft.AspNetCore.Mvc;

namespace ImmunoCare.Api.Controllers;

/// <summary>Every figure on the dashboard, calculated from the current client's data.</summary>
[ApiController]
[Route("api/dashboard")]
[RequirePermission(Permissions.DashboardView)]
public sealed class DashboardController(IDashboardQueries queries, ICurrentClient currentClient) : ControllerBase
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

        return Ok(await queries.GetAsync(cancellationToken));
    }
}
