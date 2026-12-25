using System.Text.Json;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.Approvals;

/// <summary>Escalations' rules (medical-request-actions.md, Part 2, decisions 10 to 12): the matrix, the deadlines and the impact.</summary>
public sealed class EscalationRulesTests
{
    private static readonly TimeSpan Manila = TimeSpan.FromHours(8);

    private static readonly WorkingCalendar Calendar = new(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []);

    private static readonly EscalationLevel[] Matrix = [.. StandardApprovals.EscalationLevels.Select(l => StandardApprovals.ToLevel(l, 1))];

    /// <summary>January 2027: the 4th is a Monday.</summary>
    private static DateTimeOffset At(int day, int hour, int minute = 0) => new(2027, 1, day, hour, minute, 0, Manila);

    // The matrix.

    [Fact]
    public void TheSeededMatrix_GoesUpOneLevelAtATime_AndSkipsInactiveOnes()
    {
        Assert.Equal(SystemRoles.TeamLead, EscalationRules.Find(Matrix, 1)!.RecipientRoleCode);
        Assert.Equal(2, EscalationRules.Next(Matrix, 1)!.Level);
        Assert.Equal(3, EscalationRules.Next(Matrix, 2)!.Level);
        Assert.Null(EscalationRules.Next(Matrix, 3));
        Assert.Null(EscalationRules.Find(Matrix, 4));

        EscalationLevel[] shortened = [.. StandardApprovals.EscalationLevels.Select(l => StandardApprovals.ToLevel(l, 1))];
        shortened[1].IsActive = false;
        Assert.Equal(3, EscalationRules.Next(shortened, 1)!.Level);
        Assert.Null(EscalationRules.Find(shortened, 2));
    }

    [Theory]
    [InlineData(1, 4, 8, 4, 16)]
    [InlineData(1, 4, 15, 5, 14)]
    [InlineData(3, 4, 9, 4, 13)]
    [InlineData(3, 8, 15, 11, 10)]
    [InlineData(1, 9, 11, 11, 16)]
    public void TheDeadline_CountsWorkingHours(int level, int fromDay, int fromHour, int dueDay, int dueHour)
    {
        var due = EscalationRules.DueAt(EscalationRules.Find(Matrix, level)!, Calendar, At(fromDay, fromHour));
        Assert.Equal(At(dueDay, dueHour), due);
        Assert.Equal(TimeSpan.Zero, due.Offset); // PostgreSQL stores UTC only.
    }

    [Fact]
    public void Overdue_StartsAfterTheDeadline_WhileOpenOrAcknowledged()
    {
        var due = At(4, 16);
        foreach (var status in new[] { ChangeRequestStatus.Open, ChangeRequestStatus.InReview })
        {
            Assert.False(EscalationRules.IsOverdue(status, due, due.AddSeconds(-1)));
            Assert.False(EscalationRules.IsOverdue(status, due, due));
            Assert.True(EscalationRules.IsOverdue(status, due, due.AddTicks(1)));
        }

        foreach (var status in new[] { ChangeRequestStatus.Resolved, ChangeRequestStatus.Withdrawn, ChangeRequestStatus.Closed })
        {
            Assert.False(EscalationRules.IsOverdue(status, due, due.AddDays(9)));
        }
    }

    [Fact]
    public void TheAssignment_IsTheLastLevel_AndKeepsItsOwnCopyOfTheMatrix()
    {
        var escalation = new ChangeRequest { Id = 9, ClientId = 1, MedicalRequestId = 100, Kind = ChangeRequestKind.Escalation };
        Assert.Null(EscalationAssignment.Current([]));
        escalation.Submit(10, At(4, 8), null, escalationLevel: 1);
        var level = StandardApprovals.ToLevel(StandardApprovals.EscalationLevels[1], 1);
        var opened = EscalationEvent.Assign(escalation, EscalationEventKind.Opened, Matrix[0], At(4, 16), 10, At(4, 8));
        var acknowledged = EscalationEvent.Of(escalation, EscalationEventKind.Acknowledged, 60, At(4, 9));
        escalation.EscalateTo(2);
        var moved = EscalationEvent.Assign(escalation, EscalationEventKind.EscalatedFurther, level, At(5, 10), 60, At(4, 11));
        level.RecipientRoleCode = SystemRoles.Viewer;
        level.CcRoleCodes = [];

        var current = EscalationAssignment.Current([opened, acknowledged, moved])!;

        Assert.Equal((2, SystemRoles.HrManager, At(5, 10)), (current.Level, current.Recipient.RoleCode, current.DueAt));
        Assert.Equal([SystemRoles.TeamLead], current.Cc.Select(c => c.RoleCode));
        Assert.True(current.IsRecipient(new Approver(20, new HashSet<string> { SystemRoles.HrManager }), requester: 10));
        Assert.False(current.IsRecipient(new Approver(60, new HashSet<string> { SystemRoles.TeamLead }), requester: 10));
        Assert.False(current.IsRecipient(new Approver(10, new HashSet<string> { SystemRoles.HrManager }), requester: 10));
        Assert.Throws<InvalidOperationException>(() => EscalationEvent.Assign(escalation, EscalationEventKind.Opened, Matrix[0], At(4, 16), 10, At(4, 8)));
    }

