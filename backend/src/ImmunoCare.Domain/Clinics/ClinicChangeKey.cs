using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Clinics;

/// <summary>
/// The Idempotency-Key of a command that added something to a clinic, with what it did, so sending it again answers the
/// same and adds nothing (docs/architecture/clinic-management.md, section 6). Only added, never changed.
/// </summary>
public sealed class ClinicChangeKey : AuditableEntity, IClientOwned
{
    /// <summary>SHA-256 in hexadecimal.</summary>
    public const int FingerprintLength = 64;

    public int ClientId { get; set; }

    /// <summary>Unique within the client.</summary>
    public Guid Key { get; set; }

    /// <summary>Of who sent what to which clinic: the same key with something else is refused.</summary>
    public required string Fingerprint { get; set; }

    public int ClinicId { get; set; }

    /// <summary>The added row; null for the clinic itself and for closures.</summary>
    public int? SubjectId { get; set; }
}
