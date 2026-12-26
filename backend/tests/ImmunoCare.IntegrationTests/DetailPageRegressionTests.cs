using System.Text;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.IntegrationTests.TrackingWorld;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// The detail page answers exactly as it did before the tracking flow (medical-request-tracking.md, decision 6): the frame
/// and every tab, in every status, for three viewers, against <c>Snapshots/detail-page.txt</c>. The file was recorded before
/// the tracking tabs were built. When a change to the page itself is meant, run this test with UPDATE_SNAPSHOTS=true and
/// review the difference.
/// </summary>
public sealed class DetailPageRegressionTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    public const string UpdateVariable = "UPDATE_SNAPSHOTS";

    private static readonly string[] Tabs = ["", "/overview", "/request-details", "/documents", "/process-tracking", "/sla"];

    [Fact]
    public async Task EveryTab_InEveryStatus_ForEveryViewer_IsUnchanged()
    {
        var answers = new StringBuilder();
        foreach (var stage in Enum.GetValues<MedicalRequestStage>().Where(s => s != MedicalRequestStage.Draft))
        {
            await using var host = Host(factory, new World { FullPage = true }, stage);
            (string Name, HttpClient Client)[] viewers =
            [
                ("requester", AsRequester(host, Permissions.MedicalRequestsViewCommunication, Permissions.MedicalRequestsUploadDocuments)),
                ("medical officer", As(host, MedicalOfficer, [.. Permissions.All.Select(p => p.Code).Where(p => p != Permissions.MedicalRequestsViewTeam)])),
                ("team reader", As(host, TeamReader, Permissions.MedicalRequestsViewTeam, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewClearance)),
            ];
            foreach (var (name, client) in viewers)
            {
                foreach (var tab in Tabs)
                {
                    var response = await client.GetAsync($"{Base}/{RequestId}{tab}");
                    answers.Append(stage).Append(" | ").Append(name).Append(" | ").Append(tab.Length == 0 ? "frame" : tab[1..]).Append(" | ")
                        .Append((int)response.StatusCode).Append(' ').Append(await response.Content.ReadAsStringAsync()).Append('\n');
                }
            }
        }

        var path = Path.Combine(OpenApiDocumentTests.RepositoryRoot(), "backend", "tests", "ImmunoCare.IntegrationTests", "Snapshots", "detail-page.txt");
        if (Environment.GetEnvironmentVariable(UpdateVariable) == "true")
        {
            await File.WriteAllTextAsync(path, answers.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        }

        // Line by line, so a failure names the status, the viewer and the tab.
        var recorded = (await File.ReadAllTextAsync(path)).Replace("\r\n", "\n").Split('\n');
        Assert.Equal(recorded, answers.ToString().Split('\n'));
    }
}
