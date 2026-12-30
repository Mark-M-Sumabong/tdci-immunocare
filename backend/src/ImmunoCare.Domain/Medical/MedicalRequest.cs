using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Common;
using ImmunoCare.Domain.Crew;

namespace ImmunoCare.Domain.Medical;

/// <summary>
/// A request for a medical exam or clearance, tracked from draft to completion. Drafts are created and changed
/// only through <see cref="CreateDraft"/> and <see cref="UpdateDraft"/>, which enforce the request's rules.
/// </summary>
public sealed class MedicalRequest : AuditableEntity, IClientOwned
{
    public const int RequestTypeOtherTextMaxLength = 200;
    public const int RemarksMaxLength = 500;

    public int ClientId { get; set; }

    /// <summary><c>MR-{yyyy}-{nnnnnn}</c>, unique within the client; see <see cref="Medical.RequestNumber"/>.</summary>
    public string RequestNumber { get; set; } = string.Empty;

    public int CrewMemberId { get; set; }

    public CrewMember CrewMember { get; set; } = null!;

    /// <summary>The kind of request (the wizard's "Request Type").</summary>
    public MedicalRequestKind RequestType { get; set; }

    /// <summary>What the request is, when <see cref="RequestType"/> is Other; otherwise null.</summary>
    public string? RequestTypeOtherText { get; set; }

    /// <summary>Why the request is raised (a client lookup).</summary>
    public int PurposeId { get; set; }

    /// <summary>Dashboard category; follows from the purpose (<see cref="MedicalRequestPurpose.ReportingType"/>).</summary>
    public MedicalRequestType Type { get; set; }

    public MedicalRequestStage Stage { get; set; }

    /// <summary>The crew member's vessel assignment the request is for, if any.</summary>
    public int? DeploymentId { get; set; }

    public MedicalRequestPriority Priority { get; set; }

    /// <summary>Who the request is raised for ("Requested By", a client lookup).</summary>
    public int RequestingUnitId { get; set; }

    /// <summary>When the request should be completed by (the client's calendar date).</summary>
    public DateOnly TargetCompletionDate { get; set; }

    public string? Remarks { get; set; }

    /// <summary>The medical services selected in Step 2 (none until then).</summary>
    public List<MedicalRequestService> Services { get; set; } = [];

    /// <summary>The procedure or package chosen in Step 2, if any.</summary>
    public int? PackageId { get; set; }

    /// <summary>Who pays (Step 2); null until chosen.</summary>
    public CoverageType? CoverageType { get; set; }

    /// <summary>The company's share in percent (1–99); only with <see cref="Medical.CoverageType.PartiallyCovered"/>.</summary>
    public int? CompanySharePercent { get; set; }

    /// <summary>
    /// True when the client has a coverage policy for this request and the chosen coverage differs from it. Worked
    /// out by the application from the policy, never taken from the browser.
    /// </summary>
    public bool CoverageOverriddenFromPolicy { get; set; }

    /// <summary>Clinic handling the request: chosen in Step 3 of a draft.</summary>
    public int? ClinicId { get; set; }

    public Clinic? Clinic { get; set; }

    /// <summary>The appointment's date on the clinic's calendar (Step 3); null until chosen.</summary>
    public DateOnly? AppointmentDate { get; set; }

    /// <summary>The appointment's start time on the clinic's clock; set together with <see cref="AppointmentDate"/>.</summary>
    public TimeOnly? AppointmentStartTime { get; set; }

    /// <summary>
    /// The IANA zone the appointment's date and time are in: the clinic's zone, copied when the schedule is saved so
    /// the stored time stays unambiguous if the clinic's zone changes later. Null without an appointment.
    /// </summary>
    public string? AppointmentTimeZoneId { get; set; }

    /// <summary>
    /// The user acknowledged the schedule warnings (Step 3). True only while the saved schedule has warnings; each
    /// Step 3 save replaces it.
    /// </summary>
    public bool ScheduleWarningsAcknowledged { get; set; }

    /// <summary>When the request was submitted (the API's <c>submittedAt</c>); null while it is a draft.</summary>
    public DateTimeOffset? RequestedAt { get; set; }

    /// <summary>The final number (<c>IMC-REQ-…</c>, section 14.4), given at submission; null while a draft.</summary>
    public string? SubmissionNumber { get; set; }

    /// <summary>Who submitted it through the wizard; null for drafts and for requests that predate Step 5.</summary>
    public int? SubmittedBy { get; set; }

    /// <summary>The submitter confirmed the details are correct and the crew member has been informed.</summary>
    public bool SubmissionAttested { get; set; }

    /// <summary>The <c>Idempotency-Key</c> of the submission that succeeded, so a retry gets the same answer (14.6).</summary>
    public Guid? SubmissionIdempotencyKey { get; set; }

    /// <summary>The readiness results at submission, as JSON (rule keys and outcomes only, section 14.9).</summary>
    public string? ReadinessSnapshot { get; set; }

    /// <summary>Every status transition, oldest first; appended by the transitions themselves.</summary>
    public List<MedicalRequestStatusChange> StatusHistory { get; set; } = [];

    /// <summary>The clinic's reference number for the confirmed appointment (S3); null until confirmed.</summary>
    public string? ScheduleReference { get; set; }

    /// <summary>When the clinic's schedule was confirmed; null until then. Requests scheduled before the Clinic
    /// Scheduled task have none and keep their older Overview (S10).</summary>
    public DateTimeOffset? ScheduleConfirmedAt { get; set; }

    /// <summary>Who recorded the clinic's confirmation.</summary>
    public int? ScheduleConfirmedBy { get; set; }

    /// <summary>The clinic's appointment confirmation, if one was uploaded and linked (an attachment of this request).</summary>
    public int? ScheduleConfirmationDocumentId { get; set; }

    /// <summary>How many times the confirmed appointment was moved (S5).</summary>
    public int RescheduleCount { get; set; }

    /// <summary>The procedures copied from the package at confirmation (S4), in order.</summary>
    public List<MedicalRequestProcedure> Procedures { get; set; } = [];

    /// <summary>Every reschedule, oldest first; appended by <see cref="Reschedule"/>.</summary>
    public List<MedicalRequestScheduleChange> ScheduleChanges { get; set; } = [];

    /// <summary>When the crew member checked in at the clinic (M3); null until then. Requests in the examination
    /// before the Medical Examination task have none and keep their older Overview (M11).</summary>
    public DateTimeOffset? CheckedInAt { get; set; }

    /// <summary>Who recorded the check-in.</summary>
    public int? CheckedInBy { get; set; }

    /// <summary>Every procedure status change at the examination, oldest first; appended by <see cref="UpdateProgress"/>.</summary>
    public List<MedicalRequestProcedureChange> ProcedureChanges { get; set; } = [];

    /// <summary>The overall medical result (R4); null until the results are recorded.</summary>
    public MedicalResult? MedicalResult { get; set; }

    /// <summary>The clearance that goes with it (R4).</summary>
    public MedicalClearance? Clearance { get; set; }

    /// <summary>
    /// Only for Fit with Restrictions, at most 500 characters. Health data: never logged, sent in an outbox message or
    /// returned without clinical access. TODO(field-encryption): the repository has no field encryption yet (R13).
    /// </summary>
    public string? RestrictionSummary { get; set; }

    /// <summary>When the clinic released the results, as entered; shown, but not what stops the SLA (R6).</summary>
    public DateTimeOffset? ResultsReleasedAt { get; set; }

    /// <summary>Only for Cleared and Conditionally Cleared (R5).</summary>
    public DateOnly? ClearanceValidUntil { get; set; }

    /// <summary>
    /// When the results were recorded in ImmunoCare: the SLA stops here (R6). Null for requests that reached Results
    /// &amp; Clearance before this task, which keep their older Overview (R11). A correction doesn't move it.
    /// </summary>
    public DateTimeOffset? ResultsRecordedAt { get; set; }

    public int? ResultsRecordedBy { get; set; }

    /// <summary>The results as recorded and every correction, oldest first (R7).</summary>
    public List<MedicalRequestResultChange> ResultChanges { get; set; } = [];

