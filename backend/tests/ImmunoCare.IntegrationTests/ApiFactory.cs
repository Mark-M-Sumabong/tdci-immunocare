using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Hosts the API in the "Testing" environment so developer User Secrets
/// (loaded only in Development) never leak into test runs.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string FrontendOrigin = "http://localhost:5174";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Cors:AllowedOrigins:0", FrontendOrigin);
        // Placeholder only: tests resolve persistence services but never open a connection.
        builder.UseSetting("ConnectionStrings:ImmunoCare", "Host=localhost;Database=immunocare_tests;Username=test;Password=test");
    }
}
