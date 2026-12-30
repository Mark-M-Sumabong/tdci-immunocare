using System.Security.Cryptography;
using System.Text;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Notes &amp; Communication, Module 7 (medical-request-audit-communication.md, B1 to B9): the communication tables and stores
/// on a real PostgreSQL as the API's runtime account. A conversation end to end, recorded messages, clinical threads,
/// idempotent retries, what the change history and journal keep (never a body), the append-only revisions, and the
/// migration going down and up again on a populated database through the idempotent script, twice.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class CommunicationTests(TestDatabase database) : IAsyncLifetime
{
    private const string InsufficientPrivilege = "42501";

    /// <summary>A word that appears only in message bodies and note text, to look for where it must never be.</summary>
    private const string Secret = "Zephyrine";

    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");

    private static readonly string[] CommunicationTables =
    [
        "ClinicContacts", "CommunicationThreads", "CommunicationParticipants", "CommunicationMessages", "CommunicationMessageRevisions",
        "CommunicationMessageAttachments", "CommunicationMentions", "CommunicationNoteItems", "CommunicationReads", "InAppNotifications",
    ];

    private readonly GrantedPermissions granted = new();
    private ServiceProvider services = null!;
    private int crewMemberId;
    private int pemePurposeId;
    private int unitId;
    private int pemeServiceId;
    private int pemePackageId;
    private int healthFirstId;
    private int colleagueId;
    private int crewingOfficerId;

    public async Task InitializeAsync()
    {
        services = TestDatabase.Services(database.RuntimeConnectionString, s => s.AddSingleton<ICurrentPermissions>(granted));
        var demo = database.DemoClientId;
        crewMemberId = await database.ScalarAsync<int>($"""SELECT min("Id") FROM "CrewMembers" WHERE "ClientId" = {demo} AND "IsActive" """);
        pemePurposeId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalRequestPurposes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        unitId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "RequestingUnits" WHERE "ClientId" = {demo} AND "Code" = 'HR-MANNING'""");
        pemeServiceId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "MedicalServiceTypes" WHERE "ClientId" = {demo} AND "Code" = 'PEME'""");
        pemePackageId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "MedicalPackages" WHERE "ClientId" = {demo} AND "Code" = '{StandardServiceCoverage.SeafarerPemePackageCode}'""");
        healthFirstId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "Clinics" WHERE "ClientId" = {demo} AND "Name" = 'HealthFirst Medical Center'""");
        colleagueId = await UserAsync(SystemRoles.Administrator);
        crewingOfficerId = await UserAsync(SystemRoles.CrewingOfficer);

        // E7: the sample clinics' contacts.
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IDemoClinicSeeder>().SeedAsync(CancellationToken.None);
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    private async Task<int> UserAsync(string role)
    {
        await using var owner = TestDatabase.Services(database.OwnerConnectionString);
        await using var scope = owner.CreateAsyncScope();
        var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
            new NewUser("DEMO", $"comms.{role.ToLowerInvariant()}.{Guid.NewGuid():N}@demo.example", $"Comms {role}",
                Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), role),
            CancellationToken.None);
        return created.UserId ?? throw new InvalidOperationException($"User not created: {created.Outcome}.");
    }

    private AsyncServiceScope Demo(int? userId = null) => TestDatabase.Request(services, database.DemoClientId, userId ?? database.DemoUserId);

    private ICommunicationCommands Commands(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<ICommunicationCommands>();

    private ICommunicationQueries Queries(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<ICommunicationQueries>();

    private static DateOnly ManilaToday() => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Manila).DateTime);

    /// <summary>A Tuesday far from the days the other tests book, avoiding HealthFirst's holiday closures.</summary>
    private static DateOnly Tuesday(int weeks)
    {
        var date = ManilaToday().AddDays(7 * (340 + weeks));
        while (date.DayOfWeek != DayOfWeek.Tuesday)
        {
            date = date.AddDays(1);
        }

        return (date.Month, date.Day) is (12, 25) or (12, 30) or (1, 1) ? date.AddDays(7) : date;
    }

    private static byte[] Pdf(string marker) =>
        Encoding.ASCII.GetBytes($"%PDF-1.7\n1 0 obj << /Type /Catalog /Marker ({marker}) >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    /// <summary>A submitted request of the demo user (PEME at HealthFirst, the required documents).</summary>
    private async Task<int> SubmittedRequestAsync(DateOnly day, string time)
    {
        granted.Set(Permissions.All.Select(p => p.Code));
        await using var scope = Demo();
        var provider = scope.ServiceProvider;
        var created = await provider.GetRequiredService<IMedicalRequestDrafts>().CreateAsync(
            new MedicalRequestDraftInput("MedicalService", null, crewMemberId, pemePurposeId, null, "Urgent", unitId, ManilaToday().AddDays(2600), null),
            CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, created.Outcome);
        var coverage = await provider.GetRequiredService<IServiceCoverageDrafts>().UpdateAsync(
            created.Saved!.Id,
            new ServiceCoverageInput(created.Saved.Version, "advance", [pemeServiceId], null, pemePackageId, "CompanyCovered", null),
            CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, coverage.Outcome);
        var schedule = await provider.GetRequiredService<IClinicScheduleDrafts>().UpdateAsync(
            created.Saved.Id, new ClinicScheduleInput(coverage.Saved!.Version, "advance", healthFirstId, day, time, null), CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, schedule.Result.Outcome);

        string[] required =
        [
            StandardDocumentTypes.CrewInformationSheetCode, StandardDocumentTypes.PreviousMedicalRecordCode,
            StandardDocumentTypes.ValidIdPassportCode, StandardDocumentTypes.VaccinationRecordCode,
            StandardDocumentTypes.RequestFormPemeCode, StandardDocumentTypes.InitialRequirementsChecklistCode,
        ];
        foreach (var code in required)
        {
            var typeId = await database.ScalarAsync<int>(
                $"""SELECT "Id" FROM "DocumentTypes" WHERE "ClientId" = {database.DemoClientId} AND "Code" = '{code}'""");
            var uploaded = await provider.GetRequiredService<IMedicalRequestAttachments>().UploadAsync(
                created.Saved.Id,
                new AttachmentUploadInput(new MemoryStream(Pdf($"{code}-{Guid.NewGuid():N}")), $"{code}.pdf", typeId.ToString(), null),
                CancellationToken.None);
            Assert.Equal(AttachmentOutcome.Saved, uploaded.Outcome);
        }

        var result = await provider.GetRequiredService<ISubmitMedicalRequests>()
            .SubmitAsync(created.Saved.Id, new SubmitInput(schedule.Result.Saved!.Version, true, "Another test request"), Guid.NewGuid().ToString(), CancellationToken.None);
        Assert.Equal(SubmitOutcome.Submitted, result.Outcome);
        return created.Saved.Id;
    }

    private Task<int> ContactIdAsync(string name) =>
        database.ScalarAsync<int>($"""SELECT "Id" FROM "ClinicContacts" WHERE "ClientId" = {database.DemoClientId} AND "Name" = '{name}'""");

    private Task<long> CountAsync(string sql) => database.ScalarAsync<long>(sql);

    // ---- A conversation, end to end ----

    [DatabaseFact]
    public async Task AConversation_IsStoredAndRead_OnTheRuntimeAccount_WithoutTheBodyInAnyLogOrPayload()
    {
        var id = await SubmittedRequestAsync(Tuesday(1), "09:00");
        granted.Set(Permissions.All.Select(p => p.Code));

        // Start a team thread with the colleague, mentioning them and a Crewing Officer (who can't open this request).
        int threadId, firstId;
        await using (var scope = Demo())
        {
            var created = await Commands(scope).CreateThreadAsync(
                id,
                new CreateThreadInput("Schedule", "InternalTeam", null, [colleagueId], null,
                    $"**{Secret}** please check, @[Colleague](user:{colleagueId}) and @[Officer](user:{crewingOfficerId})"),
                Guid.NewGuid().ToString(), CancellationToken.None);
            Assert.Equal(CommunicationOutcome.Done, created.Outcome);
            threadId = created.Value!.ThreadId!.Value;
            firstId = created.Value.MessageId!.Value;
        }

        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "CommunicationMentions" WHERE "MessageId" = {firstId}"""));
        Assert.Equal(colleagueId, await database.ScalarAsync<int>($"""SELECT "UserId" FROM "InAppNotifications" WHERE "MessageId" = {firstId}"""));

        // The colleague sees one unread message, and the body parsed (bold, a mention, the officer as plain text).
        await using (var scope = Demo(colleagueId))
        {
            var threads = (await Queries(scope).ThreadsAsync(id, null, CancellationToken.None))!.Value!;
            var thread = Assert.Single(threads.Items);
            Assert.Equal((threadId, 1, 1), (thread.Id, thread.Unread, threads.Unread.InternalTeam));
            Assert.Equal(2, thread.Participants.Count);

            var page = (await Queries(scope).MessagesAsync(threadId, null, null, null, CancellationToken.None))!.Value!;
            var spans = Assert.Single(Assert.Single(page.Items).Body!.Blocks).Spans!;
            Assert.Contains(spans, s => s.Type == "bold");
            Assert.Contains(spans, s => s.Type == "mention" && s.UserId == colleagueId);
            Assert.DoesNotContain(spans, s => s.Type == "mention" && s.UserId == crewingOfficerId);

            // Marking read twice in a visit: one journal row.
            Assert.Equal(CommunicationOutcome.Done, (await Commands(scope).MarkThreadReadAsync(threadId, firstId, CancellationToken.None)).Outcome);
            Assert.Equal(CommunicationOutcome.Done, (await Commands(scope).MarkThreadReadAsync(threadId, firstId, CancellationToken.None)).Outcome);
            Assert.Equal(0, Assert.Single((await Queries(scope).ThreadsAsync(id, null, CancellationToken.None))!.Value!.Items).Unread);
        }

        Assert.Equal(1L, await CountAsync(
            $"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" = '{RequestEventCodes.ThreadRead}' AND "ActorUserId" = {colleagueId}"""));

        // Edit (a revision is kept), then retract (the body stays stored, reads no longer return it).
        await using (var scope = Demo())
        {
            var version = (uint)await database.ScalarAsync<long>($"""SELECT xmin::text::bigint FROM "CommunicationMessages" WHERE "Id" = {firstId}""");
            var edited = await Commands(scope).EditMessageAsync(firstId, new EditMessageInput($"{Secret} edited", version), CancellationToken.None);
            Assert.Equal(CommunicationOutcome.Done, edited.Outcome);
            var stale = await Commands(scope).EditMessageAsync(firstId, new EditMessageInput($"{Secret} again", version), CancellationToken.None);
            Assert.Equal((CommunicationOutcome.Conflict, CommunicationCodes.Stale), (stale.Outcome, stale.Code));
            // A note item from the message keeps its thread.
            var note = await Commands(scope).CreateNoteItemAsync(
                id, new NoteItemInput("Action", $"Follow up {Secret}", firstId, colleagueId, ManilaToday().AddDays(3)), Guid.NewGuid().ToString(), CancellationToken.None);
            Assert.Equal(CommunicationOutcome.Done, note.Outcome);
            var items = (await Queries(scope).NoteItemsAsync(id, null, CancellationToken.None))!.Value!;
            Assert.Equal((firstId, (int?)threadId, 1), (Assert.Single(items.Items).SourceMessageId, items.Items[0].SourceThreadId, items.Counts.Action));

            // A retracted message can't become one.
            Assert.Equal(CommunicationOutcome.Done,
                (await Commands(scope).RetractMessageAsync(firstId, new VersionInput(edited.Value!.Version), CancellationToken.None)).Outcome);
            Assert.Equal(CommunicationOutcome.Invalid, (await Commands(scope).CreateNoteItemAsync(
                id, new NoteItemInput("KeyNote", "Too late", firstId, null, null), Guid.NewGuid().ToString(), CancellationToken.None)).Outcome);

            // Broadcast: an ids-only outbox row, and a notification for the colleague.
            var broadcast = await Commands(scope).BroadcastAsync(id, new OutgoingInput($"Team: {Secret} update"), Guid.NewGuid().ToString(), CancellationToken.None);
            Assert.Equal(CommunicationOutcome.Done, broadcast.Outcome);
            var page = (await Queries(scope).MessagesAsync(broadcast.Value!.ThreadId!.Value, null, null, null, CancellationToken.None))!.Value!;
            Assert.Equal("Notified", page.Items[^1].Delivery);

            var retracted = (await Queries(scope).MessagesAsync(threadId, null, null, null, CancellationToken.None))!.Value!.Items[0];
            Assert.True(retracted.Retracted);
            Assert.Null(retracted.Body);
        }

        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "CommunicationMessageRevisions" WHERE "MessageId" = {firstId} AND "Body" LIKE '**{Secret}**%'"""));
        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "CommunicationMessages" WHERE "Id" = {firstId} AND "RetractedAt" IS NOT NULL AND "Body" = '{Secret} edited'"""));
        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "OutboxMessages" WHERE "Type" = 'TeamBroadcast' AND "Payload"::jsonb ->> 'requestId' = '{id}'"""));
        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "InAppNotifications" WHERE "Kind" = 'Broadcast' AND "UserId" = {colleagueId} AND "MedicalRequestId" = {id}"""));

        // Never the text: not in the change history (masked), the journal or any outbox payload.
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "AuditLogs" WHERE "Changes"::text LIKE '%{Secret}%'"""));
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "Parameters"::text LIKE '%{Secret}%' OR "SearchText" LIKE '%{Secret}%'"""));
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "OutboxMessages" WHERE "Payload"::text LIKE '%{Secret}%'"""));
        Assert.True(await CountAsync(
            $"""SELECT count(*) FROM "AuditLogs" WHERE "EntityType" = 'CommunicationMessages' AND "Changes" -> 'Body' ->> 'new' = '(changed)'""") >= 3);

        // Every command left its journal row.
        var codes = await database.ScalarAsync<string>(
            $"""SELECT string_agg(DISTINCT "ActionCode", ',' ORDER BY "ActionCode") FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "Category" = 'Communication'""");
        Assert.Equal(
            new[]
            {
                RequestEventCodes.MessageEdited, RequestEventCodes.MessagePosted, RequestEventCodes.MessageRetracted, RequestEventCodes.NoteItemCreated,
                RequestEventCodes.TeamBroadcast, RequestEventCodes.ThreadCreated, RequestEventCodes.ThreadRead,
            }.Order(StringComparer.Ordinal),
            codes.Split(','));
    }

    [DatabaseFact]
    public async Task ARetry_WithTheSameKey_ReturnsTheFirstResult_AndStoresOnce()
    {
        var id = await SubmittedRequestAsync(Tuesday(2), "09:00");
        var key = Guid.NewGuid().ToString();
        await using var scope = Demo();
        var input = new CreateThreadInput("Retry", "InternalTeam", null, [], null, "Once");

        var first = await Commands(scope).CreateThreadAsync(id, input, key, CancellationToken.None);
        var second = await Commands(scope).CreateThreadAsync(id, input, key, CancellationToken.None);

        Assert.Equal((CommunicationOutcome.Done, CommunicationOutcome.Replayed), (first.Outcome, second.Outcome));
        Assert.Equal(first.Value!.ThreadId, second.Value!.ThreadId);
        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "CommunicationThreads" WHERE "MedicalRequestId" = {id}"""));
    }

    // ---- Recorded messages and contacts ----

    [DatabaseFact]
    public async Task AMessageFromTheClinic_IsRecordedForItsContact_ByTheUserWhoTookIt()
    {
        var id = await SubmittedRequestAsync(Tuesday(3), "09:00");
        var maria = await ContactIdAsync("Maria Santos");
        var otherClinics = await ContactIdAsync("Ana Villanueva");
        await using var scope = Demo();

        var created = await Commands(scope).CreateThreadAsync(
            id, new CreateThreadInput("Clinic schedule", "Clinic", null, [], [new ContactInput("ClinicContact", maria)], "Can we move the slot?"),
            Guid.NewGuid().ToString(), CancellationToken.None);
        Assert.Equal(CommunicationOutcome.Done, created.Outcome);
        var threadId = created.Value!.ThreadId!.Value;

        var received = DateTimeOffset.UtcNow.AddMinutes(-20);
        var recorded = await Commands(scope).PostMessageAsync(
            threadId, new PostMessageInput("Yes, 10:00 works.", null, new RecordedInput("ClinicContact", maria, "Phone", received)),
            Guid.NewGuid().ToString(), CancellationToken.None);
        Assert.Equal(CommunicationOutcome.Done, recorded.Outcome);

        // Another clinic's contact, and a draft-stage file, are refused.
        var wrongContact = await Commands(scope).PostMessageAsync(
            threadId, new PostMessageInput("x", null, new RecordedInput("ClinicContact", otherClinics, "Phone", received)), Guid.NewGuid().ToString(), CancellationToken.None);
        Assert.Equal(CommunicationOutcome.Invalid, wrongContact.Outcome);
        var draftFile = await database.ScalarAsync<int>($"""SELECT min("Id") FROM "MedicalRequestAttachments" WHERE "MedicalRequestId" = {id}""");
        var wrongFile = await Commands(scope).PostMessageAsync(threadId, new PostMessageInput("See file", [draftFile], null), Guid.NewGuid().ToString(), CancellationToken.None);
        Assert.Equal(CommunicationOutcome.Invalid, wrongFile.Outcome);

        var message = (await Queries(scope).MessagesAsync(threadId, null, null, null, CancellationToken.None))!.Value!.Items[^1];
        Assert.Equal(("Maria Santos", "Clinic Coordinator"), (message.Author.Name, message.Author.Detail));
        Assert.Equal(database.DemoUserId, message.RecordedBy!.UserId);
        Assert.Equal("Phone", message.Source);
        Assert.Equal(received.ToUnixTimeSeconds(), message.ReceivedAt!.Value.ToUnixTimeSeconds());

        var journal = await database.ScalarAsync<string>($"""
            SELECT "OnBehalfOfKind" || ':' || "OnBehalfOfId" || ':' || "Source" || ':' || "ActorUserId" FROM "MedicalRequestEvents"
            WHERE "MedicalRequestId" = {id} AND "ActionCode" = '{RequestEventCodes.MessageRecorded}'
            """);
        Assert.Equal($"ClinicContact:{maria}:Phone:{database.DemoUserId}", journal);
    }

    // ---- Clinical threads ----

    [DatabaseFact]
    public async Task AClinicalThread_IsAbsentForAViewerWithoutClinicalAccess()
    {
        var id = await SubmittedRequestAsync(Tuesday(4), "09:00");
        int clinicalId;
        await using (var scope = Demo())
        {
            clinicalId = (await Commands(scope).CreateThreadAsync(
                id, new CreateThreadInput("Lab follow-up", "InternalTeam", "Clinical", [], null, "Results pending"), Guid.NewGuid().ToString(), CancellationToken.None)).Value!.ThreadId!.Value;
            await Commands(scope).CreateThreadAsync(
                id, new CreateThreadInput("Logistics", "InternalTeam", null, [], null, "Transport booked"), Guid.NewGuid().ToString(), CancellationToken.None);
        }

        granted.Set(Permissions.All.Select(p => p.Code).Where(p => p != Permissions.MedicalRequestsViewClinicalDocuments));
        await using (var scope = Demo())
        {
            var threads = (await Queries(scope).ThreadsAsync(id, null, CancellationToken.None))!.Value!;
            Assert.Equal("Logistics", Assert.Single(threads.Items).Subject);
            Assert.Null(await Queries(scope).MessagesAsync(clinicalId, null, null, null, CancellationToken.None));
        }
    }

    // ---- Message files (Module 8) ----

    private Task<int> DocumentTypeIdAsync(string code) =>
        database.ScalarAsync<int>($"""SELECT "Id" FROM "DocumentTypes" WHERE "ClientId" = {database.DemoClientId} AND "Code" = '{code}'""");

    private async Task<MessageFileUploaded> UploadMessageFileAsync(AsyncServiceScope scope, int requestId, string typeCode)
    {
        var uploaded = await scope.ServiceProvider.GetRequiredService<ICommunicationFiles>().UploadAsync(
            requestId,
            new MessageFileUploadInput(new MemoryStream(Pdf($"message-{Guid.NewGuid():N}")), "clinic-reply.pdf", (await DocumentTypeIdAsync(typeCode)).ToString()),
            CancellationToken.None);
        Assert.Equal(MessageFileOutcome.Uploaded, uploaded.Outcome);
        return uploaded.File!;
    }

    [DatabaseFact]
    public async Task AMessageFile_StaysOutOfTheOtherTabsAndTheJournal_AndIsServedOnlyThroughItsMessage()
    {
        var id = await SubmittedRequestAsync(Tuesday(8), "09:00");
        granted.Set(Permissions.All.Select(p => p.Code));
        var uploadsBefore = await CountAsync(
            $"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" = '{RequestEventCodes.DocumentUploaded}'""");
        var documentsBefore = await CountAsync($"""SELECT count(*) FROM "MedicalRequestAttachments" WHERE "MedicalRequestId" = {id} AND "Stage" <> 'communication'""");

        int threadId, messageId;
        MessageFileUploaded file;
        await using (var scope = Demo())
        {
            file = await UploadMessageFileAsync(scope, id, StandardDocumentTypes.ValidIdPassportCode);
            threadId = (await Commands(scope).CreateThreadAsync(
                id, new CreateThreadInput("Clinic reply", "InternalTeam", null, [colleagueId], null, "Their reply is attached"),
                Guid.NewGuid().ToString(), CancellationToken.None)).Value!.ThreadId!.Value;

            // Not served before a message carries it.
            var firstMessage = (await Queries(scope).MessagesAsync(threadId, null, null, null, CancellationToken.None))!.Value!.Items[0].Id;
            Assert.Null(await scope.ServiceProvider.GetRequiredService<ICommunicationFiles>().ContentAsync(firstMessage, file.Id, CancellationToken.None));
        }

        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestAttachments" WHERE "Id" = {file.Id} AND "Stage" = 'communication' AND NOT "IncludeInRequest" """));

        // Only its uploader can attach it.
        await using (var scope = Demo(colleagueId))
        {
            var theirs = await Commands(scope).PostMessageAsync(threadId, new PostMessageInput("Mine now", [file.Id], null), Guid.NewGuid().ToString(), CancellationToken.None);
            Assert.Equal(CommunicationOutcome.Invalid, theirs.Outcome);
        }

        await using (var scope = Demo())
        {
            var posted = await Commands(scope).PostMessageAsync(threadId, new PostMessageInput("Attached", [file.Id], null), Guid.NewGuid().ToString(), CancellationToken.None);
            Assert.Equal(CommunicationOutcome.Done, posted.Outcome);
            messageId = posted.Value!.MessageId!.Value;

            var read = (await scope.ServiceProvider.GetRequiredService<ICommunicationFiles>().ContentAsync(messageId, file.Id, CancellationToken.None))!.Value!;
            Assert.False(read.ClinicalRefused);
            await using var stream = (await read.Content!.OpenAsync(CancellationToken.None))!;
            Assert.StartsWith("%PDF", Encoding.ASCII.GetString(await ReadAllAsync(stream)));

            // The other tabs don't see it: the Documents tab, the included documents, a single included document.
            var provider = scope.ServiceProvider;
            Assert.DoesNotContain(await provider.GetRequiredService<IDocumentsTabStore>().DocumentsAsync(id, CancellationToken.None), d => d.Id == file.Id);
            var detail = provider.GetRequiredService<IRequestDetailStore>();
            Assert.DoesNotContain(await detail.IncludedAttachmentsAsync(id, CancellationToken.None), d => d.Id == file.Id);
            Assert.Null(await detail.IncludedAttachmentAsync(id, file.Id, CancellationToken.None));
            Assert.Equal(documentsBefore, (await provider.GetRequiredService<IDocumentsTabStore>().DocumentsAsync(id, CancellationToken.None)).Count);
        }

        // No "document uploaded" journal row: the message's own row records it.
        Assert.Equal(uploadsBefore, await CountAsync(
            $"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" = '{RequestEventCodes.DocumentUploaded}'"""));

        // A retracted message's files are no longer served.
        await using (var scope = Demo())
        {
            var version = (uint)await database.ScalarAsync<long>($"""SELECT xmin::text::bigint FROM "CommunicationMessages" WHERE "Id" = {messageId}""");
            Assert.Equal(CommunicationOutcome.Done, (await Commands(scope).RetractMessageAsync(messageId, new VersionInput(version), CancellationToken.None)).Outcome);
            Assert.Null(await scope.ServiceProvider.GetRequiredService<ICommunicationFiles>().ContentAsync(messageId, file.Id, CancellationToken.None));
        }
    }

    [DatabaseFact]
    public async Task AClinicalMessageFile_GoesOnlyInAClinicalThread_AndIsAbsentWithoutClinicalAccess()
    {
        var id = await SubmittedRequestAsync(Tuesday(9), "09:00");
        granted.Set(Permissions.All.Select(p => p.Code));
        int messageId;
        MessageFileUploaded file;
        await using (var scope = Demo())
        {
            file = await UploadMessageFileAsync(scope, id, StandardDocumentTypes.LaboratoryResultsCode);
            var standard = (await Commands(scope).CreateThreadAsync(
                id, new CreateThreadInput("Logistics", "InternalTeam", null, [], null, "Transport"), Guid.NewGuid().ToString(), CancellationToken.None)).Value!.ThreadId!.Value;
            var clinical = (await Commands(scope).CreateThreadAsync(
                id, new CreateThreadInput("Lab", "InternalTeam", "Clinical", [], null, "Results"), Guid.NewGuid().ToString(), CancellationToken.None)).Value!.ThreadId!.Value;

            Assert.Equal(CommunicationOutcome.Invalid, (await Commands(scope).PostMessageAsync(
                standard, new PostMessageInput("Lab file", [file.Id], null), Guid.NewGuid().ToString(), CancellationToken.None)).Outcome);
            var posted = await Commands(scope).PostMessageAsync(clinical, new PostMessageInput("Lab file", [file.Id], null), Guid.NewGuid().ToString(), CancellationToken.None);
            Assert.Equal(CommunicationOutcome.Done, posted.Outcome);
            messageId = posted.Value!.MessageId!.Value;
        }

        granted.Set(Permissions.All.Select(p => p.Code).Where(p => p != Permissions.MedicalRequestsViewClinicalDocuments));
        await using (var scope = Demo())
        {
            Assert.Null(await scope.ServiceProvider.GetRequiredService<ICommunicationFiles>().ContentAsync(messageId, file.Id, CancellationToken.None));

            // Nor can such a viewer upload a clinical type.
            var refused = await scope.ServiceProvider.GetRequiredService<ICommunicationFiles>().UploadAsync(
                id,
                new MessageFileUploadInput(new MemoryStream(Pdf($"lab-{Guid.NewGuid():N}")), "lab.pdf", (await DocumentTypeIdAsync(StandardDocumentTypes.LaboratoryResultsCode)).ToString()),
                CancellationToken.None);
            Assert.Equal((MessageFileOutcome.Invalid, AttachmentErrorCodes.DocumentType), (refused.Outcome, refused.Code));
        }
    }

    [DatabaseFact]
    public async Task ANotification_IsMarkedReadByItsUserOnce_ThePickerSearchesSafely_AndContactsAreNamed()
    {
        var id = await SubmittedRequestAsync(Tuesday(10), "09:00");
        granted.Set(Permissions.All.Select(p => p.Code));
        await using (var scope = Demo())
        {
            Assert.Equal(CommunicationOutcome.Done, (await Commands(scope).CreateThreadAsync(
                id, new CreateThreadInput("Ask", "InternalTeam", null, [colleagueId], null, $"@[Colleague](user:{colleagueId}) please check"),
                Guid.NewGuid().ToString(), CancellationToken.None)).Outcome);

            // The picker: the colleague (an administrator), never the viewer, nor the Crewing Officer, who can't open the request;
            // a LIKE wildcard is matched literally.
            var offered = (await Queries(scope).MentionableUsersAsync(id, null, null, "Comms", CancellationToken.None))!.Value!;
            Assert.Contains(offered, p => p.UserId == colleagueId);
            Assert.DoesNotContain(offered, p => p.UserId == database.DemoUserId || p.UserId == crewingOfficerId);
            Assert.Empty((await Queries(scope).MentionableUsersAsync(id, null, null, "%", CancellationToken.None))!.Value!);
        }

        int notificationId;
        await using (var scope = Demo(colleagueId))
        {
            notificationId = Assert.Single((await Queries(scope).NotificationsAsync(id, CancellationToken.None))!.Value!).Id;
            var first = await Commands(scope).MarkNotificationReadAsync(notificationId, CancellationToken.None);
            var again = await Commands(scope).MarkNotificationReadAsync(notificationId, CancellationToken.None);
            Assert.Equal((CommunicationOutcome.Done, CommunicationOutcome.Done), (first.Outcome, again.Outcome));
            Assert.Equal(first.Value!.ReadAt.ToUnixTimeMilliseconds(), again.Value!.ReadAt.ToUnixTimeMilliseconds());
            Assert.True(Assert.Single((await Queries(scope).NotificationsAsync(id, CancellationToken.None))!.Value!).Read);
        }

        await using (var scope = Demo())
        {
            Assert.Equal(CommunicationOutcome.NotFound, (await Commands(scope).MarkNotificationReadAsync(notificationId, CancellationToken.None)).Outcome);

            // "On behalf of": a clinic contact's and a crew member's names; an unknown one is left out.
            var maria = await ContactIdAsync("Maria Santos");
            var crewName = await database.ScalarAsync<string>($"""SELECT "GivenName" || ' ' || "FamilyName" FROM "CrewMembers" WHERE "Id" = {crewMemberId}""");
            var names = await scope.ServiceProvider.GetRequiredService<IRequestAuditStore>().ContactNamesAsync(
                [(ExternalContactKind.ClinicContact, maria), (ExternalContactKind.CrewMember, crewMemberId), (ExternalContactKind.ClinicContact, int.MaxValue)],
                CancellationToken.None);
            Assert.Equal(2, names.Count);
            Assert.Equal(("Maria Santos", crewName), (names[(ExternalContactKind.ClinicContact, maria)], names[(ExternalContactKind.CrewMember, crewMemberId)]));
        }
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream)
    {
        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        return copy.ToArray();
    }

    // ---- Schema ----

    [DatabaseFact]
    public async Task Revisions_AreAppendOnly_ForTheRuntimeAccount_AndEvenTheOwner()
    {
        var id = await SubmittedRequestAsync(Tuesday(7), "09:00");
        await using (var scope = Demo())
        {
            var created = await Commands(scope).CreateThreadAsync(
                id, new CreateThreadInput("Typo", "InternalTeam", null, [], null, "Frist"), Guid.NewGuid().ToString(), CancellationToken.None);
            var messageId = created.Value!.MessageId!.Value;
            var version = (uint)await database.ScalarAsync<long>($"""SELECT xmin::text::bigint FROM "CommunicationMessages" WHERE "Id" = {messageId}""");
            Assert.Equal(CommunicationOutcome.Done,
                (await Commands(scope).EditMessageAsync(messageId, new EditMessageInput("First", version), CancellationToken.None)).Outcome);
        }

        Assert.True(await CountAsync("""SELECT count(*) FROM "CommunicationMessageRevisions" """) > 0);
        foreach (var connection in new[] { database.RuntimeConnectionString, database.OwnerConnectionString })
        {
            Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(connection, """UPDATE "CommunicationMessageRevisions" SET "Body" = "Body" WHERE true"""));
            Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(connection, """DELETE FROM "CommunicationMessageRevisions" WHERE true"""));
        }
    }

    [DatabaseFact]
    public async Task TheMigration_GoesDownAndUpOnAPopulatedDatabase_TheScriptRunsTwice_AndKeepsExistingData()
    {
        await SubmittedRequestAsync(Tuesday(5), "09:00");
        const string existing = """
            SELECT (SELECT count(*) FROM "MedicalRequests") || ':' || (SELECT count(*) FROM "MedicalRequestAttachments") || ':'
                || (SELECT count(*) FROM "MedicalRequestEvents") || ':' || (SELECT count(*) FROM "Clinics")
            """;
        var before = await database.ScalarAsync<string>(existing);

        string all;
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ImmunoCareDbContext>();
            var migrator = db.GetService<IMigrator>();
            var migrations = db.Database.GetMigrations().ToList();
            var communication = migrations.FindIndex(m => m.EndsWith("_Communication", StringComparison.Ordinal));
            await migrator.MigrateAsync(migrations[communication - 1]);
            all = migrator.GenerateScript(options: MigrationsSqlGenerationOptions.Idempotent);
        }

        Assert.All(CommunicationTables, table => Assert.True(database.ScalarAsync<bool>($"""SELECT to_regclass('"{table}"') IS NULL""").Result));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, all));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, all));

        // The rights come back through --migrate's grant step, as in a deployment; the contacts through the demo seed.
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>().GrantRuntimeAccessAsync(database.RuntimeRole, CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<IDemoClinicSeeder>().SeedAsync(CancellationToken.None);
        }

        Assert.Equal(before, await database.ScalarAsync<string>(existing));
        Assert.All(CommunicationTables, table => Assert.True(database.ScalarAsync<bool>($"""SELECT to_regclass('"{table}"') IS NOT NULL""").Result));
        Assert.Equal(1L, await CountAsync("""SELECT count(*) FROM pg_trigger WHERE tgname = 'TR_CommunicationMessageRevisions_AppendOnly'"""));
        Assert.Equal(1L, await CountAsync("""SELECT count(*) FROM "__EFMigrationsHistory" WHERE "MigrationId" LIKE '%\_Communication'"""));

        // And the tables work again for the runtime account.
        var id = await SubmittedRequestAsync(Tuesday(6), "09:00");
        await using (var scope = Demo())
        {
            var created = await Commands(scope).CreateThreadAsync(
                id, new CreateThreadInput("After", "InternalTeam", null, [], null, "Works"), Guid.NewGuid().ToString(), CancellationToken.None);
            Assert.Equal(CommunicationOutcome.Done, created.Outcome);
        }
    }

    /// <summary>The viewer's permissions, changed per test (the API reads them from the access token).</summary>
    private sealed class GrantedPermissions : ICurrentPermissions
    {
        private HashSet<string> codes = [];

        public void Set(IEnumerable<string> permissions) => codes = [.. permissions];

        public bool Has(string permission) => codes.Contains(permission);
    }
}
