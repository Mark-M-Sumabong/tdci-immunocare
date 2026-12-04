using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Users;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ImmunoCare.Infrastructure.Authorization;

/// <summary>
/// Makes each client's standard roles match <see cref="SystemRoles"/>: missing roles are created,
/// names and descriptions updated, and permissions added or removed. Roles that administrators create
/// themselves (not system roles) are never touched. Safe to run any number of times.
/// Runs without a current client, so it selects each client's rows explicitly.
/// </summary>
internal sealed class SystemRoleSync(ImmunoCareDbContext db, ILogger<SystemRoleSync> logger) : ISystemRoleSync
{
    public async Task SyncAllClientsAsync(CancellationToken cancellationToken)
    {
        var clientIds = await db.Clients.OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(cancellationToken);
        foreach (var clientId in clientIds)
        {
            await SyncClientAsync(clientId, cancellationToken);
        }
    }

    public async Task SyncClientAsync(int clientId, CancellationToken cancellationToken)
    {
        var existing = await db.Roles.IgnoreQueryFilters()
            .Include(r => r.Permissions)
            .Where(r => r.ClientId == clientId && r.IsSystem)
            .ToListAsync(cancellationToken);

        var changes = 0;
        foreach (var definition in SystemRoles.All)
        {
            var role = existing.SingleOrDefault(r => r.Code == definition.Code);
            if (role is null)
            {
                role = new Role
                {
                    ClientId = clientId,
                    Code = definition.Code,
                    Name = definition.Name,
                    Description = definition.Description,
                    IsSystem = true,
                };
                db.Roles.Add(role);
                changes++;
            }
            else if (role.Name != definition.Name || role.Description != definition.Description)
            {
                role.Name = definition.Name;
                role.Description = definition.Description;
                changes++;
            }

            foreach (var permission in definition.Permissions.Where(p => role.Permissions.All(rp => rp.Permission != p)))
            {
                role.Permissions.Add(new RolePermission { ClientId = clientId, Permission = permission });
                changes++;
            }

            foreach (var removed in role.Permissions.Where(rp => !definition.Permissions.Contains(rp.Permission)).ToList())
            {
                db.RolePermissions.Remove(removed);
                changes++;
            }
        }

        if (changes > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
            logger.LogInformation("Standard roles of client {ClientId} updated ({Changes} changes).", clientId, changes);
        }
    }
}
