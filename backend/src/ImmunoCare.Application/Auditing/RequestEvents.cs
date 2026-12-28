using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using ImmunoCare.Domain.Auditing;

namespace ImmunoCare.Application.Auditing;

// The request activity journal's catalog and its safe renderer (medical-request-audit-communication.md, A2).

/// <summary>
/// Action codes of the request journal (A2). Stored in the database: never rename one, add a new code instead. The
/// browser's text keys are <c>medicalRequests.detail.audit.events.{code}</c>.
/// </summary>
public static class RequestEventCodes
{
    public const string RequestSubmitted = "request.submitted";
    public const string RequestEdited = "request.edited";
    public const string RequestCancelled = "request.cancelled";
    public const string RequestFinalized = "request.finalized";
    public const string ApprovalApproved = "approval.approved";
    public const string ApprovalRejected = "approval.rejected";
    public const string ScheduleConfirmed = "schedule.confirmed";
    public const string ScheduleRescheduled = "schedule.rescheduled";
    public const string ExaminationCheckedIn = "examination.checked-in";
    public const string ExaminationProgress = "examination.progress";
    public const string ResultsRecorded = "results.recorded";
    public const string ResultsCorrected = "results.corrected";
    public const string DocumentUploaded = "document.uploaded";
    public const string DocumentVerified = "document.verified";
    public const string DocumentRejected = "document.rejected";
    public const string DocumentReplaced = "document.replaced";
    public const string DocumentApplicabilitySet = "document.applicability-set";
    public const string CostEstimated = "cost.estimated";
    public const string AccessRequestViewed = "access.request-viewed";
    public const string AccessDocumentViewed = "access.document-viewed";
    public const string AccessDocumentDownloaded = "access.document-downloaded";
    public const string AccessClinicalDocumentsListed = "access.clinical-documents-listed";
    public const string AccessResultsRead = "access.results-read";
    public const string AccessCostViewed = "access.cost-viewed";
    public const string AccessAuditViewed = "access.audit-viewed";
    public const string AccessAccessLogViewed = "access.access-log-viewed";
    public const string AccessRefused = "access.refused";

    // Notes & Communication (B1): never the body or note text, only codes and counts.
    public const string ThreadCreated = "communication.thread-created";
    public const string ThreadUpdated = "communication.thread-updated";
    public const string ThreadRead = "communication.thread-read";
    public const string MessagePosted = "communication.message-posted";
    public const string MessageRecorded = "communication.message-recorded";
    public const string MessageEdited = "communication.message-edited";
    public const string MessageRetracted = "communication.message-retracted";
    public const string NoteItemCreated = "communication.note-item-created";
    public const string NoteItemUpdated = "communication.note-item-updated";
    public const string CrewUpdateSent = "communication.crew-update-sent";
    public const string ApproverNotified = "communication.approver-notified";
    public const string TeamBroadcast = "communication.team-broadcast";

    // Request actions (medical-request-actions.md, Part 2): ids, kinds, levels and codes, never a reason or a note.
    public const string ChangeRequestSubmitted = "change-request.submitted";
    public const string ChangeRequestWithdrawn = "change-request.withdrawn";
    public const string ChangeRequestStepApproved = "change-request.step-approved";
    public const string ChangeRequestStepRejected = "change-request.step-rejected";
    public const string ChangeRequestStepAcknowledged = "change-request.step-acknowledged";
    public const string ChangeRequestApplied = "change-request.applied";
    public const string EscalationOpened = "escalation.opened";
    public const string EscalationAcknowledged = "escalation.acknowledged";
    public const string EscalationNoteAdded = "escalation.note-added";
    public const string EscalationEscalatedFurther = "escalation.escalated-further";
    public const string EscalationResolved = "escalation.resolved";
    public const string EscalationWithdrawn = "escalation.withdrawn";
    public const string EscalationClosed = "escalation.closed";
    public const string RequestReopened = "request.reopened";

    // Team Requests (medical-request-tracking.md): never the note, the people or the other request's number.
    public const string AssignmentChanged = "assignment.changed";
    public const string CrewReminderSent = "reminder.crew-sent";
    public const string LinkCreated = "link.created";
    public const string LinkRemoved = "link.removed";

    // Clarifications (medical-request-actions.md, Part 3): never the question, the answer or the people.
    public const string ClarificationRequested = "clarification.requested";
    public const string ClarificationAnswered = "clarification.answered";
    public const string ClarificationWithdrawn = "clarification.withdrawn";
    public const string ClarificationClosed = "clarification.closed";
}

