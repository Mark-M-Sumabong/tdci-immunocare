using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Users;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Tracking;

/// <summary>Who a request can be assigned to (decision 2). The client filter keeps it to the session's company.</summary>
internal sealed class AssignableUsers(ImmunoCareDbContext db) : IAssignableUsers
{
    /// <summary>Active, and able to view medical requests; the command checks the same.</summary>
    public static IQueryable<User> In(ImmunoCareDbContext db) => db.Users.AsNoTracking()
        .Where(u => u.IsActive && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.MedicalRequestsView)));

    public async Task<AssignableUsersView?> FindAsync(int requestId, RequestScopeViewer viewer, string? search, CancellationToken cancellationToken)
    {
        var requests = await RequestScopeReads.InAsync(db, RequestScope.Accessible, viewer, cancellationToken);
        if (!await requests.AnyAsync(r => r.Id == requestId, cancellationToken))
        {
            return null;
        }

        var users = In(db);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = LikePattern.Contains(search.Trim());
            users = users.Where(u => EF.Functions.ILike(u.DisplayName, pattern, LikePattern.Escape));
        }

        var rows = await users
            .OrderBy(u => u.DisplayName).ThenBy(u => u.Id)
            .Select(u => new AssignableUserView(u.Id, u.DisplayName, u.Roles.Select(ur => ur.Role!.Name).OrderBy(n => n).ToList()))
            .Take(IAssignableUsers.Limit + 1)
            .ToListAsync(cancellationToken);
        return new AssignableUsersView([.. rows.Take(IAssignableUsers.Limit)], rows.Count > IAssignableUsers.Limit);
    }
}

/// <summary>The teams (T-4). Every query goes through the client filter, as in user administration.</summary>
internal sealed class RequestingUnitTeams(ImmunoCareDbContext db) : IRequestingUnitTeams
{
    public async Task<IReadOnlyList<RequestingUnitView>> UnitsAsync(CancellationToken cancellationToken) =>
        await db.RequestingUnits.AsNoTracking()
            .OrderBy(u => u.SortOrder).ThenBy(u => u.Name)
            .Select(u => new RequestingUnitView(u.Id, u.Code, u.Name, u.IsActive))
            .ToListAsync(cancellationToken);

    public async Task<UserRequestingUnitsView?> OfUserAsync(int userId, CancellationToken cancellationToken) =>
        await db.Users.AnyAsync(u => u.Id == userId, cancellationToken)
            ? new UserRequestingUnitsView(
                userId,
                await db.RequestingUnitMembers.AsNoTracking()
                    .Where(m => m.UserId == userId)
                    .OrderBy(m => m.RequestingUnitId)
                    .Select(m => m.RequestingUnitId)
                    .ToListAsync(cancellationToken))
            : null;

    public async Task<TeamChangeOutcome> SetAsync(int userId, IReadOnlyCollection<int> requestingUnitIds, CancellationToken cancellationToken)
    {
        // Two administrators saving the same user at once: the second waits, then works from the first's result.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({$"requesting-unit-members:{userId}"}, 0))", cancellationToken);
        var clientId = await db.Users.Where(u => u.Id == userId).Select(u => (int?)u.ClientId).SingleOrDefaultAsync(cancellationToken);
        if (clientId is null)
        {
            return TeamChangeOutcome.UserNotFound;
        }

        var wanted = requestingUnitIds.Distinct().ToList();
        if (await db.RequestingUnits.CountAsync(u => wanted.Contains(u.Id), cancellationToken) != wanted.Count)
        {
            return TeamChangeOutcome.UnitNotFound;
        }

        var current = await db.RequestingUnitMembers.Where(m => m.UserId == userId).ToListAsync(cancellationToken);
        db.RequestingUnitMembers.RemoveRange(current.Where(m => !wanted.Contains(m.RequestingUnitId)));
        db.RequestingUnitMembers.AddRange(wanted
            .Except(current.Select(m => m.RequestingUnitId))
            .Select(id => new RequestingUnitMember { ClientId = clientId.Value, RequestingUnitId = id, UserId = userId }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return TeamChangeOutcome.Done;
    }
}
