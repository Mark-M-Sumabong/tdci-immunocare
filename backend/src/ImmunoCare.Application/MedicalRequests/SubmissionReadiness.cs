using System.Text.Json.Serialization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>The rule keys of the readiness check (section 13.9). Stored by the browser's texts: never rename one.</summary>
public static class ReadinessRuleKeys
{
    public const string RequestDetails = "request-details";
    public const string ServiceCoverage = "service-coverage";
    public const string ClinicSchedule = "clinic-schedule";
    public const string ClinicActive = "clinic-active";
    public const string SlotAvailable = "slot-available";
    public const string RequiredDocuments = "required-documents";
    public const string CompanyRequirements = "company-requirements";
    public const string RemarksLength = "remarks-length";
}

/// <summary>The wizard step a rule belongs to: the browser's names for the draft's parts.</summary>
public static class ReadinessSteps
{
    public const string RequestDetails = "requestDetails";
    public const string ServiceCoverage = "serviceCoverage";
    public const string ClinicSchedule = "clinicSchedule";
    public const string ReviewAttach = "reviewAttach";
}

/// <summary>The chosen appointment slot, judged now with the bookings of other requests.</summary>
public enum ChosenSlotStatus
{
    /// <summary>No clinic, date or time yet.</summary>
    NotChosen,

    Available,
    Full,
    Past,

    /// <summary>The clinic doesn't have that slot on that day (any more).</summary>
    NotASlot,
}

/// <summary>
/// Everything the readiness rules judge, gathered once by <see cref="SubmissionReadinessService"/> from the saved
/// draft. Each step's errors come from that step's own advance-mode rules, so the check never disagrees with Next.
/// </summary>
/// <param name="RequestDetailsErrors">Step 1's rules on the saved values (remarks left to <see cref="RemarksLengthRule"/>).</param>
/// <param name="ServiceCoverageErrors">Step 2's advance rules on the saved values.</param>
/// <param name="ClinicScheduleErrors">Step 3's advance rules on the saved values, without slot capacity.</param>
/// <param name="ServiceTypeIds">Step 2's selected service types.</param>
/// <param name="Remarks">The remarks being judged: the saved ones, or those about to be saved.</param>
public sealed record ReadinessFacts(
    IReadOnlyDictionary<string, string[]> RequestDetailsErrors,
    IReadOnlyDictionary<string, string[]> ServiceCoverageErrors,
    IReadOnlyDictionary<string, string[]> ClinicScheduleErrors,
    ClinicFacts? Clinic,
    IReadOnlyCollection<int> ServiceTypeIds,
    ChosenSlotStatus Slot,
    RequiredDocumentsView RequiredDocuments,
    string? Remarks);

/// <summary>One rule's outcome (GET .../drafts/{id}/readiness).</summary>
/// <param name="Step">Where to fix it: one of <see cref="ReadinessSteps"/>.</param>
/// <param name="Message">English, from the API; null when the rule passed.</param>
public sealed record ReadinessRuleResult(string Key, string Step, bool Passed, string? Message)
{
    /// <summary>Required documents only: how many required types have an included attachment.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Attached { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Required { get; init; }

    /// <summary>Required documents only: the codes of the missing types.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Missing { get; init; }

    public static ReadinessRuleResult Pass(string key, string step) => new(key, step, true, null);
}

/// <summary>The readiness check's answer: ready only when every rule passed.</summary>
public sealed record ReadinessResult(bool Ready, IReadOnlyList<ReadinessRuleResult> Rules)
{
    public IEnumerable<ReadinessRuleResult> Failed => Rules.Where(r => !r.Passed);
}

/// <summary>One readiness rule: small, and judged on <see cref="ReadinessFacts"/> alone so it can be tested by itself.</summary>
public interface IReadinessRule
{
    ReadinessRuleResult Evaluate(ReadinessFacts facts);
}

/// <summary>Step 1 passes its rules on the saved values: crew member still active, target date not past, and so on.</summary>
public sealed class RequestDetailsRule : IReadinessRule
{
    public const string Message = "Complete the request details (Step 1).";

    public ReadinessRuleResult Evaluate(ReadinessFacts facts) => facts.RequestDetailsErrors.Count == 0
        ? ReadinessRuleResult.Pass(ReadinessRuleKeys.RequestDetails, ReadinessSteps.RequestDetails)
        : new(ReadinessRuleKeys.RequestDetails, ReadinessSteps.RequestDetails, false, Message);
}

