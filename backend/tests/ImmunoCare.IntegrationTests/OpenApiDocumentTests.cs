using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using ImmunoCare.Api.Hosting;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Platform hardening, Module 4: the committed API description is the one the code produces, so the frontend's generated
/// types (frontend/src/api/generated/schema.d.ts) can't drift from the API. After an API change, run the tests once with
/// UPDATE_OPENAPI=true, then `npm run api:types` in frontend/, and commit both files.
/// </summary>
public sealed class OpenApiDocumentTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    public const string UpdateVariable = "UPDATE_OPENAPI";

    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        // Keep '<', '>', '&' and non-ASCII text readable in the committed file.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    [Fact]
    public async Task TheCommittedDescription_IsTheOneTheCodeProduces()
    {
        var response = await factory.CreateClient().GetAsync("/openapi/v1.json");
        response.EnsureSuccessStatusCode();
        var produced = Normalize(await response.Content.ReadAsStringAsync());
        var path = CommittedPath();

        if (string.Equals(Environment.GetEnvironmentVariable(UpdateVariable), "true", StringComparison.OrdinalIgnoreCase))
        {
            await File.WriteAllTextAsync(path, produced, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            return;
        }

        Assert.True(File.Exists(path), $"{path} is missing: run the tests with {UpdateVariable}=true.");
        var committed = (await File.ReadAllTextAsync(path)).Replace("\r\n", "\n");
        Assert.True(
            committed == produced,
            $"The API description changed. Run the tests with {UpdateVariable}=true, then `npm run api:types` in frontend/, and commit both files.");
    }

    [Fact]
    public async Task TheDescription_IsStable_BetweenTwoReads()
    {
        var client = factory.CreateClient();
        var first = Normalize(await client.GetStringAsync("/openapi/v1.json"));
        var second = Normalize(await client.GetStringAsync("/openapi/v1.json"));

        Assert.Equal(first, second);
    }

    [Theory]
    [InlineData("Development", true)]
    [InlineData("Testing", true)]
    [InlineData("Staging", false)]
    [InlineData("Production", false)]
    public void TheDescription_IsServedOnlyToDevelopersAndTests(string environment, bool mapped) =>
        Assert.Equal(mapped, OpenApiSetup.IsMapped(new HostEnvironment(environment)));

    [Fact]
    public void EveryTabSectionPayload_IsDescribed()
    {
        var names = OpenApiSetup.SectionPayloadTypes().Select(type => type.Name).ToList();

        // A sample from every tab; the section wrappers (untyped data) are not payloads.
        Assert.Contains("SlaSummarySection", names);
        Assert.Contains("CostOverviewSection", names);
        Assert.Contains("WorkflowTimelineSection", names);
        Assert.Contains("UploadedDocumentsSection", names);
        Assert.DoesNotContain("SlaTabSection", names);
        Assert.DoesNotContain("CostTabSection", names);
    }

    /// <summary>Indented, LF line endings, a final newline: the same bytes on every machine.</summary>
    private static string Normalize(string json) =>
        JsonNode.Parse(json)!.ToJsonString(Indented).Replace("\r\n", "\n") + "\n";

    private static string CommittedPath() => Path.Combine(RepositoryRoot(), "frontend", "src", "api", "generated", "openapi.json");

    internal static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "ImmunoCare.slnx")))
        {
            directory = directory.Parent;
        }

        if (directory is null)
        {
            throw new InvalidOperationException("The repository root (ImmunoCare.slnx) was not found above the test's folder.");
        }

        return directory.FullName;
    }

    private sealed class HostEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "ImmunoCare.Api";

        public string ContentRootPath { get; set; } = "";

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
