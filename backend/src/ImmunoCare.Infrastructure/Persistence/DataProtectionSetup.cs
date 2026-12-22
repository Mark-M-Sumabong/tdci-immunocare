using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.Infrastructure.Persistence;

/// <summary>
/// ASP.NET Core Data Protection, which protects the sign-in session cookie (environments.md, G2). The key ring is kept
/// in the database, so every instance reads the same keys and a redeploy keeps them: a sign-in that starts on one
/// instance can finish on another. Outside Development the keys are encrypted with the token encryption certificate,
/// so a copy of the table alone can't forge or read a cookie.
/// </summary>
public static class DataProtectionSetup
{
    /// <summary>Fixed, so every instance (and every release) isolates its payloads the same way.</summary>
    public const string ApplicationName = "ImmunoCare";

    /// <param name="persistToDatabase">False only for the automated API tests, which have no database.</param>
    /// <param name="keyEncryption">The certificate that encrypts the keys at rest; null in Development and tests.</param>
    public static IDataProtectionBuilder AddImmunoCareDataProtection(
        this IServiceCollection services, bool persistToDatabase, X509Certificate2? keyEncryption)
    {
        var builder = services.AddDataProtection().SetApplicationName(ApplicationName);
        if (persistToDatabase)
        {
            builder.PersistKeysToDbContext<ImmunoCareDbContext>();
        }

        if (keyEncryption is not null)
        {
            // Unprotect names the certificate explicitly: on Linux, decryption would otherwise look for it in a
            // certificate store the container doesn't have.
            builder.ProtectKeysWithCertificate(keyEncryption).UnprotectKeysWithAnyCertificate(keyEncryption);
        }

        return builder;
    }
}
