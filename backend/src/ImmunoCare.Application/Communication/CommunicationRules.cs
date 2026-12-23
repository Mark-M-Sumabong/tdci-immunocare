using System.Text.Json;
using System.Text.RegularExpressions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Communication;

// The Notes & Communication rules (medical-request-audit-communication.md, B3 to B8), pure so they can be tested alone.

/// <summary>The clinical keyword check (B3): a gentle warning in Standard threads, never a block.</summary>
public static partial class ClinicalKeywords
{
    /// <summary>The list the server checks and the browser's composer shows the notice for (sent in the threads response).</summary>
    public static readonly IReadOnlyList<string> All =
    [
        "result", "results", "positive", "negative", "unfit", "diagnosis", "diagnosed", "blood", "x-ray", "xray",
        "hepatitis", "hiv", "drug test", "pregnan", "tuberculosis", "tb", "ecg", "urinalysis", "fbs", "hypertension",
        "diabetes", "medication", "prescription", "abnormal", "lab",
    ];

    /// <summary>Whether the text names any keyword as a word (or, for "pregnan", a word start). Case doesn't matter.</summary>
    public static bool Match(string text) => Pattern().IsMatch(text);

    [GeneratedRegex(
        @"\b(results?|positive|negative|unfit|diagnos(is|ed)|blood|x-?ray|hepatitis|hiv|drug\s+test|pregnan\w*|tuberculosis|tb|ecg|urinalysis|fbs|hypertension|diabetes|medications?|prescriptions?|abnormal|labs?)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 200)]
    private static partial Regex Pattern();
}

/// <summary>The <c>code</c> of a refused communication command's problem (section 19).</summary>
public static class CommunicationCodes
{
    /// <summary>409: the request is closed and the action is one B8 refuses on closed requests.</summary>
    public const string RequestClosed = "request-closed";

    /// <summary>409: the thread is closed (reopen it first).</summary>
    public const string ThreadClosed = "thread-closed";

    /// <summary>409: the version sent is out of date.</summary>
    public const string Stale = "stale";

    /// <summary>409: the edit window has passed (B4).</summary>
    public const string EditWindowPassed = "edit-window-passed";

    /// <summary>409: the message was already retracted.</summary>
    public const string Retracted = "retracted";

    /// <summary>403: only the author (or recorder) can edit or retract; only the creator or Administrator can change a thread.</summary>
    public const string NotYours = "not-yours";

    /// <summary>409: lowering a thread's sensitivity (B3).</summary>
    public const string SensitivityLowered = "sensitivity-lowered";

    /// <summary>409: a Send Update to Crew, Notify Approver or Broadcast with nobody to tell.</summary>
    public const string NoRecipients = "no-recipients";
}

/// <summary>Field keys of the communication commands' 400 answers.</summary>
public static class CommunicationFields
{
    public const string Subject = "subject";
    public const string Audience = "audience";
    public const string Sensitivity = "sensitivity";
    public const string Body = "body";
    public const string Attachments = "attachmentIds";
    public const string Recorded = "recorded";
    public const string Contact = "recorded.contactId";
    public const string Source = "recorded.source";
    public const string ReceivedAt = "recorded.receivedAt";
    public const string Kind = "kind";
    public const string Text = "text";
    public const string Assignee = "assigneeUserId";
    public const string DueDate = "dueDate";
    public const string SourceMessage = "sourceMessageId";
    public const string Version = "version";
}

/// <summary>Who may see and do what in the tab (B3, B4, B8).</summary>
public static class CommunicationRules
{
    /// <summary>A Clinical thread is visible only with view-clinical-documents; without it, it is absent everywhere (B3).</summary>
    public static bool CanSee(ThreadSensitivity sensitivity, bool canViewClinical) =>
        sensitivity == ThreadSensitivity.Standard || canViewClinical;

    /// <summary>Completed, Rejected and Cancelled (B8).</summary>
    public static bool IsClosed(MedicalRequestStage stage) =>
        stage is MedicalRequestStage.Completed or MedicalRequestStage.Rejected or MedicalRequestStage.Cancelled;

    /// <summary>
    /// On a closed request (B8, Q13) only Internal Team posts and recorded external messages (which document what came in)
    /// are allowed; posting to Clinic, Crew and Approver threads, and creating such threads, is refused.
    /// </summary>
    public static bool MayPost(ThreadAudience audience, MedicalRequestStage stage, bool recorded) =>
        !IsClosed(stage) || recorded || audience == ThreadAudience.InternalTeam;

    /// <summary>Send Update to Crew, Notify Approver and Broadcast are refused on closed requests (B8).</summary>
    public static bool MaySendOutgoing(MedicalRequestStage stage) => !IsClosed(stage);

    /// <summary>
    /// Unread messages for a user (B1): newer than their last read message, not their own, and not retracted. Messages
    /// another user recorded on a contact's behalf count; the user's own recordings don't.
    /// </summary>
    public static int Unread(IEnumerable<(int Id, int ActorUserId, bool Retracted)> messages, int? lastReadMessageId, int userId) =>
        messages.Count(m => m.Id > (lastReadMessageId ?? 0) && m.ActorUserId != userId && !m.Retracted);

    /// <summary>
    /// Mentionable users (B5): active internal users of the client who can open the request and hold ViewCommunication;
    /// in a Clinical thread also view-clinical-documents. Anyone else stays plain text and isn't notified.
    /// </summary>
    public static IReadOnlySet<int> Eligible(IEnumerable<MentionCandidate> candidates, ThreadSensitivity sensitivity) =>
        candidates
            .Where(c => c.Active && c.CanOpenRequest && c.CanViewCommunication && CanSee(sensitivity, c.CanViewClinical))
            .Select(c => c.UserId)
            .ToHashSet();

    /// <summary>The clinical warning applies to Standard threads only (B3).</summary>
    public static bool LooksClinical(ThreadSensitivity sensitivity, string body) =>
        sensitivity == ThreadSensitivity.Standard && ClinicalKeywords.Match(body);
}

/// <summary>What the store knows about a user for the mention rule (B5).</summary>
/// <param name="CanOpenRequest">They may open the request (decision 8): its creator, or anyone who can approve.</param>
public sealed record MentionCandidate(int UserId, bool Active, bool CanOpenRequest, bool CanViewCommunication, bool CanViewClinical);

/// <summary>Send Update to Crew (B6). Payload: ids only.</summary>
public sealed record CrewUpdateRequestedEvent(int ClientId, int RequestId, int ThreadId, int MessageId, int CrewMemberId)
{
    public const string Type = "CrewUpdateRequested";
    public const int PayloadVersion = 1;

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, CommunicationJson.Options));
}

/// <summary>Notify Approver (B6). Payload: ids only.</summary>
public sealed record ApproverNotifiedEvent(int ClientId, int RequestId, int ThreadId, int MessageId, IReadOnlyList<int> UserIds)
{
    public const string Type = "ApproverNotified";
    public const int PayloadVersion = 1;

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, CommunicationJson.Options));
}

/// <summary>Broadcast to Team (B6). Payload: ids only.</summary>
public sealed record TeamBroadcastEvent(int ClientId, int RequestId, int ThreadId, int MessageId, IReadOnlyList<int> UserIds)
{
    public const string Type = "TeamBroadcast";
    public const int PayloadVersion = 1;

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, CommunicationJson.Options));
}

internal static class CommunicationJson
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);
}
