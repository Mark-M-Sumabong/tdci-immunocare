using System.Text.Json.Serialization;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.CrewRecords;

// Record updates (crew-medical-records.md, E2) and the next review (E8): what goes in, what comes out and the database
// work. "Record change" in the code, because the names with "RecordUpdate" belong to Request Record Update, which only
// asks somebody. Everything here except the next review is clinical.

public static class RecordChangeSteps
{
    public const string Request = "request";
    public const string Information = "information";

    public static readonly IReadOnlyList<string> All = [Request, Information];
}

/// <summary>POST /{crewId}/record-updates. Without <paramref name="FromUpdateId"/>, the type and the reason are required.</summary>
/// <param name="Type"><c>update</c>, <c>add</c>, <c>correct</c> or <c>end-use</c>.</param>
/// <param name="FromUpdateId">The user's own rejected or withdrawn update, to start again from its values. Its files aren't taken over.</param>
public sealed record RecordChangeStartInput(string? Type, int? CertificateId, int? EntryId, string? ReasonCode, int? FromUpdateId = null);

/// <summary>PATCH /record-updates/{id}: one step, whole. A field left out is cleared.</summary>
/// <param name="Complete">False for Save as Draft: required fields may still be empty.</param>
public sealed record RecordChangeStepInput(string? Step, uint? Version, RecordChangeValues? Values, bool Complete = true);

public sealed record RecordChangeValues
{
    // request
    public string? ReasonCode { get; init; }

    public DateOnly? NeededBy { get; init; }

    /// <summary><c>normal</c>, <c>deployment-readiness</c> or <c>urgent</c>.</summary>
    public string? Priority { get; init; }

    public int? DeploymentId { get; init; }

    public bool? ClosesRequest { get; init; }

    // information, of a certificate. The type can only be chosen when one is added.
    public string? CertificateType { get; init; }

    public string? Issuer { get; init; }

    public string? Number { get; init; }

    public DateOnly? IssuedOn { get; init; }

    public DateOnly? ExpiresOn { get; init; }

    public string? CertificateOutcome { get; init; }

    /// <summary>One of <see cref="WithdrawalReasons.Choices"/>, for <c>end-use</c>.</summary>
    public string? WithdrawReason { get; init; }

    // information, of an examination
    public DateOnly? ExamDate { get; init; }

    public int? ClinicId { get; init; }

    public string? ExternalProvider { get; init; }

    public string? PhysicianName { get; init; }

    public string? PhysicianLicense { get; init; }

    public string? FitnessOutcome { get; init; }

    public string? RestrictionSummary { get; init; }

    /// <summary>Kept as the record's notes.</summary>
    public string? Remarks { get; init; }
}

/// <summary>A document as received.</summary>
/// <param name="DocumentTypeId">Left out: the certificate's own file, which takes an earlier one's place.</param>
public sealed record RecordChangeDocumentInput(Stream? Content, string? FileName, string? DocumentTypeId);

/// <summary>The idempotency key is a header.</summary>
public sealed record RecordChangeSubmitInput(uint? Version, bool? Confirmed);

public sealed record RecordChangeVersionInput(uint? Version);

/// <param name="ReasonCode">Rejecting only: one of the client's rejection reasons.</param>
/// <param name="Note">For the requester. Only people who can read the update see it.</param>
public sealed record RecordChangeDecisionInput(uint? Version, string? ReasonCode, string? Note);

/// <param name="Date">Null clears it.</param>
/// <param name="Version">Null when no review was ever set.</param>
public sealed record NextReviewInput(DateOnly? Date, uint? Version);

