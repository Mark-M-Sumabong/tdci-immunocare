using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.UnitTests.CrewRecords;

/// <summary>The Record Requests list's rules (record-requests.md, D3 to D5).</summary>
public sealed class RecordRequestTests
{
    private const int Me = 7;
    private const int Colleague = 9;
    private static readonly DateOnly Today = new(2031, 6, 16);

    private static RecordRequestFact Fact(DateOnly? due = null, int by = Colleague, bool active = true) =>
        new(5, 8, "CRW-00008", "Aquino, Alvin", active, null, "Other", due, by, "Ana", DateTimeOffset.UnixEpoch, null, null, 3);

    private static RecordRequestFact Request(RecordUpdateStatus status = RecordUpdateStatus.Open, DateOnly? due = null, int by = Colleague, bool active = true) =>
        Fact(due, by, active) with { RequestStatus = status, AssigneeId = 11, AssigneeName = "Omar" };

    private static RecordRequestFact Update(RecordChangeStatus status, DateOnly? due = null, int by = Colleague) =>
        Fact(due, by) with { UpdateStatus = status, ChangeType = RecordChangeType.Add, Priority = RecordChangePriority.Urgent };

    private static RecordRequestRowView Row(RecordRequestFact fact, params string[] permissions) => RecordRequestRules.Row(fact, Me, Today, new Granted(permissions));

    [Fact]
    public void BothKinds_ShareOneWording()
    {
        Assert.Equal(["open", "done", "cancelled"], new[] { RecordUpdateStatus.Open, RecordUpdateStatus.Fulfilled, RecordUpdateStatus.Cancelled }.Select(s => Row(Request(s)).Status));
        Assert.Equal(
            ["draft", "waiting", "done", "rejected", "cancelled"],
            new[] { RecordChangeStatus.Draft, RecordChangeStatus.PendingApproval, RecordChangeStatus.Applied, RecordChangeStatus.Rejected, RecordChangeStatus.Withdrawn }.Select(s => Row(Update(s)).Status));
        Assert.Throws<InvalidOperationException>(() => Row(Fact()));
    }

    [Fact]
    public void Overdue_StartsTheDayAfter_AndEndsWhenItIsFinished()
    {
        Assert.Equal([false, false, true], new DateOnly?[] { null, Today, Today.AddDays(-1) }.Select(d => Row(Request(due: d)).Overdue));
        Assert.Equal(
            [true, true, false, false, false],
            Enum.GetValues<RecordChangeStatus>().Select(s => Row(Update(s, Today.AddDays(-1))).Overdue));
        Assert.False(Row(Request(RecordUpdateStatus.Fulfilled, Today.AddDays(-1))).Overdue);
    }

    [Fact]
    public void WhatCanBeDone_FollowsTheCommandsRules()
    {
        static (bool, bool, bool, bool, bool) Can(RecordRequestRowView r) => (r.CanStart, r.CanOpen, r.CanComplete, r.CanCancel, r.CanReassign);
        string[] officer = [Permissions.CrewRecordsEdit, Permissions.CrewRecordsRequestUpdate, Permissions.CrewRecordsViewClinical];

        Assert.Equal((true, false, true, true, true), Can(Row(Request(), officer)));
        Assert.Equal((false, false, false, false, false), Can(Row(Request())));
        Assert.Equal((false, false, false, true, true), Can(Row(Request(by: Me))));
        Assert.Equal((false, false, false, false, false), Can(Row(Request(RecordUpdateStatus.Fulfilled, by: Me), officer)));
        // Somebody who left: it can still be closed, but there is nothing to update.
        Assert.Equal((false, false, true, true, true), Can(Row(Request(active: false), officer)));
        Assert.Equal((false, true, false, false, false), Can(Row(Update(RecordChangeStatus.PendingApproval), officer)));
        Assert.Equal((false, true, false, false, false), Can(Row(Update(RecordChangeStatus.Draft, by: Me))));
        Assert.Equal((false, false, false, false, false), Can(Row(Update(RecordChangeStatus.Applied))));
    }

    [Fact]
    public void ARow_SaysWhatItIsAbout()
    {
        var request = Row(Request());
        Assert.Equal(("request", null, null, null, new NamedReference(11, "Omar")), (request.Kind, request.About, request.ChangeType, request.Priority, request.Assignee));
        var update = Row(Update(RecordChangeStatus.Draft));
        Assert.Equal(("update", "certificate", "add", "urgent", (NamedReference?)null), (update.Kind, update.About, update.ChangeType, update.Priority, update.Assignee));
        Assert.Equal("examination", Row(Update(RecordChangeStatus.Draft) with { AboutExamination = true }).About);
    }

    [Fact]
    public void TheQuestion_IsChecked()
    {
        static RecordRequestQuery? Ask(RecordRequestInput input, out string fields)
        {
            var errors = new FieldErrors();
            var query = RecordRequestQuery.Create(input, errors);
            fields = string.Join(",", errors.ToDictionary().Keys.Order(StringComparer.Ordinal));
            return query;
        }

        Assert.Equal(new RecordRequestQuery(RecordRequestView.Mine), Ask(new RecordRequestInput(), out _));
        Assert.Equal(
            new RecordRequestQuery(RecordRequestView.Closed, RecordRequestKind.Update, "other", 4, null, true, true, "aquino", 2, 50),
            Ask(new RecordRequestInput { View = "CLOSED", Kind = "update", Reason = " other ", Assignee = 4, Vessel = "None", Overdue = true, Q = " aquino ", Page = 2, PageSize = 50 }, out _));
        Assert.Equal(3, Ask(new RecordRequestInput { Vessel = "3" }, out _)!.VesselId);
        Assert.Null(Ask(new RecordRequestInput { View = "1", Kind = "both", Reason = new string('x', 41), Vessel = "-3", Q = "a", Page = 0, PageSize = 101 }, out var wrong));
        Assert.Equal("kind,page,pageSize,q,reason,vessel,view", wrong);
    }

    private sealed class Granted(string[] permissions) : ICurrentPermissions
    {
        public bool Has(string permission) => permissions.Contains(permission);
    }
}
