using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;

namespace ImmunoCare.UnitTests.Approvals;

public sealed class ApprovalEngineTests
{
    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");
    private static readonly WorkingCalendar Calendar = new(Manila, [new DateOnly(2026, 12, 31), new DateOnly(2027, 1, 1)]);

    private const int Requester = 10;
    private const int HrManager = 20;
    private const int ManningManager = 30;

    private static DateTimeOffset At(int year, int month, int day, int hour, int minute = 0) => new(year, month, day, hour, minute, 0, TimeSpan.FromHours(8));

    private static Approver Person(int userId, params string[] roles) => new(userId, new HashSet<string>(roles, StringComparer.Ordinal));

    private static ApprovalStepSpec Step(int level, string role, ApprovalStepKind kind = ApprovalStepKind.Approve, int hours = 8) =>
        new(level, ApproverKind.Role, role, null, ApprovalStepMode.AnyOne, kind, hours);

    /// <summary>The seeded Cancellation policy's shape: L1 HR Manager, L2 Manning Manager, L3 the clinic's acknowledgement.</summary>
    private static ApprovalInstance Cancellation(DateTimeOffset at) =>
        ApprovalInstance.Start(1, 100, 200, 300,
            [Step(1, "HR-MANAGER"), Step(2, "MANNING-MANAGER"), Step(3, "CLINIC-COORDINATOR", ApprovalStepKind.Acknowledge)], at);

    private static ApprovalPolicy Policy(int id, ApprovalActionType action, string? condition, int order, bool active = true, params ApprovalPolicyStep[] steps) =>
        new() { Id = id, ClientId = 1, ActionType = action, Name = $"P{id}", ConditionCode = condition, Order = order, IsActive = active, Steps = [.. steps] };

    private static ApprovalPolicyStep PolicyStep(int level, ApproverKind kind = ApproverKind.Role, string? role = "HR-MANAGER", int? userId = null) =>
        new() { Level = level, ApproverKind = kind, ApproverRoleCode = role, ApproverUserId = userId, Kind = ApprovalStepKind.Approve, DueWorkingHours = 8 };

    // Working hours (08:00 to 17:00, Manila).

