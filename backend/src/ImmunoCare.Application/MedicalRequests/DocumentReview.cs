using System.Text.Json.Serialization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// The Documents tab with document verification (medical-request-document-verification.md; contract in
// medical-request-detail.md, section 14): its facts, the review rules, the seven sections and the compliance notes. Pure.

// ---- Facts (as the store reads them) ----

/// <summary>A document of the request, superseded ones included, with its review. Never its storage key.</summary>
/// <param name="Verification">Null for a document that isn't reviewed (later stages).</param>
/// <param name="RejectionReason">The rejection reason's name in the client (its code when the lookup no longer has it).</param>
/// <param name="ReviewText">The verify note or the rejection text.</param>
/// <param name="Version">The attachment's concurrency token.</param>
public sealed record ReviewDocumentData(
    int Id,
    string FileName,
    int DocumentTypeId,
    string DocumentType,
    string ContentType,
    long SizeBytes,
    string Stage,
    DocumentSensitivity Sensitivity,
    int? UploadedBy,
    DateTimeOffset UploadedAt,
    DocumentVerificationStatus? Verification,
    int? ReviewedBy,
    DateTimeOffset? ReviewedAt,
    string? RejectionReasonCode,
    string? RejectionReason,
    string? ReviewText,
    int? ReplacesAttachmentId,
    bool Backfilled,
    uint Version);

/// <summary>A row of the request's requirements snapshot (D1).</summary>
public sealed record RequirementData(
    int Id,
    int DocumentTypeId,
    string DocumentType,
    DocumentSensitivity Sensitivity,
    RequirementLevel Level,
    string? Condition,
    RequirementApplicability Evaluation,
    bool? OverrideApplies,
    string? OverrideReason,
    int? OverrideBy,
    DateTimeOffset? OverrideAt,
    int SortOrder,
    uint Version)
{
    public RequirementApplicability Applicability => OverrideApplies switch
    {
        true => RequirementApplicability.Applies,
        false => RequirementApplicability.DoesNotApply,
        null => Evaluation,
    };

    /// <summary>Required, or Conditional and applying: needed to be complete, and verified to approve (D4).</summary>
    public bool Needed => Level == RequirementLevel.Required
        || (Level == RequirementLevel.Conditional && Applicability == RequirementApplicability.Applies);
}

/// <summary>Everything the tab is built from.</summary>
/// <param name="Shared">The Overview's facts, for the timeline and Next Action (reused unchanged).</param>
/// <param name="ViewerUserId">For the own-upload rule (D3).</param>
/// <param name="VerifierRoles">The client's roles holding verify-documents, for the notes (D6).</param>
/// <param name="History">Superseded documents are listed too ("Show history").</param>
public sealed record DocumentsTabFacts(
    OverviewFacts Shared,
    int ViewerUserId,
    IReadOnlyList<ReviewDocumentData> Documents,
    IReadOnlyList<RequirementData> Requirements,
    IReadOnlyList<string> VerifierRoles,
    bool History);

/// <summary>The Documents tab's reads (Infrastructure), for a request the caller has already opened (decision 8).</summary>
public interface IDocumentsTabStore
{
    /// <summary>The request's requirements snapshot, in display order; empty for a request without one.</summary>
    Task<IReadOnlyList<RequirementData>> RequirementsAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>The request's documents that aren't deleted, every stage, superseded ones included.</summary>
    Task<IReadOnlyList<ReviewDocumentData>> DocumentsAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>The names of the client's roles holding verify-documents (D6's note): Administrator by definition, others once an admin grants it.</summary>
    Task<IReadOnlyList<string>> VerifierRolesAsync(CancellationToken cancellationToken);
}

// ---- The rules ----

/// <summary>Per-row and tab actions (section 14.2).</summary>
public static class DocumentActions
{
    public const string View = "view";
    public const string Download = "download";
    public const string Verify = "verify";
    public const string Reject = "reject";
    public const string Replace = "replace";
    public const string Upload = "upload";
    public const string SetApplicability = "set-applicability";
}

/// <summary>Who may do what to a request's documents, and when (D2 to D5). The one place this is decided.</summary>
public static class DocumentReviewRules
{
    /// <summary>D3: review, replace and upload-missing are open from Pending Approval until check-in.</summary>
    public static bool ReviewOpen(MedicalRequestStage stage) =>
        stage is MedicalRequestStage.PendingApproval or MedicalRequestStage.Approved or MedicalRequestStage.Scheduled;

