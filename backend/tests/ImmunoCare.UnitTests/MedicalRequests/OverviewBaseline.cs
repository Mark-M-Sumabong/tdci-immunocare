using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>
/// Fixed facts for the Overview regression test (medical-request-detail.md, A2): the overview captured for these
/// before the section refactor is in OverviewBaseline.json.
/// </summary>
internal static class OverviewBaseline
{
    public const int Requester = 7;
    public const int MedicalOfficer = 9;

    public static readonly WorkingCalendar Calendar = new(
        TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), [new DateOnly(2026, 12, 25), new DateOnly(2026, 12, 30)]);

    // Submitted Monday 7 December 2026, 09:30 Manila; approved two hours later; viewed on Wednesday at noon.
    public static readonly DateTimeOffset Submitted = new(2026, 12, 7, 9, 30, 0, TimeSpan.FromHours(8));
    public static readonly DateTimeOffset Approved = Submitted.AddHours(2);
    public static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.FromHours(8));

    public static readonly IReadOnlyList<InitialDocumentView> Documents =
        [new InitialDocumentView(31, "passport.pdf", "Passport", "application/pdf", 2048)];

    public static readonly IReadOnlyDictionary<int, string> Names =
        new Dictionary<int, string> { [Requester] = "Ana Reyes", [MedicalOfficer] = "Dr. Cruz" };

    public static readonly IReadOnlyList<string> ApproverRoles = ["Medical Officer"];

    public static readonly RequestViewerContext AsRequester = new(true, true, true, false, false);
    public static readonly RequestViewerContext AsApprover = new(false, false, false, true, true);

    private static readonly string Snapshot = SubmissionReadinessSnapshot.From(
        new ReadinessResult(true,
        [
            new ReadinessRuleResult(ReadinessRuleKeys.RequestDetails, "request-details", true, null),
            new ReadinessRuleResult(ReadinessRuleKeys.ServiceCoverage, "service-coverage", true, null),
            new ReadinessRuleResult(ReadinessRuleKeys.RequiredDocuments, "documents", true, null),
        ]),
        Submitted).ToJson();

    public static RequestDetailData Data(MedicalRequestStage stage, params StatusChangeView[] after)
    {
        IReadOnlyList<StatusChangeView> history =
            [new StatusChangeView(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted, Requester), .. after];
        return new RequestDetailData(
            1924, stage, "MR-2026-000231", "IMC-REQ-2026-000001", Requester, Requester,
            new CrewSummaryData(458, "Santos", "Jhiron", "CR-10456", "Able Seaman", true),
            new NamedReference(1, "PEME (Pre-Employment Medical Examination)"), 5,
            [new NamedReference(1, "PEME")],
            new DeploymentSummaryView("MV Pacific Star", new DateOnly(2027, 3, 1)),
            "Crewing Department", MedicalRequestKind.MedicalService, null, MedicalRequestPriority.Urgent,
            CoverageType.PartiallyCovered, 60, Submitted, new DateOnly(2026, 12, 18),
            new DateOnly(2026, 12, 15), "HealthFirst Medical Center", 3, null, Snapshot, history);
    }

    private static StatusChangeView To(MedicalRequestStage from, MedicalRequestStage to, DateTimeOffset at) =>
        new(from, to, at, MedicalOfficer);

    /// <summary>Every status that keeps today's cards (the first five, for Rejected), as the requester and an approver.</summary>
    public static IEnumerable<(string Name, RequestDetailData Data, RequestViewerContext Viewer)> Cases()
    {
        var approved = To(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, Approved);
        var scheduled = To(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, Approved.AddHours(3));
        foreach (var (who, viewer) in new[] { ("requester", AsRequester), ("approver", AsApprover) })
        {
            yield return ($"PendingApproval/{who}", Data(MedicalRequestStage.PendingApproval), viewer);
            yield return ($"Scheduled/{who}", Data(MedicalRequestStage.Scheduled, approved, scheduled), viewer);
            yield return ($"Cancelled/{who}", Data(MedicalRequestStage.Cancelled,
                To(MedicalRequestStage.PendingApproval, MedicalRequestStage.Cancelled, Approved)), viewer);
            yield return ($"Rejected/{who}", Data(MedicalRequestStage.Rejected,
                To(MedicalRequestStage.PendingApproval, MedicalRequestStage.Rejected, Approved)), viewer);
        }
    }
}
