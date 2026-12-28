using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Tracking;

// Whose requests a user sees, and what they may do with one (medical-request-tracking.md, decision 1). The one place this
// is decided: every list, count, search, preview and export query goes through RequestScopeFilter, and single requests
// through RequestAccessRules, which must agree with it.

public enum RequestScope
{
    /// <summary>Created by, submitted by, or now assigned to the user.</summary>
    My,

    /// <summary>Raised for a requesting unit the user is in now; needs view-team.</summary>
    Team,

    /// <summary>Every submitted request of the company; needs view-all.</summary>
    All,

    /// <summary>Everything the user may open: search, Quick Track, By Crew and By Clinic.</summary>
    Accessible,
}

/// <summary>Who is asking.</summary>
/// <param name="CanApprove">Holds medical-requests.approve: opens every submitted request, as before.</param>
/// <param name="CanViewTeam">Holds medical-requests.view-team.</param>
/// <param name="CanViewAll">Holds medical-requests.view-all.</param>
/// <param name="UnitIds">The requesting units they are in now. Read for every query, never cached.</param>
public sealed record RequestScopeViewer(int UserId, bool CanApprove, bool CanViewTeam, bool CanViewAll, IReadOnlyList<int> UnitIds)
{
    /// <summary>A viewer without their units, for the store to complete.</summary>
    public static RequestScopeViewer From(int userId, Abstractions.ICurrentPermissions permissions) => new(
        userId,
        permissions.Has(Permissions.MedicalRequestsApprove),
        permissions.Has(Permissions.MedicalRequestsViewTeam),
        permissions.Has(Permissions.MedicalRequestsViewAll),
        []);
}

/// <summary>The other tables the scopes read, already limited to the session's company.</summary>
/// <param name="Assignments">Every assignment; the filter takes the open ones.</param>
/// <param name="NamedRequestIds">The requests whose approvals or escalations name the user (X-7).</param>
public sealed record RequestScopeSources(IQueryable<MedicalRequestAssignment> Assignments, IQueryable<int> NamedRequestIds)
{
    /// <summary>The requests with a clarification sent to the user, drafts excluded (medical-request-actions.md, X-20); null leaves them out.</summary>
    public IQueryable<int>? ClarifiedRequestIds { get; init; }
}

/// <summary>Limits a query of requests to a scope. The caller's query is already limited to the session's company.</summary>
public static class RequestScopeFilter
{
    /// <summary>The permission the scope needs and the viewer doesn't hold; null when they may use it.</summary>
    public static string? MissingPermission(RequestScope scope, RequestScopeViewer viewer) => scope switch
    {
        RequestScope.Team when !viewer.CanViewTeam => Permissions.MedicalRequestsViewTeam,
        RequestScope.All when !viewer.CanViewAll => Permissions.MedicalRequestsViewAll,
        _ => null,
    };

    /// <summary>The scope's requests. Drafts are in none; a scope the viewer may not use is empty, whatever the caller checked.</summary>
    public static IQueryable<MedicalRequest> Apply(
        IQueryable<MedicalRequest> requests, RequestScope scope, RequestScopeViewer viewer, RequestScopeSources sources)
    {
        var submitted = requests.Where(r => r.Stage != MedicalRequestStage.Draft);
        if (MissingPermission(scope, viewer) is not null)
        {
            return submitted.Where(r => false);
        }

        var userId = viewer.UserId;
        var units = viewer.UnitIds;
        var assignments = sources.Assignments;
        switch (scope)
        {
            case RequestScope.My:
                return submitted.Where(r => r.CreatedBy == userId || r.SubmittedBy == userId
                    || assignments.Any(a => a.MedicalRequestId == r.Id && a.AssigneeUserId == userId && a.EndedAt == null));
            case RequestScope.Team:
                return submitted.Where(r => units.Contains(r.RequestingUnitId));
            case RequestScope.All:
                return submitted;
            case RequestScope.Accessible:
                if (viewer.CanApprove || viewer.CanViewAll)
                {
                    return submitted;
                }

                var team = viewer.CanViewTeam;
                var named = sources.ClarifiedRequestIds is { } clarified ? sources.NamedRequestIds.Union(clarified) : sources.NamedRequestIds;
                return submitted.Where(r => r.CreatedBy == userId || r.SubmittedBy == userId
                    || (team && units.Contains(r.RequestingUnitId))
                    || assignments.Any(a => a.MedicalRequestId == r.Id && a.AssigneeUserId == userId && a.EndedAt == null)
                    || named.Contains(r.Id));
            default:
                throw new ArgumentOutOfRangeException(nameof(scope), scope, null);
        }
    }
}

/// <summary>What the viewer may do with one request.</summary>
public enum RequestAccess
{
    /// <summary>Not visible: answered like a request that doesn't exist.</summary>
    None,

    /// <summary>Read it and its tabs; nothing else (T-3).</summary>
    Read,

    /// <summary>Use its commands too, each with its own permission.</summary>
    Act,
}

/// <summary>What <see cref="RequestAccessRules"/> needs about a request.</summary>
/// <param name="AssigneeUserId">The responsible person now; null without one.</param>
/// <param name="NamesViewer">An approval or escalation of it names the viewer (X-7).</param>
public sealed record RequestAccessFacts(
    MedicalRequestStage Stage, int? CreatedBy, int? SubmittedBy, int RequestingUnitId, int? AssigneeUserId, bool NamesViewer)
{
    /// <summary>A clarification about it was sent to the viewer: reading only (medical-request-actions.md, X-20).</summary>
    public bool ClarificationSentToViewer { get; init; }
}

/// <summary>Opening and acting, separated (decision 1).</summary>
public static class RequestAccessRules
{
    public static RequestAccess For(RequestAccessFacts request, RequestScopeViewer viewer)
    {
        if (request.CreatedBy == viewer.UserId)
        {
            return RequestAccess.Act;
        }

        if (request.Stage == MedicalRequestStage.Draft)
        {
            return RequestAccess.None;
        }

        // Today's rule, plus the assignee (T-2).
        if (viewer.CanApprove || request.NamesViewer || request.AssigneeUserId == viewer.UserId)
        {
            return RequestAccess.Act;
        }

        return request.ClarificationSentToViewer || ReadsWithoutClarification(request, viewer) ? RequestAccess.Read : RequestAccess.None;
    }

    /// <summary>
    /// The viewer opens the request only because a clarification was sent to them (X-20): the details must then leave out
    /// clinical information, costs and outcomes, whatever permissions they hold.
    /// </summary>
    public static bool OnlyThroughClarification(RequestAccessFacts request, RequestScopeViewer viewer) =>
        request.ClarificationSentToViewer && For(request with { ClarificationSentToViewer = false }, viewer) == RequestAccess.None;

    private static bool ReadsWithoutClarification(RequestAccessFacts request, RequestScopeViewer viewer) =>
        viewer.CanViewAll
            || request.SubmittedBy == viewer.UserId
            || (viewer.CanViewTeam && viewer.UnitIds.Contains(request.RequestingUnitId));
}
