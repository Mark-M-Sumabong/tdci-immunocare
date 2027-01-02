using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.CrewRecords;

// Requirements, certificate statuses, compliance and readiness (crew-medical-records.md, decision 3). All pure; the
// clock is passed in as the client's date.

/// <summary>The codes of the matrix's <c>crewAssignment</c> input and of the hub's Vessel / Assignment column.</summary>
public static class CrewAssignments
{
    public const string Onboard = "onboard";
    public const string Joining = "joining";
    public const string None = "none";

    /// <summary>Never "shore-based": nothing in the data says so (decision 4).</summary>
    public static string Of(DeploymentStatus? currentDeployment) => currentDeployment switch
    {
        DeploymentStatus.Onboard => Onboard,
        DeploymentStatus.Planned => Joining,
        _ => None,
    };
}

/// <summary>What a crew member offers the matrix's conditions. Null is unknown.</summary>
/// <param name="VesselType">Not in the data yet: always null.</param>
public sealed record CrewRequirementInputs(string? Rank, string? Assignment, string? FlagState, string? VesselType = null);

/// <param name="Applies">False: it can't be decided yet ("To be confirmed"), so it doesn't count.</param>
public sealed record ResolvedRequirement(int CertificateTypeId, bool IsCritical, bool Applies);

public static class CertificateRequirements
{
    /// <summary>
    /// The certificate types this crew member needs, one row per type. A type with several rules applies when any does,
    /// and is critical when any applying rule is. Rules that don't apply are left out.
    /// </summary>
    public static IReadOnlyList<ResolvedRequirement> Resolve(IEnumerable<CertificateRequirement> matrix, CrewRequirementInputs inputs) =>
    [
        .. matrix.Where(r => r.IsActive)
            .Select(r => (Rule: r, Applicability: Evaluate(r.Condition, inputs)))
            .Where(r => r.Applicability != RequirementApplicability.DoesNotApply)
            .GroupBy(r => r.Rule.CertificateTypeId)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var applying = g.Where(r => r.Applicability == RequirementApplicability.Applies).ToList();
                return new ResolvedRequirement(g.Key, (applying.Count > 0 ? applying : g.AsEnumerable()).Any(r => r.Rule.IsCritical), applying.Count > 0);
            }),
    ];

    private static RequirementApplicability Evaluate(string? condition, CrewRequirementInputs inputs) =>
        condition is null
            ? RequirementApplicability.Applies
            : ConditionEvaluator.Evaluate(
                ConditionRule.Parse(condition),
                new RequirementInputs(null, null, [], null, inputs.FlagState, inputs.VesselType, null, inputs.Rank, inputs.Assignment));
}

/// <summary>One line of the preview's Certificates &amp; Clearances: a certificate in use, or a requirement without one.</summary>
/// <param name="Certificate">Null when missing.</param>
/// <param name="Required">Counts towards compliance.</param>
/// <param name="ToBeConfirmed">A rule might require it, but the crew data doesn't say yet.</param>
/// <param name="HasProblem">A certificate exists, but its outcome isn't acceptable. Clinical.</param>
public sealed record CertificateLine(
    int CertificateTypeId, CertificateStatus Status, CrewCertificate? Certificate, bool Required, bool IsCritical, bool ToBeConfirmed, bool HasProblem);

/// <summary>A usable certificate, as far as compliance needs it.</summary>
public readonly record struct HeldCertificate(int CertificateTypeId, DateOnly? ExpiresOn);

public static class CrewCompliance
{
    /// <summary>A certificate is Expiring from today up to and including this many days ahead.</summary>
    public const int ExpiringDays = 30;

    /// <summary>The status of a usable certificate. The expiry date is the last valid day.</summary>
    public static CertificateStatus StatusOf(DateOnly? expiresOn, DateOnly today) => expiresOn switch
    {
        null => CertificateStatus.Valid,
        { } until when until < today => CertificateStatus.Expired,
        { } until when until <= today.AddDays(ExpiringDays) => CertificateStatus.Expiring,
        _ => CertificateStatus.Valid,
    };

