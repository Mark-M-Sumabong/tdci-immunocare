using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Crew Medical Records, Module A2 (crew-medical-records.md), on a real PostgreSQL as the API's runtime account: the list,
/// tiles and preview against a hand-counted company with a fixed clock, Request Record Update with its notice, the
/// database's own checks, and the migration run twice and taken back. Finalizing is in <see cref="FitToWorkFinalTests"/>.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class CrewRecordTests(TestDatabase database) : IAsyncLifetime
{
    private static readonly DateOnly Today = new(2031, 6, 16);
    private static readonly DateTimeOffset Now = new DateTimeOffset(2031, 6, 16, 9, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime();

    private const string Issuer = "Harbor Test Clinic";
    private const string Physician = "Dr. Test Physician";
    private const string Restriction = "No work at heights, for the test.";

    private static readonly string[] Clinical =
        [Permissions.CrewRecordsView, Permissions.CrewRecordsEdit, Permissions.CrewRecordsViewClinical, Permissions.CrewRecordsRequestUpdate];

    private readonly string code = $"CR{RandomNumberGenerator.GetHexString(8)}";
    private ServiceProvider services = null!;
    private int clientId;
    private int officerId;
    private int coordinatorId;
    private int documentTypeId;
    private int vesselId;
    private readonly Dictionary<string, int> crew = [];

    /// <summary>
    /// The company: nine active crew and one who left. Dates are days from today; A and F are compliant, J is although one
    /// optional test went badly.
    /// </summary>
    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES ('{code}', 'Crew Records Test', 'Asia/Manila', TRUE, now())"""));
        clientId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "Clients" WHERE "Code" = '{code}'""");
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISystemRoleSync>().SyncAllClientsAsync(CancellationToken.None);
        }

        await MaintainAsync();
        officerId = await UserAsync(SystemRoles.Administrator);
        coordinatorId = await UserAsync(SystemRoles.ClinicCoordinator);
        await using (var scope = Request())
        {
            var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            var vessel = new Vessel { ClientId = clientId, Name = "MV Panama Test", FlagState = "PA" };
            db.Vessels.Add(vessel);
            foreach (var name in new[] { "Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf", "Hotel", "India", "Juliet" })
            {
                var member = ClientSeparationTests.NewCrewMember($"{code}-{name[0]}", clientId);
                (member.FamilyName, member.GivenName, member.IsActive) = (name, "Test", name != "Hotel");
                db.CrewMembers.Add(member);
                await db.SaveChangesAsync();
                crew[name] = member.Id;
            }

            vesselId = vessel.Id;
            var documentType = new DocumentType { ClientId = clientId, Code = "TEST_REPORT", Name = "Test Report" };
            db.DocumentTypes.Add(documentType);
            await db.SaveChangesAsync();
            documentTypeId = documentType.Id;
            db.CrewDeployments.Add(Deployment("India", DeploymentStatus.Onboard));
            db.CrewDeployments.Add(Deployment("Alpha", DeploymentStatus.Completed));
            await db.SaveChangesAsync();
        }

        await RecordAsync("Alpha", FitnessOutcome.FitToWork, 200);
        await RecordAsync("Bravo", FitnessOutcome.FitToWork, 0);
        await RecordAsync("Charlie", FitnessOutcome.FitToWork, -1);
        await RecordAsync("Delta", FitnessOutcome.FitWithRestrictions, 30);
        await RecordAsync("Echo", FitnessOutcome.Unfit, 200, withClearance: false);
        await RecordAsync("Foxtrot", FitnessOutcome.Pending, 31);
        await RecordAsync("Hotel", FitnessOutcome.FitToWork, 200);
        await RecordAsync("India", FitnessOutcome.FitToWork, 200);
        await RecordAsync("Juliet", FitnessOutcome.FitToWork, 200, failedTestIn: 10);
        await MaintainAsync();
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    // ---- The list and the tiles ----

    [DatabaseFact]
    public async Task TheList_ShowsEachCrewMembersStatus_ByTheClientsDate()
    {
        var rows = (await ListAsync(new CrewRecordListInput())).Items;

        Assert.Equal(
            [
                ("Alpha, Test", "fit-to-work", Today.AddDays(200), "compliant", "ready-for-onboarding"),
                ("Bravo, Test", "fit-to-work", Today, "action-required", "ready-for-onboarding"),
                ("Charlie, Test", "fit-to-work", Today.AddDays(-1), "non-compliant", "expired"),
                ("Delta, Test", "fit-with-restrictions", Today.AddDays(30), "action-required", "ready-with-restrictions"),
                ("Echo, Test", "unfit", Today.AddDays(200), "non-compliant", "not-ready"),
                ("Foxtrot, Test", "pending-update", Today.AddDays(31), "compliant", "not-ready"),
                ("Golf, Test", "no-record", null, "non-compliant", "not-ready"),
                ("India, Test", "fit-to-work", Today.AddDays(200), "action-required", "ready-for-onboarding"),
                ("Juliet, Test", "fit-to-work", Today.AddDays(200), "compliant", "ready-for-onboarding"),
            ],
            rows.Select(r => (r.Name, r.MedicalStatus, r.NextExpiry, r.Compliance, r.Readiness)));
        Assert.Equal(new CrewVesselView(vesselId, "MV Panama Test", "onboard"), rows.Single(r => r.Name.StartsWith("India", StringComparison.Ordinal)).Vessel);
        Assert.Null(rows[0].Vessel);
    }

    public static TheoryData<string, string> Filters => new()
    {
        { "status=unfit", "E" },
        { "status=no-record", "G" },
        { "status=fit-to-work", "ABCIJ" },
        { "compliance=compliant", "AFJ" },
        { "compliance=action-required", "BDI" },
        { "compliance=non-compliant", "CEG" },
        { "expiryWithin=expired", "C" },
        { "expiryWithin=30", "BD" },
        { "expiryWithin=60", "BDF" },
        // Juliet's failed test expires in ten days: asking for it finds nobody.
        { "certificateType=drug_alcohol_test", "" },
        { "certificateType=FIT_TO_WORK_CLEARANCE", "ABCDFIJ" },
        { "certificateType=MEDICAL_CERTIFICATE;expiryWithin=30", "BD" },
        { "preset=valid-clearances", "ABDFIJ" },
        { "preset=expiring-soon", "BD" },
        { "preset=fit-to-work", "ABDIJ" },
        { "preset=pending-updates", "" },
        { "vessel=", "I" },
        { "q=panama", "I" },
        { "q=test bravo", "B" },
        { "q=delta, te", "D" },
        { "q=100%", "" },
        { "sort=-crewId", "JIGFEDCBA" },
        { "sort=status", "EFGDABCIJ" },
        { "sort=compliance", "CEGBDIAFJ" },
        // Without an expiry last, whichever way.
        { "sort=nextExpiry", "CBDFAEIJG" },
        { "sort=-nextExpiry", "AEIJFDBCG" },
        { "sort=vessel", "IABCDEFGJ" },
    };

    [DatabaseTheory]
    [MemberData(nameof(Filters))]
    public async Task AFilter_FindsTheCrewItNames(string query, string expected)
    {
        var values = query.Split(';').Select(p => p.Split('=', 2)).ToDictionary(p => p[0], p => p[1]);
        string? Value(string key) => values.GetValueOrDefault(key);
        var view = await ListAsync(new CrewRecordListInput
        {
            Q = Value("q"),
            Status = Value("status"),
            Compliance = Value("compliance"),
            ExpiryWithin = Value("expiryWithin"),
            CertificateType = Value("certificateType"),
            Preset = Value("preset"),
            Sort = Value("sort"),
            Vessel = values.ContainsKey("vessel") ? vesselId : null,
        });

        Assert.Equal(expected, string.Concat(view.Items.Select(i => i.Name[0])));
        Assert.Equal(expected.Length, view.Total);
    }

    [DatabaseFact]
    public async Task Pages_CoverEveryone_Once()
    {
        var pages = new List<CrewRecordListView>();
        for (var page = 1; page <= 3; page++)
        {
            pages.Add(await ListAsync(new CrewRecordListInput { Sort = "compliance", Page = page, PageSize = 4 }));
        }

        Assert.Equal([4, 4, 1], pages.Select(p => p.Items.Count));
        Assert.All(pages, p => Assert.Equal(9, p.Total));
        Assert.Equal(9, pages.SelectMany(p => p.Items).DistinctBy(i => i.CrewId).Count());
    }

    [DatabaseFact]
    public async Task TheTiles_MatchTheHandCount()
    {
        await using var scope = Request(officerId);
        var view = (await Queries(scope, Permissions.CrewRecordsView).DashboardAsync(null, null, CancellationToken.None)).View!;

        // Today against thirty days ago, when Charlie's clearance was still valid and Bravo's was just expiring.
        Assert.Equal((9, 95, Today.AddDays(-30)), (view.TotalCrew, view.TargetPercent, view.PreviousTo));
        Assert.Equal(new CrewTileView(8, 88.9m, new CrewTrendView(8, 8, 0, 0m)), view.WithRecord);
        Assert.Equal(new CrewTileView(6, 66.7m, new CrewTrendView(6, 7, -1, -11.1m)), view.ValidClearances);
        Assert.Equal(new CrewTileView(2, 22.2m, new CrewTrendView(2, 2, 0, 0m)), view.ExpiringSoon);
        Assert.Equal(new CrewTileView(0, 0m, new CrewTrendView(0, 0, 0, 0m)), view.PendingUpdates);
        Assert.Equal(new CrewTileView(5, 55.6m, new CrewTrendView(5, 6, -1, -11.1m)), view.FitToWork);
        Assert.Equal(new CrewTileView(3, 33.3m, new CrewTrendView(3, 4, -1, -11.1m)), view.Compliant);
        Assert.Equal(new CrewTileView(3, 33.3m, new CrewTrendView(3, 3, 0, 0m)), view.ActionRequired);
        Assert.Equal(new CrewTileView(3, 33.3m, new CrewTrendView(3, 2, 1, 11.1m)), view.NonCompliant);
        Assert.Equal(new RenewalGapView(null, 0, null, 0, null), view.RenewalGap);
        Assert.Equal(
            [("MEDICAL_CERTIFICATE", 9, 7, 77.8m), ("FIT_TO_WORK_CLEARANCE", 9, 6, 66.7m), ("VACCINATION", 1, 0, 0m)],
            view.Certificates.Where(c => c.Needed > 0).Select(c => (c.TypeCode, c.Needed, c.Valid, c.Percent!.Value)));
        Assert.Equal(3, view.Certificates.Count(c => c is { Needed: 0, Percent: null }));
        Assert.Equal(["overall-compliance", "non-compliant", "expiring-soon"], view.Insights.Select(i => i.Code));
    }

    [DatabaseFact]
    public async Task ARenewal_ClosesTheGap_AndMovesTheTrend()
    {
        await AskAsync("Alpha");
        await using (var scope = Request(officerId))
        {
            var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            var charlie = crew["Charlie"];
            var types = await db.CrewCertificateTypes.ToListAsync();
            var existing = await db.CrewCertificates.Include(c => c.Entry).Where(c => c.CrewMemberId == charlie).ToListAsync();
            var entry = new MedicalRecordEntry
            {
                ClientId = clientId, CrewMemberId = charlie, Purpose = RecordPurpose.Renewal, ExamDate = Today, ExternalProvider = Issuer, Outcome = FitnessOutcome.FitToWork,
            };
            var renewed = existing.Select(c => new CrewCertificate
            {
                ClientId = clientId, CrewMemberId = charlie, Entry = entry, CertificateTypeId = c.CertificateTypeId, IssuedOn = Today, ExpiresOn = Today.AddYears(1),
            }).ToList();
            entry.Activate(RecordNumber.Format(Today.Year + 1, charlie), officerId, Now, Guid.NewGuid());
            RecordFiling.File(entry, renewed, existing, [], types);
            db.CrewCertificates.AddRange(renewed);
            await db.SaveChangesAsync();
        }

        await MaintainAsync();
        await using var read = Request(officerId);
        var view = (await Queries(read, Permissions.CrewRecordsView).DashboardAsync(Today, Today, CancellationToken.None)).View!;

        // Both certificates expired yesterday, their last valid day, and were renewed today: valid on both days.
        Assert.Equal(new RenewalGapView(1m, 2, null, 0, null), view.RenewalGap);
        Assert.Equal(new CrewTileView(7, 77.8m, new CrewTrendView(7, 7, 0, 0m)), view.ValidClearances);
        Assert.Equal(new CrewTileView(1, 11.1m, new CrewTrendView(1, 0, 1, 11.1m)), view.PendingUpdates);
        Assert.Equal((4, 3, 2), (view.Compliant.Count, view.ActionRequired.Count, view.NonCompliant.Count));
        Assert.Equal((4, 3, 2), (view.Compliant.Trend.Current, view.ActionRequired.Trend.Current, view.NonCompliant.Trend.Current));
    }

    [DatabaseFact]
    public async Task TheExport_HasTheFilteredRows_AtStatusLevel()
    {
        await using var scope = Request(officerId);
        var queries = Queries(scope, [.. Clinical, Permissions.CrewRecordsExport]);
        async Task<string[]> Rows(CrewRecordListInput input, string? ids = null)
        {
            var file = (await queries.ExportAsync(input, ids, CancellationToken.None)).File!;
            var text = Encoding.UTF8.GetString(file.Content);
            foreach (var secret in new[] { Issuer, Physician, Restriction, "TEST-1" })
            {
                Assert.DoesNotContain(secret, text, StringComparison.Ordinal);
            }

            return text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries)[1..];
        }

        var all = await Rows(new CrewRecordListInput());
        Assert.Equal(9, all.Length);
        Assert.Equal(
            $"\"{code}-I\",\"India, Test\",\"{(await ListAsync(new CrewRecordListInput { Q = "india" })).Items[0].Rank}\",\"MV Panama Test\",\"Fit to Work\",\"Action Required\",\"{Today.AddDays(200):yyyy-MM-dd}\"," +
            $"\"Valid\",\"{Today.AddDays(200):yyyy-MM-dd}\",\"Valid\",\"{Today.AddDays(200):yyyy-MM-dd}\",\"Missing\",\"\",\"\",\"\",\"\",\"\",\"\",\"\"",
            Assert.Single(all, r => r.Contains("India", StringComparison.Ordinal)));
        // Juliet's failed test isn't required, so nothing says that there is one.
        Assert.EndsWith("\"To be confirmed\",\"\",\"\",\"\",\"\",\"\",\"\",\"\"", Assert.Single(all, r => r.Contains("Juliet", StringComparison.Ordinal)), StringComparison.Ordinal);
        Assert.Single(await Rows(new CrewRecordListInput { Status = "unfit" }));
        Assert.Equal(2, (await Rows(new CrewRecordListInput(), $"{crew["Alpha"]},{crew["Golf"]},{crew["Hotel"]}")).Length);
        Assert.Empty(await Rows(new CrewRecordListInput(), "999999999"));
    }

    [DatabaseFact]
    public async Task UploadedFiles_AreListedAndOpened_OnlyForClinicalViewers_OfThisCompany()
    {
        int fileId;
        await using (var scope = Request(officerId))
        {
            var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            var entry = await db.MedicalRecordEntries.SingleAsync(e => e.CrewMemberId == crew["Delta"]);
            CrewRecordAttachment File(string name) => new()
            {
                ClientId = clientId, CrewMemberId = crew["Delta"], EntryId = entry.Id, DocumentTypeId = documentTypeId, Coverage = RecordCoverage.HospitalizationIncident,
                OriginalFileName = name, ContentType = "application/pdf", SizeBytes = 12, Sha256 = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32)), StorageKey = $"{clientId}/2031/06/{Guid.NewGuid():N}",
            };
            var (kept, removed) = (File("incident.pdf"), File("removed.pdf"));
            (removed.DeletedAt, removed.DeletedBy) = (Now, officerId);
            db.CrewRecordAttachments.AddRange(kept, removed);
            await db.SaveChangesAsync();
            fileId = kept.Id;
        }

        await using var read = Request(officerId);
        var clinical = Queries(read, Clinical);
        var tab = (await clinical.PreviewAsync(crew["Delta"], CrewRecordTab.Attachments, CancellationToken.None))!.Attachments!;
        var file = Assert.Single(tab.Items!);
        Assert.Equal((RecordFileSource.Record, fileId, "incident.pdf", RecordCoverage.HospitalizationIncident), (file.Source, file.Id, file.FileName, file.Coverage!.Value));
        Assert.Equal("incident.pdf", (await clinical.FileAsync(crew["Delta"], RecordFileSource.Record, fileId, CancellationToken.None))!.FileName);

        Assert.Null(await clinical.FileAsync(crew["Alpha"], RecordFileSource.Record, fileId, CancellationToken.None));
        Assert.Null(await Queries(read, Permissions.CrewRecordsView).FileAsync(crew["Delta"], RecordFileSource.Record, fileId, CancellationToken.None));
        Assert.True((await Queries(read, Permissions.CrewRecordsView).PreviewAsync(crew["Delta"], CrewRecordTab.Attachments, CancellationToken.None))!.Attachments!.Restricted);
        await using var other = TestDatabase.Request(services, database.DemoClientId, database.DemoUserId);
        Assert.Null(await Queries(other, Clinical).FileAsync(crew["Delta"], RecordFileSource.Record, fileId, CancellationToken.None));
    }

    // ---- The preview ----

    [DatabaseFact]
    public async Task AStatusOnlyViewer_GetsNoClinicalFieldInAnyAnswer()
    {
        // The dashboard names every type of the company, with counts only.
        string dashboard;
        var answers = new List<object>();
        await using (var scope = Request(coordinatorId))
        {
            var queries = Queries(scope, Permissions.CrewRecordsView);
            answers.Add((await queries.ListAsync(new CrewRecordListInput(), CancellationToken.None)).View!);
            dashboard = JsonSerializer.Serialize((await queries.DashboardAsync(null, null, CancellationToken.None)).View!, JsonSerializerOptions.Web);
            foreach (var name in new[] { "Delta", "Echo", "Juliet" })
            {
                answers.Add((await queries.PreviewAsync(crew[name], CrewRecordTab.Certificates, CancellationToken.None))!);
                var history = (await queries.PreviewAsync(crew[name], CrewRecordTab.History, CancellationToken.None))!;
                Assert.Equal("""{"restricted":true}""", JsonSerializer.Serialize(history.History, JsonSerializerOptions.Web));
                answers.Add(history);
                answers.Add((await queries.PreviewAsync(crew[name], CrewRecordTab.Examinations, CancellationToken.None))!);
                answers.Add((await queries.PreviewAsync(crew[name], CrewRecordTab.Attachments, CancellationToken.None))!);
            }
        }

        var json = JsonSerializer.Serialize(answers, JsonSerializerOptions.Web);
        foreach (var secret in new[] { Issuer, Physician, Restriction, "NotAcceptable", "DRUG_ALCOHOL_TEST", "hasProblem", "issuer", "restrictionSummary" })
        {
            Assert.DoesNotContain(secret, json, StringComparison.Ordinal);
            Assert.DoesNotContain(secret, dashboard.Replace("DRUG_ALCOHOL_TEST", "", StringComparison.Ordinal), StringComparison.Ordinal);
        }

        Assert.All(crew.Keys, name => Assert.DoesNotContain($"{name}, Test", dashboard, StringComparison.Ordinal));
    }

    [DatabaseFact]
    public async Task AClinicalViewer_GetsTheCertificatesInFull_AndTheHistory()
    {
        await using var scope = Request(officerId);
        var queries = Queries(scope, Clinical);
        var certificates = (await queries.PreviewAsync(crew["Juliet"], CrewRecordTab.Certificates, CancellationToken.None))!.Certificates!;
        var history = (await queries.PreviewAsync(crew["Delta"], CrewRecordTab.History, CancellationToken.None))!.History!;
        var india = (await queries.PreviewAsync(crew["India"], CrewRecordTab.Certificates, CancellationToken.None))!;

        Assert.Equal(["MEDICAL_CERTIFICATE", "FIT_TO_WORK_CLEARANCE", "VACCINATION", "DRUG_ALCOHOL_TEST"], certificates.Select(c => c.TypeCode));
        // Juliet has no assignment, so the flag rule can't be decided.
        Assert.Equal(("missing", false, true), (certificates[2].Status, certificates[2].Required, certificates[2].ToBeConfirmed));
        Assert.Equal((Issuer, true), (certificates[3].Clinical!.Issuer, certificates[3].Clinical!.HasProblem));
        Assert.Equal(("missing", true, false), (india.Certificates!.Single(c => c.TypeCode == "VACCINATION").Status, india.Certificates!.Single(c => c.TypeCode == "VACCINATION").Required, india.Certificates!.Single(c => c.TypeCode == "VACCINATION").Critical));
        var entry = Assert.Single(history.Items!);
        Assert.Equal((FitnessOutcome.FitWithRestrictions, Restriction, Physician, Issuer), (entry.Outcome, entry.RestrictionSummary, entry.PhysicianName, entry.Provider));
        Assert.StartsWith("CMR-", entry.RecordNumber, StringComparison.Ordinal);
    }

    [DatabaseFact]
    public async Task AnotherCompany_AndSomeoneWhoLeft_AreNotFound()
    {
        await using (var scope = Request(officerId))
        {
            Assert.Null(await Queries(scope, Clinical).PreviewAsync(crew["Hotel"], CrewRecordTab.Certificates, CancellationToken.None));
        }

        var request = await AskAsync("Golf");
        await using var other = TestDatabase.Request(services, database.DemoClientId, database.DemoUserId);
        Assert.Null(await Queries(other, Clinical).PreviewAsync(crew["Alpha"], CrewRecordTab.History, CancellationToken.None));
        Assert.DoesNotContain((await Queries(other, Clinical).ListAsync(new CrewRecordListInput { Q = code }, CancellationToken.None)).View!.Items, _ => true);
        Assert.Equal(RecordUpdateOutcome.NotFound, (await Updates(other, Clinical)
            .CreateAsync(crew["Alpha"], new RecordUpdateInput("other", null, database.DemoUserId), Guid.NewGuid().ToString(), CancellationToken.None)).Outcome);
        Assert.Equal(RecordUpdateOutcome.NotFound, (await Updates(other, Clinical).CancelAsync(request.Id!.Value, 1, CancellationToken.None)).Outcome);
    }

    // ---- Request Record Update ----

    [DatabaseFact]
    public async Task AnUpdateRequest_NotifiesItsAssignee_Once_AndIsCancelledOrFulfilled()
    {
        var key = Guid.NewGuid();
        var asked = await AskAsync("Alpha", key: key);
        var replayed = await AskAsync("Alpha", key: key);
        var second = await AskAsync("Alpha");
        Assert.Equal((RecordUpdateOutcome.Done, RecordUpdateOutcome.Replayed, asked.Id), (asked.Outcome, replayed.Outcome, replayed.Id));
        Assert.Equal((RecordUpdateOutcome.Conflict, RecordUpdateCodes.AlreadyOpen), (second.Outcome, second.Code));

        // The outbox: ids only. The bell: the crew ID, no name.
        var payload = await database.ScalarAsync<string>(
            $"""SELECT "Payload"::text FROM "OutboxMessages" WHERE "ClientId" = {clientId} AND "Type" = 'CrewRecordUpdateRequested'""");
        Assert.DoesNotContain("certificate", payload, StringComparison.Ordinal);
        var notice = Assert.Single((await InboxAsync(Permissions.CrewRecordsView)).Items);
        Assert.Equal((NotificationKindName, (int?)null, new InboxCrewRecord(crew["Alpha"], $"{code}-A", RecordUpdateStatus.Open, asked.Id!.Value, true)),
            (notice.Kind.ToString(), notice.RequestId, notice.CrewRecord));
        Assert.Equal(1, (await InboxAsync(Permissions.CrewRecordsView)).Unread);
        var hidden = await InboxAsync();
        Assert.Equal((0, 0), (hidden.Items.Count, hidden.Unread));

        // The requester sees it on the preview and may cancel; someone else without edit may not.
        var open = await OpenUpdateAsync("Alpha", coordinatorId);
        Assert.Equal((asked.Id, "Certificate is expiring", true), (open!.Id, open.ReasonName, open.CanCancel));
        Assert.False((await OpenUpdateAsync("Alpha", officerId))!.CanCancel);
        Assert.Equal(["Alpha, Test"], (await ListAsync(new CrewRecordListInput { Preset = "pending-updates" })).Items.Select(i => i.Name));
        await using (var scope = Request(officerId))
        {
            Assert.Equal(RecordUpdateOutcome.Refused, (await Updates(scope, Permissions.CrewRecordsView).CancelAsync(open.Id, open.Version, CancellationToken.None)).Outcome);
        }

        await using (var scope = Request(coordinatorId))
        {
            var updates = Updates(scope, Permissions.CrewRecordsView, Permissions.CrewRecordsRequestUpdate);
            Assert.Equal(RecordUpdateCodes.StaleVersion, (await updates.CancelAsync(open.Id, open.Version + 1, CancellationToken.None)).Code);
            Assert.Equal(RecordUpdateOutcome.Done, (await updates.CancelAsync(open.Id, open.Version, CancellationToken.None)).Outcome);
        }

        // Closed: a new one can be opened, and the officer marks it done.
        Assert.Equal(RecordUpdateOutcome.Done, (await AskAsync("Alpha")).Outcome);
        var next = (await OpenUpdateAsync("Alpha", officerId))!;
        await using (var scope = Request(officerId))
        {
            var updates = Updates(scope, Clinical);
            Assert.Equal(RecordUpdateOutcome.Done, (await updates.FulfilAsync(next.Id, next.Version, CancellationToken.None)).Outcome);
        }

        await using (var scope = Request(officerId))
        {
            Assert.Equal(RecordUpdateCodes.Closed, (await Updates(scope, Clinical).CancelAsync(next.Id, next.Version, CancellationToken.None)).Code);
        }

        Assert.Equal("Cancelled,Fulfilled", await database.ScalarAsync<string>(
            $"""SELECT string_agg("Status", ',' ORDER BY "Id") FROM "RecordUpdateRequests" WHERE "CrewMemberId" = {crew["Alpha"]}"""));
        Assert.True(await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "AuditLogs" WHERE "ClientId" = {clientId} AND "EntityType" = 'RecordUpdateRequests'""") >= 4);
    }

    private const string NotificationKindName = "RecordUpdateRequested";

    [DatabaseFact]
    public async Task OnlySomeoneWhoCanUseTheWizard_CanBeAsked()
    {
        await using (var scope = Request(coordinatorId))
        {
            var options = await Queries(scope, Clinical).UpdateOptionsAsync(CancellationToken.None);
            Assert.Equal([officerId], options.Assignees.Select(a => a.Id));
            Assert.Equal(5, options.Reasons.Count);
        }

        var refused = await AskAsync("Bravo", assignee: coordinatorId);
        Assert.Equal((RecordUpdateOutcome.Invalid, RecordUpdateFields.Assignee), (refused.Outcome, Assert.Single(refused.Errors!).Key));
    }

    [DatabaseFact]
    public async Task TwoPeopleAskingAtOnce_OpenOneRequest()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => AskAsync("Charlie"))));

        Assert.Equal(1, results.Count(r => r.Outcome == RecordUpdateOutcome.Done));
        Assert.All(results.Where(r => r.Outcome != RecordUpdateOutcome.Done), r => Assert.Equal(RecordUpdateCodes.AlreadyOpen, r.Code));
        Assert.Equal(1L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "RecordUpdateRequests" WHERE "CrewMemberId" = {crew["Charlie"]}"""));
    }

    // ---- The database's own rules ----

    [DatabaseFact]
    public async Task TheDatabase_RefusesLinksAcrossCrew_ASecondOpenRequest_AndANoticeWithoutASubject()
    {
        var owner = database.OwnerConnectionString;
        Assert.Equal("23503", await TestDatabase.TryExecuteAsync(owner,
            $"""UPDATE "CrewCertificates" SET "CrewMemberId" = {crew["Bravo"]} WHERE "CrewMemberId" = {crew["Alpha"]}"""));
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(owner,
            $"""UPDATE "MedicalRecordEntries" SET "RestrictionSummary" = NULL WHERE "CrewMemberId" = {crew["Delta"]}"""));
        await AskAsync("Delta");
        Assert.Equal("23505", await TestDatabase.TryExecuteAsync(owner, $"""
            INSERT INTO "RecordUpdateRequests" ("ClientId", "CrewMemberId", "ReasonCode", "RequestedBy", "RequestedAt", "AssigneeUserId", "Status", "IdempotencyKey", "CreatedAt")
            SELECT "ClientId", "CrewMemberId", "ReasonCode", "RequestedBy", "RequestedAt", "AssigneeUserId", "Status", gen_random_uuid(), now()
            FROM "RecordUpdateRequests" WHERE "CrewMemberId" = {crew["Delta"]}
            """));
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(owner,
            $"""INSERT INTO "InAppNotifications" ("ClientId", "UserId", "Kind", "CreatedAt") VALUES ({clientId}, {officerId}, 'RecordUpdateRequested', now())"""));
    }

    [DatabaseFact]
    public async Task ClinicalFields_AreMaskedInTheChangeHistory()
    {
        var history = await database.ScalarAsync<string>(
            $"""SELECT string_agg(to_jsonb(h)::text, ' ') FROM "AuditLogs" h WHERE h."ClientId" = {clientId}""");

        Assert.Contains("MedicalRecordEntries", history, StringComparison.Ordinal);
        foreach (var secret in new[] { Restriction, Physician, Issuer, "NotAcceptable" })
        {
            Assert.DoesNotContain(secret, history, StringComparison.Ordinal);
        }
    }

    [DatabaseFact]
    public async Task RebuildingAgain_ChangesNothing()
    {
        Assert.Equal(0, (await MaintainAsync()).ProfilesChanged);
    }

    [DatabaseFact]
    public async Task TheMigration_SeedsEveryClientOnce_RunsTwice_AndCanBeTakenBack()
    {
        var name = $"{database.DatabaseName}_crew";
        var server = TestDatabase.ServerConnectionString!;
        await TestDatabase.TryExecuteAsync(server, $"""CREATE DATABASE "{name}";""");
        var fresh = new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString;
        try
        {
            await using var owner = TestDatabase.Services(fresh);
            await using var scope = owner.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            var migrator = db.GetService<IMigrator>();
            var migrations = db.Database.GetMigrations().ToList();
            var before = migrations[migrations.FindIndex(m => m.EndsWith("_CrewMedicalRecords", StringComparison.Ordinal)) - 1];
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, migrator.GenerateScript(toMigration: before, options: MigrationsSqlGenerationOptions.Idempotent)));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, """
                INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES
                    ('OLDCO', 'Old Co', 'Asia/Manila', TRUE, now()), ('OWNCO', 'Own Co', 'Asia/Manila', TRUE, now());
                """));

            // The reviewed scripts, as an operator would run them, each twice.
            var script = await File.ReadAllTextAsync(ReviewedScript("crew-medical-records.sql"));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, script));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, script));
            var drafts = await File.ReadAllTextAsync(ReviewedScript("crew-record-drafts.sql"));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, drafts));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, drafts));
            var renewals = await File.ReadAllTextAsync(ReviewedScript("medical-request-renewals.sql"));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, renewals));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, renewals));
            var workforce = await File.ReadAllTextAsync(ReviewedScript("workforce-readiness.sql"));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, workforce));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, workforce));
            var updates = await File.ReadAllTextAsync(ReviewedScript("record-updates.sql"));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, updates));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, updates));
            var summaries = await File.ReadAllTextAsync(ReviewedScript("medical-summaries.sql"));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, summaries));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, summaries));
            var clearances = await File.ReadAllTextAsync(ReviewedScript("deployment-clearances.sql"));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, clearances));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, clearances));
            var clinics = await File.ReadAllTextAsync(ReviewedScript("clinic-management.sql"));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, clinics));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, clinics));
            var changeKeys = await File.ReadAllTextAsync(ReviewedScript("clinic-change-keys.sql"));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, changeKeys));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, changeKeys));
            var reviews = await File.ReadAllTextAsync(ReviewedScript("compliance-reviews.sql"));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, reviews));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, reviews));
            Assert.Equal(12, await database.ScalarAsync<int>("""SELECT DISTINCT "ClearanceMaxMonths" FROM "Clients" """, fresh));
            Assert.Equal("95 0", await database.ScalarAsync<string>(
                """SELECT DISTINCT "ReadinessTargetPercent" || ' ' || "ReadinessMarginDays" FROM "Clients" """, fresh));

            Assert.Equal("12 6 10", await database.ScalarAsync<string>("""
                SELECT (SELECT count(*) FROM "CrewCertificateTypes") || ' ' || (SELECT count(*) FROM "CertificateRequirements")
                    || ' ' || (SELECT count(*) FROM "RecordUpdateReasons")
                """, fresh));
            Assert.Empty(await db.Database.GetPendingMigrationsAsync());

            // The seeds in the migration are the code's: the start-up sync finds nothing to add.
            await scope.ServiceProvider.GetRequiredService<ICrewRecordMaintenance>().RunAsync(CancellationToken.None);
            Assert.Equal(
                string.Join(',', StandardCrewRecords.CertificateTypes.Select(t => $"{t.Code}:{t.Name}:{t.SortOrder}:{t.NeedsExpiry}:{t.NeedsOutcome}:{t.UsesClearanceValidity}:{t.AllowsSeveral}")),
                string.Join(',', (await db.CrewCertificateTypes.IgnoreQueryFilters().OrderBy(t => t.ClientId).ThenBy(t => t.SortOrder).Take(6).ToListAsync())
                    .Select(t => $"{t.Code}:{t.Name}:{t.SortOrder}:{t.NeedsExpiry}:{t.NeedsOutcome}:{t.UsesClearanceValidity}:{t.AllowsSeveral}")));
            Assert.Equal(StandardCrewRecords.UpdateReasons.Select(r => (r.Code, r.Name)),
                (await db.RecordUpdateReasons.IgnoreQueryFilters().OrderBy(r => r.ClientId).ThenBy(r => r.SortOrder).Take(5).ToListAsync()).Select(r => (r.Code, r.Name)));
            Assert.Equal(StandardDocumentTypes.PanamaFlagCondition, await database.ScalarAsync<string>(
                """SELECT DISTINCT "Condition" FROM "CertificateRequirements" WHERE "Condition" IS NOT NULL""", fresh));
            Assert.Equal(12, await db.CrewCertificateTypes.IgnoreQueryFilters().CountAsync());

            await migrator.MigrateAsync(before);
            Assert.Equal(0L, await database.ScalarAsync<long>("""SELECT count(*) FROM pg_tables WHERE tablename = 'MedicalRecordEntries'""", fresh));
            await migrator.MigrateAsync();
            Assert.Equal(12, await db.CrewCertificateTypes.IgnoreQueryFilters().CountAsync());
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await TestDatabase.TryExecuteAsync(server, $"""DROP DATABASE IF EXISTS "{name}" WITH (FORCE);""");
        }
    }

    private static string ReviewedScript(string name)
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            var file = Path.Combine(folder.FullName, "docs", "operations", "sql", name);
            if (File.Exists(file))
            {
                return file;
            }
        }

        throw new FileNotFoundException("The reviewed script is missing.");
    }

    // ---- Setup ----

    private AsyncServiceScope Request(int? userId = null) => TestDatabase.Request(services, clientId, userId);

    private async Task<CrewRecordMaintenanceResult> MaintainAsync()
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ICrewRecordMaintenance>().RunAsync(CancellationToken.None);
    }

    private async Task<int> UserAsync(string role)
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser(code, $"crew.{Guid.NewGuid():N}@demo.example", $"Crew {role}", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private CrewDeployment Deployment(string name, DeploymentStatus status) => new()
    {
        ClientId = clientId, CrewMemberId = crew[name], VesselId = vesselId, Position = "Cook", JoiningDate = Today.AddDays(-20), Status = status,
    };

    /// <summary>An exam a year before the expiry, with its two certificates.</summary>
    private async Task RecordAsync(string name, FitnessOutcome outcome, int expiresIn, bool withClearance = true, int? failedTestIn = null)
    {
        await using var scope = Request(officerId);
        var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
        var types = await db.CrewCertificateTypes.ToListAsync();
        var examDate = Today.AddDays(expiresIn).AddYears(-1);
        var entry = new MedicalRecordEntry
        {
            ClientId = clientId, CrewMemberId = crew[name], Kind = RecordEntryKind.MedicalRecord, Source = RecordEntrySource.Manual, Purpose = RecordPurpose.Peme,
            ExamDate = examDate, ExternalProvider = Issuer, PhysicianName = Physician, Outcome = outcome,
            Coverage = [RecordCoverage.MedicalHistoryExam, RecordCoverage.Certificates],
            RestrictionSummary = outcome == FitnessOutcome.FitWithRestrictions ? Restriction : null,
        };
        CrewCertificate Certificate(string type, int days, CertificateOutcome? result = null) => new()
        {
            ClientId = clientId, CrewMemberId = crew[name], Entry = entry, CertificateTypeId = types.Single(t => t.Code == type).Id,
            Issuer = Issuer, Number = "TEST-1", IssuedOn = examDate, ExpiresOn = Today.AddDays(days), Outcome = result,
        };
        var certificates = new List<CrewCertificate> { Certificate(StandardCrewRecords.MedicalCertificateCode, expiresIn) };
        if (withClearance)
        {
            certificates.Add(Certificate(StandardCrewRecords.FitToWorkClearanceCode, expiresIn));
        }

        if (failedTestIn is { } days)
        {
            certificates.Add(Certificate(StandardCrewRecords.DrugAlcoholTestCode, days, CertificateOutcome.NotAcceptable));
        }

        entry.Activate(RecordNumber.Format(Today.Year, crew[name]), officerId, Now, Guid.NewGuid());
        RecordFiling.File(entry, certificates, [], [], types);
        db.MedicalRecordEntries.Add(entry);
        db.CrewCertificates.AddRange(certificates);
        await db.SaveChangesAsync();
    }

    private static CrewRecordQueryService Queries(AsyncServiceScope scope, params string[] permissions)
    {
        var provider = scope.ServiceProvider;
        return new CrewRecordQueryService(
            provider.GetRequiredService<ICrewRecordStore>(), provider.GetRequiredService<ITrackingCountCache>(), provider.GetRequiredService<IWorkingCalendars>(),
            provider.GetRequiredService<ICurrentClient>(), provider.GetRequiredService<ICurrentUser>(), new Granted(permissions), provider.GetRequiredService<IFileStorage>(), new FixedClock());
    }

    private static RecordUpdateService Updates(AsyncServiceScope scope, params string[] permissions)
    {
        var provider = scope.ServiceProvider;
        return new RecordUpdateService(
            provider.GetRequiredService<IRecordUpdateStore>(), provider.GetRequiredService<IWorkingCalendars>(),
            provider.GetRequiredService<ICurrentUser>(), new Granted(permissions), new FixedClock());
    }

    private async Task<CrewRecordListView> ListAsync(CrewRecordListInput input)
    {
        await using var scope = Request(officerId);
        var answer = await Queries(scope, Permissions.CrewRecordsView).ListAsync(input, CancellationToken.None);
        return answer.View ?? throw new InvalidOperationException(JsonSerializer.Serialize(answer.Errors));
    }

    /// <summary>The coordinator asks the officer.</summary>
    private async Task<RecordUpdateResult> AskAsync(string name, int? assignee = null, Guid? key = null)
    {
        await using var scope = Request(coordinatorId);
        return await Updates(scope, Permissions.CrewRecordsView, Permissions.CrewRecordsRequestUpdate).CreateAsync(
            crew[name], new RecordUpdateInput("certificate-expiring", Today.AddDays(7), assignee ?? officerId), (key ?? Guid.NewGuid()).ToString(), CancellationToken.None);
    }

    private async Task<OpenRecordUpdateView?> OpenUpdateAsync(string name, int viewer)
    {
        await using var scope = Request(viewer);
        return (await Queries(scope, Permissions.CrewRecordsView).PreviewAsync(crew[name], CrewRecordTab.Certificates, CancellationToken.None))!.UpdateRequest;
    }

    private async Task<InboxView> InboxAsync(params string[] permissions)
    {
        await using var scope = Request(officerId);
        var provider = scope.ServiceProvider;
        return (await ActivatorUtilities.CreateInstance<NotificationInboxService>(provider, new Granted(permissions)).ReadAsync(null, CancellationToken.None))!;
    }

    private sealed class Granted(params string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
