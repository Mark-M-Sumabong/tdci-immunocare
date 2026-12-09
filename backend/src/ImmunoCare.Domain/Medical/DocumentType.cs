using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

/// <summary>
/// A kind of supporting document a request can carry (Step 4, "Attach Documents"), e.g. "Valid ID / Passport".
/// Each client has its own list; the standard ones are added by code and never overwritten once edited.
/// </summary>
public sealed class DocumentType : AuditableEntity, IClientOwned
{
    public const int CodeMaxLength = 40;
    public const int NameMaxLength = 100;

    public int ClientId { get; set; }

    /// <summary>Stable identifier, unique within the client, e.g. "VALID_ID_PASSPORT".</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }

    public int SortOrder { get; set; }

    /// <summary>Inactive types can't be chosen for new files; attachments that already have one keep it.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Whether its files are clinical (M6): read only with <c>medical-requests.view-clinical-documents</c>. Every
    /// existing type is Standard; the clinic's report types are Clinical.
    /// </summary>
    public DocumentSensitivity Sensitivity { get; set; } = DocumentSensitivity.Standard;
}

/// <summary>Who may read a document type's files (M6). Stored by name: never rename a value.</summary>
public enum DocumentSensitivity
{
    /// <summary>Anyone who can open the request.</summary>
    Standard,

    /// <summary>Only viewers with <c>medical-requests.view-clinical-documents</c>; others see the type and date only.</summary>
    Clinical,

    /// <summary>
    /// The clearance certificate (R3): viewers with <c>medical-requests.view-clearance</c> or
    /// <c>medical-requests.view-clinical-documents</c>; others see the type and date only.
    /// </summary>
    Clearance,
}
