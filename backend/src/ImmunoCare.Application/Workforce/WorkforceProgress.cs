using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Workforce;

/// <summary>Whether open medical requests will remove what blocks a crew member (workforce-readiness.md, section 3.4).</summary>
public enum WorkforceProgress
{
    /// <summary>Nothing under way, or what is under way leaves something blocking.</summary>
    None,

    /// <summary>It would, but its target date is after the joining date or has already passed.</summary>
    Late,

    InTime,
}

/// <param name="PurposeCode">Decides which certificates it gives when the crew member is cleared.</param>
public sealed record WorkforceRequest(int Id, MedicalRequestStage Stage, string PurposeCode, DateOnly TargetDate)
{
    /// <summary>Submitted, and not completed, rejected or cancelled.</summary>
    public static readonly IReadOnlyList<MedicalRequestStage> OpenStages =
    [
        MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, MedicalRequestStage.Scheduled,
        MedicalRequestStage.InProgress, MedicalRequestStage.ForReview,
    ];

    public bool IsOpen => OpenStages.Contains(Stage);

    /// <summary>
    /// Whether it can be expected before the joining. A target date that was missed says nothing about when it will finish,
    /// so it isn't. Always true without a joining, or with an overdue one: there is no date to be late for.
    /// </summary>
    public bool IsInTimeFor(PlannedJoining? joining, DateOnly today) =>
        joining is null || joining.IsOverdue(today) || (TargetDate >= today && TargetDate <= joining.JoiningDate);
}

/// <param name="Requests">The open requests that help with at least one blocker, the earliest target first.</param>
public sealed record WorkforceProgressResult(WorkforceProgress Progress, IReadOnlyList<WorkforceRequest> Requests)
{
    public static readonly WorkforceProgressResult Nothing = new(WorkforceProgress.None, []);
}

public static class WorkforceProgressRules
{
    /// <summary>
    /// A request helps when finalizing it would give a certificate the crew member lacks: a vaccination does nothing for a
    /// missing Fit-to-Work Clearance, so it must not hide them from Needs attention. Several requests may share the work.
    /// </summary>
    /// <param name="joining">Null, or overdue: there is no date to be late for.</param>
    public static WorkforceProgressResult Of(
        IReadOnlyCollection<WorkforceBlocker> blockers,
        IEnumerable<WorkforceRequest> requests,
        IReadOnlyCollection<CrewCertificateType> types,
        PlannedJoining? joining,
        DateOnly today)
    {
        var needed = blockers.Select(b => Needed(b, types)).ToHashSet();
        var helping = requests
            .Where(r => r.IsOpen && FinalizedRecords.CertificateTypesFor(r.PurposeCode).Any(needed.Contains))
            .OrderBy(r => r.TargetDate).ThenBy(r => r.Id)
            .ToList();
        if (helping.Count == 0)
        {
            return WorkforceProgressResult.Nothing;
        }

        bool Enough(IEnumerable<WorkforceRequest> some) => needed.IsSubsetOf(some.SelectMany(r => FinalizedRecords.CertificateTypesFor(r.PurposeCode)));
        return new WorkforceProgressResult(
            Enough(helping.Where(r => r.IsInTimeFor(joining, today))) ? WorkforceProgress.InTime : Enough(helping) ? WorkforceProgress.Late : WorkforceProgress.None,
            helping);
    }

    /// <summary>The certificate that removes the blocker. Being cleared at all takes a Fit-to-Work Clearance.</summary>
    private static string Needed(WorkforceBlocker blocker, IReadOnlyCollection<CrewCertificateType> types) =>
        blocker.CertificateTypeId is { } id
            ? types.FirstOrDefault(t => t.Id == id)?.Code ?? throw new InvalidOperationException($"The client has no certificate type {id}.")
            : StandardCrewRecords.FitToWorkClearanceCode;
}
