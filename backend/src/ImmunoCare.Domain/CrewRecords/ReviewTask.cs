using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.CrewRecords;

public enum ReviewTaskType
{
    Compliance,

    /// <summary>Medical History Review. Not offered before that part is approved (crew-medical-records.md, section 18).</summary>
    MedicalHistory,
}

public enum ReviewTaskStatus
{
    Open,
    Done,
    Cancelled,
}

/// <summary>
/// A review somebody planned (table <c>ReviewTasks</c>, crew-medical-records.md, H3). Overdue is worked out on read;
/// nothing runs on its own.
/// </summary>
public sealed class ReviewTask : AuditableEntity, IClientOwned
{
    public const int NotesMaxLength = 500;
    public const int MaxReviewers = 10;

    public int ClientId { get; set; }

    public ReviewTaskType Type { get; set; }

    /// <summary>The report's filters, as JSON: ids, codes and dates.</summary>
    public string Scope { get; set; } = "{}";

    public DateOnly DueOn { get; set; }

    public int[] ReviewerIds { get; set; } = [];

    /// <summary>May not hold medical details; masked in the change history because somebody might type some.</summary>
    public string? Notes { get; set; }

    public ReviewTaskStatus Status { get; private set; }

    public int ScheduledBy { get; set; }

    public DateTimeOffset ScheduledAt { get; set; }

    public int? ClosedBy { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public Guid IdempotencyKey { get; set; }

    /// <summary>Concurrency token (PostgreSQL's xmin).</summary>
    public uint Version { get; set; }

    public bool IsOpen => Status == ReviewTaskStatus.Open;

    public void Complete(int by, DateTimeOffset at) => Close(ReviewTaskStatus.Done, by, at);

    public void Cancel(int by, DateTimeOffset at) => Close(ReviewTaskStatus.Cancelled, by, at);

    private void Close(ReviewTaskStatus status, int by, DateTimeOffset at)
    {
        if (!IsOpen)
        {
            throw new InvalidOperationException($"The review is {Status}, not open.");
        }

        (Status, ClosedBy, ClosedAt) = (status, by, at);
    }
}

/// <summary>
/// The Compliance Report's filters, shown to somebody (table <c>ComplianceShares</c>, H3). It holds no figures and gives no
/// access: the reader sees the report as it is then, with their own permission.
/// </summary>
public sealed class ComplianceShare : AuditableEntity, IClientOwned
{
    public const int MaxUsers = 20;

    public int ClientId { get; set; }

    /// <summary>As in <see cref="ReviewTask.Scope"/>.</summary>
    public string Scope { get; set; } = "{}";

    public int[] UserIds { get; set; } = [];

    public int SharedBy { get; set; }

    public DateTimeOffset SharedAt { get; set; }
}
