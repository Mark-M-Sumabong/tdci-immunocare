using System.Text.Json.Serialization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Common;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.CrewRecords;

// The Create Medical Record wizard's drafts (crew-medical-records.md, decisions 7 to 9): what goes in, what comes out and
// the database work. A draft belongs to its author, who needs view, view-clinical and edit; nobody else ever sees it. For
// certificates only (Upload Certificate, E1), upload-certificate is enough instead of edit.

/// <summary>What a draft is for. The browser's codes.</summary>
public static class RecordDraftModes
{
    public const string Create = "create";

    /// <summary>Update Record: the new record takes the current one's place.</summary>
    public const string Update = "update";

    /// <summary>Upload Certificate: certificates only.</summary>
    public const string Certificates = "certificates";

    public static readonly IReadOnlyList<string> All = [Create, Update, Certificates];

    public static string Of(MedicalRecordEntry draft) =>
        draft.Kind == RecordEntryKind.CertificateFiling ? Certificates : draft.SupersedesEntryId is null ? Create : Update;
}

public static class RecordDraftSteps
{
    public const string Crew = "crew";
    public const string Details = "details";
    public const string Certificates = "certificates";
    public const string Attachments = "attachments";

    public static readonly IReadOnlyList<string> All = [Crew, Details, Certificates, Attachments];
}

/// <summary>POST /drafts.</summary>
/// <param name="EntryId">Update only: the record to update; without it, the crew member's current one.</param>
public sealed record RecordDraftStartInput(string? Mode, int? CrewId, int? EntryId);

/// <summary>PATCH /drafts/{id}: one step, whole. A field left out is cleared; fields of other steps are ignored.</summary>
/// <param name="Complete">False for Save as Draft: required fields may still be empty. Next sends true, the default.</param>
public sealed record RecordDraftStepInput(string? Step, uint? Version, RecordDraftValues? Values, bool Complete = true);

/// <summary>Every step's fields. Employee data isn't here: it is only ever read from the crew member.</summary>
public sealed record RecordDraftValues
{
    // Step 1, crew
    public string? Purpose { get; init; }

    public string? PurposeOtherText { get; init; }

    public IReadOnlyList<string>? Coverage { get; init; }

    public string? CoverageOtherText { get; init; }

    // Step 2, details. Those that come from a linked request are ignored when sent.
    public DateOnly? ExamDate { get; init; }

    public int? ClinicId { get; init; }

    public string? ExternalProvider { get; init; }

    public string? PhysicianName { get; init; }

    public string? PhysicianLicense { get; init; }

    public string? Outcome { get; init; }

    public string? RestrictionSummary { get; init; }

    public string? Notes { get; init; }

    public int? MedicalRequestId { get; init; }

    // Step 3, certificates: Update Record's withdrawals
    public IReadOnlyList<CertificateWithdrawalInput>? Withdrawals { get; init; }

    // Step 4, attachments: Hospitalization / Incident answered "None to declare"
    public bool? NoIncidentsDeclared { get; init; }
}

/// <param name="Reason">One of <see cref="WithdrawalReasons.Choices"/>.</param>
public sealed record CertificateWithdrawalInput(int? CertificateId, string? Reason);

/// <summary>A certificate form as received: the multipart fields as text, the file as a stream.</summary>
/// <param name="Content">Readable and seekable; null without a file.</param>
/// <param name="FileName">The name the browser sent; only shown after cleaning, never logged.</param>
/// <param name="RemoveFile">Changing a certificate only: take its file away. Without this and a new file, it stays.</param>
/// <param name="Version">Changing a certificate only: the certificate's own version.</param>
public sealed record RecordCertificateInput(
    Stream? Content,
    string? FileName,
    string? TypeCode,
    string? Issuer,
    string? Number,
    string? IssuedOn,
    string? ExpiresOn,
    string? Outcome,
    string? ReplacesCertificateId,
    string? RemoveFile = null,
    string? Version = null);

