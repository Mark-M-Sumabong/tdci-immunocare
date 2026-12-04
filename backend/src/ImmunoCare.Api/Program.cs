using ImmunoCare.Api;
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
builder.Services.AddInfrastructure(builder.Configuration);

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
    return await SeedDemoDataCommand.RunAsync(app.Services);
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.UseCors(FrontendCorsPolicy);
app.MapControllers();

await app.RunAsync();
return 0;

/// <summary>Exposed so integration tests can host the API with WebApplicationFactory.</summary>
public partial class Program;
