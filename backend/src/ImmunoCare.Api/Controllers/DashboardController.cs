using ImmunoCare.Application.Dashboard;
using Microsoft.AspNetCore.Mvc;

namespace ImmunoCare.Api.Controllers;

/// <summary>Every figure on the dashboard, calculated from the database.</summary>
[ApiController]
[Route("api/dashboard")]
public sealed class DashboardController(IDashboardQueries queries) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<DashboardResponse>> Get(CancellationToken cancellationToken) =>
        Ok(await queries.GetAsync(cancellationToken));
}
