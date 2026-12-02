using ImmunoCare.Application.Abstractions;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ImmunoCare.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "ImmunoCare";

    /// <summary>
    /// Registers one shared <see cref="NpgsqlDataSource"/> (use it directly with Dapper),
    /// the EF Core context on top of it, and infrastructure services.
    /// The connection string is read lazily, so the API starts without database configuration.
    /// </summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSingleton(_ =>
        {
            var connectionString = configuration.GetConnectionString(ConnectionStringName);
            if (string.IsNullOrWhiteSpace(connectionString))
            {
                throw new InvalidOperationException(
                    $"Connection string 'ConnectionStrings:{ConnectionStringName}' is not configured.");
            }

            return new NpgsqlDataSourceBuilder(connectionString).Build();
        });

        services.AddDbContext<ImmunoCareDbContext>((serviceProvider, options) =>
            options.UseNpgsql(serviceProvider.GetRequiredService<NpgsqlDataSource>()));

        services.AddScoped<IDatabaseConnectivityCheck, DatabaseConnectivityCheck>();

        return services;
    }
}
