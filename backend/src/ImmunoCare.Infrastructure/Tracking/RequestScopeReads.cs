using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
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
    /// <param name="withClarified">
    /// Also the requests a clarification was sent to the viewer about (medical-request-actions.md, X-20). Only for opening
    /// one, its notices and its clarifications: lists, figures and commands leave them out, as being asked a question
    /// gives neither an overview nor anything to do.
    /// </param>
    public static IQueryable<MedicalRequest> In(
        ImmunoCareDbContext db, RequestScope scope, RequestScopeViewer viewer, string[] roleCodes, bool withClarified = false) =>
        RequestScopeFilter.Apply(
            db.MedicalRequests.AsNoTracking(),
            scope,
            viewer,
            new RequestScopeSources(db.MedicalRequestAssignments, ChangeRequestVisibility.NamedRequestIds(db, viewer.UserId, roleCodes))
            {
                ClarifiedRequestIds = withClarified ? ClarifiedRequestIds(db, viewer.UserId) : null,
            });

    /// <summary>The requests with a clarification sent to the user, whatever became of it; never a draft's.</summary>
    public static IQueryable<int> ClarifiedRequestIds(ImmunoCareDbContext db, int userId) =>
        db.RequestClarifications
            .Where(c => c.Status != ClarificationStatus.Draft && c.Recipients.Any(r => r.UserId == userId))
            .Select(c => c.MedicalRequestId);

    /// <summary>Everything the viewer may open: the accessible scope, what they were asked about, and their own drafts.</summary>
    public static IQueryable<MedicalRequest> Readable(ImmunoCareDbContext db, RequestScopeViewer viewer, string[] roleCodes)
    {
        var accessible = In(db, RequestScope.Accessible, viewer, roleCodes, withClarified: true);
        return db.MedicalRequests.AsNoTracking().Where(r => r.CreatedBy == viewer.UserId || accessible.Any(a => a.Id == r.Id));
    }

    public static async Task<IQueryable<MedicalRequest>> InAsync(
        ImmunoCareDbContext db, RequestScope scope, RequestScopeViewer viewer, CancellationToken cancellationToken, bool withClarified = false) =>
        In(db, scope, await WithUnitsAsync(db, viewer, cancellationToken), await RoleCodesAsync(db, viewer, cancellationToken), withClarified);

    public static async Task<IQueryable<MedicalRequest>> ReadableAsync(
        ImmunoCareDbContext db, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
        Readable(db, await WithUnitsAsync(db, viewer, cancellationToken), await RoleCodesAsync(db, viewer, cancellationToken));

    private static async Task<string[]> RoleCodesAsync(ImmunoCareDbContext db, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
        [.. await ChangeRequestVisibility.RoleCodesAsync(db, viewer.UserId, cancellationToken)];
}
