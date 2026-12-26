namespace ImmunoCare.Application.Tracking;

// The supporting endpoints (medical-request-tracking.md, section 4.4): who a request can be assigned to, and which
// requesting units a user is in.

/// <param name="Roles">Their roles' names, to tell two people with one name apart.</param>
public sealed record AssignableUserView(int Id, string Name, IReadOnlyList<string> Roles);

/// <param name="Items">By name, at most <see cref="IAssignableUsers.Limit"/>.</param>
/// <param name="HasMore">Others match too: search by name.</param>
public sealed record AssignableUsersView(IReadOnlyList<AssignableUserView> Items, bool HasMore);

public interface IAssignableUsers
{
    public const int Limit = 20;

    /// <summary>
    /// The company's active users who can view medical requests, by name; null when the request isn't one the viewer can open.
    /// The caller has checked the assign permission.
    /// </summary>
    Task<AssignableUsersView?> FindAsync(int requestId, RequestScopeViewer viewer, string? search, CancellationToken cancellationToken);
}

/// <param name="IsActive">An inactive unit takes no new requests, but its earlier ones still belong to its team.</param>
public sealed record RequestingUnitView(int Id, string Code, string Name, bool IsActive);

public sealed record UserRequestingUnitsView(int UserId, IReadOnlyList<int> RequestingUnitIds);

public enum TeamChangeOutcome
{
    Done,

    /// <summary>No such user in the company.</summary>
    UserNotFound,

    /// <summary>One of the units isn't the company's.</summary>
    UnitNotFound,
}

/// <summary>The users of each requesting unit: its team (T-4). For administrators, who manage users.</summary>
public interface IRequestingUnitTeams
{
    Task<IReadOnlyList<RequestingUnitView>> UnitsAsync(CancellationToken cancellationToken);

    /// <summary>Null when there is no such user in the company.</summary>
    Task<UserRequestingUnitsView?> OfUserAsync(int userId, CancellationToken cancellationToken);

    /// <summary>Replaces the user's units; it applies to their next request to the API. The change history keeps who changed what.</summary>
    Task<TeamChangeOutcome> SetAsync(int userId, IReadOnlyCollection<int> requestingUnitIds, CancellationToken cancellationToken);
}
