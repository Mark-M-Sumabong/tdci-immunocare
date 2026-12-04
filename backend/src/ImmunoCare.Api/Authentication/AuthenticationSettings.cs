namespace ImmunoCare.Api.Authentication;

/// <summary>The "Authentication" configuration section.</summary>
public sealed class AuthenticationSettings
{
    public const string SectionName = "Authentication";

    /// <summary>
    /// Fixed token issuer (e.g. "https://immunocare.example.com/"). Optional: when empty, the address
    /// of the incoming request is used, which is right when the app is reached through one domain.
    /// </summary>
    public string? Issuer { get; set; }

    /// <summary>The frontend's sign-in page; the authorization endpoint sends signed-out users here.</summary>
    public string LoginPath { get; set; } = "/login";

    public SpaClientSettings SpaClient { get; set; } = new();

    /// <summary>Signs tokens. Required outside Development and Testing.</summary>
    public CertificateSettings SigningCertificate { get; set; } = new();

    /// <summary>Encrypts authorization codes and refresh tokens. Required outside Development and Testing.</summary>
    public CertificateSettings EncryptionCertificate { get; set; } = new();
}

/// <summary>The React app, registered as a public OIDC client (no secret; PKCE instead).</summary>
public sealed class SpaClientSettings
{
    public const string ClientId = "immunocare-spa";

    public string DisplayName { get; set; } = "ImmunoCare web app";

    /// <summary>Where the app receives the authorization code, e.g. "https://immunocare.example.com/auth/callback".</summary>
    public string[] RedirectUris { get; set; } = [];

    /// <summary>Where the browser may return after signing out.</summary>
    public string[] PostLogoutRedirectUris { get; set; } = [];
}

/// <summary>A PKCS#12 (.pfx) certificate, supplied by the secret store as base64 text.</summary>
public sealed class CertificateSettings
{
    public string? Base64 { get; set; }

    public string? Password { get; set; }
}