/// <summary>The keys of field errors and the codes of <see cref="RecordFieldChange.Field"/>: the JSON names.</summary>
public static class RecordChangeFields
{
    public const string Type = "type";
    public const string CertificateId = "certificateId";
    public const string EntryId = "entryId";
    public const string FromUpdateId = "fromUpdateId";
    public const string Step = "step";
    public const string Version = "version";
    public const string ReasonCode = "reasonCode";
    public const string NeededBy = "neededBy";
    public const string Priority = "priority";
    public const string DeploymentId = "deploymentId";
    public const string CertificateType = "certificateType";
    public const string Issuer = "issuer";
    public const string Number = "number";
    public const string IssuedOn = "issuedOn";
    public const string ExpiresOn = "expiresOn";
    public const string CertificateOutcome = "certificateOutcome";
    public const string Document = "document";
    public const string WithdrawReason = "withdrawReason";
    public const string ExamDate = "examDate";
    public const string Provider = "provider";
    public const string PhysicianName = "physicianName";
    public const string PhysicianLicense = "physicianLicense";
    public const string FitnessOutcome = "fitnessOutcome";
    public const string RestrictionSummary = "restrictionSummary";
    public const string Remarks = "remarks";
    public const string Confirmed = "confirmed";
    public const string Note = "note";
    public const string Date = "date";
    public const string IdempotencyKey = "idempotencyKey";
}

/// <summary>The <c>code</c> of a 409 or 403.</summary>
public static class RecordChangeCodes
{
    public const string StaleVersion = RecordDraftCodes.StaleVersion;

    /// <summary>The record changed since the update was started: it can't be applied any more.</summary>
    public const string StaleRecord = RecordDraftCodes.StaleRecord;

    /// <summary>Another update of the same record waits for approval.</summary>
    public const string UpdatePending = "update-pending";

    /// <summary>It was submitted already, so it can't be changed.</summary>
    public const string Submitted = "update-submitted";

    /// <summary>It was applied, rejected or withdrawn already.</summary>
    public const string Closed = "update-closed";

    /// <summary>The answer has the checks.</summary>
    public const string ValidationFailed = RecordDraftCodes.ValidationFailed;

    public const string KeyReused = RecordDraftCodes.KeyReused;

    /// <summary>403.</summary>
    public const string NotApprover = "not-approver";

    /// <summary>403: nobody decides their own update.</summary>
    public const string OwnRequest = "own-request";
}

/// <summary>The browser's codes of the stored names: lower-case with hyphens.</summary>
public static class RecordChangeNames
{
    public static string Of(RecordChangeType type) => type switch
    {
        RecordChangeType.Update => "update",
        RecordChangeType.Add => "add",
        RecordChangeType.Correct => "correct",
        _ => "end-use",
    };

    public static string Of(RecordChangePriority priority) => priority switch
    {
        RecordChangePriority.Normal => "normal",
        RecordChangePriority.DeploymentReadiness => "deployment-readiness",
        _ => "urgent",
    };

    public static string Of(RecordChangeStatus status) => status switch
    {
        RecordChangeStatus.Draft => "draft",
        RecordChangeStatus.PendingApproval => "pending-approval",
        RecordChangeStatus.Applied => "applied",
        RecordChangeStatus.Rejected => "rejected",
        _ => "withdrawn",
    };

    public static readonly IReadOnlyDictionary<string, RecordChangeType> Types =
        Enum.GetValues<RecordChangeType>().ToDictionary(Of, t => t, StringComparer.OrdinalIgnoreCase);

    public static readonly IReadOnlyDictionary<string, RecordChangePriority> Priorities =
        Enum.GetValues<RecordChangePriority>().ToDictionary(Of, p => p, StringComparer.OrdinalIgnoreCase);
}

// ---- Views. Only sent to people with clinical access ----

/// <param name="Changed">Highlighted in the change summary.</param>
/// <param name="Editable">False when it can't be changed here, e.g. the exam date of a medical request's record.</param>
public sealed record RecordChangeFieldView(string Field, string? Current, string? Updated, bool Changed, bool Editable);

/// <param name="Code"><c>certificate-file</c> or <c>fitness-document</c>.</param>
/// <param name="DocumentTypes">The document types that meet it; empty for the certificate's own file.</param>
public sealed record RecordChangeRequirementView(string Code, IReadOnlyList<string> DocumentTypes, bool Uploaded);

/// <param name="OfCertificate">The certificate's own file, not a supporting document.</param>
public sealed record RecordChangeDocumentView(
    int Id, bool OfCertificate, int DocumentTypeId, string DocumentType, string FileName, string ContentType, long SizeBytes, DateTimeOffset UploadedAt);

