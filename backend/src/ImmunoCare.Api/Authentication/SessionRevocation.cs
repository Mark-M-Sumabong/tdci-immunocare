using System.Globalization;
using OpenIddict.Abstractions;

namespace ImmunoCare.Api.Authentication;

/// <summary>Ends every session of a user: all their refresh tokens and authorizations are revoked.</summary>
public interface ISessionRevocation
{
    Task RevokeAllAsync(int userId, CancellationToken cancellationToken);
}

/// <summary>
/// Open tabs and devices can no longer renew their access tokens; the current access token (15 minutes
/// at most) is the only thing left. Used at sign-out and when an administrator deactivates a user.
/// </summary>
internal sealed class SessionRevocation(IOpenIddictTokenManager tokens, IOpenIddictAuthorizationManager authorizations)
    : ISessionRevocation
{
    public async Task RevokeAllAsync(int userId, CancellationToken cancellationToken)
    {
        var subject = userId.ToString(CultureInfo.InvariantCulture);
        await tokens.RevokeBySubjectAsync(subject, cancellationToken);
        await authorizations.RevokeBySubjectAsync(subject, cancellationToken);
    }
}