    /// <summary>The documents another one replaces (D5).</summary>
    public static HashSet<int> Superseded(IEnumerable<ReviewDocumentData> documents) =>
        documents.Where(d => d.ReplacesAttachmentId is not null).Select(d => d.ReplacesAttachmentId!.Value).ToHashSet();

    /// <summary>D3: verify or reject: open, the permission, pending review, current, and not the viewer's own upload.</summary>
    public static bool CanReview(ReviewDocumentData document, bool superseded, RequestViewerContext viewer, int viewerUserId, MedicalRequestStage stage) =>
        ReviewOpen(stage)
        && viewer.CanVerifyDocuments
        && !superseded
        && document.Verification == DocumentVerificationStatus.PendingReview
        && document.UploadedBy != viewerUserId;

    /// <summary>D5: replace a current reviewable document that is Pending Review or Rejected.</summary>
    public static bool CanReplace(ReviewDocumentData document, bool superseded, RequestViewerContext viewer, MedicalRequestStage stage) =>
        ReviewOpen(stage)
        && viewer.CanUploadDocuments
        && !superseded
        && document.Verification is DocumentVerificationStatus.PendingReview or DocumentVerificationStatus.Rejected;

    /// <summary>D1: a reviewer overrides whether a Conditional requirement applies.</summary>
    public static bool CanSetApplicability(RequirementData requirement, RequestViewerContext viewer, MedicalRequestStage stage) =>
        ReviewOpen(stage) && viewer.CanVerifyDocuments && requirement.Level == RequirementLevel.Conditional;

    /// <summary>The current documents of a type that count toward it: not superseded, not rejected (D5).</summary>
    public static IEnumerable<ReviewDocumentData> Counting(IReadOnlyList<ReviewDocumentData> documents, HashSet<int> superseded, int documentTypeId) =>
        documents.Where(d => d.DocumentTypeId == documentTypeId && !superseded.Contains(d.Id) && d.Verification != DocumentVerificationStatus.Rejected);

    public static bool Met(RequirementData requirement, IReadOnlyList<ReviewDocumentData> documents, HashSet<int> superseded) =>
        Counting(documents, superseded, requirement.DocumentTypeId).Any();

    /// <summary>
    /// D4: the needed requirements without a Verified current document, with why: <c>missing</c>, <c>pending-review</c>
    /// or <c>rejected</c>. To Be Confirmed requirements aren't needed, so never listed.
    /// </summary>
    public static IReadOnlyList<UnverifiedRequirement> Unverified(IReadOnlyList<RequirementData> requirements, IReadOnlyList<ReviewDocumentData> documents)
    {
        var superseded = Superseded(documents);
        var current = documents.Where(d => !superseded.Contains(d.Id)).ToList();
        return requirements
            .Where(r => r.Needed)
            .OrderBy(r => r.SortOrder)
            .Select(r =>
            {
                var ofType = current.Where(d => d.DocumentTypeId == r.DocumentTypeId).ToList();
                return ofType.Any(d => d.Verification == DocumentVerificationStatus.Verified)
                    ? null
                    : new UnverifiedRequirement(
                        r.DocumentType,
                        ofType.Any(d => d.Verification == DocumentVerificationStatus.PendingReview) ? UnverifiedStates.PendingReview
                        : ofType.Any(d => d.Verification == DocumentVerificationStatus.Rejected) ? UnverifiedStates.Rejected
                        : UnverifiedStates.Missing);
            })
            .OfType<UnverifiedRequirement>()
            .ToList();
    }
}

public static class UnverifiedStates
{
    public const string Missing = "missing";
    public const string PendingReview = "pending-review";
    public const string Rejected = "rejected";
}

/// <summary>A needed requirement that blocks approval (D4).</summary>
public sealed record UnverifiedRequirement(string DocumentType, string State);

// ---- The view (section 14.2) ----

public static class DocumentsTabSectionTypes
{
    public const string RequiredDocumentsChecklist = "requiredDocumentsChecklist";
    public const string UploadedDocuments = "uploadedDocuments";
    public const string DocumentVerification = "documentVerification";
    public const string MissingPendingDocuments = "missingPendingDocuments";
    public const string ComplianceNotes = "complianceNotes";
    public const string WorkflowTimeline = "workflowTimeline";
    public const string NextAction = "nextAction";

