using ImmunoCare.Api;
using ImmunoCare.Api.Authentication;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Api.Hosting;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Storage;
using ImmunoCare.Infrastructure;

const string CheckDatabaseFlag = "--check-database";
const string SeedDemoDataFlag = "--seed-demo-data";
const string FrontendCorsPolicy = "Frontend";

// Everything after --create-user belongs to that command, not to the host's configuration.
var createUserAt = Array.IndexOf(args, CreateUserCommand.Flag);
var createUserArguments = createUserAt >= 0 ? args[(createUserAt + 1)..] : null;
var hostArguments = createUserAt >= 0 ? args[..createUserAt] : args;

var checkDatabase = hostArguments.Contains(CheckDatabaseFlag);
var seedDemoData = hostArguments.Contains(SeedDemoDataFlag);
var seedDemoClinics = hostArguments.Contains(SeedDemoClinicsCommand.Flag);
var seedDemoCosts = hostArguments.Contains(SeedDemoCostsCommand.Flag);
var seedStagingFixtures = hostArguments.Contains(SeedStagingFixturesCommand.Flag);
var seedDemoCrewRecords = hostArguments.Contains(SeedDemoCrewRecordsCommand.Flag);
var seedDemoJoinings = hostArguments.Contains(SeedDemoJoiningsCommand.Flag);
var rebuildCrewProfiles = hostArguments.Contains(RebuildCrewProfilesCommand.Flag);
var migrate = hostArguments.Contains(MigrateCommand.Flag);
var builder = WebApplication.CreateBuilder(
    hostArguments.Where(arg =>
        arg != CheckDatabaseFlag && arg != SeedDemoDataFlag && arg != SeedDemoClinicsCommand.Flag && arg != SeedDemoCostsCommand.Flag
        && arg != SeedStagingFixturesCommand.Flag && arg != SeedDemoCrewRecordsCommand.Flag && arg != RebuildCrewProfilesCommand.Flag
        && arg != SeedDemoJoiningsCommand.Flag && arg != MigrateCommand.Flag).ToArray());

if (migrate)
{
    // The deployment step needs only the database services: no web host, no token certificates.
    if (MigrateCommand.UseMigrationConnection(builder.Configuration, builder.Environment.IsDevelopment()) is { } migrateError)
    {
        Console.Error.WriteLine($"{migrateError} Nothing was changed.");
        return 1;
    }

    await using var migrationServices = new ServiceCollection()
        .AddLogging()
        .AddInfrastructure(builder.Configuration)
        .BuildServiceProvider();
    return await MigrateCommand.RunAsync(migrationServices, builder.Configuration, builder.Environment.IsDevelopment());
}

// Platform hardening, Module 2: every settings problem at once, before anything is built (ConfigurationChecks.cs).
ConfigurationChecks.ThrowIfInvalid(builder.Configuration, builder.Environment);

// Validation errors name fields as the JSON does (camelCase), so forms can show each error next to its field.
builder.Services.AddControllers().UseJsonNamesInValidationErrors();
builder.Services.AddImmunoCareOpenApi();