    [Theory]
    [InlineData("2026-12-28T09:00", 8, "2026-12-28T17:00")] // Monday, within one day
    [InlineData("2026-12-28T16:00", 8, "2026-12-29T15:00")] // one hour Monday, seven Tuesday
    [InlineData("2026-12-28T06:00", 1, "2026-12-28T09:00")] // before opening counts from 08:00
    [InlineData("2026-12-28T19:00", 1, "2026-12-29T09:00")] // after closing counts from the next opening
    [InlineData("2027-01-08T15:00", 4, "2027-01-11T10:00")] // Friday into Monday, skipping the weekend
    [InlineData("2026-12-30T16:00", 2, "2027-01-04T09:00")] // the client's holidays don't count
    [InlineData("2026-12-28T08:00", 24, "2026-12-30T14:00")] // 24 working hours: 9 + 9 + 6
    [InlineData("2026-12-26T10:00", 0, "2026-12-26T10:00")] // nothing to add
    public void WorkingHours_CountOnlyOfficeHoursOnWorkingDays(string from, int hours, string expected)
    {
        var start = new DateTimeOffset(DateTime.Parse(from, System.Globalization.CultureInfo.InvariantCulture), TimeSpan.FromHours(8));

        var due = WorkingHours.Add(Calendar, start, hours);

        Assert.Equal(new DateTimeOffset(DateTime.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), TimeSpan.FromHours(8)), due);
    }

    [Fact]
    public void WorkingHours_AreNineAWorkingDay() => Assert.Equal(9, WorkingHours.PerDay);

    // Policy resolution and conditions.

    [Fact]
    public void Resolve_TakesTheFirstActivePolicyByOrder_WhoseConditionHolds()
    {
        var policies = new[]
        {
            Policy(1, ApprovalActionType.Edit, ApprovalConditions.MaterialChange, order: 1),
            Policy(2, ApprovalActionType.Edit, ApprovalConditions.Always, order: 2),
            Policy(3, ApprovalActionType.Edit, ApprovalConditions.Always, order: 0, active: false),
            Policy(4, ApprovalActionType.Reschedule, ApprovalConditions.Always, order: 0),
        };

        Assert.Equal(1, ApprovalEngine.Resolve(policies, ApprovalActionType.Edit, new ApprovalFacts(MaterialChange: true))!.Id);
        Assert.Equal(2, ApprovalEngine.Resolve(policies, ApprovalActionType.Edit, new ApprovalFacts(MaterialChange: false))!.Id);
        Assert.Equal(4, ApprovalEngine.Resolve(policies, ApprovalActionType.Reschedule, new ApprovalFacts())!.Id);
        Assert.Null(ApprovalEngine.Resolve(policies, ApprovalActionType.Cancellation, new ApprovalFacts()));
    }

    [Theory]
    [InlineData(null, false, false, true)]
    [InlineData("always", false, false, true)]
    [InlineData("material-change", false, true, false)]
    [InlineData("material-change", true, false, true)]
    [InlineData("request-approved", false, false, false)]
    [InlineData("request-approved", false, true, true)]
    [InlineData("unknown-condition", true, true, false)]
    public void Conditions_HoldOnlyForTheirFacts_AndAnUnknownCodeNever(string? code, bool material, bool approved, bool holds) =>
        Assert.Equal(holds, ApprovalConditions.Holds(code, new ApprovalFacts(material, approved)));

    [Fact]
    public void CannotStart_APolicyWithoutSteps_WithRepeatedLevels_OrWithAnApproverItCantRouteTo()
    {
        Assert.Equal(ApprovalEngine.NoPolicy, ApprovalEngine.CannotStart(Policy(1, ApprovalActionType.Edit, null, 0)));
        Assert.Equal(ApprovalEngine.NoPolicy, ApprovalEngine.CannotStart(Policy(1, ApprovalActionType.Edit, null, 0, true, PolicyStep(1), PolicyStep(1))));
        Assert.Equal(ApprovalEngine.ApproverNotFound,
            ApprovalEngine.CannotStart(Policy(1, ApprovalActionType.Edit, null, 0, true, PolicyStep(1, ApproverKind.RequesterManager, role: null))));
        Assert.Equal(ApprovalEngine.ApproverNotFound, ApprovalEngine.CannotStart(Policy(1, ApprovalActionType.Edit, null, 0, true, PolicyStep(1, role: " "))));
        Assert.Equal(ApprovalEngine.ApproverNotFound,
            ApprovalEngine.CannotStart(Policy(1, ApprovalActionType.Edit, null, 0, true, PolicyStep(1, ApproverKind.User, role: null))));
        Assert.Null(ApprovalEngine.CannotStart(Policy(1, ApprovalActionType.Edit, null, 0, true, PolicyStep(1), PolicyStep(2, ApproverKind.User, null, 7))));
    }

    // Step ordering and decisions.

    [Fact]
    public void Start_OrdersTheStepsByLevel_AndActivatesTheFirst()
    {
        var at = At(2026, 12, 28, 9);
        var instance = ApprovalInstance.Start(1, 100, 200, 300, [Step(2, "MANNING-MANAGER"), Step(1, "HR-MANAGER")], at);

        Assert.Equal([1, 2], instance.Steps.Select(s => s.Level));
        Assert.Equal((ApprovalInstanceStatus.Pending, 1, at), (instance.Status, instance.CurrentLevel, instance.LevelActivatedAt));
        Assert.Throws<InvalidOperationException>(() => ApprovalInstance.Start(1, 100, 200, 300, [], at));
    }

    [Fact]
    public void Approvals_MoveLevelByLevel_ThenTheAcknowledgementFinishesItAsApproved()
    {
        var instance = Cancellation(At(2026, 12, 28, 9));

        Assert.False(instance.Record(ApprovalDecisionKind.Approved, At(2026, 12, 28, 10)));
        Assert.Equal((2, At(2026, 12, 28, 10)), (instance.CurrentLevel, instance.LevelActivatedAt));
        Assert.False(instance.Record(ApprovalDecisionKind.Approved, At(2026, 12, 28, 11)));
        Assert.Equal(3, instance.CurrentLevel);
        Assert.True(instance.Record(ApprovalDecisionKind.Acknowledged, At(2026, 12, 28, 12)));
        Assert.Equal((ApprovalInstanceStatus.Approved, At(2026, 12, 28, 12)), (instance.Status, instance.FinishedAt));
        Assert.Null(instance.Current);
    }

    [Fact]
    public void ARejection_AtAnyLevel_EndsTheInstance()
    {
        var instance = Cancellation(At(2026, 12, 28, 9));
        instance.Record(ApprovalDecisionKind.Approved, At(2026, 12, 28, 10));

        Assert.True(instance.Record(ApprovalDecisionKind.Rejected, At(2026, 12, 28, 11)));

        Assert.Equal(ApprovalInstanceStatus.Rejected, instance.Status);
        Assert.Throws<InvalidOperationException>(() => instance.Record(ApprovalDecisionKind.Approved, At(2026, 12, 28, 12)));
    }

    [Fact]
    public void AComment_ChangesNothing_AndADecisionMustFitItsStep()
    {
        var instance = Cancellation(At(2026, 12, 28, 9));

        Assert.False(instance.Record(ApprovalDecisionKind.Commented, At(2026, 12, 28, 10)));
        Assert.Equal((1, At(2026, 12, 28, 9)), (instance.CurrentLevel, instance.LevelActivatedAt));
        Assert.Throws<InvalidOperationException>(() => instance.Record(ApprovalDecisionKind.Acknowledged, At(2026, 12, 28, 10)));

        instance.Record(ApprovalDecisionKind.Approved, At(2026, 12, 28, 10));
        instance.Record(ApprovalDecisionKind.Approved, At(2026, 12, 28, 11));
        Assert.Throws<InvalidOperationException>(() => instance.Record(ApprovalDecisionKind.Approved, At(2026, 12, 28, 12)));
    }

    [Fact]
    public void Withdraw_FinishesOnlyAPendingInstance()
    {
        var instance = Cancellation(At(2026, 12, 28, 9));

        instance.Withdraw(At(2026, 12, 28, 10));

        Assert.Equal(ApprovalInstanceStatus.Withdrawn, instance.Status);
        Assert.Throws<InvalidOperationException>(() => instance.Withdraw(At(2026, 12, 28, 11)));
    }

    // Who may decide.

    [Fact]
    public void Check_AllowsTheActiveStepsApprover_ByRole_OrByName()
    {
        var instance = Cancellation(At(2026, 12, 28, 9));
        var named = ApprovalInstance.Start(1, 100, 200, 300, [new ApprovalStepSpec(1, ApproverKind.User, null, 55, ApprovalStepMode.AnyOne, ApprovalStepKind.Approve, 8)], At(2026, 12, 28, 9));

        Assert.Equal(DecisionCheck.Allowed, ApprovalEngine.Check(instance, 1, ApprovalDecisionKind.Approved, Person(HrManager, "HR-MANAGER"), Requester));
        Assert.Equal(DecisionCheck.Allowed, ApprovalEngine.Check(instance, 1, ApprovalDecisionKind.Rejected, Person(HrManager, "HR-MANAGER"), Requester));
        Assert.Equal(DecisionCheck.Allowed, ApprovalEngine.Check(named, 1, ApprovalDecisionKind.Approved, Person(55), Requester));
        Assert.Equal(DecisionCheck.NotApprover, ApprovalEngine.Check(named, 1, ApprovalDecisionKind.Approved, Person(56, "HR-MANAGER"), Requester));
    }

    [Fact]
    public void Check_BlocksSelfApproval_EvenForAHolderOfTheRole()
    {
        var instance = Cancellation(At(2026, 12, 28, 9));

        Assert.Equal(DecisionCheck.OwnChangeRequest, ApprovalEngine.Check(instance, 1, ApprovalDecisionKind.Approved, Person(Requester, "HR-MANAGER"), Requester));
    }

    [Fact]
    public void Check_RefusesTheWrongPerson_TheWrongLevel_TheWrongKind_AndAFinishedInstance()
    {
        var instance = Cancellation(At(2026, 12, 28, 9));

        Assert.Equal(DecisionCheck.NotApprover, ApprovalEngine.Check(instance, 1, ApprovalDecisionKind.Approved, Person(ManningManager, "MANNING-MANAGER"), Requester));
        Assert.Equal(DecisionCheck.NotActive, ApprovalEngine.Check(instance, 2, ApprovalDecisionKind.Approved, Person(ManningManager, "MANNING-MANAGER"), Requester));
        Assert.Equal(DecisionCheck.WrongKind, ApprovalEngine.Check(instance, 1, ApprovalDecisionKind.Acknowledged, Person(HrManager, "HR-MANAGER"), Requester));

        instance.Record(ApprovalDecisionKind.Approved, At(2026, 12, 28, 10));
        instance.Record(ApprovalDecisionKind.Approved, At(2026, 12, 28, 11));
        Assert.Equal(DecisionCheck.WrongKind, ApprovalEngine.Check(instance, 3, ApprovalDecisionKind.Approved, Person(40, "CLINIC-COORDINATOR"), Requester));
        Assert.Equal(DecisionCheck.Allowed, ApprovalEngine.Check(instance, 3, ApprovalDecisionKind.Acknowledged, Person(40, "CLINIC-COORDINATOR"), Requester));

        instance.Record(ApprovalDecisionKind.Acknowledged, At(2026, 12, 28, 12));
        Assert.Equal(DecisionCheck.Finished, ApprovalEngine.Check(instance, 3, ApprovalDecisionKind.Acknowledged, Person(40, "CLINIC-COORDINATOR"), Requester));
    }

    [Fact]
    public void RequesterManager_RoutesToNobody()
    {
        var step = new ApprovalStepSpec(1, ApproverKind.RequesterManager, null, null, ApprovalStepMode.AnyOne, ApprovalStepKind.Approve, 8);

        Assert.False(ApprovalEngine.Fits(step, Person(HrManager, "HR-MANAGER")));
    }

    // Due and overdue, worked out on read (Asia/Manila).

    [Fact]
    public void States_ShowDueTimes_AndOverdueOnlyAfterTheDueTime()
    {
        var instance = Cancellation(At(2026, 12, 28, 9)); // L1 due 8 working hours later: Monday 17:00

        var onTime = ApprovalEngine.States(instance, [], Calendar, At(2026, 12, 28, 17));
        var late = ApprovalEngine.States(instance, [], Calendar, At(2026, 12, 28, 17, 1));

        Assert.Equal((ApprovalStepStatus.Pending, At(2026, 12, 28, 17), false), (onTime[0].Status, onTime[0].DueAt, onTime[0].Overdue));
        Assert.True(late[0].Overdue);
        Assert.Equal([ApprovalStepStatus.Waiting, ApprovalStepStatus.Waiting], late.Skip(1).Select(s => s.Status));
        Assert.Equal(At(2026, 12, 28, 17), ApprovalEngine.DueAt(instance, Calendar));
    }

    [Fact]
    public void States_ActivateEachLevelWhenThePreviousIsDecided_AndSkipTheRestAfterARejection()
    {
        var instance = Cancellation(At(2026, 12, 28, 9));
        instance.Id = 7;
        instance.Record(ApprovalDecisionKind.Approved, At(2026, 12, 28, 16));
        var decisions = new List<ApprovalStepDecision>
        {
            new() { InstanceId = 7, Level = 1, Decision = ApprovalDecisionKind.Commented, DecidedBy = HrManager, DecidedAt = At(2026, 12, 28, 15) },
            new() { InstanceId = 7, Level = 1, Decision = ApprovalDecisionKind.Approved, DecidedBy = HrManager, DecidedAt = At(2026, 12, 28, 16) },
        };

        var states = ApprovalEngine.States(instance, decisions, Calendar, At(2026, 12, 29, 8));

        Assert.Equal((ApprovalStepStatus.Approved, HrManager, At(2026, 12, 28, 16)), (states[0].Status, states[0].DecidedBy, states[0].DecidedAt));
        // L2 became active at 16:00 Monday: one hour Monday, seven Tuesday.
        Assert.Equal((ApprovalStepStatus.Pending, At(2026, 12, 28, 16), At(2026, 12, 29, 15)), (states[1].Status, states[1].ActivatedAt, states[1].DueAt));

        instance.Record(ApprovalDecisionKind.Rejected, At(2026, 12, 29, 9));
        decisions.Add(new() { InstanceId = 7, Level = 2, Decision = ApprovalDecisionKind.Rejected, DecidedBy = ManningManager, DecidedAt = At(2026, 12, 29, 9) });

        var after = ApprovalEngine.States(instance, decisions, Calendar, At(2026, 12, 29, 10));

        Assert.Equal([ApprovalStepStatus.Approved, ApprovalStepStatus.Rejected, ApprovalStepStatus.Skipped], after.Select(s => s.Status));
        Assert.All(after, s => Assert.False(s.Overdue));
    }
}
