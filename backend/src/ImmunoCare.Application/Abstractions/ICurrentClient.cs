namespace ImmunoCare.Application.Abstractions;

/// <summary>
/// The client the current request works in. Every query on client-owned data is limited
/// to this client; when it is null, those queries return nothing (fail closed).
/// Set once per request, from the signed-in user (Module 10) or, in Development only,
/// from configuration.
/// </summary>
public interface ICurrentClient
{
    int? ClientId { get; }
}

/// <summary>The signed-in user, recorded in the audit fields. Null until authentication exists (Module 10).</summary>
public interface ICurrentUser
{
    int? UserId { get; }
}

/// <summary>Where the current request came from, for the access log. Null outside a web request.</summary>
public interface IRequestOrigin
{
    string? IpAddress { get; }
}

/// <summary>
/// The signed-in user's permissions (the codes in <c>Permissions</c>), for rules that depend on who is looking, e.g.
/// which actions a request offers. Endpoint access itself stays with <c>[RequirePermission]</c>. Fails closed: false
/// outside a signed-in request.
/// </summary>
public interface ICurrentPermissions
{
    bool Has(string permission);
}

/// <summary>
/// The app the current call came through, for the request journal (medical-request-audit-communication.md, A1.1): from
/// the signed-in token's OIDC client, never from a request header. System outside a signed-in web request.
/// </summary>
public interface ICurrentChannel
{
    ImmunoCare.Domain.Auditing.EventChannel Channel { get; }
}
