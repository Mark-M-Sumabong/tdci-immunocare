using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Common;
using ImmunoCare.Domain.Crew;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using System.Linq.Expressions;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

/// <summary>
/// Foreign keys that include ClientId, e.g. (ClientId, CrewMemberId) → CrewMembers(ClientId, Id).
/// The database then rejects any row that points at another client's crew member or clinic.
/// </summary>
internal static class SameClientReferences
{
    public static void ReferencesCrewMember<T>(
        this EntityTypeBuilder<T> builder,
        Expression<Func<T, CrewMember?>> navigation,
        Expression<Func<T, object?>> clientAndCrewMemberId)
        where T : class, IClientOwned =>
        builder.HasOne(navigation).WithMany()
            .HasForeignKey(clientAndCrewMemberId)
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);

    public static void ReferencesClinic<T>(
        this EntityTypeBuilder<T> builder,
        Expression<Func<T, Clinic?>> navigation,
        Expression<Func<T, object?>> clientAndClinicId)
        where T : class, IClientOwned =>
        builder.HasOne(navigation).WithMany()
            .HasForeignKey(clientAndClinicId)
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
}