/// <summary>Step 2 passes its advance rules.</summary>
public sealed class ServiceCoverageRule : IReadinessRule
{
    public const string Message = "Complete the services and coverage (Step 2).";

    public ReadinessRuleResult Evaluate(ReadinessFacts facts) => facts.ServiceCoverageErrors.Count == 0
        ? ReadinessRuleResult.Pass(ReadinessRuleKeys.ServiceCoverage, ReadinessSteps.ServiceCoverage)
        : new(ReadinessRuleKeys.ServiceCoverage, ReadinessSteps.ServiceCoverage, false, Message);
}

/// <summary>
/// Step 3 passes its advance rules (clinic, date and time chosen, warnings acknowledged, …). Slot capacity is
/// <see cref="SlotAvailableRule"/>'s, and "complete Step 2 first" is <see cref="ServiceCoverageRule"/>'s.
/// </summary>
public sealed class ClinicScheduleRule : IReadinessRule
{
    public const string Message = "Complete the clinic and schedule (Step 3).";

    public ReadinessRuleResult Evaluate(ReadinessFacts facts) =>
        facts.ClinicScheduleErrors.Keys.All(k => k == ClinicScheduleFields.ServiceTypeIds)
            ? ReadinessRuleResult.Pass(ReadinessRuleKeys.ClinicSchedule, ReadinessSteps.ClinicSchedule)
            : new(ReadinessRuleKeys.ClinicSchedule, ReadinessSteps.ClinicSchedule, false, Message);
}

/// <summary>The chosen clinic is still active and accredited and offers every selected service.</summary>
public sealed class ClinicActiveRule : IReadinessRule
{
    public const string NoClinic = "No clinic is chosen yet.";
    public const string Unavailable = "The chosen clinic is no longer available for these services. Choose another clinic.";

    public ReadinessRuleResult Evaluate(ReadinessFacts facts)
    {
        if (facts.Clinic is null)
        {
            return new(ReadinessRuleKeys.ClinicActive, ReadinessSteps.ClinicSchedule, false, NoClinic);
        }

        var offers = facts.ServiceTypeIds.All(id => facts.Clinic.ServiceTypeIds.Contains(id));
        return facts.Clinic.IsOffered && offers
            ? ReadinessRuleResult.Pass(ReadinessRuleKeys.ClinicActive, ReadinessSteps.ClinicSchedule)
            : new(ReadinessRuleKeys.ClinicActive, ReadinessSteps.ClinicSchedule, false, Unavailable);
    }
}

/// <summary>The chosen slot is still in the future, offered by the clinic, and below its capacity.</summary>
public sealed class SlotAvailableRule : IReadinessRule
{
    public const string NotChosen = "Choose an appointment date and time.";
    public const string Full = "The chosen time is now fully booked. Choose another time.";
    public const string Past = "The chosen time has passed. Choose another time.";
    public const string NotASlot = "The clinic no longer offers the chosen time. Choose another time.";

    public ReadinessRuleResult Evaluate(ReadinessFacts facts) => facts.Slot switch
    {
        ChosenSlotStatus.Available => ReadinessRuleResult.Pass(ReadinessRuleKeys.SlotAvailable, ReadinessSteps.ClinicSchedule),
        ChosenSlotStatus.Full => Fail(Full),
        ChosenSlotStatus.Past => Fail(Past),
        ChosenSlotStatus.NotASlot => Fail(NotASlot),
        _ => Fail(NotChosen),
    };

    private static ReadinessRuleResult Fail(string message) =>
        new(ReadinessRuleKeys.SlotAvailable, ReadinessSteps.ClinicSchedule, false, message);
}

/// <summary>Every document type the package requires has at least one included attachment that isn't deleted.</summary>
public sealed class RequiredDocumentsRule : IReadinessRule
{
    public ReadinessRuleResult Evaluate(ReadinessFacts facts)
    {
        var documents = facts.RequiredDocuments;
        var missing = documents.Missing;
        return new ReadinessRuleResult(
            ReadinessRuleKeys.RequiredDocuments,
            ReadinessSteps.ReviewAttach,
            missing.Count == 0,
            missing.Count == 0 ? null : $"Attach the required documents: {string.Join(", ", missing.Select(m => m.Name))}.")
        {
            Attached = documents.AttachedCount,
            Required = documents.RequiredCount,
            Missing = missing.Select(m => m.Code).ToList(),
        };
    }
}