    /// <summary>
    /// The examination that decides the medical status: the latest active one that says something about fitness, by exam
    /// date. Of two on the same day the stricter outcome decides, whichever was finalized last, so an older result can't
    /// lift a restriction; correcting the stricter record does. Only then does the one confirmed last count.
    /// </summary>
    public static MedicalRecordEntry? CurrentExam(IEnumerable<MedicalRecordEntry> entries) => entries
        .Where(e => e.IsActiveExam && e.DecidesStatus)
        .OrderByDescending(e => e.ExamDate).ThenByDescending(e => StrictnessOf(e.Outcome)).ThenByDescending(e => e.ConfirmedAt).ThenByDescending(e => e.Id)
        .FirstOrDefault();

    /// <summary>How much an outcome holds a crew member back, for exams on the same day. Higher is stricter.</summary>
    public static int StrictnessOf(FitnessOutcome? outcome) => outcome switch
    {
        FitnessOutcome.Unfit => 3,
        FitnessOutcome.Pending => 2,
        FitnessOutcome.FitWithRestrictions => 1,
        _ => 0,
    };

    /// <summary>What the profile stores: only what a change to the records, requirements or assignment can move.</summary>
    /// <param name="fitToWorkTypeId">The client's Fit-to-Work Clearance type.</param>
    public static CrewRecordFacts Facts(
        MedicalRecordEntry? currentExam,
        IReadOnlyCollection<CrewCertificate> certificates,
        IReadOnlyCollection<ResolvedRequirement> requirements,
        int? fitToWorkTypeId) =>
        FactsOf(currentExam?.Outcome, [.. certificates.Where(c => c.IsUsable).Select(c => new HeldCertificate(c.CertificateTypeId, c.ExpiresOn))], requirements, fitToWorkTypeId);

    /// <summary>The same from what counts on a day, for the hub's trends.</summary>
    /// <param name="outcome">Null without an examination.</param>
    public static CrewRecordFacts FactsOf(
        FitnessOutcome? outcome, IReadOnlyCollection<HeldCertificate> usable, IReadOnlyCollection<ResolvedRequirement> requirements, int? fitToWorkTypeId)
    {
        bool Missing(bool critical) => requirements.Any(r => r.Applies && r.IsCritical == critical && Best(usable, r.CertificateTypeId) is null);
        DateOnly? Expiry(bool critical) => requirements
            .Where(r => r.Applies && r.IsCritical == critical)
            .Select(r => Best(usable, r.CertificateTypeId)?.ExpiresOn)
            .Min();

        return new CrewRecordFacts(
            RecordOutcomes.StatusOf(outcome),
            Missing(critical: true),
            Missing(critical: false),
            Expiry(critical: true),
            Expiry(critical: false),
            usable.Select(c => c.ExpiresOn).Min(),
            fitToWorkTypeId is { } type ? Best(usable, type)?.ExpiresOn : null);
    }

    /// <summary>Non-Compliant, else Action Required, else Compliant.</summary>
    public static RecordCompliance ComplianceOf(CrewRecordFacts facts, DateOnly today)
    {
        if (facts.CriticalMissing || facts.CriticalExpiry < today)
        {
            return RecordCompliance.NonCompliant;
        }

        var soon = today.AddDays(ExpiringDays);
        return facts.NonCriticalMissing || facts.CriticalExpiry <= soon || facts.NonCriticalExpiry <= soon
            ? RecordCompliance.ActionRequired
            : RecordCompliance.Compliant;
    }

    /// <summary>
    /// The Compliance Report's four exclusive categories (H1). Compliant and Non-Compliant are the engine's; its Action
    /// Required is split by whether something is already wrong or only about to expire.
    /// </summary>
    public static ComplianceCategory CategoryOf(CrewRecordFacts facts, DateOnly today) => ComplianceOf(facts, today) switch
    {
        RecordCompliance.NonCompliant => ComplianceCategory.NonCompliant,
        RecordCompliance.Compliant => ComplianceCategory.Compliant,
        _ when facts.NonCriticalMissing || facts.NonCriticalExpiry < today => ComplianceCategory.ActionRequired,
        _ => ComplianceCategory.ExpiringSoon,
    };