/// <summary>The journal's parameter names (A2). Values are ids, codes, dates (<c>yyyy-MM-dd</c>), times (<c>HH:mm</c>) and counts only.</summary>
public static class EventParams
{
    public const string Number = "number";
    public const string Fields = "fields";
    public const string ReasonCode = "reasonCode";
    public const string Clearance = "clearance";
    public const string Disposition = "disposition";
    public const string ClinicId = "clinicId";
    public const string FromClinicId = "fromClinicId";
    public const string ToClinicId = "toClinicId";
    public const string Date = "date";
    public const string Time = "time";
    public const string FromDate = "fromDate";
    public const string ToDate = "toDate";
    public const string ToTime = "toTime";
    public const string Done = "done";
    public const string Total = "total";
    public const string Changed = "changed";
    public const string Waived = "waived";
    public const string WaiveReasonCodes = "waiveReasonCodes";
    public const string DocumentTypeId = "documentTypeId";
    public const string AttachmentId = "attachmentId";
    public const string NewAttachmentId = "newAttachmentId";
    public const string RequirementId = "requirementId";
    public const string Stage = "stage";
    public const string Applies = "applies";

    /// <summary>
    /// On Clinical document events: <c>clearance</c> when the document is a clearance certificate (readable with
    /// view-clearance), absent for clinical documents (view-clinical-documents only).
    /// </summary>
    public const string Restricted = "restricted";

    public const string Reason = "reason";
    public const string Amount = "amount";
    public const string Currency = "currency";
    public const string Part = "part";
    public const string Count = "count";
    public const string Command = "command";
    public const string Code = "code";
    public const string HasReason = "hasReason";
    public const string Audience = "audience";
    public const string ThreadSensitivity = "sensitivity";
    public const string Change = "change";
    public const string Kind = "kind";
    public const string Attachments = "attachments";
    public const string Mentions = "mentions";
    public const string Recipients = "recipients";
    public const string MessageSource = "source";

    /// <summary>The thread of a communication row: for the store (a read is journalled once per visit), never shown.</summary>
    public const string ThreadId = "threadId";

    /// <summary>A change request's id (internal: never shown).</summary>
    public const string ChangeRequestId = "changeRequestId";

    /// <summary>Which question about the request it is, from 1.</summary>
    public const string Round = "round";

    /// <summary>An approval step's or escalation's level.</summary>
    public const string Level = "level";

    /// <summary>The value of <see cref="Restricted"/> for clearance documents.</summary>
    public const string RestrictedToClearance = "clearance";
}

/// <summary>Which list a reason code belongs to, for its label.</summary>
public enum ReasonList
{
    Cancel,
    Reschedule,
    Waive,
    DocumentRejection,
    ResultCorrection,
}

/// <summary>What a row counts as on the access log rail (A5, section 18.4).</summary>
public enum AccessAction
{
    View,
    Download,
    Create,
    Edit,
    Approve,
    Update,
}

/// <param name="Code">One of <see cref="RequestEventCodes"/>.</param>
/// <param name="Sensitivity">The default; document events take the document's sensitivity instead.</param>
/// <param name="Label">The English label: the server's copy for search (A6). The browser shows its own text.</param>
/// <param name="Reasons">The list <see cref="EventParams.ReasonCode"/> belongs to, if the event has one.</param>
/// <param name="OutcomeLevel">
/// For Clinical rows: true when the outcome is enough to read them (view-clearance or view-clinical-documents, as R3);
/// false when they need view-clinical-documents.
/// </param>
public sealed record RequestEventDefinition(
    string Code,
    RequestEventCategory Category,
    EventSensitivity Sensitivity,
    string Label,
    AccessAction Action,
    ReasonList? Reasons = null,
    bool OutcomeLevel = false);

