using System.Text.Json;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// The process definition (medical-request-process-tracking.md, D1): its steps, the validator, the standard seed and
// the snapshot's JSON. Pure.

/// <summary>A step as a definition holds it, and as the snapshot keeps it.</summary>
/// <param name="Key">One of <see cref="RequestMilestones"/>' keys, in the workflow's order.</param>
/// <param name="ResponsibleRole">A display label (D4).</param>
/// <param name="TargetWorkingDays">Working days, in halves.</param>
public sealed record ProcessStep(
    string Key,
    string Name,
    string ResponsibleRole,
    decimal TargetWorkingDays,
    string Description,
    string StartsWhen);

/// <summary>The definition's rules. The six steps are fixed (D1): only their texts, owners and targets change.</summary>
public static class ProcessDefinitionRules
{
    /// <summary>The step keys, in order: the six milestones.</summary>
    public static readonly IReadOnlyList<string> Keys = RequestMilestones.All.Select(m => m.Key).ToList();

    /// <summary>The steps counted from approval (D2): Clinic Scheduling onward.</summary>
    public const int FirstApprovalStep = 2;

    /// <summary>What is wrong with <paramref name="steps"/>; empty when they are valid.</summary>
    /// <param name="slaTargetWorkingDays">The purpose's SLA target: the steps after approval may add up to no more (D2).</param>
    public static IReadOnlyList<string> Validate(IReadOnlyList<ProcessStep> steps, int slaTargetWorkingDays)
    {
        var errors = new List<string>();
        if (!steps.Select(s => s.Key).SequenceEqual(Keys, StringComparer.Ordinal))
        {
            errors.Add($"The steps must be exactly {string.Join(", ", Keys)}, in that order.");
            return errors;
        }

        foreach (var step in steps)
        {
            Text(step.Key, "name", step.Name, ProcessDefinitionStep.NameMaxLength, errors);
            Text(step.Key, "responsible role", step.ResponsibleRole, ProcessDefinitionStep.ResponsibleRoleMaxLength, errors);
            Text(step.Key, "description", step.Description, ProcessDefinitionStep.DescriptionMaxLength, errors);
            Text(step.Key, "starts when", step.StartsWhen, ProcessDefinitionStep.StartsWhenMaxLength, errors);
            if (step.TargetWorkingDays is < 0m or > ProcessDefinitionStep.MaxTargetWorkingDays || step.TargetWorkingDays * 2m % 1m != 0m)
            {
                errors.Add($"{step.Key}: the target must be 0 to {ProcessDefinitionStep.MaxTargetWorkingDays} working days, in halves.");
            }
        }

        var afterApproval = steps.Skip(FirstApprovalStep).Sum(s => s.TargetWorkingDays);
        if (afterApproval > slaTargetWorkingDays)
        {
            errors.Add($"The steps after approval add up to {afterApproval} working days, more than the SLA target of {slaTargetWorkingDays}.");
        }

        return errors;
    }

    private static void Text(string key, string field, string value, int max, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > max)
        {
            errors.Add($"{key}: the {field} must be 1 to {max} characters.");
        }
    }
}

/// <summary>The seeded definition (D1): PEME's own and the client default, both flagged for business review.</summary>
public static class StandardProcessDefinition
{
    public static readonly IReadOnlyList<ProcessStep> Steps =
    [
        new(RequestMilestones.Created, "Request Created", "HR – Planning & Deployment", 0.5m,
            "HR prepares and submits the request with the crew member's details and documents.", "When the request is drafted"),
        new(RequestMilestones.Approved, "Approval", "Medical Officer", 1m,
            "An approver reviews the request and its documents and approves it for scheduling.", "After the request is submitted"),
        new(RequestMilestones.ClinicScheduled, "Clinic Scheduling", "Clinic / Medical Provider", 1m,
            "The clinic confirms the appointment date, time and facility.", "After approval"),
        new(RequestMilestones.MedicalExamination, "Medical Examination", "Clinic / Medical Provider", 1m,
            "The crew member attends the clinic for the examination and tests.", "At the scheduled clinic visit"),
        new(RequestMilestones.ResultsClearance, "Results & Clearance", "Clinic / Medical Officer", 1m,
            "The clinic records the results and the medical officer reviews the clearance.", "After the examination, when the clinic sends the results"),
        new(RequestMilestones.FitToWork, "Fit-to-Work / Final", "HR – Planning & Deployment", 0.5m,
            "HR finalizes the request and releases the fit-to-work result.", "After the results are reviewed"),
    ];

    /// <summary>The purposes seeded with their own definition, besides the client default.</summary>
    public static readonly IReadOnlyList<string> PurposeCodes = [StandardLookups.PemeCode];
}

/// <summary>The snapshot's <c>jsonb</c>: the steps, in order.</summary>
public static class ProcessSnapshotJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Write(IReadOnlyList<ProcessStep> steps) => JsonSerializer.Serialize(steps, Options);

    /// <summary>The steps; null when the JSON isn't six valid steps (the tab then uses the standard ones).</summary>
    public static IReadOnlyList<ProcessStep>? Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var steps = JsonSerializer.Deserialize<List<ProcessStep>>(json, Options);
            return steps is not null && steps.Select(s => s.Key).SequenceEqual(ProcessDefinitionRules.Keys, StringComparer.Ordinal) ? steps : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
