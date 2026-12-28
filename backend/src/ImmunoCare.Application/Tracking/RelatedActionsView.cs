using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Tracking;

// Step 4 of the tracking flow, Related Actions: GET /{id}/tracking/actions (medical-request-tracking.md, section 4.2).
// What is offered is Step 2's shortcuts; this adds how each opens, the reminder's state and what to do next. The commands
// check everything again.

// ---- What is answered ----

public static class RelatedActionGroups
{
    /// <summary>"Update Request Status": the next-step commands. There is no free status change (decision 7).</summary>
    public const string Status = "status";

    public const string Request = "request";
}

/// <summary>How an action opens (decision 7).</summary>
public static class RelatedActionOpens
{
    public const string Panel = "panel";

    /// <summary>Its own dialog over the page: clinical data shouldn't stay open beside other panels.</summary>
    public const string Dialog = "dialog";

    public const string Page = "page";
}

/// <param name="Code">An <c>allowedActions</c> name, or one of <see cref="RelatedActions"/>.</param>
/// <param name="Group">One of <see cref="RelatedActionGroups"/>.</param>
/// <param name="Opens">One of <see cref="RelatedActionOpens"/>.</param>
/// <param name="Available">False only for a reminder that has to wait: see <see cref="CrewReminderStateView.NextAt"/>.</param>
public sealed record RelatedActionView(string Code, string Group, string Opens, bool Available);

/// <param name="Templates">The reminders that fit the request now, by <see cref="CrewReminderTemplates"/> code.</param>
/// <param name="NextAt">When the next one is possible; null when it is possible now.</param>
public sealed record CrewReminderStateView(IReadOnlyList<string> Templates, DateTimeOffset? NextAt);

/// <param name="Key">One of <see cref="RecommendationKeys"/>: a text key.</param>
/// <param name="Action">The action that does it, when the viewer has it now.</param>
/// <param name="Tab">The Step 3 tab that shows it, one of <see cref="TrackingTabNames"/>.</param>
public sealed record RecommendationView(string Key, string? Action, string? Tab);

/// <param name="Reminder">Null when the viewer can't send reminders for it.</param>
/// <param name="History">The latest activity, as in Step 2.</param>
public sealed record RelatedActionsView(
    IReadOnlyList<RelatedActionView> Actions,
    CrewReminderStateView? Reminder,
    TrackingActivityView History,
    IReadOnlyList<RecommendationView> Recommendations);

/// <param name="CrewMemberId">For the access log only.</param>
public sealed record RelatedActionsOutcome(RelatedActionsView View, int CrewMemberId);

// ---- The rules ----

/// <summary>The list's order, groups and ways to open. Pure.</summary>
public static class RelatedActionCatalog
{
    private static readonly RelatedActionView[] InOrder =
    [
        Request("reschedule"), Request("upload-document"),
        Status("approve"), Status("reject"), Status("confirm-schedule"), Status("check-in"), Status("update-progress"),
        Status("record-results", RelatedActionOpens.Dialog), Status("correct-results", RelatedActionOpens.Dialog), Status("finalize"),
        Request(RelatedActions.Assign), Request(RelatedActions.RemindCrew), Request(RelatedActions.AddNote), Request(RelatedActions.Link),
        Request("edit", RelatedActionOpens.Page), Request("escalate", RelatedActionOpens.Page), Request("cancel"), Request("reopen", RelatedActionOpens.Page),
    ];

    /// <summary>Exactly the <paramref name="offered"/> ones. An action missing from the catalog is a mistake, not one to hide.</summary>
    public static IReadOnlyList<RelatedActionView> Of(IReadOnlyList<string> offered, bool reminderWaits)
    {
        if (offered.FirstOrDefault(code => InOrder.All(a => a.Code != code)) is { } unknown)
        {
            throw new InvalidOperationException($"The action '{unknown}' has no place in Related Actions.");
        }

        return [.. InOrder.Where(a => offered.Contains(a.Code)).Select(a => a with { Available = !(reminderWaits && a.Code == RelatedActions.RemindCrew) })];
    }

    private static RelatedActionView Status(string code, string opens = RelatedActionOpens.Panel) => new(code, RelatedActionGroups.Status, opens, true);

    private static RelatedActionView Request(string code, string opens = RelatedActionOpens.Panel) => new(code, RelatedActionGroups.Request, opens, true);
}

public static class RecommendationKeys
{
    public const string ReplaceDocuments = "replace-documents";
    public const string UploadDocuments = "upload-documents";
    public const string AwaitChange = "await-change";
    public const string Reschedule = "reschedule";
    public const string Decide = "decide";
    public const string AwaitApproval = "await-approval";
    public const string ConfirmSchedule = "confirm-schedule";
    public const string CheckIn = "check-in";
    public const string InformCrew = "inform-crew";
    public const string RecordResults = "record-results";
    public const string UpdateProgress = "update-progress";
    public const string AwaitResults = "await-results";
    public const string Finalize = "finalize";
    public const string AwaitFinalization = "await-finalization";
    public const string MonitorSla = "monitor-sla";
    public const string Escalate = "escalate";
    public const string VerifyDocuments = "verify-documents";
    public const string Assign = "assign";
    public const string Reopen = "reopen";
}

/// <summary>
/// "Next Recommended Actions": rule-based, for business review. From the status, the issues, the documents' status and what
/// the viewer can do, never from the outcome: a step someone else has to take is named without an action.
/// </summary>
public static class RecommendationRules
{
    public const int MaxItems = 5;

