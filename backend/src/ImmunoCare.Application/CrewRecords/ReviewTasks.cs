using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.Application.CrewRecords;

// Schedule Review and Share Internally (crew-medical-records.md, H3).

/// <summary>POST /api/crew-medical-records/review-tasks. The idempotency key is a header.</summary>
public sealed record ReviewTaskInput(string? Type, DateOnly? DueOn, IReadOnlyList<int>? ReviewerIds, ComplianceScope? Scope, string? Notes);

public sealed record ComplianceShareInput(IReadOnlyList<int>? UserIds, ComplianceScope? Scope);

public static class ReviewTaskFields
{
    public const string Type = "type";
    public const string DueOn = "dueOn";
    public const string ReviewerIds = "reviewerIds";
    public const string Notes = "notes";
    public const string UserIds = "userIds";
}

/// <summary>What the store reads.</summary>
public sealed record ReviewTaskRow(ReviewTask Task, IReadOnlyList<string> Reviewers, string? ScheduledBy);

/// <param name="Overdue">Open, and its day has passed.</param>
/// <param name="CanClose">The viewer is a reviewer, or scheduled it, and it is open.</param>
public sealed record ReviewTaskView(
    int Id,
    uint Version,
    DateOnly DueOn,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ReviewTaskStatus>))] ReviewTaskStatus Status,
    bool Overdue,
    IReadOnlyList<string> Reviewers,
    string? ScheduledBy,
    DateTimeOffset ScheduledAt,
    ComplianceScope Scope,
    string? Notes,
    bool CanClose);

/// <param name="Next">The earliest open one, for the banner.</param>
public sealed record ReviewTaskListView(IReadOnlyList<ReviewTaskView> Items, ReviewTaskView? Next);

/// <summary>Who can be chosen.</summary>
public sealed record ReviewPeopleView(IReadOnlyList<NamedReference> Users);

public sealed record ComplianceShareView(ComplianceScope Scope);

public interface IReviewTasks
{
    /// <summary>Null for a type that isn't known, or not built yet.</summary>
    Task<ReviewTaskListView?> ListAsync(string? type, CancellationToken cancellationToken);

    /// <summary>Everyone who can open the report, the viewer included.</summary>
    Task<ReviewPeopleView> ReviewersAsync(CancellationToken cancellationToken);

    Task<RecordUpdateResult> ScheduleAsync(ReviewTaskInput input, string? idempotencyKey, CancellationToken cancellationToken);

    /// <param name="done">False cancels it.</param>
    Task<RecordUpdateResult> CloseAsync(int id, uint? version, bool done, CancellationToken cancellationToken);

    /// <summary>Everyone else who can open the report.</summary>
    Task<ReviewPeopleView> RecipientsAsync(CancellationToken cancellationToken);

    Task<RecordUpdateResult> ShareAsync(ComplianceShareInput input, CancellationToken cancellationToken);

    /// <summary>Null unless it was shared with the viewer, or by them.</summary>
    Task<ComplianceShareView?> SharedAsync(int id, CancellationToken cancellationToken);
}

