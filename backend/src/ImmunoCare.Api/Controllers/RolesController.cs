using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ImmunoCare.Api.Controllers;

/// <summary>The roles of the administrator's own client, and the list of all permissions.</summary>
[ApiController]
[Route("api/roles")]
[RequirePermission(Permissions.UsersManage)]
public sealed class RolesController(IUserAdministration administration) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<RoleSummary>>> List(CancellationToken cancellationToken) =>
        Ok(await administration.ListRolesAsync(cancellationToken));

    /// <summary>Every permission with its module and description, for showing what a role allows.</summary>
    [HttpGet("~/api/permissions")]
    public ActionResult<IReadOnlyList<PermissionInfo>> ListPermissions() => Ok(Permissions.All);
}
