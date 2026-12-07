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
}