/// <summary>A supporting file as received.</summary>
/// <param name="Coverage">The coverage item it documents; optional.</param>
public sealed record RecordAttachmentInput(Stream? Content, string? FileName, string? DocumentTypeId, string? Coverage);

/// <summary>POST /drafts/{id}/create. The idempotency key is a header.</summary>
/// <param name="Notes">Final review notes.</param>
/// <param name="FulfilUpdateRequestId">The crew member's open update request, when the author says that this record answers it.</param>
public sealed record RecordCreateInput(uint? Version, bool? Confirmed, string? Notes, int? FulfilUpdateRequestId);

/// <summary>The keys of field errors: the names of the JSON properties and form fields.</summary>
public static class RecordDraftFields
{
    public const string Mode = "mode";
    public const string CrewId = "crewId";
    public const string EntryId = "entryId";
    public const string Step = "step";
    public const string Version = "version";
    public const string Purpose = "purpose";
    public const string PurposeOtherText = "purposeOtherText";
    public const string Coverage = "coverage";
    public const string CoverageOtherText = "coverageOtherText";
    public const string ExamDate = "examDate";
    public const string ClinicId = "clinicId";
    public const string ExternalProvider = "externalProvider";
    public const string PhysicianName = "physicianName";
    public const string PhysicianLicense = "physicianLicense";
    public const string Outcome = "outcome";
    public const string RestrictionSummary = "restrictionSummary";
    public const string Notes = "notes";
    public const string MedicalRequestId = "medicalRequestId";
    public const string Certificates = "certificates";
    public const string Withdrawals = "withdrawals";
    public const string TypeCode = "typeCode";
    public const string Issuer = "issuer";
    public const string Number = "number";
    public const string IssuedOn = "issuedOn";
    public const string ExpiresOn = "expiresOn";
    public const string ReplacesCertificateId = "replacesCertificateId";
    public const string RemoveFile = "removeFile";
    public const string Confirmed = "confirmed";
    public const string FulfilUpdateRequestId = "fulfilUpdateRequestId";
    public const string IdempotencyKey = "idempotencyKey";
}

/// <summary>The <c>code</c> of a 409.</summary>
public static class RecordDraftCodes
{
    public const string StaleVersion = "stale-version";

    /// <summary>The record being updated isn't the current one any more.</summary>
    public const string StaleRecord = "stale-record";

    /// <summary>The medical request, or this draft, already has its record: the answer names it.</summary>
    public const string RecordExists = "record-exists";

    /// <summary>The answer has the checks.</summary>
    public const string ValidationFailed = "validation-failed";

    public const string UpdateRequestClosed = RecordUpdateCodes.Closed;
    public const string KeyReused = RecordUpdateCodes.KeyReused;
}

// ---- Views. Only ever sent to the author, who has clinical access ----

/// <param name="Vessel">Null without a current assignment.</param>
public sealed record DraftCrewView(int CrewId, string EmployeeNumber, string Name, string Rank, CrewVesselView? Vessel);

/// <summary>The record that Update Record started from.</summary>
/// <param name="IsCurrent">False: another record took its place, so this draft can't be created any more.</param>
public sealed record DraftBaseView(int EntryId, string RecordNumber, bool IsCurrent);

/// <param name="Fixed">True on an update of a request's record: the link can't be changed.</param>
public sealed record DraftRequestView(int Id, string Number, bool Fixed);

public sealed record DraftFileView(int Id, string FileName, string ContentType, long SizeBytes);

/// <param name="Status"><c>valid</c>, <c>expiring</c>, <c>expired</c>, or <c>problem</c> for an outcome that isn't acceptable.</param>
public sealed record DraftCertificateView(
    int Id,
    uint Version,
    string TypeCode,
    string TypeName,
    string? Issuer,
    string? Number,
    DateOnly IssuedOn,
    DateOnly? ExpiresOn,
    [property: JsonConverter(typeof(JsonStringEnumConverter<CertificateOutcome>))] CertificateOutcome? Outcome,
    string Status,
    int? ReplacesCertificateId,
    DraftFileView? File);

