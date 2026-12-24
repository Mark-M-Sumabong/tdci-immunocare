using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

/// <summary>
/// One applied edit of a request's details (table <c>MedicalRequestDetailEdits</c>, medical-request-actions.md, E5 and
/// Part 2, decision 5): which fields changed, who and when, and an idempotency key. The values before and after are in
/// the change history. Written by <see cref="MedicalRequest.EditDetails"/> and <see cref="MedicalRequest.ApplyEdit"/>
/// in the same save; append-only. An edit that changes nothing writes no row.
/// </summary>
public sealed class MedicalRequestDetailEdit : AuditableEntity, IClientOwned
{
    public const int ChangedFieldsMaxLength = 200;

    /// <summary>The field names <see cref="ChangedFields"/> holds, the API's names for them.</summary>
    public const string Priority = "priority";
    public const string TargetCompletionDate = "targetCompletionDate";
    public const string RequestingUnitId = "requestingUnitId";
    public const string DeploymentId = "deploymentId";
    public const string Remarks = "remarks";
    public const string CoverageType = "coverageType";
    public const string CompanySharePercent = "companySharePercent";

    /// <summary>Whether the changed fields include the coverage: the version is then <c>coverage-changed</c>.</summary>
    public static bool ChangesCoverage(IEnumerable<string> fields) => fields.Any(f => f is CoverageType or CompanySharePercent);

    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    /// <summary>The changed fields' names, comma-separated in a fixed order, e.g. <c>priority,remarks</c>. Never values.</summary>
    public required string ChangedFields { get; set; }

    public int EditedBy { get; set; }

    public DateTimeOffset EditedAt { get; set; }

    /// <summary>The <c>Idempotency-Key</c> of the edit, unique per client and request: a retry finds this row.</summary>
    public Guid IdempotencyKey { get; set; }
}