/// <summary>
/// "Meets company package and coverage rules" (section 13.12, question 4): Step 2's package and coverage rules pass.
/// TODO(compliance-rules): real STCW and flag-state checks need data that doesn't exist yet.
/// </summary>
public sealed class CompanyRequirementsRule : IReadinessRule
{
    public const string Message = "The package or coverage doesn't meet the company's rules. Check Service & Coverage.";

    private static readonly string[] Fields =
        [ServiceCoverageFields.PackageId, ServiceCoverageFields.CoverageType, ServiceCoverageFields.CompanySharePercent];

    public ReadinessRuleResult Evaluate(ReadinessFacts facts) => Fields.Any(facts.ServiceCoverageErrors.ContainsKey)
        ? new(ReadinessRuleKeys.CompanyRequirements, ReadinessSteps.ServiceCoverage, false, Message)
        : ReadinessRuleResult.Pass(ReadinessRuleKeys.CompanyRequirements, ReadinessSteps.ServiceCoverage);
}

/// <summary>The remarks fit in <see cref="MedicalRequest.RemarksMaxLength"/> characters (after trimming).</summary>
public sealed class RemarksLengthRule : IReadinessRule
{
    public static readonly string Message = MedicalRequestDraftValidator.TooLong(MedicalRequest.RemarksMaxLength);

    public ReadinessRuleResult Evaluate(ReadinessFacts facts) => (facts.Remarks?.Trim().Length ?? 0) <= MedicalRequest.RemarksMaxLength
        ? ReadinessRuleResult.Pass(ReadinessRuleKeys.RemarksLength, ReadinessSteps.ReviewAttach)
        : new(ReadinessRuleKeys.RemarksLength, ReadinessSteps.ReviewAttach, false, Message);
}

/// <summary>
/// The readiness rules in checklist order, and how they combine: ready when every one passes. Kept in one place so
/// Step 5 can run the same check at submission.
/// </summary>
public static class SubmissionReadiness
{
    public static readonly IReadOnlyList<IReadinessRule> Rules =
    [
        new RequestDetailsRule(),
        new ServiceCoverageRule(),
        new ClinicScheduleRule(),
        new ClinicActiveRule(),
        new RequiredDocumentsRule(),
        new SlotAvailableRule(),
        new CompanyRequirementsRule(),
        new RemarksLengthRule(),
    ];

    public static ReadinessResult Evaluate(ReadinessFacts facts)
    {
        var results = Rules.Select(r => r.Evaluate(facts)).ToList();
        return new ReadinessResult(results.All(r => r.Passed), results);
    }
}

/// <summary>GET .../drafts/{id}/readiness. Implemented by <see cref="SubmissionReadinessService"/>.</summary>
public interface ISubmissionReadiness
{
    /// <summary>The check on the saved draft; null when the draft isn't visible.</summary>
    Task<ReadinessResult?> CheckAsync(int draftId, CancellationToken cancellationToken);

    /// <summary>The check with <paramref name="remarks"/> in place of the saved remarks (Next on Step 4, before saving).</summary>
    Task<ReadinessResult?> CheckAsync(int draftId, string? remarks, CancellationToken cancellationToken);
}