/// <summary>A certificate the crew member has now.</summary>
/// <param name="WithdrawReason">Set when this draft will withdraw it.</param>
public sealed record HeldCertificateView(
    int Id,
    string TypeCode,
    string TypeName,
    string? Issuer,
    string? Number,
    DateOnly IssuedOn,
    DateOnly? ExpiresOn,
    [property: JsonConverter(typeof(JsonStringEnumConverter<CertificateOutcome>))] CertificateOutcome? Outcome,
    string Status,
    bool HasFile,
    string? WithdrawReason);

public sealed record DraftAttachmentView(
    int Id,
    int DocumentTypeId,
    string DocumentType,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DocumentSensitivity>))] DocumentSensitivity Sensitivity,
    [property: JsonConverter(typeof(JsonStringEnumConverter<RecordCoverage>))] RecordCoverage? Coverage,
    string FileName,
    string ContentType,
    long SizeBytes,
    DateTimeOffset UploadedAt);

/// <summary>The crew member's open update request, which creating the record can fulfil.</summary>
public sealed record DraftUpdateRequestView(int Id, string ReasonCode, DateOnly? DueDate);

/// <summary>The whole draft. Every change answers it, with the version the next change needs.</summary>
/// <param name="Request">Set: the exam date, clinic, outcome and restriction summary come from it and are read-only.</param>
/// <param name="CurrentCertificates">The crew member's certificates in use.</param>
/// <param name="NoIncidentsDeclared">Hospitalization / Incident is answered "None to declare".</param>
public sealed record RecordDraftView(
    int Id,
    uint Version,
    string Mode,
    DraftCrewView Crew,
    DraftBaseView? Base,
    [property: JsonConverter(typeof(JsonStringEnumConverter<RecordPurpose>))] RecordPurpose? Purpose,
    string? PurposeOtherText,
    IReadOnlyList<string> Coverage,
    string? CoverageOtherText,
    DateOnly? ExamDate,
    int? ClinicId,
    string? ClinicName,
    string? ExternalProvider,
    string? PhysicianName,
    string? PhysicianLicense,
    [property: JsonConverter(typeof(JsonStringEnumConverter<FitnessOutcome>))] FitnessOutcome? Outcome,
    string? RestrictionSummary,
    string? Notes,
    DraftRequestView? Request,
    IReadOnlyList<DraftCertificateView> Certificates,
    IReadOnlyList<HeldCertificateView> CurrentCertificates,
    IReadOnlyList<DraftAttachmentView> Attachments,
    bool NoIncidentsDeclared,
    DraftUpdateRequestView? UpdateRequest,
    DateTimeOffset SavedAt);

/// <param name="Level"><c>pass</c>, <c>warn</c> or <c>fail</c>.</param>
/// <param name="MessageKey"><c>{rule}.{message}</c>, below <c>crewMedicalRecords.validation</c>.</param>
public sealed record RecordCheckView(string Rule, string Level, string MessageKey, IReadOnlyDictionary<string, string> Params);

/// <param name="Compliance">What the crew member's compliance will be once the record is created; null while it can't be.</param>
/// <param name="Readiness">The same for the deployment readiness.</param>
public sealed record RecordValidationView(
    string Result, IReadOnlyList<RecordCheckView> Checks, int Completeness, string? Compliance, string? Readiness);

public sealed record RecordCreatedView(int EntryId, string RecordNumber, int CrewId, DateTimeOffset CreatedAt);

// ---- The wizard's choices ----

public sealed record WizardCertificateTypeView(
    string Code, string Name, bool NeedsExpiry, bool NeedsOutcome, bool AllowsSeveral, bool UsesClearanceValidity, int? DefaultMonths, int? MaxMonths);

/// <summary>The months of the types that use the clearance validity rules.</summary>
/// <param name="Purpose">Null for a record without one, i.e. Upload Certificate.</param>
public sealed record WizardValidityView(string? Purpose, int DefaultMonths, int MaxMonths);

