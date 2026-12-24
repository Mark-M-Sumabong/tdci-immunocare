using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Approvals;

// Edit after submission (medical-request-actions.md, Part 2, decisions 5 and 6): which field may change in which status,
// what a payload asks for, and what it would do. Pure; the preview, the submit and the final approval all use it.

/// <summary>How a field of a request may be edited in its status.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EditRule>))]
public enum EditRule
{
    /// <summary>Applied at once.</summary>
    Minor,

    /// <summary>Applied when its change request is approved.</summary>
    Material,

    /// <summary>Not editable here; <see cref="EditLock"/> says why.</summary>
    Locked,
}

/// <summary>Why a field is read-only on the Edit page.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EditLock>))]
public enum EditLock
{
    /// <summary>The clinic and appointment change with Reschedule.</summary>
    Reschedule,

    /// <summary>It decides the services, documents and readiness: cancel and submit a new request.</summary>
    NewRequest,

    /// <summary>The server works it out.</summary>
    Calculated,

    /// <summary>The Documents tab's own actions.</summary>
    Documents,

    /// <summary>The request's status no longer allows it.</summary>
    Status,
}

/// <summary>The Edit page's fields, in its order, by the API's names.</summary>
public static class EditFields
{
    public const string Priority = MedicalRequestDetailEdit.Priority;
    public const string RequestingUnitId = MedicalRequestDetailEdit.RequestingUnitId;
    public const string DeploymentId = MedicalRequestDetailEdit.DeploymentId;
    public const string Remarks = MedicalRequestDetailEdit.Remarks;
    public const string CoverageType = MedicalRequestDetailEdit.CoverageType;
    public const string CompanySharePercent = MedicalRequestDetailEdit.CompanySharePercent;
    public const string CrewMemberId = MedicalRequestFields.CrewMemberId;
    public const string RequestType = MedicalRequestFields.RequestType;
    public const string PurposeId = MedicalRequestFields.PurposeId;
    public const string ServiceTypeIds = ServiceCoverageFields.ServiceTypeIds;
    public const string PackageId = ServiceCoverageFields.PackageId;
    public const string TargetCompletionDate = MedicalRequestFields.TargetCompletionDate;
    public const string ClinicId = "clinicId";
    public const string AppointmentDate = "appointmentDate";
    public const string AppointmentStartTime = "appointmentStartTime";
    public const string Documents = "documents";

    public static readonly IReadOnlyList<string> Editable =
        [Priority, RequestingUnitId, DeploymentId, Remarks, CoverageType, CompanySharePercent];

    public static readonly IReadOnlyList<string> All =
    [
        .. Editable, CrewMemberId, RequestType, PurposeId, ServiceTypeIds, PackageId, TargetCompletionDate,
        ClinicId, AppointmentDate, AppointmentStartTime, Documents,
    ];
}

/// <summary>Decision 5's table: the one place that says what can be edited when.</summary>
public static class EditMatrix
{
    /// <param name="Lock">Set exactly when <paramref name="Rule"/> is <see cref="EditRule.Locked"/>.</param>
    public readonly record struct Cell(EditRule Rule, EditLock? Lock)
    {
        public static Cell Locked(EditLock why) => new(EditRule.Locked, why);
    }

    public static Cell Of(string field, MedicalRequestStage stage) => field switch
    {
        EditFields.ClinicId or EditFields.AppointmentDate or EditFields.AppointmentStartTime => Cell.Locked(EditLock.Reschedule),
        EditFields.CrewMemberId or EditFields.RequestType or EditFields.PurposeId or EditFields.ServiceTypeIds or EditFields.PackageId =>
            Cell.Locked(EditLock.NewRequest),
        EditFields.TargetCompletionDate => Cell.Locked(EditLock.Calculated),
        EditFields.Documents => Cell.Locked(EditLock.Documents),
        _ when !MedicalRequest.CanEdit(stage) => Cell.Locked(EditLock.Status),
        EditFields.Priority or EditFields.RequestingUnitId or EditFields.DeploymentId or EditFields.Remarks => new(EditRule.Minor, null),

        // Before approval the request's own approver still reviews the coverage as it stands.
        EditFields.CoverageType or EditFields.CompanySharePercent =>
            new(stage == MedicalRequestStage.PendingApproval ? EditRule.Minor : EditRule.Material, null),
        _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Not a field of the Edit page."),
    };
}

