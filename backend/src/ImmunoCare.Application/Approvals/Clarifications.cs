using System.Globalization;
using System.Text.Json;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Approvals;

// Clarifications about a new request (medical-request-actions.md, Part 3, decisions 5 and 7 to 9): the limits, the
// reasons with their suggested texts, who may ask and be asked, the paused time and what changed. Pure.

/// <summary>From configuration. For business review.</summary>
/// <param name="ResponseWorkingHours">Office hours to answer in: one working day.</param>
/// <param name="MaxRounds">Questions about one request; withdrawn ones don't count.</param>
public sealed record ClarificationSettings(int ResponseWorkingHours = 9, int MaxRounds = 3)
{
    public const string Section = "Clarifications";
}

/// <summary>The <c>code</c> of a refused clarification command.</summary>
public static class ClarificationCodes
{
    public const string Open = DecisionCodes.ClarificationOpen;

    /// <summary>Every round is used; the screen suggests escalating.</summary>
    public const string Limit = "clarification-limit";

    /// <summary>It was answered, withdrawn or closed meanwhile.</summary>
    public const string NotOpen = "clarification-not-open";
    public const string AlreadyDecided = BulkCodes.AlreadyDecided;
    public const string OwnRequest = DecisionCodes.OwnRequest;
    public const string NotPendingApproval = DecisionCodes.NotPendingApproval;
    public const string StaleVersion = DecisionCodes.StaleVersion;
    public const string NoRecipients = CommunicationCodes.NoRecipients;
    public const string RecipientNotAllowed = "recipient-not-allowed";

    /// <summary>403: neither the requester nor someone it was sent to.</summary>
    public const string NotRecipient = "not-recipient";
}

/// <summary>What the rules need about the request, read under its row lock by the commands.</summary>
/// <param name="Submitter">Its submitter, or its creator: the requester.</param>
public sealed record ClarifiableRequest(int Id, int ClientId, MedicalRequestStage Stage, uint Version, int? Submitter, int CrewMemberId, string RequestNumber);

/// <summary>Someone a clarification could be sent to.</summary>
/// <param name="CanRespond">Holds medical-requests.respond-clarification.</param>
public sealed record ClarificationPerson(
    int UserId, string Name, bool Active, bool CanOpenRequest, bool CanViewCommunication, bool CanRespond, IReadOnlyList<string> RoleCodes);

public static class ClarificationRules
{
    /// <summary>
    /// Why the request can't be asked about now; null when it can. The user must already hold medical-requests.approve:
    /// whoever could approve may ask (decision 5).
    /// </summary>
    /// <param name="sent">The request's clarifications, drafts excluded.</param>
    public static string? WhyNot(ClarifiableRequest request, int userId, IReadOnlyCollection<RequestClarification> sent, ClarificationSettings settings)
    {
        if (WhyNotDecide(request, userId) is { } code)
        {
            return code;
        }

        return sent.Any(c => c.Status == ClarificationStatus.Open) ? ClarificationCodes.Open
            : RoundsLeft(sent, settings) == 0 ? ClarificationCodes.Limit
            : null;
    }

    /// <summary>As the decision itself checks: pending, and never one's own.</summary>
    public static string? WhyNotDecide(ClarifiableRequest request, int userId) =>
        ClosedRequests.IsClosed(request.Stage) ? ClosedRequests.Code
        : request.Stage != MedicalRequestStage.PendingApproval ? ClarificationCodes.NotPendingApproval
        : request.Submitter == userId ? ClarificationCodes.OwnRequest
        : null;

    /// <summary>A withdrawn question got no answer, so it uses no round.</summary>
    public static int RoundsUsed(IEnumerable<RequestClarification> sent) =>
        sent.Count(c => c.Status is ClarificationStatus.Open or ClarificationStatus.Answered or ClarificationStatus.Closed);

    public static int RoundsLeft(IEnumerable<RequestClarification> sent, ClarificationSettings settings) =>
        Math.Max(0, settings.MaxRounds - RoundsUsed(sent));

