using System.Text.RegularExpressions;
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
    /// ImmunoCare's own tables. The OpenIddict tables (OAuth applications, authorizations, tokens,
    /// scopes) are the one deliberate exception: their design belongs to the library. They still use
    /// PascalCase names and integer keys, but have no audit fields or client column.
    /// </summary>
    private IReadOnlyList<IEntityType> EntityTypes() =>
        AllEntityTypes().Where(e => e.ClrType.Namespace?.StartsWith("OpenIddict", StringComparison.Ordinal) != true).ToList();

    [Fact]
    public void OnlyTheOpenIddictTablesAreExempt()
    {
        var exempt = AllEntityTypes().Except(EntityTypes()).Select(e => e.GetTableName()).Order().ToList();

        Assert.Equal(["OpenIddictApplications", "OpenIddictAuthorizations", "OpenIddictScopes", "OpenIddictTokens"], exempt);
    }

    [Fact]
    public void TablesAndColumns_ArePascalCase()
    {
        foreach (var entity in AllEntityTypes())
        {
            var table = entity.GetTableName()!;
            Assert.Matches(PascalCase(), table);
            var store = StoreObjectIdentifier.Table(table, entity.GetSchema());
            Assert.All(entity.GetProperties(), p => Assert.Matches(PascalCase(), p.GetColumnName(store)!));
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