/// <summary>What is changed.</summary>
/// <param name="Kind"><c>certificate</c> or <c>examination</c>.</param>
/// <param name="Id">The certificate's or the examination's; null when a certificate is added.</param>
/// <param name="Name">The certificate type; null for an examination, and until one is chosen.</param>
/// <param name="RecordNumber">The examination's.</param>
public sealed record RecordChangeSubjectView(string Kind, int? Id, string? Name, string? RecordNumber);

public sealed record RecordChangeDeploymentView(int Id, string Vessel, string Assignment, DateOnly JoiningDate);

/// <param name="Decision"><c>approved</c> or <c>rejected</c>; null while waiting or withdrawn.</param>
/// <param name="CanDecide">The viewer may approve or reject it now.</param>
public sealed record RecordChangeApprovalView(
    DateTimeOffset? DueAt,
    bool Overdue,
    bool CanDecide,
    string? Decision,
    string? DecidedByName,
    DateTimeOffset? DecidedAt,
    string? ReasonCode,
    string? ReasonName,
    string? Note);

/// <param name="Due">The date has come. It changes neither compliance nor readiness.</param>
/// <param name="Version">Send it with a change.</param>
public sealed record NextReviewView(DateOnly? Date, bool Due, uint Version)
{
    public static NextReviewView Of(CrewMedicalReview review, DateOnly today) => new(review.NextReviewOn, CrewMedicalReview.IsDue(review.NextReviewOn, today), review.Version);
}

/// <summary>A record update, whole.</summary>
/// <param name="Fields">Before and after: live on a draft, as submitted afterwards.</param>
/// <param name="Validation">For a draft and one that waits; null once it is closed.</param>
/// <param name="NeedsApproval">What submitting it does for its author; null once submitted.</param>
/// <param name="Stale">The record changed meanwhile: it can only be rejected, withdrawn or discarded.</param>
/// <param name="VerifiedByName">Who approved it, documents included; null after a direct change: "Not separately verified".</param>
/// <param name="RecordNumber">The record it made.</param>
/// <param name="CrewStatus">The crew member's status now; null for one who isn't active any more.</param>
/// <param name="ReadinessReason">Why the readiness is what it is: a <see cref="ReadinessReasons"/> code.</param>
/// <param name="CanEdit">The viewer is the author and it is still a draft.</param>
/// <param name="CanWithdraw">The viewer is the author and it waits for a decision.</param>
public sealed record RecordChangeView(
    int Id,
    uint Version,
    string Status,
    string? Number,
    string Type,
    DraftCrewView Crew,
    RecordChangeSubjectView Subject,
    string ReasonCode,
    string ReasonName,
    DateOnly? NeededBy,
    string Priority,
    RecordChangeDeploymentView? Deployment,
    bool ClosesRequest,
    IReadOnlyList<RecordChangeFieldView> Fields,
    int? ClinicId,
    IReadOnlyList<RecordChangeDocumentView> Documents,
    IReadOnlyList<RecordChangeRequirementView> Requirements,
    RecordValidationView? Validation,
    bool? NeedsApproval,
    bool Stale,
    string? CreatedByName,
    DateTimeOffset? SubmittedAt,
    DateTimeOffset? ClosedAt,
    string? ClosedByName,
    RecordChangeApprovalView? Approval,
    string? VerifiedByName,
    string? RecordNumber,
    CrewRecordRowView? CrewStatus,
    string? ReadinessReason,
    NextReviewView? NextReview,
    bool CanEdit,
    bool CanWithdraw);

/// <param name="Status"><c>applied</c> or <c>pending-approval</c>.</param>
public sealed record RecordChangeSubmittedView(int Id, string Number, string Status);

/// <summary>A record that can be changed.</summary>
/// <param name="Types">The update types offered for it.</param>
/// <param name="Status">Of a certificate: <c>valid</c>, <c>expiring</c>, <c>expired</c> or <c>problem</c>.</param>
/// <param name="Pending">An update of it waits for approval, so another can't be started.</param>
public sealed record ChangeableRecordView(
    string Kind, int Id, string? Name, string? RecordNumber, string? Number, DateOnly? Date, DateOnly? ExpiresOn, string? Status, IReadOnlyList<string> Types, bool Pending);