/// <summary>The messages the Edit form shows under a field, besides the wizard's own.</summary>
public static class EditMessages
{
    public const string SendChange = "Send the change as an object of the fields to edit.";
    public const string UnknownField = "This isn't a field of a request.";
    public const string NothingToChange = "Change at least one field.";
    public const string JustificationRequired = "Explain why this change is needed.";
    public const string ReasonUnavailable = "This reason is not available.";
    public const string AppointmentAfterJoining = "The appointment is after this vessel's joining date. Reschedule it first.";

    public static string Of(EditLock why) => why switch
    {
        EditLock.Reschedule => "Use Reschedule to change the clinic or the appointment.",
        EditLock.NewRequest => "This can't be edited. Cancel this request and create a new one.",
        EditLock.Calculated => "The target completion is calculated and can't be entered.",
        EditLock.Documents => "Use the Documents tab to add or replace documents.",
        _ => "This request can no longer be edited.",
    };
}

/// <summary>
/// What an Edit payload asks for: a JSON object with only the fields to change, so a value that isn't sent is never
/// touched (sending <c>null</c> clears the deployment or the remarks).
/// </summary>
public sealed record EditChange(
    IReadOnlyList<string> Fields,
    MedicalRequestPriority? Priority = null,
    int? RequestingUnitId = null,
    int? DeploymentId = null,
    string? Remarks = null,
    CoverageType? CoverageType = null,
    int? CompanySharePercent = null)
{
    public static readonly EditChange None = new([]);

    /// <summary>The problem with each field sent that can't be read; a locked field's value isn't read at all.</summary>
    public IReadOnlyDictionary<string, string> Problems { get; init; } = new Dictionary<string, string>();

    public bool Has(string field) => Fields.Contains(field, StringComparer.Ordinal);

    /// <summary>Null, with an error for <c>payload</c>, when it isn't an object of known fields.</summary>
    public static EditChange? Parse(JsonElement? payload, FieldErrors errors)
    {
        if (payload is not { ValueKind: JsonValueKind.Object } value)
        {
            errors.Add(ChangeRequestFields.Payload, EditMessages.SendChange);
            return null;
        }

        var sent = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        foreach (var property in value.EnumerateObject())
        {
            if (!EditFields.All.Contains(property.Name, StringComparer.Ordinal))
            {
                errors.Add(ChangeRequestFields.Payload, EditMessages.UnknownField);
                return null;
            }

            sent[property.Name] = property.Value;
        }

        var problems = new Dictionary<string, string>(StringComparer.Ordinal);
        T? Read<T>(string field, string message, Func<JsonElement, T?> read, bool nullable = false)
            where T : struct
        {
            if (!sent.TryGetValue(field, out var json) || (nullable && json.ValueKind == JsonValueKind.Null))
            {
                return null;
            }

            var result = read(json);
            if (result is null)
            {
                problems[field] = message;
            }

            return result;
        }

        static string? Text(JsonElement json) => json.ValueKind == JsonValueKind.String ? json.GetString() : null;
        static int? Id(JsonElement json) => json.ValueKind == JsonValueKind.Number && json.TryGetInt32(out var id) && id > 0 ? id : null;

        string? remarks = null;
        if (sent.TryGetValue(EditFields.Remarks, out var text) && text.ValueKind != JsonValueKind.Null)
        {
            remarks = MedicalRequestText.Normalize(Text(text));
            if (text.ValueKind != JsonValueKind.String || remarks?.Length > MedicalRequest.RemarksMaxLength)
            {
                problems[EditFields.Remarks] = MedicalRequestDraftValidator.TooLong(MedicalRequest.RemarksMaxLength);
            }
        }

        return new EditChange(
            [.. EditFields.All.Where(sent.ContainsKey)],
            Read(EditFields.Priority, MedicalRequestDraftValidator.ChoosePriority, j => MedicalRequestDraftValidator.ParseEnum<MedicalRequestPriority>(Text(j))),
            Read(EditFields.RequestingUnitId, MedicalRequestDraftValidator.ChooseRequestingUnit, Id),
            Read(EditFields.DeploymentId, MedicalRequestDraftValidator.DeploymentMismatch, Id, nullable: true),
            remarks,
            Read(EditFields.CoverageType, ServiceCoverageValidator.ChooseCoverage, j => MedicalRequestDraftValidator.ParseEnum<CoverageType>(Text(j))),
            Read<int>(
                EditFields.CompanySharePercent,
                ServiceCoverageValidator.CompanyShareRange,
                j => Id(j) is >= MedicalRequest.MinCompanySharePercent and <= MedicalRequest.MaxCompanySharePercent and var share ? share : null,
                nullable: true))
        {
            Problems = problems,
        };
    }

    /// <summary>The stored form: the same fields, in the page's order.</summary>
    public string ToJson()
    {
        var json = new JsonObject();
        foreach (var field in Fields)
        {
            json[field] = field switch
            {
                EditFields.Priority => Priority?.ToString(),
                EditFields.RequestingUnitId => RequestingUnitId,
                EditFields.DeploymentId => DeploymentId,
                EditFields.Remarks => Remarks,
                EditFields.CoverageType => CoverageType?.ToString(),
                EditFields.CompanySharePercent => CompanySharePercent,
                _ => throw new InvalidOperationException($"{field} is never stored."),
            };
        }

        return json.ToJsonString();
    }

    /// <summary>The field as text, as the API shows a value: an id, a name or a number; null when it is empty.</summary>
    public string? Value(string field) => field switch
    {
        EditFields.Priority => Priority?.ToString(),
        EditFields.RequestingUnitId => RequestingUnitId?.ToString(CultureInfo.InvariantCulture),
        EditFields.DeploymentId => DeploymentId?.ToString(CultureInfo.InvariantCulture),
        EditFields.Remarks => Remarks,
        EditFields.CoverageType => CoverageType?.ToString(),
        EditFields.CompanySharePercent => CompanySharePercent?.ToString(CultureInfo.InvariantCulture),
        _ => null,
    };
}

