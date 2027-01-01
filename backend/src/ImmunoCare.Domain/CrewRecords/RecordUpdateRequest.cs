using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.CrewRecords;

/// <summary>
/// Somebody asked for a crew member's record to be updated (table <c>RecordUpdateRequests</c>, decision 11). One open
/// request per crew member. The reason is a code: there is no free text, so no medical detail can be typed.
/// </summary>
public sealed class RecordUpdateRequest : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int CrewMemberId { get; set; }

    /// <summary>A <see cref="RecordUpdateReason"/> code of the client.</summary>
    public required string ReasonCode { get; set; }

    public DateOnly? DueDate { get; set; }

    public int RequestedBy { get; set; }

    public DateTimeOffset RequestedAt { get; set; }

    public int AssigneeUserId { get; set; }

    public Guid IdempotencyKey { get; set; }

    public RecordUpdateStatus Status { get; private set; } = RecordUpdateStatus.Open;

    public int? ClosedBy { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>The record that fulfilled it; null when it was marked fulfilled by hand.</summary>
    public int? FulfilledByEntryId { get; private set; }

    /// <summary>Concurrency token (PostgreSQL's xmin).</summary>
    public uint Version { get; set; }

    public bool IsOpen => Status == RecordUpdateStatus.Open;

    public void Fulfil(int by, DateTimeOffset at, int? entryId = null)
    {
        Close(RecordUpdateStatus.Fulfilled, by, at);
        FulfilledByEntryId = entryId;
    }

    public void Cancel(int by, DateTimeOffset at) => Close(RecordUpdateStatus.Cancelled, by, at);

    /// <summary>Gives it to someone else, or changes when it is needed (record-requests.md, D5). Who asked doesn't change.</summary>
    public void Reassign(int assigneeUserId, DateOnly? dueDate)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException($"The update request is already {Status}.");
        }

        AssigneeUserId = assigneeUserId;
        DueDate = dueDate;
    }

    private void Close(RecordUpdateStatus status, int by, DateTimeOffset at)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException($"The update request is already {Status}.");
        }

        Status = status;
        ClosedBy = by;
        ClosedAt = at;
    }
}

/// <summary>Why an update is asked for, a client lookup. Seeded and marked for review.</summary>
public sealed class RecordUpdateReason : AuditableEntity, IClientOwned
{
    public const int CodeMaxLength = 40;
    public const int NameMaxLength = 100;

    public int ClientId { get; set; }

    public required string Code { get; set; }

    public required string Name { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;
}