/// <summary>One of the crew member's updates, newest first: the viewer's own, or all of them with <c>edit</c>.</summary>
public sealed record RecordChangeListItem(int Id, string Number, string Type, string Status, DateTimeOffset SubmittedAt, string? SubmittedByName);

/// <param name="DraftId">The user's own draft for this crew member; starting opens it.</param>
/// <param name="OpenRequest">The crew member's open update request, which applying can close.</param>
/// <param name="AppliesDirectly">The user holds <c>apply-update</c>.</param>
/// <param name="Form">The certificate types, clinics, document types and limits, as in the wizard.</param>
public sealed record RecordChangeOptionsView(
    DraftCrewView Crew,
    int? DraftId,
    IReadOnlyList<string> Types,
    IReadOnlyList<ChangeableRecordView> Records,
    IReadOnlyList<RecordUpdateReasonView> Reasons,
    IReadOnlyList<string> Priorities,
    IReadOnlyList<RecordChangeDeploymentView> Deployments,
    DraftUpdateRequestView? OpenRequest,
    bool AppliesDirectly,
    IReadOnlyList<RecordChangeListItem> Recent,
    RecordWizardOptionsView Form);

/// <summary>One line of Approvals › Crew records.</summary>
/// <param name="Subject">The certificate type, or null for an examination.</param>
/// <param name="DueAt">While it waits.</param>
/// <param name="DecidedAt">On the decided list.</param>
public sealed record RecordChangeApprovalItem(
    int Id,
    string Number,
    int CrewId,
    string EmployeeNumber,
    string CrewName,
    string Type,
    string? Subject,
    string ReasonName,
    string Priority,
    DateOnly? NeededBy,
    string? SubmittedByName,
    DateTimeOffset SubmittedAt,
    string Status,
    DateTimeOffset? DueAt,
    bool Overdue,
    DateTimeOffset? DecidedAt);

/// <param name="Pending">How many wait for the viewer, whichever list is shown.</param>
/// <param name="RejectionReasons">For the reject dialog.</param>
public sealed record RecordChangeApprovalsView(
    int Pending, IReadOnlyList<RecordChangeApprovalItem> Items, IReadOnlyList<RecordUpdateReasonView> RejectionReasons);

/// <param name="CrewMemberId">For the access log.</param>
/// <param name="Code">Of a conflict or a refused decision.</param>
public sealed record RecordChangeResult(
    RecordDraftOutcome Outcome,
    RecordChangeView? View = null,
    RecordChangeSubmittedView? Submitted = null,
    RecordValidationView? Validation = null,
    RecordChangeOptionsView? Options = null,
    NextReviewView? Review = null,
    RecordFileContent? File = null,
    int? CrewMemberId = null,
    string? Code = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? MissingPermission = null)
{
    public static readonly RecordChangeResult NotFound = new(RecordDraftOutcome.NotFound);

    public static RecordChangeResult Conflict(string code, int? crewMemberId) => new(RecordDraftOutcome.Conflict, CrewMemberId: crewMemberId, Code: code);

    public static RecordChangeResult Invalid(FieldErrors errors, int? crewMemberId = null, string? code = null) =>
        new(RecordDraftOutcome.Invalid, CrewMemberId: crewMemberId, Code: code, Errors: errors.ToDictionary());

    public static RecordChangeResult Invalid(string field, string message, int? crewMemberId = null, string? code = null)
    {
        var errors = new FieldErrors();
        errors.Add(field, message);
        return Invalid(errors, crewMemberId, code);
    }
}

public interface IRecordChanges
{
    Task<RecordChangeResult> OptionsAsync(int crewId, CancellationToken cancellationToken);

    /// <summary>Starts an update, or opens the draft the user already has for this crew member, whatever it is about.</summary>
    Task<RecordChangeResult> StartAsync(int crewId, RecordChangeStartInput input, CancellationToken cancellationToken);

    Task<RecordChangeResult> GetAsync(int id, CancellationToken cancellationToken);

    Task<RecordChangeResult> SaveStepAsync(int id, RecordChangeStepInput input, CancellationToken cancellationToken);