    /// <summary>The one layout, <c>default</c>, for every status: these, in order.</summary>
    public static readonly IReadOnlyList<string> Default =
        [RequiredDocumentsChecklist, UploadedDocuments, DocumentVerification, MissingPendingDocuments, ComplianceNotes, WorkflowTimeline, NextAction];
}

/// <summary>A section: its data, or <paramref name="Error"/> true when it couldn't be built (the others still are).</summary>
public sealed record DocumentsTabSection(
    string Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object? Data,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Error = false);

/// <param name="CrewMemberId">For the access log only; not sent.</param>
/// <param name="ClinicalAttachmentIds">Readable clinical documents in the answer, in id order: the API logs the listing (D7). Not sent.</param>
public sealed record DocumentsTabSectionsView(
    string Layout,
    IReadOnlyList<string> AllowedActions,
    IReadOnlyList<DocumentsTabSection> Sections,
    [property: JsonIgnore] int CrewMemberId,
    [property: JsonIgnore] IReadOnlyList<int> ClinicalAttachmentIds);

public sealed record RequirementOverrideView(bool Applies, string Reason, string? By, DateTimeOffset? At);

/// <param name="Applicability"><c>Applies</c>, <c>DoesNotApply</c> or <c>ToBeConfirmed</c>.</param>
/// <param name="ConditionNote">The condition's text key, for Conditional requirements.</param>
public sealed record RequirementRowView(
    int Id,
    int DocumentTypeId,
    string DocumentType,
    [property: JsonConverter(typeof(JsonStringEnumConverter<RequirementLevel>))] RequirementLevel Level,
    string Applicability,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ConditionNote,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RequirementOverrideView? Override,
    bool Met,
    uint Version,
    IReadOnlyList<string> AllowedActions);

public sealed record RequiredDocumentsChecklistSection(string Purpose, IReadOnlyList<RequirementRowView> Requirements);

/// <summary>The uploads table's badge (D2).</summary>
public static class DocumentBadges
{
    public const string PendingReview = "pending-review";
    public const string Verified = "verified";
    public const string Rejected = "rejected";
    public const string Superseded = "superseded";
    public const string Uploaded = "uploaded";
}

/// <param name="DocumentStatus"><c>Current</c> or <c>Superseded</c>.</param>
/// <param name="Verification">Null for a document that isn't reviewed.</param>
/// <param name="Final">A release document (R12, F4), as on the Overview.</param>
public sealed record UploadedDocumentView(
    int Id,
    string FileName,
    string DocumentType,
    string ContentType,
    long SizeBytes,
    string Stage,
    string? UploadedBy,
    DateTimeOffset UploadedAt,
    string DocumentStatus,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DocumentVerificationStatus>))] DocumentVerificationStatus? Verification,
    string Badge,
    bool Final,
    int? ReplacesId,
    uint Version,
    IReadOnlyList<string> AllowedActions);

/// <param name="SupersededCount">Superseded documents the viewer may see, shown or not.</param>
public sealed record UploadedDocumentsSection(IReadOnlyList<UploadedDocumentView> Documents, bool History, int SupersededCount);

public sealed record VerificationRowView(
    int AttachmentId,
    string DocumentType,
    string FileName,
    [property: JsonConverter(typeof(JsonStringEnumConverter<DocumentVerificationStatus>))] DocumentVerificationStatus Status,
    string? ReviewedBy,
    DateTimeOffset? ReviewedAt,
    bool Backfilled);

public sealed record DocumentVerificationSection(IReadOnlyList<VerificationRowView> Rows);

public static class MissingPendingKinds
{
    public const string Missing = "Missing";
    public const string ToBeConfirmed = "ToBeConfirmed";
    public const string PendingReview = "PendingReview";
    public const string Rejected = "Rejected";
}

/// <summary>A remark as a text key under <c>documents.remarks.*</c> and its parameters.</summary>
public sealed record TextKeyView(string Key, IReadOnlyDictionary<string, object>? Params = null);

/// <param name="Resolve">The action that resolves it when the viewer may take it: <c>upload</c>, <c>set-applicability</c>, <c>review</c> or <c>replace</c>.</param>
public sealed record MissingPendingRowView(
    string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? RequirementId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? AttachmentId,
    int DocumentTypeId,
    string DocumentType,
    TextKeyView? Remark,
    string? Resolve);

