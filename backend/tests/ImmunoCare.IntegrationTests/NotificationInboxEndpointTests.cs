using System.Net;
using System.Text.Json;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Communication;
using static ImmunoCare.IntegrationTests.ChangeRequestWorld;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// The header bell, Module F1 (medical-request-actions.md, Part 2): the notices an approval leaves across its levels,
/// which of them still wait for the user, marking them read, the paging, and what the answer never holds.
/// </summary>
public sealed partial class ChangeRequestEndpointTests
{
    private const string Inbox = "/api/me/notifications/inbox";

    private static async Task<JsonElement> InboxOf(Host host, int userId, string query = "") => await Json(await As(host, userId).GetAsync(Inbox + query));

    private static JsonElement[] Items(JsonElement inbox) => [.. inbox.GetProperty("items").EnumerateArray()];

    private static async Task<int> MarkRead(Host host, int userId, object body) =>
        (await Json(await Send(As(host, userId), HttpMethod.Post, $"{Inbox}/read", body))).GetProperty("unread").GetInt32();

    [Fact]
    public async Task AnApproversNotice_AwaitsThem_UntilTheyDecide_AndTheRequesterHearsTheOutcome()
    {
        await using var host = Start();
        var (_, instanceId, version) = await SubmitAsync(host);

        var waiting = await InboxOf(host, HrManager);
        Assert.Equal(1, waiting.GetProperty("unread").GetInt32());
        var item = Assert.Single(Items(waiting));
        Assert.Equal(("ApprovalRequested", RequestId, "Cancellation", "PendingApproval", true, false),
            (item.GetProperty("kind").GetString(), item.GetProperty("requestId").GetInt32(), item.GetProperty("changeKind").GetString(),
             item.GetProperty("changeStatus").GetString(), item.GetProperty("awaitsYou").GetBoolean(), item.GetProperty("read").GetBoolean()));
        Assert.Empty(Items(await InboxOf(host, ManningManager)));

        // Decided at level 1: the change still waits, but no longer for the HR Manager.
        var first = await Json(await Decide(host, HrManager, instanceId, 1, "approve", new { version }));
        item = Assert.Single(Items(await InboxOf(host, HrManager)));
        Assert.Equal(("PendingApproval", false), (item.GetProperty("changeStatus").GetString(), item.GetProperty("awaitsYou").GetBoolean()));
        Assert.True(Assert.Single(Items(await InboxOf(host, ManningManager))).GetProperty("awaitsYou").GetBoolean());

        await Json(await Decide(host, ManningManager, instanceId, 2, "reject",
            new { version = first.GetProperty("approvalVersion").GetUInt32(), reasonCode = "information-missing" }));
        item = Assert.Single(Items(await InboxOf(host, Requester)));
        Assert.Equal(("ApprovalDecided", "Rejected", false),
            (item.GetProperty("kind").GetString(), item.GetProperty("changeStatus").GetString(), item.GetProperty("awaitsYou").GetBoolean()));

        // Codes and the request's number only.
        var text = await As(host, Requester).GetStringAsync(Inbox);
        Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
        Assert.DoesNotContain("reason", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Notices_AreMarkedRead_ByTheirOwnUserOnly()
    {
        await using var host = Start();
        await SubmitAsync(host);
        var id = Assert.Single(Items(await InboxOf(host, HrManager))).GetProperty("id").GetInt32();

        // Someone else's id is ignored, whoever sends it.
        Assert.Equal(0, await MarkRead(host, ManningManager, new { ids = new[] { id } }));
        Assert.Equal(0, await MarkRead(host, OtherClientUser, new { upTo = int.MaxValue }));
        Assert.Equal(1, (await InboxOf(host, HrManager)).GetProperty("unread").GetInt32());

        Assert.Equal(0, await MarkRead(host, HrManager, new { ids = new[] { id } }));
        Assert.Equal(0, await MarkRead(host, HrManager, new { ids = new[] { id } }));
        Assert.True(Assert.Single(Items(await InboxOf(host, HrManager))).GetProperty("read").GetBoolean());
    }

    [Fact]
    public async Task TheInbox_ComesInPages_AndIsMarkedReadUpToWhatWasSeen()
    {
        await using var host = Start();
        for (var i = 0; i < 25; i++)
        {
            host.World.Notifications.Add(new InAppNotification
            {
                Id = 1000 + i, ClientId = Client, UserId = Requester, Kind = NotificationKind.EscalationUpdated, MedicalRequestId = RequestId,
            });
        }

        var first = await InboxOf(host, Requester);
        Assert.Equal((25, 20, 1005), (first.GetProperty("unread").GetInt32(), Items(first).Length, first.GetProperty("nextBefore").GetInt32()));
        var rest = await InboxOf(host, Requester, "?before=1005");
        Assert.Equal((5, JsonValueKind.Null), (Items(rest).Length, rest.GetProperty("nextBefore").ValueKind));

        // One that arrives after the page was read stays unread.
        host.World.Notifications.Add(new InAppNotification
        {
            Id = 2000, ClientId = Client, UserId = Requester, Kind = NotificationKind.EscalationUpdated, MedicalRequestId = RequestId,
        });
        Assert.Equal(1, await MarkRead(host, Requester, new { upTo = 1024 }));
    }

    [Theory]
    [InlineData(NotificationKind.RequestSubmitted)]
    [InlineData(NotificationKind.RequestApproved)]
    [InlineData(NotificationKind.RequestRejected)]
    [InlineData(NotificationKind.RequestScheduled)]
    [InlineData(NotificationKind.RequestRescheduled)]
    [InlineData(NotificationKind.RequestCancelled)]
    [InlineData(NotificationKind.RequestEdited)]
    [InlineData(NotificationKind.RequestResultsUpdated)]
    [InlineData(NotificationKind.RequestCompleted)]
    public async Task ADispatchedNotice_SaysOnlyWhatHappened_ToWhichRequest(NotificationKind kind)
    {
        await using var host = Start();
        host.World.Notifications.Add(new InAppNotification
        {
            Id = 1000, ClientId = Client, UserId = Requester, Kind = kind, MedicalRequestId = RequestId, OutboxMessageId = 5,
        });

        var item = Assert.Single(Items(await InboxOf(host, Requester)));

        Assert.Equal((kind.ToString(), RequestId), (item.GetProperty("kind").GetString(), item.GetProperty("requestId").GetInt32()));
        Assert.All(new[] { "changeKind", "changeStatus", "byName" }, name => Assert.Equal(JsonValueKind.Null, item.GetProperty(name).ValueKind));
        Assert.False(item.GetProperty("awaitsYou").GetBoolean());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"ids":[]}""")]
    [InlineData("""{"ids":[1],"upTo":2}""")]
    [InlineData("""{"upTo":0}""")]
    public async Task MarkingRead_NeedsEitherIdsOrUpTo(string body)
    {
        await using var host = Start();
        Assert.Equal(HttpStatusCode.BadRequest, (await Send(As(host, Requester), HttpMethod.Post, $"{Inbox}/read", JsonDocument.Parse(body).RootElement)).StatusCode);
    }

    [Fact]
    public async Task TheInbox_NeedsTheViewPermission()
    {
        await using var host = Start();
        var client = host.App.CreateClient().SignedInAs(Requester, Client, []);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Inbox)).StatusCode);
    }

    /// <summary>Notices are about requests, crew records and clearances, so each of their permissions opens the bell.</summary>
    [Theory]
    [InlineData(Permissions.CrewRecordsView)]
    [InlineData(Permissions.CrewRecordsVerifyClearance)]
    public async Task TheInbox_AlsoOpensForCrewRecords(string permission)
    {
        await using var host = Start();
        var client = host.App.CreateClient().SignedInAs(Requester, Client, [permission]);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Inbox)).StatusCode);
    }
}