/// <summary>The request as an edit finds it (Infrastructure, read inside the caller's unit of work).</summary>
/// <param name="ApprovedAt">Its first approval, for the SLA due date.</param>
/// <param name="Policy">The client's coverage policy for the purpose, now.</param>
public sealed record EditableRequest(
    int Id,
    MedicalRequestStage Stage,
    uint Version,
    MedicalRequestPriority Priority,
    int RequestingUnitId,
    int? DeploymentId,
    string? Remarks,
    CoverageType? CoverageType,
    int? CompanySharePercent,
    NamedReference CrewMember,
    MedicalRequestKind RequestType,
    NamedReference Purpose,
    NamedReference? Package,
    NamedReference? Clinic,
    DateOnly? AppointmentDate,
    TimeOnly? AppointmentStartTime,
    DateOnly TargetCompletionDate,
    DateTimeOffset? RequestedAt,
    DateTimeOffset? ApprovedAt,
    int? SlaTargetWorkingDays,
    CoverageDefault? Policy)
{
    /// <summary>The editable fields' present values.</summary>
    public EditChange Values => new(EditFields.Editable, Priority, RequestingUnitId, DeploymentId, Remarks, CoverageType, CompanySharePercent);
}

/// <summary>What the ids in an edit point to.</summary>
/// <param name="UnitAvailable">The unit is the client's and active.</param>
/// <param name="DeploymentMatches">The deployment is the crew member's, and planned or on board.</param>
public sealed record EditReferences(
    string? UnitName = null, bool UnitAvailable = false, string? VesselName = null, DateOnly? JoiningDate = null, bool DeploymentMatches = false);

