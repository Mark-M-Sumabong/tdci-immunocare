using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Dashboard;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Domain.Users;
using ImmunoCare.Infrastructure.Auditing;
using ImmunoCare.Infrastructure.Authentication;
using ImmunoCare.Infrastructure.Authorization;
using ImmunoCare.Infrastructure.Context;
using ImmunoCare.Infrastructure.Dashboard;
using ImmunoCare.Infrastructure.Persistence;
using ImmunoCare.Infrastructure.Persistence.Seeding;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;

namespace ImmunoCare.Infrastructure;

public static class DependencyInjection
{
    public const string ConnectionStringName = "ImmunoCare";

    /// <summary>The configuration section of the Create Medical Request settings.</summary>
    public const string ClinicScheduleSettingsSection = "MedicalRequests";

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
        services.AddScoped<IRequestOrigin>(sp => sp.GetRequiredService<RequestContext>());

        services.AddScoped<AuditingInterceptor>();
        services.AddScoped<ChangeHistoryScope>();
        services.AddScoped<ChangeHistoryInterceptor>();
        services.AddDbContext<ImmunoCareDbContext>((serviceProvider, options) =>
            options
                .UseNpgsql(serviceProvider.GetRequiredService<NpgsqlDataSource>())
                // In this order: audit fields first, then the change history records the final values.
                .AddInterceptors(
                    serviceProvider.GetRequiredService<AuditingInterceptor>(),
                    serviceProvider.GetRequiredService<ChangeHistoryInterceptor>())
                .UseOpenIddict<int>());

        // Audit trail and access log (Module 12).
        services.AddScoped<IAccessLog, AccessLogWriter>();
        services.AddScoped<IAuditQueries, AuditQueries>();

        // OpenIddict keeps OAuth applications, authorizations and tokens in this database (integer keys).
        // The token server itself is configured in the Api.
        services.AddOpenIddict()
            .AddCore(options => options.UseEntityFrameworkCore()
                .UseDbContext<ImmunoCareDbContext>()
                .ReplaceDefaultEntities<int>());

        // PBKDF2-HMAC-SHA512 with 210,000 iterations (OWASP recommendation); older hashes are
        // upgraded automatically at the next successful sign-in.
        services.Configure<PasswordHasherOptions>(options => options.IterationCount = 210_000);
        services.AddSingleton<IPasswordHasher<User>, PasswordHasher<User>>();
        services.AddScoped<IUserAccounts, UserAccounts>();
        services.AddScoped<ISystemRoleSync, SystemRoleSync>();
        services.AddScoped<IUserAdministration, UserAdministration>();

        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IClientDirectory, ClientDirectory>();
        services.AddSingleton<SchemaStatus>();
        services.AddScoped<IDatabaseConnectivityCheck, DatabaseConnectivityCheck>();
        services.AddScoped<IDatabaseMigrator, DatabaseMigrator>();
        services.AddScoped<IDemoDataSeeder, DemoDataSeeder>();
        services.AddScoped<IDemoClinicSeeder, DemoClinicSeeder>();
        services.AddScoped<ClientCalendars>();
        services.AddScoped<IDashboardQueries, DashboardQueries>();

        // Create Medical Request: drafts and the choices Step 1 offers.
        services.AddScoped<IMedicalRequestDraftStore, MedicalRequestDraftStore>();
        services.AddScoped<IMedicalRequestDrafts, MedicalRequestDraftService>();
        services.AddScoped<IMedicalRequestLookups, MedicalRequestLookups>();
        services.AddScoped<IMedicalRequestRecommendations, MedicalRequestRecommendationService>();
        services.AddScoped<IStandardLookupSync, StandardLookupSync>();
        services.AddScoped<IServiceCoverageStore, ServiceCoverageStore>();
        services.AddScoped<IServiceCoverageDrafts, ServiceCoverageDraftService>();
        services.AddScoped<IServiceCoverageLookups, ServiceCoverageLookups>();
        services.AddScoped<IPackageRecommendations, PackageRecommendationService>();
        services.AddScoped<IStandardServiceCoverageSync, StandardServiceCoverageSync>();

        // Step 3: Clinic & Schedule. MedicalRequests:MinDaysBeforeJoining sets the close-to-joining warning (section 12.7).
        var scheduleSettings = configuration.GetSection(ClinicScheduleSettingsSection).Get<ClinicScheduleSettings>() ?? new ClinicScheduleSettings();
        if (scheduleSettings.MinDaysBeforeJoining < 0)
        {
            throw new InvalidOperationException($"{ClinicScheduleSettingsSection}:MinDaysBeforeJoining must be 0 or more.");
        }

        services.AddSingleton(scheduleSettings);
        services.AddScoped<IClinicScheduleStore, ClinicScheduleStore>();
        services.AddScoped<IClinicScheduleDrafts, ClinicScheduleDraftService>();
        services.AddScoped<IClinicLookups, ClinicLookups>();
        services.AddScoped<IClinicAvailability, ClinicAvailabilityService>();
        services.AddScoped<IScheduleRecommendations, ScheduleRecommendationService>();

        return services;
    }
}
