using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

/// <summary>A document type a package requires: a request with the package needs one included attachment of it.</summary>
public sealed class PackageRequiredDocumentType : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int PackageId { get; set; }

    public MedicalPackage Package { get; set; } = null!;

    public int DocumentTypeId { get; set; }

    public DocumentType DocumentType { get; set; } = null!;

    /// <summary>Required, Optional or Conditional (D1). Existing rows are Required.</summary>
    public RequirementLevel Level { get; set; } = RequirementLevel.Required;

    /// <summary>The condition rule's JSON (D1), only for Conditional; null otherwise.</summary>
    public string? Condition { get; set; }
}