    /// <summary>
    /// Whom it may be sent to (decision 8): active people who read communication, and either can open the request, or are
    /// its requester, a Crewing Officer or a Clinic Coordinator. The last three get to read it by being asked (X-20).
    /// </summary>
    public static bool MayReceive(ClarificationPerson person, ClarifiableRequest request, int askedBy) =>
        person is { Active: true, CanViewCommunication: true }
        && person.UserId != askedBy
        && (person.CanOpenRequest
            || person.UserId == request.Submitter
            || person.RoleCodes.Contains(SystemRoles.CrewingOfficer)
            || person.RoleCodes.Contains(SystemRoles.ClinicCoordinator));

    /// <summary>The requester, or anyone it was sent to.</summary>
    public static bool MayAnswer(int userId, int? requester, IEnumerable<int> recipientUserIds) => userId == requester || recipientUserIds.Contains(userId);

    /// <summary>The latest one's part in the request's status; null without one that matters now.</summary>
    public static ClarificationState? StateOf(IReadOnlyCollection<RequestClarification> sent) =>
        sent.Any(c => c.Status == ClarificationStatus.Open) ? ClarificationState.Open
        : sent.Any(c => c.Status == ClarificationStatus.Answered) ? ClarificationState.Answered
        : null;

    /// <summary>When the approval waited: from each sending to the answer, or to its end without one.</summary>
    public static IReadOnlyList<PausedInterval> Paused(IEnumerable<RequestClarification> clarifications) =>
        [.. clarifications.Where(c => c.SentAt is not null).OrderBy(c => c.SentAt).Select(c => new PausedInterval(c.SentAt!.Value, c.ResumedAt))];

    /// <summary>
    /// Ends an answered clarification with the decision or the next round, or any with the request's cancellation, and
    /// gives its audit row. Every place that ends one uses this.
    /// </summary>
    public static RequestEventDraft Close(RequestClarification clarification, int? by, DateTimeOffset at, ClarificationEnd reason)
    {
        clarification.Close(by, at, reason);
        return Event(clarification, RequestEventCodes.ClarificationClosed, (EventParams.Change, reason switch
        {
            ClarificationEnd.Decided => "decided",
            ClarificationEnd.NewRound => "new-round",
            _ => "request-cancelled",
        }));
    }

    /// <summary>An audit row: the round, codes and counts, never the texts or the people.</summary>
    internal static RequestEventDraft Event(RequestClarification clarification, string code, params (string Name, object? Value)[] parameters) =>
        RequestEventDraft.Of(
            clarification.MedicalRequestId, code, [(EventParams.ThreadId, clarification.ThreadId), (EventParams.Round, clarification.Round), .. parameters]);
}

// ---- Reasons and suggested texts ----

public static class ClarificationReasons
{
    public const string IncompleteInformation = "incomplete-information";
    public const string CoverageUnclear = "coverage-unclear";
    public const string ClinicPreference = "clinic-preference";
    public const string DeploymentDateUnclear = "deployment-date-unclear";
    public const string DocumentInvalid = "document-missing-invalid";
    public const string Other = ChangeReason.OtherCode;

    /// <summary>Every company's first list, in order. Stored with the other reason lists.</summary>
    public static readonly IReadOnlyList<(string Code, string Name)> Standard =
    [
        (IncompleteInformation, "Incomplete or unclear medical information"),
        (CoverageUnclear, "Coverage unclear"),
        (ClinicPreference, "Clinic preference needed"),
        (DeploymentDateUnclear, "Deployment date unclear"),
        (DocumentInvalid, "Missing or invalid document"),
        (Other, "Other"),
    ];
}

/// <summary>What the suggested texts may say. Nothing clinical, no amounts, no crew name.</summary>
/// <param name="Documents">Names of the missing or rejected documents (<see cref="ClarificationTemplates.DocumentsToName"/>).</param>
public sealed record ClarificationTemplateFacts(
    string RequestNumber,
    CoverageType? Coverage,
    string? ClinicName,
    DateOnly? JoiningDate,
    DateOnly TargetCompletion,
    IReadOnlyList<string> Documents);

