using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.Application.CrewRecords;

// Request Record Update (crew-medical-records.md, decision 11): ask, cancel and mark fulfilled.

/// <summary>POST /api/crew-medical-records/{crewId}/update-requests. The idempotency key is a header.</summary>
public sealed record RecordUpdateInput(string? ReasonCode, DateOnly? DueDate, int? AssigneeUserId);

/// <summary>POST /api/crew-medical-records/update-requests/{id}/reassign. Both values as they should be; no date clears it.</summary>
/// <param name="Version">The version of the update request the user is looking at.</param>
public sealed record RecordUpdateReassignInput(int? AssigneeUserId, DateOnly? DueDate, uint? Version);

public static class RecordUpdateFields
{
    public const string ReasonCode = "reasonCode";
    public const string DueDate = "dueDate";
    public const string Assignee = "assigneeUserId";
    public const string Version = "version";
    public const string IdempotencyKey = "idempotencyKey";
}

/// <summary>The <c>code</c> of a 409.</summary>
public static class RecordUpdateCodes
{
    public const string AlreadyOpen = "update-request-open";
    public const string Closed = "update-request-closed";
    public const string StaleVersion = "stale-version";
    public const string KeyReused = "idempotency-key-reused";
}

public enum RecordUpdateOutcome
{
    Done,

    /// <summary>The same key already made this request: the same answer again.</summary>
    Replayed,

    Invalid,

    /// <summary>Missing, or another company's: all the same.</summary>
    NotFound,

    /// <summary>A permission is missing (<see cref="RecordUpdateResult.MissingPermission"/>), for the access log's refusal entry.</summary>
    Refused,

    /// <summary>409 with <see cref="RecordUpdateResult.Code"/>.</summary>
    Conflict,
}

/// <param name="CrewMemberId">For the access log.</param>
public sealed record RecordUpdateResult(
    RecordUpdateOutcome Outcome,
    int? Id = null,
    int? CrewMemberId = null,
    string? Code = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? MissingPermission = null)
{
    public static readonly RecordUpdateResult NotFound = new(RecordUpdateOutcome.NotFound);

    public static RecordUpdateResult Conflict(string code, int crewMemberId) => new(RecordUpdateOutcome.Conflict, CrewMemberId: crewMemberId, Code: code);
}

/// <summary>An update was asked for. Payload: ids only, not even the reason.</summary>
public sealed record CrewRecordUpdateRequestedEvent(int ClientId, int CrewMemberId, int UpdateRequestId, int AssigneeUserId)
{
    public const string Type = "CrewRecordUpdateRequested";
    public const int PayloadVersion = 1;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, Json));
}

/// <summary>The commands' database work (Infrastructure), limited to the session's company by the query filter.</summary>
public interface IRecordUpdateStore
{
    Task<IRecordUpdateSession> BeginAsync(CancellationToken cancellationToken);
}

/// <summary>One transaction. Disposing without committing rolls back.</summary>
public interface IRecordUpdateSession : IAsyncDisposable
{
    /// <summary>
    /// Locks the crew member's profile, so two people can't both open a request; the company's id, or null for an unknown,
    /// inactive or other company's crew member.
    /// </summary>
    Task<int?> LockCrewAsync(int crewMemberId, CancellationToken cancellationToken);

    Task<RecordUpdateRequest?> ByKeyAsync(Guid key, CancellationToken cancellationToken);

    Task<RecordUpdateRequest?> OpenAsync(int crewMemberId, CancellationToken cancellationToken);

    /// <summary>The request, locked for update.</summary>
    Task<RecordUpdateRequest?> FindAsync(int id, CancellationToken cancellationToken);

    Task<bool> IsActiveReasonAsync(string code, CancellationToken cancellationToken);

    /// <summary>An active user of the company who can use the wizard: view, edit and view-clinical.</summary>
    Task<bool> AssignableAsync(int userId, CancellationToken cancellationToken);

    /// <summary>Adds and saves it, so that it has its id.</summary>
    Task AddAsync(RecordUpdateRequest request, CancellationToken cancellationToken);

    /// <summary>The outbox message and the assignee's notice, in this transaction.</summary>
    /// <param name="by">Who asks or reassigns: nobody gets a notice of their own doing.</param>
    Task NotifyAsync(RecordUpdateRequest request, OutboxEvent outbox, int by, DateTimeOffset at, CancellationToken cancellationToken);

    /// <returns>False when the row changed after it was read.</returns>
    Task<bool> CommitAsync(CancellationToken cancellationToken);
}

