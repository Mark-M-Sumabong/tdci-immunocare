using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.CrewRecords;

// What each access level reads (crew-medical-records.md, decision 5). A view is only built through these factories, so a
// restricted field can't reach a response: without clinical access it is absent, not empty.

/// <summary>The viewer's access to records. Everyone here already holds <c>crew-records.view</c>.</summary>
public readonly record struct CrewRecordAccess(bool Clinical)
{
    public static CrewRecordAccess Of(ICurrentPermissions permissions) =>
        new(permissions.Has(Permissions.CrewRecordsView) && permissions.Has(Permissions.CrewRecordsViewClinical));
}

/// <summary>A line of Certificates &amp; Clearances. Status level, except <paramref name="Clinical"/>.</summary>
/// <param name="Status"><c>valid</c>, <c>expiring</c>, <c>expired</c> or <c>missing</c>.</param>
/// <param name="Clinical">Left out of the response without clinical access, and when there is no certificate.</param>
public sealed record CertificateLineView(
    string TypeCode,
    string TypeName,
    string Status,
    DateOnly? IssuedOn,
    DateOnly? ExpiresOn,
    bool Required,
    bool Critical,
    bool ToBeConfirmed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CertificateClinicalView? Clinical)
{
    /// <summary>
    /// The lines this access level reads, in the types' order. Without clinical access, a certificate with a problem reads
    /// exactly like having none: one Missing line when its type is needed, nothing otherwise.
    /// </summary>
    public static IReadOnlyList<CertificateLineView> For(
        IReadOnlyList<CertificateLine> lines, IReadOnlyCollection<CrewCertificateType> types, CrewRecordAccess access)
    {
        var byId = types.ToDictionary(t => t.Id);
        var visible = access.Clinical ? lines : CrewCompliance.WithoutProblems(lines);
        return [.. visible.OrderBy(l => byId[l.CertificateTypeId].SortOrder).Select(l => Of(l, byId[l.CertificateTypeId], access))];
    }

    private static CertificateLineView Of(CertificateLine line, CrewCertificateType type, CrewRecordAccess access)
    {
        return new CertificateLineView(
            type.Code,
            type.Name,
            CrewRecordCodes.Of(line.Status),
            line.Certificate?.IssuedOn,
            line.Certificate?.ExpiresOn,
            line.Required,
            line.IsCritical,
            line.ToBeConfirmed,
            access.Clinical && line.Certificate is { } certificate
                ? new CertificateClinicalView(
                    certificate.Id,
                    certificate.Issuer,
                    certificate.Number,
                    certificate.Outcome,
                    line.HasProblem,
                    certificate.CrewRecordAttachmentId is not null || certificate.MedicalRequestAttachmentId is not null)
                : null);
    }
}

/// <param name="HasProblem">"Problem found": its outcome isn't acceptable.</param>
public sealed record CertificateClinicalView(
    int Id,
    string? Issuer,
    string? Number,
    [property: JsonConverter(typeof(JsonStringEnumConverter<CertificateOutcome>))] CertificateOutcome? Outcome,
    bool HasProblem,
    bool HasFile);

/// <summary>
/// The Medical History, Examinations and Attachments tabs: their rows with clinical access, otherwise only
/// <c>{ "restricted": true }</c>, without even a count.
/// </summary>
public sealed record ClinicalTabView<T>(
    bool Restricted,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<T>? Items)
{
    /// <param name="read">Only called with clinical access, so the restricted answer never reads the rows.</param>
    public static async Task<ClinicalTabView<T>> OfAsync(CrewRecordAccess access, Func<Task<IReadOnlyList<T>>> read) =>
        access.Clinical ? new ClinicalTabView<T>(false, await read()) : new ClinicalTabView<T>(true, null);
}

/// <summary>The browser's codes: lower-case with hyphens.</summary>
public static class CrewRecordCodes
{
    public static string Of(CertificateStatus status) => status switch
    {
        CertificateStatus.Valid => "valid",
        CertificateStatus.Expiring => "expiring",
        CertificateStatus.Expired => "expired",
        _ => "missing",
    };

    public static string Of(CrewMedicalStatus status) => status switch
    {
        CrewMedicalStatus.FitToWork => "fit-to-work",
        CrewMedicalStatus.FitWithRestrictions => "fit-with-restrictions",
        CrewMedicalStatus.Unfit => "unfit",
        CrewMedicalStatus.PendingUpdate => "pending-update",
        _ => "no-record",
    };

    public static string Of(ClearanceReadiness readiness) => readiness switch
    {
        ClearanceReadiness.ReadyForOnboarding => "ready-for-onboarding",
        ClearanceReadiness.ReadyWithRestrictions => "ready-with-restrictions",
        ClearanceReadiness.Expired => "expired",
        _ => "not-ready",
    };

    public static string Of(RecordCompliance compliance) => compliance switch
    {
        RecordCompliance.Compliant => "compliant",
        RecordCompliance.ActionRequired => "action-required",
        _ => "non-compliant",
    };

    public static string Of(ComplianceCategory category) => category switch
    {
        ComplianceCategory.Compliant => "compliant",
        ComplianceCategory.ExpiringSoon => "expiring-soon",
        ComplianceCategory.ActionRequired => "action-required",
        _ => "non-compliant",
    };
}