    // The payload.

    [Theory]
    [InlineData("""{}""", 1, EscalationPriority.Normal)]
    [InlineData("""{"level":null,"priority":null}""", 1, EscalationPriority.Normal)]
    [InlineData("""{"level":3,"priority":"Critical"}""", 3, EscalationPriority.Critical)]
    public void APayload_IsRead_WithItsDefaults(string json, int level, EscalationPriority priority)
    {
        var parsed = EscalationRequest.Parse(JsonDocument.Parse(json).RootElement, new FieldErrors())!;
        Assert.Equal(new EscalationRequest(level, priority), parsed);
        Assert.Equal(parsed, EscalationRequest.Stored(parsed.ToJson()));
    }

    [Theory]
    [InlineData("""[]""", "payload")]
    [InlineData("""{"level":0}""", "level")]
    [InlineData("""{"level":"2"}""", "level")]
    [InlineData("""{"priority":"2"}""", "priority")]
    [InlineData("""{"priority":"Urgent"}""", "priority")]
    [InlineData("""{"recipient":20}""", "payload")]
    [InlineData("""{"recipient":null}""", "payload")]
    public void ABadPayload_NamesItsField(string json, string field)
    {
        var errors = new FieldErrors();
        Assert.Null(EscalationRequest.Parse(JsonDocument.Parse(json).RootElement, errors));
        Assert.Equal([field], errors.ToDictionary().Keys);
    }

    // The impact (decision 12).

    /// <summary>Submitted Monday the 4th at 08:00 with a target of 5 working days, so due on the 11th.</summary>
    private static ReschedulableRequest Request(
        DateOnly appointment, MedicalRequestStage stage = MedicalRequestStage.Scheduled, bool confirmed = true, DateOnly? joining = null) =>
        new(
            new SchedulingState(100, stage, 7, 1, 458, 5, appointment, new TimeOnly(9, 0), "Asia/Manila", confirmed, 0, 3, [1], joining),
            "HealthFirst", 1, 5, At(4, 8), At(4, 8),
            stage == MedicalRequestStage.PendingApproval ? [] : [new(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, At(4, 12))],
            null, "MV Aurora");

    private static EscalationImpactView Impact(ReschedulableRequest request, DateTimeOffset now) =>
        EscalationRules.Impact(request, [], SlaPerformanceSettings.Default, Calendar, now);

    [Fact]
    public void AnEarlyAppointment_IsOnTime_WithNoRisk()
    {
        var impact = Impact(Request(new DateOnly(2027, 1, 5)), At(4, 13));

        Assert.NotNull(impact.OriginalCompletion);
        Assert.True(impact.ProjectedCompletion <= impact.OriginalCompletion);
        Assert.Equal((0m, 0, 5), (impact.DelayDays, impact.DelayPercent, impact.SlaTargetWorkingDays));
        Assert.Empty(impact.Risks);
    }

    [Fact]
    public void ALateAppointment_DelaysTheCompletion_AndNamesTheVessel()
    {
        var impact = Impact(Request(new DateOnly(2027, 1, 18), joining: new DateOnly(2027, 1, 18)), At(4, 13));

        // The examination can't happen before the 18th, so the projection can't end before it either.
        Assert.True(impact.ProjectedCompletion >= new DateOnly(2027, 1, 18));
        Assert.True(impact.DelayDays > 0m);
        Assert.Equal(decimal.Round(impact.DelayDays!.Value, 1), impact.DelayDays);
        Assert.Equal((int)Math.Round(impact.DelayDays.Value * 20m, MidpointRounding.AwayFromZero), impact.DelayPercent);
        Assert.Equal([EscalationRisks.SlaBreach, EscalationRisks.DeploymentDelay], impact.Risks.Select(r => r.Key));
        Assert.Equal(("MV Aurora", "2027-01-18"), (impact.Risks[1].Params["vessel"], impact.Risks[1].Params["joining"]));

        Assert.DoesNotContain(Impact(Request(new DateOnly(2027, 1, 18), joining: new DateOnly(2027, 3, 1)), At(4, 13)).Risks, r => r.Key == EscalationRisks.DeploymentDelay);
    }

    [Theory]
    [InlineData(6, false, MedicalRequestStage.Approved, true)]
    [InlineData(7, false, MedicalRequestStage.Approved, false)]
    [InlineData(6, true, MedicalRequestStage.Scheduled, false)]
    public void AnUnconfirmedAppointment_WithinTwoWorkingDays_MayBeLost(int day, bool confirmed, MedicalRequestStage stage, bool atRisk) =>
        Assert.Equal(atRisk, Impact(Request(new DateOnly(2027, 1, day), stage, confirmed), At(4, 13)).Risks.Any(r => r.Key == EscalationRisks.ClinicSlotLost));

    [Fact]
    public void BeforeTheApproval_ThereIsNoSlaToMeasure()
    {
        var impact = Impact(Request(new DateOnly(2027, 1, 18), MedicalRequestStage.PendingApproval, confirmed: false), At(4, 13));

        Assert.Equal((null, null, null, null), (impact.OriginalCompletion, impact.ProjectedCompletion, impact.DelayDays, impact.DelayPercent));
        Assert.Empty(impact.Risks);
    }
}