/// <summary>Every journal event, with its category, sensitivity and label (A2).</summary>
public static class RequestEventCatalog
{
    public static readonly IReadOnlyList<RequestEventDefinition> All =
    [
        new(RequestEventCodes.RequestSubmitted, RequestEventCategory.Request, EventSensitivity.Standard, "Request submitted", AccessAction.Create),
        new(RequestEventCodes.RequestEdited, RequestEventCategory.Request, EventSensitivity.Standard, "Request details updated", AccessAction.Edit),
        new(RequestEventCodes.RequestCancelled, RequestEventCategory.Request, EventSensitivity.Standard, "Request cancelled", AccessAction.Update, ReasonList.Cancel),
        new(RequestEventCodes.RequestFinalized, RequestEventCategory.Request, EventSensitivity.Clinical, "Request finalized", AccessAction.Update, OutcomeLevel: true),
        new(RequestEventCodes.ApprovalApproved, RequestEventCategory.Approval, EventSensitivity.Standard, "Request approved", AccessAction.Approve),
        new(RequestEventCodes.ApprovalRejected, RequestEventCategory.Approval, EventSensitivity.Standard, "Request rejected", AccessAction.Approve),
        new(RequestEventCodes.ScheduleConfirmed, RequestEventCategory.Scheduling, EventSensitivity.Standard, "Schedule confirmed", AccessAction.Update),
        new(RequestEventCodes.ScheduleRescheduled, RequestEventCategory.Scheduling, EventSensitivity.Standard, "Appointment rescheduled", AccessAction.Update, ReasonList.Reschedule),
        new(RequestEventCodes.ExaminationCheckedIn, RequestEventCategory.Examination, EventSensitivity.Standard, "Crew checked in", AccessAction.Update),
        new(RequestEventCodes.ExaminationProgress, RequestEventCategory.Examination, EventSensitivity.Standard, "Examination progress updated", AccessAction.Update),
        new(RequestEventCodes.ResultsRecorded, RequestEventCategory.Results, EventSensitivity.Clinical, "Results recorded", AccessAction.Update, OutcomeLevel: true),
        new(RequestEventCodes.ResultsCorrected, RequestEventCategory.Results, EventSensitivity.Clinical, "Results corrected", AccessAction.Edit, ReasonList.ResultCorrection, OutcomeLevel: true),
        new(RequestEventCodes.DocumentUploaded, RequestEventCategory.Documents, EventSensitivity.Standard, "Document uploaded", AccessAction.Create),
        new(RequestEventCodes.DocumentVerified, RequestEventCategory.Documents, EventSensitivity.Standard, "Document verified", AccessAction.Approve),
        new(RequestEventCodes.DocumentRejected, RequestEventCategory.Documents, EventSensitivity.Standard, "Document rejected", AccessAction.Approve, ReasonList.DocumentRejection),
        new(RequestEventCodes.DocumentReplaced, RequestEventCategory.Documents, EventSensitivity.Standard, "Document replaced", AccessAction.Create),
        new(RequestEventCodes.DocumentApplicabilitySet, RequestEventCategory.Documents, EventSensitivity.Standard, "Document requirement updated", AccessAction.Update),
        new(RequestEventCodes.CostEstimated, RequestEventCategory.Cost, EventSensitivity.Financial, "Cost estimate updated", AccessAction.Update),
        new(RequestEventCodes.AccessRequestViewed, RequestEventCategory.Access, EventSensitivity.Standard, "Request viewed", AccessAction.View),
        new(RequestEventCodes.AccessDocumentViewed, RequestEventCategory.Access, EventSensitivity.Standard, "Document viewed", AccessAction.View),
        new(RequestEventCodes.AccessDocumentDownloaded, RequestEventCategory.Access, EventSensitivity.Standard, "Document downloaded", AccessAction.Download),
        new(RequestEventCodes.AccessClinicalDocumentsListed, RequestEventCategory.Access, EventSensitivity.Clinical, "Clinical documents listed", AccessAction.View),
        new(RequestEventCodes.AccessResultsRead, RequestEventCategory.Access, EventSensitivity.Clinical, "Results viewed", AccessAction.View),
        new(RequestEventCodes.AccessCostViewed, RequestEventCategory.Access, EventSensitivity.Financial, "Costs viewed", AccessAction.View),
        new(RequestEventCodes.AccessAuditViewed, RequestEventCategory.Access, EventSensitivity.Standard, "Audit trail viewed", AccessAction.View),
        new(RequestEventCodes.AccessAccessLogViewed, RequestEventCategory.Access, EventSensitivity.Standard, "Access log viewed", AccessAction.View),
        new(RequestEventCodes.AccessRefused, RequestEventCategory.Access, EventSensitivity.Standard, "Action refused", AccessAction.Update),
        // Communication rows take their thread's sensitivity (B3): a Clinical thread's rows are Clinical (generic text).
        new(RequestEventCodes.ThreadCreated, RequestEventCategory.Communication, EventSensitivity.Standard, "Thread started", AccessAction.Create),
        new(RequestEventCodes.ThreadUpdated, RequestEventCategory.Communication, EventSensitivity.Standard, "Thread updated", AccessAction.Edit),
        new(RequestEventCodes.ThreadRead, RequestEventCategory.Communication, EventSensitivity.Standard, "Thread read", AccessAction.View),
        new(RequestEventCodes.MessagePosted, RequestEventCategory.Communication, EventSensitivity.Standard, "Message posted", AccessAction.Create),
        new(RequestEventCodes.MessageRecorded, RequestEventCategory.Communication, EventSensitivity.Standard, "External message recorded", AccessAction.Create),
        new(RequestEventCodes.MessageEdited, RequestEventCategory.Communication, EventSensitivity.Standard, "Message edited", AccessAction.Edit),
        new(RequestEventCodes.MessageRetracted, RequestEventCategory.Communication, EventSensitivity.Standard, "Message retracted", AccessAction.Update),
        new(RequestEventCodes.NoteItemCreated, RequestEventCategory.Communication, EventSensitivity.Standard, "Note added", AccessAction.Create),
        new(RequestEventCodes.NoteItemUpdated, RequestEventCategory.Communication, EventSensitivity.Standard, "Note updated", AccessAction.Edit),
        new(RequestEventCodes.CrewUpdateSent, RequestEventCategory.Communication, EventSensitivity.Standard, "Update to crew queued", AccessAction.Update),
        new(RequestEventCodes.ApproverNotified, RequestEventCategory.Communication, EventSensitivity.Standard, "Approver notified", AccessAction.Update),
        new(RequestEventCodes.TeamBroadcast, RequestEventCategory.Communication, EventSensitivity.Standard, "Broadcast to team", AccessAction.Update),
        new(RequestEventCodes.ChangeRequestSubmitted, RequestEventCategory.Actions, EventSensitivity.Standard, "Change request submitted", AccessAction.Create),
        new(RequestEventCodes.ChangeRequestWithdrawn, RequestEventCategory.Actions, EventSensitivity.Standard, "Change request withdrawn", AccessAction.Update),
        new(RequestEventCodes.ChangeRequestStepApproved, RequestEventCategory.Actions, EventSensitivity.Standard, "Change request approved at a level", AccessAction.Approve),
        new(RequestEventCodes.ChangeRequestStepRejected, RequestEventCategory.Actions, EventSensitivity.Standard, "Change request rejected", AccessAction.Approve),
        new(RequestEventCodes.ChangeRequestStepAcknowledged, RequestEventCategory.Actions, EventSensitivity.Standard, "Change request acknowledged", AccessAction.Approve),
        new(RequestEventCodes.ChangeRequestApplied, RequestEventCategory.Actions, EventSensitivity.Standard, "Change applied", AccessAction.Update),
        new(RequestEventCodes.EscalationOpened, RequestEventCategory.Actions, EventSensitivity.Standard, "Escalation opened", AccessAction.Create),
        new(RequestEventCodes.EscalationAcknowledged, RequestEventCategory.Actions, EventSensitivity.Standard, "Escalation acknowledged", AccessAction.Approve),
        new(RequestEventCodes.EscalationNoteAdded, RequestEventCategory.Actions, EventSensitivity.Standard, "Escalation note added", AccessAction.Create),
        new(RequestEventCodes.EscalationEscalatedFurther, RequestEventCategory.Actions, EventSensitivity.Standard, "Escalated further", AccessAction.Update),
        new(RequestEventCodes.EscalationResolved, RequestEventCategory.Actions, EventSensitivity.Standard, "Escalation resolved", AccessAction.Update),
        new(RequestEventCodes.EscalationWithdrawn, RequestEventCategory.Actions, EventSensitivity.Standard, "Escalation withdrawn", AccessAction.Update),
        new(RequestEventCodes.EscalationClosed, RequestEventCategory.Actions, EventSensitivity.Standard, "Escalation closed with the request", AccessAction.Update),
        new(RequestEventCodes.RequestReopened, RequestEventCategory.Actions, EventSensitivity.Standard, "Request reopened", AccessAction.Create),
        new(RequestEventCodes.AssignmentChanged, RequestEventCategory.Request, EventSensitivity.Standard, "Responsible person changed", AccessAction.Update),
        new(RequestEventCodes.CrewReminderSent, RequestEventCategory.Communication, EventSensitivity.Standard, "Reminder to crew queued", AccessAction.Update),
        new(RequestEventCodes.LinkCreated, RequestEventCategory.Request, EventSensitivity.Standard, "Request linked", AccessAction.Create),
        new(RequestEventCodes.LinkRemoved, RequestEventCategory.Request, EventSensitivity.Standard, "Request link removed", AccessAction.Update),
        new(RequestEventCodes.ClarificationRequested, RequestEventCategory.Approval, EventSensitivity.Standard, "Clarification requested", AccessAction.Create),
        new(RequestEventCodes.ClarificationAnswered, RequestEventCategory.Approval, EventSensitivity.Standard, "Clarification answered", AccessAction.Update),
        new(RequestEventCodes.ClarificationWithdrawn, RequestEventCategory.Approval, EventSensitivity.Standard, "Clarification withdrawn", AccessAction.Update),
        new(RequestEventCodes.ClarificationClosed, RequestEventCategory.Approval, EventSensitivity.Standard, "Clarification closed", AccessAction.Update),
    ];