    /// <summary>The documents linked to the results as final (R12).</summary>
    public List<MedicalRequestResultDocument> ResultDocuments { get; set; } = [];

    /// <summary>When the request was finalized (section 13); set only when <see cref="Stage"/> is Completed.</summary>
    public DateTimeOffset? CompletedAt { get; set; }

    /// <summary>
    /// Who finalized it (F9). Null for requests completed before Finalize &amp; Release existed, which keep their older
    /// Overview (F10).
    /// </summary>
    public int? FinalizedBy { get; set; }

    /// <summary>The closing note, at most <see cref="FinalizationRules.ClosingNoteMaxLength"/> characters; no medical details.</summary>
    public string? ClosingNote { get; set; }

    /// <summary>A <see cref="DispositionReason"/> code: only for Not Cleared (F9).</summary>
    public string? DispositionCode { get; set; }

    /// <summary>When the request was cancelled (medical-request-actions.md, C4); set only when <see cref="Stage"/> is Cancelled.</summary>
    public DateTimeOffset? CancelledAt { get; set; }

    public int? CancelledBy { get; set; }

    /// <summary>A <see cref="CancelReason"/> code, set with <see cref="CancelledAt"/>. The note is in the status history.</summary>
    public string? CancelReasonCode { get; set; }

    /// <summary>The cancelled request this one was copied from (Part 2, decision 16); null for every other request.</summary>
    public int? ReopenedFromId { get; set; }

    /// <summary>Each edit of the details while waiting for approval, oldest first (E5).</summary>
    public List<MedicalRequestDetailEdit> DetailEdits { get; set; } = [];

    /// <summary>
    /// The concurrency token (PostgreSQL's <c>xmin</c>). It changes on every save; an update that carries an older
    /// value is refused, so two people (or two browser tabs) cannot silently overwrite each other.
    /// </summary>
    public uint Version { get; set; }

    /// <summary>Starts a draft. <paramref name="clientToday"/> is today in the client's own time zone.</summary>
    public static MedicalRequest CreateDraft(string requestNumber, MedicalRequestDraftDetails details, DateOnly clientToday)
    {
        if (!Medical.RequestNumber.IsValid(requestNumber))
        {
            throw new ArgumentException($"'{requestNumber}' is not a valid request number.", nameof(requestNumber));
        }

        var request = new MedicalRequest { RequestNumber = requestNumber, Stage = MedicalRequestStage.Draft };
        request.Apply(details, clientToday);
        return request;
    }

    /// <summary>
    /// Reopens a cancelled request (medical-request-actions.md, Part 2, decision 16): a new draft with its details,
    /// services and coverage, linked to it. The clinic, the appointment and the documents aren't copied, and the
    /// cancelled request doesn't change. A target date that has passed becomes today, for the requester to choose again.
    /// </summary>
    /// <param name="cancelled">With its <see cref="Services"/> loaded.</param>
    /// <exception cref="InvalidOperationException">The request isn't cancelled.</exception>
    public static MedicalRequest Reopen(string requestNumber, MedicalRequest cancelled, DateOnly clientToday)
    {
        if (cancelled.Stage != MedicalRequestStage.Cancelled)
        {
            throw new InvalidOperationException($"Request {cancelled.RequestNumber} is {cancelled.Stage}, not cancelled; it can't be reopened.");
        }

        var draft = CreateDraft(
            requestNumber,
            new MedicalRequestDraftDetails(
                cancelled.RequestType, cancelled.RequestTypeOtherText, cancelled.CrewMemberId, cancelled.PurposeId, cancelled.Type,
                cancelled.DeploymentId, cancelled.Priority, cancelled.RequestingUnitId,
                cancelled.TargetCompletionDate > clientToday ? cancelled.TargetCompletionDate : clientToday, cancelled.Remarks),
            clientToday);
        draft.ClientId = cancelled.ClientId;
        draft.ReopenedFromId = cancelled.Id;
        draft.UpdateServiceCoverage(new ServiceCoverageDetails(
            [.. cancelled.Services.Select(s => new SelectedService(s.ServiceTypeId, s.OtherText))],
            cancelled.PackageId, cancelled.CoverageType, cancelled.CompanySharePercent, cancelled.CoverageOverriddenFromPolicy));
        return draft;
    }

    /// <summary>Replaces every Step 1 detail of a draft. Only drafts can be changed this way.</summary>
    public void UpdateDraft(MedicalRequestDraftDetails details, DateOnly clientToday)
    {
        if (Stage != MedicalRequestStage.Draft)
        {
            throw new InvalidOperationException($"Request {RequestNumber} is {Stage}, not a draft; it can no longer be edited.");
        }

        Apply(details, clientToday);
    }

    /// <summary>
    /// Replaces Step 2's services, package and coverage. Only drafts can be changed. These checks hold in both
    /// validation modes; the stricter "advance" rules (a service chosen, the package valid, the coverage complete)
    /// are checked by the application before it calls this, because they need the client's data.
    /// </summary>
    public void UpdateServiceCoverage(ServiceCoverageDetails details)
    {
        if (Stage != MedicalRequestStage.Draft)
        {
            throw new InvalidOperationException($"Request {RequestNumber} is {Stage}, not a draft; it can no longer be edited.");
        }

        if (details.Services.Any(s => s.ServiceTypeId <= 0) || details.PackageId <= 0)
        {
            throw new ArgumentException("A reference is missing.", nameof(details));
        }

        if (details.Services.Select(s => s.ServiceTypeId).Distinct().Count() != details.Services.Count)
        {
            throw new ArgumentException("A service type is selected twice.", nameof(details));
        }

        if (details.Services.Any(s => MedicalRequestText.Normalize(s.OtherText)?.Length > MedicalRequestService.OtherTextMaxLength))
        {
            throw new ArgumentException("A service description is too long.", nameof(details));
        }

        if (details.CoverageType is { } coverage && !Enum.IsDefined(coverage))
        {
            throw new ArgumentException("Unknown coverage type.", nameof(details));
        }

        var share = details.CoverageType == Medical.CoverageType.PartiallyCovered ? details.CompanySharePercent : null;
        if (share is < MinCompanySharePercent or > MaxCompanySharePercent)
        {
            throw new ArgumentException($"The company share must be between {MinCompanySharePercent} and {MaxCompanySharePercent}%.", nameof(details));
        }

        // Keep the rows of services that stay selected, so the change history shows only what really changed.
        var selected = details.Services.ToDictionary(s => s.ServiceTypeId, s => MedicalRequestText.Normalize(s.OtherText));
        Services.RemoveAll(s => !selected.ContainsKey(s.ServiceTypeId));
        foreach (var (serviceTypeId, otherText) in selected)
        {
            var existing = Services.Find(s => s.ServiceTypeId == serviceTypeId);
            if (existing is null)
            {
                Services.Add(new MedicalRequestService { ClientId = ClientId, ServiceTypeId = serviceTypeId, OtherText = otherText });
            }
            else if (existing.OtherText != otherText)
            {
                existing.OtherText = otherText;
            }
        }

        PackageId = details.PackageId;
        CoverageType = details.CoverageType;
        CompanySharePercent = share;
        CoverageOverriddenFromPolicy = details.CoverageType is not null && details.OverriddenFromPolicy;
    }

    public const int MinCompanySharePercent = 1;
    public const int MaxCompanySharePercent = 99;

    /// <summary>
    /// Replaces Step 3's clinic and appointment. Only drafts can be changed. These checks hold in both validation
    /// modes; the stricter "advance" rules (an open, available slot at an accredited clinic offering the services,
    /// warnings acknowledged) are checked by the application before it calls this, because they need the client's
    /// data and the clock.
    /// </summary>
    public void UpdateClinicSchedule(ClinicScheduleDetails details)
    {
        if (Stage != MedicalRequestStage.Draft)
        {
            throw new InvalidOperationException($"Request {RequestNumber} is {Stage}, not a draft; it can no longer be edited.");
        }

        if (details.ClinicId <= 0)
        {
            throw new ArgumentException("A reference is missing.", nameof(details));
        }

        if (details.AppointmentDate.HasValue != details.AppointmentStartTime.HasValue)
        {
            throw new ArgumentException("An appointment needs both a date and a start time.", nameof(details));
        }

        var hasAppointment = details.AppointmentDate.HasValue;
        if (hasAppointment && details.ClinicId is null)
        {
            throw new ArgumentException("An appointment needs a clinic.", nameof(details));
        }

        if (hasAppointment && string.IsNullOrWhiteSpace(details.TimeZoneId))
        {
            throw new ArgumentException("An appointment needs the clinic's time zone.", nameof(details));
        }

        ClinicId = details.ClinicId;
        AppointmentDate = details.AppointmentDate;
        AppointmentStartTime = details.AppointmentStartTime;
        AppointmentTimeZoneId = hasAppointment ? details.TimeZoneId : null;
        ScheduleWarningsAcknowledged = hasAppointment && details.WarningsAcknowledged;
    }

