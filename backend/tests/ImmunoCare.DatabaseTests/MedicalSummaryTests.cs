using System.Security.Cryptography;
using System.Text;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Medical summaries (crew-medical-records.md, module C1) on a real PostgreSQL as the API's runtime account: what is stored,
/// that it never changes, and who reads, saves and shares what.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class MedicalSummaryTests(TestDatabase database) : IAsyncLifetime
{
    private static readonly DateOnly Today = new(2031, 6, 16);
    private static readonly DateTimeOffset Now = new DateTimeOffset(2031, 6, 16, 9, 0, 0, TimeSpan.FromHours(8)).ToUniversalTime();
    private static readonly string[] Reader = [Permissions.CrewRecordsView];
    private static readonly string[] ClinicalReader = [.. Reader, Permissions.CrewRecordsViewClinical];
    private static readonly string[] Clerk = [.. Reader, Permissions.CrewRecordsGenerateSummary, Permissions.CrewRecordsShareSummary];
    private static readonly string[] Officer = [.. Clerk, Permissions.CrewRecordsViewClinical];
    private static readonly SummaryInput Full = new("full", Today.AddYears(-1), Today, [.. SummaryCodes.Sections.Keys], "Secret note");
    private static readonly SummaryInput Ready = new("deployment-readiness", Today.AddYears(-1), Today, ["certificates", "fit-to-work", "compliance-notes", "insights"], "Clerk's note");

    private readonly string code = $"MS{RandomNumberGenerator.GetHexString(8)}";
    private ServiceProvider services = null!;
    private int clientId;
    private int officerId;
    private int doctorId;
    private int clerkId;
    private int crewId;
    private int examId;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES ('{code}', 'Summary Test Lines', 'Asia/Manila', TRUE, now())"""));
        clientId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "Clients" WHERE "Code" = '{code}'""");
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ISystemRoleSync>().SyncAllClientsAsync(CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<IStandardLookupSync>().SyncAllClientsAsync(CancellationToken.None);
        }

        await using (var scope = services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ICrewRecordMaintenance>().RunAsync(CancellationToken.None);
        }

        officerId = await UserAsync("Omar Officer", SystemRoles.MedicalOfficer);
        doctorId = await UserAsync("Dina Doctor", SystemRoles.MedicalOfficer);
        clerkId = await UserAsync("Carla Clerk", SystemRoles.HrManager);
        await UserAsync("Cora Coordinator", SystemRoles.ClinicCoordinator);

        // No system role reads records without clinical access; a company can give one the view.
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            INSERT INTO "RolePermissions" ("ClientId", "RoleId", "Permission", "CreatedAt") SELECT "ClientId", "RoleId", 'crew-records.view', now() FROM "UserRoles" WHERE "UserId" = {clerkId}
            """));
        await using (var scope = Request(officerId))
        {
            var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            var crew = ClientSeparationTests.NewCrewMember($"{code}-1", clientId);
            db.CrewMembers.Add(crew);
            await db.SaveChangesAsync();
            crewId = crew.Id;

            var types = await db.CrewCertificateTypes.ToDictionaryAsync(t => t.Code, t => t.Id);
            var exam = new MedicalRecordEntry
            {
                ClientId = clientId, CrewMemberId = crewId, Kind = RecordEntryKind.MedicalRecord, Source = RecordEntrySource.Manual, Purpose = RecordPurpose.Peme,
                Coverage = [RecordCoverage.MedicalHistoryExam], ExamDate = Today.AddDays(-30), ExternalProvider = "Secret Clinic", Outcome = FitnessOutcome.FitWithRestrictions,
                RestrictionSummary = "Secret restriction", Notes = "Secret internal note",
            };
            db.MedicalRecordEntries.Add(exam);
            CrewCertificate Held(string type) => new()
            {
                ClientId = clientId, CrewMemberId = crewId, Entry = exam, CertificateTypeId = types[type], Issuer = "Secret Issuer", Number = "SECRET-9",
                IssuedOn = Today.AddDays(-30), ExpiresOn = Today.AddDays(300),
            };
            CrewCertificate[] certificates = [Held(StandardCrewRecords.MedicalCertificateCode), Held(StandardCrewRecords.FitToWorkClearanceCode)];
            db.CrewCertificates.AddRange(certificates);
            exam.Activate("CMR-2031-000900", officerId, Now.AddDays(-30), Guid.NewGuid());
            Array.ForEach(certificates, c => c.File());
            await db.SaveChangesAsync();
            examId = exam.Id;
        }
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    // ---- Preview ----

    [DatabaseFact]
    public async Task APreview_ShowsTheRecordAtTheViewersLevel_AndSavesNothing()
    {
        // The crew member's summary row is made by whatever reads it first, so that is out of the way.
        await GenerateAsync(Full);
        var before = await CountsAsync();

        var clinical = Done(await DoAsync(s => s.PreviewAsync(crewId, new SummaryInput(null, null, null, null), default))).Preview!;
        Assert.Equal((true, 2, Today.AddDays(-30), "fit-with-restrictions"), (clinical.Clinical, clinical.ValidCertificates, clinical.LatestExam, clinical.Content.Fitness!.MedicalStatus));
        Assert.Equal("Secret restriction", clinical.Content.Medical!.Restrictions);
        Assert.DoesNotContain(clinical.Sections, s => s.Locked);

        var status = Done(await DoAsync(s => s.PreviewAsync(crewId, new SummaryInput(null, null, null, null), default), Clerk, clerkId)).Preview!;
        Assert.Equal((false, 2, null), (status.Clinical, status.ValidCertificates, status.LatestExam));
        Assert.DoesNotContain("secret", status.Content.ToJson(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["medical-history", "examinations", "attachments"], status.Sections.Where(s => s.Locked).Select(s => s.Code));
        Assert.Equal(["medical-history"], status.Types.Where(t => !t.Available).Select(t => t.Code));

        Assert.Equal(before, await CountsAsync());
    }

    // ---- Generate ----

    [DatabaseFact]
    public async Task ASummary_KeepsBothLevels_IsNumbered_AndHappensOnce()
    {
        var key = Key();
        var answers = await Task.WhenAll(
            DoAsync(s => s.GenerateAsync(crewId, Full, key, default)), DoAsync(s => s.GenerateAsync(crewId, Full, key, default)));

        Assert.Equal([RecordDraftOutcome.Done, RecordDraftOutcome.Replayed], answers.Select(a => a.Outcome).Order());
        var generated = answers[0].Generated!;
        Assert.Equal("MSU-2031-000001", generated.Number);
        Assert.Equal(generated, answers[1].Generated);
        Assert.Equal("1:2", await CountsAsync());
        Assert.Equal(2, Storage.Keys.Count);

        // The same key for something else, or by somebody else, is refused.
        Assert.Equal(SummaryConflicts.KeyReused, (await DoAsync(s => s.GenerateAsync(crewId, Full with { Notes = "Other" }, key, default))).Code);
        Assert.Equal(SummaryConflicts.KeyReused, (await DoAsync(s => s.GenerateAsync(crewId, Full, key, default), userId: doctorId)).Code);
        Assert.Equal("MSU-2031-000002", (await GenerateAsync(Full)).Number);

        var view = await ViewAsync(generated.Id);
        Assert.Equal(("Omar Officer", true, "Secret note", true, true), (view.GeneratedByName, view.Clinical, view.Notes, view.CanDownload, view.CanShare));
        Assert.True(VerificationCode.IsValid(view.VerificationCode.Replace("-", "", StringComparison.Ordinal)));
        Assert.Null(view.Content.Medical!.Assessments);
        Assert.Equal("CMR-2031-000900", Assert.Single(view.Content.History!).RecordNumber);

        // What it was made from is kept; the change history has the number, and none of the values.
        Assert.Equal($"{examId} 2", await database.ScalarAsync<string>(
            $"""SELECT array_to_string("EntryIds", ',') || ' ' || cardinality("CertificateIds") FROM "MedicalSummaries" WHERE "Id" = {generated.Id}"""));
        var history = await database.ScalarAsync<string>($"""
            SELECT string_agg(to_jsonb(a)::text, ' ') FROM "AuditLogs" a WHERE a."ClientId" = {clientId} AND a."EntityType" IN ('MedicalSummaries', 'CrewGeneratedDocuments')
            """);
        Assert.Contains("MSU-2031-000001", history, StringComparison.Ordinal);
        foreach (var hidden in new[] { "secret", "CMR-2031-000900", view.VerificationCode.Replace("-", "", StringComparison.Ordinal), Storage.Keys.First() })
        {
            Assert.DoesNotContain(hidden, history, StringComparison.OrdinalIgnoreCase);
        }
    }

    [DatabaseFact]
    public async Task ASummary_StaysTheSame_WhenTheRecordChanges_AndNobodyCanChangeIt()
    {
        var id = (await GenerateAsync(Full)).Id;
        var (view, file) = ((await ViewAsync(id)).Content.ToJson(), await FileAsync(id));

        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            UPDATE "CrewCertificates" SET "ExpiresOn" = '{Today.AddDays(-1):yyyy-MM-dd}', "Number" = 'CHANGED' WHERE "CrewMemberId" = {crewId};
            UPDATE "MedicalRecordEntries" SET "RestrictionSummary" = 'CHANGED' WHERE "Id" = {examId};
            UPDATE "CrewMembers" SET "FamilyName" = 'CHANGED' WHERE "Id" = {crewId};
            """));

        Assert.Equal(view, (await ViewAsync(id)).Content.ToJson());
        Assert.Equal(file.Content, (await FileAsync(id)).Content);

        // A new one has the record as it is now.
        Assert.Contains("CHANGED", (await ViewAsync((await GenerateAsync(Full)).Id)).Content.ToJson(), StringComparison.Ordinal);

        foreach (var sql in new[]
        {
            $"""UPDATE "MedicalSummaries" SET "Notes" = 'x' WHERE "Id" = {id}""", $"""DELETE FROM "MedicalSummaries" WHERE "Id" = {id}""",
            $"""UPDATE "CrewGeneratedDocuments" SET "SizeBytes" = 1 WHERE "MedicalSummaryId" = {id}""", $"""DELETE FROM "CrewGeneratedDocuments" WHERE "MedicalSummaryId" = {id}""",
        })
        {
            Assert.Equal(Npgsql.PostgresErrorCodes.InsufficientPrivilege, await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString, sql));
        }
    }

    [DatabaseFact]
    public async Task AStatusLevelUsersSummary_HasNoClinicalField_ForAnyone()
    {
        Assert.Equal(["sections"], (await DoAsync(s => s.GenerateAsync(crewId, Full, Key(), default), Clerk, clerkId)).Errors!.Keys);
        var id = Done(await DoAsync(s => s.GenerateAsync(crewId, Ready, Key(), default), Clerk, clerkId)).Generated!.Id;

        Assert.Equal(1L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "CrewGeneratedDocuments" WHERE "MedicalSummaryId" = {id}"""));
        Assert.DoesNotContain("secret", await RowAsync(id), StringComparison.OrdinalIgnoreCase);
        foreach (var (permissions, user) in new[] { (Clerk, clerkId), (Officer, officerId) })
        {
            var view = await ViewAsync(id, permissions, user);
            Assert.Equal((false, "Clerk's note"), (view.Clinical, view.Notes));
            Assert.False((await FileAsync(id, permissions, user)).Clinical);
        }
    }

    [DatabaseFact]
    public async Task AClinicalSummary_IsReadAtTheReadersLevel_NotItsAuthors()
    {
        var id = (await GenerateAsync(Full)).Id;

        var status = await ViewAsync(id, Reader, clerkId);
        Assert.Equal((false, null, false, false), (status.Clinical, status.Notes, status.CanDownload, status.CanShare));
        Assert.Null(status.SharedWith);
        Assert.DoesNotContain("secret", status.Content.ToJson(), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(["medical-history", "examinations", "attachments"], status.Content.Restricted);

        var (clerks, officers) = (await FileAsync(id, Clerk, clerkId), await FileAsync(id));
        Assert.Equal((false, true, "MSU-2031-000001.pdf"), (clerks.Clinical, officers.Clinical, clerks.FileName));
        Assert.NotEqual(clerks.Content, officers.Content);
        Assert.All(new[] { clerks, officers }, f => Assert.Equal("%PDF-", Encoding.ASCII.GetString(f.Content, 0, 5)));
        Assert.DoesNotContain("secret", await database.ScalarAsync<string>($"""SELECT "StatusSnapshot"::text FROM "MedicalSummaries" WHERE "Id" = {id}"""), StringComparison.OrdinalIgnoreCase);
    }

    [DatabaseFact]
    public async Task AFailedSummary_LeavesNoFile_AndALostOrChangedFileIsNotServed()
    {
        // The number is taken inside the transaction, so a failure gives it back.
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            INSERT INTO "MedicalSummaries" ("ClientId", "CrewMemberId", "Number", "VerificationCode", "Type", "PeriodFrom", "PeriodTo", "Sections", "StatusSnapshot", "EntryIds", "CertificateIds", "GeneratedBy", "GeneratedAt", "IdempotencyKey", "CreatedAt")
            VALUES ({clientId}, {crewId}, 'MSU-2031-000001', 'ABCDEFGH12345678', 'Full', '2031-01-01', '2031-01-02', ARRAY['Certificates'], jsonb_build_object(), ARRAY[]::int[], ARRAY[]::int[], {officerId}, now(), gen_random_uuid(), now())
            """));
        await Assert.ThrowsAsync<DbUpdateException>(() => DoAsync(s => s.GenerateAsync(crewId, Full, Key(), default)));
        Assert.Empty(Storage.Keys);
        Assert.Equal("1:0", await CountsAsync());

        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "MedicalSummaries" SET "Number" = 'MSU-2030-000001' WHERE "ClientId" = {clientId}"""));
        var id = (await GenerateAsync(Full)).Id;
        var key = await database.ScalarAsync<string>($"""SELECT "StorageKey" FROM "CrewGeneratedDocuments" WHERE "MedicalSummaryId" = {id} AND "Level" = 'Clinical'""");
        await Storage.TryDeleteAsync(key, default);
        Assert.Equal(SummaryConflicts.FileUnavailable, (await DoAsync(s => s.FileAsync(id, default))).Code);
        await Storage.SaveAsync(key, new MemoryStream("%PDF-changed"u8.ToArray()), default);
        Assert.Equal(SummaryConflicts.FileUnavailable, (await DoAsync(s => s.FileAsync(id, default))).Code);
    }

    [DatabaseFact]
    public async Task AWrongQuestion_IsAnsweredByField_AndNeedsAKey()
    {
        var wrong = await DoAsync(s => s.GenerateAsync(crewId, new SummaryInput("full", null, Today.AddDays(1), ["certificates"], new string('x', 501)), "no-key", default));

        Assert.Equal(["from", "idempotencyKey", "notes", "sections", "to"], wrong.Errors!.Keys.Order());
        Assert.Equal("0:0", await CountsAsync());
    }

    // ---- Share ----

    [DatabaseFact]
    public async Task Sharing_NotifiesReadersOnce_AndGivesNoMoreAccessThanTheyHave()
    {
        var id = (await GenerateAsync(Full)).Id;
        Assert.Equal((RecordDraftOutcome.Refused, Permissions.CrewRecordsGenerateSummary), await RefusalAsync(s => s.FileAsync(id, default), ClinicalReader, doctorId));

        // Only active users who can view records are offered, never the user themself.
        var options = Done(await DoAsync(s => s.ShareOptionsAsync(id, default))).ShareOptions!.Users;
        Assert.Equal(["Carla Clerk False False", "Dina Doctor True False"], options.Select(u => $"{u.Name} {u.Clinical} {u.Shared}"));

        Assert.Equal(2, Done(await DoAsync(s => s.ShareAsync(id, new SummaryShareInput([doctorId, clerkId, clerkId]), default))).Shared!.Shared);
        var again = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => DoAsync(s => s.ShareAsync(id, new SummaryShareInput([clerkId]), default))));
        Assert.All(again, a => Assert.Equal(0, a.Shared!.Shared));
        Assert.Equal(["Carla Clerk", "Dina Doctor"], (await ViewAsync(id)).SharedWith!.Select(s => s.Name).Order());

        // Now both can save it, each at their own level.
        Assert.True((await FileAsync(id, ClinicalReader, doctorId)).Clinical);
        Assert.False((await FileAsync(id, Reader, clerkId)).Clinical);
        Assert.False((await ViewAsync(id, Reader, clerkId)).Clinical);

        // The notice names the summary, the crew ID and who shared it.
        var notice = Assert.Single(await InboxAsync(clerkId, Permissions.CrewRecordsView));
        Assert.Equal("MedicalSummaryShared", notice.Kind.ToString());
        Assert.Equal((new InboxMedicalSummary(id, "MSU-2031-000001", $"{code}-1"), "Omar Officer"), (notice.Summary, notice.ByName));
        Assert.Empty(await InboxAsync(clerkId));

        foreach (var ids in new int[][] { [], [officerId], [int.MaxValue], [.. Enumerable.Range(1, 21)] })
        {
            Assert.Equal(["userIds"], (await DoAsync(s => s.ShareAsync(id, new SummaryShareInput(ids), default))).Errors!.Keys);
        }

        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "Users" SET "IsActive" = FALSE WHERE "Id" = {doctorId}"""));
        Assert.Equal(["userIds"], (await DoAsync(s => s.ShareAsync(id, new SummaryShareInput([doctorId]), default))).Errors!.Keys);
    }

    // ---- Templates ----

    [DatabaseFact]
    public async Task Templates_AreTheUsersOwn_NamedOnce_AtMostTwenty_AndLoseWhatTheUserMayNoLongerRead()
    {
        var input = new SummaryTemplateInput(" Monthly ", "full", ["insights", "personal-info", "certificates", "fit-to-work", "attachments"], "print");
        var saved = Done(await DoAsync(s => s.SaveTemplateAsync(input, default))).Templates!;
        var template = Assert.Single(saved.Items);
        Assert.Equal(("Monthly", "full", "print", true, 20), (template.Name, template.Type, template.Format, template.Available, saved.Max));
        Assert.Equal(["personal-info", "certificates", "fit-to-work", "attachments", "insights"], template.Sections);

        Assert.Equal(["name"], (await DoAsync(s => s.SaveTemplateAsync(input with { Name = "MONTHLY" }, default))).Errors!.Keys);
        Assert.Equal(["format", "name", "sections", "type"], (await DoAsync(s => s.SaveTemplateAsync(new SummaryTemplateInput(" ", null, null, "fax"), default))).Errors!.Keys.Order());
        Assert.Equal(["sections"], (await DoAsync(s => s.SaveTemplateAsync(input, default), Clerk, clerkId)).Errors!.Keys);

        // Without clinical access any more, the attachments are left out.
        Assert.DoesNotContain("attachments", Assert.Single(Done(await DoAsync(s => s.TemplatesAsync(default), Clerk)).Templates!.Items).Sections);

        // Another user has none of it, and can't delete it.
        Assert.Empty(Done(await DoAsync(s => s.TemplatesAsync(default), userId: doctorId)).Templates!.Items);
        Assert.Equal(RecordDraftOutcome.NotFound, (await DoAsync(s => s.DeleteTemplateAsync(template.Id, default), userId: doctorId)).Outcome);

        for (var i = 2; i <= SummaryTemplate.MaxPerUser - 1; i++)
        {
            Done(await DoAsync(s => s.SaveTemplateAsync(input with { Name = $"Template {i}" }, default)));
        }

        var last = await Task.WhenAll(new[] { "A", "B" }.Select(name => DoAsync(s => s.SaveTemplateAsync(input with { Name = name }, default))));
        Assert.Equal(SummaryConflicts.TooManyTemplates, Assert.Single(last, r => r.Outcome == RecordDraftOutcome.Conflict).Code);
        Done(await DoAsync(s => s.DeleteTemplateAsync(template.Id, default)));
        Done(await DoAsync(s => s.SaveTemplateAsync(input, default)));
    }

    // ---- Who ----

    [DatabaseFact]
    public async Task EveryCommand_NeedsItsPermission_AndAnotherCompanysSummaryIsNotFound()
    {
        var id = (await GenerateAsync(Full)).Id;
        (Func<IMedicalSummaries, Task<MedicalSummaryResult>> Act, string Needed)[] commands =
        [
            (s => s.PreviewAsync(crewId, Full, default), Permissions.CrewRecordsGenerateSummary),
            (s => s.GenerateAsync(crewId, Full, Key(), default), Permissions.CrewRecordsGenerateSummary),
            (s => s.FileAsync(id, default), Permissions.CrewRecordsGenerateSummary),
            (s => s.TemplatesAsync(default), Permissions.CrewRecordsGenerateSummary),
            (s => s.SaveTemplateAsync(new SummaryTemplateInput("A", "full", null, null), default), Permissions.CrewRecordsGenerateSummary),
            (s => s.DeleteTemplateAsync(1, default), Permissions.CrewRecordsGenerateSummary),
            (s => s.ShareOptionsAsync(id, default), Permissions.CrewRecordsShareSummary),
            (s => s.ShareAsync(id, new SummaryShareInput([clerkId]), default), Permissions.CrewRecordsShareSummary),
            (s => s.GetAsync(id, default), Permissions.CrewRecordsView),
        ];
        foreach (var (act, needed) in commands)
        {
            Assert.Equal((RecordDraftOutcome.Refused, needed), await RefusalAsync(act, [.. Officer.Where(p => p != needed)], officerId));
            Assert.Equal((RecordDraftOutcome.Refused, Permissions.CrewRecordsView), await RefusalAsync(act, [.. Officer.Where(p => p != Permissions.CrewRecordsView)], officerId));
        }

        // The demo company has every permission, and finds nothing.
        await using (var scope = TestDatabase.Request(services, database.DemoClientId, 1))
        {
            var other = Summaries(scope, Officer);
            MedicalSummaryResult[] answers =
            [
                await other.PreviewAsync(crewId, Full, default), await other.GenerateAsync(crewId, Full, Key(), default), await other.GetAsync(id, default),
                await other.FileAsync(id, default), await other.ShareOptionsAsync(id, default), await other.ShareAsync(id, new SummaryShareInput([1]), default),
            ];
            Assert.All(answers, a => Assert.Equal(MedicalSummaryResult.NotFound, a));
        }

        // Nor is it there once the crew member isn't.
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "CrewMembers" SET "IsActive" = FALSE WHERE "Id" = {crewId}"""));
        Assert.Equal(MedicalSummaryResult.NotFound, await DoAsync(s => s.GetAsync(id, default)));
        Assert.Equal(MedicalSummaryResult.NotFound, await DoAsync(s => s.GenerateAsync(crewId, Full, Key(), default)));
    }

    // ---- Setup ----

    private ImmunoCare.Infrastructure.Storage.InMemoryFileStorage Storage => (ImmunoCare.Infrastructure.Storage.InMemoryFileStorage)services.GetRequiredService<IFileStorage>();

    private AsyncServiceScope Request(int? userId = null) => TestDatabase.Request(services, clientId, userId);

    private async Task<int> UserAsync(string name, string role)
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser(code, $"summary.{Guid.NewGuid():N}@demo.example", name, Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role), CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private static MedicalSummaryService Summaries(AsyncServiceScope scope, string[] permissions)
    {
        var provider = scope.ServiceProvider;
        return new MedicalSummaryService(
            provider.GetRequiredService<IMedicalSummaryStore>(), provider.GetRequiredService<ICrewRecordStore>(), provider.GetRequiredService<ISummaryPdfWriter>(),
            provider.GetRequiredService<IFileStorage>(), provider.GetRequiredService<IWorkingCalendars>(), provider.GetRequiredService<ICurrentUser>(), new Granted(permissions),
            new FixedClock());
    }

    /// <summary>One command, in a request of its own.</summary>
    private async Task<MedicalSummaryResult> DoAsync(Func<IMedicalSummaries, Task<MedicalSummaryResult>> act, string[]? permissions = null, int? userId = null)
    {
        await using var scope = Request(userId ?? officerId);
        return await act(Summaries(scope, permissions ?? Officer));
    }

    private static MedicalSummaryResult Done(MedicalSummaryResult result)
    {
        Assert.True(result.Outcome == RecordDraftOutcome.Done,
            $"{result.Outcome} {result.Code} {result.MissingPermission} {string.Join("; ", (result.Errors ?? new Dictionary<string, string[]>()).Select(e => $"{e.Key}: {string.Join(' ', e.Value)}"))}");
        return result;
    }

    private async Task<SummaryGeneratedView> GenerateAsync(SummaryInput input) => Done(await DoAsync(s => s.GenerateAsync(crewId, input, Key(), default))).Generated!;

    private async Task<MedicalSummaryView> ViewAsync(int id, string[]? permissions = null, int? userId = null) =>
        Done(await DoAsync(s => s.GetAsync(id, default), permissions, userId)).View!;

    private async Task<SummaryFile> FileAsync(int id, string[]? permissions = null, int? userId = null) =>
        Done(await DoAsync(s => s.FileAsync(id, default), permissions, userId)).File!;

    private async Task<(RecordDraftOutcome Outcome, string? Missing)> RefusalAsync(Func<IMedicalSummaries, Task<MedicalSummaryResult>> act, string[] permissions, int userId)
    {
        var result = await DoAsync(act, permissions, userId);
        return (result.Outcome, result.MissingPermission);
    }

    private async Task<IReadOnlyList<InboxItemView>> InboxAsync(int userId, params string[] permissions)
    {
        await using var scope = Request(userId);
        var provider = scope.ServiceProvider;
        var inbox = new NotificationInboxService(
            provider.GetRequiredService<INotificationInboxStore>(), provider.GetRequiredService<ICurrentClient>(), provider.GetRequiredService<ICurrentUser>(), new Granted(permissions),
            new FixedClock());
        return (await inbox.ReadAsync(null, default))!.Items;
    }

    private static string Key() => Guid.NewGuid().ToString();

    /// <summary>Summaries and files.</summary>
    private Task<string> CountsAsync() => database.ScalarAsync<string>($"""
        SELECT (SELECT count(*) FROM "MedicalSummaries" WHERE "ClientId" = {clientId}) || ':' || (SELECT count(*) FROM "CrewGeneratedDocuments" WHERE "ClientId" = {clientId})
        """);

    private Task<string> RowAsync(int id) => database.ScalarAsync<string>($"""SELECT to_jsonb(s)::text FROM "MedicalSummaries" s WHERE "Id" = {id}""");

    private sealed class Granted(params string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
