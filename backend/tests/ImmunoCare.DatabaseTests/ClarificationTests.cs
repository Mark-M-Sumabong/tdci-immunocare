using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Clarifications on PostgreSQL (medical-request-actions.md, Part 3, Module C2): asking, answering and closing in one
/// transaction each, two people at once, who sees what (X-20), and what the approve, cancel and queue code makes of them.
/// </summary>
public sealed partial class RequestActionApprovalTests
{
    private const string Question = "Which vessel will the crew member join? Quillfeather";

    private static readonly string[] Asks = [Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewCommunication];
    private static readonly string[] Answers = [Permissions.MedicalRequestsRespondClarification, Permissions.MedicalRequestsViewCommunication];

    private static IClarificationCommands Clarify(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IClarificationCommands>();

    private static IClarificationQueries Rounds(AsyncServiceScope scope) => scope.ServiceProvider.GetRequiredService<IClarificationQueries>();

    private async Task<ClarificationResult> AskAsync(int id, int userId, int[] recipients, string? key = null, int[]? files = null, uint? version = null)
    {
        await using var scope = Demo(userId, Asks);
        return await Clarify(scope).SendAsync(
            id,
            new SendClarificationInput(version ?? await VersionAsync(id), ClarificationReasons.DeploymentDateUnclear, Question, recipients, files, false),
            key ?? Guid.NewGuid().ToString(),
            CancellationToken.None);
    }

    private async Task<int> AskedAsync(int id, params int[] recipients)
    {
        var result = await AskAsync(id, medicalOfficerId, recipients);
        Assert.True(result.Outcome == ClarificationOutcome.Done, $"{result.Outcome} {result.Code} {string.Join("; ", result.Errors?.SelectMany(e => e.Value) ?? [])}");
        return result.Id!.Value;
    }

    private Task<uint> ClarificationVersionAsync(int id) =>
        database.ScalarAsync<long>($"""SELECT xmin::text::bigint FROM "RequestClarifications" WHERE "Id" = {id}""").ContinueWith(t => (uint)t.Result);

    private async Task<ClarificationResult> AnswerAsync(int id, int clarification, int userId, string? text, int[]? files = null, string? key = null)
    {
        await using var scope = Demo(userId, Answers);
        return await Clarify(scope).RespondAsync(
            id, clarification, new RespondClarificationInput(await ClarificationVersionAsync(clarification), text, files), key ?? Guid.NewGuid().ToString(), CancellationToken.None);
    }

    private async Task<DecideResult> ApproveClarifiedAsync(int id, uint? version = null)
    {
        await using var scope = Demo(medicalOfficerId, Permissions.MedicalRequestsApprove);
        return await Decisions(scope.ServiceProvider).ApproveAsync(
            id, new ApproveInput(version ?? await VersionAsync(id), null), Guid.NewGuid().ToString(), CancellationToken.None);
    }

    private Task<string> ClarificationStatusAsync(int id) => database.ScalarAsync<string>($"""SELECT "Status" FROM "RequestClarifications" WHERE "Id" = {id}""");

    private async Task RunSqlAsync(string sql) => Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, sql));

    [DatabaseFact]
    public async Task AQuestion_IsAskedAnsweredAndClosedByTheApproval_WithItsNoticesAuditAndOutbox()
    {
        var id = await ReadyRequestAsync(61);
        var version = await VersionAsync(id);
        var key = Guid.NewGuid().ToString();
        var sent = await AskAsync(id, medicalOfficerId, [database.DemoUserId], key);
        Assert.Equal(ClarificationOutcome.Done, sent.Outcome);
        var clarification = sent.Id!.Value;

        // The same key again asks nothing new; the request itself is untouched and still pending.
        Assert.Equal((ClarificationOutcome.Replayed, clarification), ((await AskAsync(id, medicalOfficerId, [database.DemoUserId], key)) is var again ? again.Outcome : default, again.Id));
        Assert.Equal(("PendingApproval", version), (await StageAsync(id), await VersionAsync(id)));
        Assert.Equal(1L, await CountAsync($"""
            SELECT count(*) FROM "CommunicationThreads" WHERE "MedicalRequestId" = {id} AND "Kind" = 'Clarification' AND "Audience" = 'Approver' AND "Sensitivity" = 'Standard'
            """));
        Assert.Equal(1L, await CountAsync($"""
            SELECT count(*) FROM "InAppNotifications" WHERE "MedicalRequestId" = {id} AND "Kind" = 'ClarificationRequested' AND "UserId" = {database.DemoUserId}
            """));

        // Neither approve nor reject while it waits, and bulk skips it (X-16).
        var refused = await ApproveClarifiedAsync(id);
        Assert.Equal((DecideOutcome.ClarificationOpen, ClarificationCodes.Open), (refused.Outcome, refused.Code));
        Assert.Equal((BulkItemOutcome.Skipped, ClarificationCodes.Open),
            (await BulkAsync(medicalOfficerId, "reject", "No.", Guid.NewGuid().ToString(), (id, version))).Results[0] is var skipped ? (skipped.Outcome, skipped.Code) : default);
        Assert.Equal(ClarificationCodes.Open, (await AskAsync(id, medicalOfficerId, [database.DemoUserId])).Code);

        var answered = await AnswerAsync(id, clarification, database.DemoUserId, "MV Aurora. Quillfeather");
        Assert.Equal(ClarificationOutcome.Done, answered.Outcome);
        Assert.Equal("Answered", await ClarificationStatusAsync(clarification));
        Assert.Equal(1L, await CountAsync($"""
            SELECT count(*) FROM "InAppNotifications" WHERE "MedicalRequestId" = {id} AND "Kind" = 'ClarificationAnswered' AND "UserId" = {medicalOfficerId}
            """));

        Assert.Equal(DecideOutcome.Decided, (await ApproveClarifiedAsync(id)).Outcome);
        Assert.Equal(("Approved", "Closed", "Decided"), (await StageAsync(id), await ClarificationStatusAsync(clarification),
            await database.ScalarAsync<string>($"""SELECT "EndReason" FROM "RequestClarifications" WHERE "Id" = {clarification}""")));

        // One event each, with ids only: the texts are in the messages and nowhere else.
        Assert.Equal("clarification.answered,clarification.closed,clarification.requested", await database.ScalarAsync<string>($"""
            SELECT string_agg("ActionCode", ',' ORDER BY "ActionCode") FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" LIKE 'clarification.%'
            """));
        Assert.Equal(2L, await CountAsync($"""SELECT count(*) FROM "OutboxMessages" WHERE "Type" LIKE '%Clarification%' AND ("Payload"->>'requestId')::int = {id}"""));
        Assert.Equal(2L, await CountAsync($"""
            SELECT count(*) FROM "CommunicationMessages" m JOIN "CommunicationThreads" t ON t."Id" = m."ThreadId"
            WHERE t."MedicalRequestId" = {id} AND m."Body" LIKE '%Quillfeather%'
            """));
        await AssertNotWrittenAsync("Quillfeather", id);
    }

    /// <summary>Neither the audit, the journal nor the outbox holds the text.</summary>
    private async Task AssertNotWrittenAsync(string text, int requestId)
    {
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "OutboxMessages" WHERE "Payload"::text LIKE '%{text}%' AND ("Payload"->>'requestId')::int = {requestId}"""));
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestEvents" e WHERE e."MedicalRequestId" = {requestId} AND e::text LIKE '%{text}%'"""));
        Assert.Equal(0L, await CountAsync($"""
            SELECT count(*) FROM "AuditLogs" WHERE "EntityType" IN ('RequestClarifications', 'RequestClarificationRecipients') AND "Changes"::text LIKE '%{text}%'
            """));
    }

    [DatabaseFact]
    public async Task ADraft_IsItsWritersAlone_KeptOutOfTheAudit_AndReplacedByTheQuestion()
    {
        var id = await SubmittedRequestAsync(62);
        var file = (await UploadAnswerFileAsync(medicalOfficerId, id, StandardDocumentTypes.ValidIdPassportCode, [.. Asks, Permissions.MedicalRequestsPostMessage])).File!;
        await using (var scope = Demo(medicalOfficerId, Asks))
        {
            var draft = new ClarificationDraftInput(null, Question, [database.DemoUserId], null, null);
            var first = await Clarify(scope).SaveDraftAsync(id, draft, CancellationToken.None);
            Assert.Equal(ClarificationOutcome.Done, first.Outcome);
        }

        await using (var scope = Demo(medicalOfficerId, Asks))
        {
            var second = await Clarify(scope).SaveDraftAsync(id, new ClarificationDraftInput(ClarificationReasons.CoverageUnclear, Question, [database.DemoUserId], [file.Id], null), CancellationToken.None);
            Assert.Equal(ClarificationOutcome.Done, second.Outcome);
            var options = (await Rounds(scope).OptionsAsync(id, CancellationToken.None)).Value!;
            Assert.Equal((ClarificationReasons.CoverageUnclear, Question), (options.Draft!.ReasonCode, options.Draft.Message));
            Assert.Equal(6, options.Reasons.Count);
            Assert.Equal((file.Id, file.FileName), Assert.Single(options.Draft.Files.Select(f => (f.Id, f.FileName))));
        }

        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "RequestClarifications" WHERE "MedicalRequestId" = {id}"""));
        await AssertNotWrittenAsync("Quillfeather", id);

        // Someone else who may ask sees no draft; the person it names was not asked anything yet.
        await using (var scope = Demo(hrManagerId, Asks))
        {
            Assert.Null((await Rounds(scope).OptionsAsync(id, CancellationToken.None)).Value!.Draft);
            Assert.Empty((await Rounds(scope).OfRequestAsync(id, CancellationToken.None))!.Rounds);
        }

        await AskedAsync(id, database.DemoUserId);
        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "RequestClarifications" WHERE "MedicalRequestId" = {id} AND "Status" = 'Open' AND "DraftMessage" IS NULL"""));
        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "RequestClarifications" WHERE "MedicalRequestId" = {id}"""));
    }

    [DatabaseFact]
    public async Task ARevision_IsAnAnswerWithoutWords_AndTheFourthRoundIsRefused()
    {
        var id = await SubmittedRequestAsync(63);
        var first = await AskedAsync(id, database.DemoUserId);

        // Nothing changed and nothing said: no answer.
        Assert.Equal(ClarificationOutcome.Invalid, (await AnswerAsync(id, first, database.DemoUserId, null)).Outcome);
        await ReviseAsync(id, DateTimeOffset.UtcNow);
        Assert.Equal(ClarificationOutcome.Done, (await AnswerAsync(id, first, database.DemoUserId, null)).Outcome);
        Assert.Equal(1L, await CountAsync($"""
            SELECT count(*) FROM "RequestClarifications" WHERE "Id" = {first} AND "AnsweredWithRevision" AND "AnswerMessageId" IS NULL
            """));
        await using (var scope = Demo(medicalOfficerId, Asks))
        {
            var round = Assert.Single((await Rounds(scope).OfRequestAsync(id, CancellationToken.None))!.Rounds);
            var change = Assert.Single(round.Changes!.Fields);
            Assert.Equal((EditFields.Priority, "Urgent", "Critical"), (change.Field, change.Before, change.After));
        }

        // Asking again closes the answered round; after three, no more.
        for (var round = 2; round <= new ClarificationSettings().MaxRounds; round++)
        {
            var next = await AskedAsync(id, database.DemoUserId);
            Assert.Equal(ClarificationOutcome.Done, (await AnswerAsync(id, next, database.DemoUserId, $"Answer {round}.")).Outcome);
        }

        Assert.Equal("Closed", await ClarificationStatusAsync(first));
        var fourth = await AskAsync(id, medicalOfficerId, [database.DemoUserId]);
        Assert.Equal((ClarificationOutcome.Conflict, ClarificationCodes.Limit, true), (fourth.Outcome, fourth.Code, fourth.SuggestEscalation));
        Assert.Equal(DecideOutcome.Decided, (await RejectAsync(id)).Outcome);
    }

    private async Task<DecideResult> RejectAsync(int id)
    {
        await using var scope = Demo(medicalOfficerId, Permissions.MedicalRequestsApprove);
        return await Decisions(scope.ServiceProvider).RejectAsync(id, new RejectInput(await VersionAsync(id), "Not needed."), Guid.NewGuid().ToString(), CancellationToken.None);
    }

    /// <summary>An applied edit, as Edit Request stores one.</summary>
    private Task ReviseAsync(int id, DateTimeOffset at) => RunSqlAsync($$"""
        INSERT INTO "ChangeRequests" ("ClientId", "MedicalRequestId", "Kind", "Status", "PayloadVersion", "Payload", "Before", "SubmittedAt", "SubmittedBy", "FinishedAt", "FinishedBy", "CreatedAt")
        VALUES ({{database.DemoClientId}}, {{id}}, 'Edit', 'Applied', 1, '{"priority": "Critical"}', '{"priority": "Urgent"}',
            '{{at:O}}', {{database.DemoUserId}}, '{{at:O}}', {{database.DemoUserId}}, now())
        """);

    [DatabaseFact]
    public async Task SomeoneOnlyAsked_ReadsTheRequestWithoutItsFindings_AnswersWithAFile_AndDoesNothingElse()
    {
        var id = await ReadyRequestAsync(64);
        var officer = await UserAsync(SystemRoles.CrewingOfficer);
        string[] everything = [.. Permissions.All.Select(p => p.Code).Except(
            [Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewAll, Permissions.MedicalRequestsViewTeam])];

        async Task<RequestDetailTabsSeen?> SeenAsync()
        {
            await using var scope = Demo(officer, everything);
            var provider = scope.ServiceProvider;
            var viewer = new RequestScopeViewer(officer, false, false, false, []);
            var data = await provider.GetRequiredService<IRequestDetailStore>().FindAsync(id, viewer, CancellationToken.None);
            return data is null ? null : new RequestDetailTabsSeen(data.ReadOnly, data.OnlyThroughClarification, data.AwaitsViewersAnswer);
        }

        Assert.Null(await SeenAsync());
        var clarification = await AskedAsync(id, officer);
        Assert.Equal(new RequestDetailTabsSeen(true, true, true), await SeenAsync());

        await using (var scope = Demo(officer, everything))
        {
            var detail = scope.ServiceProvider.GetRequiredService<IRequestDetails>();
            var cost = await detail.GetCostCoverageAsync(id, CancellationToken.None);
            Assert.Null(cost);

            // In neither the queue nor the tracking lists, but in the clarifications sent to them.
            var queue = (await scope.ServiceProvider.GetRequiredService<IApprovalWorklistQueries>()
                .ListAsync(new ApprovalsListInput { Tab = "all", PageSize = 50 }, CancellationToken.None)).View!;
            Assert.DoesNotContain(queue.Items, i => i.RequestId == id);
            var asked = (await Rounds(scope).ListAsync(new ApprovalsListInput { Tab = "clarification", PageSize = 50 }, CancellationToken.None)).View!;
            var item = Assert.Single(asked.Items, i => i.ClarificationId == clarification);
            Assert.Contains("respond", item.AllowedActions);

            // No ordinary message, but a file for the answer.
            var thread = await database.ScalarAsync<int>($"""SELECT "ThreadId" FROM "RequestClarifications" WHERE "Id" = {clarification}""");
            var post = await scope.ServiceProvider.GetRequiredService<ICommunicationCommands>()
                .PostMessageAsync(thread, new PostMessageInput("Hello", null, null), Guid.NewGuid().ToString(), CancellationToken.None);
            Assert.Equal(CommunicationOutcome.Refused, post.Outcome);
        }

        var clinical = await UploadAnswerFileAsync(officer, id, StandardDocumentTypes.LaboratoryResultsCode, everything);
        Assert.Equal(MessageFileOutcome.Invalid, clinical.Outcome);
        var file = await UploadAnswerFileAsync(officer, id, StandardDocumentTypes.ValidIdPassportCode, everything);
        Assert.Equal(MessageFileOutcome.Uploaded, file.Outcome);

        // Another person's file is refused, their own is attached.
        Assert.Equal(ClarificationOutcome.Invalid, (await AnswerAsync(id, clarification, database.DemoUserId, "Here.", [file.File!.Id])).Outcome);
        Assert.Equal(ClarificationOutcome.Done, (await AnswerAsync(id, clarification, officer, "Here.", [file.File.Id])).Outcome);
        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "CommunicationMessageAttachments" WHERE "AttachmentId" = {file.File.Id}"""));

        // Once answered nothing more can be added, but it can still be read.
        Assert.Equal(new RequestDetailTabsSeen(true, true, false), await SeenAsync());
        Assert.Equal(MessageFileOutcome.Refused, (await UploadAnswerFileAsync(officer, id, StandardDocumentTypes.ValidIdPassportCode, everything)).Outcome);

        // Their answer can be taken back, in case it holds a medical detail; the question can't, and the answer still counts.
        await using (var scope = Demo(officer, everything))
        {
            var thread = await database.ScalarAsync<int>($"""SELECT "ThreadId" FROM "RequestClarifications" WHERE "Id" = {clarification}""");
            var queries = scope.ServiceProvider.GetRequiredService<ICommunicationQueries>();
            var messages = (await queries.MessagesAsync(thread, null, null, null, CancellationToken.None))!.Value!.Items;
            var answer = Assert.Single(messages, m => m.Retractable);
            Assert.True(answer.Mine && !answer.Editable);
            var commands = scope.ServiceProvider.GetRequiredService<ICommunicationCommands>();
            var question = Assert.Single(messages, m => !m.Mine);
            Assert.Equal(CommunicationOutcome.Refused, (await commands.RetractMessageAsync(question.Id, new VersionInput(question.Version), CancellationToken.None)).Outcome);
            Assert.Equal(CommunicationOutcome.Done, (await commands.RetractMessageAsync(answer.Id, new VersionInput(answer.Version), CancellationToken.None)).Outcome);
        }

        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "RequestClarifications" WHERE "Id" = {clarification} AND "Status" = 'Answered'"""));
    }

    private sealed record RequestDetailTabsSeen(bool ReadOnly, bool OnlyThroughClarification, bool AwaitsAnswer);

    private async Task<MessageFileResult> UploadAnswerFileAsync(int userId, int requestId, string typeCode, string[] permissions)
    {
        var typeId = await database.ScalarAsync<int>($"""SELECT "Id" FROM "DocumentTypes" WHERE "ClientId" = {database.DemoClientId} AND "Code" = '{typeCode}'""");
        await using var scope = Demo(userId, permissions);
        return await scope.ServiceProvider.GetRequiredService<ICommunicationFiles>().UploadAsync(
            requestId, new MessageFileUploadInput(new MemoryStream(Pdf($"answer-{Guid.NewGuid():N}")), "answer.pdf", typeId.ToString()), CancellationToken.None);
    }

    [DatabaseFact]
    public async Task OnlyPeopleWhoCanRead_AreAsked_AndOnlyTheAskedAnswer()
    {
        var id = await SubmittedRequestAsync(65);

        // A viewer reads no communication; the approver can't ask themself, nor the submitter ask about their own.
        Assert.Equal(ClarificationCodes.RecipientNotAllowed, (await AskAsync(id, medicalOfficerId, [viewerId])).Code);
        Assert.Equal(ClarificationCodes.RecipientNotAllowed, (await AskAsync(id, medicalOfficerId, [medicalOfficerId])).Code);
        Assert.Equal(ClarificationCodes.RecipientNotAllowed, (await AskAsync(id, medicalOfficerId, [int.MaxValue])).Code);
        Assert.Equal((ClarificationOutcome.NotAllowed, ClarificationCodes.OwnRequest),
            (await AskAsync(id, database.DemoUserId, [coordinatorId])) is var own ? (own.Outcome, own.Code) : default);
        Assert.Equal(ClarificationCodes.StaleVersion, (await AskAsync(id, medicalOfficerId, [coordinatorId], version: await VersionAsync(id) - 1)).Code);
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "RequestClarifications" WHERE "MedicalRequestId" = {id}"""));

        var clarification = await AskedAsync(id, coordinatorId);

        // Not asked, and no way to open it: as if it didn't exist. Another approver opens it, but may not answer.
        Assert.Equal(ClarificationOutcome.NotFound, (await AnswerAsync(id, clarification, viewerId, "Me?")).Outcome);
        await using (var scope = Demo(hrManagerId, [.. Answers, Permissions.MedicalRequestsApprove]))
        {
            var refused = await Clarify(scope).RespondAsync(
                id, clarification, new RespondClarificationInput(await ClarificationVersionAsync(clarification), "Me?", null), Guid.NewGuid().ToString(), CancellationToken.None);
            Assert.Equal((ClarificationOutcome.NotAllowed, ClarificationCodes.NotRecipient), (refused.Outcome, refused.Code));
            Assert.DoesNotContain("Me?", refused.Refusal);
        }

        // Another company finds nothing, whatever the permissions.
        granted.Set(Permissions.All.Select(p => p.Code));
        await using (var scope = TestDatabase.Request(services, database.NewClientId, medicalOfficerId))
        {
            Assert.Null(await Rounds(scope).OfRequestAsync(id, CancellationToken.None));
            Assert.Null((await Rounds(scope).OptionsAsync(id, CancellationToken.None)).Value);
            Assert.Equal(new ClarificationsCounts(0, 0, 0), (await Rounds(scope).ListAsync(new ApprovalsListInput(), CancellationToken.None)).View!.Counts);
            Assert.Equal(ClarificationOutcome.NotFound, (await Clarify(scope).RespondAsync(
                id, clarification, new RespondClarificationInput(1, "Hello", null), Guid.NewGuid().ToString(), CancellationToken.None)).Outcome);
        }

        Assert.Equal("Open", await ClarificationStatusAsync(clarification));
    }

    [DatabaseFact]
    public async Task AskingAndApproving_AtOnce_LetsExactlyOneThrough()
    {
        var id = await ReadyRequestAsync(66);
        var version = await VersionAsync(id);
        granted.Set([Permissions.MedicalRequestsView, .. Asks]);

        async Task<bool> Ask()
        {
            await using var scope = TestDatabase.Request(services, database.DemoClientId, hrManagerId);
            return (await Clarify(scope).SendAsync(
                id, new SendClarificationInput(version, ClarificationReasons.CoverageUnclear, Question, [database.DemoUserId], null, false),
                Guid.NewGuid().ToString(), CancellationToken.None)).Outcome == ClarificationOutcome.Done;
        }

        async Task<bool> Approve()
        {
            await using var scope = TestDatabase.Request(services, database.DemoClientId, medicalOfficerId);
            return (await Decisions(scope.ServiceProvider).ApproveAsync(id, new ApproveInput(version, null), Guid.NewGuid().ToString(), CancellationToken.None))
                .Outcome == DecideOutcome.Decided;
        }

        var results = await Task.WhenAll(Task.Run(Ask), Task.Run(Approve), Task.Run(Ask));

        Assert.Equal(1, results.Count(r => r));
        Assert.Equal(results[1] ? "Approved" : "PendingApproval", await StageAsync(id));
        Assert.Equal(results[1] ? 0L : 1L, await CountAsync($"""SELECT count(*) FROM "RequestClarifications" WHERE "MedicalRequestId" = {id}"""));
    }

    [DatabaseFact]
    public async Task TwoAnswersAtOnce_TheFirstCounts()
    {
        var id = await SubmittedRequestAsync(67);
        var clarification = await AskedAsync(id, coordinatorId);
        var version = await ClarificationVersionAsync(clarification);
        granted.Set([Permissions.MedicalRequestsView, .. Answers]);

        async Task<ClarificationResult> Answer(int userId)
        {
            await using var scope = TestDatabase.Request(services, database.DemoClientId, userId);
            return await Clarify(scope).RespondAsync(id, clarification, new RespondClarificationInput(version, "Mine.", null), Guid.NewGuid().ToString(), CancellationToken.None);
        }

        var results = await Task.WhenAll(Task.Run(() => Answer(coordinatorId)), Task.Run(() => Answer(database.DemoUserId)));

        Assert.Single(results, r => r.Outcome == ClarificationOutcome.Done);
        Assert.Equal(ClarificationCodes.NotOpen, Assert.Single(results, r => r.Outcome == ClarificationOutcome.Conflict).Code);
        Assert.Equal(2L, await CountAsync($"""
            SELECT count(*) FROM "CommunicationMessages" m JOIN "CommunicationThreads" t ON t."Id" = m."ThreadId" WHERE t."MedicalRequestId" = {id} AND t."Kind" = 'Clarification'
            """));
    }

    [DatabaseFact]
    public async Task AnUnansweredQuestion_CanBeWithdrawn_AndEndsWithTheRequestsCancellation()
    {
        var id = await SubmittedRequestAsync(68);
        var first = await AskedAsync(id, coordinatorId);
        await using (var scope = Demo(medicalOfficerId, Asks))
        {
            var withdrawn = await Clarify(scope).WithdrawAsync(
                id, first, new WithdrawClarificationInput(await ClarificationVersionAsync(first)), Guid.NewGuid().ToString(), CancellationToken.None);
            Assert.Equal(ClarificationOutcome.Done, withdrawn.Outcome);
        }

        Assert.Equal("Withdrawn", await ClarificationStatusAsync(first));
        Assert.Equal(1L, await CountAsync($"""
            SELECT count(*) FROM "InAppNotifications" WHERE "MedicalRequestId" = {id} AND "Kind" = 'ClarificationWithdrawn' AND "UserId" = {coordinatorId}
            """));

        // A withdrawn question used no round. The next one ends when the request is cancelled, and its people are told.
        var second = await AskedAsync(id, coordinatorId);
        Assert.Equal(1, await database.ScalarAsync<int>($"""SELECT "Round" FROM "RequestClarifications" WHERE "Id" = {second}"""));
        await using (var scope = Demo(database.DemoUserId, Permissions.MedicalRequestsCreate))
        {
            var cancelled = await scope.ServiceProvider.GetRequiredService<IRequestActions>().CancelAsync(
                id, new CancelInput(await VersionAsync(id), "no-longer-required", null), Guid.NewGuid().ToString(), CancellationToken.None);
            Assert.True(cancelled.Outcome == ActionOutcome.Done, $"{cancelled.Outcome} {cancelled.Code}");
        }

        Assert.Equal(("Cancelled", "Closed"), (await StageAsync(id), await ClarificationStatusAsync(second)));
        Assert.Equal(2L, await CountAsync($"""
            SELECT count(*) FROM "InAppNotifications" WHERE "MedicalRequestId" = {id} AND "Kind" = 'ClarificationWithdrawn' AND "UserId" = {coordinatorId}
            """));
        Assert.Equal(ClosedRequests.Code, (await AnswerAsync(id, second, coordinatorId, "Late.")).Code);
    }

    [DatabaseFact]
    public async Task TheTabsAndFigures_FollowAQuestion_AndTheApprovalsTimeWaits()
    {
        var id = await SubmittedRequestAsync(69);
        var number = await database.ScalarAsync<string>($"""SELECT "SubmissionNumber" FROM "MedicalRequests" WHERE "Id" = {id}""");
        async Task<ClarificationsCounts> Counts()
        {
            await using var scope = Demo(medicalOfficerId, Asks);
            return (await Rounds(scope).ListAsync(new ApprovalsListInput { Q = number }, CancellationToken.None)).View!.Counts;
        }

        async Task<ApprovalItemView> Row()
        {
            await using var scope = Demo(medicalOfficerId, Asks);
            return Assert.Single((await scope.ServiceProvider.GetRequiredService<IApprovalWorklistQueries>()
                .ListAsync(new ApprovalsListInput { Tab = "pending", Q = number }, CancellationToken.None)).View!.Items);
        }

        Assert.Equal(new ClarificationsCounts(0, 0, 0), await Counts());
        var clarification = await AskedAsync(id, database.DemoUserId);
        Assert.Equal(new ClarificationsCounts(1, 1, 0), await Counts());
        var waiting = await Row();
        Assert.Equal((ApprovalItemStatus.ClarificationRequested, true), (waiting.Status, waiting.Time!.Paused));

        // Asked long ago: overdue as soon as it is read, with no job.
        await RunSqlAsync($"""
            UPDATE "RequestClarifications" SET "SentAt" = now() - interval '20 days', "DueAt" = now() - interval '18 days' WHERE "Id" = {clarification}
            """);
        await using (var scope = Demo(medicalOfficerId, Asks))
        {
            var item = Assert.Single((await Rounds(scope).ListAsync(new ApprovalsListInput { Tab = "pending-response", Q = number }, CancellationToken.None)).View!.Items);
            Assert.True(item.Time!.Overdue);
            Assert.True((await Rounds(scope).DashboardAsync(true, CancellationToken.None))!.Open >= 1);
        }

        Assert.Equal(ClarificationOutcome.Done, (await AnswerAsync(id, clarification, database.DemoUserId, "Late, but here.")).Outcome);
        Assert.Equal(new ClarificationsCounts(0, 0, 1), await Counts());
        Assert.Equal(ApprovalItemStatus.Revised, (await Row()).Status);

        await using var tracking = Demo(medicalOfficerId, Asks);
        var process = await tracking.ServiceProvider.GetRequiredService<IRequestDetails>().GetProcessTrackingAsync(id, CancellationToken.None);
        Assert.Equal(2, process!.Sections.Select(s => s.Data).OfType<ProcessTrackingDetailsSection>().Single().Rows.Count(r => r.Name == "subEvents.clarification"));

        // Twenty days asked, so the Approval row of SLA & Performance says how much of it was paused.
        var sla = await tracking.ServiceProvider.GetRequiredService<IRequestDetails>().GetSlaAsync(id, CancellationToken.None);
        var approval = Assert.Single(sla!.Sections.Select(s => s.Data).OfType<StepPerformanceSection>().Single().Rows, r => r.PausedDays is not null);
        Assert.InRange(approval.PausedDays!.Value, 8m, 16m); // the holidays between depend on today
    }

    [DatabaseFact]
    public async Task TheDatabase_RefusesASecondOpenQuestion_AndAnotherCompanysRecipient()
    {
        var id = await SubmittedRequestAsync(70);
        var clarification = await AskedAsync(id, database.DemoUserId);
        Assert.Equal(UniqueViolation, await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            INSERT INTO "RequestClarifications" ("ClientId", "MedicalRequestId", "Status", "Round", "ReasonCode", "RequestedBy", "DraftAttachmentIds", "DraftCrewUpdate",
                "ThreadId", "MessageId", "SentAt", "DueAt", "AnsweredWithRevision", "CreatedAt")
            SELECT "ClientId", "MedicalRequestId", 'Open', 2, "ReasonCode", "RequestedBy", "DraftAttachmentIds", FALSE, "ThreadId", "MessageId", now(), now(), FALSE, now()
            FROM "RequestClarifications" WHERE "Id" = {clarification}
            """));
        Assert.Equal("23503", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            INSERT INTO "RequestClarificationRecipients" ("ClientId", "ClarificationId", "UserId", "CreatedAt") VALUES ({database.NewClientId}, {clarification}, {database.DemoUserId}, now())
            """));
    }
}