public sealed record MissingPendingDocumentsSection(IReadOnlyList<MissingPendingRowView> Rows);

public sealed record ComplianceNotesSection(IReadOnlyList<TextKeyView> Notes);

public sealed record WorkflowTimelineSection(IReadOnlyList<OverviewTimelineItem> Timeline);

/// <summary>Builds the Documents tab's sections (section 14.1). Each section is built on its own.</summary>
public static class DocumentsTabBuilder
{
    public const string DefaultLayout = "default";

    /// <summary>The users the tab names: uploaders, reviewers and whoever overrode a requirement.</summary>
    public static IEnumerable<int> NamedUsers(IReadOnlyList<ReviewDocumentData> documents, IReadOnlyList<RequirementData> requirements) =>
        documents.SelectMany(d => new[] { d.UploadedBy, d.ReviewedBy })
            .Concat(requirements.Select(r => r.OverrideBy))
            .OfType<int>();

    public static DocumentsTabSectionsView Build(DocumentsTabFacts facts)
    {
        var context = new Context(facts);
        var sections = DocumentsTabSectionTypes.Default.Select(type => Section(type, () => type switch
        {
            DocumentsTabSectionTypes.RequiredDocumentsChecklist => Checklist(context),
            DocumentsTabSectionTypes.UploadedDocuments => Uploaded(context),
            DocumentsTabSectionTypes.DocumentVerification => Verification(context),
            DocumentsTabSectionTypes.MissingPendingDocuments => MissingPending(context),
            DocumentsTabSectionTypes.ComplianceNotes => new ComplianceNotesSection(ComplianceNotes.Build(context.NotesFacts())),
            DocumentsTabSectionTypes.WorkflowTimeline => new WorkflowTimelineSection(RequestDetailBuilder.Timeline(facts.Shared.Data, facts.Shared.UserNames)),
            DocumentsTabSectionTypes.NextAction => OverviewBuilder.NextAction(facts.Shared),
            _ => throw new InvalidOperationException($"Unknown section {type}."),
        })).ToList();

        IReadOnlyList<string> tabActions = context.CanUploadNow ? [DocumentActions.Upload] : [];
        var clinical = context.Visible
            .Where(d => d.Sensitivity != DocumentSensitivity.Standard && (facts.History || !context.SupersededIds.Contains(d.Id)))
            .Select(d => d.Id)
            .Order()
            .ToList();
        return new DocumentsTabSectionsView(DefaultLayout, tabActions, sections, facts.Shared.Data.Crew.Id, clinical);
    }

    /// <summary>A section that throws is sent as an error; the others are unaffected.</summary>
    public static DocumentsTabSection Section(string type, Func<object> build)
    {
        try
        {
            return new DocumentsTabSection(type, build());
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return new DocumentsTabSection(type, null, Error: true);
        }
    }

    private static RequiredDocumentsChecklistSection Checklist(Context c) => new(
        c.Data.Purpose.Name,
        c.Facts.Requirements.OrderBy(r => r.SortOrder).ThenBy(r => r.Id).Select(r =>
        {
            var actions = new List<string>();
            if (DocumentReviewRules.CanSetApplicability(r, c.Viewer, c.Stage))
            {
                actions.Add(DocumentActions.SetApplicability);
            }

            var met = DocumentReviewRules.Met(r, c.Facts.Documents, c.SupersededIds);
            if (!met && c.CanUploadRequirement)
            {
                actions.Add(DocumentActions.Upload);
            }

            return new RequirementRowView(
                r.Id, r.DocumentTypeId, r.DocumentType, r.Level, ApplicabilityText(r.Applicability),
                r.Level == RequirementLevel.Conditional ? ConditionRule.Parse(r.Condition)?.Note ?? ConditionNotes.Unknown : null,
                r.OverrideApplies is { } applies ? new RequirementOverrideView(applies, r.OverrideReason ?? "", c.Name(r.OverrideBy), r.OverrideAt) : null,
                met, r.Version, actions);
        }).ToList());

