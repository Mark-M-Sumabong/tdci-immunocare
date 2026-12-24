using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Communication;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// The header bell, Module F1 (medical-request-actions.md, Part 2), on PostgreSQL: an approval's notices with the step
/// that waits, marking read in bulk on the runtime account, and what a viewer may not see left out of both the list and
/// the count.
/// </summary>
public sealed partial class RequestActionApprovalTests
{
    private async Task<InboxView> InboxAsync(int userId, params string[] permissions)
    {
        await using var scope = Demo(userId, permissions);
        return (await scope.ServiceProvider.GetRequiredService<INotificationInbox>().ReadAsync(null, CancellationToken.None))!;
    }

    private async Task<int> MarkReadAsync(int userId, InboxReadInput input)
    {
        await using var scope = Demo(userId);
        return (await scope.ServiceProvider.GetRequiredService<INotificationInbox>().MarkReadAsync(input, CancellationToken.None))!.Unread;
    }

    [DatabaseFact]
    public async Task TheInbox_ShowsWhatWaits_AndIsMarkedReadByItsUserOnly()
    {
        var id = await ApprovedRequestAsync(31);
        var submitted = await SubmitCancellationAsync(id);
        var instanceId = submitted.ApprovalInstanceId!.Value;

        var before = await InboxAsync(hrManagerId);
        var notice = before.Items[0];
        Assert.Equal((id, NotificationKind.ApprovalRequested, ChangeRequestKind.Cancellation, ChangeRequestStatus.PendingApproval, true, false),
            (notice.RequestId, notice.Kind, notice.ChangeKind!.Value, notice.ChangeStatus!.Value, notice.AwaitsYou, notice.Read));
        Assert.StartsWith("IMC-REQ-", notice.RequestNumber, StringComparison.Ordinal);
        Assert.Equal(await CountAsync($"""SELECT count(*) FROM "InAppNotifications" WHERE "UserId" = {hrManagerId} AND "ReadAt" IS NULL"""), before.Unread);

        await DecideAsync(hrManagerId, instanceId, 1, ApprovalDecisionKind.Approved, new(await InstanceVersionAsync(instanceId)));
        Assert.False((await InboxAsync(hrManagerId)).Items.Single(i => i.Id == notice.Id).AwaitsYou);

        await MarkReadAsync(manningManagerId, new InboxReadInput([notice.Id], null));
        Assert.False((await InboxAsync(hrManagerId)).Items.Single(i => i.Id == notice.Id).Read);
        Assert.Equal(before.Unread - 1, await MarkReadAsync(hrManagerId, new InboxReadInput([notice.Id], null)));
        Assert.Equal(hrManagerId, await database.ScalarAsync<int>($"""SELECT "ModifiedBy" FROM "InAppNotifications" WHERE "Id" = {notice.Id} AND "ReadAt" IS NOT NULL"""));

        var others = await InboxAsync(manningManagerId);
        Assert.True(others.Unread > 0);
        Assert.Equal(0, await MarkReadAsync(manningManagerId, new InboxReadInput(null, others.Items[0].Id)));
    }

    [DatabaseFact]
    public async Task NoticesAboutMessages_FollowTheCommunicationAndClinicalPermissions_AndClosedDoorsLeaveNone()
    {
        var id = await ApprovedRequestAsync(32);
        var threads = new Dictionary<string, int>();
        foreach (var sensitivity in new[] { "Standard", "Clinical" })
        {
            threads[sensitivity] = await database.ScalarAsync<int>($"""
                INSERT INTO "CommunicationThreads" ("ClientId", "MedicalRequestId", "Subject", "Audience", "Sensitivity", "Status", "CreatedAt")
                VALUES ({database.DemoClientId}, {id}, 'Inbox', 'InternalTeam', '{sensitivity}', 'Open', now()) RETURNING "Id"
                """);
            await database.ScalarAsync<int>($"""
                INSERT INTO "InAppNotifications" ("ClientId", "UserId", "Kind", "MedicalRequestId", "ThreadId", "CreatedAt", "CreatedBy")
                VALUES ({database.DemoClientId}, {medicalOfficerId}, 'Mention', {id}, {threads[sensitivity]}, now(), {database.DemoUserId}) RETURNING "Id"
                """);
        }

        async Task<(int Shown, int Unread)> Seen(params string[] permissions)
        {
            var inbox = await InboxAsync(medicalOfficerId, permissions);
            return (inbox.Items.Count(i => i.RequestId == id), inbox.Unread);
        }

        var all = await Seen(Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewCommunication, Permissions.MedicalRequestsViewClinicalDocuments);
        var standard = await Seen(Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewCommunication);
        var none = await Seen(Permissions.MedicalRequestsApprove);
        Assert.Equal((2, 1, 0), (all.Shown, standard.Shown, none.Shown));
        Assert.Equal((all.Unread - 1, all.Unread - 2), (standard.Unread, none.Unread));

        // Without the approve permission the request itself is closed to them, and its notices with it.
        Assert.Equal((0, 0), await Seen(Permissions.MedicalRequestsViewCommunication, Permissions.MedicalRequestsViewClinicalDocuments));
    }
}
