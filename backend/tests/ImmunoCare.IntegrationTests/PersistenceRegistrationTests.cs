using ImmunoCare.Application.Abstractions;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ImmunoCare.IntegrationTests;

public sealed class PersistenceRegistrationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public void Services_ResolveWithoutOpeningConnection()
    {
        using var scope = factory.Services.CreateScope();

        var dbContext = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
        var check = scope.ServiceProvider.GetRequiredService<IDatabaseConnectivityCheck>();

        Assert.Equal("Npgsql.EntityFrameworkCore.PostgreSQL", dbContext.Database.ProviderName);
        Assert.NotNull(check);
    }

    [Fact]
    public void DataSource_IsSharedSingleton()
    {
        using var first = factory.Services.CreateScope();
        using var second = factory.Services.CreateScope();

        Assert.Same(
            first.ServiceProvider.GetRequiredService<NpgsqlDataSource>(),
            second.ServiceProvider.GetRequiredService<NpgsqlDataSource>());
    }
}
