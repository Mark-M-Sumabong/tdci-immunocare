using System.Security.Cryptography;
using System.Text;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// My Requests, Module 2 (medical-request-list.md): the list's reads on a real PostgreSQL as the API's runtime account.
/// Each test signs in a new user, so other tests' requests never show up in "mine".
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class RequestListTests(TestDatabase database) : IAsyncLifetime
{
    private ServiceProvider services = null!;
    private int[] crewIds = [];
    private int pemePurposeId;
    private int unitId;
    private int pemeServiceId;
    private int pemePackageId;
    private int healthFirstId;
    private int medicalOfficerId;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        var demo = database.DemoClientId;
        crewIds =
        [
            await database.ScalarAsync<int>($"""SELECT max("Id") FROM "CrewMembers" WHERE "ClientId" = {demo} AND "IsActive" """),
            await database.ScalarAsync<int>($"""SELECT min("Id") FROM "CrewMembers" WHERE "ClientId" = {demo} AND "IsActive" """),
        ];
        pemePurposeId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        unitId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "RequestingUnits" WHERE "ClientId" = {demo} AND "Code" = 'HR-MANNING'""");
        pemeServiceId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalServiceTypes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        pemePackageId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "MedicalPackages" WHERE "ClientId" = {demo} AND "Code" = '{StandardServiceCoverage.SeafarerPemePackageCode}'""");
        healthFirstId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "Clinics" WHERE "ClientId" = {demo} AND "Name" = 'HealthFirst Medical Center'""");
        medicalOfficerId = await UserAsync(SystemRoles.MedicalOfficer);
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    private async Task<int> UserAsync(string role)
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser("DEMO", $"list.{role.ToLowerInvariant()}.{Guid.NewGuid():N}@demo.example", $"List {role}",
                Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private AsyncServiceScope Demo(int userId) => TestDatabase.Request(services, database.DemoClientId, userId);

    private static DateOnly ManilaToday() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);

    /// <summary>A Thursday far from the days the other tests book, avoiding HealthFirst's holiday closures.</summary>
    private static DateOnly Thursday(int weeks)
    {
        var date = ManilaToday().AddDays(7 * (200 + weeks));
        while (date.DayOfWeek != DayOfWeek.Thursday)
        {
            date = date.AddDays(1);
        }

        return (date.Month, date.Day) is (12, 25) or (12, 30) or (1, 1) ? date.AddDays(7) : date;
    }

    private static byte[] Pdf(string marker) =>
        Encoding.ASCII.GetBytes($"%PDF-1.7\n1 0 obj << /Type /Catalog /Marker ({marker}) >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    private static string NewKey() => Guid.NewGuid().ToString();

    private static RequestListQuery Query(
        RequestListStatus status = RequestListStatus.All, string? search = null, RequestListSort sort = RequestListSort.Updated, int page = 1, int pageSize = 20) =>
        new(RequestListScope.Mine, status, search, sort, page, pageSize);

    private async Task<int> DraftAsync(int userId, int crewMemberId, int targetInDays)
    {
        await using var scope = Demo(userId);
        var created = await scope.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>().CreateAsync(
            new MedicalRequestDraftInput("MedicalService", null, crewMemberId, pemePurposeId, null, "Urgent", unitId, ManilaToday().AddDays(targetInDays), null),
            CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, created.Outcome);
        return created.Saved!.Id;
    }

    /// <summary>A request of the user, submitted for 09:00 that day at HealthFirst and approved by the medical officer.</summary>
    private async Task<int> ApprovedRequestAsync(int userId, DateOnly day)
    {
        int id;
        uint version;
        await using (var scope = Demo(userId))
        {
            var provider = scope.ServiceProvider;
            var created = await provider.GetRequiredService<IMedicalRequestDrafts>().CreateAsync(
                new MedicalRequestDraftInput("MedicalService", null, crewIds[0], pemePurposeId, null, "Urgent", unitId, ManilaToday().AddDays(1500), null),
                CancellationToken.None);
            var coverage = await provider.GetRequiredService<IServiceCoverageDrafts>().UpdateAsync(
                created.Saved!.Id,
                new ServiceCoverageInput(created.Saved.Version, "advance", [pemeServiceId], null, pemePackageId, "CompanyCovered", null),
                CancellationToken.None);
            var schedule = await provider.GetRequiredService<IClinicScheduleDrafts>().UpdateAsync(
                created.Saved.Id, new ClinicScheduleInput(coverage.Saved!.Version, "advance", healthFirstId, day, "09:00", null), CancellationToken.None);
            Assert.Equal(DraftSaveOutcome.Saved, schedule.Result.Outcome);
            foreach (var code in new[]
                     {
                         StandardDocumentTypes.CrewInformationSheetCode, StandardDocumentTypes.PreviousMedicalRecordCode,
                         StandardDocumentTypes.ValidIdPassportCode, StandardDocumentTypes.VaccinationRecordCode,
                     })
            {
                var typeId = await database.ScalarAsync<int>(
                    $"""SELECT "Id" FROM "DocumentTypes" WHERE "ClientId" = {database.DemoClientId} AND "Code" = '{code}'""");
                var uploaded = await provider.GetRequiredService<IMedicalRequestAttachments>().UploadAsync(
                    created.Saved.Id,
                    new AttachmentUploadInput(new MemoryStream(Pdf($"{code}-{Guid.NewGuid():N}")), $"{code}.pdf", typeId.ToString(), null),
                    CancellationToken.None);
                Assert.Equal(AttachmentOutcome.Saved, uploaded.Outcome);
            }

            var submitted = await provider.GetRequiredService<ISubmitMedicalRequests>().SubmitAsync(
                created.Saved.Id, new SubmitInput(schedule.Result.Saved!.Version, true), NewKey(), CancellationToken.None);
            Assert.Equal(SubmitOutcome.Submitted, submitted.Outcome);
            (id, version) = (created.Saved.Id, submitted.Submitted!.Version);
        }

        await using (var scope = Demo(medicalOfficerId))
        {
            var provider = scope.ServiceProvider;
            var decided = await new RequestDecisionService(
                    provider.GetRequiredService<IRequestDecisionStore>(), provider.GetRequiredService<ICurrentUser>(),
                    new Granted(Permissions.MedicalRequestsApprove), TimeProvider.System)
                .ApproveAsync(id, new ApproveInput(version, null), NewKey(), CancellationToken.None);
            Assert.Equal(DecideOutcome.Decided, decided.Outcome);
        }

        return id;
    }

    private async Task<RequestListPage> ListAsync(int userId, RequestListQuery query, int? clientId = null)
    {
        await using var scope = TestDatabase.Request(services, clientId ?? database.DemoClientId, userId);
        return await scope.ServiceProvider.GetRequiredService<IRequestListStore>().ListAsync(query, userId, CancellationToken.None);
    }

    // ---- Whose requests (L1) ----

    [DatabaseFact]
    public async Task TheList_HoldsOnlyTheRequestsTheUserCreated()
    {
        var mine = await UserAsync(SystemRoles.CrewingOfficer);
        var theirs = await UserAsync(SystemRoles.CrewingOfficer);
        var a = await DraftAsync(mine, crewIds[0], 30);
        var b = await DraftAsync(mine, crewIds[1], 31);
        var other = await DraftAsync(theirs, crewIds[0], 32);

        var page = await ListAsync(mine, Query());

        Assert.Equal([a, b], page.Rows.Select(r => r.Id).Order());
        Assert.DoesNotContain(other, page.Rows.Select(r => r.Id));
        Assert.Equal(2, page.StageCounts[MedicalRequestStage.Draft]);
        Assert.Equal([other], (await ListAsync(theirs, Query())).Rows.Select(r => r.Id));
    }

    [DatabaseFact]
    public async Task AnotherCompany_SeesNoneOfTheUsersRequests()
    {
        var mine = await UserAsync(SystemRoles.CrewingOfficer);
        await DraftAsync(mine, crewIds[0], 30);

        var page = await ListAsync(mine, Query(), database.NewClientId);

        Assert.Empty(page.Rows);
        Assert.Empty(page.StageCounts);
    }

    [DatabaseFact]
    public async Task ANewUser_HasAnEmptyList()
    {
        var page = await ListAsync(await UserAsync(SystemRoles.CrewingOfficer), Query());

        Assert.Empty(page.Rows);
        Assert.False(page.HasMore);
        Assert.Empty(page.StageCounts);
    }

    // ---- Search, tabs, paging and order (L5, L6) ----

    [DatabaseFact]
    public async Task TheSearch_MatchesTheCrewCodeOrTheRequestNumber_AndNarrowsTheCounts()
    {
        var mine = await UserAsync(SystemRoles.CrewingOfficer);
        var first = await DraftAsync(mine, crewIds[0], 30);
        await DraftAsync(mine, crewIds[1], 31);
        var code = await database.ScalarAsync<string>($"""SELECT "EmployeeNumber" FROM "CrewMembers" WHERE "Id" = {crewIds[0]}""");
        var number = await database.ScalarAsync<string>($"""SELECT "RequestNumber" FROM "MedicalRequests" WHERE "Id" = {first}""");

        var byCode = await ListAsync(mine, Query(search: code.ToLowerInvariant()));
        var byNumber = await ListAsync(mine, Query(search: number[^6..]));

        Assert.Equal([first], byCode.Rows.Select(r => r.Id));
        Assert.Equal(1, byCode.StageCounts[MedicalRequestStage.Draft]);
        Assert.Equal([first], byNumber.Rows.Select(r => r.Id));
    }

    [DatabaseFact]
    public async Task TheSearch_TreatsWildcardsAsText()
    {
        var mine = await UserAsync(SystemRoles.CrewingOfficer);
        await DraftAsync(mine, crewIds[0], 30);

        Assert.Empty((await ListAsync(mine, Query(search: "%%"))).Rows);
        Assert.Empty((await ListAsync(mine, Query(search: "__"))).Rows);
    }

    [DatabaseFact]
    public async Task Pages_TellWhetherMoreFollow()
    {
        var mine = await UserAsync(SystemRoles.CrewingOfficer);
        var ids = new[] { await DraftAsync(mine, crewIds[0], 30), await DraftAsync(mine, crewIds[0], 31), await DraftAsync(mine, crewIds[1], 32) };

        var first = await ListAsync(mine, Query(pageSize: 2));
        var second = await ListAsync(mine, Query(page: 2, pageSize: 2));

        Assert.Equal(2, first.Rows.Count);
        Assert.True(first.HasMore);
        Assert.Single(second.Rows);
        Assert.False(second.HasMore);
        Assert.Equal(ids.Order(), first.Rows.Concat(second.Rows).Select(r => r.Id).Order());
        Assert.Equal(3, second.StageCounts[MedicalRequestStage.Draft]);
    }

    [DatabaseFact]
    public async Task TheOrder_IsLastChangedFirst_OrSoonestTargetFirst()
    {
        var mine = await UserAsync(SystemRoles.CrewingOfficer);
        var later = await DraftAsync(mine, crewIds[0], 60);
        var sooner = await DraftAsync(mine, crewIds[1], 30);

        // Created last, so changed last.
        Assert.Equal([sooner, later], (await ListAsync(mine, Query())).Rows.Select(r => r.Id));
        Assert.Equal([sooner, later], (await ListAsync(mine, Query(sort: RequestListSort.Target))).Rows.Select(r => r.Id));

        // Saving the earlier draft again moves it to the top.
        await using (var scope = Demo(mine))
        {
            var drafts = scope.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>();
            var draft = await drafts.GetAsync(later, CancellationToken.None);
            var saved = await drafts.UpdateAsync(
                later,
                new MedicalRequestDraftInput("MedicalService", null, crewIds[0], pemePurposeId, null, "Standard", unitId, ManilaToday().AddDays(60), null, draft!.Version),
                CancellationToken.None);
            Assert.Equal(DraftSaveOutcome.Saved, saved.Outcome);
        }

        Assert.Equal([later, sooner], (await ListAsync(mine, Query())).Rows.Select(r => r.Id));
    }

    // ---- A submitted request's row ----

    [DatabaseFact]
    public async Task AnApprovedRequest_CarriesItsNumbers_ClinicAndApprovalTime_AndSitsInTheActiveTab()
    {
        var mine = await UserAsync(SystemRoles.CrewingOfficer);
        var draft = await DraftAsync(mine, crewIds[1], 30);
        var day = Thursday(1);
        var approved = await ApprovedRequestAsync(mine, day);

        var all = await ListAsync(mine, Query());
        var active = await ListAsync(mine, Query(status: RequestListStatus.Active));
        var drafts = await ListAsync(mine, Query(status: RequestListStatus.Drafts));
        var requested = await ListAsync(mine, Query(sort: RequestListSort.Requested));

        var row = Assert.Single(active.Rows);
        Assert.Equal(approved, row.Id);
        Assert.Equal(MedicalRequestStage.Approved, row.Stage);
        Assert.NotNull(row.SubmissionNumber);
        Assert.StartsWith("MR-", row.DraftNumber);
        Assert.Equal("HealthFirst Medical Center", row.ClinicName);
        Assert.Equal((day, new TimeOnly(9, 0)), (row.AppointmentDate, row.AppointmentStartTime));
        Assert.NotNull(row.RequestedAt);
        Assert.NotNull(row.ApprovedAt);
        Assert.True(row.ApprovedAt >= row.RequestedAt);
        Assert.Null(row.ResultsRecordedAt);
        Assert.False(string.IsNullOrWhiteSpace(row.PurposeName));
        Assert.Equal([draft], drafts.Rows.Select(r => r.Id));
        Assert.Equal(2, all.Rows.Count);
        Assert.Equal((1, 1), (all.StageCounts[MedicalRequestStage.Draft], all.StageCounts[MedicalRequestStage.Approved]));
        // Most recently submitted first; the draft, never submitted, last.
        Assert.Equal([approved, draft], requested.Rows.Select(r => r.Id));
    }

    private sealed class Granted(params string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }
}
