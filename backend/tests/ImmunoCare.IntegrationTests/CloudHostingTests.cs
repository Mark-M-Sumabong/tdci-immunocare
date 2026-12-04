using System.Net;
using ImmunoCare.Application.Abstractions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>Module 9: health probes, security headers and serving the bundled frontend.</summary>
public sealed class CloudHostingTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private HttpClient CreateClient(IDatabaseConnectivityCheck database) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
                services.AddScoped(_ => database)))
            .CreateClient();

    [Fact]
    public async Task Live_IsHealthy_EvenWhenTheDatabaseIsDown()
    {
        using var client = CreateClient(new FakeDatabase(reachable: false));

        var response = await client.GetAsync("/health/live");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Ready_IsHealthy_WhenTheDatabaseIsReachable()
    {
        using var client = CreateClient(new FakeDatabase(reachable: true));

        var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Ready_Is503WithoutDetails_WhenTheDatabaseIsDown()
    {
        using var client = CreateClient(new FakeDatabase(reachable: false));

        var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.Equal("Unhealthy", body);
        Assert.DoesNotContain(FakeDatabase.InternalDetail, body);
    }

    [Fact]
    public async Task Ready_Is503_WhenMigrationsAreMissing()
    {
        // A new version deployed before its migration ran gets no traffic.
        using var client = CreateClient(new OutdatedDatabase());

        var response = await client.GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Unhealthy", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("/api/health")]
    [InlineData("/health/live")]
    [InlineData("/api/does-not-exist")]
    public async Task EveryResponse_HasSecurityHeaders(string path)
    {
        using var client = CreateClient(new FakeDatabase(reachable: true));

        var response = await client.GetAsync(path);

        Assert.Equal("nosniff", Header(response, "X-Content-Type-Options"));
        Assert.Equal("DENY", Header(response, "X-Frame-Options"));
        Assert.Equal("no-referrer", Header(response, "Referrer-Policy"));
        Assert.Contains("default-src 'self'", Header(response, "Content-Security-Policy"));
        Assert.Contains("frame-ancestors 'none'", Header(response, "Content-Security-Policy"));
    }

    [Fact]
    public async Task WithoutBundledFrontend_UnknownPathsAreNotServed()
    {
        using var client = CreateClient(new FakeDatabase(reachable: true));

        var signedOut = await client.GetAsync("/crew/123");
        var signedIn = await client.SignedInAs(userId: 7).GetAsync("/crew/123");

        Assert.Equal(HttpStatusCode.Unauthorized, signedOut.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, signedIn.StatusCode);
    }

    [Fact]
    public async Task WithBundledFrontend_ServesTheAppAndKeepsApiErrorsAsJson()
    {
        var webRoot = Directory.CreateTempSubdirectory("immunocare-wwwroot-");
        try
        {
            await File.WriteAllTextAsync(Path.Combine(webRoot.FullName, "index.html"), "<!doctype html><title>ImmunoCare</title>");
            Directory.CreateDirectory(Path.Combine(webRoot.FullName, "assets"));
            await File.WriteAllTextAsync(Path.Combine(webRoot.FullName, "assets", "index-abc123.js"), "console.log(1);");

            using var client = factory.WithWebHostBuilder(builder =>
                {
                    builder.UseWebRoot(webRoot.FullName);
                    builder.ConfigureTestServices(services =>
                        services.AddScoped<IDatabaseConnectivityCheck>(_ => new FakeDatabase(reachable: true)));
                })
                .CreateClient();

            var root = await client.GetAsync("/");
            Assert.Equal(HttpStatusCode.OK, root.StatusCode);
            Assert.Contains("<title>ImmunoCare</title>", await root.Content.ReadAsStringAsync());
            Assert.Equal("no-cache", root.Headers.CacheControl?.ToString());

            // A page of the single-page app (deep link / browser refresh) returns the app.
            var deepLink = await client.GetAsync("/crew/123");
            Assert.Equal(HttpStatusCode.OK, deepLink.StatusCode);
            Assert.Equal("text/html", deepLink.Content.Headers.ContentType?.MediaType);

            var asset = await client.GetAsync("/assets/index-abc123.js");
            Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
            Assert.Contains("immutable", asset.Headers.CacheControl?.ToString());

            // Unknown API paths never return the app's HTML: 401 problem JSON when signed out, 404 when signed in.
            var unknownApi = await client.GetAsync("/api/does-not-exist");
            Assert.Equal(HttpStatusCode.Unauthorized, unknownApi.StatusCode);
            Assert.Equal("application/problem+json", unknownApi.Content.Headers.ContentType?.MediaType);
            using var signedIn = new HttpRequestMessage(HttpMethod.Get, "/api/does-not-exist");
            signedIn.Headers.Add(TestUser.Header, "7:1");
            var unknownApiSignedIn = await client.SendAsync(signedIn);
            Assert.Equal(HttpStatusCode.NotFound, unknownApiSignedIn.StatusCode);
            Assert.Equal("application/problem+json", unknownApiSignedIn.Content.Headers.ContentType?.MediaType);

            var health = await client.GetAsync("/health/live");
            Assert.Equal("Healthy", await health.Content.ReadAsStringAsync());
        }
        finally
        {
            webRoot.Delete(recursive: true);
        }
    }

    private static string Header(HttpResponseMessage response, string name) =>
        response.Headers.TryGetValues(name, out var values) ? string.Join(",", values) : "";

    private sealed class OutdatedDatabase : IDatabaseConnectivityCheck
    {
        public Task CheckAsync(CancellationToken cancellationToken) => throw new DatabaseSchemaOutdatedException(1);
    }

    private sealed class FakeDatabase(bool reachable) : IDatabaseConnectivityCheck
    {
        public const string InternalDetail = "password authentication failed for user immunocare_app";

        public Task CheckAsync(CancellationToken cancellationToken) =>
            reachable ? Task.CompletedTask : throw new InvalidOperationException(InternalDetail);
    }
}
