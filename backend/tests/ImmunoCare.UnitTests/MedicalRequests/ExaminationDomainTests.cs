using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>Check In and Update Progress in the Domain (medical-request-detail.md, M3, M4): transitions and guarantees.</summary>
public sealed class ExaminationDomainTests
{
    private const int Tracker = 31;
    private const string Manila = "Asia/Manila";
    private static readonly DateTimeOffset ConfirmedAt = new(2026, 12, 9, 3, 0, 0, TimeSpan.Zero);

    // The appointment is 15 December 2026 at 10:15 in Manila (02:15 UTC); the crew member arrives at 10:05.
    private static readonly DateTimeOffset Arrived = new(2026, 12, 15, 2, 5, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Recorded = Arrived.AddMinutes(20);
    private static readonly Guid CheckInKey = Guid.Parse("1c2d3e4f-5a6b-4c7d-8e9f-0a1b2c3d4e5f");
    private static readonly Guid ProgressKey = Guid.Parse("2d3e4f5a-6b7c-4d8e-9f0a-1b2c3d4e5f6a");

    private const int PhysicalExam = 101;
    private const int DrugTest = 102;
    private const int Evaluation = 103;
    private const int ChestXray = 104;

    private static readonly ProcedureTemplate[] Peme =
    [
        new("Medical History & Physical Exam", ProcedureKind.Examination, false, 10),
        new("Drug & Alcohol Test", ProcedureKind.DrugTest, true, 20),
        new("Fit-to-Work Evaluation", ProcedureKind.Evaluation, false, 30),
        new("Chest X-ray", ProcedureKind.Imaging, false, 40),
    ];

    private static MedicalRequest Confirmed()
    {
        var request = MedicalRequest.CreateDraft("MR-2026-000231", MedicalRequestDraftTests.Details(), MedicalRequestDraftTests.Today);
        request.Id = 1924;
        request.ClientId = 3;
        request.ClinicId = 4;
        request.AppointmentDate = new DateOnly(2026, 12, 15);
        request.AppointmentStartTime = new TimeOnly(10, 15);
        request.AppointmentTimeZoneId = Manila;
        request.Submit(new SubmissionDetails("IMC-REQ-2026-000001", ConfirmedAt.AddDays(-2), 12, true, Guid.NewGuid(), "{\"ready\":true}"));
        request.Approve(19, ConfirmedAt.AddDays(-1), null, Guid.NewGuid());
        request.ConfirmSchedule(new ScheduleConfirmation(
            request.AppointmentDate.Value, request.AppointmentStartTime.Value, Manila, "WC-PEME-2026-10402", null, Peme, 23, ConfirmedAt, Guid.NewGuid()));

        // As saved: each procedure has its own id.
        int[] ids = [PhysicalExam, DrugTest, Evaluation, ChestXray];
        for (var i = 0; i < ids.Length; i++)
        {
            request.Procedures[i].Id = ids[i];
        }

        return request;
    }

    private static MedicalRequest CheckedIn()
    {
        var request = Confirmed();
        request.CheckIn(new CheckInDetails(Arrived, Tracker, Recorded, CheckInKey));
        return request;
    }

    private static ProgressUpdate Update(params ProcedureProgress[] procedures) => new(procedures, Tracker, Recorded.AddHours(2), ProgressKey);

    private static ProcedureProgress Completed(int id, DateTimeOffset? at = null) => new(id, ProcedureStatus.Completed, at ?? Arrived.AddHours(1), null);

    [Fact]
    public void CheckIn_MovesToInProgress_WithWhoWhenAndTheKeyInTheHistory_AtTheArrivalTime()
    {
        var request = CheckedIn();

        Assert.Equal(MedicalRequestStage.InProgress, request.Stage);
        Assert.True(request.IsCheckedIn);
        Assert.Equal((Arrived, Tracker), (request.CheckedInAt!.Value, request.CheckedInBy!.Value));
        var entry = request.StatusHistory[^1];
        Assert.Equal((MedicalRequestStage.Scheduled, MedicalRequestStage.InProgress, Arrived, Tracker, CheckInKey),
            (entry.FromStatus, entry.ToStatus, entry.ChangedAt, entry.ChangedBy!.Value, entry.IdempotencyKey!.Value));
    }

    [Fact]
    public void CheckIn_LeavesTheProceduresAsTheyWere()
    {
        var request = CheckedIn();

        Assert.Equal(
            [ProcedureStatus.Scheduled, ProcedureStatus.Scheduled, ProcedureStatus.Pending, ProcedureStatus.Scheduled],
            request.Procedures.Select(p => p.Status));
    }

    [Fact]
    public void CheckIn_WithoutAConfirmedSchedule_IsImpossible()
    {
        var request = CheckedIn();

        Assert.Throws<InvalidOperationException>(() => request.CheckIn(new CheckInDetails(Arrived, Tracker, Recorded, Guid.NewGuid())));
    }

    [Fact]
    public void CheckIn_NeedsWhoAKeyAndATimeThatHasPassed()
    {
        Assert.Throws<ArgumentException>(() => Confirmed().CheckIn(new CheckInDetails(Arrived, 0, Recorded, CheckInKey)));
        Assert.Throws<ArgumentException>(() => Confirmed().CheckIn(new CheckInDetails(Arrived, Tracker, Recorded, Guid.Empty)));
        Assert.Throws<ArgumentException>(() => Confirmed().CheckIn(new CheckInDetails(Recorded.AddMinutes(1), Tracker, Recorded, CheckInKey)));
    }

    [Fact]
    public void UpdateProgress_ChangesOnlyWhatChanged_AndKeepsOneHistoryRowEach()
    {
        var request = CheckedIn();
        var finished = Arrived.AddHours(1);

        var changed = request.UpdateProgress(Update(
            Completed(PhysicalExam, finished),
            new ProcedureProgress(DrugTest, ProcedureStatus.NotRequired, null, null),
            new ProcedureProgress(ChestXray, ProcedureStatus.Scheduled, null, null)));

        Assert.Equal(2, changed);
        var exam = request.Procedures.Single(p => p.Id == PhysicalExam);
        Assert.Equal((ProcedureStatus.Completed, finished, Tracker), (exam.Status, exam.CompletedAt!.Value, exam.StatusChangedBy!.Value));
        Assert.Equal(ProcedureStatus.NotRequired, request.Procedures.Single(p => p.Id == DrugTest).Status);
        Assert.Collection(
            request.ProcedureChanges,
            c => Assert.Equal((PhysicalExam, ProcedureStatus.Scheduled, ProcedureStatus.Completed, finished, ProgressKey),
                (c.MedicalRequestProcedureId, c.FromStatus, c.ToStatus, c.CompletedAt!.Value, c.IdempotencyKey!.Value)),
            c => Assert.Equal((DrugTest, ProcedureStatus.NotRequired, (DateTimeOffset?)null), (c.MedicalRequestProcedureId, c.ToStatus, c.CompletedAt)));
    }

    [Fact]
    public void UpdateProgress_AWaivedProcedure_KeepsItsReason_AndACorrectionClearsIt()
    {
        var request = CheckedIn();
        request.UpdateProgress(Update(new ProcedureProgress(ChestXray, ProcedureStatus.Waived, null, "clinic-unable")));

        Assert.Equal("clinic-unable", request.Procedures.Single(p => p.Id == ChestXray).WaiveReasonCode);

        request.UpdateProgress(Update(new ProcedureProgress(ChestXray, ProcedureStatus.InProgress, null, null)));

        var xray = request.Procedures.Single(p => p.Id == ChestXray);
        Assert.Equal((ProcedureStatus.InProgress, (string?)null), (xray.Status, xray.WaiveReasonCode));
        Assert.Equal(
            [(ProcedureStatus.Scheduled, ProcedureStatus.Waived), (ProcedureStatus.Waived, ProcedureStatus.InProgress)],
            request.ProcedureChanges.Select(c => (c.FromStatus, c.ToStatus)));
    }

    [Fact]
    public void UpdateProgress_TheEvaluation_IsRecordedWithTheResults_NotHere() =>
        Assert.Throws<ArgumentException>(() => CheckedIn().UpdateProgress(Update(Completed(Evaluation))));

    [Fact]
    public void UpdateProgress_NotRequired_IsOnlyForAConditionalProcedure_AndWaived_OnlyForARequiredOne()
    {
        Assert.Throws<ArgumentException>(() => CheckedIn().UpdateProgress(Update(new ProcedureProgress(PhysicalExam, ProcedureStatus.NotRequired, null, null))));
        Assert.Throws<ArgumentException>(() => CheckedIn().UpdateProgress(Update(new ProcedureProgress(DrugTest, ProcedureStatus.Waived, null, "clinic-unable"))));
        Assert.Throws<ArgumentException>(() => CheckedIn().UpdateProgress(Update(new ProcedureProgress(ChestXray, ProcedureStatus.Waived, null, null))));
    }

    [Fact]
    public void UpdateProgress_ACompletedTime_IsBetweenTheCheckInAndNow()
    {
        Assert.Throws<ArgumentException>(() => CheckedIn().UpdateProgress(Update(Completed(PhysicalExam, Arrived.AddMinutes(-1)))));
        Assert.Throws<ArgumentException>(() => CheckedIn().UpdateProgress(Update(Completed(PhysicalExam, Recorded.AddHours(3)))));
        Assert.Throws<ArgumentException>(() => CheckedIn().UpdateProgress(Update(new ProcedureProgress(PhysicalExam, ProcedureStatus.Completed, null, null))));
    }

    [Fact]
    public void UpdateProgress_PendingIsNotAStatusItSets() =>
        Assert.Throws<ArgumentException>(() => CheckedIn().UpdateProgress(Update(new ProcedureProgress(PhysicalExam, ProcedureStatus.Pending, null, null))));

    [Fact]
    public void UpdateProgress_BeforeCheckIn_OrForAnotherRequestsProcedure_IsImpossible()
    {
        Assert.Throws<InvalidOperationException>(() => Confirmed().UpdateProgress(Update(Completed(PhysicalExam))));
        Assert.Throws<InvalidOperationException>(() => CheckedIn().UpdateProgress(Update(Completed(999))));
    }

    [Fact]
    public void UpdateProgress_NeedsWhoAKeyAndProcedures_EachListedOnce()
    {
        var request = CheckedIn();

        Assert.Throws<ArgumentException>(() => request.UpdateProgress(new ProgressUpdate([Completed(PhysicalExam)], 0, Recorded, ProgressKey)));
        Assert.Throws<ArgumentException>(() => request.UpdateProgress(new ProgressUpdate([Completed(PhysicalExam)], Tracker, Recorded, Guid.Empty)));
        Assert.Throws<ArgumentException>(() => request.UpdateProgress(new ProgressUpdate([], Tracker, Recorded, ProgressKey)));
        Assert.Throws<ArgumentException>(() => request.UpdateProgress(Update(Completed(PhysicalExam), Completed(PhysicalExam))));
        Assert.Empty(request.ProcedureChanges);
    }

    [Fact]
    public void TheFinishedStatuses_AreCompletedWaivedAndNotRequired()
    {
        Assert.Equal(
            [ProcedureStatus.Completed, ProcedureStatus.Waived, ProcedureStatus.NotRequired],
            Enum.GetValues<ProcedureStatus>().Where(ProcedureStatuses.IsFinished));
    }
}
