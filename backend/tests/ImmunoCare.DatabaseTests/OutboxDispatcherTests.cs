using System.Collections.Concurrent;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.Notifications;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// The outbox dispatcher (outbox-dispatcher.md) on PostgreSQL, on the runtime account: real requests' messages, several
/// dispatchers at once, a failure half-way, retries, the clients kept apart, and the migration's backlog.
/// </summary>
public sealed partial class RequestActionApprovalTests
{
    /// <summary>One message, as the worker does it: a scope without a client or a user.</summary>
    private async Task<OutboxDispatch?> DispatchNextAsync()
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IOutboxDispatcher>().DispatchNextAsync(CancellationToken.None);
    }

    private async Task<List<OutboxDispatch>> DispatchAllAsync()
    {
        var done = new List<OutboxDispatch>();
        while (await DispatchNextAsync() is { } dispatch)
        {
            done.Add(dispatch);
        }

        return done;
    }

    /// <summary>The dispatcher's notices about a request, as "user:kind", oldest first.</summary>
    private async Task<string[]> DispatchedAsync(int requestId) =>
        (await database.ScalarAsync<string>($"""
            SELECT COALESCE(string_agg("UserId" || ':' || "Kind", ',' ORDER BY "Id"), '') FROM "InAppNotifications"
            WHERE "MedicalRequestId" = {requestId} AND "OutboxMessageId" IS NOT NULL
            """)).Split(',', StringSplitOptions.RemoveEmptyEntries);

    private Task<int> InsertMessageAsync(int clientId, string type, string payload, string occurredAt = "now()") => database.ScalarAsync<int>($"""
        INSERT INTO "OutboxMessages" ("ClientId", "Type", "PayloadVersion", "Payload", "OccurredAt", "Attempts", "CreatedAt")
        VALUES ({clientId}, '{type}', 1, '{payload}', {occurredAt}, 0, now()) RETURNING "Id"
        """);

    private Task<string> MessageStateAsync(int messageId) => database.ScalarAsync<string>($"""
        SELECT COALESCE("Outcome", 'waiting') || ':' || "Attempts" || ':' || COALESCE("LastError", '') FROM "OutboxMessages" WHERE "Id" = {messageId}
        """);

    /// <summary>The request's responsible person.</summary>
    private async Task AssignAsync(int requestId, int userId) =>
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            INSERT INTO "MedicalRequestAssignments" ("ClientId", "MedicalRequestId", "AssigneeUserId", "AssignedBy", "AssignedAt", "IdempotencyKey", "CreatedAt")
            VALUES ({database.DemoClientId}, {requestId}, {userId}, {database.DemoUserId}, now(), gen_random_uuid(), now())
            """));

    [DatabaseFact]
    public async Task ARequestsMessages_BecomeNotices_ForTheRightPeople_Once()
    {
        await DispatchAllAsync();
        var id = await SubmittedRequestAsync(70);

        // Submitted: everyone who can approve, never the submitter (who can too, but not their own).
        Assert.Contains(await DispatchAllAsync(), d => d is { Type: "MedicalRequestSubmitted", Outcome: OutboxOutcome.Notified });
        var submitted = await DispatchedAsync(id);
        Assert.Contains($"{medicalOfficerId}:RequestSubmitted", submitted);
        Assert.DoesNotContain($"{database.DemoUserId}:RequestSubmitted", submitted);
        Assert.DoesNotContain($"{viewerId}:RequestSubmitted", submitted);

        // Assigned, then approved: the requester and the responsible person, not the approver.
        await AssignAsync(id, coordinatorId);
        await database.VerifyDocumentsAsync(id, medicalOfficerId);
        await using (var scope = Demo(medicalOfficerId, Permissions.MedicalRequestsApprove))
        {
            await Decisions(scope.ServiceProvider).ApproveAsync(id, new(await VersionAsync(id), null), Guid.NewGuid().ToString(), CancellationToken.None);
        }

        Assert.Equal(new[] { 2 }, (await DispatchAllAsync()).Select(d => d.Notified));
        string[] approved = [$"{database.DemoUserId}:RequestApproved", $"{coordinatorId}:RequestApproved"];
        Assert.Equal(approved, (await DispatchedAsync(id)).Except(submitted));

        // An approved cancellation: its requester got ApprovalDecided, so only the responsible person hears it here.
        var change = await SubmitCancellationAsync(id);
        var instance = change.ApprovalInstanceId!.Value;
        await DecideAsync(hrManagerId, instance, 1, ApprovalDecisionKind.Approved, new(await InstanceVersionAsync(instance)));
        await DecideAsync(manningManagerId, instance, 2, ApprovalDecisionKind.Approved, new(await InstanceVersionAsync(instance)));
        await DecideAsync(coordinatorId, instance, 3, ApprovalDecisionKind.Acknowledged, new(await InstanceVersionAsync(instance)));
        Assert.Equal("Cancelled", await database.ScalarAsync<string>($"""SELECT "Stage" FROM "MedicalRequests" WHERE "Id" = {id}"""));
        Assert.Equal(1L, await CountAsync($"""
            SELECT count(*) FROM "OutboxMessages" WHERE "Type" = 'MedicalRequestCancelled' AND ("Payload" ->> 'requestId')::int = {id}
              AND ("Payload" ->> 'changeRequestId')::int = {change.ChangeRequestId} AND "PayloadVersion" = 2
            """));
        // The coordinator took the last step, so did it: nobody is left.
        Assert.Contains(await DispatchAllAsync(), d => d is { Type: "MedicalRequestCancelled", Outcome: OutboxOutcome.NoRecipients });
        Assert.Equal(1L, await CountAsync($"""
            SELECT count(*) FROM "InAppNotifications" WHERE "MedicalRequestId" = {id} AND "UserId" = {database.DemoUserId} AND "Kind" = 'ApprovalDecided'
            """));

        // A second look finds nothing, and the bell shows the notice.
        var all = await DispatchedAsync(id);
        Assert.Empty(await DispatchAllAsync());
        Assert.Equal(all, await DispatchedAsync(id));
        Assert.Contains((await InboxAsync(database.DemoUserId)).Items, i => i.RequestId == id && i.Kind == NotificationKind.RequestApproved && i.ByName is null);
    }

    [DatabaseFact]
    public async Task SeveralDispatchers_ShareTheMessages_AndSendEachOnce()
    {
        var id = await ApprovedRequestAsync(71);
        await DispatchAllAsync();
        var payload = $$"""{"requestId": {{id}}, "clientId": {{database.DemoClientId}}}""";
        var messages = new List<int>();
        for (var i = 0; i < 40; i++)
        {
            messages.Add(await InsertMessageAsync(database.DemoClientId, "MedicalRequestScheduled", payload));
        }

        var taken = new ConcurrentBag<int>();
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(async () =>
        {
            foreach (var dispatch in await DispatchAllAsync())
            {
                taken.Add(dispatch.MessageId);
            }
        })));
        // A dispatcher stops when every message left is locked by the others, so one more look is the honest end.
        Assert.Empty(await DispatchAllAsync());

        Assert.Equal(messages, taken.Order());
        Assert.Equal(40L, await CountAsync($"""SELECT count(*) FROM "InAppNotifications" WHERE "MedicalRequestId" = {id} AND "Kind" = 'RequestScheduled'"""));

        // The database refuses a second notice for the same message and person, whoever writes it.
        Assert.Equal(UniqueViolation, await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString, $"""
            INSERT INTO "InAppNotifications" ("ClientId", "UserId", "Kind", "MedicalRequestId", "OutboxMessageId", "CreatedAt")
            VALUES ({database.DemoClientId}, {database.DemoUserId}, 'RequestScheduled', {id}, {messages[0]}, now())
            """));
    }

    [DatabaseFact]
    public async Task AMessageAnotherInstanceHolds_IsSkipped_AndFreeAgainWhenThatInstanceDies()
    {
        var id = await ApprovedRequestAsync(72);
        await DispatchAllAsync();
        var message = await InsertMessageAsync(database.DemoClientId, "MedicalRequestScheduled", $$"""{"requestId": {{id}}, "clientId": {{database.DemoClientId}}}""");

        await using (var scope = services.CreateAsyncScope())
        {
            var held = await scope.ServiceProvider.GetRequiredService<IOutboxDispatchStore>().ClaimAsync(OutboxRules.Handled, DateTimeOffset.UtcNow, CancellationToken.None);
            Assert.Equal(message, held!.Message.Id);
            Assert.Null(await DispatchNextAsync());
            await held.DisposeAsync();
        }

        Assert.Equal((message, OutboxOutcome.Notified), ((await DispatchNextAsync())!.MessageId, OutboxOutcome.Notified));
    }

    [DatabaseFact]
    public async Task AFailureHalfWay_LeavesNoNotice_AndTheRetrySendsItOnce()
    {
        var id = await ApprovedRequestAsync(73);
        await DispatchAllAsync();
        var message = await InsertMessageAsync(database.DemoClientId, "MedicalRequestScheduled", $$"""{"requestId": {{id}}, "clientId": {{database.DemoClientId}}}""");

        // Fails at the end of the transaction, when the notice is already inserted.
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, """
            CREATE FUNCTION test_outbox_fails() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN
                IF EXISTS (SELECT 1 FROM "InAppNotifications" WHERE "OutboxMessageId" = NEW."OutboxMessageId") THEN RAISE EXCEPTION 'Santos' USING ERRCODE = '40001'; END IF;
                RETURN NULL; END $$;
            CREATE CONSTRAINT TRIGGER "TR_Test_OutboxFails" AFTER INSERT ON "InAppNotifications" DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION test_outbox_fails();
            """));
        int last;
        try
        {
            var failed = await DispatchNextAsync();
            Assert.Equal((message, (OutboxOutcome?)null, "PostgresException 40001"), (failed!.MessageId, failed.Outcome, failed.Error));
            Assert.Equal("waiting:1:PostgresException 40001", await MessageStateAsync(message));
            Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "InAppNotifications" WHERE "OutboxMessageId" = {message}"""));

            // Not due yet; and at the last attempt it has failed for good.
            Assert.Null(await DispatchNextAsync());
            last = await InsertMessageAsync(database.DemoClientId, "MedicalRequestCompleted", $$"""{"requestId": {{id}}, "clientId": {{database.DemoClientId}}}""");
            await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "OutboxMessages" SET "Attempts" = 5 WHERE "Id" = {last}""");
            Assert.Equal(OutboxOutcome.Failed, (await DispatchNextAsync())!.Outcome);
            Assert.Equal("Failed:6:PostgresException 40001", await MessageStateAsync(last));
        }
        finally
        {
            Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, """
                DROP TRIGGER "TR_Test_OutboxFails" ON "InAppNotifications"; DROP FUNCTION test_outbox_fails();
                """));
        }

        await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "OutboxMessages" SET "NextAttemptAt" = now() - interval '1 second' WHERE "Id" = {message}""");
        Assert.Equal(OutboxOutcome.Notified, Assert.Single(await DispatchAllAsync()).Outcome);
        Assert.Equal([$"{database.DemoUserId}:RequestScheduled"], (await DispatchedAsync(id)).Where(n => n.EndsWith("Scheduled", StringComparison.Ordinal)));

        // Trying a failed one again, as docs/operations/notifications.md says; half of it is refused.
        Assert.Equal("23514", await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "OutboxMessages" SET "ProcessedAt" = NULL WHERE "Id" = {last}"""));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            UPDATE "OutboxMessages" SET "ProcessedAt" = NULL, "Outcome" = NULL, "Attempts" = 0, "NextAttemptAt" = NULL WHERE "Id" = {last} AND "Outcome" = 'Failed'
            """));
        Assert.Equal((last, OutboxOutcome.Notified), ((await DispatchNextAsync())!.MessageId, OutboxOutcome.Notified));
        Assert.Contains($"{database.DemoUserId}:RequestCompleted", await DispatchedAsync(id));
    }

    [DatabaseFact]
    public async Task Clients_AreKeptApart()
    {
        var id = await ApprovedRequestAsync(74);
        await DispatchAllAsync();
        var before = await DispatchedAsync(id);

        // Another client's message naming this client's request finds no such request; one naming another client is refused.
        var foreign = await InsertMessageAsync(database.NewClientId, "MedicalRequestScheduled", $$"""{"requestId": {{id}}, "clientId": {{database.NewClientId}}}""");
        var mixed = await InsertMessageAsync(database.NewClientId, "MedicalRequestScheduled", $$"""{"requestId": {{id}}, "clientId": {{database.DemoClientId}}}""");
        await DispatchAllAsync();

        Assert.Equal(("NoRecipients:0:", "Failed:1:client-mismatch"), (await MessageStateAsync(foreign), await MessageStateAsync(mixed)));
        Assert.Equal(before, await DispatchedAsync(id));

        // The database itself refuses a notice from another client's message.
        Assert.Equal("23503", await TestDatabase.TryExecuteAsync(database.RuntimeConnectionString, $"""
            INSERT INTO "InAppNotifications" ("ClientId", "UserId", "Kind", "MedicalRequestId", "OutboxMessageId", "CreatedAt")
            VALUES ({database.DemoClientId}, {database.DemoUserId}, 'RequestScheduled', {id}, {foreign}, now())
            """));
    }

    [DatabaseFact]
    public async Task PeopleWhoLeft_OrLostAccess_AreNotTold()
    {
        var id = await ApprovedRequestAsync(75);
        await DispatchAllAsync();
        await AssignAsync(id, coordinatorId);
        // Named as responsible, but their role can't open requests (any more).
        var closed = await ApprovedRequestAsync(77);
        await DispatchAllAsync();
        await AssignAsync(closed, viewerId);
        await using (var scope = services.CreateAsyncScope())
        {
            Assert.Equal(0, (await scope.ServiceProvider.GetRequiredService<IOutboxDispatchStore>().BacklogAsync(OutboxRules.Handled, CancellationToken.None)).Waiting);
        }

        var payload = $$"""{"requestId": {{id}}, "clientId": {{database.DemoClientId}}}""";
        await InsertMessageAsync(database.DemoClientId, "MedicalRequestScheduled", payload);
        await using (var scope = services.CreateAsyncScope())
        {
            var backlog = await scope.ServiceProvider.GetRequiredService<IOutboxDispatchStore>().BacklogAsync(OutboxRules.Handled, CancellationToken.None);
            Assert.Equal(1, backlog.Waiting);
            Assert.NotNull(backlog.OldestAt);
        }

        await DispatchAllAsync();
        Assert.Contains($"{coordinatorId}:RequestScheduled", await DispatchedAsync(id));

        await InsertMessageAsync(database.DemoClientId, "MedicalRequestScheduled", $$"""{"requestId": {{closed}}, "clientId": {{database.DemoClientId}}}""");
        await DispatchAllAsync();
        Assert.Equal([$"{database.DemoUserId}:RequestScheduled"], (await DispatchedAsync(closed)).Where(n => n.EndsWith("Scheduled", StringComparison.Ordinal)));

        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "Users" SET "IsActive" = false WHERE "Id" = {coordinatorId}"""));
        await InsertMessageAsync(database.DemoClientId, "MedicalRequestCompleted", payload);
        await DispatchAllAsync();
        Assert.Equal([$"{database.DemoUserId}:RequestCompleted"], (await DispatchedAsync(id)).Where(n => n.EndsWith("Completed", StringComparison.Ordinal)));
    }

    [DatabaseFact]
    public async Task TheMigration_ClosesTheBacklogUnsent_AndLeavesTheCrewsMessagesWaiting()
    {
        var id = await ApprovedRequestAsync(76);
        await DispatchAllAsync();
        // Going back takes the dispatcher's and the clarifications' notices, which the version before can't read, and no others.
        var notices = await CountAsync("""SELECT count(*) FROM "InAppNotifications" WHERE "OutboxMessageId" IS NULL AND "Kind" NOT LIKE 'Clarification%'""");

        int recent, old, crew, reminder;
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Infrastructure.Persistence.ImmunoCareDbContext>();
            var migrator = Microsoft.EntityFrameworkCore.Infrastructure.AccessorExtensions.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>(db);
            var migrations = Microsoft.EntityFrameworkCore.RelationalDatabaseFacadeExtensions.GetMigrations(db.Database).ToList();
            await migrator.MigrateAsync(migrations[migrations.FindIndex(m => m.EndsWith("_OutboxDispatcher", StringComparison.Ordinal)) - 1]);

            // As the version before left them.
            var payload = $$"""{"requestId": {{id}}, "clientId": {{database.DemoClientId}}}""";
            recent = await InsertMessageAsync(database.DemoClientId, "MedicalRequestScheduled", payload);
            old = await InsertMessageAsync(database.DemoClientId, "MedicalRequestCompleted", payload, "now() - interval '20 days'");
            crew = await InsertMessageAsync(database.DemoClientId, "CrewUpdateRequested", payload);
            reminder = await InsertMessageAsync(database.DemoClientId, "CrewReminderRequested", payload);

            await migrator.MigrateAsync();
            await scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>().GrantRuntimeAccessAsync(database.RuntimeRole, CancellationToken.None);
        }

        NpgsqlConnection.ClearAllPools();
        Assert.Empty(await DispatchAllAsync());

        Assert.Equal(("Backlog:0:", "Backlog:0:"), (await MessageStateAsync(recent), await MessageStateAsync(old)));
        Assert.Equal(("waiting:0:", "waiting:0:"), (await MessageStateAsync(crew), await MessageStateAsync(reminder)));
        Assert.Equal(notices, await CountAsync("""SELECT count(*) FROM "InAppNotifications" """));

        // Written after the migration: sent, unless it is too old by the time a dispatcher runs.
        var expired = await InsertMessageAsync(database.DemoClientId, "MedicalRequestScheduled", $$"""{"requestId": {{id}}, "clientId": {{database.DemoClientId}}}""", "now() - interval '73 hours'");
        var fresh = await InsertMessageAsync(database.DemoClientId, "MedicalRequestScheduled", $$"""{"requestId": {{id}}, "clientId": {{database.DemoClientId}}}""");
        await DispatchAllAsync();
        Assert.Equal(("Expired:0:", "Notified:0:"), (await MessageStateAsync(expired), await MessageStateAsync(fresh)));
    }
}
