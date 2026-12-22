using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Environments, Module 2 (G2): the Data Protection key ring in the database, with the runtime account, so a sign-in
/// that starts on one instance finishes on another and survives a redeploy.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class DataProtectionTests(TestDatabase database)
{
    private const string InsufficientPrivilege = "42501";

    /// <summary>Like the session cookie's protector: one purpose chain, shared by every instance.</summary>
    private const string Purpose = "ImmunoCare.DatabaseTests.SessionCookie";

    [DatabaseFact]
    public async Task APayloadProtectedByOneInstance_IsReadByAnother_AndByTheNextRelease()
    {
        using var certificate = KeyEncryptionCertificate();
        await using var first = Instance(certificate);
        await using var second = Instance(certificate);

        var cookie = first.GetDataProtector(Purpose).Protect("crew-portal sign-in");

        Assert.Equal("crew-portal sign-in", second.GetDataProtector(Purpose).Unprotect(cookie));

        // A redeploy is a new process with an empty memory: the keys come back from the database.
        await using var nextRelease = Instance(certificate);
        Assert.Equal("crew-portal sign-in", nextRelease.GetDataProtector(Purpose).Unprotect(cookie));
    }

    [DatabaseFact]
    public async Task OutsideDevelopment_TheStoredKeys_AreEncryptedWithTheCertificate()
    {
        using var certificate = KeyEncryptionCertificate();
        await using var instance = Instance(certificate);
        instance.GetDataProtector(Purpose).Protect("x");

        // Every key this test's certificate wrote is an encrypted secret, never the plain master key.
        var plain = await database.ScalarAsync<long>("""
            SELECT count(*) FROM "DataProtectionKeys"
            WHERE "Xml" LIKE '%<masterKey%' AND "Xml" NOT LIKE '%EncryptedData%'
            """);
        Assert.Equal(0L, plain);
        Assert.True(await database.ScalarAsync<long>("""SELECT count(*) FROM "DataProtectionKeys" WHERE "Xml" LIKE '%EncryptedData%'""") > 0);
    }

    [DatabaseFact]
    public async Task TheRuntimeAccount_CanAddKeys_ButNeverChangeOrDeleteThem()
    {
        var runtime = database.RuntimeConnectionString;

        Assert.Null(await TestDatabase.TryExecuteAsync(runtime, """INSERT INTO "DataProtectionKeys" ("FriendlyName", "Xml") VALUES ('test', '<key/>')"""));
        Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(runtime, """UPDATE "DataProtectionKeys" SET "Xml" = '<key/>'"""));
        Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(runtime, """DELETE FROM "DataProtectionKeys" """));
    }

    /// <summary>One API instance: its own service provider and connection pool, with the API's Data Protection setup.</summary>
    private ServiceProvider Instance(X509Certificate2 certificate) =>
        TestDatabase.Services(database.RuntimeConnectionString, services => services.AddImmunoCareDataProtection(true, certificate));

    /// <summary>A throwaway certificate, loaded the way the API loads the secret store's (ephemeral key set).</summary>
    private static X509Certificate2 KeyEncryptionCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=ImmunoCare test key encryption", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var created = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pkcs12), null, X509KeyStorageFlags.EphemeralKeySet);
    }
}