    /// <summary>
    /// The status transitions a request may make (medical-request-detail.md, decision 1). Used now: submission
    /// (Draft → PendingApproval) and the approval decision (→ Approved or Rejected, section 9); the others are here so
    /// later workflows (results, clearance, cancelling) only add a method, not a rule; the clinic's confirmation is Approved → Scheduled (section 10), the check-in Scheduled → InProgress (section 11). Cancelling is possible until the results are recorded; once the examination has started, only with an approval.
    /// </summary>
    private static readonly HashSet<(MedicalRequestStage From, MedicalRequestStage To)> Transitions =
    [
        (MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval),
        (MedicalRequestStage.Draft, MedicalRequestStage.Cancelled),
        (MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved),
        (MedicalRequestStage.PendingApproval, MedicalRequestStage.Rejected),
        (MedicalRequestStage.PendingApproval, MedicalRequestStage.Cancelled),
        (MedicalRequestStage.Approved, MedicalRequestStage.Scheduled),
        (MedicalRequestStage.Approved, MedicalRequestStage.Cancelled),
        (MedicalRequestStage.Scheduled, MedicalRequestStage.InProgress),
        // A move to another clinic, which must confirm the new schedule (request actions, X-4).
        (MedicalRequestStage.Scheduled, MedicalRequestStage.Approved),
        (MedicalRequestStage.Scheduled, MedicalRequestStage.Cancelled),
        (MedicalRequestStage.InProgress, MedicalRequestStage.ForReview),
        // Only by an approved cancellation (request actions, X-6): Cancel refuses it otherwise.
        (MedicalRequestStage.InProgress, MedicalRequestStage.Cancelled),
        (MedicalRequestStage.ForReview, MedicalRequestStage.Completed),
    ];

    /// <summary>Statuses that hold their clinic slot: every submitted request except one that has ended.</summary>
    public static bool HoldsSlot(MedicalRequestStage stage) =>
        stage is not (MedicalRequestStage.Draft or MedicalRequestStage.Rejected or MedicalRequestStage.Cancelled);

    public static bool CanTransition(MedicalRequestStage from, MedicalRequestStage to) => Transitions.Contains((from, to));

    /// <summary>
    /// Closed requests are read-only (F2): Completed, Rejected and Cancelled. Every command that changes a submitted
    /// request refuses them, except Reopen, which copies a Cancelled one and leaves it as it is (<see cref="Reopen"/>).
    /// </summary>
    public static bool IsClosed(MedicalRequestStage stage) =>
        stage is MedicalRequestStage.Completed or MedicalRequestStage.Rejected or MedicalRequestStage.Cancelled;

    /// <summary>
    /// Submits the draft (Step 5): Draft → PendingApproval, with the final number, who submitted it, the attestation, the
    /// idempotency key and the readiness snapshot, plus a status history entry. The application has already checked
    /// readiness, the slot and the version; these checks make an invalid submission impossible even if it didn't.
    /// </summary>
    /// <exception cref="InvalidOperationException">The request isn't a draft.</exception>
    /// <exception cref="ArgumentException">A detail is missing or malformed, or the attestation isn't given.</exception>
    public void Submit(SubmissionDetails details)
    {
        if (!CanTransition(Stage, MedicalRequestStage.PendingApproval))
        {
            throw new InvalidOperationException($"Request {RequestNumber} is {Stage}, not a draft; it can't be submitted.");
        }

        if (!details.Attested)
        {
            throw new ArgumentException("A request is submitted only with the attestation.", nameof(details));
        }

        if (!Medical.SubmissionNumber.IsValid(details.SubmissionNumber))
        {
            throw new ArgumentException($"'{details.SubmissionNumber}' is not a valid request number.", nameof(details));
        }

        if (details.IdempotencyKey == Guid.Empty || details.SubmittedBy <= 0 || string.IsNullOrWhiteSpace(details.ReadinessSnapshot))
        {
            throw new ArgumentException("The idempotency key, the submitter and the readiness snapshot are required.", nameof(details));
        }

        SubmissionNumber = details.SubmissionNumber;
        RequestedAt = details.SubmittedAt;
        SubmittedBy = details.SubmittedBy;
        SubmissionAttested = true;
        SubmissionIdempotencyKey = details.IdempotencyKey;
        ReadinessSnapshot = details.ReadinessSnapshot;
        TransitionTo(MedicalRequestStage.PendingApproval, details.SubmittedAt, details.SubmittedBy, details.DuplicateReason);
    }

    /// <summary>Who submitted the request, for the four-eyes rule: the submitter, or the creator for older data.</summary>
    public int? Submitter => SubmittedBy ?? CreatedBy;

    /// <summary>
    /// Approves the request (medical-request-detail.md, section 9): PendingApproval → Approved, with a history entry
    /// holding the approver, the optional note and the idempotency key. The application has already checked the
    /// permission, the four-eyes rule and the version; these checks make an invalid approval impossible even if it didn't.
    /// </summary>
    /// <exception cref="InvalidOperationException">The request isn't pending approval, or the approver submitted it.</exception>
    /// <exception cref="ArgumentException">The approver or key is missing, or the note is too long.</exception>
    public void Approve(int approvedBy, DateTimeOffset approvedAt, string? note, Guid idempotencyKey) =>
        Decide(MedicalRequestStage.Approved, approvedBy, approvedAt, MedicalRequestText.Normalize(note), idempotencyKey);

    /// <summary>Rejects the request: PendingApproval → Rejected, with the reason in the history entry. As <see cref="Approve"/>.</summary>
    /// <exception cref="ArgumentException">Also when the reason is empty.</exception>
    public void Reject(int rejectedBy, DateTimeOffset rejectedAt, string reason, Guid idempotencyKey)
    {
        var text = MedicalRequestText.Normalize(reason)
                   ?? throw new ArgumentException("A request is rejected only with a reason.", nameof(reason));
        Decide(MedicalRequestStage.Rejected, rejectedBy, rejectedAt, text, idempotencyKey);
    }

    /// <summary>The stage a submitted request can be cancelled from at once (Part 2, decision 13): while it waits for approval.</summary>
    public static bool CanCancel(MedicalRequestStage stage) => stage == MedicalRequestStage.PendingApproval;

    /// <summary>The stages a cancellation that needs an approval can be asked for in (Part 2, decision 13): from the approval until the results.</summary>
    public static bool CanCancelWithApproval(MedicalRequestStage stage) =>
        stage is MedicalRequestStage.Approved or MedicalRequestStage.Scheduled or MedicalRequestStage.InProgress;

