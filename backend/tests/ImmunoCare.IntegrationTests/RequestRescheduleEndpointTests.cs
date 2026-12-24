using System.Net;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.IntegrationTests.ChangeRequestWorld;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// The reschedule request, Module C1 (medical-request-actions.md, Part 2, decisions 7 to 9), over the real controllers,
/// handler, impact check and preview: the way to the new slot, what stops it, and who sees amounts.
/// </summary>
public sealed partial class ChangeRequestEndpointTests
{
    private static HttpClient Rescheduler(Host host, params string[] more) => As(host, Requester, [Permissions.MedicalRequestsRequestReschedule, .. more]);

    private static object Slot(string date = "2027-01-13", string time = "10:00", int? clinicId = null) =>
        new { clinicId, appointmentDate = date, appointmentStartTime = time };

    private static Task<HttpResponseMessage> Reschedule(
        HttpClient client, object payload, string? reasonCode = "crew-unavailable", string? reasonText = null, bool submit = true, string? key = null, int id = RequestId) =>
        Send(client, HttpMethod.Post, $"/api/medical-requests/{id}/change-requests", new { kind = "Reschedule", payload, reasonCode, reasonText, submit, requestVersion = RequestVersion }, key);

    private static Task<HttpResponseMessage> PreviewSlot(HttpClient client, object? payload, int id = RequestId) =>
        Send(client, HttpMethod.Post, $"/api/medical-requests/{id}/reschedule/preview", new { payload });

    private static async Task<string[]> FailedChecks(HttpResponseMessage response) =>
        [.. JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("errors").GetProperty("impact").EnumerateArray().Select(e => e.GetString()!)];

    [Fact]
    public async Task AReschedule_WaitsForTheHrManager_WhoSeesTheSlots_ThenMovesTheAppointment()
    {
        await using var host = Start();
        var change = await Json(await Reschedule(Rescheduler(host), Slot(), reasonText: Secret));

        Assert.Equal("PendingApproval", change.GetProperty("status").GetString());
        Assert.Empty(host.World.Moves);
        var id = change.GetProperty("changeRequestId").GetInt32();
        var asked = (await Json(await As(host, HrManager).GetAsync($"/api/change-requests/{id}"))).GetProperty("changes").EnumerateArray().ToList();
        Assert.Equal(
            [("appointmentDate", "2027-01-12", "2027-01-13"), ("appointmentStartTime", "09:00", "10:00")],
            asked.Select(c => (c.GetProperty("field").GetString()!, c.GetProperty("before").GetProperty("value").GetString()!, c.GetProperty("after").GetProperty("value").GetString()!)));

        var approved = await Json(await Decide(host, HrManager, change.GetProperty("approvalInstanceId").GetInt32(), 1, "approve", new { version = change.GetProperty("approvalVersion").GetUInt32() }));

        Assert.Equal("Applied", approved.GetProperty("status").GetString());
        var (move, outbox) = Assert.Single(host.World.Moves);
        Assert.Equal((5, new DateOnly(2027, 1, 13), new TimeOnly(10, 0), "crew-unavailable", HrManager), (move.ClinicId, move.AppointmentDate, move.AppointmentStartTime, move.ReasonCode, move.ChangedBy));
        Assert.Equal("MedicalRequestRescheduled", outbox.Type);
        Assert.DoesNotContain(Secret, outbox.Payload, StringComparison.Ordinal);
        Assert.DoesNotContain(host.World.Journal, e => e.Parameters.Values.Any(v => v?.ToString()?.Contains(Secret, StringComparison.Ordinal) == true));

        // The before values are kept, so the page still shows both after the move.
        var after = (await Json(await As(host, Requester).GetAsync($"/api/change-requests/{id}"))).GetProperty("changes")[0];
        Assert.Equal("2027-01-12", after.GetProperty("before").GetProperty("value").GetString());
    }

    [Fact]
    public async Task ThePreview_RunsEveryCheck_AndSavesNothing()
    {
        await using var host = Start();
        host.World.Bookings[new AppointmentSlot(5, new DateOnly(2027, 1, 13), new TimeOnly(10, 0))] = 2;

        var preview = await Json(await PreviewSlot(Rescheduler(host), Slot()));

        Assert.Equal(["notice", "slot-available", "joining-date", "sla-impact", "reschedule-count", "clinic-change"],
            preview.GetProperty("checks").EnumerateArray().Select(c => c.GetProperty("key").GetString()));
        var full = preview.GetProperty("checks")[1];
        Assert.Equal(("fail", "full"), (full.GetProperty("status").GetString(), full.GetProperty("params").GetProperty("reason").GetString()));
        Assert.False(preview.GetProperty("canSubmit").GetBoolean());
        Assert.Equal((7u, "2027-01-12", "2027-01-13"), (preview.GetProperty("version").GetUInt32(),
            preview.GetProperty("current").GetProperty("appointmentDate").GetString(), preview.GetProperty("new").GetProperty("appointmentDate").GetString()));
        Assert.Empty(host.World.ChangeRequests);

        Assert.True((await Json(await PreviewSlot(Rescheduler(host), Slot(time: "10:30")))).GetProperty("canSubmit").GetBoolean());
    }

