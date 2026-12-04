namespace ImmunoCare.Domain.Clinics;

/// <summary>An accredited clinic or medical center where crew are examined.</summary>
public sealed class Clinic
{
    public Guid Id { get; set; }

    public required string Name { get; set; }

    public required string City { get; set; }
}