    /// <summary>
    /// Cancels the request (medical-request-actions.md, C4): Pending Approval or, with an approval, Approved, Scheduled
    /// and (with a note) In Progress → Cancelled, with who, when and the reason code on the request and a history entry holding the note and the idempotency key. The
    /// clinic slot is released because a cancelled request no longer holds one (<see cref="HoldsSlot"/>). The
    /// application has already checked the permission, the reason and the version; these checks make an invalid
    /// cancellation impossible even if it didn't.
    /// </summary>
    /// <exception cref="InvalidOperationException">The request is a draft, or past the stages that can be cancelled.</exception>
    /// <exception cref="ArgumentException">A detail is missing or malformed, or the note is too long.</exception>
    public void Cancel(RequestCancellation cancellation)
    {
        if (!(CanCancel(Stage) || (cancellation.Approved && CanCancelWithApproval(Stage))))
        {
            throw new InvalidOperationException($"Request {RequestNumber} is {Stage}; it can't be cancelled.");
        }

        if (cancellation.CancelledBy <= 0 || cancellation.IdempotencyKey == Guid.Empty)
        {
            throw new ArgumentException("The cancellation needs who made it and an idempotency key.", nameof(cancellation));
        }

        if (!IsReasonCode(cancellation.ReasonCode, CancelReason.CodeMaxLength))
        {
            throw new ArgumentException("The cancellation needs a valid reason code.", nameof(cancellation));
        }

        var note = MedicalRequestText.Normalize(cancellation.Note);
        if (note is null && (CancelReason.NeedsNote(cancellation.ReasonCode) || Stage == MedicalRequestStage.InProgress))
        {
            throw new ArgumentException("This cancellation needs a note.", nameof(cancellation));
        }

        TransitionTo(MedicalRequestStage.Cancelled, cancellation.CancelledAt, cancellation.CancelledBy, note, cancellation.IdempotencyKey);
        CancelledAt = cancellation.CancelledAt;
        CancelledBy = cancellation.CancelledBy;
        CancelReasonCode = cancellation.ReasonCode;
    }

    /// <summary>The statuses whose requests an edit can change (Part 2, decision 5): from submission until the check-in.</summary>
    public static bool CanEdit(MedicalRequestStage stage) =>
        stage is MedicalRequestStage.PendingApproval or MedicalRequestStage.Approved or MedicalRequestStage.Scheduled;

    /// <summary>
    /// Applies an Edit change request (medical-request-actions.md, Part 2, decisions 5 and 6): priority, requesting unit,
    /// deployment, remarks and coverage. The status, the target date and the schedule stay. Returns the changed fields'
    /// names, and then one <see cref="MedicalRequestDetailEdit"/> row is added; nothing is written when nothing changed.
    /// The application has already checked who may, the approval, and the references.
    /// </summary>
    /// <exception cref="InvalidOperationException">The request can't be edited in its status.</exception>
    /// <exception cref="ArgumentException">A value is missing, unknown or too long.</exception>
    public IReadOnlyList<string> ApplyEdit(RequestEdit edit)
    {
        if (!CanEdit(Stage))
        {
            throw new InvalidOperationException($"Request {RequestNumber} is {Stage}; it can't be edited.");
        }

        if (edit.EditedBy <= 0 || edit.IdempotencyKey == Guid.Empty)
        {
            throw new ArgumentException("The edit needs who made it and an idempotency key.", nameof(edit));
        }

        var remarks = MedicalRequestText.Normalize(edit.Remarks);
        if (!Enum.IsDefined(edit.Priority) || edit.RequestingUnitId <= 0 || edit.DeploymentId <= 0 || remarks?.Length > RemarksMaxLength)
        {
            throw new ArgumentException("A detail is missing, unknown or too long.", nameof(edit));
        }

        var changed = new List<string>(6);
        if (Priority != edit.Priority) changed.Add(MedicalRequestDetailEdit.Priority);
        if (RequestingUnitId != edit.RequestingUnitId) changed.Add(MedicalRequestDetailEdit.RequestingUnitId);
        if (DeploymentId != edit.DeploymentId) changed.Add(MedicalRequestDetailEdit.DeploymentId);
        if (Remarks != remarks) changed.Add(MedicalRequestDetailEdit.Remarks);
        if (CoverageType != edit.CoverageType) changed.Add(MedicalRequestDetailEdit.CoverageType);
        if (CompanySharePercent != edit.CompanySharePercent) changed.Add(MedicalRequestDetailEdit.CompanySharePercent);
        if (changed.Count == 0)
        {
            return changed;
        }

        if (MedicalRequestDetailEdit.ChangesCoverage(changed))
        {
            var partial = edit.CoverageType == Medical.CoverageType.PartiallyCovered;
            if (edit.CoverageType is not { } coverage || !Enum.IsDefined(coverage)
                || partial != edit.CompanySharePercent is not null
                || edit.CompanySharePercent is < MinCompanySharePercent or > MaxCompanySharePercent)
            {
                throw new ArgumentException("The coverage is missing or its company share is out of range.", nameof(edit));
            }

            CoverageType = coverage;
            CompanySharePercent = edit.CompanySharePercent;
            CoverageOverriddenFromPolicy = edit.CoverageOverriddenFromPolicy;
        }

        Priority = edit.Priority;
        RequestingUnitId = edit.RequestingUnitId;
        DeploymentId = edit.DeploymentId;
        Remarks = remarks;
        DetailEdits.Add(new MedicalRequestDetailEdit
        {
            ClientId = ClientId,
            MedicalRequestId = Id,
            ChangedFields = string.Join(',', changed),
            EditedBy = edit.EditedBy,
            EditedAt = edit.EditedAt,
            IdempotencyKey = edit.IdempotencyKey,
        });
        return changed;
    }

    /// <summary>Whether the clinic's schedule was confirmed with <see cref="ConfirmSchedule"/> (S10).</summary>
    public bool IsScheduleConfirmed => Stage == MedicalRequestStage.Scheduled && ScheduleConfirmedAt is not null;

    /// <summary>
    /// Records the clinic's confirmation (medical-request-detail.md, S3): Approved → Scheduled at the request's clinic,
    /// on the confirmed date and time, with the reference number, who and when, the procedures (S4) and a history
    /// entry holding the idempotency key. The application has already checked the permission, the version, the slot
    /// and the document; these checks make an invalid confirmation impossible even if it didn't.
    /// </summary>
    /// <exception cref="InvalidOperationException">The request isn't approved, or has no clinic.</exception>
    /// <exception cref="ArgumentException">A detail is missing or malformed.</exception>
    public void ConfirmSchedule(ScheduleConfirmation confirmation)
    {
        if (Stage != MedicalRequestStage.Approved)
        {
            throw new InvalidOperationException($"Request {RequestNumber} is {Stage}, not approved; its schedule can't be confirmed.");
        }

        if (ClinicId is null)
        {
            throw new InvalidOperationException($"Request {RequestNumber} has no clinic; its schedule can't be confirmed.");
        }

        var reference = MedicalRequestText.Normalize(confirmation.ReferenceNumber);
        if (!ScheduleReferenceNumber.IsValid(reference))
        {
            throw new ArgumentException("The clinic's reference number is missing or malformed.", nameof(confirmation));
        }

        if (confirmation.ConfirmedBy <= 0 || confirmation.IdempotencyKey == Guid.Empty
            || string.IsNullOrWhiteSpace(confirmation.TimeZoneId) || confirmation.DocumentId <= 0)
        {
            throw new ArgumentException("The confirmation needs who made it, an idempotency key and the clinic's time zone.", nameof(confirmation));
        }

        if (Procedures.Count > 0)
        {
            throw new InvalidOperationException($"Request {RequestNumber} already has procedures.");
        }

        AppointmentDate = confirmation.AppointmentDate;
        AppointmentStartTime = confirmation.AppointmentStartTime;
        AppointmentTimeZoneId = confirmation.TimeZoneId;
        ScheduleReference = reference;
        ScheduleConfirmedAt = confirmation.ConfirmedAt;
        ScheduleConfirmedBy = confirmation.ConfirmedBy;
        ScheduleConfirmationDocumentId = confirmation.DocumentId;

        // A deliverable (a certificate, the digital results) isn't a procedure; the evaluation waits for the results.
        var order = 0;
        foreach (var template in confirmation.Procedures.Where(p => p.Kind != ProcedureKind.Deliverable).OrderBy(p => p.SortOrder))
        {
            var name = MedicalRequestText.Normalize(template.Name);
            if (name is null || name.Length > MedicalRequestProcedure.NameMaxLength || !Enum.IsDefined(template.Kind))
            {
                throw new ArgumentException("A procedure's name is missing or too long, or its kind is unknown.", nameof(confirmation));
            }

            Procedures.Add(new MedicalRequestProcedure
            {
                ClientId = ClientId,
                MedicalRequestId = Id,
                Name = name,
                Kind = template.Kind,
                IsConditional = template.IsConditional,
                SortOrder = order += 10,
                Status = template.Kind == ProcedureKind.Evaluation ? ProcedureStatus.Pending : ProcedureStatus.Scheduled,
                StatusChangedAt = confirmation.ConfirmedAt,
                StatusChangedBy = confirmation.ConfirmedBy,
            });
        }

        TransitionTo(MedicalRequestStage.Scheduled, confirmation.ConfirmedAt, confirmation.ConfirmedBy, note: null, confirmation.IdempotencyKey);
    }