    [Fact]
    public async Task AnotherClinic_NeedsReconfirming_AndItsEstimateNeedsViewCost()
    {
        await using var host = Start();

        var plain = await Json(await PreviewSlot(Rescheduler(host), Slot(clinicId: 6)));
        Assert.Equal((true, JsonValueKind.Null, "Clinic 6"),
            (plain.GetProperty("needsReconfirmation").GetBoolean(), plain.GetProperty("estimate").ValueKind, plain.GetProperty("new").GetProperty("clinicName").GetString()));

        var costed = (await Json(await PreviewSlot(Rescheduler(host, Permissions.MedicalRequestsViewCost), Slot(clinicId: 6)))).GetProperty("estimate");
        Assert.Equal(("1500.00", "1800.00"),
            (costed.GetProperty("before").GetProperty("total").GetProperty("amount").GetString(), costed.GetProperty("after").GetProperty("total").GetProperty("amount").GetString()));

        // The same clinic never has one.
        Assert.Equal(JsonValueKind.Null, (await Json(await PreviewSlot(Rescheduler(host, Permissions.MedicalRequestsViewCost), Slot()))).GetProperty("estimate").ValueKind);
    }

    [Fact]
    public async Task AFailedCheck_OrABadSlot_IsNotSubmitted()
    {
        await using var host = Start();
        var client = Rescheduler(host);

        // Today: too little notice. At the limit: no more reschedules. Both keys are given at once.
        host.World.RescheduleCount = 3;
        Assert.Equal(["notice", "reschedule-count"], await FailedChecks(await Reschedule(client, Slot("2026-12-28", "11:00"))));
        host.World.RescheduleCount = 0;

        Assert.Equal(["appointmentStartTime"], await ErrorFields(await Reschedule(client, Slot("2027-01-12", "09:00"))));
        Assert.Equal(["clinicId"], await ErrorFields(await Reschedule(client, Slot(clinicId: 8))));
        Assert.Equal(["clinicId"], await ErrorFields(await Reschedule(client, Slot(clinicId: 99))));
        Assert.Equal(["appointmentDate", "appointmentStartTime"], (await ErrorFields(await Reschedule(client, new { }))).Order());
        Assert.Equal(["reasonCode"], await ErrorFields(await Reschedule(client, Slot(), reasonCode: null)));
        Assert.Equal(["reasonCode"], await ErrorFields(await Reschedule(client, Slot(), reasonCode: "no-such-reason")));
        Assert.Equal(["reasonText"], await ErrorFields(await Reschedule(client, Slot(), reasonCode: "other")));
        Assert.Empty(host.World.ChangeRequests);
    }

