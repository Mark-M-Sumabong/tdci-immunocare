using ImmunoCare.Api.Hosting;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace ImmunoCare.IntegrationTests;

/// <summary>Platform hardening, Module 2: settings checked before the API is built.</summary>
public sealed class ConfigurationCheckTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Secret = "s3cret-value-never-printed";

    /// <summary>A complete production configuration; each test breaks one part of it.</summary>
    private static Dictionary<string, string?> Production() => new()
    {
        ["ConnectionStrings:ImmunoCare"] = $"Host=db.internal;Database=immunocare;Username=app;Password={Secret}",
        ["AllowedHosts"] = "immunocare.example.com",
        ["Authentication:Issuer"] = "https://immunocare.example.com/",
        ["Authentication:SpaClient:RedirectUris:0"] = "https://immunocare.example.com/auth/callback",
        ["Authentication:SpaClient:PostLogoutRedirectUris:0"] = "https://immunocare.example.com/",
        ["Authentication:SigningCertificate:Base64"] = "c2lnbmluZw==",
        ["Authentication:EncryptionCertificate:Base64"] = "ZW5jcnlwdGlvbg==",
        ["Attachments:Storage:LocalDisk:PersistentVolume"] = "true",
    };

    private static IReadOnlyList<string> Problems(Dictionary<string, string?> settings, string environment = "Production") =>
        ConfigurationChecks.Find(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), new Environment(environment));

    [Fact]
    public void ACompleteProductionConfiguration_HasNoProblems() => Assert.Empty(Problems(Production()));

    [Fact]
    public void TheApiInTests_HasNoProblems() =>
        Assert.Empty(ConfigurationChecks.Find(factory.Services.GetRequiredService<IConfiguration>(), new Environment("Testing")));

    [Theory]
    [InlineData("AllowedHosts", null, "AllowedHosts is not set")]
    [InlineData("AllowedHosts", "*", "AllowedHosts must not be '*'")]
    [InlineData("AllowedHosts", "immunocare.example.com;*", "AllowedHosts must not be '*'")]
    [InlineData("Authentication:Issuer", null, "Authentication:Issuer is not set")]
    [InlineData("Authentication:Issuer", "http://immunocare.example.com/", "Authentication:Issuer must be an absolute https address")]
    [InlineData("Authentication:SpaClient:RedirectUris:0", null, "Authentication:SpaClient:RedirectUris is empty")]
    [InlineData("Authentication:SpaClient:RedirectUris:0", "http://immunocare.example.com/auth/callback", "RedirectUris:0 must be an absolute https address")]
    [InlineData("Authentication:SpaClient:PostLogoutRedirectUris:0", "/signed-out", "PostLogoutRedirectUris:0 must be an absolute https address")]
    [InlineData("Authentication:SigningCertificate:Base64", null, "SigningCertificate:Base64 is not set")]
    [InlineData("Authentication:EncryptionCertificate:Base64", "", "EncryptionCertificate:Base64 is not set")]
    [InlineData("ConnectionStrings:ImmunoCare", null, "ConnectionStrings:ImmunoCare is not set")]
    [InlineData("Cors:AllowedOrigins:0", "http://app.example.com", "Cors:AllowedOrigins:0 must be an origin")]
    [InlineData("Cors:AllowedOrigins:0", "https://app.example.com/", "Cors:AllowedOrigins:0 must be an origin")]
    [InlineData("Cors:AllowedOrigins:0", "https://app.example.com/path", "Cors:AllowedOrigins:0 must be an origin")]
    [InlineData("Attachments:Storage:LocalDisk:PersistentVolume", null, "Attachments:Storage:LocalDisk:PersistentVolume is not true")]
    [InlineData("Attachments:Storage:LocalDisk:PersistentVolume", "false", "Attachments:Storage:LocalDisk:PersistentVolume is not true")]
    [InlineData("Attachments:Storage:Provider", "InMemory", "Attachments:Storage:Provider InMemory is for automated tests only")]
    public void InProduction_EachRule_IsChecked(string key, string? value, string expected)
    {
        var settings = Production();
        if (value is null)
        {
            settings.Remove(key);
        }
        else
        {
            settings[key] = value;
        }

        var problem = Assert.Single(Problems(settings));

        Assert.Contains(expected, problem);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void InDevelopmentAndTests_OnlyAddressesThatDontParse_AndTheConnectionString_AreProblems(string environment)
    {
        // No AllowedHosts, issuer, redirect addresses or certificates; http is fine.
        Assert.Empty(Problems(new()
        {
            ["ConnectionStrings:ImmunoCare"] = "Host=localhost",
            ["Authentication:SpaClient:RedirectUris:0"] = "http://localhost:5174/auth/callback",
            ["Cors:AllowedOrigins:0"] = "http://localhost:5174",
        }, environment));

        var problems = Problems(new()
        {
            ["Authentication:Issuer"] = "localhost:5174",
            ["Authentication:SpaClient:RedirectUris:0"] = "not an address",
        }, environment);

        Assert.Equal(3, problems.Count);
    }

    [Fact]
    public void ACompletelyEmptyProductionConfiguration_ListsEveryProblemAtOnce()
    {
        var problems = Problems([]);

        Assert.Equal(7, problems.Count);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void InDevelopmentAndTests_AnyAttachmentStorage_IsFine(string environment) =>
        Assert.Empty(Problems(new()
        {
            ["ConnectionStrings:ImmunoCare"] = "Host=localhost",
            ["Attachments:Storage:Provider"] = environment == "Testing" ? "InMemory" : "LocalDisk",
        }, environment));

    /// <summary>
    /// The settings files shipped in the image (environments.md, D3): each environment's file holds no secret and no
    /// domain, so with only those files the API refuses to start and names exactly what the platform must still set.
    /// </summary>
    [Theory]
    [InlineData("Staging")]
    [InlineData("Production")]
    public void TheShippedSettingsFile_LeavesTheDomainAndEverySecretToThePlatform(string environment)
    {
        var shipped = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .AddJsonFile($"appsettings.{environment}.json", optional: false)
            .Build();

        var problems = ConfigurationChecks.Find(shipped, new Environment(environment));

        string[] expected =
        [
            "ConnectionStrings:ImmunoCare is not set",
            "AllowedHosts is not set",
            "Authentication:Issuer is not set",
            "Authentication:SpaClient:RedirectUris is empty",
            "Attachments:Storage:LocalDisk:PersistentVolume is not true",
            "Authentication:SigningCertificate:Base64 is not set",
            "Authentication:EncryptionCertificate:Base64 is not set",
        ];
        Assert.Equal(expected.Length, problems.Count);
        Assert.All(expected.Zip(problems), pair => Assert.StartsWith(pair.First, pair.Second));
        Assert.Empty(shipped.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? []);
        Assert.Null(shipped.GetConnectionString("ImmunoCare"));
    }

    [Theory]
    [InlineData("Staging")]
    [InlineData("Production")]
    public void TheShippedSettingsFile_WithThePlatformsSettings_HasNoProblems(string environment)
    {
        var configuration = new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .AddJsonFile($"appsettings.{environment}.json", optional: false)
            .AddInMemoryCollection(Production())
            .Build();

        Assert.Empty(ConfigurationChecks.Find(configuration, new Environment(environment)));
    }

    [Fact]
    public void Messages_NeverContainTheValues()
    {
        var settings = Production();
        settings["Authentication:Issuer"] = $"http://{Secret}.example.com/";
        settings["Cors:AllowedOrigins:0"] = $"http://{Secret}";
        settings["Authentication:SpaClient:RedirectUris:0"] = Secret;

        var problems = Problems(settings);

        Assert.Equal(3, problems.Count);
        Assert.All(problems, problem => Assert.DoesNotContain(Secret, problem));
    }

    [Fact]
    public void InProduction_TheApiDoesNotStart_AndTheMessageListsTheProblems()
    {
        using var production = factory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("AllowedHosts", "*");
        });

        var exception = Assert.Throws<InvalidOperationException>(() => production.CreateClient());

        Assert.Contains("can't start in the Production environment", exception.Message);
        Assert.Contains("AllowedHosts must not be '*'", exception.Message);
        Assert.Contains("Authentication:Issuer is not set", exception.Message);
        Assert.Contains("SigningCertificate:Base64 is not set", exception.Message);
    }

    private sealed class Environment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "ImmunoCare.Api";

        public string ContentRootPath { get; set; } = "";

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