    private static UploadedDocumentsSection Uploaded(Context c)
    {
        var supersededVisible = c.Visible.Count(d => c.SupersededIds.Contains(d.Id));
        var rows = c.Visible
            .Where(d => c.Facts.History || !c.SupersededIds.Contains(d.Id))
            .OrderBy(d => StageOrder(d.Stage)).ThenBy(d => d.UploadedAt).ThenBy(d => d.Id)
            .Select(d =>
            {
                var superseded = c.SupersededIds.Contains(d.Id);
                var actions = new List<string> { DocumentActions.View, DocumentActions.Download };
                if (DocumentReviewRules.CanReview(d, superseded, c.Viewer, c.Facts.ViewerUserId, c.Stage))
                {
                    actions.Add(DocumentActions.Verify);
                    actions.Add(DocumentActions.Reject);
                }

                if (DocumentReviewRules.CanReplace(d, superseded, c.Viewer, c.Stage))
                {
                    actions.Add(DocumentActions.Replace);
                }

                return new UploadedDocumentView(
                    d.Id, d.FileName, d.DocumentType, d.ContentType, d.SizeBytes, d.Stage, c.Name(d.UploadedBy), d.UploadedAt,
                    superseded ? "Superseded" : "Current", d.Verification, Badge(d, superseded),
                    FinalDocuments.IsFinal(c.FinalIds.Contains(d.Id), d.Stage), d.ReplacesAttachmentId, d.Version, actions);
            })
            .ToList();
        return new UploadedDocumentsSection(rows, c.Facts.History, supersededVisible);
    }

    private static DocumentVerificationSection Verification(Context c) => new(c.Visible
        .Where(d => d.Verification is not null && !c.SupersededIds.Contains(d.Id))
        .OrderBy(d => d.UploadedAt).ThenBy(d => d.Id)
        .Select(d => new VerificationRowView(d.Id, d.DocumentType, d.FileName, d.Verification!.Value, c.Name(d.ReviewedBy), d.ReviewedAt, d.Backfilled))
        .ToList());

    private static MissingPendingDocumentsSection MissingPending(Context c)
    {
        var rows = new List<MissingPendingRowView>();
        var current = c.Facts.Documents.Where(d => !c.SupersededIds.Contains(d.Id)).ToList();
        foreach (var r in c.Facts.Requirements.OrderBy(r => r.SortOrder).ThenBy(r => r.Id))
        {
            if (DocumentReviewRules.Met(r, c.Facts.Documents, c.SupersededIds)
                || current.Any(d => d.DocumentTypeId == r.DocumentTypeId && d.Verification == DocumentVerificationStatus.Rejected))
            {
                // Met, or its rejected document gets its own row below.
                continue;
            }

            if (r.Needed)
            {
                var remark = r.Level == RequirementLevel.Conditional
                    ? new TextKeyView(RemarkKeys.Condition, Params(("condition", ConditionRule.Parse(r.Condition)?.Note ?? ConditionNotes.Unknown)))
                    : new TextKeyView(RemarkKeys.Required);
                rows.Add(new MissingPendingRowView(
                    MissingPendingKinds.Missing, r.Id, null, r.DocumentTypeId, r.DocumentType, remark, c.CanUploadRequirement ? DocumentActions.Upload : null));
            }
            else if (r.Level == RequirementLevel.Conditional && r.Applicability == RequirementApplicability.Unknown)
            {
                rows.Add(new MissingPendingRowView(
                    MissingPendingKinds.ToBeConfirmed, r.Id, null, r.DocumentTypeId, r.DocumentType,
                    new TextKeyView(RemarkKeys.Condition, Params(("condition", ConditionRule.Parse(r.Condition)?.Note ?? ConditionNotes.Unknown))),
                    DocumentReviewRules.CanSetApplicability(r, c.Viewer, c.Stage) ? DocumentActions.SetApplicability : null));
            }
        }

        foreach (var d in c.Visible.Where(d => !c.SupersededIds.Contains(d.Id)).OrderBy(d => d.UploadedAt).ThenBy(d => d.Id))
        {
            if (d.Verification == DocumentVerificationStatus.PendingReview)
            {
                rows.Add(new MissingPendingRowView(
                    MissingPendingKinds.PendingReview, null, d.Id, d.DocumentTypeId, d.DocumentType, null,
                    DocumentReviewRules.CanReview(d, false, c.Viewer, c.Facts.ViewerUserId, c.Stage) ? "review" : null));
            }
            else if (d.Verification == DocumentVerificationStatus.Rejected)
            {
                rows.Add(new MissingPendingRowView(
                    MissingPendingKinds.Rejected, null, d.Id, d.DocumentTypeId, d.DocumentType,
                    new TextKeyView(RemarkKeys.Rejected, Params(("reason", d.RejectionReason ?? d.RejectionReasonCode ?? ""), ("text", d.ReviewText ?? ""))),
                    DocumentReviewRules.CanReplace(d, false, c.Viewer, c.Stage) ? DocumentActions.Replace : null));
            }
        }

        return new MissingPendingDocumentsSection(rows);
    }

