using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.Communication;

/// <summary>The pure rules of the Notes &amp; Communication tab (B3 to B8) and the domain's own checks.</summary>
public sealed class CommunicationRulesTests
{
    private static readonly DateTimeOffset Posted = new(2026, 12, 23, 2, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("The blood results came back", true)]
    [InlineData("Drug test is scheduled", true)]
    [InlineData("Crew is UNFIT for now", true)]
    [InlineData("HIV and hepatitis screening", true)]
    [InlineData("Please bring your passport and two photos", false)]
    [InlineData("Resultant schedule moved", false)]
    [InlineData("The lab called", true)]
    public void ClinicalKeywords_MatchWholeWords(string text, bool expected)
    {
        Assert.Equal(expected, ClinicalKeywords.Match(text));
    }

    [Fact]
    public void TheClinicalWarning_IsForStandardThreadsOnly()
    {
        Assert.True(CommunicationRules.LooksClinical(ThreadSensitivity.Standard, "results are positive"));
        Assert.False(CommunicationRules.LooksClinical(ThreadSensitivity.Clinical, "results are positive"));
    }

    [Fact]
    public void AClinicalThread_IsVisibleOnlyWithClinicalAccess()
    {
        Assert.True(CommunicationRules.CanSee(ThreadSensitivity.Standard, canViewClinical: false));
        Assert.False(CommunicationRules.CanSee(ThreadSensitivity.Clinical, canViewClinical: false));
        Assert.True(CommunicationRules.CanSee(ThreadSensitivity.Clinical, canViewClinical: true));
    }

    [Theory]
    [InlineData(MedicalRequestStage.Approved, ThreadAudience.Clinic, false, true)]
    [InlineData(MedicalRequestStage.Completed, ThreadAudience.InternalTeam, false, true)]
    [InlineData(MedicalRequestStage.Completed, ThreadAudience.Clinic, false, false)]
    [InlineData(MedicalRequestStage.Cancelled, ThreadAudience.Crew, false, false)]
    [InlineData(MedicalRequestStage.Rejected, ThreadAudience.Approver, false, false)]
    [InlineData(MedicalRequestStage.Completed, ThreadAudience.Clinic, true, true)]
    public void ClosedRequests_AllowInternalPostsAndRecordedMessagesOnly(MedicalRequestStage stage, ThreadAudience audience, bool recorded, bool allowed)
    {
        Assert.Equal(allowed, CommunicationRules.MayPost(audience, stage, recorded));
    }

    [Fact]
    public void OutgoingUpdates_AreRefusedOnClosedRequests()
    {
        Assert.True(CommunicationRules.MaySendOutgoing(MedicalRequestStage.InProgress));
        Assert.False(CommunicationRules.MaySendOutgoing(MedicalRequestStage.Completed));
    }

    [Fact]
    public void Unread_CountsNewerMessagesByOthers_NotRetracted()
    {
        var messages = new[] { (1, 7, false), (2, 9, false), (3, 7, false), (4, 9, true), (5, 9, false) };

        Assert.Equal(2, CommunicationRules.Unread(messages, lastReadMessageId: 1, userId: 7));
        Assert.Equal(1, CommunicationRules.Unread(messages, lastReadMessageId: 2, userId: 7));
        Assert.Equal(2, CommunicationRules.Unread(messages, lastReadMessageId: null, userId: 9));
    }

    [Fact]
    public void Mentions_AreLimitedToUsersWhoCanReadTheThread()
    {
        MentionCandidate[] candidates =
        [
            new(1, Active: true, CanOpenRequest: true, CanViewCommunication: true, CanViewClinical: true),
            new(2, Active: true, CanOpenRequest: true, CanViewCommunication: true, CanViewClinical: false),
            new(3, Active: false, CanOpenRequest: true, CanViewCommunication: true, CanViewClinical: true),
            new(4, Active: true, CanOpenRequest: false, CanViewCommunication: true, CanViewClinical: true),
            new(5, Active: true, CanOpenRequest: true, CanViewCommunication: false, CanViewClinical: true),
        ];

        Assert.Equal(new HashSet<int> { 1, 2 }, CommunicationRules.Eligible(candidates, ThreadSensitivity.Standard));
        Assert.Equal(new HashSet<int> { 1 }, CommunicationRules.Eligible(candidates, ThreadSensitivity.Clinical));
    }

