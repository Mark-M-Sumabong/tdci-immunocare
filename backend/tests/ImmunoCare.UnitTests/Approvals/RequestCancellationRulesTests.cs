using System.Text.Json;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.Approvals;

/// <summary>The cancellation's payload, dates and impact analysis, and when a cancelled request can be reopened (Part 2, decisions 13 to 16).</summary>
public sealed class RequestCancellationRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 28);
    private static readonly DateTimeOffset CancelledAt = new(2026, 12, 1, 23, 30, 0, TimeSpan.FromHours(8));
    private static readonly WorkingCalendar Calendar = new(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []);

    private static CancellableRequest Request(MedicalRequestStage stage, DateOnly? appointment = null) =>
        new(7, 1, 3, stage, 5, "HealthFirst", appointment ?? new DateOnly(2027, 1, 12), new TimeOnly(9, 0));

    private static CancellationChange? Parse(string json, out FieldErrors errors) =>
        CancellationChange.Parse(JsonDocument.Parse(json).RootElement, errors = new FieldErrors());

    [Theory]
    [InlineData(MedicalRequestStage.Approved, ImpactStatus.Pass, "not-started", "released")]
    [InlineData(MedicalRequestStage.Scheduled, ImpactStatus.Pass, "not-started", "released")]
    [InlineData(MedicalRequestStage.InProgress, ImpactStatus.Warn, "in-progress", "none")]
    public void TheImpact_FollowsTheStatus(MedicalRequestStage stage, ImpactStatus examination, string state, string slot)
    {
        var impact = CancellationRules.Impact(Request(stage), Today);

        Assert.Equal(["clinic-schedule", "examination", "cost", "sla", "resources"], impact.Select(c => c.Key));
        Assert.Equal(("HealthFirst", "2027-01-12", "09:00"), (impact[0].Params["clinic"], impact[0].Params["date"], impact[0].Params["time"]));
        Assert.Equal((examination, state), (impact[1].Status, impact[1].Params["state"]));
        Assert.Equal((ImpactStatus.Warn, "not-available"), (impact[2].Status, impact[2].Params["charges"]));
        Assert.Equal("cancelled", impact[3].Params["outcome"]);
        Assert.Equal(slot, impact[4].Params["slot"]);
        Assert.DoesNotContain(impact, c => c.Status == ImpactStatus.Fail);
    }

    [Fact]
    public void WithoutAnAppointment_OrWithAMissedOne_NoSlotIsReleased()
    {
        var none = CancellationRules.Impact(Request(MedicalRequestStage.Approved) with { AppointmentDate = null, AppointmentStartTime = null }, Today);
        var missed = CancellationRules.Impact(Request(MedicalRequestStage.Scheduled, Today.AddDays(-1)), Today);

        Assert.Empty(none[0].Params);
        Assert.Equal(("none", "none"), (none[4].Params["slot"], missed[4].Params["slot"]));
    }

    [Fact]
    public void TheEffectiveDate_IsFromTodayUpToTheAppointment()
    {
        Assert.Equal((Today, new DateOnly(2027, 1, 12)), CancellationRules.EffectiveDates(Request(MedicalRequestStage.Scheduled), Today));
        Assert.Equal((Today, Today), CancellationRules.EffectiveDates(Request(MedicalRequestStage.InProgress, Today.AddDays(-2)), Today));
        Assert.Equal((Today, (DateOnly?)null), CancellationRules.EffectiveDates(Request(MedicalRequestStage.Approved) with { AppointmentDate = null }, Today));
    }

    [Fact]
    public void ThePayload_IsAlwaysTheEntireRequest_AndNothingElseIsAccepted()
    {
        var change = Parse("""{"scope":"entire","effectiveDate":"2026-12-29","chargesAcknowledged":true}""", out _)!;
        Assert.Equal(new CancellationChange(new DateOnly(2026, 12, 29), true), change);
        Assert.Equal(change, CancellationChange.Stored(change.ToJson()));

        Assert.Null(Parse("""{"scope":"exam-only"}""", out var scope));
        Assert.Contains(CancellationFields.Scope, scope.ToDictionary().Keys);
        Assert.Null(Parse("""{"effectiveDate":"29/12/2026"}""", out var date));
        Assert.Contains(CancellationFields.EffectiveDate, date.ToDictionary().Keys);
        Assert.Null(Parse("""{"diagnosis":"x"}""", out _));
        Assert.Null(Parse("[]", out _));
    }

    [Fact]
    public void ARequest_IsReopenedOnce_AndUpToTheLimit_OnTheClientsCalendar()
    {
        var settings = new ReopenSettings { WithinDays = 30 };
        var request = new ReopenableRequest(7, MedicalRequestStage.Cancelled, CancelledAt, null);
        var lastMoment = new DateTimeOffset(2026, 12, 31, 23, 59, 0, TimeSpan.FromHours(8));

        Assert.Equal(new DateOnly(2026, 12, 31), ReopenRules.LastDay(CancelledAt, Calendar, settings));
        Assert.Null(ReopenRules.Refusal(request, Calendar, settings, lastMoment));
        Assert.Equal(ChangeRequestCodes.ReopenExpired, ReopenRules.Refusal(request, Calendar, settings, lastMoment.AddMinutes(1)));
        Assert.Equal(ChangeRequestCodes.ReopenExpired, ReopenRules.Refusal(request with { CancelledAt = null }, Calendar, settings, CancelledAt));
        Assert.Equal(ChangeRequestCodes.AlreadyReopened, ReopenRules.Refusal(request with { ReopenedAs = new(8, "MR-1") }, Calendar, settings, lastMoment));
    }
}
