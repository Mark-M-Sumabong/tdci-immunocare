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
}