public sealed record WizardDocumentTypeView(
    int Id, string Code, string Name, [property: JsonConverter(typeof(JsonStringEnumConverter<DocumentSensitivity>))] DocumentSensitivity Sensitivity);

public sealed record RecordWizardOptionsView(
    IReadOnlyList<string> Purposes,
    IReadOnlyList<string> Coverage,
    IReadOnlyList<string> Outcomes,
    IReadOnlyList<WizardCertificateTypeView> CertificateTypes,
    IReadOnlyList<WizardValidityView> ClearanceValidity,
    IReadOnlyList<NamedReference> Clinics,
    IReadOnlyList<WizardDocumentTypeView> DocumentTypes,
    IReadOnlyList<string> WithdrawalReasons,
    int MaxFiles,
    long MaxFileBytes);

/// <summary>A finalized request that the author may open.</summary>
/// <param name="RecordNumber">Its record, when it has one: then it can't be linked, only updated.</param>
public sealed record LinkableRequestView(
    int Id,
    string Number,
    string Purpose,
    DateOnly ExamDate,
    string? Clinic,
    [property: JsonConverter(typeof(JsonStringEnumConverter<FitnessOutcome>))] FitnessOutcome Outcome,
    int? RecordEntryId,
    string? RecordNumber);

// ---- What the commands answer ----

public enum RecordDraftOutcome
{
    Done,

    /// <summary>The same key already created this record: the same answer again.</summary>
    Replayed,

    /// <summary>Field errors; <see cref="RecordDraftResult.Code"/> also for a refused file.</summary>
    Invalid,

    /// <summary>Missing, or another company's: all the same.</summary>
    NotFound,

    /// <summary>Someone else's draft: 404 for the user, a refusal in the access log.</summary>
    NotAuthor,

    /// <summary>403: <see cref="RecordDraftResult.MissingPermission"/>.</summary>
    Refused,

    /// <summary>409 with <see cref="RecordDraftResult.Code"/>.</summary>
    Conflict,
}

/// <param name="CrewMemberId">For the access log.</param>
/// <param name="Existing">For <see cref="RecordDraftCodes.RecordExists"/>.</param>
public sealed record RecordDraftResult(
    RecordDraftOutcome Outcome,
    RecordDraftView? Draft = null,
    RecordValidationView? Validation = null,
    RecordCreatedView? Created = null,
    int? CrewMemberId = null,
    string? Code = null,
    ExistingRecord? Existing = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? MissingPermission = null)
{
    public static readonly RecordDraftResult NotFound = new(RecordDraftOutcome.NotFound);

    public static RecordDraftResult Conflict(string code, int crewMemberId) => new(RecordDraftOutcome.Conflict, CrewMemberId: crewMemberId, Code: code);

    public static RecordDraftResult Invalid(FieldErrors errors, int? crewMemberId = null, string? code = null) =>
        new(RecordDraftOutcome.Invalid, CrewMemberId: crewMemberId, Code: code, Errors: errors.ToDictionary());

    public static RecordDraftResult Invalid(string field, string message, int? crewMemberId = null, string? code = null)
    {
        var errors = new FieldErrors();
        errors.Add(field, message);
        return Invalid(errors, crewMemberId, code);
    }
}

public sealed record ExistingRecord(int EntryId, string RecordNumber);

public interface IRecordDrafts
{
    /// <summary>Starts a draft, or opens the one the user already has for this crew member and mode.</summary>
    Task<RecordDraftResult> StartAsync(RecordDraftStartInput input, CancellationToken cancellationToken);

    Task<RecordDraftResult> GetAsync(int draftId, CancellationToken cancellationToken);

    Task<RecordDraftResult> SaveStepAsync(int draftId, RecordDraftStepInput input, CancellationToken cancellationToken);

    /// <summary>Deletes the draft, its certificates and its files.</summary>
    Task<RecordDraftResult> DiscardAsync(int draftId, CancellationToken cancellationToken);

