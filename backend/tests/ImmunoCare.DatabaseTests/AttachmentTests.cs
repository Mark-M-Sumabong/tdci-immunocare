using System.Text;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Infrastructure.Persistence;
using ImmunoCare.Infrastructure.Persistence.Migrations;
using ImmunoCare.Infrastructure.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Create Medical Request Step 4, Module 2: the document types, the attachments table and its store on a real
/// PostgreSQL, as the API's runtime account, with files in memory.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class AttachmentTests(TestDatabase database) : IAsyncLifetime
{
    private const string CheckViolation = "23514";
    private const string ForeignKeyViolation = "23503";
    private const string UniqueViolation = "23505";

    private ServiceProvider services = null!;
    private int crewMemberId;
    private int pemePurposeId;
    private int unitId;
    private int pemeServiceId;
    private int pemePackageId;
    private int otherUserId;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString);
        var demo = database.DemoClientId;
        crewMemberId = await database.ScalarAsync<int>($"""SELECT min("Id") FROM "CrewMembers" WHERE "ClientId" = {demo} AND "IsActive" """);
        pemePurposeId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        unitId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "RequestingUnits" WHERE "ClientId" = {demo} AND "Code" = 'HR-MANNING'""");
        pemeServiceId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalServiceTypes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        pemePackageId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "MedicalPackages" WHERE "ClientId" = {demo} AND "Code" = '{StandardServiceCoverage.SeafarerPemePackageCode}'""");
        // Ownership is by CreatedBy: any other user id stands for another user of the same client.
        otherUserId = database.DemoUserId + 1_000_000;
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    private AsyncServiceScope Demo(int? userId = null) => TestDatabase.Request(services, database.DemoClientId, userId ?? database.DemoUserId);

    private Task<int> TypeIdAsync(string code, int? clientId = null) =>
        database.ScalarAsync<int>($"""SELECT "Id" FROM "DocumentTypes" WHERE "ClientId" = {clientId ?? database.DemoClientId} AND "Code" = '{code}'""");

    private Task<uint> RequestVersionAsync(int draftId) =>
        database.ScalarAsync<uint>($"""SELECT xmin FROM "MedicalRequests" WHERE "Id" = {draftId}""");

    /// <summary>A small, valid PDF; <paramref name="marker"/> makes its content (and hash) unique.</summary>
    private static byte[] Pdf(string marker) =>
        Encoding.ASCII.GetBytes($"%PDF-1.7\n1 0 obj << /Type /Catalog /Marker ({marker}) >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    /// <summary>A draft of the demo user with Step 2 complete (PEME, the PEME package, company covered).</summary>
    private async Task<DraftSaved> CreateDraftAsync()
    {
        await using var scope = Demo();
        var created = await scope.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>().CreateAsync(
            new MedicalRequestDraftInput("MedicalService", null, crewMemberId, pemePurposeId, null, "Standard", unitId,
                DateOnly.FromDateTime(DateTime.UtcNow).AddDays(60), null),
            CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, created.Outcome);
        var coverage = await scope.ServiceProvider.GetRequiredService<IServiceCoverageDrafts>().UpdateAsync(
            created.Saved!.Id,
            new ServiceCoverageInput(created.Saved.Version, "advance", [pemeServiceId], null, pemePackageId, "CompanyCovered", null),
            CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, coverage.Outcome);
        return coverage.Saved!;
    }

    private async Task<AttachmentResult> UploadAsync(int draftId, byte[] content, string code, int? userId = null, string? include = null)
    {
        await using var scope = Demo(userId);
        return await scope.ServiceProvider.GetRequiredService<IMedicalRequestAttachments>().UploadAsync(
            draftId, new AttachmentUploadInput(new MemoryStream(content), "Scan of crew document.pdf", (await TypeIdAsync(code)).ToString(), include),
            CancellationToken.None);
    }

    private async Task<T> WithAttachmentsAsync<T>(Func<IMedicalRequestAttachments, Task<T>> action, int? userId = null)
    {
        await using var scope = Demo(userId);
        return await action(scope.ServiceProvider.GetRequiredService<IMedicalRequestAttachments>());
    }

    private InMemoryFileStorage Files => (InMemoryFileStorage)services.GetRequiredService<IFileStorage>();

    /// <summary>Section 14.25: the draft goes with everything that belongs to it, and only for its creator.</summary>
    [DatabaseFact]
    public async Task ADiscardedDraft_IsGone_WithItsServicesAndFiles_AndTheChangeHistoryKeepsWhoDidIt()
    {
        var draft = await CreateDraftAsync();
        var kept = await CreateDraftAsync();
        await UploadAsync(draft.Id, Pdf("discarded"), StandardDocumentTypes.ValidIdPassportCode);
        var removed = await UploadAsync(draft.Id, Pdf("removed before"), StandardDocumentTypes.CrewInformationSheetCode);
        await WithAttachmentsAsync(a => a.DeleteAsync(draft.Id, removed.Attachment!.Id, CancellationToken.None));
        await UploadAsync(kept.Id, Pdf("kept"), StandardDocumentTypes.ValidIdPassportCode);
        Task<string> KeysAsync(int id) => database.ScalarAsync<string>(
            $"""SELECT COALESCE(string_agg("StorageKey", ','), '') FROM "MedicalRequestAttachments" WHERE "MedicalRequestId" = {id}""");
        var files = (await KeysAsync(draft.Id)).Split(',');
        Assert.Equal(2, files.Length);
        async Task<DraftSaveOutcome> DiscardAsync(int? userId = null)
        {
            await using var scope = Demo(userId);
            return (await scope.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>().DiscardAsync(draft.Id, CancellationToken.None)).Outcome;
        }

        Assert.Equal(DraftSaveOutcome.NotFound, await DiscardAsync(otherUserId));
        Assert.All(files, key => Assert.Contains(key, Files.Keys));

        Assert.Equal(DraftSaveOutcome.Saved, await DiscardAsync());

        Assert.Equal(0L, await database.ScalarAsync<long>($"""
            SELECT (SELECT count(*) FROM "MedicalRequests" WHERE "Id" = {draft.Id})
                 + (SELECT count(*) FROM "MedicalRequestServices" WHERE "MedicalRequestId" = {draft.Id})
                 + (SELECT count(*) FROM "MedicalRequestAttachments" WHERE "MedicalRequestId" = {draft.Id})
            """));
        Assert.All(files, key => Assert.DoesNotContain(key, Files.Keys));
        Assert.Contains(await KeysAsync(kept.Id), Files.Keys);
        Assert.Equal((long)database.DemoUserId, await database.ScalarAsync<long>($"""
            SELECT "UserId"::bigint FROM "AuditLogs" WHERE "EntityType" = 'MedicalRequests' AND "EntityId" = {draft.Id} AND "Action" = 'Delete'
            """));
        Assert.Equal(DraftSaveOutcome.NotFound, await DiscardAsync());
    }

    // The standard rows.

    [DatabaseFact]
    public async Task EveryClient_HasTheStandardDocumentTypes_AndThePemePackageList_WithLevels()
    {
        foreach (var client in new[] { database.DemoClientId, database.NewClientId })
        {
            Assert.Equal(
                "REQUEST_FORM_PEME,INITIAL_REQUIREMENTS_CHECKLIST,"
                + "CREW_INFO_SHEET,PREVIOUS_MEDICAL_RECORD,VALID_ID_PASSPORT,VACCINATION_RECORD,APPOINTMENT_CONFIRMATION,"
                + "MEDICAL_EXAM_REPORT,LABORATORY_RESULTS,RADIOLOGY_REPORT,ECG_REPORT,DRUG_TEST_RESULT,MEDICAL_CLEARANCE_CERTIFICATE,FIT_TO_WORK_ASSESSMENT,OTHER",
                await database.ScalarAsync<string>(
                    $"""SELECT string_agg("Code", ',' ORDER BY "SortOrder") FROM "DocumentTypes" WHERE "ClientId" = {client} AND "IsActive" """));
        }

        // D1 (section 3.3): two new Required types, the previous record Optional, the vaccination record Conditional. The
        // demo client only: another test changes the new client's list on purpose.
        {
            var client = database.DemoClientId;
            Assert.Equal(
                "REQUEST_FORM_PEME:Required,INITIAL_REQUIREMENTS_CHECKLIST:Required,CREW_INFO_SHEET:Required,"
                + "PREVIOUS_MEDICAL_RECORD:Optional,VALID_ID_PASSPORT:Required,VACCINATION_RECORD:Conditional",
                await database.ScalarAsync<string>($"""
                    SELECT string_agg(t."Code" || ':' || r."Level", ',' ORDER BY t."SortOrder")
                    FROM "PackageRequiredDocumentTypes" r
                    JOIN "MedicalPackages" m ON m."Id" = r."PackageId" JOIN "DocumentTypes" t ON t."Id" = r."DocumentTypeId"
                    WHERE r."ClientId" = {client} AND m."Code" = 'PEME-SEAFARER-STD'
                    """));
        }
    }

    [DatabaseFact]
    public async Task Step4_NeitherListsNorFinds_AClinicalOrClearanceType()
    {
        var radiology = await TypeIdAsync(StandardDocumentTypes.RadiologyReportCode);
        var certificate = await TypeIdAsync(StandardDocumentTypes.ClearanceCertificateCode);
        await using var scope = Demo();
        var store = scope.ServiceProvider.GetRequiredService<IAttachmentStore>();

        var types = await store.ListDocumentTypesAsync(CancellationToken.None);

        Assert.Equal(
            [
                "REQUEST_FORM_PEME", "INITIAL_REQUIREMENTS_CHECKLIST", "CREW_INFO_SHEET", "PREVIOUS_MEDICAL_RECORD", "VALID_ID_PASSPORT",
                "VACCINATION_RECORD", "APPOINTMENT_CONFIRMATION", "OTHER",
            ],
            types.Select(t => t.Code));
        Assert.Null(await store.GetDocumentTypeAsync(radiology, CancellationToken.None));
        Assert.Null(await store.GetDocumentTypeAsync(certificate, CancellationToken.None));
    }

    [DatabaseFact]
    public async Task TheSync_AddsOnlyWhatIsMissing_AndNeverChangesAClientsEdits()
    {
        var newCo = database.NewClientId;
        var package = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalPackages" WHERE "ClientId" = {newCo} AND "Code" = 'PEME-SEAFARER-STD'""");
        // NEWCO renamed a type, removed another, and requires only the passport for its PEME package.
        await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            UPDATE "DocumentTypes" SET "Name" = 'Passport (original)' WHERE "ClientId" = {newCo} AND "Code" = 'VALID_ID_PASSPORT';
            DELETE FROM "PackageRequiredDocumentTypes" WHERE "ClientId" = {newCo} AND "DocumentTypeId" <> (SELECT "Id" FROM "DocumentTypes" WHERE "ClientId" = {newCo} AND "Code" = 'VALID_ID_PASSPORT');
            DELETE FROM "DocumentTypes" WHERE "ClientId" = {newCo} AND "Code" = 'OTHER';
            """);

        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IStandardServiceCoverageSync>().SyncClientAsync(newCo, CancellationToken.None);
        }

        Assert.Equal(15L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "DocumentTypes" WHERE "ClientId" = {newCo}"""));
        Assert.Equal("Passport (original)", await database.ScalarAsync<string>(
            $"""SELECT "Name" FROM "DocumentTypes" WHERE "ClientId" = {newCo} AND "Code" = 'VALID_ID_PASSPORT'"""));
        Assert.Equal(1L, await database.ScalarAsync<long>($"""SELECT count(*) FROM "PackageRequiredDocumentTypes" WHERE "PackageId" = {package}"""));
    }

    // The schema.

    [DatabaseFact]
    public async Task TheDatabase_RefusesInvalidAttachments()
    {
        var draft = await CreateDraftAsync();
        var type = await TypeIdAsync("OTHER");
        var rt = database.RuntimeConnectionString;
        string Insert(string contentType = "'application/pdf'", string size = "100", string sha = "repeat('a', 64)", string name = "'scan.pdf'", string key = "md5(random()::text)", string deleted = "NULL, NULL") => $"""
            INSERT INTO "MedicalRequestAttachments" ("ClientId", "MedicalRequestId", "DocumentTypeId", "OriginalFileName", "ContentType", "SizeBytes", "Sha256", "StorageKey", "DeletedAt", "DeletedBy", "CreatedAt")
            VALUES ({database.DemoClientId}, {draft.Id}, {type}, {name}, {contentType}, {size}, {sha}, {key}, {deleted}, now())
            """;

        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, Insert(contentType: "'image/gif'")));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, Insert(size: "0")));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, Insert(size: $"{AttachmentRules.MaxFileBytes + 1}")));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, Insert(sha: "repeat('A', 64)")));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, Insert(name: "'   '")));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt, Insert(deleted: $"NULL, {database.DemoUserId}")));
        Assert.Equal(CheckViolation, await TestDatabase.TryExecuteAsync(rt,
            $"""INSERT INTO "DocumentTypes" ("ClientId", "Code", "Name", "SortOrder", "IsActive", "CreatedAt") VALUES ({database.DemoClientId}, 'lower-case', 'x', 1, TRUE, now())"""));

        // The same content once per request while not deleted; the same storage key never twice.
        Assert.Null(await TestDatabase.TryExecuteAsync(rt, $"""
            BEGIN;
            {Insert(key: "'k1'")};
            {Insert(key: "'k2'", deleted: "now(), NULL")};
            ROLLBACK;
            """));
        Assert.Equal(UniqueViolation, await TestDatabase.TryExecuteAsync(rt, $"BEGIN; {Insert(key: "'k1'")}; {Insert(key: "'k2'")}; ROLLBACK;"));
        Assert.Equal(UniqueViolation, await TestDatabase.TryExecuteAsync(rt, $"BEGIN; {Insert(key: "'k1'")}; {Insert(key: "'k1'", sha: "repeat('b', 64)")}; ROLLBACK;"));
    }

    [DatabaseFact]
    public async Task TheDatabase_RefusesLinksToAnotherClientsRows()
    {
        var draft = await CreateDraftAsync();
        var otherClientsType = await TypeIdAsync("OTHER", database.NewClientId);
        var rt = database.RuntimeConnectionString;

        Assert.Equal(ForeignKeyViolation, await TestDatabase.TryExecuteAsync(rt, $"""
            INSERT INTO "MedicalRequestAttachments" ("ClientId", "MedicalRequestId", "DocumentTypeId", "OriginalFileName", "ContentType", "SizeBytes", "Sha256", "StorageKey", "CreatedAt")
            VALUES ({database.DemoClientId}, {draft.Id}, {otherClientsType}, 'scan.pdf', 'application/pdf', 100, repeat('c', 64), 'k-other-type', now())
            """));
        Assert.Equal(ForeignKeyViolation, await TestDatabase.TryExecuteAsync(rt, $"""
            INSERT INTO "MedicalRequestAttachments" ("ClientId", "MedicalRequestId", "DocumentTypeId", "OriginalFileName", "ContentType", "SizeBytes", "Sha256", "StorageKey", "CreatedAt")
            VALUES ({database.NewClientId}, {draft.Id}, {otherClientsType}, 'scan.pdf', 'application/pdf', 100, repeat('c', 64), 'k-other-request', now())
            """));
        Assert.Equal(ForeignKeyViolation, await TestDatabase.TryExecuteAsync(rt, $"""
            INSERT INTO "PackageRequiredDocumentTypes" ("ClientId", "PackageId", "DocumentTypeId", "CreatedAt")
            VALUES ({database.DemoClientId}, {pemePackageId}, {otherClientsType}, now())
            """));
    }

    // The store, through the service.

    [DatabaseFact]
    public async Task AnUpload_IsStoredAndListed_WithoutChangingTheRequestsVersion()
    {
        var draft = await CreateDraftAsync();
        var before = await RequestVersionAsync(draft.Id);

        var uploaded = await UploadAsync(draft.Id, Pdf("upload"), StandardDocumentTypes.CrewInformationSheetCode);

        Assert.Equal(AttachmentOutcome.Saved, uploaded.Outcome);
        Assert.Equal("Scan of crew document.pdf", uploaded.Attachment!.FileName);
        Assert.Equal(before, await RequestVersionAsync(draft.Id));
        var listed = Assert.Single((await WithAttachmentsAsync(a => a.ListAsync(draft.Id, CancellationToken.None)))!);
        Assert.Equal(uploaded.Attachment, listed);

        var key = await database.ScalarAsync<string>($"""SELECT "StorageKey" FROM "MedicalRequestAttachments" WHERE "Id" = {listed.Id}""");
        Assert.Matches($"^{database.DemoClientId}/[0-9]{{4}}/[0-9]{{2}}/[0-9a-f]{{32}}$", key);
        Assert.Contains(key, Files.Keys);

        var content = (await WithAttachmentsAsync(a => a.GetContentAsync(draft.Id, listed.Id, CancellationToken.None)))!;
        await using var stream = (await content.OpenAsync(CancellationToken.None))!;
        using var read = new MemoryStream();
        await stream.CopyToAsync(read);
        Assert.Equal(Pdf("upload"), read.ToArray());
    }

    [DatabaseFact]
    public async Task TheSameFileTwice_IsRefused_AndTheSecondCopyIsNotKept()
    {
        var draft = await CreateDraftAsync();
        Assert.Equal(AttachmentOutcome.Saved, (await UploadAsync(draft.Id, Pdf("twice"), StandardDocumentTypes.OtherCode)).Outcome);
        var stored = Files.Keys.Count;

        var again = await UploadAsync(draft.Id, Pdf("twice"), StandardDocumentTypes.ValidIdPassportCode);

        Assert.Equal(AttachmentErrorCodes.FileDuplicate, again.Code);
        Assert.Equal(stored, Files.Keys.Count);
    }

    [DatabaseFact]
    public async Task ParallelUploads_NeverPassTheLimitOfTen()
    {
        var draft = await CreateDraftAsync();
        for (var i = 0; i < AttachmentRules.MaxFilesPerRequest - 2; i++)
        {
            Assert.Equal(AttachmentOutcome.Saved, (await UploadAsync(draft.Id, Pdf($"serial-{i}"), StandardDocumentTypes.OtherCode)).Outcome);
        }

        // Six at once for the last two places: the row lock lets exactly two in.
        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => UploadAsync(draft.Id, Pdf($"parallel-{i}"), StandardDocumentTypes.OtherCode)));

        Assert.Equal(2, results.Count(r => r.Outcome == AttachmentOutcome.Saved));
        Assert.All(results.Where(r => r.Outcome != AttachmentOutcome.Saved), r => Assert.Equal(AttachmentErrorCodes.TooManyFiles, r.Code));
        Assert.Equal(10L, await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "MedicalRequestAttachments" WHERE "MedicalRequestId" = {draft.Id} AND "DeletedAt" IS NULL"""));
    }

    [DatabaseFact]
    public async Task AChange_UsesTheAttachmentsOwnVersion()
    {
        var draft = await CreateDraftAsync();
        var uploaded = (await UploadAsync(draft.Id, Pdf("change"), StandardDocumentTypes.OtherCode)).Attachment!;
        var passport = await TypeIdAsync(StandardDocumentTypes.ValidIdPassportCode);
        var requestVersion = await RequestVersionAsync(draft.Id);

        var changed = await WithAttachmentsAsync(a => a.UpdateAsync(
            draft.Id, uploaded.Id, new AttachmentChangeInput(uploaded.Version, passport, false), CancellationToken.None));

        Assert.Equal(AttachmentOutcome.Saved, changed.Outcome);
        Assert.Equal((StandardDocumentTypes.ValidIdPassportCode, false), (changed.Attachment!.DocumentType.Code, changed.Attachment.IncludeInRequest));
        Assert.NotEqual(uploaded.Version, changed.Attachment.Version);
        Assert.Equal(requestVersion, await RequestVersionAsync(draft.Id));

        var stale = await WithAttachmentsAsync(a => a.UpdateAsync(
            draft.Id, uploaded.Id, new AttachmentChangeInput(uploaded.Version, null, true), CancellationToken.None));
        Assert.Equal(AttachmentOutcome.StaleVersion, stale.Outcome);
    }

    [DatabaseFact]
    public async Task ADelete_IsSoft_AndTheAttachmentIsNeverServedAgain()
    {
        var draft = await CreateDraftAsync();
        var uploaded = (await UploadAsync(draft.Id, Pdf("delete"), StandardDocumentTypes.OtherCode)).Attachment!;
        var requestVersion = await RequestVersionAsync(draft.Id);

        Assert.Equal(AttachmentDeleteOutcome.Deleted, await WithAttachmentsAsync(a => a.DeleteAsync(draft.Id, uploaded.Id, CancellationToken.None)));
        Assert.Equal(AttachmentDeleteOutcome.Deleted, await WithAttachmentsAsync(a => a.DeleteAsync(draft.Id, uploaded.Id, CancellationToken.None)));

        Assert.Equal(requestVersion, await RequestVersionAsync(draft.Id));
        Assert.Equal(database.DemoUserId, await database.ScalarAsync<int>(
            $"""SELECT "DeletedBy" FROM "MedicalRequestAttachments" WHERE "Id" = {uploaded.Id} AND "DeletedAt" IS NOT NULL"""));
        Assert.Empty((await WithAttachmentsAsync(a => a.ListAsync(draft.Id, CancellationToken.None)))!);
        Assert.Null(await WithAttachmentsAsync(a => a.GetContentAsync(draft.Id, uploaded.Id, CancellationToken.None)));

        // The same file can be attached again once the first copy is deleted.
        Assert.Equal(AttachmentOutcome.Saved, (await UploadAsync(draft.Id, Pdf("delete"), StandardDocumentTypes.OtherCode)).Outcome);
    }

    [DatabaseFact]
    public async Task AnotherUsersDraft_IsNotFound()
    {
        var draft = await CreateDraftAsync();
        var uploaded = (await UploadAsync(draft.Id, Pdf("owner"), StandardDocumentTypes.OtherCode)).Attachment!;

        Assert.Equal(AttachmentOutcome.NotFound, (await UploadAsync(draft.Id, Pdf("intruder"), StandardDocumentTypes.OtherCode, otherUserId)).Outcome);
        Assert.Null(await WithAttachmentsAsync(a => a.ListAsync(draft.Id, CancellationToken.None), otherUserId));
        Assert.Null(await WithAttachmentsAsync(a => a.GetContentAsync(draft.Id, uploaded.Id, CancellationToken.None), otherUserId));
        Assert.Equal(AttachmentDeleteOutcome.NotFound, await WithAttachmentsAsync(a => a.DeleteAsync(draft.Id, uploaded.Id, CancellationToken.None), otherUserId));
        Assert.Equal(AttachmentOutcome.NotFound, (await WithAttachmentsAsync(
            a => a.UpdateAsync(draft.Id, uploaded.Id, new AttachmentChangeInput(uploaded.Version, null, false), CancellationToken.None), otherUserId)).Outcome);
    }

    [DatabaseFact]
    public async Task TheChangeHistory_NeverHoldsTheFileNameOrStorageKey()
    {
        var draft = await CreateDraftAsync();
        var uploaded = (await UploadAsync(draft.Id, Pdf("history"), StandardDocumentTypes.OtherCode)).Attachment!;
        await WithAttachmentsAsync(a => a.UpdateAsync(draft.Id, uploaded.Id, new AttachmentChangeInput(uploaded.Version, null, false), CancellationToken.None));
        await WithAttachmentsAsync(a => a.DeleteAsync(draft.Id, uploaded.Id, CancellationToken.None));
        var key = await database.ScalarAsync<string>($"""SELECT "StorageKey" FROM "MedicalRequestAttachments" WHERE "Id" = {uploaded.Id}""");

        var history = await database.ScalarAsync<string>($"""
            SELECT string_agg("Action" || ' ' || coalesce("Changes"::text, ''), ' | ' ORDER BY "Id")
            FROM "AuditLogs" WHERE "EntityType" = 'MedicalRequestAttachments' AND "EntityId" = {uploaded.Id}
            """);
        Assert.Contains("IncludeInRequest", history);
        Assert.Contains("DeletedAt", history);
        Assert.DoesNotContain("Scan of crew document", history);
        Assert.DoesNotContain(key, history);
    }

    [DatabaseFact]
    public async Task RequiredDocuments_AndReadiness_FollowTheIncludedAttachments()
    {
        var draft = await CreateDraftAsync();
        // The four Required types (D1: the Optional and Conditional ones don't count), the passport not included.
        string[] required =
        [
            StandardDocumentTypes.RequestFormPemeCode, StandardDocumentTypes.InitialRequirementsChecklistCode,
            StandardDocumentTypes.CrewInformationSheetCode, StandardDocumentTypes.ValidIdPassportCode,
        ];
        foreach (var code in required)
        {
            await UploadAsync(draft.Id, Pdf(code), code, include: code == StandardDocumentTypes.ValidIdPassportCode ? "false" : "true");
        }

        var documents = (await WithAttachmentsAsync(a => a.GetRequiredDocumentsAsync(draft.Id, CancellationToken.None)))!;
        Assert.Equal((3, 4), (documents.AttachedCount, documents.RequiredCount));
        Assert.Equal([StandardDocumentTypes.ValidIdPassportCode], documents.Missing.Select(t => t.Code));

        // No clinic chosen yet: Step 3's rules fail, and the unincluded passport leaves one document missing.
        await using var scope = Demo();
        var readiness = (await scope.ServiceProvider.GetRequiredService<ISubmissionReadiness>().CheckAsync(draft.Id, CancellationToken.None))!;
        Assert.Equal(
            [ReadinessRuleKeys.ClinicSchedule, ReadinessRuleKeys.ClinicActive, ReadinessRuleKeys.RequiredDocuments, ReadinessRuleKeys.SlotAvailable],
            readiness.Failed.Select(r => r.Key));
    }

    [DatabaseFact]
    public async Task TheDraftView_CarriesStep4_AndTheEmployeeNumber()
    {
        var draft = await CreateDraftAsync();
        await UploadAsync(draft.Id, Pdf("view"), StandardDocumentTypes.ValidIdPassportCode);
        await using var scope = Demo();

        var view = (await scope.ServiceProvider.GetRequiredService<IReviewDrafts>().GetAsync(draft.Id, CancellationToken.None))!;
        var stored = (await scope.ServiceProvider.GetRequiredService<IMedicalRequestDrafts>().GetAsync(draft.Id, CancellationToken.None))!;

        Assert.Equal(StandardDocumentTypes.ValidIdPassportCode, Assert.Single(view.Attachments).DocumentType.Code);
        Assert.Equal((1, 4), (view.RequiredDocuments.AttachedCount, view.RequiredDocuments.RequiredCount));
        Assert.False(view.ReviewAttachComplete);
        Assert.Equal(
            await database.ScalarAsync<string>($"""SELECT "EmployeeNumber" FROM "CrewMembers" WHERE "Id" = {crewMemberId}"""),
            stored.CrewMember.EmployeeNumber);
        await using var other = Demo(otherUserId);
        Assert.Null(await other.ServiceProvider.GetRequiredService<IReviewDrafts>().GetAsync(draft.Id, CancellationToken.None));
    }

    [DatabaseFact]
    public async Task TheReviewSavesTheRemarks_WithTheRequestsVersion()
    {
        var draft = await CreateDraftAsync();
        await using var scope = Demo();
        var review = scope.ServiceProvider.GetRequiredService<IReviewDrafts>();

        var saved = await review.UpdateAsync(draft.Id, new ReviewInput(draft.Version, "draft", "  Results to the crewing office.  "), CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.Saved, saved.Result.Outcome);
        Assert.NotEqual(draft.Version, saved.Result.Saved!.Version);
        Assert.Equal("Results to the crewing office.", await database.ScalarAsync<string>($"""SELECT "Remarks" FROM "MedicalRequests" WHERE "Id" = {draft.Id}"""));
        Assert.Equal(DraftSaveOutcome.StaleVersion,
            (await review.UpdateAsync(draft.Id, new ReviewInput(draft.Version, "draft", "Again"), CancellationToken.None)).Result.Outcome);
    }

    // The migration.

    [DatabaseFact]
    public async Task TheIdempotentScript_GivesExistingClientsTheDocumentTypes_AndRunsTwice()
    {
        var name = $"{database.DatabaseName}_step4";
        var server = TestDatabase.ServerConnectionString!;
        await TestDatabase.TryExecuteAsync(server, $"""CREATE DATABASE "{name}";""");
        var fresh = new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString;
        try
        {
            string upToInitial, all;
            await using (var owner = TestDatabase.Services(fresh))
            await using (var scope = owner.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
                var migrator = db.GetService<IMigrator>();
                upToInitial = migrator.GenerateScript(toMigration: db.Database.GetMigrations().First(), options: MigrationsSqlGenerationOptions.Idempotent);
                all = migrator.GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
            }

            // A client from before Step 4 (and before Steps 1 to 3): it gets the PEME purpose, service and package
            // from the earlier migrations, then the document types from this one.
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, upToInitial));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh,
                """INSERT INTO "Clients" ("Code", "Name", "TimeZoneId", "IsActive", "CreatedAt") VALUES ('OLDCO', 'Old Co', 'Asia/Manila', TRUE, now());"""));

            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, all));
            Assert.Null(await TestDatabase.TryExecuteAsync(fresh, all));

            // Five from Step 4, Appointment Confirmation from ClinicSchedulingData, five clinical reports from
            // MedicalExaminationData, the clearance certificate from ResultsClearanceData and the Fit-to-Work Assessment from
            // FitToWorkFinalData, and the PEME request form and requirements checklist from DocumentVerificationData.
            Assert.Equal(15L, await database.ScalarAsync<long>("""SELECT count(*) FROM "DocumentTypes" """, fresh));

            // DocumentVerificationData moved the old standard list (four, all Required) to the new one, once.
            Assert.Equal(
                "REQUEST_FORM_PEME:Required,INITIAL_REQUIREMENTS_CHECKLIST:Required,CREW_INFO_SHEET:Required,"
                + "PREVIOUS_MEDICAL_RECORD:Optional,VALID_ID_PASSPORT:Required,VACCINATION_RECORD:Conditional",
                await database.ScalarAsync<string>("""
                    SELECT string_agg(t."Code" || ':' || r."Level", ',' ORDER BY t."SortOrder")
                    FROM "PackageRequiredDocumentTypes" r JOIN "DocumentTypes" t ON t."Id" = r."DocumentTypeId"
                    """, fresh));
            Assert.Equal(
                DocumentVerificationData.PanamaFlagCondition,
                await database.ScalarAsync<string>("""SELECT "Condition" FROM "PackageRequiredDocumentTypes" WHERE "Level" = 'Conditional'""", fresh));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await TestDatabase.TryExecuteAsync(server, $"""DROP DATABASE IF EXISTS "{name}" WITH (FORCE);""");
        }
    }
}