    /// <summary>The statuses a reschedule request can move the appointment in (request actions, decision 7): until check-in.</summary>
    public static bool CanMoveAppointment(MedicalRequestStage stage) => stage is MedicalRequestStage.Approved or MedicalRequestStage.Scheduled;

    /// <summary>
    /// Applies an approved reschedule request (request actions, decision 8): the slot changes, the count goes up and one
    /// <see cref="MedicalRequestScheduleChange"/> records the old and the new slot. The clinic told of a new date keeps
    /// its confirmation and reference. Another clinic hasn't confirmed anything, so a Clinic Scheduled request goes back
    /// to Approved, without the confirmation or the procedures it set up. The application has already checked who may, the
    /// reason and the slot.
    /// </summary>
    /// <exception cref="InvalidOperationException">The request has no appointment to move, or the limit is reached.</exception>
    /// <exception cref="ArgumentException">A detail is missing or malformed, or the slot is the same.</exception>
    public void MoveAppointment(ScheduleChangeDetails change, int maxReschedules)
    {
        if (Stage != MedicalRequestStage.Approved && !IsScheduleConfirmed)
        {
            throw new InvalidOperationException($"Request {RequestNumber} is {Stage}; its appointment can't be moved.");
        }

        if (ClinicId is not { } fromClinic || AppointmentDate is not { } fromDate
            || AppointmentStartTime is not { } fromTime || AppointmentTimeZoneId is not { } fromZone)
        {
            throw new InvalidOperationException($"Request {RequestNumber} has no appointment to reschedule.");
        }

        if (RescheduleCount >= maxReschedules)
        {
            throw new InvalidOperationException($"Request {RequestNumber} has been rescheduled {RescheduleCount} times, the most allowed.");
        }

        var note = MedicalRequestText.Normalize(change.Note);
        if (change.ClinicId <= 0 || change.ChangedBy <= 0 || change.IdempotencyKey == Guid.Empty
            || string.IsNullOrWhiteSpace(change.TimeZoneId) || string.IsNullOrWhiteSpace(change.ReasonCode))
        {
            throw new ArgumentException("The reschedule needs a clinic, its time zone, a reason, who made it and an idempotency key.", nameof(change));
        }

        if (note?.Length > MedicalRequestScheduleChange.NoteMaxLength)
        {
            throw new ArgumentException("The note is too long.", nameof(change));
        }

        if (change.ClinicId == fromClinic && change.AppointmentDate == fromDate && change.AppointmentStartTime == fromTime)
        {
            throw new ArgumentException("The new slot is the same as the current one.", nameof(change));
        }

        ScheduleChanges.Add(new MedicalRequestScheduleChange
        {
            ClientId = ClientId,
            MedicalRequestId = Id,
            FromClinicId = fromClinic,
            FromDate = fromDate,
            FromStartTime = fromTime,
            FromTimeZoneId = fromZone,
            ToClinicId = change.ClinicId,
            ToDate = change.AppointmentDate,
            ToStartTime = change.AppointmentStartTime,
            ToTimeZoneId = change.TimeZoneId,
            ReasonCode = change.ReasonCode,
            Note = note,
            ChangedBy = change.ChangedBy,
            ChangedAt = change.ChangedAt,
            IdempotencyKey = change.IdempotencyKey,
        });

        ClinicId = change.ClinicId;
        AppointmentDate = change.AppointmentDate;
        AppointmentStartTime = change.AppointmentStartTime;
        AppointmentTimeZoneId = change.TimeZoneId;
        RescheduleCount++;

        var anotherClinic = change.ClinicId != fromClinic;
        if (anotherClinic && Stage == MedicalRequestStage.Scheduled)
        {
            ScheduleReference = null;
            ScheduleConfirmedAt = null;
            ScheduleConfirmedBy = null;
            ScheduleConfirmationDocumentId = null;
            Procedures.Clear();
            TransitionTo(MedicalRequestStage.Approved, change.ChangedAt, change.ChangedBy, note: null, change.IdempotencyKey);
        }
    }

    /// <summary>Whether the crew member's check-in was recorded with <see cref="CheckIn"/> (M11).</summary>
    public bool IsCheckedIn => Stage == MedicalRequestStage.InProgress && CheckedInAt is not null;

    /// <summary>
    /// Records the crew member's arrival at the clinic (medical-request-detail.md, M3): Scheduled → InProgress, with
    /// when and who, and a history entry at the check-in time holding the idempotency key. The procedures keep their
    /// status. The application has already checked the permission, the version and that the appointment day has come.
    /// </summary>
    /// <exception cref="InvalidOperationException">The schedule isn't confirmed.</exception>
    /// <exception cref="ArgumentException">Who, when or the key is missing.</exception>
    public void CheckIn(CheckInDetails checkIn)
    {
        if (!IsScheduleConfirmed)
        {
            throw new InvalidOperationException($"Request {RequestNumber} has no confirmed appointment to check in to.");
        }

        if (checkIn.RecordedBy <= 0 || checkIn.IdempotencyKey == Guid.Empty || checkIn.CheckedInAt > checkIn.RecordedAt)
        {
            throw new ArgumentException("The check-in needs who recorded it, an idempotency key and a time that has passed.", nameof(checkIn));
        }

        CheckedInAt = checkIn.CheckedInAt;
        CheckedInBy = checkIn.RecordedBy;
        TransitionTo(MedicalRequestStage.InProgress, checkIn.CheckedInAt, checkIn.RecordedBy, note: null, checkIn.IdempotencyKey);
    }

    /// <summary>
    /// Records the procedures' progress at the clinic (M4); the status stays InProgress. Each changed procedure gets
    /// one <see cref="MedicalRequestProcedureChange"/>; a procedure sent unchanged is left alone. The application has
    /// already checked the permission, the version, the reasons and the times; these checks make an invalid update
    /// impossible even if it didn't.
    /// </summary>
    /// <returns>How many procedures changed.</returns>
    /// <exception cref="InvalidOperationException">The request isn't checked in, or a procedure isn't one of its own.</exception>
    /// <exception cref="ArgumentException">A status isn't allowed for its procedure, or a detail is missing.</exception>
    public int UpdateProgress(ProgressUpdate update)
    {
        if (!IsCheckedIn)
        {
            throw new InvalidOperationException($"Request {RequestNumber} isn't checked in; its progress can't be recorded.");
        }

        if (update.ChangedBy <= 0 || update.IdempotencyKey == Guid.Empty || update.Procedures.Count == 0)
        {
            throw new ArgumentException("The update needs who made it, an idempotency key and at least one procedure.", nameof(update));
        }

        if (update.Procedures.Select(p => p.ProcedureId).Distinct().Count() != update.Procedures.Count)
        {
            throw new ArgumentException("A procedure is listed twice.", nameof(update));
        }

        var changed = 0;
        foreach (var item in update.Procedures)
        {
            var procedure = Procedures.SingleOrDefault(p => p.Id == item.ProcedureId)
                            ?? throw new InvalidOperationException($"Procedure {item.ProcedureId} isn't one of request {RequestNumber}'s.");
            CheckProgress(procedure, item, CheckedInAt!.Value, update.ChangedAt);

            var completedAt = item.Status == ProcedureStatus.Completed ? item.CompletedAt : null;
            var reason = item.Status == ProcedureStatus.Waived ? item.ReasonCode : null;
            if (procedure.Status == item.Status && procedure.CompletedAt == completedAt && procedure.WaiveReasonCode == reason)
            {
                continue;
            }

            ProcedureChanges.Add(new MedicalRequestProcedureChange
            {
                ClientId = ClientId,
                MedicalRequestId = Id,
                MedicalRequestProcedureId = procedure.Id,
                FromStatus = procedure.Status,
                ToStatus = item.Status,
                CompletedAt = completedAt,
                ReasonCode = reason,
                ChangedBy = update.ChangedBy,
                ChangedAt = update.ChangedAt,
                IdempotencyKey = update.IdempotencyKey,
            });

            procedure.Status = item.Status;
            procedure.CompletedAt = completedAt;
            procedure.WaiveReasonCode = reason;
            procedure.StatusChangedAt = update.ChangedAt;
            procedure.StatusChangedBy = update.ChangedBy;
            changed++;
        }

        return changed;
    }

