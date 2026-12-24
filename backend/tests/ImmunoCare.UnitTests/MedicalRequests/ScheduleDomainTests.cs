using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>Confirm Schedule and Reschedule in the Domain (medical-request-detail.md, S3–S5): transitions and guarantees.</summary>
public sealed class ScheduleDomainTests
{
    private const int Scheduler = 23;
    private const string Manila = "Asia/Manila";
    private static readonly DateTimeOffset At = new(2026, 12, 9, 3, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Requested = new(2026, 12, 15);
    private static readonly TimeOnly TenFifteen = new(10, 15);
    private static readonly Guid Key = Guid.Parse("9a1b2c3d-4e5f-4a6b-8c7d-0e1f2a3b4c5d");

    private static readonly ProcedureTemplate[] Peme =
    [
        new("Medical History & Physical Exam", ProcedureKind.Examination, false, 10),
        new("Drug & Alcohol Test", ProcedureKind.DrugTest, true, 60),
        new("Fit-to-Work Evaluation", ProcedureKind.Evaluation, false, 70),
        new("Seafarer Medical Certificate (STCW / Flag State)", ProcedureKind.Deliverable, false, 80),
        new("Chest X-ray", ProcedureKind.Imaging, false, 30),
    ];

    private static MedicalRequest Approved(int? clinicId = 4)
    {
        var request = MedicalRequest.CreateDraft("MR-2026-000231", MedicalRequestDraftTests.Details(), MedicalRequestDraftTests.Today);
        request.Id = 1924;
        request.ClientId = 3;
        request.ClinicId = clinicId;
        if (clinicId is not null)
        {
            request.AppointmentDate = Requested;
            request.AppointmentStartTime = TenFifteen;
            request.AppointmentTimeZoneId = Manila;
        }

        request.Submit(new SubmissionDetails("IMC-REQ-2026-000001", At.AddDays(-2), 12, true, Guid.NewGuid(), "{\"ready\":true}"));
        request.Approve(19, At.AddDays(-1), null, Guid.NewGuid());
        return request;
    }

    private static ScheduleConfirmation Confirmation(
        string reference = "WC-PEME-2026-10402", IReadOnlyList<ProcedureTemplate>? procedures = null, TimeOnly? time = null, int? documentId = null) =>
        new(Requested, time ?? TenFifteen, Manila, reference, documentId, procedures ?? Peme, Scheduler, At, Key);

    private static MedicalRequest Confirmed()
    {
        var request = Approved();
        request.ConfirmSchedule(Confirmation());
        return request;
    }

    private static ScheduleChangeDetails Change(
        int clinicId = 4, DateOnly? date = null, TimeOnly? time = null, string? reference = null, string? note = null) =>
        new(clinicId, date ?? Requested.AddDays(1), time ?? new TimeOnly(9, 0), Manila, "crew-unavailable", note, reference,
            Scheduler, At.AddHours(1), Guid.Parse("0b1c2d3e-4f5a-4b6c-8d7e-9f0a1b2c3d4e"));

    [Fact]
    public void ConfirmSchedule_MovesToScheduled_WithTheReferenceWhoWhenAndTheKeyInTheHistory()
    {
        var request = Approved();

        request.ConfirmSchedule(Confirmation(reference: "  WC-PEME-2026-10402 ", time: new TimeOnly(11, 0), documentId: 140));

        Assert.Equal(MedicalRequestStage.Scheduled, request.Stage);
        Assert.True(request.IsScheduleConfirmed);
        Assert.Equal(
            ("WC-PEME-2026-10402", At, Scheduler, 140, Requested, new TimeOnly(11, 0), Manila, 0),
            (request.ScheduleReference, request.ScheduleConfirmedAt!.Value, request.ScheduleConfirmedBy!.Value,
                request.ScheduleConfirmationDocumentId!.Value, request.AppointmentDate!.Value, request.AppointmentStartTime!.Value,
                request.AppointmentTimeZoneId, request.RescheduleCount));
        var entry = request.StatusHistory.Last();
        Assert.Equal(
            (MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, At, Scheduler, Key),
            (entry.FromStatus!.Value, entry.ToStatus, entry.ChangedAt, entry.ChangedBy!.Value, entry.IdempotencyKey!.Value));
    }

    [Fact]
    public void ConfirmSchedule_CopiesTheProceduresInOrder_WithoutDeliverables_TheEvaluationPending()
    {
        var request = Approved();

        request.ConfirmSchedule(Confirmation());

        Assert.Equal(
            [
                ("Medical History & Physical Exam", ProcedureKind.Examination, false, ProcedureStatus.Scheduled, 10),
                ("Chest X-ray", ProcedureKind.Imaging, false, ProcedureStatus.Scheduled, 20),
                ("Drug & Alcohol Test", ProcedureKind.DrugTest, true, ProcedureStatus.Scheduled, 30),
                ("Fit-to-Work Evaluation", ProcedureKind.Evaluation, false, ProcedureStatus.Pending, 40),
            ],
            request.Procedures.Select(p => (p.Name, p.Kind, p.IsConditional, p.Status, p.SortOrder)));
        Assert.All(request.Procedures, p => Assert.Equal((3, 1924, At, (int?)Scheduler), (p.ClientId, p.MedicalRequestId, p.StatusChangedAt, p.StatusChangedBy)));
    }

    [Fact]
    public void ConfirmSchedule_WithoutAPackage_HasNoProcedures()
    {
        var request = Approved();

        request.ConfirmSchedule(Confirmation(procedures: []));

        Assert.Empty(request.Procedures);
        Assert.Equal(MedicalRequestStage.Scheduled, request.Stage);
    }

    [Fact]
    public void ConfirmSchedule_OnlyFromApproved()
    {
        var confirmed = Confirmed();

        Assert.Throws<InvalidOperationException>(() => confirmed.ConfirmSchedule(Confirmation()));
    }

    [Fact]
    public void ConfirmSchedule_NeedsAClinic()
    {
        Assert.Throws<InvalidOperationException>(() => Approved(clinicId: null).ConfirmSchedule(Confirmation()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("WC PEME")]
    [InlineData("WC#1")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZABCDEFGHIJKLMNOPQRSTUVWXY")]
    public void ConfirmSchedule_RefusesAMissingOrMalformedReference(string reference)
    {
        var request = Approved();

        Assert.Throws<ArgumentException>(() => request.ConfirmSchedule(Confirmation(reference: reference)));
        Assert.Equal(MedicalRequestStage.Approved, request.Stage);
    }

    [Theory]
    [InlineData("WC-PEME-2026-10402", true)]
    [InlineData("a/b_c.d-9", true)]
    [InlineData("X", true)]
    [InlineData("ABC\n", false)]
    [InlineData("ÀBC", false)]
    public void TheReferenceRule(string reference, bool valid) =>
        Assert.Equal(valid, ScheduleReferenceNumber.IsValid(reference));

    [Fact]
    public void ConfirmSchedule_NeedsWhoAndAKey()
    {
        var request = Approved();

        Assert.Throws<ArgumentException>(() => request.ConfirmSchedule(Confirmation() with { ConfirmedBy = 0 }));
        Assert.Throws<ArgumentException>(() => request.ConfirmSchedule(Confirmation() with { IdempotencyKey = Guid.Empty }));
        Assert.Throws<ArgumentException>(() => request.ConfirmSchedule(Confirmation() with { TimeZoneId = " " }));
    }

    [Fact]
    public void Reschedule_MovesTheSlot_AndRecordsTheOldAndNew_InTheSameStatus()
    {
        var request = Confirmed();
        var historyCount = request.StatusHistory.Count;

        request.Reschedule(Change(clinicId: 9, reference: "HF-2026-55", note: "  Crew delayed.  "), maxReschedules: 3);

        Assert.Equal(MedicalRequestStage.Scheduled, request.Stage);
        Assert.Equal(historyCount, request.StatusHistory.Count);
        Assert.Equal((9, Requested.AddDays(1), new TimeOnly(9, 0), "HF-2026-55", 1),
            (request.ClinicId!.Value, request.AppointmentDate!.Value, request.AppointmentStartTime!.Value, request.ScheduleReference, request.RescheduleCount));
        var change = Assert.Single(request.ScheduleChanges);
        Assert.Equal(
            (4, Requested, TenFifteen, 9, Requested.AddDays(1), new TimeOnly(9, 0), "crew-unavailable", "Crew delayed.", Scheduler, 3, 1924),
            (change.FromClinicId, change.FromDate, change.FromStartTime, change.ToClinicId, change.ToDate, change.ToStartTime,
                change.ReasonCode, change.Note, change.ChangedBy, change.ClientId, change.MedicalRequestId));
    }

    [Fact]
    public void MoveAppointment_AtTheSameClinic_KeepsTheConfirmation()
    {
        var request = Confirmed();

        request.MoveAppointment(Change(), maxReschedules: 3);

        Assert.True(request.IsScheduleConfirmed);
        Assert.Equal(("WC-PEME-2026-10402", 4, 1, Requested.AddDays(1)), (request.ScheduleReference, request.Procedures.Count, request.RescheduleCount, request.AppointmentDate!.Value));
        Assert.Equal(Requested, Assert.Single(request.ScheduleChanges).FromDate);
    }

    [Fact]
    public void MoveAppointment_ToAnotherClinic_GoesBackToApproved_UntilThatClinicConfirms()
    {
        var request = Confirmed();

        request.MoveAppointment(Change(clinicId: 9), maxReschedules: 3);

        Assert.Equal((MedicalRequestStage.Approved, false, 9, 1), (request.Stage, request.IsScheduleConfirmed, request.ClinicId!.Value, request.RescheduleCount));
        Assert.Null(request.ScheduleReference);
        Assert.Null(request.ScheduleConfirmedAt);
        Assert.Null(request.ScheduleConfirmedBy);
        Assert.Null(request.ScheduleConfirmationDocumentId);
        Assert.Empty(request.Procedures);
        Assert.Equal((MedicalRequestStage.Scheduled, MedicalRequestStage.Approved), (request.StatusHistory.Last().FromStatus!.Value, request.StatusHistory.Last().ToStatus));

        request.ConfirmSchedule(Confirmation(reference: "HF-1"));

        Assert.Equal(("HF-1", 4), (request.ScheduleReference, request.Procedures.Count));
    }

    [Fact]
    public void MoveAppointment_BeforeTheConfirmation_StaysApproved_AndCounts()
    {
        var request = Approved();
        var history = request.StatusHistory.Count;

        request.MoveAppointment(Change(clinicId: 9), maxReschedules: 3);

        Assert.Equal((MedicalRequestStage.Approved, history, 1), (request.Stage, request.StatusHistory.Count, request.RescheduleCount));
    }

    [Fact]
    public void MoveAppointment_IsRefusedAfterCheckIn_AtTheLimit_WithoutAnAppointment_OrToTheSameSlot()
    {
        var checkedIn = Confirmed();
        checkedIn.CheckIn(new CheckInDetails(At, Scheduler, At, Guid.NewGuid()));

        Assert.Throws<InvalidOperationException>(() => checkedIn.MoveAppointment(Change(), maxReschedules: 3));
        Assert.Throws<InvalidOperationException>(() => Confirmed().MoveAppointment(Change(), maxReschedules: 0));
        Assert.Throws<InvalidOperationException>(() => Approved(clinicId: null).MoveAppointment(Change(), maxReschedules: 3));
        Assert.Throws<ArgumentException>(() => Confirmed().MoveAppointment(Change(date: Requested, time: TenFifteen), maxReschedules: 3));
        Assert.Throws<ArgumentException>(() => Confirmed().MoveAppointment(Change(reference: "HF-1"), maxReschedules: 3));
    }

    [Fact]
    public void Reschedule_AtTheSameClinic_KeepsTheReferenceWhenNoneIsGiven()
    {
        var request = Confirmed();

        request.Reschedule(Change(), maxReschedules: 3);

        Assert.Equal("WC-PEME-2026-10402", request.ScheduleReference);
    }

    [Fact]
    public void Reschedule_ToAnotherClinic_NeedsItsReference()
    {
        var request = Confirmed();

        Assert.Throws<ArgumentException>(() => request.Reschedule(Change(clinicId: 9), maxReschedules: 3));
        Assert.Equal(0, request.RescheduleCount);
    }

    [Fact]
    public void Reschedule_StopsAtTheLimit()
    {
        var request = Confirmed();
        request.Reschedule(Change(date: Requested.AddDays(1)), maxReschedules: 2);
        request.Reschedule(Change(date: Requested.AddDays(2)), maxReschedules: 2);

        Assert.Throws<InvalidOperationException>(() => request.Reschedule(Change(date: Requested.AddDays(3)), maxReschedules: 2));
        Assert.Equal(2, request.RescheduleCount);
    }

    [Fact]
    public void Reschedule_RefusesTheSameSlot_ALongNote_AndAnUnconfirmedRequest()
    {
        var request = Confirmed();

        Assert.Throws<ArgumentException>(() => request.Reschedule(Change(date: Requested, time: TenFifteen), maxReschedules: 3));
        Assert.Throws<ArgumentException>(() => request.Reschedule(Change(note: new string('x', 501)), maxReschedules: 3));
        Assert.Throws<InvalidOperationException>(() => Approved().Reschedule(Change(), maxReschedules: 3));
    }

    [Fact]
    public void AnOlderScheduledRequest_WithoutAConfirmation_IsNotConfirmed()
    {
        var request = Approved();
        request.Stage = MedicalRequestStage.Scheduled;

        Assert.False(request.IsScheduleConfirmed);
        Assert.Throws<InvalidOperationException>(() => request.Reschedule(Change(), maxReschedules: 3));
    }
}
