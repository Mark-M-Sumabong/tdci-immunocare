using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Approvals;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Tracking;

/// <summary>
/// The scopes as queries (medical-request-tracking.md, decision 1): <see cref="RequestScopeFilter"/> with the tables it
/// needs. Every list, count, search and preset, and opening a request, starts here. The query filter keeps each table to
/// the session's company.
/// </summary>
internal static class RequestScopeReads
{
    /// <summary>The viewer with the units they are in now; read each time, so leaving a team works at once.</summary>
    public static async Task<RequestScopeViewer> WithUnitsAsync(ImmunoCareDbContext db, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
        viewer with
        {
            UnitIds = viewer.CanViewTeam
                ? await db.RequestingUnitMembers.AsNoTracking()
                    .Where(m => m.UserId == viewer.UserId)
                    .Select(m => m.RequestingUnitId)
                    .ToListAsync(cancellationToken)
                : [],
        };

    /// <summary>The scope's requests; never a draft.</summary>
    /// <param name="viewer">With their units (<see cref="WithUnitsAsync"/>).</param>
    /// <param name="roleCodes">The viewer's roles, for the approvals and escalations that name a role.</param>
    public static IQueryable<MedicalRequest> In(ImmunoCareDbContext db, RequestScope scope, RequestScopeViewer viewer, string[] roleCodes) =>
        RequestScopeFilter.Apply(
            db.MedicalRequests.AsNoTracking(),
            scope,
            viewer,
            new RequestScopeSources(db.MedicalRequestAssignments, ChangeRequestVisibility.NamedRequestIds(db, viewer.UserId, roleCodes)));

    /// <summary>Everything the viewer may open: the accessible scope, and their own drafts.</summary>
    public static IQueryable<MedicalRequest> Readable(ImmunoCareDbContext db, RequestScopeViewer viewer, string[] roleCodes)
    {
        var accessible = In(db, RequestScope.Accessible, viewer, roleCodes);
        return db.MedicalRequests.AsNoTracking().Where(r => r.CreatedBy == viewer.UserId || accessible.Any(a => a.Id == r.Id));
    }

    public static async Task<IQueryable<MedicalRequest>> InAsync(
        ImmunoCareDbContext db, RequestScope scope, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
        In(db, scope, await WithUnitsAsync(db, viewer, cancellationToken), await RoleCodesAsync(db, viewer, cancellationToken));

    public static async Task<IQueryable<MedicalRequest>> ReadableAsync(
        ImmunoCareDbContext db, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
        Readable(db, await WithUnitsAsync(db, viewer, cancellationToken), await RoleCodesAsync(db, viewer, cancellationToken));

    private static async Task<string[]> RoleCodesAsync(ImmunoCareDbContext db, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
        [.. await ChangeRequestVisibility.RoleCodesAsync(db, viewer.UserId, cancellationToken)];
}