    /// <summary>Whether the results were recorded with <see cref="RecordResults"/> (R11).</summary>
    public bool HasResults => ResultsRecordedAt is not null && Stage is MedicalRequestStage.ForReview or MedicalRequestStage.Completed;

    /// <summary>
    /// Records the results and the clearance (medical-request-detail.md, section 12): InProgress → ForReview at the
    /// recording time, which also stops the SLA (R6). Each Completed test gets its result; the Fit-to-Work evaluation
    /// becomes Completed with the overall result (R4). The application has already checked the permission, the
    /// version, the result codes, the documents' types and the validity rule.
    /// </summary>
    /// <exception cref="InvalidOperationException">Not checked in, a test is unfinished, or a procedure or document isn't the request's.</exception>
    /// <exception cref="ArgumentException">The results break a rule of <see cref="ClearanceRules"/>, or a detail is missing.</exception>
    public void RecordResults(ResultsRecord record)
    {
        if (!IsCheckedIn)
        {
            throw new InvalidOperationException($"Request {RequestNumber} isn't checked in; its results can't be recorded.");
        }

        if (Procedures.Any(p => p.Kind != ProcedureKind.Evaluation && !ProcedureStatuses.IsFinished(p.Status)))
        {
            throw new InvalidOperationException($"Request {RequestNumber} has tests that aren't finished.");
        }

        ApplyResults(record, CheckedInAt!.Value);
        ResultsRecordedAt = record.RecordedAt;
        ResultsRecordedBy = record.RecordedBy;
        ResultChanges.Add(Snapshot(record, reasonCode: null));
        TransitionTo(MedicalRequestStage.ForReview, record.RecordedAt, record.RecordedBy, note: null, record.IdempotencyKey);
    }

    /// <summary>
    /// Corrects recorded results (R7) while the request is in Results &amp; Clearance: the full new values, with a
    /// reason code. The previous values stay in <see cref="ResultChanges"/>; the status and the SLA stop don't move.
    /// </summary>
    /// <exception cref="InvalidOperationException">The request has no recorded results or isn't in Results &amp; Clearance.</exception>
    public void CorrectResults(ResultsRecord record, string reasonCode)
    {
        if (Stage != MedicalRequestStage.ForReview || !HasResults)
        {
            throw new InvalidOperationException($"Request {RequestNumber} has no results to correct.");
        }

        if (string.IsNullOrWhiteSpace(reasonCode) || reasonCode.Length > ResultCorrectionReason.CodeMaxLength)
        {
            throw new ArgumentException("A correction needs its reason code.", nameof(reasonCode));
        }

        ApplyResults(record, CheckedInAt ?? DateTimeOffset.MinValue);
        ResultChanges.Add(Snapshot(record, reasonCode));
    }

    /// <summary>The rules both commands share, then the values: each test's result, the evaluation, the request's fields and the final documents.</summary>
    private void ApplyResults(ResultsRecord record, DateTimeOffset checkedInAt)
    {
        CheckResults(record, checkedInAt);
        var results = record.Procedures.ToDictionary(r => r.ProcedureId);
        foreach (var procedure in Procedures)
        {
            if (procedure.Kind == ProcedureKind.Evaluation)
            {
                if (procedure.Status != ProcedureStatus.Completed)
                {
                    ProcedureChanges.Add(new MedicalRequestProcedureChange
                    {
                        ClientId = ClientId,
                        MedicalRequestId = Id,
                        MedicalRequestProcedureId = procedure.Id,
                        FromStatus = procedure.Status,
                        ToStatus = ProcedureStatus.Completed,
                        CompletedAt = record.ResultsReleasedAt,
                        ChangedBy = record.RecordedBy,
                        ChangedAt = record.RecordedAt,
                        IdempotencyKey = record.IdempotencyKey,
                    });
                    procedure.Status = ProcedureStatus.Completed;
                    procedure.CompletedAt = record.ResultsReleasedAt;
                    procedure.StatusChangedAt = record.RecordedAt;
                    procedure.StatusChangedBy = record.RecordedBy;
                }

                SetResult(procedure, ClearanceRules.EvaluationCode(record.MedicalResult), ClearanceRules.EvaluationStatus(record.MedicalResult), record);
                continue;
            }

            if (results.TryGetValue(procedure.Id, out var result))
            {
                SetResult(procedure, result.ResultCode, result.Status, record);
            }
        }

        MedicalResult = record.MedicalResult;
        Clearance = record.Clearance;
        RestrictionSummary = MedicalRequestText.Normalize(record.RestrictionSummary);
        ResultsReleasedAt = record.ResultsReleasedAt;
        ClearanceValidUntil = record.ClearanceValidUntil;

        ResultDocuments.RemoveAll(d => !record.DocumentIds.Contains(d.MedicalRequestAttachmentId));
        foreach (var documentId in record.DocumentIds.Where(id => ResultDocuments.All(d => d.MedicalRequestAttachmentId != id)))
        {
            ResultDocuments.Add(new MedicalRequestResultDocument { ClientId = ClientId, MedicalRequestId = Id, MedicalRequestAttachmentId = documentId });
        }
    }

    private static void SetResult(MedicalRequestProcedure procedure, string code, ResultStatus status, ResultsRecord record)
    {
        if (procedure.ResultCode == code && procedure.ResultStatus == status)
        {
            return;
        }

        procedure.ResultCode = code;
        procedure.ResultStatus = status;
        procedure.ResultRecordedAt = record.RecordedAt;
        procedure.ResultRecordedBy = record.RecordedBy;
    }

    /// <summary>What can be checked without lookups (R4, R5, R12).</summary>
    private void CheckResults(ResultsRecord record, DateTimeOffset checkedInAt)
    {
        if (record.RecordedBy <= 0 || record.IdempotencyKey == Guid.Empty)
        {
            throw new ArgumentException("The results need who recorded them and an idempotency key.", nameof(record));
        }

        if (!Enum.IsDefined(record.MedicalResult) || !Enum.IsDefined(record.Clearance)
            || !ClearanceRules.IsConsistent(record.MedicalResult, record.Clearance))
        {
            throw new ArgumentException("The clearance doesn't go with the medical result.", nameof(record));
        }

        var summary = MedicalRequestText.Normalize(record.RestrictionSummary);
        if (ClearanceRules.NeedsRestrictionSummary(record.MedicalResult) != (summary is not null)
            || summary?.Length > ClearanceRules.RestrictionSummaryMaxLength)
        {
            throw new ArgumentException("Only Fit with Restrictions has a restriction summary, of at most 500 characters.", nameof(record));
        }

        if (ClearanceRules.NeedsValidity(record.Clearance) != (record.ClearanceValidUntil is not null))
        {
            throw new ArgumentException("Only Cleared and Conditionally Cleared have a Valid Until date.", nameof(record));
        }

        if (record.ResultsReleasedAt > record.RecordedAt || record.ResultsReleasedAt < checkedInAt)
        {
            throw new ArgumentException("The results' release time must be between the check-in and now.", nameof(record));
        }

        if (record.DocumentIds.Count == 0 || record.DocumentIds.Distinct().Count() != record.DocumentIds.Count)
        {
            throw new ArgumentException("The results need their final documents, each once.", nameof(record));
        }

        if (record.Procedures.Select(p => p.ProcedureId).Distinct().Count() != record.Procedures.Count)
        {
            throw new ArgumentException("A test is listed twice.", nameof(record));
        }

        var expected = Procedures.Where(p => p.Kind != ProcedureKind.Evaluation && p.Status == ProcedureStatus.Completed).Select(p => p.Id).ToHashSet();
        foreach (var result in record.Procedures)
        {
            if (Procedures.All(p => p.Id != result.ProcedureId))
            {
                throw new InvalidOperationException($"Procedure {result.ProcedureId} isn't one of request {RequestNumber}'s.");
            }

            if (!expected.Contains(result.ProcedureId) || string.IsNullOrWhiteSpace(result.ResultCode)
                || result.ResultCode.Length > Medical.ResultCode.CodeMaxLength || !Enum.IsDefined(result.Status))
            {
                throw new ArgumentException($"Procedure {result.ProcedureId} can't have this result.", nameof(record));
            }
        }

        if (!expected.SetEquals(record.Procedures.Select(p => p.ProcedureId)))
        {
            throw new ArgumentException("Every completed test needs its result.", nameof(record));
        }
    }

