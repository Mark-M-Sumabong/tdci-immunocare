using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Dashboard;
using ImmunoCare.Infrastructure.Context;
using ImmunoCare.Infrastructure.Dashboard;
using ImmunoCare.Infrastructure.Persistence;
using ImmunoCare.Infrastructure.Persistence.Seeding;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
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

        // One RequestContext per request, readable as both the current client and the current user.
        services.AddScoped<RequestContext>();
        services.AddScoped<ICurrentClient>(sp => sp.GetRequiredService<RequestContext>());
        services.AddScoped<ICurrentUser>(sp => sp.GetRequiredService<RequestContext>());

        services.AddScoped<AuditingInterceptor>();
        services.AddDbContext<ImmunoCareDbContext>((serviceProvider, options) =>
            options
                .UseNpgsql(serviceProvider.GetRequiredService<NpgsqlDataSource>())
                .AddInterceptors(serviceProvider.GetRequiredService<AuditingInterceptor>()));

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IClientDirectory, ClientDirectory>();
        services.AddScoped<IDatabaseConnectivityCheck, DatabaseConnectivityCheck>();
        services.AddScoped<IDatabaseMigrator, DatabaseMigrator>();
        services.AddScoped<IDemoDataSeeder, DemoDataSeeder>();
        services.AddScoped<IDashboardQueries, DashboardQueries>();

        return services;
    }
}
