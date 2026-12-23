using ImmunoCare.Application.Abstractions;
using ImmunoCare.Domain.Auditing;

namespace ImmunoCare.Infrastructure.Context;

/// <summary>
/// Per-request holder of the current client and user (registered as scoped).
/// The Api layer sets it once, early in the request, and everything else only reads it.
/// </summary>
public sealed class RequestContext : ICurrentClient, ICurrentUser, IRequestOrigin, ICurrentChannel
{
    public int? ClientId { get; private set; }

    public int? UserId { get; private set; }

    public string? IpAddress { get; private set; }

    public void SetClient(int clientId)
    {
        if (ClientId is not null && ClientId != clientId)
        {
            throw new InvalidOperationException("The client of a request cannot change once set.");
        }

        ClientId = clientId;
    }

    public void SetUser(int userId) => UserId = userId;

    public void SetIpAddress(string? ipAddress) => IpAddress = ipAddress;

    private EventChannel? channel;

    /// <summary>Set by the Api from the token's OIDC client; System without a user, Api for a user with no channel set.</summary>
    public EventChannel Channel => channel ?? (UserId is null ? EventChannel.System : EventChannel.Api);

    public void SetChannel(EventChannel value) => channel = value;
}
