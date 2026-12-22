using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ImmunoCare.DatabaseTests;

/// <summary>Create Medical Request Step 2 (Service &amp; Coverage) on a real PostgreSQL, as the API's runtime account.</summary>
[Collection(DatabaseCollection.Name)]
public sealed class ServiceCoverageTests(TestDatabase database) : IAsyncLifetime
{
    private ServiceProvider services = null!;
    private int crewMemberId;
    private int pemePurposeId;
    private int unitId;
    private int pemeServiceId;
    private int vaccinationServiceId;
    private int otherServiceId;
    private int pemePackageId;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        var demo = database.DemoClientId;
        crewMemberId = await database.ScalarAsync<int>($"""SELECT min("Id") FROM "CrewMembers" WHERE "ClientId" = {demo} AND "IsActive" """);
        pemePurposeId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        unitId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "RequestingUnits" WHERE "ClientId" = {demo} AND "Code" = 'HR-MANNING'""");
        pemeServiceId = await ServiceTypeIdAsync(demo, "PEME");
        vaccinationServiceId = await ServiceTypeIdAsync(demo, "VACCINATION");
        otherServiceId = await ServiceTypeIdAsync(demo, "OTHER");
        pemePackageId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "MedicalPackages" WHERE "ClientId" = {demo} AND "Code" = '{StandardServiceCoverage.SeafarerPemePackageCode}'""");
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    private Task<int> ServiceTypeIdAsync(int clientId, string code) =>
        database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalServiceTypes" WHERE "ClientId" = {clientId} AND "Code" = '{code}'""");

    private AsyncServiceScope Demo(int? userId = null) => TestDatabase.Request(services, database.DemoClientId, userId ?? database.DemoUserId);

    private async Task<DraftSaved> CreateDraftAsync(int? purposeId = null)
    {
        await using var scope = Demo();
        var result = await scope.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>().CreateAsync(
            new MedicalRequestDraftInput(
                RequestType: "MedicalService",
                RequestTypeOtherText: null,
                CrewMemberId: crewMemberId,
                PurposeId: purposeId ?? pemePurposeId,
                DeploymentId: null,
                Priority: "Standard",
                RequestingUnitId: unitId,
                TargetCompletionDate: DateOnly.FromDateTime(DateTime.UtcNow).AddDays(14),
                Remarks: null),
            CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, result.Outcome);
        return result.Saved!;
    }

    private async Task<DraftSaveResult> SaveAsync(int draftId, ServiceCoverageInput input, int? userId = null, int? clientId = null)
    {
        await using var scope = TestDatabase.Request(services, clientId ?? database.DemoClientId, userId ?? database.DemoUserId);
        return await scope.ServiceProvider.GetRequiredService<IServiceCoverageDrafts>().UpdateAsync(draftId, input, CancellationToken.None);
    }

    private async Task<ServiceCoverageView?> ViewAsync(int draftId)
    {
        await using var scope = Demo();
        return await scope.ServiceProvider.GetRequiredService<IServiceCoverageStore>().GetViewAsync(draftId, CancellationToken.None);
    }

    private ServiceCoverageInput Complete(uint version) =>
        new(version, "advance", [pemeServiceId], null, pemePackageId, "CompanyCovered", null);

    [DatabaseFact]
    public async Task EveryClient_HasTheStandardServiceTypes_AndThePemePackage()
    {
        foreach (var client in new[] { database.DemoClientId, database.NewClientId })
        {
            Assert.Equal(StandardServiceCoverage.ServiceTypes.Count, await database.ScalarAsync<long>(
                $"""SELECT count(*) FROM "MedicalServiceTypes" WHERE "ClientId" = {client}"""));
            Assert.Equal(9L, await database.ScalarAsync<long>(
                $"""
                SELECT count(*) FROM "MedicalPackageInclusions" i
                JOIN "MedicalPackages" p ON p."Id" = i."PackageId"
                WHERE p."ClientId" = {client} AND p."Code" = '{StandardServiceCoverage.SeafarerPemePackageCode}'
                """));
            Assert.Equal(1L, await database.ScalarAsync<long>(
                $"""
                SELECT count(*) FROM "MedicalPackageServiceTypes" x
                JOIN "MedicalPackages" p ON p."Id" = x."PackageId"
                JOIN "MedicalServiceTypes" s ON s."Id" = x."ServiceTypeId"
                WHERE p."ClientId" = {client} AND s."Code" = 'PEME'
                """));
        }
    }

    [DatabaseFact]
    public async Task OnlyTheDemoClient_HasCoveragePolicies()
    {
        Assert.Equal(1L, await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "CoveragePolicies" WHERE "ClientId" = {database.DemoClientId} AND "PurposeId" IS NULL AND "CoverageType" = 'CompanyCovered'"""));
        Assert.Equal(0L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "CoveragePolicies" WHERE "ClientId" = {database.NewClientId}"""));

        await using var scope = Demo();
        var lookups = scope.ServiceProvider.GetRequiredService<IServiceCoverageLookups>();

        // PEME has its own policy since the Cost & Coverage seed (medical-request-cost-tab.md, E2): the same type, from
        // the purpose. Every other purpose still takes the client default.
        var peme = await lookups.GetCoverageDefaultAsync(crewMemberId, pemePurposeId, CancellationToken.None);
        Assert.Equal((CoverageType.CompanyCovered, "purpose"), (peme!.CoverageType, peme.Source));
        var otherPurpose = await database.ScalarAsync<int>(
            $"""SELECT min("Id") FROM "MedicalRequestPurposes" WHERE "ClientId" = {database.DemoClientId} AND "Id" <> {pemePurposeId}""");
        var other = await lookups.GetCoverageDefaultAsync(crewMemberId, otherPurpose, CancellationToken.None);
        Assert.Equal((CoverageType.CompanyCovered, "client"), (other!.CoverageType, other.Source));
    }

    [DatabaseFact]
    public async Task ThePackageList_FollowsTheSelectedServices()
    {
        await using var scope = Demo();
        var lookups = scope.ServiceProvider.GetRequiredService<IServiceCoverageLookups>();

        var forPeme = await lookups.ListPackagesAsync(new PackageQuery([pemeServiceId], pemePurposeId), CancellationToken.None);
        Assert.Equal(pemePackageId, Assert.Single(forPeme).Id);
        Assert.Single(await lookups.ListPackagesAsync(new PackageQuery([pemeServiceId, vaccinationServiceId], pemePurposeId), CancellationToken.None));
        Assert.Empty(await lookups.ListPackagesAsync(new PackageQuery([vaccinationServiceId], pemePurposeId), CancellationToken.None));
        Assert.Empty(await lookups.ListPackagesAsync(new PackageQuery([], pemePurposeId), CancellationToken.None));

        var periodic = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {database.DemoClientId} AND "Code" = 'PERIODIC'""");
        Assert.Empty(await lookups.ListPackagesAsync(new PackageQuery([pemeServiceId], periodic), CancellationToken.None));

        var details = await lookups.GetPackageAsync(pemePackageId, CancellationToken.None);
        Assert.Equal(9, details!.Inclusions.Count);
        Assert.Equal("Medical History & Physical Exam", details.Inclusions[0].Name);
        Assert.StartsWith("Drug", Assert.Single(details.Inclusions, i => i.Conditional).Name, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task AnIncompleteDraft_IsSaved_AndShownAsIncomplete()
    {
        var draft = await CreateDraftAsync();
        Assert.False((await ViewAsync(draft.Id))!.ServiceCoverageComplete);

        var saved = await SaveAsync(draft.Id, new ServiceCoverageInput(draft.Version, "draft", [otherServiceId], "Dental check", null, null, null));

        Assert.Equal(DraftSaveOutcome.Saved, saved.Outcome);
        var view = (await ViewAsync(draft.Id))!;
        Assert.Equal(otherServiceId, Assert.Single(view.Services).ServiceTypeId);
        Assert.Equal("Dental check", view.OtherServiceText);
        Assert.Null(view.CoverageType);
        Assert.False(view.ServiceCoverageComplete);
    }

    [DatabaseFact]
    public async Task ACompleteStep2_IsSaved_ChangedAgain_AndKeepsItsHistory()
    {
        var draft = await CreateDraftAsync();

        var first = await SaveAsync(draft.Id, Complete(draft.Version));
        Assert.Equal(DraftSaveOutcome.Saved, first.Outcome);
        var view = (await ViewAsync(draft.Id))!;
        Assert.True(view.ServiceCoverageComplete);
        Assert.Equal(pemePackageId, view.Package!.Id);
        Assert.False(view.CoverageOverriddenFromPolicy);

        // Partial coverage differs from the demo policy (Company Covered); the second service has no package of its own.
        var second = await SaveAsync(draft.Id, new ServiceCoverageInput(
            first.Saved!.Version, "advance", [pemeServiceId, vaccinationServiceId], null, pemePackageId, "PartiallyCovered", 60));
        Assert.Equal(DraftSaveOutcome.Saved, second.Outcome);
        view = (await ViewAsync(draft.Id))!;
        Assert.Equal(2, view.Services.Count);
        Assert.Equal(60, view.CompanySharePercent);
        Assert.True(view.CoverageOverriddenFromPolicy);
        Assert.True(view.ServiceCoverageComplete);

        Assert.True(await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "AuditLogs" WHERE "EntityType" = 'MedicalRequestServices' AND "Action" = 'Insert'""") >= 2);
    }

    [DatabaseFact]
    public async Task Advance_RefusesAnIncompleteStep2_WithTheContractsMessages()
    {
        var draft = await CreateDraftAsync();

        var result = await SaveAsync(draft.Id, new ServiceCoverageInput(draft.Version, "advance", [pemeServiceId], null, null, "PartiallyCovered", null));

        Assert.Equal(DraftSaveOutcome.Invalid, result.Outcome);
        Assert.Equal(ServiceCoverageValidator.ChoosePackage, Assert.Single(result.Errors![ServiceCoverageFields.PackageId]));
        Assert.Equal(ServiceCoverageValidator.EnterCompanyShare, Assert.Single(result.Errors[ServiceCoverageFields.CompanySharePercent]));
    }

    [DatabaseFact]
    public async Task AStaleVersion_IsRefused_EvenWhenOnlyTheServicesChange()
    {
        var draft = await CreateDraftAsync();
        var first = await SaveAsync(draft.Id, new ServiceCoverageInput(draft.Version, "draft", [pemeServiceId], null, null, null, null));
        Assert.Equal(DraftSaveOutcome.Saved, first.Outcome);
        Assert.NotEqual(draft.Version, first.Saved!.Version);

        // Only the services differ from what is stored: the request row itself would not otherwise change.
        var stale = await SaveAsync(draft.Id, new ServiceCoverageInput(draft.Version, "draft", [vaccinationServiceId], null, null, null, null));
        Assert.Equal(DraftSaveOutcome.StaleVersion, stale.Outcome);

        var current = await SaveAsync(draft.Id, new ServiceCoverageInput(first.Saved.Version, "draft", [vaccinationServiceId], null, null, null, null));
        Assert.Equal(DraftSaveOutcome.Saved, current.Outcome);
        Assert.NotEqual(first.Saved.Version, current.Saved!.Version);
    }

    [DatabaseFact]
    public async Task AnotherUsersOrClientsDraft_AndAnotherClientsChoices_AreNotAvailable()
    {
        var draft = await CreateDraftAsync();
        var input = Complete(draft.Version);

        Assert.Equal(DraftSaveOutcome.NotFound, (await SaveAsync(draft.Id, input, userId: database.DemoUserId + 100_000)).Outcome);
        Assert.Equal(DraftSaveOutcome.NotFound, (await SaveAsync(draft.Id, input, clientId: database.NewClientId)).Outcome);

        var newClientPeme = await ServiceTypeIdAsync(database.NewClientId, "PEME");
        var result = await SaveAsync(draft.Id, input with { ServiceTypeIds = [newClientPeme], PackageId = null, Mode = "draft" });
        Assert.Equal(DraftSaveOutcome.Invalid, result.Outcome);
        Assert.Equal(ServiceCoverageValidator.ServiceUnavailable, Assert.Single(result.Errors![ServiceCoverageFields.ServiceTypeIds]));

        // And the database itself refuses a service row pointing at another client's service type.
        Assert.Equal("23503", await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString,
            $"""
            INSERT INTO "MedicalRequestServices" ("ClientId", "MedicalRequestId", "ServiceTypeId", "CreatedAt")
            VALUES ({database.DemoClientId}, {draft.Id}, {newClientPeme}, now())
            """));
    }

    [DatabaseFact]
    public async Task TheDatabase_RefusesAShareOutOfRange_OrWithoutPartialCoverage()
    {
        var draft = await CreateDraftAsync();
        const string checkViolation = "23514";

        Assert.Equal(checkViolation, await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString,
            $"""UPDATE "MedicalRequests" SET "CoverageType" = 'PartiallyCovered', "CompanySharePercent" = 100 WHERE "Id" = {draft.Id}"""));
        Assert.Equal(checkViolation, await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString,
            $"""UPDATE "MedicalRequests" SET "CoverageType" = 'SelfPay', "CompanySharePercent" = 50 WHERE "Id" = {draft.Id}"""));
        Assert.Equal(checkViolation, await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString,
            $"""UPDATE "MedicalRequests" SET "CoverageOverriddenFromPolicy" = TRUE WHERE "Id" = {draft.Id}"""));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString,
            $"""UPDATE "MedicalRequests" SET "CoverageType" = 'PartiallyCovered', "CompanySharePercent" = 99 WHERE "Id" = {draft.Id}"""));
    }

    [DatabaseFact]
    public async Task TheIdempotentScript_AddsTheStandardRowsForExistingClients_AndRunsTwice()
    {
        // The reviewed deployment path: CI publishes "dotnet ef migrations script --idempotent" as migrations.sql.
        var name = $"{database.DatabaseName}_script";
        var server = TestDatabase.ServerConnectionString!;
        await TestDatabase.TryExecuteAsync(server, $"""CREATE DATABASE "{name}";""");
        var fresh = new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString;
        try
        {
            string upToInitial, all;
            await using (var owner = TestDatabase.Services(fresh))
            await using (var scope = owner.CreateAsyncScope())
            {
                var migrator = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>().GetService<IMigrator>();
                var initial = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>().Database.GetMigrations().First();
                upToInitial = migrator.GenerateScript(toMigration: initial, options: MigrationsSqlGenerationOptions.Idempotent);
                all = migrator.GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
            }

            // A client that existed before Step 1 and Step 2: the later migrations must give it their standard rows.
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, upToInitial));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh,
                """INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES ('OLDCO', 'Old Co', 'Asia/Manila', TRUE, now())"""));

            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, all));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, all));

            Assert.Equal(6L, await database.ScalarAsync<long>("""SELECT count(*) FROM "MedicalServiceTypes" """, fresh));
            Assert.Equal(1L, await database.ScalarAsync<long>("""SELECT count(*) FROM "MedicalPackages" """, fresh));
            Assert.Equal(1L, await database.ScalarAsync<long>("""SELECT count(*) FROM "MedicalPackageServiceTypes" """, fresh));
            // Eight from Step 2, plus the Fit-to-Work Evaluation from ClinicSchedulingData.
            Assert.Equal(9L, await database.ScalarAsync<long>("""SELECT count(*) FROM "MedicalPackageInclusions" """, fresh));
            Assert.Equal(0L, await database.ScalarAsync<long>("""SELECT count(*) FROM "CoveragePolicies" """, fresh));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await TestDatabase.TryExecuteAsync(server, $"""DROP DATABASE IF EXISTS "{name}" WITH (FORCE);""");
        }
    }
}
