namespace ImmunoCare.Domain.Common;

/// <summary>
/// Base for every stored entity: an integer identity key and the standard audit fields.
/// The audit fields are filled in automatically when changes are saved; never set them by hand.
/// </summary>
public abstract class AuditableEntity
{
    public int Id { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>User who created the row; null for system-created rows (seeding, imports).</summary>
    public int? CreatedBy { get; set; }

    /// <summary>Null until the row is first changed.</summary>
    public DateTimeOffset? ModifiedAt { get; set; }

    public int? ModifiedBy { get; set; }
}