    internal static string Badge(ReviewDocumentData d, bool superseded) => superseded
        ? DocumentBadges.Superseded
        : d.Verification switch
        {
            DocumentVerificationStatus.PendingReview => DocumentBadges.PendingReview,
            DocumentVerificationStatus.Verified => DocumentBadges.Verified,
            DocumentVerificationStatus.Rejected => DocumentBadges.Rejected,
            _ => DocumentBadges.Uploaded,
        };

    public static string ApplicabilityText(RequirementApplicability applicability) => applicability switch
    {
        RequirementApplicability.Applies => "Applies",
        RequirementApplicability.DoesNotApply => "DoesNotApply",
        _ => "ToBeConfirmed",
    };

    private static IReadOnlyDictionary<string, object> Params(params (string Key, object Value)[] values) =>
        values.ToDictionary(v => v.Key, v => v.Value);

    internal static int StageOrder(string stage)
    {
        for (var i = 0; i < DocumentStage.All.Count; i++)
        {
            if (DocumentStage.All[i] == stage)
            {
                return i;
            }
        }

        return int.MaxValue;
    }

    /// <summary>What every section works from, worked out once.</summary>
    private sealed class Context(DocumentsTabFacts facts)
    {
        public DocumentsTabFacts Facts { get; } = facts;

        public RequestDetailData Data => Facts.Shared.Data;

        public RequestViewerContext Viewer => Facts.Shared.Viewer;

        public MedicalRequestStage Stage => Data.Stage;

        public HashSet<int> SupersededIds { get; } = DocumentReviewRules.Superseded(facts.Documents);

        public IReadOnlyCollection<int> FinalIds { get; } = facts.Shared.Data.Results?.FinalDocumentIds ?? [];

        /// <summary>D7: the documents the viewer may see at all; clinical and clearance ones without access are left out.</summary>
        public IReadOnlyList<ReviewDocumentData> Visible { get; } =
            facts.Documents.Where(d => ClinicalAccess.CanRead(d.Sensitivity, facts.Shared.Viewer)).ToList();

        /// <summary>D3: upload a missing requirement (or a replacement) as a request-creation document, while review is open.</summary>
        public bool CanUploadRequirement { get; } = facts.Shared.Viewer.CanUploadDocuments && DocumentReviewRules.ReviewOpen(facts.Shared.Data.Stage);

        /// <summary>The tab's Upload: a requirement upload, or a stage upload exactly as the frame offers it.</summary>
        public bool CanUploadNow => CanUploadRequirement || (Viewer.CanUploadDocuments && StageUploadOpen(Facts.Shared));

        private static bool StageUploadOpen(OverviewFacts shared)
        {
            var scheduling = RequestDetailBuilder.Scheduling(shared.Data, shared.Now, shared.MaxReschedules);
            return StageDocumentService.StageOf(shared.Data.Stage, scheduling.Confirmed, scheduling.CheckedIn, scheduling.HasResults) is not null;
        }

        public string? Name(int? userId) => userId is { } id && Facts.Shared.UserNames.TryGetValue(id, out var name) ? name : null;