public interface IRecordUpdateCommands
{
    Task<RecordUpdateResult> CreateAsync(int crewMemberId, RecordUpdateInput input, string? idempotencyKey, CancellationToken cancellationToken);

    /// <summary>By the requester, or anyone who can edit records.</summary>
    Task<RecordUpdateResult> CancelAsync(int id, uint? version, CancellationToken cancellationToken);

    Task<RecordUpdateResult> FulfilAsync(int id, uint? version, CancellationToken cancellationToken);

    /// <summary>By the requester, or anyone who can edit records.</summary>
    Task<RecordUpdateResult> ReassignAsync(int id, RecordUpdateReassignInput input, CancellationToken cancellationToken);
}

public sealed class RecordUpdateService(
    IRecordUpdateStore store,
    IWorkingCalendars calendars,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IRecordUpdateCommands
{
    public const string ChooseReason = "Choose why the record needs an update.";
    public const string DueDatePassed = "Choose today or a later date.";
    public const string NotAssignable = "Choose an active user who can update medical records.";
    public const string KeyRequired = "Send an Idempotency-Key header with a new UUID.";
    public const string VersionRequired = "Send the version you are looking at.";

    public async Task<RecordUpdateResult> CreateAsync(int crewMemberId, RecordUpdateInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (Missing(Permissions.CrewRecordsView, Permissions.CrewRecordsRequestUpdate) is { } missing)
        {
            return missing;
        }

        var userId = currentUser.UserId!.Value;
        var errors = new FieldErrors();
        var hasKey = Guid.TryParseExact(idempotencyKey?.Trim(), "D", out var key) && key != Guid.Empty;
        if (!hasKey)
        {
            errors.Add(RecordUpdateFields.IdempotencyKey, KeyRequired);
        }

        if (string.IsNullOrWhiteSpace(input.ReasonCode))
        {
            errors.Add(RecordUpdateFields.ReasonCode, ChooseReason);
        }

        if (input.AssigneeUserId is null)
        {
            errors.Add(RecordUpdateFields.Assignee, NotAssignable);
        }

        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        var reason = input.ReasonCode!.Trim();
        var assignee = input.AssigneeUserId!.Value;
        await using var session = await store.BeginAsync(cancellationToken);
        if (await session.LockCrewAsync(crewMemberId, cancellationToken) is not { } clientId)
        {
            return RecordUpdateResult.NotFound;
        }

        if (await session.ByKeyAsync(key, cancellationToken) is { } earlier)
        {
            return earlier.CrewMemberId == crewMemberId && earlier.RequestedBy == userId && earlier.ReasonCode == reason
                && earlier.DueDate == input.DueDate && earlier.AssigneeUserId == assignee
                ? new RecordUpdateResult(RecordUpdateOutcome.Replayed, earlier.Id, crewMemberId)
                : RecordUpdateResult.Conflict(RecordUpdateCodes.KeyReused, crewMemberId);
        }

        var now = clock.GetUtcNow();
        if (input.DueDate < (await calendars.GetAsync(cancellationToken)).DateOf(now))
        {
            errors.Add(RecordUpdateFields.DueDate, DueDatePassed);
        }

        if (!await session.IsActiveReasonAsync(reason, cancellationToken))
        {
            errors.Add(RecordUpdateFields.ReasonCode, ChooseReason);
        }

        if (!await session.AssignableAsync(assignee, cancellationToken))
        {
            errors.Add(RecordUpdateFields.Assignee, NotAssignable);
        }

        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        if (await session.OpenAsync(crewMemberId, cancellationToken) is not null)
        {
            return RecordUpdateResult.Conflict(RecordUpdateCodes.AlreadyOpen, crewMemberId);
        }

        var request = new RecordUpdateRequest
        {
            ClientId = clientId,
            CrewMemberId = crewMemberId,
            ReasonCode = reason,
            DueDate = input.DueDate,
            RequestedBy = userId,
            RequestedAt = now,
            AssigneeUserId = assignee,
            IdempotencyKey = key,
        };
        await session.AddAsync(request, cancellationToken);
        await session.NotifyAsync(request, new CrewRecordUpdateRequestedEvent(clientId, crewMemberId, request.Id, assignee).ToOutbox(), userId, now, cancellationToken);
        return await session.CommitAsync(cancellationToken)
            ? new RecordUpdateResult(RecordUpdateOutcome.Done, request.Id, crewMemberId)
            : RecordUpdateResult.Conflict(RecordUpdateCodes.StaleVersion, crewMemberId);
    }

    public Task<RecordUpdateResult> CancelAsync(int id, uint? version, CancellationToken cancellationToken) =>
        ChangeAsync(id, version, requesterMay: true, Closing((request, by, at) => request.Cancel(by, at)), cancellationToken);

    public Task<RecordUpdateResult> FulfilAsync(int id, uint? version, CancellationToken cancellationToken) =>
        ChangeAsync(id, version, requesterMay: false, Closing((request, by, at) => request.Fulfil(by, at)), cancellationToken);

    public Task<RecordUpdateResult> ReassignAsync(int id, RecordUpdateReassignInput input, CancellationToken cancellationToken)
    {
        if (input.AssigneeUserId is not { } assignee)
        {
            var errors = new FieldErrors();
            errors.Add(RecordUpdateFields.Assignee, NotAssignable);
            return Task.FromResult(Missing(Permissions.CrewRecordsView) ?? Invalid(errors));
        }

        return ChangeAsync(id, input.Version, requesterMay: true, async (session, request, by, at) =>
        {
            // What stays as it was isn't checked again: the date may have passed, and only a new assignee must be able to do it.
            var errors = new FieldErrors();
            var handedOver = assignee != request.AssigneeUserId;
            if (input.DueDate != request.DueDate && input.DueDate < (await calendars.GetAsync(cancellationToken)).DateOf(at))
            {
                errors.Add(RecordUpdateFields.DueDate, DueDatePassed);
            }

            if (handedOver && !await session.AssignableAsync(assignee, cancellationToken))
            {
                errors.Add(RecordUpdateFields.Assignee, NotAssignable);
            }

            if (!errors.IsEmpty)
            {
                return Invalid(errors);
            }

            request.Reassign(assignee, input.DueDate);
            if (handedOver)
            {
                await session.NotifyAsync(
                    request, new CrewRecordUpdateRequestedEvent(request.ClientId, request.CrewMemberId, request.Id, assignee).ToOutbox(), by, at, cancellationToken);
            }

            return null;
        }, cancellationToken);
    }

    /// <summary>Changes the locked request, or answers why it can't.</summary>
    private delegate Task<RecordUpdateResult?> Change(IRecordUpdateSession session, RecordUpdateRequest request, int by, DateTimeOffset at);

    private static Change Closing(Action<RecordUpdateRequest, int, DateTimeOffset> close) => (_, request, by, at) =>
    {
        close(request, by, at);
        return Task.FromResult<RecordUpdateResult?>(null);
    };

    private async Task<RecordUpdateResult> ChangeAsync(int id, uint? version, bool requesterMay, Change change, CancellationToken cancellationToken)
    {
        if (Missing(Permissions.CrewRecordsView) is { } missing)
        {
            return missing;
        }

        if (version is null)
        {
            var errors = new FieldErrors();
            errors.Add(RecordUpdateFields.Version, VersionRequired);
            return Invalid(errors);
        }

        var userId = currentUser.UserId!.Value;
        await using var session = await store.BeginAsync(cancellationToken);
        if (await session.FindAsync(id, cancellationToken) is not { } request)
        {
            return RecordUpdateResult.NotFound;
        }

        if (!permissions.Has(Permissions.CrewRecordsEdit) && !(requesterMay && request.RequestedBy == userId))
        {
            return new RecordUpdateResult(RecordUpdateOutcome.Refused, id, request.CrewMemberId, MissingPermission: Permissions.CrewRecordsEdit);
        }

        if (!request.IsOpen)
        {
            return RecordUpdateResult.Conflict(RecordUpdateCodes.Closed, request.CrewMemberId);
        }

        if (request.Version != version)
        {
            return RecordUpdateResult.Conflict(RecordUpdateCodes.StaleVersion, request.CrewMemberId);
        }

        if (await change(session, request, userId, clock.GetUtcNow()) is { } failure)
        {
            return failure;
        }

        return await session.CommitAsync(cancellationToken)
            ? new RecordUpdateResult(RecordUpdateOutcome.Done, id, request.CrewMemberId)
            : RecordUpdateResult.Conflict(RecordUpdateCodes.StaleVersion, request.CrewMemberId);
    }

    /// <summary>The first permission the user lacks; signed out counts as lacking it.</summary>
    private RecordUpdateResult? Missing(params string[] needed) =>
        needed.FirstOrDefault(p => currentUser.UserId is null || !permissions.Has(p)) is { } code
            ? new RecordUpdateResult(RecordUpdateOutcome.Refused, MissingPermission: code)
            : null;

    private static RecordUpdateResult Invalid(FieldErrors errors) => new(RecordUpdateOutcome.Invalid, Errors: errors.ToDictionary());
}
