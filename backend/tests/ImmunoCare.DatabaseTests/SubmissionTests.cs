using System.Text;
using System.Text.RegularExpressions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Create Medical Request Step 5, Module 2: the submission transaction on a real PostgreSQL, as the API's runtime
/// account. The row lock, the slot lock and the counter are only real here: parallel submissions for the last place,
/// double clicks, nothing saved on refusal, the history's append-only rule, and the demo data's final numbers.
/// </summary>
[Collection(DatabaseCollection.Name)]
public sealed class SubmissionTests(TestDatabase database) : IAsyncLifetime
{
    private const string InsufficientPrivilege = "42501";

    private ServiceProvider services = null!;
    private int crewMemberId;
    private int pemePurposeId;
    private int unitId;
    private int pemeServiceId;
    private int pemePackageId;
    private int healthFirstId;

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
        healthFirstId = await database.ScalarAsync<int>(
            $"""SELECT "Id" FROM "Clinics" WHERE "ClientId" = {demo} AND "Name" = 'HealthFirst Medical Center'""");
    }

    public async Task DisposeAsync() => await services.DisposeAsync();

    private AsyncServiceScope Demo(int? userId = null) => TestDatabase.Request(services, database.DemoClientId, userId ?? database.DemoUserId);

    private static DateOnly ManilaToday() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);

    /// <summary>A Monday <paramref name="weeks"/> weeks after the first one a week ahead, avoiding HealthFirst's holiday closures.</summary>
    private static DateOnly Monday(int weeks)
    {
        var date = ManilaToday().AddDays(7);
        while (date.DayOfWeek != DayOfWeek.Monday)
        {
            date = date.AddDays(1);
        }

        date = date.AddDays(7 * weeks);
        return (date.Month, date.Day) is (12, 25) or (12, 30) or (1, 1) ? date.AddDays(7) : date;
    }

    private static byte[] Pdf(string marker) =>
        Encoding.ASCII.GetBytes($"%PDF-1.7\n1 0 obj << /Type /Catalog /Marker ({marker}) >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    /// <summary>
    /// A draft of the demo user that passes every readiness rule: PEME with the PEME package, company covered,
    /// HealthFirst at <paramref name="day"/> and <paramref name="time"/>, and the four required documents.
    /// </summary>
    private async Task<(int Id, uint Version)> ReadyDraftAsync(DateOnly day, string time, bool withDocuments = true)
    {
        await using var scope = Demo();
        var provider = scope.ServiceProvider;
        var created = await provider.GetRequiredService<IMedicalRequestDrafts>().CreateAsync(
            new MedicalRequestDraftInput("MedicalService", null, crewMemberId, pemePurposeId, null, "Standard", unitId, ManilaToday().AddDays(90), null),
            CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, created.Outcome);
        var coverage = await provider.GetRequiredService<IServiceCoverageDrafts>().UpdateAsync(
            created.Saved!.Id,
            new ServiceCoverageInput(created.Saved.Version, "advance", [pemeServiceId], null, pemePackageId, "CompanyCovered", null),
            CancellationToken.None);
        Assert.Equal(DraftSaveOutcome.Saved, coverage.Outcome);
        var schedule = await provider.GetRequiredService<IClinicScheduleDrafts>().UpdateAsync(
            created.Saved.Id, new ClinicScheduleInput(coverage.Saved!.Version, "advance", healthFirstId, day, time, true), CancellationToken.None);
        Assert.True(DraftSaveOutcome.Saved == schedule.Result.Outcome, string.Join("; ", schedule.Result.Errors?.SelectMany(e => e.Value) ?? []));

        if (withDocuments)
        {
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
                    new AttachmentUploadInput(new MemoryStream(Pdf($"{code}-{Guid.NewGuid():N}")), "Scan.pdf", typeId.ToString(), null),
                    CancellationToken.None);
                Assert.Equal(AttachmentOutcome.Saved, uploaded.Outcome);
            }
        }

        // Uploads don't change the request's version (13.7).
        return (created.Saved.Id, schedule.Result.Saved!.Version);
    }

    private async Task<SubmitResult> SubmitAsync(int draftId, uint version, string key, bool attested = true, int? userId = null, string? reason = "Another test request")
    {
        await using var scope = Demo(userId);
        return await scope.ServiceProvider.GetRequiredService<ISubmitMedicalRequests>()
            .SubmitAsync(draftId, new SubmitInput(version, attested, reason), key, CancellationToken.None);
    }

    private static string NewKey() => Guid.NewGuid().ToString();

    private Task<long> CounterAsync(int year) => database.ScalarAsync<long>($"""
        SELECT coalesce(max("LastNumber"), 0) FROM "RequestNumberCounters"
        WHERE "ClientId" = {database.DemoClientId} AND "Series" = 'IMC-REQ' AND "Year" = {year}
        """);

    /// <summary>Books <paramref name="count"/> of the demo client's submitted requests into a HealthFirst slot; returns them.</summary>
    private async Task<string> BookDemoRequestsAsync(DateOnly day, string time, int count)
    {
        var ids = new List<int>();
        await using (var connection = new Npgsql.NpgsqlConnection(database.OwnerConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new Npgsql.NpgsqlCommand($"""
                UPDATE "MedicalRequests" SET "ClinicId" = {healthFirstId}, "AppointmentDate" = '{day:yyyy-MM-dd}',
                    "AppointmentStartTime" = '{time}', "AppointmentTimeZoneId" = 'Asia/Manila'
                WHERE "Id" IN (
                    SELECT "Id" FROM "MedicalRequests"
                    WHERE "ClientId" = {database.DemoClientId} AND "Stage" = 'PendingApproval' AND "AppointmentDate" IS NULL AND "SubmittedBy" IS NULL
                    ORDER BY "Id" DESC LIMIT {count})
                RETURNING "Id"
                """, connection);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                ids.Add(reader.GetInt32(0));
            }
        }

        Assert.Equal(count, ids.Count);
        return string.Join(", ", ids);
    }

    private Task UnbookAsync(string ids) => TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
        UPDATE "MedicalRequests" SET "AppointmentDate" = NULL, "AppointmentStartTime" = NULL, "AppointmentTimeZoneId" = NULL
        WHERE "Id" IN ({ids})
        """);

    /// <summary>Section 14.24: the first refusal names the open request; the reason is kept; the approver sees both.</summary>
    [DatabaseFact]
    public async Task AnotherOpenRequest_NeedsAReason_WhichTheApproverSees()
    {
        var first = await ReadyDraftAsync(Monday(9), "13:00");
        var firstResult = await SubmitAsync(first.Id, first.Version, NewKey());
        Assert.Equal(SubmitOutcome.Submitted, firstResult.Outcome);
        var second = await ReadyDraftAsync(Monday(10), "14:00");
        var number = await CounterAsync(ManilaToday().Year);

        var refused = await SubmitAsync(second.Id, second.Version, NewKey(), reason: null);

        Assert.Equal(SubmitOutcome.Duplicate, refused.Outcome);
        var open = refused.Duplicates!.Requests.Single(r => r.Id == first.Id);
        Assert.Equal(
            (firstResult.Submitted!.RequestNumber, MedicalRequestStage.PendingApproval, "HealthFirst Medical Center", (DateOnly?)Monday(9)),
            (open.RequestNumber, open.Status, open.ClinicName, open.AppointmentDate));
        Assert.DoesNotContain(refused.Duplicates.Requests, r => r.Id == second.Id);
        Assert.Equal(number, await CounterAsync(ManilaToday().Year));
        Assert.Equal("Draft", await database.ScalarAsync<string>($"""SELECT "Stage" FROM "MedicalRequests" WHERE "Id" = {second.Id}"""));

        Assert.Equal(SubmitOutcome.Submitted, (await SubmitAsync(second.Id, second.Version, NewKey(), reason: "The first will be cancelled.")).Outcome);
        Assert.Equal(
            "The first will be cancelled.",
            await database.ScalarAsync<string>($"""SELECT "Note" FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {second.Id} AND "ToStatus" = 'PendingApproval'"""));

        await using var scope = Demo();
        var store = scope.ServiceProvider.GetRequiredService<IApprovalSummaryStore>();
        var owner = new RequestScopeViewer(database.DemoUserId, CanApprove: true, CanViewTeam: false, CanViewAll: false, []);
        var facts = await store.FactsAsync(second.Id, owner, withClearance: false, CancellationToken.None);
        Assert.Equal("The first will be cancelled.", facts!.DuplicateReason);
        Assert.Contains(facts.OtherOpen.Requests, r => r.Id == first.Id);
    }

    /// <summary>Two drafts for the same crew member and purpose, at different times: the second to commit sees the first.</summary>
    [DatabaseFact]
    public async Task TwoSubmittedAtOnce_CanNotBothMissEachOther()
    {
        var free = await database.ScalarAsync<int>($"""
            SELECT min(c."Id") FROM "CrewMembers" c WHERE c."ClientId" = {database.DemoClientId} AND c."IsActive"
              AND NOT EXISTS (SELECT 1 FROM "MedicalRequests" r WHERE r."CrewMemberId" = c."Id" AND r."PurposeId" = {pemePurposeId}
                              AND r."Stage" NOT IN ('Draft', 'Completed', 'Rejected', 'Cancelled'))
            """);
        crewMemberId = free;
        var one = await ReadyDraftAsync(Monday(11), "13:00");
        var two = await ReadyDraftAsync(Monday(11), "14:00");

        var results = await Task.WhenAll(
            SubmitAsync(one.Id, one.Version, NewKey(), reason: null), SubmitAsync(two.Id, two.Version, NewKey(), reason: null));

        Assert.Equal([SubmitOutcome.Submitted, SubmitOutcome.Duplicate], results.Select(r => r.Outcome).Order());
    }

    [DatabaseFact]
    public async Task AReadyDraft_IsSubmitted_WithItsNumber_History_Outbox_AndChangeHistory()
    {
        var draft = await ReadyDraftAsync(Monday(3), "13:00");
        var key = NewKey();
        var year = ManilaToday().Year;
        var before = await CounterAsync(year);

        var result = await SubmitAsync(draft.Id, draft.Version, key);

        Assert.Equal(SubmitOutcome.Submitted, result.Outcome);
        var submitted = result.Submitted!;
        Assert.Equal(SubmissionNumber.Format(year, before + 1), submitted.RequestNumber);
        Assert.Matches(new Regex("^MR-[0-9]{4}-[0-9]{6}$"), submitted.DraftNumber);
        Assert.Equal(MedicalRequestStage.PendingApproval, submitted.Status);
        Assert.True(submitted.Readiness!.Ready);
        Assert.Equal(before + 1, await CounterAsync(year));

        var id = draft.Id;
        Assert.Equal(
            $"PendingApproval|{submitted.RequestNumber}|{database.DemoUserId}|True|{key}|1|{submitted.Version}",
            await database.ScalarAsync<string>($"""
                SELECT "Stage" || '|' || "SubmissionNumber" || '|' || "SubmittedBy" || '|' || CASE WHEN "SubmissionAttested" THEN 'True' ELSE 'False' END
                       || '|' || "SubmissionIdempotencyKey" || '|' || ("ReadinessSnapshot" ->> 'schemaVersion') || '|' || xmin::text
                FROM "MedicalRequests" WHERE "Id" = {id}
                """));
        Assert.Equal(
            $"Draft>PendingApproval by {database.DemoUserId}",
            await database.ScalarAsync<string>($"""
                SELECT string_agg("FromStatus" || '>' || "ToStatus" || ' by ' || "ChangedBy", ';')
                FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id}
                """));

        // The outbox message: ids only.
        var payload = await database.ScalarAsync<string>($"""
            SELECT "Payload"::text FROM "OutboxMessages"
            WHERE "Type" = 'MedicalRequestSubmitted' AND ("Payload" ->> 'medicalRequestId')::int = {id}
            """);
        Assert.Contains($"\"crewMemberId\": {crewMemberId}", payload, StringComparison.Ordinal);
        Assert.Contains($"\"clinicId\": {healthFirstId}", payload, StringComparison.Ordinal);
        Assert.Equal(6, await database.ScalarAsync<int>($"""
            SELECT jsonb_array_length("Payload" -> 'attachmentIds') FROM "OutboxMessages" WHERE ("Payload" ->> 'medicalRequestId')::int = {id}
            """));
        Assert.DoesNotContain("Scan", payload, StringComparison.Ordinal);
        Assert.DoesNotContain(submitted.RequestNumber, payload, StringComparison.Ordinal);

        // The change history of the same transaction: the request's update with the stage, number and attestation.
        var changes = await database.ScalarAsync<string>($"""
            SELECT "Changes"::text FROM "AuditLogs" WHERE "EntityType" = 'MedicalRequests' AND "EntityId" = {id} AND "Changes"::text LIKE '%SubmissionNumber%'
            """);
        Assert.Contains("\"Stage\"", changes, StringComparison.Ordinal);
        Assert.Contains("SubmissionAttested", changes, StringComparison.Ordinal);
        Assert.Equal(1, await database.ScalarAsync<long>($"""
            SELECT count(*) FROM "AuditLogs" a
            WHERE a."EntityType" = 'MedicalRequestStatusHistory'
              AND a."EntityId" IN (SELECT "Id" FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id})
            """));
    }

    [DatabaseFact]
    public async Task AfterSubmission_RetriesReplay_OtherKeysAndDraftChangesAreRefused_AndTheConfirmationShows()
    {
        var draft = await ReadyDraftAsync(Monday(3), "13:30");
        var key = NewKey();
        var first = await SubmitAsync(draft.Id, draft.Version, key);
        Assert.Equal(SubmitOutcome.Submitted, first.Outcome);

        var replay = await SubmitAsync(draft.Id, draft.Version, key);
        Assert.Equal(SubmitOutcome.Replayed, replay.Outcome);
        Assert.Equal(
            (first.Submitted!.RequestNumber, first.Submitted.SubmittedAt.ToUnixTimeMilliseconds(), first.Submitted.Readiness!.ToJson()),
            (replay.Submitted!.RequestNumber, replay.Submitted.SubmittedAt.ToUnixTimeMilliseconds(), replay.Submitted.Readiness!.ToJson()));
        Assert.Equal(SubmitOutcome.NotADraft, (await SubmitAsync(draft.Id, first.Submitted.Version, NewKey())).Outcome);

        await using var scope = Demo();
        var provider = scope.ServiceProvider;
        var version = first.Submitted.Version;
        Assert.Equal(DraftSaveOutcome.NotADraft, (await provider.GetRequiredService<IMedicalRequestDrafts>().DiscardAsync(draft.Id, CancellationToken.None)).Outcome);
        Assert.Equal(DraftSaveOutcome.NotADraft, (await provider.GetRequiredService<IReviewDrafts>()
            .UpdateAsync(draft.Id, new ReviewInput(version, "draft", "Too late"), CancellationToken.None)).Result.Outcome);
        Assert.Equal(DraftSaveOutcome.NotADraft, (await provider.GetRequiredService<IClinicScheduleDrafts>()
            .UpdateAsync(draft.Id, new ClinicScheduleInput(version, "draft", healthFirstId, null, null, null), CancellationToken.None)).Result.Outcome);
        Assert.Equal(AttachmentOutcome.NotADraft, (await provider.GetRequiredService<IMedicalRequestAttachments>().UploadAsync(
            draft.Id, new AttachmentUploadInput(new MemoryStream(Pdf("late")), "Late.pdf", "1", null), CancellationToken.None)).Outcome);

        var confirmation = (await provider.GetRequiredService<ISubmissionConfirmations>().GetAsync(draft.Id, CancellationToken.None))!;
        Assert.Equal(first.Submitted.RequestNumber, confirmation.RequestNumber);
        Assert.Equal("HealthFirst Medical Center", confirmation.Clinic!.Name);
        Assert.Equal("13:30", confirmation.Appointment!.StartTime);
        Assert.Equal(["PEME"], confirmation.Services.Select(s => s.Name));
        Assert.Equal(CoverageType.CompanyCovered, confirmation.Coverage!.Type);
        Assert.Equal(
            [(RequestMilestones.Created, TimelineState.Completed), (RequestMilestones.Approved, TimelineState.Current)],
            confirmation.Timeline.Take(2).Select(t => (t.Key, t.State)));
        Assert.Equal(first.Submitted.SubmittedAt.ToUnixTimeMilliseconds(), confirmation.Timeline[0].At!.Value.ToUnixTimeMilliseconds());
        Assert.True(confirmation.Readiness!.Ready);

        // Another user of the same client sees nothing; a draft has no confirmation.
        await using (var other = Demo(database.DemoUserId + 1_000_000))
        {
            Assert.Null(await other.ServiceProvider.GetRequiredService<ISubmissionConfirmations>().GetAsync(draft.Id, CancellationToken.None));
        }

        var stillDraft = await ReadyDraftAsync(Monday(3), "14:00", withDocuments: false);
        Assert.Null(await provider.GetRequiredService<ISubmissionConfirmations>().GetAsync(stillDraft.Id, CancellationToken.None));
    }

    [DatabaseFact]
    public async Task TwoParallelSubmissions_ForTheLastPlace_OnlyOneSucceeds()
    {
        // HealthFirst takes 4 a slot: three are booked, so two ready drafts compete for the last place.
        var day = Monday(4);
        var first = await ReadyDraftAsync(day, "14:30");
        var second = await ReadyDraftAsync(day, "14:30");
        var booked = await BookDemoRequestsAsync(day, "14:30", 3);
        try
        {
            var results = await Task.WhenAll(
                SubmitAsync(first.Id, first.Version, NewKey()),
                SubmitAsync(second.Id, second.Version, NewKey()));

            Assert.Equal([SubmitOutcome.Submitted, SubmitOutcome.SlotTaken], results.Select(r => r.Outcome).Order());
            var lost = results.Single(r => r.Outcome == SubmitOutcome.SlotTaken);
            Assert.Equal(SubmissionCodes.SlotTaken, lost.Code);
            Assert.Equal(
                [ReadinessRuleKeys.SlotAvailable], lost.Readiness!.Failed.Select(r => r.Key));
            Assert.Equal(4, await database.ScalarAsync<long>($"""
                SELECT count(*) FROM "MedicalRequests"
                WHERE "ClinicId" = {healthFirstId} AND "AppointmentDate" = '{day:yyyy-MM-dd}' AND "AppointmentStartTime" = '14:30' AND "Stage" <> 'Draft'
                """));
        }
        finally
        {
            await UnbookAsync(booked);
        }
    }

    [DatabaseFact]
    public async Task ADoubleClick_IsOneSubmission_AndTwoTabs_AreOneSubmissionAndOneRefusal()
    {
        var day = Monday(5);
        var clicked = await ReadyDraftAsync(day, "15:00");
        var key = NewKey();
        var doubleClick = await Task.WhenAll(SubmitAsync(clicked.Id, clicked.Version, key), SubmitAsync(clicked.Id, clicked.Version, key));
        Assert.Equal([SubmitOutcome.Submitted, SubmitOutcome.Replayed], doubleClick.Select(r => r.Outcome).Order());
        Assert.Equal(doubleClick[0].Submitted!.RequestNumber, doubleClick[1].Submitted!.RequestNumber);

        var tabs = await ReadyDraftAsync(day, "15:30");
        var twoTabs = await Task.WhenAll(SubmitAsync(tabs.Id, tabs.Version, NewKey()), SubmitAsync(tabs.Id, tabs.Version, NewKey()));
        Assert.Equal([SubmitOutcome.Submitted, SubmitOutcome.NotADraft], twoTabs.Select(r => r.Outcome).Order());

        foreach (var id in new[] { clicked.Id, tabs.Id })
        {
            Assert.Equal(1, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {id}"""));
            Assert.Equal(1, await database.ScalarAsync<long>($"""SELECT count(*) FROM "OutboxMessages" WHERE ("Payload" ->> 'medicalRequestId')::int = {id}"""));
        }
    }

    [DatabaseFact]
    public async Task ARefusedSubmission_SavesNothing()
    {
        var draft = await ReadyDraftAsync(Monday(5), "16:00", withDocuments: false);
        var year = ManilaToday().Year;
        var counter = await CounterAsync(year);

        var notReady = await SubmitAsync(draft.Id, draft.Version, NewKey());
        var stale = await SubmitAsync(draft.Id, draft.Version - 1, NewKey());
        var unattested = await SubmitAsync(draft.Id, draft.Version, NewKey(), attested: false);
        var otherUser = await SubmitAsync(draft.Id, draft.Version, NewKey(), userId: database.DemoUserId + 1_000_000);

        Assert.Equal(SubmitOutcome.NotReady, notReady.Outcome);
        Assert.Equal([ReadinessRuleKeys.RequiredDocuments], notReady.Readiness!.Failed.Select(r => r.Key));
        Assert.Equal("draft " + draft.Id + ": not-ready (required-documents)", notReady.Refusal);
        Assert.Equal(SubmitOutcome.StaleVersion, stale.Outcome);
        Assert.Equal(SubmissionCodes.AttestationRequired, unattested.Code);
        Assert.Equal(SubmitOutcome.NotFound, otherUser.Outcome);

        Assert.Equal(counter, await CounterAsync(year));
        Assert.Equal($"Draft|{draft.Version}", await database.ScalarAsync<string>(
            $"""SELECT "Stage" || '|' || xmin::text FROM "MedicalRequests" WHERE "Id" = {draft.Id}"""));
        Assert.Equal(0, await database.ScalarAsync<long>($"""SELECT count(*) FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {draft.Id}"""));
        Assert.Equal(0, await database.ScalarAsync<long>($"""SELECT count(*) FROM "OutboxMessages" WHERE ("Payload" ->> 'medicalRequestId')::int = {draft.Id}"""));
    }

    [DatabaseFact]
    public async Task TheStatusHistory_IsAppendOnly_ForTheRuntimeAccount_AndEvenTheOwner()
    {
        var draft = await ReadyDraftAsync(Monday(6), "09:00");
        Assert.Equal(SubmitOutcome.Submitted, (await SubmitAsync(draft.Id, draft.Version, NewKey())).Outcome);
        var change = $"""UPDATE "MedicalRequestStatusHistory" SET "Note" = 'edited' WHERE "MedicalRequestId" = {draft.Id}""";
        var delete = $"""DELETE FROM "MedicalRequestStatusHistory" WHERE "MedicalRequestId" = {draft.Id}""";

        Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString, change));
        Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString, delete));
        // The owner has the rights, but the trigger refuses too.
        Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, change));
        Assert.Equal(InsufficientPrivilege, await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, delete));
    }

    [DatabaseFact]
    public async Task EverySubmittedDemoRequest_HasAFinalNumber_AndTheCountersMatch()
    {
        var demo = database.DemoClientId;
        Assert.Equal(0, await database.ScalarAsync<long>(
            $"""SELECT count(*) FROM "MedicalRequests" WHERE "ClientId" = {demo} AND "Stage" <> 'Draft' AND "SubmissionNumber" IS NULL"""));
        Assert.Equal(0, await database.ScalarAsync<long>($"""
            SELECT count(*) FROM (
                SELECT substring(r."SubmissionNumber" FROM 9 FOR 4)::int AS year, max(substring(r."SubmissionNumber" FROM 14)::bigint) AS last
                FROM "MedicalRequests" r WHERE r."ClientId" = {demo} AND r."SubmittedBy" IS NULL AND r."SubmissionNumber" IS NOT NULL
                GROUP BY 1) n
            LEFT JOIN "RequestNumberCounters" c ON c."ClientId" = {demo} AND c."Series" = 'IMC-REQ' AND c."Year" = n.year
            WHERE c."LastNumber" IS NULL OR c."LastNumber" < n.last
            """));

        // The database refuses a request past Draft without a final number, and a draft with one.
        var anyPending = await database.ScalarAsync<int>(
            $"""SELECT min("Id") FROM "MedicalRequests" WHERE "ClientId" = {demo} AND "Stage" = 'PendingApproval'""");
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequests" SET "SubmissionNumber" = NULL WHERE "Id" = {anyPending}"""));
        var draft = await ReadyDraftAsync(Monday(7), "10:00", withDocuments: false);
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString,
            $"""UPDATE "MedicalRequests" SET "SubmissionNumber" = 'IMC-REQ-2026-999999' WHERE "Id" = {draft.Id}"""));
    }
}
