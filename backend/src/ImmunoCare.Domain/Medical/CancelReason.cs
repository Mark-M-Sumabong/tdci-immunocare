using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

/// <summary>
/// Why a request was cancelled (medical-request-actions.md, C3), a client lookup. Codes are stored and never change;
/// names may. <see cref="NeedsNote"/> says which need a note.
/// </summary>
public sealed class CancelReason : AuditableEntity, IClientOwned
{
    public const int CodeMaxLength = 40;
    public const int NameMaxLength = 100;

    /// <summary>The reason that needs a note to say what it was.</summary>
    public const string OtherCode = "other";

    /// <summary>
    /// A medical reason, without saying which (request actions, X-10). Its note says why the request ends, never a
    /// diagnosis or a result: everyone who can open the request reads it.
    /// </summary>
    public const string MedicalReasonCode = "medical-reason-generic";

    public static bool NeedsNote(string? code) => code is OtherCode or MedicalReasonCode;

    public int ClientId { get; set; }

    /// <summary>For example <c>duplicate-request</c>: lower-case letters, digits and hyphens.</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;
}