/// <summary>The fixed texts behind "Insert suggested text" (decision 9). For business review.</summary>
public static class ClarificationTemplates
{
    /// <summary>What the crew member is told when the approver asks for it: nothing about the question.</summary>
    public static string CrewUpdate(string requestNumber) =>
        $"Your medical request {requestNumber} is being reviewed, and we are checking some details. We will contact you if we need anything from you.";

    /// <summary>
    /// The needed documents that are missing or were rejected, by name. Clinical ones and certificates are left out: their
    /// names can say what is being examined.
    /// </summary>
    public static IReadOnlyList<string> DocumentsToName(IReadOnlyList<RequirementData> requirements, IReadOnlyList<ReviewDocumentData> documents) =>
    [
        .. DocumentReviewRules.Unverified([.. requirements.Where(r => r.Sensitivity == DocumentSensitivity.Standard)], documents)
            .Where(d => d.State != UnverifiedStates.PendingReview)
            .Select(d => d.DocumentType),
    ];

    /// <summary>The text for a reason, always within the message's limit. A company's own reason gets the general one.</summary>
    public static string Text(string reasonCode, ClarificationTemplateFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var number = facts.RequestNumber;
        return reasonCode switch
        {
            ClarificationReasons.IncompleteInformation =>
                $"Some information in request {number} is incomplete or unclear. Please check the request and update it. Please do not write medical details in this message.",
            ClarificationReasons.CoverageUnclear =>
                $"Please confirm who pays for request {number}. {Coverage(facts.Coverage)} If this is not right, please update the request.",
            ClarificationReasons.ClinicPreference =>
                $"Please confirm the clinic for request {number}. {(facts.ClinicName is { } clinic ? $"It is now {Short(clinic)}." : "No clinic is chosen yet.")} If another clinic is preferred, please reply with its name.",
            ClarificationReasons.DeploymentDateUnclear =>
                $"Please confirm the deployment for request {number}. {(facts.JoiningDate is { } joining ? $"The joining date is {Date(joining)}" : "No joining date is recorded")}, and the medical should be completed by {Date(facts.TargetCompletion)}. If this has changed, please update the request.",
            ClarificationReasons.DocumentInvalid => Documents(facts),
            _ => $"Please give us more information about request {number}.",
        };
    }

    private static string Documents(ClarificationTemplateFacts facts)
    {
        var start = $"Request {facts.RequestNumber} has a document that is missing or can't be used";
        var end = $". Please upload it so the medical can be completed by {Date(facts.TargetCompletion)}.";
        if (facts.Documents.Count == 0)
        {
            return start + end;
        }

        // As many names as fit; the rest are counted.
        var names = new List<string>();
        foreach (var name in facts.Documents.Select(Short))
        {
            if (start.Length + end.Length + string.Join(", ", [.. names, name]).Length + " and 99 more: ".Length > RequestClarification.MessageMaxLength)
            {
                break;
            }

            names.Add(name);
        }

        var more = facts.Documents.Count - names.Count;
        return $"{start}: {string.Join(", ", names)}{(more > 0 ? $" and {more} more" : string.Empty)}{end}";
    }

    private static string Coverage(CoverageType? coverage) => coverage switch
    {
        CoverageType.CompanyCovered => "It is now set to company covered.",
        CoverageType.PartiallyCovered => "It is now shared between the company and the crew member.",
        CoverageType.SelfPay => "It is now set to paid by the crew member.",
        _ => "The coverage is not set yet.",
    };

    private static string Short(string name) => name.Length <= 100 ? name : name[..99] + "…";

    private static string Date(DateOnly date) => date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
}

// ---- Time ----

/// <summary>A sent clarification's times, for Process Tracking and the SLA tab.</summary>
public sealed record ClarificationTimeFact(
    int Id, int Round, ClarificationStatus Status, DateTimeOffset SentAt, string? AskedByName, DateTimeOffset? AnsweredAt, string? AnsweredByName, DateTimeOffset? EndedAt, string? EndedByName)
{
    public PausedInterval Paused => new(SentAt, AnsweredAt ?? EndedAt);
}

