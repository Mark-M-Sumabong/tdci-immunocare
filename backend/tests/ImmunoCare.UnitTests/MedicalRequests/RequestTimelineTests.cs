using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>The Next Steps timeline from the status history and the milestone config, and the confirmation view (section 14.13).</summary>
public sealed class RequestTimelineTests
{
    private static readonly DateTimeOffset Submitted = new(2026, 12, 7, 9, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Confirmed = Submitted.AddDays(1);

    private static StatusChangeView Change(MedicalRequestStage from, MedicalRequestStage to, DateTimeOffset at) => new(from, to, at);

    private static (string Key, TimelineState State, DateTimeOffset? At)[] Items(IReadOnlyList<TimelineItem> items) =>
        [.. items.Select(i => (i.Key, i.State, i.At))];

    [Fact]
    public void JustSubmitted_TheApprovalIsCurrent()
    {
        var timeline = RequestTimeline.Build(
            MedicalRequestStage.PendingApproval, Submitted, [Change(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted)]);

        Assert.Equal(
            [
                ("created", TimelineState.Completed, Submitted),
                ("approved", TimelineState.Current, null),
                ("clinic-scheduled", TimelineState.Upcoming, null),
                ("medical-examination", TimelineState.Upcoming, null),
                ("results-clearance", TimelineState.Upcoming, null),
                ("fit-to-work", TimelineState.Upcoming, null),
            ],
            Items(timeline));
    }

    /// <summary>X-4: a move to another clinic undoes the confirmation, keeps the approval, and the next confirmation counts.</summary>
    [Fact]
    public void AMoveToAnotherClinic_UndoesClinicScheduled_UntilItIsConfirmedAgain()
    {
        List<StatusChangeView> history =
        [
            Change(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted),
            Change(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, Confirmed),
            Change(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, Confirmed.AddHours(2)),
            Change(MedicalRequestStage.Scheduled, MedicalRequestStage.Approved, Confirmed.AddHours(3)),
        ];

        var moved = Items(RequestTimeline.Build(MedicalRequestStage.Approved, Submitted, history));
        Assert.Equal(
            [("approved", TimelineState.Completed, Confirmed), ("clinic-scheduled", TimelineState.Current, null), ("medical-examination", TimelineState.Upcoming, null)],
            moved[1..4]);
        Assert.Equal(MilestoneState.Stopped, RequestWorkflow.Build(MedicalRequestStage.Cancelled, Submitted, history)[2].State);

        history.Add(Change(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, Confirmed.AddHours(5)));
        var again = Items(RequestTimeline.Build(MedicalRequestStage.Scheduled, Submitted, history));
        Assert.Equal([("approved", TimelineState.Completed, Confirmed), ("clinic-scheduled", TimelineState.Completed, Confirmed.AddHours(5))], again[1..3]);
    }

    [Fact]
    public void TheMilestones_FollowTheConfig()
    {
        Assert.Equal(
            ["created", "approved", "clinic-scheduled", "medical-examination", "results-clearance", "fit-to-work"],
            RequestMilestones.All.Select(m => m.Key));
    }

    [Fact]
    public void EachReachedMilestone_TakesItsTimeFromTheHistory()
    {
        var timeline = RequestTimeline.Build(MedicalRequestStage.Scheduled, Submitted,
        [
            Change(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted),
            Change(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, Confirmed),
            Change(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, Confirmed.AddHours(2)),
        ]);

        Assert.Equal(("approved", TimelineState.Completed, (DateTimeOffset?)Confirmed), Items(timeline)[1]);
        Assert.Equal(("clinic-scheduled", TimelineState.Completed, (DateTimeOffset?)Confirmed.AddHours(2)), Items(timeline)[2]);
        Assert.Equal(("medical-examination", TimelineState.Current, (DateTimeOffset?)null), Items(timeline)[3]);
    }

    [Fact]
    public void AMilestoneReachedWithoutHistory_IsCompletedWithoutATime()
    {
        // Demo requests predate the history: "created" falls back to RequestedAt, the others have no time.
        var timeline = RequestTimeline.Build(MedicalRequestStage.InProgress, Submitted, []);

        Assert.Equal(
            [
                ("created", TimelineState.Completed, Submitted),
                ("approved", TimelineState.Completed, null),
                ("clinic-scheduled", TimelineState.Completed, null),
                ("medical-examination", TimelineState.Completed, null),
                ("results-clearance", TimelineState.Current, null),
                ("fit-to-work", TimelineState.Upcoming, null),
            ],
            Items(timeline));
    }

    [Fact]
    public void ACompletedRequest_HasEveryMilestoneCompleted_AndNoneCurrent()
    {
        var timeline = RequestTimeline.Build(MedicalRequestStage.Completed, Submitted, []);

        Assert.All(timeline, i => Assert.Equal(TimelineState.Completed, i.State));
    }

    [Fact]
    public void ACancelledRequest_KeepsWhatItReached_AndHasNothingCurrent()
    {
        var timeline = RequestTimeline.Build(MedicalRequestStage.Cancelled, Submitted,
        [
            Change(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted),
            Change(MedicalRequestStage.PendingApproval, MedicalRequestStage.Cancelled, Confirmed),
        ]);

        Assert.Equal(
            [TimelineState.Completed, TimelineState.Upcoming, TimelineState.Upcoming, TimelineState.Upcoming, TimelineState.Upcoming, TimelineState.Upcoming],
            timeline.Select(i => i.State));
    }

    [Fact]
    public void ADraft_HasNoMilestoneReached()
    {
        var timeline = RequestTimeline.Build(MedicalRequestStage.Draft, null, []);

        Assert.All(timeline, i => Assert.Equal(TimelineState.Upcoming, i.State));
    }

    [Fact]
    public void TheConfirmationView_ShowsTheCard_Timeline_Snapshot_AndWhatsNext()
    {
        var snapshot = SubmissionReadinessSnapshot.From(
            new ReadinessResult(true, [ReadinessRuleResult.Pass(ReadinessRuleKeys.RequestDetails, ReadinessSteps.RequestDetails)]), Submitted);
        var data = new ConfirmationData(
            1924, "IMC-REQ-2026-000001", "MR-2026-000231", MedicalRequestStage.PendingApproval, Submitted,
            new CrewReference(458, "Santos, Jhiron D.", "CR-10456"), new NamedReference(1, "PEME (Pre-Employment Medical Examination)"),
            [new NamedReference(1, "PEME")], new NamedReference(3, "Standard PEME Package – Seafarer"),
            new ClinicReference(7, "HealthFirst Medical Center", "Pasay City"),
            new DateOnly(2027, 2, 19), new TimeOnly(9, 0), "Asia/Manila", CoverageType.PartiallyCovered, 60,
            snapshot.ToJson(), [new StatusChangeView(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted)]);

        var view = SubmissionConfirmationView.From(data);

        Assert.Equal("IMC-REQ-2026-000001", view.RequestNumber);
        Assert.Equal("MR-2026-000231", view.DraftNumber);
        Assert.Equal(new AppointmentView(new DateOnly(2027, 2, 19), "09:00", "Asia/Manila"), view.Appointment);
        Assert.Equal(new CoverageView(CoverageType.PartiallyCovered, 60), view.Coverage);
        Assert.Equal(TimelineState.Current, view.Timeline[1].State);
        Assert.Equal(snapshot.ToJson(), view.Readiness!.ToJson());
        Assert.Equal(["approval", "clinic-schedule-confirmation", "results-and-evaluation", "fit-to-work-clearance"], view.WhatsNext);
    }

    [Fact]
    public void ARequestWithoutAFinalNumber_ShowsItsDraftNumber_AndNoAppointmentOrCoverage()
    {
        var data = new ConfirmationData(
            12, null, "MR-2025-000012", MedicalRequestStage.Scheduled, Submitted,
            new CrewReference(5, "Reyes, Ana"), new NamedReference(1, "PEME"), [], null, null,
            null, null, null, null, null, null, []);

        var view = SubmissionConfirmationView.From(data);

        Assert.Equal("MR-2025-000012", view.RequestNumber);
        Assert.Null(view.Appointment);
        Assert.Null(view.Coverage);
        Assert.Null(view.Readiness);
    }
}