    Task<RecordDraftResult> AddCertificateAsync(int draftId, RecordCertificateInput input, CancellationToken cancellationToken);

    Task<RecordDraftResult> ChangeCertificateAsync(int draftId, int certificateId, RecordCertificateInput input, CancellationToken cancellationToken);

    Task<RecordDraftResult> RemoveCertificateAsync(int draftId, int certificateId, CancellationToken cancellationToken);

    Task<RecordDraftResult> AddAttachmentAsync(int draftId, RecordAttachmentInput input, CancellationToken cancellationToken);

    Task<RecordDraftResult> RemoveAttachmentAsync(int draftId, int attachmentId, CancellationToken cancellationToken);

    /// <summary>Runs the rules; changes nothing.</summary>
    Task<RecordDraftResult> ValidateAsync(int draftId, CancellationToken cancellationToken);

    Task<RecordDraftResult> CreateAsync(int draftId, RecordCreateInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<RecordWizardOptionsView> OptionsAsync(CancellationToken cancellationToken);

    /// <summary>Empty when the user can't open medical requests, or for another company's crew member.</summary>
    Task<IReadOnlyList<LinkableRequestView>> LinkableRequestsAsync(int crewId, string? text, CancellationToken cancellationToken);
}

// ---- The database work (Infrastructure), limited to the session's company by the query filter ----

public sealed record DraftCrew(
    int Id, string EmployeeNumber, string FamilyName, string GivenName, string Rank, bool IsActive, CrewVesselView? Vessel);

/// <summary>A finalized request, as a record takes it over.</summary>
/// <param name="DecidesStatus">False for a vaccination or a diagnostic test that went well (<see cref="FinalizedRecords.DecidesStatus"/>).</param>
public sealed record LinkedRequestFacts(
    int Id, string Number, DateOnly ExamDate, int? ClinicId, string? ClinicName, FitnessOutcome Outcome, string? RestrictionSummary, bool DecidesStatus);

/// <summary>A draft with everything its rules and its view need. The rows are tracked: what the service changes is saved.</summary>
public sealed class RecordDraftState
{
    public required MedicalRecordEntry Draft { get; init; }

    public required DraftCrew Crew { get; init; }

    /// <summary>Update only.</summary>
    public MedicalRecordEntry? Base { get; init; }

    /// <summary>The draft's certificates, oldest first.</summary>
    public required List<CrewCertificate> Certificates { get; init; }

    /// <summary>The draft's files: the certificates' and the supporting ones.</summary>
    public required List<CrewRecordAttachment> Files { get; init; }

    public required List<CrewCertificateWithdrawal> Withdrawals { get; init; }

    /// <summary>The crew member's active entries.</summary>
    public required IReadOnlyList<MedicalRecordEntry> Entries { get; init; }

    /// <summary>The crew member's certificates in use, with their entries.</summary>
    public required IReadOnlyList<CrewCertificate> Current { get; init; }

    /// <summary>Update only: the base and the records it took the place of before.</summary>
    public required IReadOnlySet<int> EarlierVersions { get; init; }

    /// <summary>The files of <see cref="EarlierVersions"/>.</summary>
    public required IReadOnlyList<CrewRecordAttachment> EarlierFiles { get; init; }

    public required IReadOnlyList<CrewCertificateType> Types { get; init; }

    /// <summary>Every document type of the client, also inactive ones.</summary>
    public required IReadOnlyList<DocumentTypeFacts> DocumentTypes { get; init; }

    public required IReadOnlyList<ResolvedRequirement> Requirements { get; init; }

    /// <summary>The clearance validity rule for a record's purpose.</summary>
    public required Func<RecordPurpose?, ValidityRuleFacts> ClearanceRule { get; init; }

    public string? ClinicName { get; set; }

    /// <summary>The linked request's number.</summary>
    public string? RequestNumber { get; set; }

