using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// The reschedule request, Module C1 (medical-request-actions.md, Part 2, decisions 7 to 9), on PostgreSQL with the real
/// handler and store: the slot moved and freed, another clinic sent back for confirmation, two requests racing for one
/// place, check-in, and the migration.
/// </summary>
public sealed partial class RequestActionApprovalTests
{
    private async Task<ChangeRequestResult<ChangeRequestChange>> AskAsync(int requestId, AppointmentSlot to, string? note = null)
    {
        await using var scope = Demo(database.DemoUserId, Permissions.MedicalRequestsRequestReschedule);
        return await Commands(scope).CreateAsync(
            requestId,
            new CreateChangeRequestInput(
                "Reschedule", JsonDocument.Parse(new RescheduleChange(to.ClinicId, to.Date, to.StartTime).ToJson()).RootElement, "crew-unavailable", note, true, await VersionAsync(requestId)),
            Guid.NewGuid().ToString(),
            CancellationToken.None);
    }

    private async Task<int> AskedAsync(int requestId, AppointmentSlot to, string? note = null)
    {
        var asked = await AskAsync(requestId, to, note);
        Assert.True(asked.Outcome == ChangeRequestOutcome.Done, $"{asked.Outcome} {asked.Code} {string.Join(',', asked.Errors?.SelectMany(e => e.Value) ?? [])}");
        Assert.Equal(ChangeRequestStatus.PendingApproval, asked.Value!.Status);
        return asked.Value.ApprovalInstanceId!.Value;
    }

    private async Task<ChangeRequestResult<ChangeRequestChange>> ApproveChangeAsync(int instanceId) =>
        await DecideAsync(hrManagerId, instanceId, 1, ApprovalDecisionKind.Approved, new(await InstanceVersionAsync(instanceId)));

    private RequestSchedulingService Scheduling(IServiceProvider provider) => new(
        provider.GetRequiredService<IRequestSchedulingStore>(), provider.GetRequiredService<ICurrentUser>(),
        new Granted(Permissions.MedicalRequestsSchedule, Permissions.MedicalRequestsApprove), TimeProvider.System);

    private async Task ConfirmAsync(int id, string reference)
    {
        await using var scope = Demo(medicalOfficerId);
        var confirmed = await Scheduling(scope.ServiceProvider).ConfirmAsync(
            id, new ConfirmScheduleInput(await VersionAsync(id), null, null, reference, null), Guid.NewGuid().ToString(), CancellationToken.None);
        Assert.Equal(ScheduleOutcome.Done, confirmed.Outcome);
    }

    private AppointmentSlot HealthFirst(int weeks, string time) => new(healthFirstId, Tuesday(weeks), TimeOnly.Parse(time));

    private Task<string> StateAsync(int id) => database.ScalarAsync<string>($"""
        SELECT "Stage" || ' ' || "ClinicId" || ' ' || "AppointmentDate" || ' ' || to_char("AppointmentStartTime", 'HH24:MI') || ' ' || COALESCE("ScheduleReference", '-') || ' ' || "RescheduleCount"
        FROM "MedicalRequests" WHERE "Id" = {id}
        """);

    private static string Text(AppointmentSlot slot) => $"{slot.ClinicId} {slot.Date:yyyy-MM-dd} {slot.StartTime:HH\\:mm}";

    private Task<long> HoldersAsync(AppointmentSlot slot) => CountAsync($"""
        SELECT count(*) FROM "MedicalRequests" WHERE "ClinicId" = {slot.ClinicId} AND "AppointmentDate" = '{slot.Date:yyyy-MM-dd}'
          AND "AppointmentStartTime" = '{slot.StartTime:HH\:mm}' AND "Stage" NOT IN ('Draft', 'Rejected', 'Cancelled')
        """);