public sealed class ReviewTaskService(
    IComplianceStore store, IWorkingCalendars calendars, ICurrentClient currentClient, ICurrentUser currentUser, TimeProvider clock) : IReviewTasks
{
    public const string TypeCode = "compliance";
    public const string ChooseType = "Use compliance.";
    public const string ChooseDate = "Choose today or a later date.";
    public static readonly string ChooseReviewers = $"Choose 1 to {ReviewTask.MaxReviewers} reviewers from the list.";
    public static readonly string ChooseUsers = $"Choose 1 to {ComplianceShare.MaxUsers} users from the list.";

    public async Task<ReviewTaskListView?> ListAsync(string? type, CancellationToken cancellationToken)
    {
        if (!IsCompliance(type))
        {
            return null;
        }

        var (userId, today) = (UserId, await TodayAsync(cancellationToken));
        var items = (await store.ReviewsAsync(ReviewTaskType.Compliance, cancellationToken)).Select(r => new ReviewTaskView(
            r.Task.Id, r.Task.Version, r.Task.DueOn, r.Task.Status, r.Task.IsOpen && r.Task.DueOn < today, r.Reviewers, r.ScheduledBy, r.Task.ScheduledAt,
            ComplianceScope.Stored(r.Task.Scope), r.Task.Notes, r.Task.IsOpen && MayClose(r.Task, userId))).ToList();
        return new ReviewTaskListView(items, items.FirstOrDefault(i => i.Status == ReviewTaskStatus.Open));
    }

    public async Task<ReviewPeopleView> ReviewersAsync(CancellationToken cancellationToken) => new(await store.ReadersAsync(cancellationToken));

    public async Task<ReviewPeopleView> RecipientsAsync(CancellationToken cancellationToken) =>
        new([.. (await store.ReadersAsync(cancellationToken)).Where(u => u.Id != UserId)]);

    public async Task<RecordUpdateResult> ScheduleAsync(ReviewTaskInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (!Guid.TryParseExact(idempotencyKey?.Trim(), "D", out var key) || key == Guid.Empty)
        {
            errors.Add(RecordUpdateFields.IdempotencyKey, RecordUpdateService.KeyRequired);
        }

        if (!IsCompliance(input.Type))
        {
            errors.Add(ReviewTaskFields.Type, ChooseType);
        }

        var today = await TodayAsync(cancellationToken);
        if (input.DueOn is not { } due || due < today)
        {
            errors.Add(ReviewTaskFields.DueOn, ChooseDate);
        }

        var notes = RecordDraftRules.Text(input.Notes, ReviewTask.NotesMaxLength, ReviewTaskFields.Notes, errors);
        var scope = CheckScope(input.Scope, today, errors);
        var reviewers = input.ReviewerIds?.Distinct().Order().ToArray() ?? [];
        if (reviewers.Length is 0 or > ReviewTask.MaxReviewers || !await AreReadersAsync(reviewers, cancellationToken))
        {
            errors.Add(ReviewTaskFields.ReviewerIds, ChooseReviewers);
        }

        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        var asked = new ReviewTask
        {
            ClientId = ClientId,
            Type = ReviewTaskType.Compliance,
            Scope = scope!.ToJson(),
            DueOn = input.DueOn!.Value,
            ReviewerIds = reviewers,
            Notes = notes,
            ScheduledBy = UserId,
            ScheduledAt = clock.GetUtcNow(),
            IdempotencyKey = key,
        };
        var (saved, existing) = await store.AddReviewAsync(asked, cancellationToken);
        if (!existing)
        {
            return new RecordUpdateResult(RecordUpdateOutcome.Done, saved.Id);
        }

        return saved.ScheduledBy == asked.ScheduledBy && saved.DueOn == asked.DueOn && saved.Notes == asked.Notes
            && saved.ReviewerIds.SequenceEqual(asked.ReviewerIds) && ComplianceScope.Stored(saved.Scope) == scope
            ? new RecordUpdateResult(RecordUpdateOutcome.Replayed, saved.Id)
            : Conflict(RecordUpdateCodes.KeyReused);
    }

    public async Task<RecordUpdateResult> CloseAsync(int id, uint? version, bool done, CancellationToken cancellationToken)
    {
        if (version is null)
        {
            var errors = new FieldErrors();
            errors.Add(RecordUpdateFields.Version, RecordUpdateService.VersionRequired);
            return Invalid(errors);
        }

        if (await store.FindReviewAsync(id, cancellationToken) is not { } review)
        {
            return RecordUpdateResult.NotFound;
        }

        if (!MayClose(review, UserId))
        {
            return new RecordUpdateResult(RecordUpdateOutcome.Refused, id, MissingPermission: Permissions.CrewRecordsScheduleReview);
        }

        if (!review.IsOpen)
        {
            return Conflict(RecordUpdateCodes.Closed);
        }

        if (review.Version != version)
        {
            return Conflict(RecordUpdateCodes.StaleVersion);
        }

        if (done)
        {
            review.Complete(UserId, clock.GetUtcNow());
        }
        else
        {
            review.Cancel(UserId, clock.GetUtcNow());
        }

        return await store.SaveAsync(cancellationToken) ? new RecordUpdateResult(RecordUpdateOutcome.Done, id) : Conflict(RecordUpdateCodes.StaleVersion);
    }

    public async Task<RecordUpdateResult> ShareAsync(ComplianceShareInput input, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var scope = CheckScope(input.Scope, await TodayAsync(cancellationToken), errors);
        var users = input.UserIds?.Distinct().Order().ToArray() ?? [];
        if (users.Length is 0 or > ComplianceShare.MaxUsers || users.Contains(UserId) || !await AreReadersAsync(users, cancellationToken))
        {
            errors.Add(ReviewTaskFields.UserIds, ChooseUsers);
        }

        return errors.IsEmpty
            ? new RecordUpdateResult(RecordUpdateOutcome.Done, await store.AddShareAsync(
                new ComplianceShare { ClientId = ClientId, Scope = scope!.ToJson(), UserIds = users, SharedBy = UserId, SharedAt = clock.GetUtcNow() }, cancellationToken))
            : Invalid(errors);
    }

    public async Task<ComplianceShareView?> SharedAsync(int id, CancellationToken cancellationToken) =>
        await store.FindShareAsync(id, cancellationToken) is { } share && (share.SharedBy == UserId || share.UserIds.Contains(UserId))
            ? new ComplianceShareView(ComplianceScope.Stored(share.Scope))
            : null;

    private int ClientId => currentClient.ClientId ?? throw new InvalidOperationException("Reviews need a client.");

    private int UserId => currentUser.UserId ?? throw new InvalidOperationException("Reviews need a user.");

    private static bool MayClose(ReviewTask review, int userId) => review.ScheduledBy == userId || review.ReviewerIds.Contains(userId);

    private static bool IsCompliance(string? type) => string.Equals(type?.Trim(), TypeCode, StringComparison.OrdinalIgnoreCase);

    private static ComplianceScope? CheckScope(ComplianceScope? scope, DateOnly today, FieldErrors errors) =>
        ComplianceFilter.Create(scope ?? new ComplianceScope(), today, errors)?.Tidy(scope ?? new ComplianceScope());

    private async Task<bool> AreReadersAsync(int[] ids, CancellationToken cancellationToken) =>
        !ids.Except((await store.ReadersAsync(cancellationToken)).Select(u => u.Id)).Any();

    private async Task<DateOnly> TodayAsync(CancellationToken cancellationToken) => (await calendars.GetAsync(cancellationToken)).DateOf(clock.GetUtcNow());

    private static RecordUpdateResult Invalid(FieldErrors errors) => new(RecordUpdateOutcome.Invalid, Errors: errors.ToDictionary());

    private static RecordUpdateResult Conflict(string code) => new(RecordUpdateOutcome.Conflict, Code: code);
}
