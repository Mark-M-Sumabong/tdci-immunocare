using System.Text.Json;
using ImmunoCare.Application.Dashboard;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>Create Medical Request drafts and lookups on a real PostgreSQL, as the API's runtime account.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class MedicalRequestDraftStoreTests(TestDatabase database) : IAsyncLifetime
{
    private ServiceProvider services = null!;
    private int crewMemberId;
    private int deploymentId;
    private int otherCrewDeploymentId;
    private int purposeId;
    private int unitId;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        var demo = database.DemoClientId;
        crewMemberId = await database.ScalarAsync<int>(
            $"""SELECT min("CrewMemberId") FROM "CrewDeployments" WHERE "ClientId" = {demo} AND "Status" = 'Planned'""");
        deploymentId = await database.ScalarAsync<int>(
            $"""SELECT min("Id") FROM "CrewDeployments" WHERE "CrewMemberId" = {crewMemberId} AND "Status" = 'Planned'""");
        otherCrewDeploymentId = await database.ScalarAsync<int>(
            $"""SELECT min("Id") FROM "CrewDeployments" WHERE "ClientId" = {demo} AND "CrewMemberId" <> {crewMemberId} AND "Status" = 'Planned'""");
        purposeId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        unitId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "RequestingUnits" WHERE "ClientId" = {demo} AND "Code" = 'HR-MANNING'""");
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    private MedicalRequestDraftInput Input(string priority = "Standard", int? deployment = -1) => new(
        RequestType: "MedicalService",
        RequestTypeOtherText: null,
        CrewMemberId: crewMemberId,
        PurposeId: purposeId,
        DeploymentId: deployment == -1 ? deploymentId : deployment,
        Priority: priority,
        RequestingUnitId: unitId,
        TargetCompletionDate: DateOnly.FromDateTime(DateTime.UtcNow).AddDays(14),
        Remarks: "For PEME and regulatory clearance.");

    private AsyncServiceScope Demo(int? userId = null) => TestDatabase.Request(services, database.DemoClientId, userId ?? database.DemoUserId);

    private async Task<DraftSaved> CreateAsync()
    {
        await using var scope = Demo();
        var result = await scope.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>().CreateAsync(Input(), CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, result.Outcome);
        return result.Saved!;
    }

    [DatabaseFact]
    public async Task ADraft_CanBeCreated_Read_AndUpdated()
    {
        var created = await CreateAsync();
        Assert.True(RequestNumber.IsValid(created.RequestNumber));
        Assert.Equal(MedicalRequestStage.Draft, created.Status);

        await using (var scope = Demo())
        {
            var view = await scope.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>().GetAsync(created.Id, CancellationToken.None);
            Assert.NotNull(view);
            Assert.Equal(created.RequestNumber, view.RequestNumber);
            Assert.Equal(created.Version, view.Version);
            Assert.Contains("(Crew ID: CRW-", view.CrewMember.DisplayName);
            Assert.Equal("PEME (Pre-Employment Medical Examination)", view.Purpose.Name);
            Assert.Equal("HR – Manning & Deployment", view.RequestingUnit.Name);
            Assert.Equal(DeploymentStatus.Planned, view.Deployment!.Status);
            Assert.StartsWith(view.Deployment.VesselName + " / Joining – ", view.Deployment.Label);
        }

        await using (var scope = Demo())
        {
            var drafts = scope.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>();
            var updated = await drafts.UpdateAsync(created.Id, Input("Urgent", deployment: null) with { Version = created.Version }, CancellationToken.None);
            Assert.Equal(DraftSaveOutcome.Saved, updated.Outcome);
            Assert.Equal(created.RequestNumber, updated.Saved!.RequestNumber);
            Assert.NotEqual(created.Version, updated.Saved.Version);

            var view = await drafts.GetAsync(created.Id, CancellationToken.None);
            Assert.Equal(MedicalRequestPriority.Urgent, view!.Priority);
            Assert.Null(view.Deployment);
        }

        // The change history recorded both saves, in the same transactions (Module 12a).
        Assert.Equal(2L, await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "AuditLogs" WHERE "EntityType" = 'MedicalRequests' AND "EntityId" = {created.Id}"""));
    }

    [DatabaseFact]
    public async Task AStaleVersion_IsRefused()
    {
        var created = await CreateAsync();
        await using var scope = Demo();
        var drafts = scope.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>();
        Assert.Equal(DraftSaveOutcome.Saved,
            (await drafts.UpdateAsync(created.Id, Input("Urgent") with { Version = created.Version }, CancellationToken.None)).Outcome);

        var stale = await drafts.UpdateAsync(created.Id, Input("Critical") with { Version = created.Version }, CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.StaleVersion, stale.Outcome);
        Assert.Equal("Urgent", await database.ScalarAsync<string>($"""SELECT "Priority" FROM "MedicalRequests" WHERE "Id" = {created.Id}"""));
    }

    [DatabaseFact]
    public async Task ConcurrentCreates_GetDistinctConsecutiveNumbers()
    {
        const int count = 8;
        var saved = await Task.WhenAll(Enumerable.Range(0, count).Select(_ => Task.Run(CreateAsync)));

        var sequences = saved.Select(s => long.Parse(s.RequestNumber[8..])).Order().ToList();
        Assert.Equal(count, sequences.Distinct().Count());
        Assert.Equal(sequences[0] + count - 1, sequences[^1]);
    }

    [DatabaseFact]
    public async Task ADraft_IsVisibleOnlyToItsCreator_InItsClient()
    {
        var created = await CreateAsync();

        await using (var otherUser = Demo(userId: database.DemoUserId + 100_000))
        {
            var drafts = otherUser.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>();
            Assert.Null(await drafts.GetAsync(created.Id, CancellationToken.None));
            Assert.Equal(DraftSaveOutcome.NotFound,
                (await drafts.UpdateAsync(created.Id, Input() with { Version = created.Version }, CancellationToken.None)).Outcome);
        }

        await using var otherClient = TestDatabase.Request(services, database.NewClientId, database.DemoUserId);
        Assert.Null(await otherClient.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>().GetAsync(created.Id, CancellationToken.None));
    }

    [DatabaseFact]
    public async Task AnotherCrewMembersDeployment_IsRefused_ByTheRules_AndByTheDatabase()
    {
        await using (var scope = Demo())
        {
            var result = await scope.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>()
                .CreateAsync(Input(deployment: otherCrewDeploymentId), CancellationToken.None);
            Assert.Equal(DraftSaveOutcome.Invalid, result.Outcome);
            Assert.True(result.Errors!.ContainsKey(MedicalRequestFields.DeploymentId));
        }

        var created = await CreateAsync();
        Assert.Equal("23503", await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString,
            $"""UPDATE "MedicalRequests" SET "DeploymentId" = {otherCrewDeploymentId} WHERE "Id" = {created.Id}"""));
    }

    [DatabaseFact]
    public async Task AnotherClientsLookups_AreNotAvailable()
    {
        var newClientPurpose = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {database.NewClientId} AND "Code" = 'PEME'""");
        await using var scope = Demo();

        var result = await scope.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>()
            .CreateAsync(Input() with { PurposeId = newClientPurpose }, CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.Invalid, result.Outcome);
        Assert.Equal(MedicalRequestDraftValidator.PurposeUnavailable, Assert.Single(result.Errors![MedicalRequestFields.PurposeId]));
    }

    [DatabaseFact]
    public async Task Drafts_DoNotMoveTheDashboard()
    {
        async Task<string> FiguresAsync()
        {
            await using var scope = Demo();
            var dashboard = await scope.ServiceProvider.GetRequiredService<IDashboardQueries>().GetAsync(CancellationToken.None);
            return JsonSerializer.Serialize(new { dashboard.Summary, dashboard.Pipeline, dashboard.RequestTypes, dashboard.Turnaround });
        }

        var before = await FiguresAsync();
        await CreateAsync();

        Assert.Equal(before, await FiguresAsync());
    }

    [DatabaseFact]
    public async Task Lookups_OfferActiveCrew_AndOnlyCurrentDeployments()
    {
        await using var scope = Demo();
        var lookups = scope.ServiceProvider.GetRequiredService<IMedicalRequestLookups>();

        var page = await lookups.SearchCrewAsync(new CrewSearch(null, 1, 5), CancellationToken.None);
        Assert.Equal(5, page.Items.Count);
        Assert.True(page.HasMore);
        var nextPage = await lookups.SearchCrewAsync(new CrewSearch(null, 2, 5), CancellationToken.None);
        Assert.Empty(page.Items.Select(c => c.Id).Intersect(nextPage.Items.Select(c => c.Id)));

        var number = await database.ScalarAsync<string>($"""SELECT "EmployeeNumber" FROM "CrewMembers" WHERE "Id" = {crewMemberId}""");
        Assert.Equal(crewMemberId, Assert.Single((await lookups.SearchCrewAsync(new CrewSearch(number, 1, 20), CancellationToken.None)).Items).Id);

        var deployments = await lookups.ListDeploymentsAsync(crewMemberId, CancellationToken.None);
        Assert.Contains(deployments, d => d.Id == deploymentId);
        Assert.All(deployments, d => Assert.True(d.Status is DeploymentStatus.Planned or DeploymentStatus.Onboard));

        var finished = await database.ScalarAsync<int>(
            $"""SELECT min("CrewMemberId") FROM "CrewDeployments" WHERE "ClientId" = {database.DemoClientId} AND "Status" = 'Completed'""");
        Assert.Empty(await lookups.ListDeploymentsAsync(finished, CancellationToken.None));

        Assert.Equal(StandardLookups.Purposes.Select(p => p.Code), (await lookups.ListPurposesAsync(CancellationToken.None)).Select(p => p.Code));
        Assert.Equal(StandardLookups.RequestingUnits.Select(u => u.Code), (await lookups.ListRequestingUnitsAsync(CancellationToken.None)).Select(u => u.Code));
    }
}