// Every error response is RFC 9457 "problem details" JSON with a traceId to match the server log;
// exception messages and stack traces never reach the client.
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<UnstorableTextHandler>();
builder.Services.AddInfrastructure(builder.Configuration);
// What the viewer may do on a request (detail page): read from the access token's permission claims.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentPermissions, AccessTokenPermissions>();
builder.Services.AddSingleton<ImmunoCare.Api.Hosting.VerifyAttempts>();
builder.Services.AddImmunoCareHealthChecks();
// Roles, the OIDC client, standard lookups and the SLA backfill: in the background, one instance at a time (StartupTasks.cs).
builder.Services.AddImmunoCareStartupTasks();
// In-app notices from the outbox, in the background (outbox-dispatcher.md).
builder.Services.AddHostedService<OutboxDispatcherWorker>();
builder.AddImmunoCareTelemetry();
builder.AddImmunoCareAuthentication();

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddPolicy(FrontendCorsPolicy, policy =>
    policy.WithOrigins(allowedOrigins).AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

if (checkDatabase)
{
    return await DatabaseCheckCommand.RunAsync(app.Services);
}

if (seedDemoData)
{
    // Fictional demo clients and crew must never reach a real database.
    if (!app.Environment.IsDevelopment())
    {
        Console.Error.WriteLine(
            $"{SeedDemoDataFlag} only runs in the Development environment (current: {app.Environment.EnvironmentName}). Nothing was changed.");
        return 1;
    }

    return await SeedDemoDataCommand.RunAsync(app.Services);
}

if (seedDemoClinics)
{
    // Fictional sample clinics must never reach a real database either.
    if (!app.Environment.IsDevelopment())
    {
        Console.Error.WriteLine(
            $"{SeedDemoClinicsCommand.Flag} only runs in the Development environment (current: {app.Environment.EnvironmentName}). Nothing was changed.");
        return 1;
    }

    return await SeedDemoClinicsCommand.RunAsync(app.Services);
}

if (seedDemoCosts)
{
    // Made-up prices for business review must never reach a real database.
    if (!app.Environment.IsDevelopment())
    {
        Console.Error.WriteLine(
            $"{SeedDemoCostsCommand.Flag} only runs in the Development environment (current: {app.Environment.EnvironmentName}). Nothing was changed.");
        return 1;
    }

    return await SeedDemoCostsCommand.RunAsync(app.Services);
}

if (seedDemoCrewRecords)
{
    // Made-up medical records must never reach a real database.
    if (!app.Environment.IsDevelopment())
    {
        Console.Error.WriteLine(
            $"{SeedDemoCrewRecordsCommand.Flag} only runs in the Development environment (current: {app.Environment.EnvironmentName}). Nothing was changed.");
        return 1;
    }

    return await SeedDemoCrewRecordsCommand.RunAsync(app.Services);
}

if (seedDemoJoinings)
{
    // Made-up assignments must never reach a real database.
    if (!app.Environment.IsDevelopment())
    {
        Console.Error.WriteLine(
            $"{SeedDemoJoiningsCommand.Flag} only runs in the Development environment (current: {app.Environment.EnvironmentName}). Nothing was changed.");
        return 1;
    }

    return await SeedDemoJoiningsCommand.RunAsync(app.Services);
}

if (rebuildCrewProfiles)
{
    return await RebuildCrewProfilesCommand.RunAsync(app.Services);
}

if (seedStagingFixtures)
{
    // Fictional records for staging only: Development has its own demo seeds, and production must never get them.
    if (SeedStagingFixturesCommand.Refusal(app.Environment) is { } refusal)
    {
        Console.Error.WriteLine($"{refusal} Nothing was changed.");
        return 1;
    }

    return await SeedStagingFixturesCommand.RunAsync(app.Services);
}

if (createUserArguments is not null)
{
    return await CreateUserCommand.RunAsync(app.Services, createUserArguments);
}

// Step 4: the attachment storage is checked now (e.g. LocalDisk's RootPath), not at the first upload (section 13.2).
app.Services.GetRequiredService<IFileStorage>();

// Unhandled exceptions are logged with their trace id and answered with a generic 500 problem.
app.UseExceptionHandler();
// Empty error responses (404, 405, …) get a problem-details body too.
app.UseStatusCodePages();
app.UseSecurityHeaders();

// The API description: for developers, and in Testing so a test can keep frontend/src/api/generated/openapi.json in
// step with the code (platform-hardening.md, 2.4). Never mapped in staging or production.
if (OpenApiSetup.IsMapped(app.Environment))
{
    app.MapOpenApi().AllowAnonymous();
}

if (!app.Environment.IsDevelopment())
{
    // Browsers remember to use HTTPS only. Behind a cloud load balancer, TLS ends at the balancer and
    // ASPNETCORE_FORWARDEDHEADERS_ENABLED=true (set in the Dockerfile) makes the original scheme visible.
    app.UseHsts();
}

app.UseHttpsRedirection();

var frontendBundled = FrontendHosting.IsBundled(app.Environment);
if (frontendBundled)
{
    app.UseBundledFrontend();
}

app.UseCors(FrontendCorsPolicy);
// Access token → user and client for this request; everything not marked anonymous requires both.
app.UseImmunoCareAuthentication();

app.MapControllers();
app.MapImmunoCareHealthEndpoints();

if (frontendBundled)
{
    app.MapBundledFrontendFallback();
}

await app.RunAsync();
return 0;

/// <summary>Exposed so integration tests can host the API with WebApplicationFactory.</summary>
public partial class Program;