        public ComplianceNoteFacts NotesFacts()
        {
            var needed = Facts.Requirements.Where(r => r.Needed).ToList();
            var current = Facts.Documents.Where(d => !SupersededIds.Contains(d.Id)).ToList();
            return new ComplianceNoteFacts(
                Data.Purpose.Name,
                needed.Where(r => !DocumentReviewRules.Met(r, Facts.Documents, SupersededIds)).Select(r => r.DocumentType).ToList(),
                needed.Count,
                needed.Count(r => current.Any(d => d.DocumentTypeId == r.DocumentTypeId && d.Verification == DocumentVerificationStatus.Verified)),
                current.Count(d => d.Verification == DocumentVerificationStatus.PendingReview),
                current.Count(d => d.Verification == DocumentVerificationStatus.Rejected),
                Facts.Requirements
                    .Where(r => r.Level == RequirementLevel.Conditional && r.Applicability != RequirementApplicability.Applies)
                    .OrderBy(r => r.SortOrder)
                    .Select(r => (r.DocumentType, ConditionRule.Parse(r.Condition)?.Note ?? ConditionNotes.Unknown))
                    .ToList(),
                Facts.Requirements.Count(r => r.Level == RequirementLevel.Conditional && r.Applicability == RequirementApplicability.Unknown),
                Facts.VerifierRoles);
        }
    }
}

/// <summary>Remark keys under <c>documents.remarks.*</c>.</summary>
public static class RemarkKeys
{
    public const string Required = "required";
    public const string Condition = "condition";
    public const string Rejected = "rejected";
}

/// <summary>Condition note keys under <c>documents.conditions.*</c>; <see cref="Unknown"/> when a rule has none.</summary>
public static class ConditionNotes
{
    public const string FlagState = "flag-state";
    public const string Unknown = "unspecified";
}

// ---- The compliance notes (D6) ----

/// <param name="Missing">Needed requirements with no counting document, by type name.</param>
/// <param name="ConditionalNotApplying">Conditional requirements that don't apply or are To Be Confirmed: type and condition note.</param>
public sealed record ComplianceNoteFacts(
    string Purpose,
    IReadOnlyList<string> Missing,
    int NeededCount,
    int NeededVerified,
    int PendingReview,
    int Rejected,
    IReadOnlyList<(string DocumentType, string Condition)> ConditionalNotApplying,
    int ToBeConfirmed,
    IReadOnlyList<string> VerifierRoles);

/// <summary>Note keys under <c>documents.notes.*</c>.</summary>
public static class ComplianceNoteKeys
{
    public const string AllRequiredSubmitted = "allRequiredSubmitted";
    public const string Missing = "missing";
    public const string PendingVerification = "pendingVerification";
    public const string RejectedReplace = "rejectedReplace";
    public const string AllVerified = "allVerified";
    public const string ConditionalExplain = "conditionalExplain";
    public const string ToBeConfirmed = "toBeConfirmed";
}

/// <summary>The notes, in the order of D6, built only from the data.</summary>
public static class ComplianceNotes
{
    public static IReadOnlyList<TextKeyView> Build(ComplianceNoteFacts f)
    {
        var notes = new List<TextKeyView>();
        if (f.Missing.Count == 0)
        {
            notes.Add(new TextKeyView(ComplianceNoteKeys.AllRequiredSubmitted, new Dictionary<string, object> { ["purpose"] = f.Purpose }));
        }
        else
        {
            notes.Add(new TextKeyView(
                ComplianceNoteKeys.Missing, new Dictionary<string, object> { ["count"] = f.Missing.Count, ["names"] = string.Join(", ", f.Missing) }));
        }

        if (f.PendingReview > 0)
        {
            // An empty roles list: the browser says "an authorized reviewer".
            notes.Add(new TextKeyView(
                ComplianceNoteKeys.PendingVerification,
                new Dictionary<string, object> { ["count"] = f.PendingReview, ["roles"] = string.Join(", ", f.VerifierRoles) }));
        }

        if (f.Rejected > 0)
        {
            notes.Add(new TextKeyView(ComplianceNoteKeys.RejectedReplace, new Dictionary<string, object> { ["count"] = f.Rejected }));
        }

        if (f.NeededCount > 0 && f.NeededVerified == f.NeededCount && f.PendingReview == 0)
        {
            notes.Add(new TextKeyView(ComplianceNoteKeys.AllVerified));
        }

        notes.AddRange(f.ConditionalNotApplying.Select(c => new TextKeyView(
            ComplianceNoteKeys.ConditionalExplain, new Dictionary<string, object> { ["name"] = c.DocumentType, ["condition"] = c.Condition })));

        if (f.ToBeConfirmed > 0)
        {
            notes.Add(new TextKeyView(ComplianceNoteKeys.ToBeConfirmed, new Dictionary<string, object> { ["count"] = f.ToBeConfirmed }));
        }

        return notes;
    }
}