    private MedicalRequestResultChange Snapshot(ResultsRecord record, string? reasonCode) => new()
    {
        ClientId = ClientId,
        MedicalRequestId = Id,
        IsCorrection = reasonCode is not null,
        ReasonCode = reasonCode,
        MedicalResult = record.MedicalResult,
        Clearance = record.Clearance,
        RestrictionSummary = MedicalRequestText.Normalize(record.RestrictionSummary),
        ResultsReleasedAt = record.ResultsReleasedAt,
        ClearanceValidUntil = record.ClearanceValidUntil,
        ProcedureResults = System.Text.Json.JsonSerializer.Serialize(
            Procedures.Where(p => p.ResultCode is not null)
                .Select(p => new { procedureId = p.Id, code = p.ResultCode, status = p.ResultStatus.ToString() })),
        DocumentIds = System.Text.Json.JsonSerializer.Serialize(record.DocumentIds.Order()),
        ChangedBy = record.RecordedBy,
        ChangedAt = record.RecordedAt,
        IdempotencyKey = record.IdempotencyKey,
    };

    /// <summary>The M4 rules for one procedure's new status.</summary>
    private static void CheckProgress(MedicalRequestProcedure procedure, ProcedureProgress item, DateTimeOffset checkedInAt, DateTimeOffset now)
    {
        if (procedure.Kind == ProcedureKind.Evaluation)
        {
            throw new ArgumentException("The Fit-to-Work evaluation is recorded with the results, not here.", nameof(item));
        }

        if (!ProcedureStatuses.Settable.Contains(item.Status))
        {
            throw new ArgumentException($"A procedure can't be set to {item.Status} here.", nameof(item));
        }

        switch (item.Status)
        {
            case ProcedureStatus.NotRequired when !procedure.IsConditional:
                throw new ArgumentException("Only a conditional procedure can be not required.", nameof(item));
            case ProcedureStatus.Waived when procedure.IsConditional:
                throw new ArgumentException("A conditional procedure is not required rather than waived.", nameof(item));
            case ProcedureStatus.Waived when string.IsNullOrWhiteSpace(item.ReasonCode) || item.ReasonCode.Length > WaiveReason.CodeMaxLength:
                throw new ArgumentException("A waived procedure needs its reason code.", nameof(item));
            case ProcedureStatus.Completed when item.CompletedAt is not { } at || at < checkedInAt || at > now:
                throw new ArgumentException("A completed procedure needs a time between the check-in and now.", nameof(item));
        }
    }

    /// <summary>Whether it was finalized with <see cref="Finalize"/> (F10); older Completed requests weren't.</summary>
    public bool IsFinalized => Stage == MedicalRequestStage.Completed && FinalizedBy is not null;

    /// <summary>
    /// Finalize &amp; Release to Deployment (section 13, F9): ForReview → Completed for Cleared, Conditionally Cleared
    /// and Not Cleared, with who, when, the closing note and the disposition. Returns the crew member's clearance row;
    /// the store marks the earlier current row of the same purpose superseded. The application has already checked the
    /// permission, the version, the disposition lookup and the required final documents.
    /// </summary>
    /// <exception cref="InvalidOperationException">No recorded results in Results &amp; Clearance, or the clearance is Pending.</exception>
    /// <exception cref="ArgumentException">The disposition is missing for Not Cleared or given otherwise, the note is too long, or a detail is missing.</exception>
    public CrewMedicalClearance Finalize(FinalizationRecord record)
    {
        if (Stage != MedicalRequestStage.ForReview || !HasResults || MedicalResult is not { } result || Clearance is not { } clearance
            || ResultsReleasedAt is not { } releasedAt)
        {
            throw new InvalidOperationException($"Request {RequestNumber} has no recorded results to finalize.");
        }

        if (!FinalizationRules.CanFinalize(clearance))
        {
            throw new InvalidOperationException($"Request {RequestNumber}'s clearance is pending; it can't be finalized.");
        }

        if (record.FinalizedBy <= 0 || record.IdempotencyKey == Guid.Empty)
        {
            throw new ArgumentException("Finalizing needs who did it and an idempotency key.", nameof(record));
        }

        var disposition = MedicalRequestText.Normalize(record.DispositionCode);
        if (FinalizationRules.NeedsDisposition(clearance) != (disposition is not null) || disposition?.Length > DispositionReason.CodeMaxLength)
        {
            throw new ArgumentException("Only, and always, a Not Cleared outcome has a disposition.", nameof(record));
        }

        var note = MedicalRequestText.Normalize(record.ClosingNote);
        if (note?.Length > FinalizationRules.ClosingNoteMaxLength)
        {
            throw new ArgumentException("The closing note is too long.", nameof(record));
        }

        TransitionTo(MedicalRequestStage.Completed, record.FinalizedAt, record.FinalizedBy, note: null, record.IdempotencyKey);
        CompletedAt = record.FinalizedAt;
        FinalizedBy = record.FinalizedBy;
        ClosingNote = note;
        DispositionCode = disposition;
        return new CrewMedicalClearance
        {
            ClientId = ClientId,
            CrewMemberId = CrewMemberId,
            MedicalRequestId = Id,
            PurposeId = PurposeId,
            MedicalResult = result,
            Clearance = clearance,
            ClearedOn = releasedAt,
            ValidUntil = ClearanceValidUntil,
            Readiness = FinalizationRules.ReadinessFor(clearance),
            RecordedAt = record.FinalizedAt,
            RecordedBy = record.FinalizedBy,
        };
    }

    /// <summary>A lookup code as the reason tables' check constraints allow: lower-case letters, digits and hyphens.</summary>
    private static bool IsReasonCode(string? code, int maxLength) =>
        !string.IsNullOrEmpty(code) && code.Length <= maxLength && code.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');

    private void Decide(MedicalRequestStage to, int by, DateTimeOffset at, string? note, Guid idempotencyKey)
    {
        if (Stage != MedicalRequestStage.PendingApproval)
        {
            throw new InvalidOperationException($"Request {RequestNumber} is {Stage}, not pending approval.");
        }

        if (by <= 0 || idempotencyKey == Guid.Empty)
        {
            throw new ArgumentException("The decision needs who made it and an idempotency key.", nameof(by));
        }

        if (Submitter == by)
        {
            throw new InvalidOperationException($"Request {RequestNumber} can't be decided by the person who submitted it.");
        }

        TransitionTo(to, at, by, note, idempotencyKey);
    }

    private void TransitionTo(MedicalRequestStage to, DateTimeOffset at, int? by, string? note, Guid? idempotencyKey = null)
    {
        if (!CanTransition(Stage, to))
        {
            throw new InvalidOperationException($"Request {RequestNumber} can't go from {Stage} to {to}.");
        }

        if (note?.Length > MedicalRequestStatusChange.NoteMaxLength)
        {
            throw new ArgumentException("The note is too long.", nameof(note));
        }

        StatusHistory.Add(new MedicalRequestStatusChange
        {
            ClientId = ClientId,
            MedicalRequestId = Id,
            FromStatus = Stage,
            ToStatus = to,
            ChangedAt = at,
            ChangedBy = by,
            Note = note,
            IdempotencyKey = idempotencyKey,
        });
        Stage = to;
    }

