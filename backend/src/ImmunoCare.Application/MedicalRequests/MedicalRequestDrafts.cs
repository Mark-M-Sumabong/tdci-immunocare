using System.Text.Json.Serialization;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>The answer to a successful create or update (POST and PUT .../drafts).</summary>
public sealed record DraftSaved(
    int Id,
    string RequestNumber,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    uint Version);

public enum DraftSaveOutcome
{
    Saved,

    /// <summary>Field errors in <see cref="DraftSaveResult.Errors"/>.</summary>
    Invalid,

    /// <summary>No such request in the client, or it is another user's draft.</summary>
    NotFound,

    /// <summary>The draft was saved by someone else (or another tab) since it was loaded.</summary>
    StaleVersion,

    /// <summary>The request is no longer a draft (once submission exists).</summary>
    NotADraft,
}

public sealed record DraftSaveResult(DraftSaveOutcome Outcome, DraftSaved? Saved = null, IReadOnlyDictionary<string, string[]>? Errors = null)
{
    public static DraftSaveResult Invalid(FieldErrors errors) => new(DraftSaveOutcome.Invalid, Errors: errors.ToDictionary());
}

/// <summary>What a store update reports (the store knows nothing about validation).</summary>
public sealed record DraftUpdateOutcome(DraftSaveOutcome Outcome, DraftSaved? Saved = null);

/// <summary>What discarding a draft did: Saved (it is gone), NotFound, NotADraft, or StaleVersion when one of its files changed meanwhile.</summary>
/// <param name="StorageKeys">The deleted attachments' files, for the caller to remove.</param>
public sealed record DraftDiscardOutcome(DraftSaveOutcome Outcome, IReadOnlyList<string> StorageKeys)
{
    public static DraftDiscardOutcome Refused(DraftSaveOutcome outcome) => new(outcome, []);
}

/// <summary>A reference with the name to show (GET .../drafts/{id}).</summary>
public sealed record NamedReference(int Id, string Name);

/// <param name="EmployeeNumber">Step 4's review shows "Santos, Jhiron D. (CR-10456)" (section 13.10).</param>
public sealed record CrewReference(int Id, string DisplayName, string? EmployeeNumber = null);

public sealed record DeploymentReference(
    int Id,
    string VesselName,
    DateOnly JoiningDate,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DeploymentStatus>))] DeploymentStatus Status,
    string Label);

/// <summary>A draft as stored, with display labels for the Request Summary panel and Step 2's values (GET .../drafts/{id}).</summary>
public sealed record MedicalRequestDraftView(
    int Id,
    string RequestNumber,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    uint Version,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestKind>))] MedicalRequestKind RequestType,
    string? RequestTypeOtherText,
    CrewReference CrewMember,
    NamedReference Purpose,
    DeploymentReference? Deployment,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestPriority>))] MedicalRequestPriority Priority,
    NamedReference RequestingUnit,
    DateOnly TargetCompletionDate,
    string? Remarks,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ModifiedAt)
{
    /// <summary>The number of the cancelled request this draft was copied from (medical-request-actions.md, decision 16).</summary>
    public string? ReopenedFromNumber { get; init; }

    // Step 2 (section 11.5): filled by WithServiceCoverage; empty for a draft whose Step 2 isn't started.
    public IReadOnlyList<SelectedServiceView> Services { get; init; } = [];

    public string? OtherServiceText { get; init; }

    public NamedReference? Package { get; init; }

    [JsonConverter(typeof(JsonStringEnumConverter<Domain.Medical.CoverageType>))]
    public Domain.Medical.CoverageType? CoverageType { get; init; }

    public int? CompanySharePercent { get; init; }

    public bool CoverageOverriddenFromPolicy { get; init; }

    /// <summary>Step 2 passes the advance rules, so a reopened draft can mark it as done.</summary>
    public bool ServiceCoverageComplete { get; init; }

    // Step 3 (section 12.9): filled by WithClinicSchedule; empty for a draft whose Step 3 isn't started.
    public ClinicReference? Clinic { get; init; }

    public DateOnly? AppointmentDate { get; init; }

    /// <summary><c>HH:mm</c> on the clinic's clock.</summary>
    public string? AppointmentStartTime { get; init; }

    public string? AppointmentTimeZoneId { get; init; }

    public bool ScheduleWarningsAcknowledged { get; init; }

    public IReadOnlyList<ScheduleWarning> ScheduleWarnings { get; init; } = [];

    /// <summary>Step 3 passes the advance rules except slot capacity, so a reopened draft can mark it as done.</summary>
    public bool ClinicScheduleComplete { get; init; }

    // Step 4 (section 13.10): filled by WithReviewAttach.
    public IReadOnlyList<AttachmentView> Attachments { get; init; } = [];

    public RequiredDocumentsView RequiredDocuments { get; init; } = RequiredDocumentsView.None;

    /// <summary>Every readiness rule passes on the saved draft, so a reopened draft can mark Step 4 as done.</summary>
    public bool ReviewAttachComplete { get; init; }

    public MedicalRequestDraftView WithReviewAttach(ReviewAttachView reviewAttach) => this with
    {
        Attachments = reviewAttach.Attachments,
        RequiredDocuments = reviewAttach.RequiredDocuments,
        ReviewAttachComplete = reviewAttach.ReviewAttachComplete,
    };

    public MedicalRequestDraftView WithClinicSchedule(ClinicScheduleView clinicSchedule) => this with
    {
        Clinic = clinicSchedule.Clinic,
        AppointmentDate = clinicSchedule.AppointmentDate,
        AppointmentStartTime = clinicSchedule.AppointmentStartTime,
        AppointmentTimeZoneId = clinicSchedule.AppointmentTimeZoneId,
        ScheduleWarningsAcknowledged = clinicSchedule.ScheduleWarningsAcknowledged,
        ScheduleWarnings = clinicSchedule.ScheduleWarnings,
        ClinicScheduleComplete = clinicSchedule.ClinicScheduleComplete,
    };

    public MedicalRequestDraftView WithServiceCoverage(ServiceCoverageView serviceCoverage) => this with
    {
        Services = serviceCoverage.Services,
        OtherServiceText = serviceCoverage.OtherServiceText,
        Package = serviceCoverage.Package,
        CoverageType = serviceCoverage.CoverageType,
        CompanySharePercent = serviceCoverage.CompanySharePercent,
        CoverageOverriddenFromPolicy = serviceCoverage.CoverageOverriddenFromPolicy,
        ServiceCoverageComplete = serviceCoverage.ServiceCoverageComplete,
    };
}

