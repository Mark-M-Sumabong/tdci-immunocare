using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Users;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Authorization;

/// <summary>
/// User administration. Every query goes through the client filter (no IgnoreQueryFilters here), so an
/// administrator only ever sees and changes users and roles of their own client; another client's user
/// id answers "not found", exactly like an id that does not exist.
/// </summary>
internal sealed class UserAdministration(ImmunoCareDbContext db, ICurrentUser currentUser, TimeProvider clock)
    : IUserAdministration
{
    public async Task<IReadOnlyList<UserSummary>> ListUsersAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var users = await db.Users.AsNoTracking()
            .OrderBy(u => u.DisplayName).ThenBy(u => u.Id)
            .Select(u => new
            {
                u.Id,
                u.Email,
                u.DisplayName,
                u.IsActive,
                u.LockoutEndsAt,
                u.LastLoginAt,
                u.Title,
                Roles = u.Roles.OrderBy(ur => ur.Role!.Name)
                    .Select(ur => new RoleReference(ur.Role!.Id, ur.Role.Code, ur.Role.Name))
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        return users
            .Select(u => new UserSummary(u.Id, u.Email, u.DisplayName, u.IsActive, u.LockoutEndsAt > now, u.LastLoginAt, u.Roles, u.Title))
            .ToList();
    }

    public async Task<IReadOnlyList<RoleSummary>> ListRolesAsync(CancellationToken cancellationToken)
    {
        var roles = await db.Roles.AsNoTracking()
            .OrderByDescending(r => r.IsSystem).ThenBy(r => r.Name)
            .Select(r => new
            {
                r.Id,
                r.Code,
                r.Name,
                r.Description,
                r.IsSystem,
                Permissions = r.Permissions.Select(p => p.Permission).ToList(),
            })
            .ToListAsync(cancellationToken);

        // Permissions in the documented order (menu order), not alphabetical.
        var order = Permissions.All.Select((p, index) => (p.Code, index)).ToDictionary(x => x.Code, x => x.index);
        return roles
            .Select(r => new RoleSummary(
                r.Id, r.Code, r.Name, r.Description, r.IsSystem,
                r.Permissions.Where(order.ContainsKey).OrderBy(p => order[p]).ToList()))
            .ToList();
    }

    public async Task<UserChangeOutcome> SetRolesAsync(int userId, IReadOnlyCollection<int> roleIds, CancellationToken cancellationToken)
    {
        var user = await db.Users.Include(u => u.Roles).SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return UserChangeOutcome.UserNotFound;
        }

        var wanted = roleIds.Distinct().ToList();
        var known = await db.Roles.Where(r => wanted.Contains(r.Id)).Select(r => r.Id).ToListAsync(cancellationToken);
        if (known.Count != wanted.Count)
        {
            return UserChangeOutcome.RoleNotFound;
        }

        if (user.IsActive
            && !await GrantsUserManagementAsync(wanted, cancellationToken)
            && !await AnotherActiveAdministratorExistsAsync(userId, cancellationToken))
        {
            return UserChangeOutcome.LastAdministrator;
        }

        foreach (var removed in user.Roles.Where(ur => !wanted.Contains(ur.RoleId)).ToList())
        {
            user.Roles.Remove(removed);
        }

        foreach (var added in wanted.Where(id => user.Roles.All(ur => ur.RoleId != id)))
        {
            user.Roles.Add(new UserRole { ClientId = user.ClientId, RoleId = added });
        }

        await db.SaveChangesAsync(cancellationToken);
        return UserChangeOutcome.Done;
    }

    public async Task<UserChangeOutcome> SetTitleAsync(int userId, string? title, CancellationToken cancellationToken)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return UserChangeOutcome.UserNotFound;
        }

        user.Title = string.IsNullOrWhiteSpace(title) ? null : title.Trim();
        await db.SaveChangesAsync(cancellationToken);
        return UserChangeOutcome.Done;
    }

    public async Task<UserChangeOutcome> SetActiveAsync(int userId, bool isActive, CancellationToken cancellationToken)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return UserChangeOutcome.UserNotFound;
        }

        if (user.IsActive == isActive)
        {
            return UserChangeOutcome.Done;
        }

        if (!isActive)
        {
            if (userId == currentUser.UserId)
            {
                return UserChangeOutcome.OwnAccount;
            }

            if (!await AnotherActiveAdministratorExistsAsync(userId, cancellationToken))
            {
                return UserChangeOutcome.LastAdministrator;
            }
        }

        user.IsActive = isActive;
        await db.SaveChangesAsync(cancellationToken);
        return UserChangeOutcome.Done;
    }

    public async Task<UserChangeOutcome> UnlockAsync(int userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.SingleOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return UserChangeOutcome.UserNotFound;
        }

        user.Unlock();
        await db.SaveChangesAsync(cancellationToken);
        return UserChangeOutcome.Done;
    }

    private Task<bool> GrantsUserManagementAsync(IReadOnlyCollection<int> roleIds, CancellationToken cancellationToken) =>
        db.RolePermissions.AnyAsync(p => roleIds.Contains(p.RoleId) && p.Permission == Permissions.UsersManage, cancellationToken);

    /// <summary>
    /// Whether an active user other than <paramref name="userId"/> can manage users. Every change that
    /// could take that ability away checks this first, so a client is never left without an administrator.
    /// </summary>
    private Task<bool> AnotherActiveAdministratorExistsAsync(int userId, CancellationToken cancellationToken) =>
        db.Users.AnyAsync(
            u => u.Id != userId
                 && u.IsActive
                 && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.UsersManage)),
            cancellationToken);
}