    /// <summary>Deletes the user's own draft with its files.</summary>
    Task<RecordChangeResult> DiscardAsync(int id, CancellationToken cancellationToken);

    Task<RecordChangeResult> AddDocumentAsync(int id, RecordChangeDocumentInput input, CancellationToken cancellationToken);

    Task<RecordChangeResult> RemoveDocumentAsync(int id, int documentId, CancellationToken cancellationToken);

    /// <summary>A document of an update that the user may read.</summary>
    Task<RecordChangeResult> DocumentAsync(int id, int documentId, CancellationToken cancellationToken);

    /// <summary>Runs the rules; changes nothing.</summary>
    Task<RecordChangeResult> ValidateAsync(int id, CancellationToken cancellationToken);

    /// <summary>Applies the update, or sends it for approval.</summary>
    Task<RecordChangeResult> SubmitAsync(int id, RecordChangeSubmitInput input, string? idempotencyKey, CancellationToken cancellationToken);

    /// <summary>By its author, before the decision.</summary>
    Task<RecordChangeResult> WithdrawAsync(int id, RecordChangeVersionInput input, CancellationToken cancellationToken);

    /// <summary>Checks everything again, and applies the update after the last step.</summary>
    Task<RecordChangeResult> ApproveAsync(int id, RecordChangeDecisionInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<RecordChangeResult> RejectAsync(int id, RecordChangeDecisionInput input, string? idempotencyKey, CancellationToken cancellationToken);

    /// <summary>The updates that wait for the user, or the last 50 they decided. Null without the permissions.</summary>
    Task<RecordChangeApprovalsView?> ApprovalsAsync(bool decided, CancellationToken cancellationToken);

    Task<RecordChangeResult> SetNextReviewAsync(int crewId, NextReviewInput input, CancellationToken cancellationToken);
}

// ---- The database work (Infrastructure), limited to the session's company by the query filter ----

/// <summary>A record update with everything its rules and its view need. The rows are tracked.</summary>
public sealed class RecordChangeState
{
    public required RecordUpdate Update { get; init; }

    /// <summary>The draft entry with the new values; the record itself once applied.</summary>
    public required RecordDraftState Record { get; init; }

    /// <summary>The certificate it changes, with its entry.</summary>
    public CrewCertificate? Subject { get; init; }

    /// <summary>The corrected examination's clinic.</summary>
    public string? BaseClinicName { get; init; }

    public required string ReasonName { get; init; }

    public RecordChangeDeploymentView? Deployment { get; init; }

    public ApprovalInstance? Approval { get; init; }

    public required IReadOnlyList<ApprovalStepDecision> Decisions { get; init; }

    /// <summary>The names of everyone involved, by id.</summary>
    public required IReadOnlyDictionary<int, string> Names { get; init; }

    /// <summary>The rejection's reason.</summary>
    public string? RejectionReasonName { get; init; }

    /// <summary>The certificate with the new values; null until it is entered, and when one is withdrawn.</summary>
    public CrewCertificate? NewCertificate => Record.Certificates.Count > 0 ? Record.Certificates[0] : null;

    public bool OfExam => Update.EntryId is not null;

    /// <summary>The record changed since the update was started.</summary>
    public bool Stale => Subject is { State: not CertificateState.Current } || Record.Base is { Status: not RecordEntryStatus.Active };
}

/// <summary>An approval row before it is checked who may decide it.</summary>
/// <param name="AuthorId">Never decides it.</param>
public sealed record RecordChangeApprovalFact(RecordChangeApprovalItem Item, ApprovalInstance Approval, int? AuthorId);

/// <param name="Certificates">Those in use, with their entries.</param>
/// <param name="Exams">The active ones.</param>
/// <param name="PendingCertificates">Certificates with an update that waits for approval.</param>
public sealed record RecordChangeOptionsFacts(
    DraftCrew Crew,
    int? DraftId,
    IReadOnlyList<CrewCertificate> Certificates,
    IReadOnlyList<MedicalRecordEntry> Exams,
    IReadOnlySet<int> PendingCertificates,
    IReadOnlySet<int> PendingExams,
    IReadOnlyList<CrewCertificateType> Types,
    IReadOnlyList<RecordUpdateReasonView> Reasons,
    IReadOnlyList<RecordChangeDeploymentView> Deployments,
    DraftUpdateRequestView? OpenRequest,
    IReadOnlyList<RecordChangeListItem> Recent);

public interface IRecordChangeStore
{
    Task<IRecordChangeSession> BeginAsync(CancellationToken cancellationToken);

