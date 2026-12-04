using ImmunoCare.Api;
using ImmunoCare.Api.Hosting;
using ImmunoCare.Infrastructure;

const string CheckDatabaseFlag = "--check-database";
const string SeedDemoDataFlag = "--seed-demo-data";
const string FrontendCorsPolicy = "Frontend";

var checkDatabase = args.Contains(CheckDatabaseFlag);
var seedDemoData = args.Contains(SeedDemoDataFlag);
var builder = WebApplication.CreateBuilder(
    args.Where(arg => arg != CheckDatabaseFlag && arg != SeedDemoDataFlag).ToArray());

builder.Services.AddControllers();
builder.Services.AddOpenApi();

// Every error response is RFC 9457 "problem details" JSON with a traceId to match the server log;
// exception messages and stack traces never reach the client.
builder.Services.AddProblemDetails();
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddImmunoCareHealthChecks();
builder.AddImmunoCareTelemetry();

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

// Unhandled exceptions are logged with their trace id and answered with a generic 500 problem.
app.UseExceptionHandler();
// Empty error responses (404, 405, …) get a problem-details body too.
app.UseStatusCodePages();
app.UseSecurityHeaders();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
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

if (app.Environment.IsDevelopment())
{
    // Temporary: picks the client from configuration until login exists (Module 10).
    app.UseMiddleware<DevelopmentClientSelectionMiddleware>();
}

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
