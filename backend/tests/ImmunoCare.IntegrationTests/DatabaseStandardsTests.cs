using System.Text.RegularExpressions;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Clients;
using ImmunoCare.Domain.Common;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Enforces the shared database standards on the EF model (no database needed):
/// PascalCase names, integer keys, audit fields, and client isolation for client-owned data.
/// A new table that breaks a rule fails here before it reaches a migration.
/// </summary>
public sealed partial class DatabaseStandardsTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [GeneratedRegex("^[A-Z][A-Za-z0-9]*$")]
    private static partial Regex PascalCase();

    private IReadOnlyList<IEntityType> AllEntityTypes()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
        return db.Model.GetEntityTypes().ToList();
    }

    /// <summary>
    /// ImmunoCare's own business tables. Two deliberate kinds of exception, both still with PascalCase names:
    /// <list type="bullet">
    /// <item>The library tables: OpenIddict's (OAuth applications, authorizations, tokens, scopes) and DataProtectionKeys
    /// (the ASP.NET Core Data Protection key ring, environments.md G2). Their design belongs to the library.</item>
    /// <item>The log tables (AuditLogs, AccessLogs): append-only records of changes and access. A log has no changes
    /// of its own (no audit fields), uses 64-bit keys for volume, and may hold rows without a client.</item>
    /// </list>
    /// </summary>
    private IReadOnlyList<IEntityType> EntityTypes() => AllEntityTypes().Where(e => !IsExempt(e)).ToList();

    private static bool IsExempt(IEntityType entity) =>
        entity.ClrType.Namespace?.StartsWith("OpenIddict", StringComparison.Ordinal) == true
        || entity.ClrType == typeof(Microsoft.AspNetCore.DataProtection.EntityFrameworkCore.DataProtectionKey)
        || IsLog(entity);

    private static bool IsLog(IEntityType entity) => entity.ClrType.Namespace == typeof(AuditLog).Namespace;

    [Fact]
    public void OnlyTheLibraryAndLogTablesAreExempt()
    {
        var exempt = AllEntityTypes().Except(EntityTypes()).Select(e => e.GetTableName()).Order().ToList();

        Assert.Equal(
            ["AccessLogs", "AuditIntegrityChecks", "AuditLogs", "DataProtectionKeys", "MedicalRequestEvents", "MedicalRequestVersions", "OpenIddictApplications", "OpenIddictAuthorizations", "OpenIddictScopes", "OpenIddictTokens"],
            exempt);
    }

    [Fact]
    public void LogTables_HaveNoForeignKeysOrClientFilter_AndLongKeys()
    {
        // Entries must outlive the records they mention and never block a change; readers select the client explicitly.
        var logs = AllEntityTypes().Where(IsLog).ToList();

        // AuditLogs, AccessLogs, and the request journal's three tables (medical-request-audit-communication.md, A1, A4).
        Assert.Equal(5, logs.Count);
        foreach (var entity in logs)
        {
            Assert.Empty(entity.GetForeignKeys());
            Assert.Empty(entity.GetDeclaredQueryFilters());
            Assert.Equal(typeof(long), Assert.Single(entity.FindPrimaryKey()!.Properties).ClrType);
        }
    }

    [Fact]
    public void TablesAndColumns_ArePascalCase()
    {
        foreach (var entity in AllEntityTypes())
        {
            var table = entity.GetTableName()!;
            Assert.Matches(PascalCase(), table);
            var store = StoreObjectIdentifier.Table(table, entity.GetSchema());
            // The one exception: concurrency tokens map to PostgreSQL's own system column xmin (not a real column).
            Assert.All(
                entity.GetProperties().Where(p => !(p.IsConcurrencyToken && p.GetColumnName(store) == "xmin")),
                p => Assert.Matches(PascalCase(), p.GetColumnName(store)!));
        }
    }

    [Fact]
    public void EveryTable_HasIntegerIdKeyAndAuditFields()
    {
        foreach (var entity in EntityTypes())
        {
            var key = Assert.Single(entity.FindPrimaryKey()!.Properties);
            Assert.Equal(("Id", typeof(int)), (key.Name, key.ClrType));
            Assert.True(typeof(AuditableEntity).IsAssignableFrom(entity.ClrType), $"{entity.ClrType.Name} lacks audit fields.");
        }
    }

    [Fact]
    public void ClientOwnedTables_AreFilteredAndLinkedToClients()
    {
        var clientOwned = EntityTypes().Where(e => typeof(IClientOwned).IsAssignableFrom(e.ClrType)).ToList();

        Assert.NotEmpty(clientOwned);
        foreach (var entity in clientOwned)
        {
            Assert.NotEmpty(entity.GetDeclaredQueryFilters());
            Assert.Contains(entity.GetForeignKeys(), fk => fk.PrincipalEntityType.ClrType == typeof(Client));
        }
    }

    [Fact]
    public void ReferencesBetweenClientOwnedTables_IncludeClientId()
    {
        var references = EntityTypes()
            .SelectMany(e => e.GetForeignKeys())
            .Where(fk => typeof(IClientOwned).IsAssignableFrom(fk.PrincipalEntityType.ClrType));

        Assert.All(references, fk => Assert.Equal("ClientId", fk.Properties[0].Name));
    }
}