    private void Apply(MedicalRequestDraftDetails details, DateOnly clientToday)
    {
        // The application validates first and reports field errors; these checks make an invalid draft impossible
        // even if a caller skips that step.
        var otherText = MedicalRequestText.Normalize(details.RequestTypeOtherText);
        var remarks = MedicalRequestText.Normalize(details.Remarks);
        if (!Enum.IsDefined(details.RequestType) || !Enum.IsDefined(details.Priority) || !Enum.IsDefined(details.ReportingType))
        {
            throw new ArgumentException("Unknown request type, priority or reporting type.", nameof(details));
        }

        if (details.RequestType == MedicalRequestKind.Other && otherText is null)
        {
            throw new ArgumentException("A request of type Other needs a description.", nameof(details));
        }

        if (otherText?.Length > RequestTypeOtherTextMaxLength || remarks?.Length > RemarksMaxLength)
        {
            throw new ArgumentException("A text detail is too long.", nameof(details));
        }

        if (details.TargetCompletionDate < clientToday)
        {
            throw new ArgumentException("The target completion date is in the past.", nameof(details));
        }

        if (details.CrewMemberId <= 0 || details.PurposeId <= 0 || details.RequestingUnitId <= 0 || details.DeploymentId <= 0)
        {
            throw new ArgumentException("A reference is missing.", nameof(details));
        }

        RequestType = details.RequestType;
        RequestTypeOtherText = details.RequestType == MedicalRequestKind.Other ? otherText : null;
        CrewMemberId = details.CrewMemberId;
        PurposeId = details.PurposeId;
        Type = details.ReportingType;
        DeploymentId = details.DeploymentId;
        Priority = details.Priority;
        RequestingUnitId = details.RequestingUnitId;
        TargetCompletionDate = details.TargetCompletionDate;
        Remarks = remarks;
    }
}

/// <summary>A cancellation (medical-request-actions.md, C3): who, when, a <see cref="CancelReason"/> code and an optional note.</summary>
/// <param name="Approved">An approved Cancellation change request, which can also end a request whose examination has started.</param>
public sealed record RequestCancellation(
    int CancelledBy, DateTimeOffset CancelledAt, string ReasonCode, string? Note, Guid IdempotencyKey, bool Approved = false);

/// <summary>The values an Edit change request leaves the request with (Part 2, decision 5); unchanged ones are sent as they are.</summary>
/// <param name="EditedBy">Who applied it: the editor, or the final approver of a material change.</param>
/// <param name="CoverageOverriddenFromPolicy">Used only when the coverage changes.</param>
/// <param name="IdempotencyKey">New for each application; the command's own key is on the change request.</param>
public sealed record RequestEdit(
    int EditedBy,
    DateTimeOffset EditedAt,
    MedicalRequestPriority Priority,
    int RequestingUnitId,
    int? DeploymentId,
    string? Remarks,
    CoverageType? CoverageType,
    int? CompanySharePercent,
    bool CoverageOverriddenFromPolicy,
    Guid IdempotencyKey);

/// <summary>The Step 1 details of a draft, already validated against the client's data.</summary>
/// <param name="ReportingType">The chosen purpose's <see cref="MedicalRequestPurpose.ReportingType"/>.</param>
public sealed record MedicalRequestDraftDetails(
    MedicalRequestKind RequestType,
    string? RequestTypeOtherText,
    int CrewMemberId,
    int PurposeId,
    MedicalRequestType ReportingType,
    int? DeploymentId,
    MedicalRequestPriority Priority,
    int RequestingUnitId,
    DateOnly TargetCompletionDate,
    string? Remarks)
{
    /// <summary>The medical record that a new draft renews: kept in <see cref="MedicalRequestRenewal"/>, not on the request.</summary>
    public int? RenewsRecordId { get; init; }
}

/// <summary>
/// A request that renews a crew member's medical record (table <c>MedicalRequestRenewals</c>, crew-medical-records.md,
/// decision 11). Made with the draft, and removed when the draft is changed to another crew member.
/// </summary>
public sealed class MedicalRequestRenewal : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int CrewMemberId { get; set; }

    public int MedicalRequestId { get; set; }

    /// <summary>The crew member's <c>MedicalRecordEntry</c>.</summary>
    public int RecordEntryId { get; set; }
}

/// <summary>
/// Step 2's values for a draft, already validated against the client's data. <see cref="SelectedService.OtherText"/>
/// is set only for a service type that needs a description.
/// </summary>
/// <param name="OverriddenFromPolicy">The chosen coverage differs from the client's policy default (11.3).</param>
public sealed record ServiceCoverageDetails(
    IReadOnlyList<SelectedService> Services,
    int? PackageId,
    CoverageType? CoverageType,
    int? CompanySharePercent,
    bool OverriddenFromPolicy);

/// <summary>A selected service type, with the description for "Other Medical".</summary>
public sealed record SelectedService(int ServiceTypeId, string? OtherText);

/// <summary>
/// Step 3's values for a draft, already validated against the client's data. The date and time are on the clinic's
/// clock (<paramref name="TimeZoneId"/>, the clinic's zone).
/// </summary>
/// <param name="WarningsAcknowledged">The user acknowledged warnings, and the schedule has some (section 12.8).</param>
public sealed record ClinicScheduleDetails(
    int? ClinicId,
    DateOnly? AppointmentDate,
    TimeOnly? AppointmentStartTime,
    string? TimeZoneId,
    bool WarningsAcknowledged);

/// <summary>What a submission records (Step 5, section 14.5), already decided by the application.</summary>
/// <param name="SubmissionNumber">The final <c>IMC-REQ-…</c> number, just taken from the counter.</param>
/// <param name="ReadinessSnapshot">The readiness results at submission, as JSON.</param>
/// <param name="DuplicateReason">Why it was submitted while another is open for the same crew member and purpose; kept as the history entry's note.</param>
public sealed record SubmissionDetails(
    string SubmissionNumber,
    DateTimeOffset SubmittedAt,
    int SubmittedBy,
    bool Attested,
    Guid IdempotencyKey,
    string ReadinessSnapshot,
    string? DuplicateReason = null);

/// <summary>The clinic's confirmation (S3), already checked by the application. The date and time are on the clinic's clock.</summary>
/// <param name="Procedures">The package's inclusions; empty without a package. Deliverables are left out when copied.</param>
/// <param name="DocumentId">The linked appointment confirmation, an attachment of this request; optional.</param>
public sealed record ScheduleConfirmation(
    DateOnly AppointmentDate,
    TimeOnly AppointmentStartTime,
    string TimeZoneId,
    string ReferenceNumber,
    int? DocumentId,
    IReadOnlyList<ProcedureTemplate> Procedures,
    int ConfirmedBy,
    DateTimeOffset ConfirmedAt,
    Guid IdempotencyKey);

/// <summary>A reschedule, already checked by the application. The date and time are on the new clinic's clock.</summary>
public sealed record ScheduleChangeDetails(
    int ClinicId,
    DateOnly AppointmentDate,
    TimeOnly AppointmentStartTime,
    string TimeZoneId,
    string ReasonCode,
    string? Note,
    int ChangedBy,
    DateTimeOffset ChangedAt,
    Guid IdempotencyKey);

/// <summary>A check-in (M3), already checked by the application.</summary>
/// <param name="CheckedInAt">When the crew member arrived; not after <paramref name="RecordedAt"/>.</param>
public sealed record CheckInDetails(DateTimeOffset CheckedInAt, int RecordedBy, DateTimeOffset RecordedAt, Guid IdempotencyKey);

/// <summary>An Update Progress (M4), already checked by the application.</summary>
public sealed record ProgressUpdate(IReadOnlyList<ProcedureProgress> Procedures, int ChangedBy, DateTimeOffset ChangedAt, Guid IdempotencyKey);

/// <summary>One procedure's new status.</summary>
/// <param name="CompletedAt">Only for Completed: when the clinic finished it.</param>
/// <param name="ReasonCode">Only for Waived: a <see cref="WaiveReason.Code"/> of the client.</param>
public sealed record ProcedureProgress(int ProcedureId, ProcedureStatus Status, DateTimeOffset? CompletedAt, string? ReasonCode);

/// <summary>How free text is stored: trimmed, and empty text as null.</summary>
public static class MedicalRequestText
{
    public static string? Normalize(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
