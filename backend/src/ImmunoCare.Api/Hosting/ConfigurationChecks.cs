using ImmunoCare.Api.Authentication;

namespace ImmunoCare.Api.Hosting;

/// <summary>
/// Settings checked before the API is built (platform-hardening.md, section 2.2). Every problem is collected, so one
/// failed start lists them all. Messages name the setting, never its value, because values can be secrets.
/// Outside Development and Testing, the settings that keep tokens and sign-in safe are required: the allowed host
/// names (a forged Host header is refused), a fixed token issuer (never taken from the request), HTTPS sign-in and
/// CORS addresses, and the token certificates. Checks of other settings stay where those settings are read
/// (e.g. the scheduling numbers and the file storage, in Infrastructure), so every command still gets them.
/// </summary>
public static class ConfigurationChecks
{
    /// <summary>The problems found; empty when the settings are fine.</summary>
    public static IReadOnlyList<string> Find(IConfiguration configuration, IHostEnvironment environment)
    {
        var problems = new List<string>();
        var strict = !environment.IsDevelopment() && !environment.IsEnvironment("Testing");

        if (string.IsNullOrWhiteSpace(configuration.GetConnectionString(Infrastructure.DependencyInjection.ConnectionStringName)))
        {
            problems.Add($"ConnectionStrings:{Infrastructure.DependencyInjection.ConnectionStringName} is not set.");
        }

        CheckAllowedHosts(configuration["AllowedHosts"], strict, problems);

        var auth = configuration.GetSection(AuthenticationSettings.SectionName).Get<AuthenticationSettings>() ?? new();
        const string Auth = AuthenticationSettings.SectionName;
        CheckIssuer(auth.Issuer, strict, problems);
        if (strict && auth.SpaClient.RedirectUris.Length == 0)
        {
            problems.Add($"{Auth}:SpaClient:RedirectUris is empty: without it nobody can sign in.");
        }

        CheckAddresses(auth.SpaClient.RedirectUris, $"{Auth}:SpaClient:RedirectUris", strict, problems);
        CheckAddresses(auth.SpaClient.PostLogoutRedirectUris, $"{Auth}:SpaClient:PostLogoutRedirectUris", strict, problems);
        CheckOrigins(configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [], strict, problems);

        if (strict)
        {
            foreach (var (name, certificate) in new[] { ("SigningCertificate", auth.SigningCertificate), ("EncryptionCertificate", auth.EncryptionCertificate) })
            {
                if (string.IsNullOrWhiteSpace(certificate.Base64))
                {
                    problems.Add($"{Auth}:{name}:Base64 is not set: outside Development, token certificates come from the secret store.");
                }
            }
        }

        return problems;
    }

    /// <summary>Stops the start with every problem in one message.</summary>
    public static void ThrowIfInvalid(IConfiguration configuration, IHostEnvironment environment)
    {
        var problems = Find(configuration, environment);
        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                $"The API can't start in the {environment.EnvironmentName} environment; fix these settings (docs/operations/configuration.md):"
                + string.Concat(problems.Select(problem => $"{Environment.NewLine}- {problem}")));
        }
    }

    private static void CheckAllowedHosts(string? value, bool strict, List<string> problems)
    {
        if (!strict)
        {
            return;
        }

        var hosts = (value ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (hosts.Length == 0)
        {
            problems.Add("AllowedHosts is not set: list the host names the API is reached by, separated by ';'.");
        }
        else if (hosts.Contains("*"))
        {
            problems.Add("AllowedHosts must not be '*': list the host names the API is reached by.");
        }
    }

    private static void CheckIssuer(string? issuer, bool strict, List<string> problems)
    {
        const string Key = $"{AuthenticationSettings.SectionName}:Issuer";
        if (string.IsNullOrWhiteSpace(issuer))
        {
            if (strict)
            {
                problems.Add($"{Key} is not set: outside Development the token issuer is fixed, never taken from the request.");
            }

            return;
        }

        if (!Uri.TryCreate(issuer, UriKind.Absolute, out var uri) || !IsAllowedScheme(uri, strict))
        {
            problems.Add($"{Key} must be an absolute {(strict ? "https" : "http or https")} address.");
        }
    }

    private static void CheckAddresses(string[] addresses, string key, bool strict, List<string> problems)
    {
        for (var index = 0; index < addresses.Length; index++)
        {
            if (!Uri.TryCreate(addresses[index], UriKind.Absolute, out var uri) || !IsAllowedScheme(uri, strict))
            {
                problems.Add($"{key}:{index} must be an absolute {(strict ? "https" : "http or https")} address.");
            }
        }
    }

    private static void CheckOrigins(string[] origins, bool strict, List<string> problems)
    {
        // Empty is fine: the bundled frontend is served from the API's own origin and needs no CORS.
        for (var index = 0; index < origins.Length; index++)
        {
            var origin = origins[index];
            var valid = Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                && IsAllowedScheme(uri, strict)
                && uri.AbsolutePath == "/" && uri.Query.Length == 0 && uri.Fragment.Length == 0
                && !origin.EndsWith('/');
            if (!valid)
            {
                problems.Add(
                    $"Cors:AllowedOrigins:{index} must be an origin like {(strict ? "https" : "http")}://app.example.com: "
                    + $"{(strict ? "https, " : "")}no path and no trailing '/'.");
            }
        }
    }

    private static bool IsAllowedScheme(Uri uri, bool strict) =>
        uri.Scheme == Uri.UriSchemeHttps || (!strict && uri.Scheme == Uri.UriSchemeHttp);
}