public static class ClarificationTimes
{
    /// <summary>The working days the approval waited, rounded down to one decimal like every SLA figure; null without a clarification.</summary>
    public static decimal? PausedDays(IReadOnlyCollection<ClarificationTimeFact> facts, WorkingCalendar calendar, DateTimeOffset now) =>
        facts.Count == 0 ? null : SlaCalculator.RoundDown(facts.Sum(f => calendar.WorkingTimeInDays(f.SentAt, f.Paused.To ?? now)));

    /// <summary>What is left until the answer is due, in office hours.</summary>
    public static ApprovalTimeLeft Left(DateTimeOffset sentAt, DateTimeOffset dueAt, WorkingCalendar calendar, DateTimeOffset now) =>
        ApprovalTiming.OfStep(dueAt, (int)Math.Round(WorkingHours.Between(calendar, sentAt, dueAt).TotalHours), calendar, now);
}

/// <summary>Their <c>subEvent</c> rows under the Approval step: asked, then answered or withdrawn with the time it waited.</summary>
public static class ClarificationSubEvents
{
    public static IReadOnlyList<ProcessTrackingRowView> Rows(IEnumerable<ClarificationTimeFact> facts, WorkingCalendar calendar)
    {
        var rows = new List<ProcessTrackingRowView>();
        foreach (var fact in facts.OrderBy(f => f.SentAt).ThenBy(f => f.Id))
        {
            rows.Add(Row(fact, "requested", fact.SentAt, fact.AskedByName, fact.Paused.To is null ? ProcessStepStatus.InProgress : ProcessStepStatus.Completed, null));
            var days = fact.Paused.To is { } to ? SlaCalculator.RoundDown(calendar.WorkingTimeInDays(fact.SentAt, to)) : (decimal?)null;
            if (fact.AnsweredAt is { } answered)
            {
                rows.Add(Row(fact, "answered", answered, fact.AnsweredByName, ProcessStepStatus.Completed, days));
            }
            else if (fact is { Status: ClarificationStatus.Withdrawn, EndedAt: { } withdrawn })
            {
                rows.Add(Row(fact, "withdrawn", withdrawn, fact.EndedByName, ProcessStepStatus.Cancelled, days));
            }
        }

        return rows;
    }

    private static ProcessTrackingRowView Row(ClarificationTimeFact fact, string what, DateTimeOffset at, string? by, ProcessStepStatus status, decimal? pausedDays)
    {
        var values = new Dictionary<string, string> { ["round"] = fact.Round.ToString(CultureInfo.InvariantCulture) };
        if (pausedDays is { } days)
        {
            values["pausedDays"] = days.ToString("0.0", CultureInfo.InvariantCulture);
        }

        return new ProcessTrackingRowView(
            ChangeRequestSubEvents.Kind,
            $"clarification-{fact.Id}-{what}",
            Number: 0,
            Name: "subEvents.clarification",
            status,
            by is null ? new ProcessOwnerView(OwnerKinds.Unknown, null, null) : new ProcessOwnerView(OwnerKinds.Person, by, null),
            at,
            new ProcessRemarkView($"subEvents.clarification-{what}", values))
        {
            ParentKey = RequestMilestones.Approved,
        };
    }
}

// ---- What changed ----

/// <summary>One field of one edit, with its values as shown on the request's page.</summary>
/// <param name="Field">One of <see cref="MedicalRequestDetailEdit"/>'s names.</param>
public sealed record RevisedFieldFact(string Field, DateTimeOffset At, string? Before, string? After);

/// <param name="Replaces">It took the place of an earlier document.</param>
public sealed record RevisedDocumentFact(string DocumentType, DocumentSensitivity Sensitivity, DateTimeOffset At, bool Replaces);

public sealed record RevisedFieldView(string Field, string? Before, string? After);

public sealed record RevisedDocumentView(string DocumentType, bool Replaces);

public sealed record RevisionView(IReadOnlyList<RevisedFieldView> Fields, IReadOnlyList<RevisedDocumentView> Documents);