    [Fact]
    public async Task ASlotTakenMeanwhile_RefusesTheApproval_LogsIt_AndCanStillBeWithdrawn()
    {
        await using var host = Start();
        var change = await Json(await Reschedule(Rescheduler(host), Slot()));
        host.World.Bookings[new AppointmentSlot(5, new DateOnly(2027, 1, 13), new TimeOnly(10, 0))] = 2;

        var refused = await Decide(host, HrManager, change.GetProperty("approvalInstanceId").GetInt32(), 1, "approve", new { version = change.GetProperty("approvalVersion").GetUInt32() });

        Assert.Equal((HttpStatusCode.Conflict, "slot-taken"), (refused.StatusCode, await Code(refused)));
        Assert.Empty(host.World.Moves);
        Assert.Contains(host.Log.Entries, e => e.Event == AccessEvents.ScheduleRefused && e.Detail == $"request {RequestId}: approval step approve refused, slot-taken");
    }

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, "wrong-status")]
    [InlineData(MedicalRequestStage.InProgress, "wrong-status")]
    [InlineData(MedicalRequestStage.ForReview, "wrong-status")]
    [InlineData(MedicalRequestStage.Cancelled, "request-closed")]
    public async Task OnlyApprovedAndClinicScheduled_CanBeRescheduled(MedicalRequestStage stage, string code)
    {
        await using var host = Start();
        host.World.SetStage(stage);
        var client = Rescheduler(host);

        foreach (var response in new[] { await Reschedule(client, Slot()), await PreviewSlot(client, Slot()), await client.GetAsync($"/api/medical-requests/{RequestId}/reschedule/options") })
        {
            Assert.Equal((HttpStatusCode.Conflict, code), (response.StatusCode, await Code(response)));
        }
    }

    [Fact]
    public async Task WithoutThePermission_OrOnAnotherClientsRequest_ItIsRefused()
    {
        await using var host = Start();

        // Scheduling's own permission isn't enough: asking is a permission of its own.
        var scheduler = As(host, Requester, Permissions.MedicalRequestsSchedule);
        Assert.Equal(HttpStatusCode.Forbidden, (await Reschedule(scheduler, Slot())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PreviewSlot(scheduler, Slot())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await scheduler.GetAsync($"/api/medical-requests/{RequestId}/reschedule/options")).StatusCode);
        Assert.Contains(host.Log.Entries, e => e.Event == AccessEvents.AccessDenied && e.Detail!.Contains(Permissions.MedicalRequestsRequestReschedule, StringComparison.Ordinal));

        Assert.Equal(HttpStatusCode.NotFound, (await Reschedule(Rescheduler(host), Slot(), id: OtherRequestId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PreviewSlot(Rescheduler(host), Slot(), OtherRequestId)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Rescheduler(host).GetAsync($"/api/medical-requests/{OtherRequestId}/reschedule/options")).StatusCode);
    }

    [Fact]
    public async Task ADraft_MayBeIncomplete_AndASecondChangeWaits()
    {
        await using var host = Start();
        var client = Rescheduler(host);

        Assert.Equal("Draft", (await Json(await Reschedule(client, new { appointmentDate = "2027-01-13" }, reasonCode: null, submit: false))).GetProperty("status").GetString());
        await Json(await Reschedule(client, Slot()));

        var second = await Reschedule(client, Slot(time: "11:00"));
        Assert.Equal((HttpStatusCode.Conflict, Domain.Approvals.ChangeRequestConflicts.ChangePending), (second.StatusCode, await Code(second)));
        Assert.True((await Json(await PreviewSlot(client, Slot(time: "11:00")))).GetProperty("changePending").GetBoolean());
    }

    [Theory]
    [InlineData(MedicalRequestStage.Scheduled)]
    [InlineData(MedicalRequestStage.Approved)]
    public async Task TheOptions_GiveTheCalendar_ClinicsReasons_AndTheFirstDateAllowed(MedicalRequestStage stage)
    {
        await using var host = Start();
        host.World.SetStage(stage);

        var options = await Json(await Rescheduler(host).GetAsync($"/api/medical-requests/{RequestId}/reschedule/options?clinicId=6&month=2027-01"));

        Assert.Equal("2026-12-29", options.GetProperty("earliestDate").GetString());
        var schedule = options.GetProperty("schedule");
        Assert.Equal((6, "2027-01", 31), (schedule.GetProperty("clinic").GetProperty("id").GetInt32(), schedule.GetProperty("month").GetString(), schedule.GetProperty("days").GetArrayLength()));
        Assert.Equal([5, 6], schedule.GetProperty("clinics").EnumerateArray().Select(c => c.GetProperty("id").GetInt32()));
        Assert.Equal("crew-unavailable", schedule.GetProperty("reasons")[0].GetProperty("code").GetString());
        Assert.Equal(["month"], await ErrorFields(await Rescheduler(host).GetAsync($"/api/medical-requests/{RequestId}/reschedule/options?month=soon")));
    }
}

/// <summary>
/// Clinics 5 (the request's), 6 (offers its services), 8 (doesn't); open 08:00 to 12:00 on weekdays, 2 places a slot. The
/// request, its appointment and count are the world's.
/// </summary>
internal sealed class WorldRescheduleStore(ChangeRequestWorld world, ICurrentClient currentClient) : IRequestRescheduleStore, IScheduleOptionsStore, IClinicScheduleStore
{
    private static readonly ClinicCalendarFacts Calendar = new(
        "Asia/Manila", 30, 2,
        Enumerable.Range(1, 5).ToDictionary(d => (DayOfWeek)d, IReadOnlyList<OpeningInterval> (_) => [new(new TimeOnly(8, 0), new TimeOnly(12, 0))]),
        new HashSet<DateOnly>());

    private static readonly ClinicFacts[] Clinics = [Clinic(5, 1), Clinic(6, 1), Clinic(8, 2)];

    private static ClinicFacts Clinic(int id, int service) => new(id, $"Clinic {id}", "Pasay City", true, true, [service], Calendar);