/// <summary>
/// Gathers <see cref="ReadinessFacts"/> from the saved draft with each step's own store and rules, then evaluates
/// <see cref="SubmissionReadiness.Rules"/>. Worked out fresh on every call; never stored.
/// </summary>
public sealed class SubmissionReadinessService(
    IMedicalRequestDraftStore drafts,
    IServiceCoverageStore serviceCoverage,
    IClinicScheduleStore clinicSchedule,
    IAttachmentStore attachments,
    TimeProvider clock,
    ClinicScheduleSettings settings) : ISubmissionReadiness
{
    public async Task<ReadinessResult?> CheckAsync(int draftId, CancellationToken cancellationToken)
    {
        var facts = await GatherAsync(draftId, remarks: null, useSavedRemarks: true, cancellationToken);
        return facts is null ? null : SubmissionReadiness.Evaluate(facts);
    }

    public async Task<ReadinessResult?> CheckAsync(int draftId, string? remarks, CancellationToken cancellationToken)
    {
        var facts = await GatherAsync(draftId, remarks, useSavedRemarks: false, cancellationToken);
        return facts is null ? null : SubmissionReadiness.Evaluate(facts);
    }

    private async Task<ReadinessFacts?> GatherAsync(int draftId, string? remarks, bool useSavedRemarks, CancellationToken cancellationToken)
    {
        var view = await drafts.GetAsync(draftId, cancellationToken);
        var attachmentDraft = view is null ? null : await attachments.GetDraftAsync(draftId, cancellationToken);
        var coverage = view is null ? null : await serviceCoverage.GetViewAsync(draftId, cancellationToken);
        var schedule = view is null ? null : await clinicSchedule.GetStoredAsync(draftId, cancellationToken);
        if (view is null || attachmentDraft is null || coverage is null || schedule is null)
        {
            return null;
        }

        var now = clock.GetUtcNow();

        // Step 1, as its PUT would check the saved values (remarks are judged by their own rule).
        var step1 = new FieldErrors();
        var today = await drafts.GetClientTodayAsync(cancellationToken);
        var step1Input = new MedicalRequestDraftInput(
            view.RequestType.ToString(), view.RequestTypeOtherText, view.CrewMember.Id, view.Purpose.Id, view.Deployment?.Id,
            view.Priority.ToString(), view.RequestingUnit.Id, view.TargetCompletionDate, Remarks: null);
        if (MedicalRequestDraftValidator.CheckShape(step1Input, today, requireVersion: false, step1) is { } parsedDraft)
        {
            MedicalRequestDraftValidator.CheckReferences(parsedDraft, await drafts.CheckReferencesAsync(parsedDraft, cancellationToken), step1);
        }

        // Step 2 in advance mode.
        var step2 = new FieldErrors();
        var parsedCoverage = new ParsedServiceCoverage(
            ServiceCoverageMode.Advance, coverage.Services.Select(s => s.ServiceTypeId).ToList(), coverage.OtherServiceText,
            coverage.Package?.Id, coverage.CoverageType, coverage.CompanySharePercent);
        if (await serviceCoverage.GetFactsAsync(draftId, parsedCoverage, cancellationToken) is { } coverageFacts)
        {
            ServiceCoverageValidator.Check(parsedCoverage, coverageFacts, step2);
        }

        // Step 3 in advance mode, without capacity; the slot is judged below with the bookings.
        var step3 = new FieldErrors();
        var parsedSchedule = new ParsedClinicSchedule(
            ClinicScheduleMode.Advance, schedule.Clinic?.Id, schedule.AppointmentDate, schedule.AppointmentStartTime, schedule.ScheduleWarningsAcknowledged);
        ClinicScheduleValidator.Check(
            parsedSchedule, new ClinicScheduleFacts(schedule.Draft, schedule.Clinic, 0), now, settings, step3, checkCapacity: false);

        return new ReadinessFacts(
            step1.ToDictionary(),
            step2.ToDictionary(),
            step3.ToDictionary(),
            schedule.Clinic,
            schedule.Draft.SelectedServiceTypeIds,
            await SlotStatusAsync(draftId, schedule, now, cancellationToken),
            await AttachmentService.RequiredDocumentsAsync(attachments, attachmentDraft, cancellationToken),
            useSavedRemarks ? view.Remarks : remarks);
    }

    private async Task<ChosenSlotStatus> SlotStatusAsync(int draftId, StoredClinicSchedule schedule, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (schedule.Clinic is not { } clinic || schedule.AppointmentDate is not { } date || schedule.AppointmentStartTime is not { } time)
        {
            return ChosenSlotStatus.NotChosen;
        }

        var bookings = await clinicSchedule.CountBookingsAsync([clinic.Id], date, date, draftId, cancellationToken);
        var slots = ClinicAvailabilityCalculator.Slots(clinic.Id, clinic.Calendar, date, bookings, LocalNow.In(clinic.Calendar.TimeZoneId, now));
        var slot = slots.FirstOrDefault(s => s.StartTime == time);
        if (slot is null)
        {
            // A past day has no slots to compare with: it is simply past.
            return date < LocalNow.In(clinic.Calendar.TimeZoneId, now).Today ? ChosenSlotStatus.Past : ChosenSlotStatus.NotASlot;
        }

        return slot.Status switch
        {
            SlotStatus.Available => ChosenSlotStatus.Available,
            SlotStatus.Full => ChosenSlotStatus.Full,
            _ => ChosenSlotStatus.Past,
        };
    }
}