public static class ClarificationRevision
{
    /// <summary>
    /// What changed between sending and the answer: per field the first value before and the last one after, so a value put
    /// back isn't a change; and the documents added, those the viewer may see.
    /// </summary>
    public static RevisionView Between(
        DateTimeOffset sentAt,
        DateTimeOffset answeredAt,
        IEnumerable<RevisedFieldFact> fields,
        IEnumerable<RevisedDocumentFact> documents,
        Func<DocumentSensitivity, bool> maySee)
    {
        ArgumentNullException.ThrowIfNull(maySee);
        bool During(DateTimeOffset at) => at >= sentAt && at <= answeredAt;
        return new RevisionView(
            [
                .. fields.Where(f => During(f.At)).OrderBy(f => f.At).GroupBy(f => f.Field, StringComparer.Ordinal)
                    .Select(g => new RevisedFieldView(g.Key, g.First().Before, g.Last().After))
                    .Where(f => !string.Equals(f.Before, f.After, StringComparison.Ordinal)),
            ],
            [.. documents.Where(d => During(d.At) && maySee(d.Sensitivity)).OrderBy(d => d.At).Select(d => new RevisedDocumentView(d.DocumentType, d.Replaces))]);
    }
}

/// <summary>An applied edit of the request, as its change request stores it.</summary>
/// <param name="Payload">What it set.</param>
/// <param name="Before">The values it replaced.</param>
public sealed record AppliedEdit(DateTimeOffset At, string Payload, string Before);

/// <summary>The applied edits, field by field, with names for the ids.</summary>
public static class RevisedEdits
{
    /// <summary>The ids whose names <see cref="Facts"/> needs.</summary>
    public static (IReadOnlyList<int> Units, IReadOnlyList<int> Deployments) Ids(IEnumerable<AppliedEdit> edits)
    {
        var values = edits.SelectMany(e => new[] { EditChangeHandler.Stored(e.Payload), EditChangeHandler.Stored(e.Before) }).ToList();
        return (
            [.. values.Select(v => v.RequestingUnitId).OfType<int>().Distinct()],
            [.. values.Select(v => v.DeploymentId).OfType<int>().Distinct()]);
    }

    /// <param name="withRemarks">The remarks are free text: only for people who can open the request anyway (X-20).</param>
    public static IReadOnlyList<RevisedFieldFact> Facts(
        IEnumerable<AppliedEdit> edits, IReadOnlyDictionary<int, string> units, IReadOnlyDictionary<int, string> vessels, bool withRemarks)
    {
        string? Shown(EditChange values, string field) => field switch
        {
            EditFields.RequestingUnitId => values.RequestingUnitId is { } id ? units.GetValueOrDefault(id) : null,
            EditFields.DeploymentId => values.DeploymentId is { } id ? vessels.GetValueOrDefault(id) : null,
            _ => values.Value(field),
        };
        return
        [
            .. edits.SelectMany(e =>
            {
                var (after, before) = (EditChangeHandler.Stored(e.Payload), EditChangeHandler.Stored(e.Before));
                return after.Fields
                    .Where(f => withRemarks || f != EditFields.Remarks)
                    .Select(f => new RevisedFieldFact(f, e.At, Shown(before, f), Shown(after, f)));
            }),
        ];
    }
}

// ---- Outbox ----

// Ids only. The commands tell the same people in the app, in the same transaction, so the dispatcher tells nobody.

public sealed record ClarificationRequestedEvent(int ClientId, int RequestId, int ClarificationId, int ThreadId, int MessageId, IReadOnlyList<int> RecipientUserIds)
{
    public const string Type = "ClarificationRequested";
    public const int PayloadVersion = 1;

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, CommunicationJson.Options));
}

public sealed record ClarificationAnsweredEvent(int ClientId, int RequestId, int ClarificationId, int ThreadId, int? MessageId, int AnsweredBy)
{
    public const string Type = "ClarificationAnswered";
    public const int PayloadVersion = 1;

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, CommunicationJson.Options));
}

public sealed record ClarificationWithdrawnEvent(int ClientId, int RequestId, int ClarificationId, int ThreadId, int WithdrawnBy)
{
    public const string Type = "ClarificationWithdrawn";
    public const int PayloadVersion = 1;

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, CommunicationJson.Options));
}