/// <summary>
/// Create, change and read medical request drafts (permission medical-requests.create). Implemented by
/// <see cref="MedicalRequestDraftService"/>; the data access is behind <see cref="IMedicalRequestDraftStore"/>.
/// </summary>
public interface IMedicalRequestDrafts
{
    Task<DraftSaveResult> CreateAsync(MedicalRequestDraftInput input, CancellationToken cancellationToken);

    /// <summary>Replaces every Step 1 detail. <see cref="MedicalRequestDraftInput.Version"/> is required.</summary>
    Task<DraftSaveResult> UpdateAsync(int id, MedicalRequestDraftInput input, CancellationToken cancellationToken);

    /// <summary>The draft, or null when it doesn't exist in the client or belongs to another user.</summary>
    Task<MedicalRequestDraftView?> GetAsync(int id, CancellationToken cancellationToken);

    /// <summary>Deletes the user's own draft for good, with its files (section 14.25). A submitted request is never deleted.</summary>
    Task<DraftSaveResult> DiscardAsync(int id, CancellationToken cancellationToken);
}

/// <summary>
/// Data access for drafts, always within the current client and limited to the current user's own drafts.
/// Implemented in Infrastructure (Module 2).
/// </summary>
public interface IMedicalRequestDraftStore
{
    /// <summary>Today in the current client's time zone.</summary>
    Task<DateOnly> GetClientTodayAsync(CancellationToken cancellationToken);

    Task<DraftReferenceFacts> CheckReferencesAsync(ParsedDraft draft, CancellationToken cancellationToken);

    /// <summary>
    /// Saves a new draft. The request number (year of <paramref name="clientToday"/>) is taken in the same
    /// transaction as the insert, so concurrent creates never get the same number.
    /// </summary>
    Task<DraftSaved> CreateAsync(MedicalRequestDraftDetails details, DateOnly clientToday, CancellationToken cancellationToken);

    /// <summary>Saves the details if the draft still has <paramref name="version"/>.</summary>
    Task<DraftUpdateOutcome> UpdateAsync(int id, uint version, MedicalRequestDraftDetails details, DateOnly clientToday, CancellationToken cancellationToken);

    Task<MedicalRequestDraftView?> GetAsync(int id, CancellationToken cancellationToken);

    /// <summary>Deletes the draft and everything that belongs to it, in one transaction. The files are left to the caller.</summary>
    Task<DraftDiscardOutcome> DiscardAsync(int id, CancellationToken cancellationToken);
}

/// <summary>Runs the Step 1 rules, then hands valid drafts to the store.</summary>
public sealed class MedicalRequestDraftService(IMedicalRequestDraftStore store, IFileStorage storage) : IMedicalRequestDrafts
{
    public async Task<DraftSaveResult> CreateAsync(MedicalRequestDraftInput input, CancellationToken cancellationToken)
    {
        var (details, today, errors) = await ValidateAsync(input, requireVersion: false, cancellationToken);
        if (details is null)
        {
            return DraftSaveResult.Invalid(errors);
        }

        return new DraftSaveResult(DraftSaveOutcome.Saved, await store.CreateAsync(details, today, cancellationToken));
    }

    public async Task<DraftSaveResult> UpdateAsync(int id, MedicalRequestDraftInput input, CancellationToken cancellationToken)
    {
        var (details, today, errors) = await ValidateAsync(input, requireVersion: true, cancellationToken);
        if (details is null)
        {
            return DraftSaveResult.Invalid(errors);
        }

        var outcome = await store.UpdateAsync(id, input.Version!.Value, details, today, cancellationToken);
        return new DraftSaveResult(outcome.Outcome, outcome.Saved);
    }

    public Task<MedicalRequestDraftView?> GetAsync(int id, CancellationToken cancellationToken) => store.GetAsync(id, cancellationToken);

    public async Task<DraftSaveResult> DiscardAsync(int id, CancellationToken cancellationToken)
    {
        var discarded = await store.DiscardAsync(id, cancellationToken);

        // Only after the rows are gone for good; a file that can't be deleted is logged with its key.
        foreach (var key in discarded.StorageKeys)
        {
            await storage.TryDeleteAsync(key, CancellationToken.None);
        }

        return new DraftSaveResult(discarded.Outcome);
    }

    private async Task<(MedicalRequestDraftDetails? Details, DateOnly Today, FieldErrors Errors)> ValidateAsync(
        MedicalRequestDraftInput input,
        bool requireVersion,
        CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var today = await store.GetClientTodayAsync(cancellationToken);
        var parsed = MedicalRequestDraftValidator.CheckShape(input, today, requireVersion, errors);
        if (parsed is null)
        {
            return (null, today, errors);
        }

        var facts = await store.CheckReferencesAsync(parsed, cancellationToken);
        return (MedicalRequestDraftValidator.CheckReferences(parsed, facts, errors), today, errors);
    }
}