    public static IReadOnlyList<RecommendationView> Evaluate(RequestTrackingView view, IReadOnlyList<RelatedActionView> actions)
    {
        var stage = view.CurrentStatus.Status;
        var items = new List<RecommendationView>();
        bool Can(string action) => actions.Any(a => a.Code == action && a.Available);
        bool Has(string issue) => view.Issues.Contains(issue);
        void Do(string key, string action) => items.Add(new RecommendationView(key, Can(action) ? action : null, null));
        void DoIfMine(string key, string action)
        {
            if (Can(action))
            {
                Do(key, action);
            }
        }

        void Look(string key, string tab) => items.Add(new RecommendationView(key, null, tab));

        var change = view.Frame.PendingChange;
        if (change is not null)
        {
            items.Add(new RecommendationView(RecommendationKeys.AwaitChange, null, null));
        }

        // While a cancellation waits, the request isn't moved on: nobody is told to schedule, examine or complete it.
        var ending = change == ChangeRequestKind.Cancellation;

        // After the check-in the request's documents can't be changed any more.
        var documentsOpen = DocumentReviewRules.ReviewOpen(stage) && !ending;
        if (documentsOpen && Has(RequestIssueCodes.DocumentRejected))
        {
            Look(RecommendationKeys.ReplaceDocuments, TrackingTabNames.DocumentsResults);
        }

        if (documentsOpen && Has(RequestIssueCodes.DocumentMissing))
        {
            Look(RecommendationKeys.UploadDocuments, TrackingTabNames.DocumentsResults);
        }

        var missed = Has(RequestIssueCodes.AppointmentPassed);
        if (missed && change is null)
        {
            Do(RecommendationKeys.Reschedule, "reschedule");
        }

        switch (stage)
        {
            case var _ when ending:
                break;
            case MedicalRequestStage.PendingApproval when Can("approve"):
                Do(RecommendationKeys.Decide, "approve");
                break;
            case MedicalRequestStage.PendingApproval:
                items.Add(new RecommendationView(RecommendationKeys.AwaitApproval, null, null));
                break;
            case MedicalRequestStage.Approved when change != ChangeRequestKind.Reschedule && !missed:
                Do(RecommendationKeys.ConfirmSchedule, "confirm-schedule");
                break;
            case MedicalRequestStage.Scheduled when Can("check-in"):
                Do(RecommendationKeys.CheckIn, "check-in");
                break;
            case MedicalRequestStage.Scheduled when !missed && change is null:
                DoIfMine(RecommendationKeys.InformCrew, RelatedActions.RemindCrew);
                break;
            case MedicalRequestStage.InProgress when Can("record-results"):
                Do(RecommendationKeys.RecordResults, "record-results");
                break;
            case MedicalRequestStage.InProgress when Can("update-progress"):
                Do(RecommendationKeys.UpdateProgress, "update-progress");
                break;
            case MedicalRequestStage.InProgress:
                items.Add(new RecommendationView(RecommendationKeys.AwaitResults, null, null));
                break;
            case MedicalRequestStage.ForReview when Can("finalize"):
                Do(RecommendationKeys.Finalize, "finalize");
                break;
            case MedicalRequestStage.ForReview:
                items.Add(new RecommendationView(RecommendationKeys.AwaitFinalization, null, null));
                break;
            case MedicalRequestStage.Cancelled:
                DoIfMine(RecommendationKeys.Reopen, "reopen");
                break;
        }

        var breached = Has(RequestIssueCodes.SlaBreached);
        if (breached || Has(RequestIssueCodes.ApprovalOverdue))
        {
            DoIfMine(RecommendationKeys.Escalate, "escalate");
        }

        if (breached || Has(RequestIssueCodes.SlaAtRisk))
        {
            Look(RecommendationKeys.MonitorSla, TrackingTabNames.SlaPerformance);
        }

        if (documentsOpen && view.Documents.Documents.Any(d => d.Status == DocumentBadges.PendingReview))
        {
            Look(RecommendationKeys.VerifyDocuments, TrackingTabNames.DocumentsResults);
        }

        if (view.Assignee is null)
        {
            DoIfMine(RecommendationKeys.Assign, RelatedActions.Assign);
        }

        return [.. items.Take(MaxItems)];
    }
}

// ---- The service ----

public interface IRelatedActions
{
    /// <summary>Step 4's answer; null when the viewer can't open the request or it is a draft (404). A pure read: the API writes the access log.</summary>
    Task<RelatedActionsOutcome?> GetAsync(int requestId, CancellationToken cancellationToken);
}

/// <summary>Over Step 2's own answer, so the two steps can't offer different things.</summary>
public sealed class RelatedActionsService(IRequestTrackingViews trackingViews, IRequestTrackingViewStore store, TimeProvider clock) : IRelatedActions
{
    public async Task<RelatedActionsOutcome?> GetAsync(int requestId, CancellationToken cancellationToken)
    {
        if (await trackingViews.GetAsync(requestId, cancellationToken) is not { } view)
        {
            return null;
        }

        CrewReminderStateView? reminder = null;
        if (view.Shortcuts.Contains(RelatedActions.RemindCrew))
        {
            var next = await store.LastReminderAtAsync(requestId, cancellationToken) + MedicalRequestCrewReminder.Interval;
            var outstanding = view.Issues.Any(i => i is RequestIssueCodes.DocumentRejected or RequestIssueCodes.DocumentMissing);
            reminder = new CrewReminderStateView(
                [.. Enum.GetValues<CrewReminderTemplate>().Where(t => CrewReminderTemplates.Applies(t, view.CurrentStatus.Status, outstanding)).Select(CrewReminderTemplates.Code)],
                next > clock.GetUtcNow() ? next : null);
        }

        var actions = RelatedActionCatalog.Of(view.Shortcuts, reminderWaits: reminder?.NextAt is not null);
        return new RelatedActionsOutcome(
            new RelatedActionsView(actions, reminder, view.Activity, RecommendationRules.Evaluate(view, actions)), view.Frame.Crew.Id);
    }
}