    private static readonly Dictionary<string, RequestEventDefinition> ByCode = All.ToDictionary(d => d.Code, StringComparer.Ordinal);

    /// <summary>The definition of a code; null for a code this version doesn't know (shown with the generic text).</summary>
    public static RequestEventDefinition? Find(string code) => ByCode.GetValueOrDefault(code);

    public static RequestEventDefinition Get(string code) =>
        Find(code) ?? throw new ArgumentException($"Unknown request event code '{code}'.", nameof(code));
}

/// <summary>What the viewer may see of the journal (A2, A5).</summary>
/// <param name="CanSeeOutcome">view-clearance or view-clinical-documents (R3): outcome-level Clinical rows.</param>
/// <param name="CanViewClinical">view-clinical-documents: every Clinical row.</param>
/// <param name="CanViewCost">ViewCost: Financial rows.</param>
/// <param name="CanViewAccessLog">ViewAccessLog: Access rows and the access log rail.</param>
public sealed record AuditViewer(bool CanSeeOutcome, bool CanViewClinical, bool CanViewCost, bool CanViewAccessLog);

/// <summary>Display values the renderer needs, loaded for one page of rows.</summary>
public sealed record EventLookups(
    IReadOnlyDictionary<int, string> Clinics,
    IReadOnlyDictionary<int, string> DocumentTypes,
    IReadOnlyDictionary<(ReasonList List, string Code), string> Reasons)
{
    public static readonly EventLookups Empty = new(
        new Dictionary<int, string>(), new Dictionary<int, string>(), new Dictionary<(ReasonList, string), string>());
}