    [DatabaseFact]
    public async Task AnApprovedReschedule_FreesTheOldSlot_TakesTheNew_AndRecordsBoth()
    {
        var id = await ApprovedRequestAsync(13);
        await ConfirmAsync(id, "HF-13");
        var (from, to) = (HealthFirst(13, "09:00"), HealthFirst(14, "10:00"));

        var instanceId = await AskedAsync(id, to, Secret);

        // Nothing is held while it waits.
        Assert.Equal((1L, 0L), (await HoldersAsync(from), await HoldersAsync(to)));
        var approved = await ApproveChangeAsync(instanceId);

        Assert.Equal((ChangeRequestOutcome.Done, ChangeRequestStatus.Applied), (approved.Outcome, approved.Value!.Status));
        Assert.Equal($"Scheduled {Text(to)} HF-13 1", await StateAsync(id));
        Assert.Equal((0L, 1L), (await HoldersAsync(from), await HoldersAsync(to)));
        Assert.True(await CountAsync($"""SELECT count(*) FROM "MedicalRequestProcedures" WHERE "MedicalRequestId" = {id}""") > 0);

        // The before appointment, in the schedule history and on the change request; the note only in those tables.
        Assert.Equal($"{Text(from)} {Text(to)} crew-unavailable {Secret} {hrManagerId}", await database.ScalarAsync<string>($"""
            SELECT "FromClinicId" || ' ' || "FromDate" || ' ' || to_char("FromStartTime", 'HH24:MI') || ' ' || "ToClinicId" || ' ' || "ToDate" || ' ' || to_char("ToStartTime", 'HH24:MI')
                   || ' ' || "ReasonCode" || ' ' || "Note" || ' ' || "ChangedBy"
            FROM "MedicalRequestScheduleChanges" WHERE "MedicalRequestId" = {id}
            """));
        Assert.Equal($"{from.Date:yyyy-MM-dd}", await database.ScalarAsync<string>($"""SELECT "Before"::jsonb ->> 'appointmentDate' FROM "ChangeRequests" WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "OutboxMessages" WHERE "Type" = 'MedicalRequestRescheduled' AND ("Payload"::jsonb->>'requestId')::int = {id} AND "Payload"::text NOT LIKE '%{Secret}%'"""));

        // Its version, its journal rows and its Process Tracking row.
        Assert.Equal($"1.2 rescheduled appointment {hrManagerId}", await LastVersionAsync(id));
        Assert.Equal("change-request.submitted,change-request.step-approved,change-request.applied,schedule.rescheduled", await database.ScalarAsync<string>($"""
            SELECT string_agg("ActionCode", ',' ORDER BY "Category", "ChainSeq") FROM "MedicalRequestEvents"
            WHERE "MedicalRequestId" = {id} AND ("Category" = 'Actions' OR "ActionCode" = 'schedule.rescheduled')
            """));
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "Parameters"::text LIKE '%{Secret}%'"""));
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id} AND "Reason" = 'ClinicChanged'"""));
        await using var scope = Demo(database.DemoUserId);
        var fact = Assert.Single((await scope.ServiceProvider.GetRequiredService<IProcessTrackingStore>().ReadAsync(id, CancellationToken.None))!.ChangeRequests!);
        Assert.Equal((ChangeRequestKind.Reschedule, ChangeRequestStatus.Applied, RequestMilestones.MedicalExamination), (fact.Kind, fact.Status, fact.ParentKey));
    }

    [DatabaseFact]
    public async Task AnotherClinic_SendsItBackToApproved_WithANewEstimate_UntilThatClinicConfirms()
    {
        var id = await ApprovedRequestAsync(15);
        await ConfirmAsync(id, "HF-15");

        // The first other clinic the form offers, and its first free slot.
        AppointmentSlot to;
        ReschedulePreviewView preview;
        await using (var scope = Demo(database.DemoUserId, Permissions.MedicalRequestsRequestReschedule, Permissions.MedicalRequestsViewCost))
        {
            var previews = scope.ServiceProvider.GetRequiredService<IReschedulePreviews>();
            var offered = (await previews.OptionsAsync(id, null, null, CancellationToken.None)).Value!.Schedule.Clinics.First(c => c.Id != healthFirstId);
            var day = (await previews.OptionsAsync(id, offered.Id, $"{Tuesday(16):yyyy-MM}", CancellationToken.None)).Value!.Schedule.Days.First(d => d.Status == "available");
            to = new AppointmentSlot(offered.Id, day.Date, TimeOnly.Parse(day.Slots.First(s => s.Status == "available").StartTime));
            preview = (await previews.PreviewAsync(
                id, new ReschedulePreviewInput(JsonDocument.Parse(new RescheduleChange(to.ClinicId, to.Date, to.StartTime).ToJson()).RootElement), CancellationToken.None)).Value!;
        }

        Assert.True(preview.NeedsReconfirmation);

        // The preview's estimate was only worked out: the current one is still the approved one.
        Assert.Equal("Approved", await database.ScalarAsync<string>($"""SELECT "Reason" FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id} AND "IsCurrent" """));

        Assert.Equal(ChangeRequestOutcome.Done, (await ApproveChangeAsync(await AskedAsync(id, to))).Outcome);

        Assert.Equal($"Approved {Text(to)} - 1", await StateAsync(id));
        Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestProcedures" WHERE "MedicalRequestId" = {id}"""));
        Assert.Equal($"ClinicChanged {preview.Estimate!.After.Total.Amount}", await database.ScalarAsync<string>(
            $"""SELECT "Reason" || ' ' || "Total" FROM "MedicalRequestCostEstimates" WHERE "MedicalRequestId" = {id} AND "IsCurrent" AND "FrozenAt" IS NOT NULL"""));
        Assert.Equal($"1.2 rescheduled clinic,appointment {hrManagerId}", await LastVersionAsync(id));

        // The way back isn't an approval: one in the journal, and the page still names the Medical Officer.
        Assert.Equal(1L, await CountAsync($"""SELECT count(*) FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" = 'approval.approved'"""));
        await using (var scope = Demo(database.DemoUserId))
        {
            var data = (await scope.ServiceProvider.GetRequiredService<IRequestDetailStore>().FindAsync(id, new RequestScopeViewer(database.DemoUserId, false, false, false, []), CancellationToken.None))!;
            Assert.Equal(medicalOfficerId, OverviewBuilder.Decider(data));
            var milestones = RequestWorkflow.Build(data.Stage, data.RequestedAt, data.History, data.AppointmentDate);
            Assert.Equal([MilestoneState.Completed, MilestoneState.Current], milestones.Skip(1).Take(2).Select(m => m.State));
        }

        await ConfirmAsync(id, "NEW-15");
        Assert.Equal($"Scheduled {Text(to)} NEW-15 1", await StateAsync(id));
        Assert.Equal($"1.3 schedule-confirmed appointment {medicalOfficerId}", await LastVersionAsync(id));

        // Each confirmation in the journal names the slot it confirmed.
        Assert.Equal($"{healthFirstId},{to.ClinicId}", await database.ScalarAsync<string>($"""
            SELECT string_agg("Parameters"::jsonb ->> 'clinicId', ',' ORDER BY "ChainSeq") FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" = 'schedule.confirmed'
            """));
    }

    [DatabaseFact]
    public async Task BeforeTheConfirmation_TheAppointmentMoves_AndTheRequestStaysApproved()
    {
        var id = await ApprovedRequestAsync(17);
        var to = HealthFirst(18, "10:00");

        var instanceId = await AskedAsync(id, to);
        // Nobody confirms an appointment that is about to move.
        await using (var scope = Demo(medicalOfficerId))
        {
            var early = await Scheduling(scope.ServiceProvider).ConfirmAsync(
                id, new ConfirmScheduleInput(await VersionAsync(id), null, null, "HF-17", null), Guid.NewGuid().ToString(), CancellationToken.None);
            Assert.Equal((ScheduleOutcome.ReschedulePending, SchedulingCodes.ReschedulePending), (early.Outcome, early.Code));
        }

        Assert.Equal(ChangeRequestOutcome.Done, (await ApproveChangeAsync(instanceId)).Outcome);
        Assert.Equal($"Approved {Text(to)} - 1", await StateAsync(id));

        await ConfirmAsync(id, "HF-17");
        Assert.Equal($"{to.Date:yyyy-MM-dd}", await database.ScalarAsync<string>(
            $"""SELECT "Parameters"::jsonb ->> 'date' FROM "MedicalRequestEvents" WHERE "MedicalRequestId" = {id} AND "ActionCode" = 'schedule.confirmed'"""));
    }

    [DatabaseFact]
    public async Task TwoReschedules_RacingForTheLastPlace_ExactlyOneWins()
    {
        var (first, second) = (await ApprovedRequestAsync(19), await ApprovedRequestAsync(20));
        var to = HealthFirst(21, "10:00");
        var capacity = await database.ScalarAsync<int>($"""SELECT "CapacityPerSlot" FROM "Clinics" WHERE "Id" = {healthFirstId}""");
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "Clinics" SET "CapacityPerSlot" = 1 WHERE "Id" = {healthFirstId}"""));
        try
        {
            // Both may wait for approval; only the approvals compete.
            var instances = new[] { await AskedAsync(first, to), await AskedAsync(second, to) };
            var results = await Task.WhenAll(instances.Select(ApproveChangeAsync));

            var lost = Assert.Single(results, r => r.Outcome != ChangeRequestOutcome.Done);
            Assert.Equal((ChangeRequestOutcome.Conflict, SchedulingCodes.SlotTaken), (lost.Outcome, lost.Code));
            Assert.Equal(1L, await HoldersAsync(to));

            // The loser saved nothing: it still waits, on its own slot, and a new request for the full slot is refused.
            var (loser, week) = results[0] == lost ? (first, 19) : (second, 20);
            Assert.Equal($"Approved {Text(HealthFirst(week, "09:00"))} - 0", await StateAsync(loser));
            Assert.Equal("PendingApproval", await database.ScalarAsync<string>($"""SELECT "Status" FROM "ChangeRequests" WHERE "MedicalRequestId" = {loser}"""));
            Assert.Equal(0L, await CountAsync($"""SELECT count(*) FROM "ApprovalStepDecisions" d JOIN "ApprovalInstances" i ON i."Id" = d."InstanceId" WHERE i."MedicalRequestId" = {loser}"""));
            var late = await AskAsync(await ApprovedRequestAsync(22), to);
            Assert.Equal(["slot-available"], late.Errors![RescheduleFields.Impact]);
        }
        finally
        {
            Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""UPDATE "Clinics" SET "CapacityPerSlot" = {capacity} WHERE "Id" = {healthFirstId}"""));
        }
    }

    [DatabaseFact]
    public async Task ACheckIn_StopsAReschedule_EvenOneAlreadyWaiting()
    {
        var id = await ApprovedRequestAsync(23);
        await ConfirmAsync(id, "HF-23");
        var instanceId = await AskedAsync(id, HealthFirst(24, "10:00"));

        // The check-in's own rules need the appointment day; its result is what matters here.
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, $"""
            UPDATE "MedicalRequests" SET "Stage" = 'InProgress', "CheckedInAt" = now(), "CheckedInBy" = {medicalOfficerId} WHERE "Id" = {id}
            """));

        var refused = await ApproveChangeAsync(instanceId);
        Assert.Equal((ChangeRequestOutcome.Conflict, ChangeRequestCodes.CannotApply), (refused.Outcome, refused.Code));
        Assert.Equal($"InProgress {Text(HealthFirst(23, "09:00"))} HF-23 0", await StateAsync(id));
        var asked = await AskAsync(id, HealthFirst(24, "10:00"));
        Assert.Equal((ChangeRequestOutcome.Conflict, ChangeRequestCodes.WrongStatus), (asked.Outcome, asked.Code));
    }

    [DatabaseFact]
    public async Task TheRescheduleMigration_GoesDownAndUpAgain_ThroughTheIdempotentScriptTwice()
    {
        const string rule = """SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conname = 'CK_MedicalRequests_ScheduleConfirmation'""";
        const string rows = """SELECT md5(string_agg(r::text, '|' ORDER BY "Id")) FROM "MedicalRequests" r""";
        var (ruleBefore, before) = (await database.ScalarAsync<string>(rule), await database.ScalarAsync<string>(rows));
        Assert.DoesNotContain("\"RescheduleCount\" = 0", ruleBefore, StringComparison.Ordinal);

        string script;
        await using (var owner = TestDatabase.Services(database.OwnerConnectionString))
        await using (var scope = owner.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Infrastructure.Persistence.ImmunoCareDbContext>();
            var migrator = db.GetService<IMigrator>();
            await migrator.MigrateAsync("EditChangeRequests");
            script = migrator.GenerateScript("EditChangeRequests", options: MigrationsSqlGenerationOptions.Idempotent);
        }

        Assert.Contains("\"RescheduleCount\" = 0", await database.ScalarAsync<string>(rule), StringComparison.Ordinal);
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, script));
        Assert.Null(await TestDatabase.TryExecuteAsync(database.OwnerConnectionString, script));

        // Later migrations' tables were made again too.
        await RestoreAfterMigrationAsync();

        Assert.Equal((ruleBefore, before), (await database.ScalarAsync<string>(rule), await database.ScalarAsync<string>(rows)));
    }
}
