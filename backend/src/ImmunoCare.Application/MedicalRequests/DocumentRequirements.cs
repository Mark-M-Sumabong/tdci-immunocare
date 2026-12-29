using System.Globalization;
using System.Text.Json;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// Document requirements (medical-request-document-verification.md, D1): the condition rule of a Conditional
// requirement, its evaluator, and the snapshot taken at submission. All pure.

/// <summary>The inputs a condition can test.</summary>
public static class ConditionInputs
{
    public const string Purpose = "purpose";
    public const string Package = "package";
    public const string Service = "service";
    public const string Priority = "priority";
    public const string FlagState = "flagState";
    public const string VesselType = "vesselType";
    public const string CrewAge = "crewAge";

    /// <summary>Only for crew certificate requirements (crew-medical-records.md, decision 3); unknown for a request's documents.</summary>
    public const string Rank = "rank";

    /// <summary>Only for crew certificate requirements: <c>onboard</c>, <c>joining</c> or <c>none</c>.</summary>
    public const string CrewAssignment = "crewAssignment";
}

/// <summary>The operators a clause can use: <c>in</c> and <c>notIn</c> for codes, <c>gte</c> and <c>lte</c> for <c>crewAge</c>.</summary>
public static class ConditionOperators
{
    public const string In = "in";
    public const string NotIn = "notIn";
    public const string AtLeast = "gte";
    public const string AtMost = "lte";
}

public sealed record ConditionClause(string Input, string Op, IReadOnlyList<string> Values);

/// <summary>A Conditional requirement's rule: every clause must hold. <paramref name="Note"/> names why it applies.</summary>
/// <param name="Note">A text key under <c>documents.conditions.*</c>, e.g. <c>flag-state</c>.</param>
public sealed record ConditionRule(IReadOnlyList<ConditionClause> All, string? Note)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The rule in <paramref name="json"/>; null when it is missing or not a rule (then it evaluates to Unknown).</summary>
    public static ConditionRule? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            var rule = JsonSerializer.Deserialize<ConditionRule>(json, Json);
            return rule?.All is null || rule.All.Any(c => c is null || c.Input is null || c.Op is null || c.Values is null) ? null : rule;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);
}

/// <summary>What a request offers a condition. A null input is unknown.</summary>
/// <param name="FlagState">The deployment's vessel's flag state (ISO alpha-2); null without a deployment or a flag.</param>
/// <param name="VesselType">Not in the data yet: always null.</param>
/// <param name="CrewAge">Not in the data yet (no date of birth): always null.</param>
public sealed record RequirementInputs(
    string? PurposeCode,
    string? PackageCode,
    IReadOnlyList<string> ServiceCodes,
    string? Priority,
    string? FlagState,
    string? VesselType = null,
    int? CrewAge = null,
    string? Rank = null,
    string? CrewAssignment = null);

/// <summary>Evaluates a condition rule over a request's inputs: three-valued, so a missing input never decides "Missing".</summary>
public static class ConditionEvaluator
{
    /// <summary>
    /// DoesNotApply when any clause is false; otherwise Unknown when any clause can't be decided (a missing input, or
    /// an input or operator this code doesn't know); otherwise Applies. No rule at all is Unknown: a person decides.
    /// </summary>
    public static RequirementApplicability Evaluate(ConditionRule? rule, RequirementInputs inputs)
    {
        if (rule is null)
        {
            return RequirementApplicability.Unknown;
        }

        var unknown = false;
        foreach (var clause in rule.All)
        {
            switch (Clause(clause, inputs))
            {
                case false:
                    return RequirementApplicability.DoesNotApply;
                case null:
                    unknown = true;
                    break;
            }
        }

        return unknown ? RequirementApplicability.Unknown : RequirementApplicability.Applies;
    }

    private static bool? Clause(ConditionClause clause, RequirementInputs inputs)
    {
        if (clause.Input == ConditionInputs.CrewAge)
        {
            return Age(clause, inputs.CrewAge);
        }

        if (clause.Input == ConditionInputs.Service)
        {
            return Codes(clause, inputs.ServiceCodes);
        }

        var value = clause.Input switch
        {
            ConditionInputs.Purpose => inputs.PurposeCode,
            ConditionInputs.Package => inputs.PackageCode,
            ConditionInputs.Priority => inputs.Priority,
            ConditionInputs.FlagState => inputs.FlagState,
            ConditionInputs.VesselType => inputs.VesselType,
            ConditionInputs.Rank => inputs.Rank,
            ConditionInputs.CrewAssignment => inputs.CrewAssignment,
            _ => null,
        };
        return string.IsNullOrWhiteSpace(value) ? null : Codes(clause, [value]);
    }

    /// <summary><c>in</c>: one of the values is among them; <c>notIn</c>: none is. Codes compare case-insensitively.</summary>
    private static bool? Codes(ConditionClause clause, IReadOnlyList<string> values)
    {
        var any = values.Any(v => clause.Values.Contains(v.Trim(), StringComparer.OrdinalIgnoreCase));
        return clause.Op switch
        {
            ConditionOperators.In => any,
            ConditionOperators.NotIn => !any,
            _ => null,
        };
    }

    private static bool? Age(ConditionClause clause, int? age)
    {
        if (age is not { } years || clause.Values is not [var first, ..]
            || !int.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out var limit))
        {
            return null;
        }

        return clause.Op switch
        {
            ConditionOperators.AtLeast => years >= limit,
            ConditionOperators.AtMost => years <= limit,
            _ => null,
        };
    }
}

/// <summary>A package's requirement rule as the store reads it.</summary>
/// <param name="SortOrder">The document type's display order.</param>
public sealed record RequirementRuleFacts(int DocumentTypeId, RequirementLevel Level, string? Condition, int SortOrder);

/// <summary>One row of the snapshot the submit command writes.</summary>
public sealed record RequirementSnapshotRow(int DocumentTypeId, RequirementLevel Level, string? Condition, RequirementApplicability Evaluation, int SortOrder);

/// <summary>The requirements snapshot taken at submission (D1).</summary>
public static class RequirementSnapshotBuilder
{
    /// <summary>
    /// One row per rule, in the types' order: Required and Optional apply; a Conditional one is evaluated. A type listed
    /// twice keeps its first rule.
    /// </summary>
    public static IReadOnlyList<RequirementSnapshotRow> Build(IReadOnlyList<RequirementRuleFacts> rules, RequirementInputs inputs) => rules
        .OrderBy(r => r.SortOrder)
        .ThenBy(r => r.DocumentTypeId)
        .DistinctBy(r => r.DocumentTypeId)
        .Select(r => new RequirementSnapshotRow(
            r.DocumentTypeId,
            r.Level,
            r.Level == RequirementLevel.Conditional ? r.Condition : null,
            r.Level == RequirementLevel.Conditional ? ConditionEvaluator.Evaluate(ConditionRule.Parse(r.Condition), inputs) : RequirementApplicability.Applies,
            r.SortOrder))
        .ToList();
}