/// <param name="LabelKey">The action's text key (the code).</param>
/// <param name="DetailKey">The detail's text key: the code, or <c>{code}.generic</c> when the viewer may not read the row.</param>
/// <param name="Params">Display values for the detail's placeholders; empty for a generic row.</param>
public sealed record RenderedEvent(string LabelKey, string DetailKey, IReadOnlyDictionary<string, string> Params);

/// <summary>
/// Turns a journal row into what one viewer may see (A2). The only place that decides it: the list, the search, the
/// access log and the System Notifications (Part B) all go through <see cref="IsVisible"/> and <see cref="Render"/>.
/// </summary>
public static class RequestEventRenderer
{
    public const string GenericSuffix = ".generic";

    // Parameters that are identifiers for the system, not for people; never sent.
    private static readonly HashSet<string> Internal =
        [EventParams.AttachmentId, EventParams.NewAttachmentId, EventParams.RequirementId, EventParams.Restricted, EventParams.ThreadId, EventParams.ChangeRequestId];

    // Parameters of a Standard row that still need full clinical access (A2: waive reasons can describe a condition).
    private static readonly HashSet<string> ClinicalOnly = [EventParams.WaiveReasonCodes];

    /// <summary>Whether the row is in the viewer's list at all: Financial needs ViewCost, Access needs ViewAccessLog.</summary>
    public static bool IsVisible(RequestEventCategory category, EventSensitivity sensitivity, AuditViewer viewer) =>
        (sensitivity != EventSensitivity.Financial || viewer.CanViewCost)
        && (category != RequestEventCategory.Access || viewer.CanViewAccessLog);

    /// <summary>Whether the viewer may read the row's details, or gets the generic text.</summary>
    public static bool CanRead(string actionCode, EventSensitivity sensitivity, JsonObject parameters, AuditViewer viewer)
    {
        if (sensitivity != EventSensitivity.Clinical)
        {
            return true;
        }

        if (viewer.CanViewClinical)
        {
            return true;
        }

        var definition = RequestEventCatalog.Find(actionCode);
        var outcomeLevel = definition?.OutcomeLevel == true
            || Text(parameters, EventParams.Restricted) == EventParams.RestrictedToClearance;
        return outcomeLevel && viewer.CanSeeOutcome;
    }