    /// <param name="all">Every author's updates, not only the user's.</param>
    /// <returns>Null for an unknown, inactive or other company's crew member.</returns>
    Task<RecordChangeOptionsFacts?> OptionsAsync(int crewId, int userId, bool all, CancellationToken cancellationToken);

    /// <summary>The updates that wait on a step naming this person, or the newest that they decided.</summary>
    Task<IReadOnlyList<RecordChangeApprovalFact>> ApprovalsAsync(Approver approver, bool decided, int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<RecordUpdateReasonView>> RejectionReasonsAsync(CancellationToken cancellationToken);

    Task<IReadOnlySet<string>> RoleCodesAsync(int userId, CancellationToken cancellationToken);
}

/// <summary>One transaction, with the draft entry's commands. Disposing without committing rolls back and forgets every change.</summary>
public interface IRecordChangeSession : IRecordDraftSession
{
    /// <summary>The user's own draft for this crew member, after waiting for another start of the same one.</summary>
    Task<int?> OpenChangeAsync(int crewId, int userId, CancellationToken cancellationToken);

    /// <summary>Locks the update; null when the company has none with this id.</summary>
    /// <param name="withCrew">Also the crew member's profile, first: whoever changes the crew member's records takes that lock.</param>
    Task<RecordUpdate?> LockChangeAsync(int id, bool withCrew, CancellationToken cancellationToken);

    /// <summary>The update just locked.</summary>
    Task<RecordChangeState> ReadChangeAsync(RecordUpdate update, CancellationToken cancellationToken);

    /// <summary>A certificate in use of the crew member, with its entry.</summary>
    Task<CrewCertificate?> CertificateAsync(int crewId, int certificateId, CancellationToken cancellationToken);

    /// <summary>Another update of the same record waits for approval.</summary>
    Task<bool> IsPendingAsync(int? certificateId, int? entryId, CancellationToken cancellationToken);

    Task<bool> IsActiveReasonAsync(string code, CancellationToken cancellationToken);

    Task<bool> IsRejectionReasonAsync(string code, CancellationToken cancellationToken);

    /// <summary>One of the crew member's planned or current assignments.</summary>
    Task<bool> HasDeploymentAsync(int crewId, int deploymentId, CancellationToken cancellationToken);

    /// <summary>The update this key submitted, after waiting for another use of the key.</summary>
    Task<RecordUpdate?> SubmittedByAsync(Guid key, CancellationToken cancellationToken);

    /// <summary>The decision this key made, after waiting for another use of the key.</summary>
    Task<ApprovalStepDecision?> DecidedByAsync(Guid key, CancellationToken cancellationToken);

    Task<IReadOnlyList<ApprovalPolicy>> PoliciesAsync(CancellationToken cancellationToken);

    /// <summary>Tells everyone the approval's waiting step fits, except the update's author, that it waits for them.</summary>
    Task NotifyApproversAsync(RecordUpdate update, ApprovalInstance approval, CancellationToken cancellationToken);

    /// <summary>Tells the update's author that it was decided.</summary>
    void NotifyAuthor(RecordUpdate update);

    /// <summary>The next update number, in this transaction.</summary>
    Task<string> NextChangeNumberAsync(int year, CancellationToken cancellationToken);

    /// <summary>Locks an active crew member of the company; false when there is none.</summary>
    Task<bool> LockCrewAsync(int crewId, CancellationToken cancellationToken);

    /// <summary>The crew member's review, tracked.</summary>
    Task<CrewMedicalReview?> TrackedReviewAsync(int crewId, CancellationToken cancellationToken);

    /// <summary>Saves, and commits. The update's version changes with any change to it, its values or its files.</summary>
    /// <returns>False when a row changed after it was read.</returns>
    Task<bool> CommitChangeAsync(RecordUpdate? update, bool recalculate, CancellationToken cancellationToken);
}