    public Task<ReschedulableRequest?> FindAsync(int requestId, CancellationToken cancellationToken)
    {
        if (world.Target(requestId, currentClient.ClientId!.Value) is not { } target)
        {
            return Task.FromResult<ReschedulableRequest?>(null);
        }

        var held = world.Held;
        return Task.FromResult<ReschedulableRequest?>(new ReschedulableRequest(
            new SchedulingState(
                requestId, target.Stage, target.Version, target.ClientId, 458, held.ClinicId, held.Date, held.StartTime, "Asia/Manila",
                target.Stage == MedicalRequestStage.Scheduled, world.RescheduleCount, 3, [1], new DateOnly(2027, 2, 1)),
            $"Clinic {held.ClinicId}", 1, 5, Start.AddDays(-4), Start.AddDays(-5),
            [new(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, Start.AddDays(-3))],
            null));
    }

    public Task<ClinicFacts?> ClinicAsync(int clinicId, CancellationToken cancellationToken) => Task.FromResult(Clinics.SingleOrDefault(c => c.Id == clinicId));

    public Task<bool> IsActiveReasonAsync(string reasonCode, CancellationToken cancellationToken) =>
        Task.FromResult(reasonCode is "crew-unavailable" or "other");

    public Task LockSlotAsync(AppointmentSlot slot, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<int> CountBookingsAsync(int requestId, AppointmentSlot slot, CancellationToken cancellationToken) =>
        Task.FromResult(world.Bookings.GetValueOrDefault(slot));

    public Task<(MedicalRequestCostEstimate Before, MedicalRequestCostEstimate After)?> EstimateAtAsync(
        int requestId, int clinicId, DateTimeOffset at, int by, CancellationToken cancellationToken) =>
        Task.FromResult<(MedicalRequestCostEstimate, MedicalRequestCostEstimate)?>((Estimate(1500m), Estimate(1800m)));

    private static MedicalRequestCostEstimate Estimate(decimal total) => new() { ClientId = Client, MedicalRequestId = RequestId, Total = total, CompanyTotal = total };

    public Task ApplyAsync(int requestId, ScheduleChangeDetails change, int maxReschedules, OutboxEvent outbox, CancellationToken cancellationToken)
    {
        world.Moves.Add((change, outbox));
        world.Held = new AppointmentSlot(change.ClinicId, change.AppointmentDate, change.AppointmentStartTime);
        return Task.CompletedTask;
    }

    async Task<ScheduleOptionsRequest?> IScheduleOptionsStore.GetRequestAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken) =>
        await FindAsync(requestId, cancellationToken) is { Slot: var s }
            ? new ScheduleOptionsRequest(
                s.Id, s.Stage, s.ScheduleConfirmed, s.ClinicId, s.AppointmentDate, s.AppointmentStartTime, s.TimeZoneId, s.ServiceTypeIds,
                new ScheduleWarningFacts(new DateOnly(2027, 1, 20), 4, s.JoiningDate), s.RescheduleCount)
            : null;

    public Task<IReadOnlyList<RescheduleReasonView>> ListReasonsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RescheduleReasonView>>([new("crew-unavailable", "Crew unavailable"), new("other", "Other")]);

    public Task<ClinicFacts?> GetClinicAsync(int clinicId, CancellationToken cancellationToken) => ClinicAsync(clinicId, cancellationToken);

    public Task<IReadOnlyList<ClinicFacts>> ListOfferedClinicsAsync(IReadOnlyCollection<int> serviceTypeIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ClinicFacts>>([.. Clinics.Where(c => Domain.Clinics.Clinic.OffersAll(c.ServiceTypeIds, serviceTypeIds))]);

    public Task<SlotBookings> CountBookingsAsync(IReadOnlyCollection<int> clinicIds, DateOnly from, DateOnly to, int? excludeDraftId, CancellationToken cancellationToken) =>
        Task.FromResult(new SlotBookings(world.Bookings.ToDictionary(b => (b.Key.ClinicId, b.Key.Date, b.Key.StartTime), b => b.Value)));

    public Task<DraftScheduleFacts?> GetDraftFactsAsync(int draftId, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<DraftUpdateOutcome> UpdateAsync(int draftId, uint version, ClinicScheduleDetails details, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<StoredClinicSchedule?> GetStoredAsync(int draftId, CancellationToken cancellationToken) => throw new NotSupportedException();
}

/// <summary>No company history: the projection uses the steps' targets.</summary>
internal sealed class WorldSlaFigures : ISlaPerformanceStore
{
    public Task<SlaPerformanceSettings> SettingsAsync(CancellationToken cancellationToken) => Task.FromResult(SlaPerformanceSettings.Default);

    public Task<IReadOnlyList<StepMedian>> StepMediansAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StepMedian>>([]);

    public Task<IReadOnlyList<MonthCompliance>> MonthlyComplianceAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<PeriodTotals> TotalsAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<AverageFigure> ClinicAverageAsync(int clinicId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<AverageFigure> ApprovalAverageAsync(DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<AverageFigure> OverallCycleAverageAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) => throw new NotSupportedException();
}
