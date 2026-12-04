namespace ImmunoCare.Api.Authentication;

/// <summary>Names used in ImmunoCare's tokens, in addition to the standard OIDC claims.</summary>
public static class ImmunoCareClaims
{
    /// <summary>The user's client (<c>Clients.Id</c>). Every data request is limited to this client.</summary>
    public const string Client = "immunocare_client";

    /// <summary>The audience of access tokens: this API.</summary>
    public const string ApiAudience = "immunocare-api";
}