    public RecordUpdateRequest? OpenUpdate { get; init; }
}

/// <param name="RecordNumber">Set once it isn't a draft any more.</param>
/// <param name="OfRecordUpdate">It was prepared by a record update (E2): never one of the wizard's drafts.</param>
public sealed record RecordDraftOwner(int EntryId, int? AuthorId, int CrewMemberId, bool IsDraft, string? RecordNumber, bool OfRecordUpdate = false);

public interface IRecordDraftStore
{
    Task<IRecordDraftSession> BeginAsync(CancellationToken cancellationToken);

    /// <summary>The wizard's active choices; the validity rules by record purpose.</summary>
    Task<(IReadOnlyList<CrewCertificateType> Types, IReadOnlyList<NamedReference> Clinics, IReadOnlyList<DocumentTypeFacts> DocumentTypes,
        Func<RecordPurpose?, ValidityRuleFacts> ClearanceRule)> OptionsAsync(CancellationToken cancellationToken);

    /// <summary>The newest 20 finalized requests of the crew member that the viewer may open.</summary>
    Task<IReadOnlyList<LinkableRequestView>> LinkableRequestsAsync(int crewId, string? text, RequestScopeViewer viewer, CancellationToken cancellationToken);
}

/// <summary>One transaction. Disposing without committing rolls back and forgets every change.</summary>
public interface IRecordDraftSession : IAsyncDisposable
{
    int ClientId { get; }

    /// <summary>A crew member of the company, active or not.</summary>
    Task<DraftCrew?> CrewAsync(int crewId, CancellationToken cancellationToken);

    /// <summary>The user's draft for this crew member and mode, after waiting for another start of the same one.</summary>
    Task<int?> OpenDraftAsync(int crewId, int userId, string mode, CancellationToken cancellationToken);

    /// <summary>The active examination with this id, or without one the crew member's current record.</summary>
    Task<MedicalRecordEntry?> CurrentRecordAsync(int crewId, int? entryId, CancellationToken cancellationToken);

    /// <summary>Locks the draft and says whose it is; null when the company has no such entry.</summary>
    /// <param name="withCrew">Also the crew member's profile, first: whoever changes the crew member's records takes that lock.</param>
    Task<RecordDraftOwner?> LockAsync(int draftId, bool withCrew, CancellationToken cancellationToken);

    /// <summary>The draft just locked.</summary>
    Task<RecordDraftState> ReadAsync(int draftId, CancellationToken cancellationToken);

    /// <summary>A finalized request of the crew member that the viewer may open; null otherwise.</summary>
    Task<LinkedRequestFacts?> RequestAsync(int requestId, int crewId, RequestScopeViewer viewer, CancellationToken cancellationToken);

    /// <summary>The name of a clinic that is offered: active and accredited.</summary>
    Task<string?> OfferedClinicAsync(int clinicId, CancellationToken cancellationToken);

    /// <summary>The record this key created, after waiting for another use of the key.</summary>
    Task<MedicalRecordEntry?> ByKeyAsync(Guid key, CancellationToken cancellationToken);

    /// <summary>The update request, locked.</summary>
    Task<RecordUpdateRequest?> UpdateRequestAsync(int id, CancellationToken cancellationToken);

    void Add(AuditableEntity row);

    void Remove(AuditableEntity row);

    /// <summary>Saves within the transaction, so that new rows have their ids.</summary>
    Task SaveAsync(CancellationToken cancellationToken);

    /// <summary>The next record number, in this transaction.</summary>
    Task<string> NextNumberAsync(int year, CancellationToken cancellationToken);

    /// <summary>Saves, and commits. The draft's version changes with any change to it, its certificates or its files.</summary>
    /// <param name="draft">Null when the draft itself was removed or created.</param>
    /// <param name="recalculate">Works the crew member's profile out again; needs its lock.</param>
    /// <returns>False when a row changed after it was read.</returns>
    Task<bool> CommitAsync(MedicalRecordEntry? draft, bool recalculate, CancellationToken cancellationToken);
}