    [Fact]
    public void AMessage_CanBeEditedByItsAuthor_WithinFifteenMinutes()
    {
        var message = new CommunicationMessage { Id = 5, Body = "Hello", ActorUserId = 7, PostedAt = Posted };

        Assert.True(message.CanEdit(7, Posted.AddMinutes(15)));
        Assert.False(message.CanEdit(7, Posted.AddMinutes(15).AddSeconds(1)));
        Assert.False(message.CanEdit(8, Posted.AddMinutes(1)));

        var revision = message.Edit("Hello again", looksClinical: false, by: 7, at: Posted.AddMinutes(3));
        Assert.Equal(("Hello", 5, 7), (revision.Body, revision.MessageId, revision.RevisedBy));
        Assert.Equal(("Hello again", Posted.AddMinutes(3)), (message.Body, message.EditedAt!.Value));
    }

    [Fact]
    public void ARetractedMessage_KeepsItsBody_AndCantBeEditedOrRetractedAgain()
    {
        var message = new CommunicationMessage { Body = "Wrong thread", ActorUserId = 7, PostedAt = Posted };

        Assert.False(message.CanRetract(8));
        message.Retract(7, Posted.AddHours(5));

        Assert.Equal("Wrong thread", message.Body);
        Assert.False(message.CanRetract(7));
        Assert.False(message.CanEdit(7, Posted.AddMinutes(1)));
    }

    [Fact]
    public void Sensitivity_CanOnlyBeRaised()
    {
        var thread = new CommunicationThread { Subject = "x", Sensitivity = ThreadSensitivity.Clinical };

        Assert.False(thread.ChangeSensitivity(ThreadSensitivity.Standard));
        Assert.Equal(ThreadSensitivity.Clinical, thread.Sensitivity);
    }

    [Fact]
    public void TheReadMarker_OnlyMovesForward()
    {
        var read = new CommunicationRead { LastReadMessageId = 10 };

        Assert.False(read.Advance(8, Posted));
        Assert.True(read.Advance(12, Posted));
        Assert.Equal(12, read.LastReadMessageId);
    }

    [Fact]
    public void OnlyActions_HaveADoneState()
    {
        var note = new CommunicationNoteItem { Kind = NoteItemKind.KeyNote, Text = "x" };
        var action = new CommunicationNoteItem { Kind = NoteItemKind.Action, Text = "x" };

        Assert.False(note.SetDone(true, 7, Posted));
        Assert.True(action.SetDone(true, 7, Posted));
        Assert.Equal((Posted, 7), (action.DoneAt!.Value, action.DoneBy!.Value));
        action.SetDone(false, 7, Posted);
        Assert.Null(action.DoneAt);
    }

    [Fact]
    public void TheNotesTab_NeedsViewCommunication_AndNoOtherTabChanges()
    {
        var without = new RequestViewerContext(false, false, false, true, CanViewAuditTrail: true, CanViewCost: true);
        var with = without with { CanViewCommunication = true };

        Assert.Equal(
            [RequestDetailTabs.Overview, RequestDetailTabs.RequestDetails, RequestDetailTabs.Documents, RequestDetailTabs.ProcessTracking,
             RequestDetailTabs.Sla, RequestDetailTabs.CostCoverage, RequestDetailTabs.AuditTrail],
            RequestDetailTabs.Visible(without));
        Assert.Equal(RequestDetailTabs.All, RequestDetailTabs.Visible(with));
    }
}