/// <summary>What an edit would do to a request.</summary>
/// <param name="After">Every editable field's value afterwards.</param>
/// <param name="Changed">The fields that would change, in the page's order.</param>
/// <param name="Problems">Why a field sent is refused; an edit with any is never applied.</param>
/// <param name="Material">A changed field needs approval; the whole edit then waits for it.</param>
public sealed record EditEvaluation(
    EditChange After, IReadOnlyList<string> Changed, IReadOnlyDictionary<string, string> Problems, bool Material, bool OverriddenFromPolicy)
{
    public bool ChangesCoverage => MedicalRequestDetailEdit.ChangesCoverage(Changed);

    /// <summary>What is stored: only the fields that change, so nothing else is ever touched when it is applied later.</summary>
    public EditChange ToStore() => After with { Fields = Changed };
}

public static class EditRules
{
    public static EditEvaluation Evaluate(EditableRequest request, EditChange change, EditReferences references)
    {
        var problems = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in change.Fields)
        {
            if (EditMatrix.Of(field, request.Stage).Lock is { } why)
            {
                problems[field] = EditMessages.Of(why);
            }
            else if (change.Problems.TryGetValue(field, out var problem))
            {
                problems[field] = problem;
            }
        }

        var before = request.Values;
        bool Use(string field) => change.Has(field) && !problems.ContainsKey(field);
        var coverage = Use(EditFields.CoverageType) ? change.CoverageType : before.CoverageType;

        // As in Step 2: the share only counts for partial coverage, and is empty for any other.
        var share = coverage != Domain.Medical.CoverageType.PartiallyCovered ? null
            : Use(EditFields.CompanySharePercent) ? change.CompanySharePercent
            : before.CompanySharePercent;
        var after = new EditChange(
            EditFields.Editable,
            Use(EditFields.Priority) ? change.Priority : before.Priority,
            Use(EditFields.RequestingUnitId) ? change.RequestingUnitId : before.RequestingUnitId,
            Use(EditFields.DeploymentId) ? change.DeploymentId : before.DeploymentId,
            Use(EditFields.Remarks) ? change.Remarks : before.Remarks,
            coverage,
            share);
        var changed = EditFields.Editable.Where(f => !string.Equals(before.Value(f), after.Value(f), StringComparison.Ordinal)).ToList();

        // Only a new unit or vessel is checked: one deactivated since doesn't stop the other fields from changing.
        if (changed.Contains(EditFields.RequestingUnitId) && !references.UnitAvailable)
        {
            problems[EditFields.RequestingUnitId] = MedicalRequestDraftValidator.RequestingUnitUnavailable;
        }

        if (changed.Contains(EditFields.DeploymentId) && after.DeploymentId is not null)
        {
            if (!references.DeploymentMatches)
            {
                problems[EditFields.DeploymentId] = MedicalRequestDraftValidator.DeploymentMismatch;
            }
            else if (request.Stage == MedicalRequestStage.Scheduled && request.AppointmentDate > references.JoiningDate)
            {
                problems[EditFields.DeploymentId] = EditMessages.AppointmentAfterJoining;
            }
        }

        if (MedicalRequestDetailEdit.ChangesCoverage(changed)
            && coverage == Domain.Medical.CoverageType.PartiallyCovered && share is null && !problems.ContainsKey(EditFields.CompanySharePercent))
        {
            problems[EditFields.CompanySharePercent] = ServiceCoverageValidator.EnterCompanyShare;
        }

        return new EditEvaluation(
            after,
            changed,
            problems,
            changed.Any(f => EditMatrix.Of(f, request.Stage).Rule == EditRule.Material),
            ServiceCoverageValidator.IsOverridden(request.Policy, coverage, share));
    }
}