    /// <summary>Deployment readiness, checked in the order of decision 3.</summary>
    public static ClearanceReadiness ReadinessOf(CrewRecordFacts facts, DateOnly today) => facts switch
    {
        { MedicalStatus: not (CrewMedicalStatus.FitToWork or CrewMedicalStatus.FitWithRestrictions) } => ClearanceReadiness.NotReady,
        _ when facts.CriticalExpiry < today => ClearanceReadiness.Expired,
        { CriticalMissing: true } => ClearanceReadiness.NotReady,
        { MedicalStatus: CrewMedicalStatus.FitWithRestrictions } => ClearanceReadiness.ReadyWithRestrictions,
        _ => ClearanceReadiness.ReadyForOnboarding,
    };

    /// <summary>The Valid Clearances tile: a Fit-to-Work Clearance valid today.</summary>
    public static bool HasValidClearance(CrewRecordFacts facts, DateOnly today) => facts.ClearanceValidUntil >= today;

    /// <summary>The Expiring Soon tile: a required certificate that expires within 30 days, and hasn't expired yet.</summary>
    public static bool IsExpiringSoon(IEnumerable<CertificateLine> lines) => lines.Any(l => l.Required && l.Status == CertificateStatus.Expiring);

    /// <summary>
    /// The crew member's certificates in use, and what is missing. The order is the types' ids; the reader sorts by name or
    /// order. A certificate with a problem is a Missing line that still carries it, for clinical readers.
    /// </summary>
    public static IReadOnlyList<CertificateLine> Lines(
        IReadOnlyCollection<CrewCertificate> certificates, IReadOnlyCollection<ResolvedRequirement> requirements, DateOnly today)
    {
        var lines = new List<CertificateLine>();
        var current = certificates.Where(c => c.State == CertificateState.Current).ToList();
        foreach (var type in current.Select(c => c.CertificateTypeId).Union(requirements.Select(r => r.CertificateTypeId)).Order())
        {
            var requirement = requirements.FirstOrDefault(r => r.CertificateTypeId == type);
            var (required, critical, unsure) = (requirement?.Applies == true, requirement is { Applies: true, IsCritical: true }, requirement is { Applies: false });
            var held = current.Where(c => c.CertificateTypeId == type).ToList();
            if (held.Count == 0)
            {
                lines.Add(new CertificateLine(type, CertificateStatus.Missing, null, required, critical, unsure, HasProblem: false));
            }

            lines.AddRange(held.OrderByDescending(c => c.IssuedOn).ThenByDescending(c => c.Id).Select(c => new CertificateLine(
                type, c.IsUsable ? StatusOf(c.ExpiresOn, today) : CertificateStatus.Missing, c, required, critical, unsure, HasProblem: !c.IsUsable)));
        }

        return lines;
    }

    /// <summary>
    /// The lines as someone without clinical access reads them. A certificate with a problem reads exactly like having none:
    /// one Missing line when its type is needed, nothing otherwise.
    /// </summary>
    public static IEnumerable<CertificateLine> WithoutProblems(IEnumerable<CertificateLine> lines) =>
        lines.GroupBy(l => l.CertificateTypeId).SelectMany(ofType => ofType.Any(l => !l.HasProblem)
            ? ofType.Where(l => !l.HasProblem)
            : ofType.Where(l => l.Required || l.ToBeConfirmed).Take(1).Select(l => l with { Certificate = null, HasProblem = false }));

    /// <summary>The certificate that meets a requirement longest: one without an expiry, else the latest expiry.</summary>
    public static HeldCertificate? Best(IEnumerable<HeldCertificate> usable, int typeId) => usable
        .Where(c => c.CertificateTypeId == typeId)
        .Select(c => (HeldCertificate?)c)
        .MaxBy(c => c!.Value.ExpiresOn ?? DateOnly.MaxValue);
}