    /// <summary>The row for the viewer. Call only for a row <see cref="IsVisible"/> lets through.</summary>
    public static RenderedEvent Render(string actionCode, EventSensitivity sensitivity, string parametersJson, AuditViewer viewer, EventLookups lookups)
    {
        ArgumentNullException.ThrowIfNull(viewer);
        ArgumentNullException.ThrowIfNull(lookups);
        var parameters = Parse(parametersJson);
        var definition = RequestEventCatalog.Find(actionCode);
        if (definition is null || !CanRead(actionCode, sensitivity, parameters, viewer))
        {
            // Unknown codes (a newer server's rows) are shown generically too: nothing is sent that wasn't vetted.
            return new RenderedEvent(actionCode, actionCode + GenericSuffix, new Dictionary<string, string>());
        }

        return new RenderedEvent(actionCode, actionCode, DisplayValues(definition, parameters, viewer, lookups));
    }

    /// <summary>
    /// The lower-case text the search matches (A6), built when the row is written: the English label and the display
    /// values a viewer without clinical access may read. Clinical rows carry their label only, so a search can never
    /// match a value the viewer can't see.
    /// </summary>
    public static string SearchText(string actionCode, EventSensitivity sensitivity, string parametersJson, EventLookups lookups)
    {
        var definition = RequestEventCatalog.Get(actionCode);
        var parts = new List<string> { definition.Label };
        if (sensitivity == EventSensitivity.Standard)
        {
            var nobody = new AuditViewer(CanSeeOutcome: false, CanViewClinical: false, CanViewCost: false, CanViewAccessLog: false);
            parts.AddRange(DisplayValues(definition, Parse(parametersJson), nobody, lookups).Values);
        }

        var text = string.Join(' ', parts).ToLowerInvariant();
        return text.Length <= MedicalRequestEvent.SearchTextMaxLength ? text : text[..MedicalRequestEvent.SearchTextMaxLength];
    }

    private static Dictionary<string, string> DisplayValues(RequestEventDefinition definition, JsonObject parameters, AuditViewer viewer, EventLookups lookups)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, node) in parameters)
        {
            if (node is null || Internal.Contains(name) || (ClinicalOnly.Contains(name) && !viewer.CanViewClinical))
            {
                continue;
            }

            switch (name)
            {
                case EventParams.ClinicId:
                    values["clinic"] = Lookup(lookups.Clinics, node);
                    break;
                case EventParams.FromClinicId:
                    values["fromClinic"] = Lookup(lookups.Clinics, node);
                    break;
                case EventParams.ToClinicId:
                    values["toClinic"] = Lookup(lookups.Clinics, node);
                    break;
                case EventParams.DocumentTypeId:
                    values["documentType"] = Lookup(lookups.DocumentTypes, node);
                    break;
                case EventParams.ReasonCode when definition.Reasons is { } list:
                    values[EventParams.Reason] = ReasonLabel(lookups, list, Scalar(node));
                    break;
                case EventParams.WaiveReasonCodes:
                    values["waiveReasons"] = string.Join("; ", Items(node).Select(code => ReasonLabel(lookups, ReasonList.Waive, code)));
                    break;
                default:
                    values[name] = node is JsonArray ? string.Join(',', Items(node)) : Scalar(node);
                    break;
            }
        }

        return values;
    }

    private static string Lookup(IReadOnlyDictionary<int, string> names, JsonNode node) =>
        int.TryParse(Scalar(node), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) && names.TryGetValue(id, out var name)
            ? name
            : string.Empty;

    private static string ReasonLabel(EventLookups lookups, ReasonList list, string code) =>
        lookups.Reasons.TryGetValue((list, code), out var label) ? label : code;

    private static IEnumerable<string> Items(JsonNode node) => node is JsonArray array ? array.Select(item => item is null ? string.Empty : Scalar(item)) : [Scalar(node)];

    private static string Scalar(JsonNode node) => node.GetValueKind() switch
    {
        JsonValueKind.String => node.GetValue<string>(),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        _ => node.ToJsonString(),
    };

    private static string? Text(JsonObject parameters, string name) =>
        parameters[name] is { } node && node.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : null;

    private static JsonObject Parse(string json) => JsonNode.Parse(json) as JsonObject ?? [];
}
