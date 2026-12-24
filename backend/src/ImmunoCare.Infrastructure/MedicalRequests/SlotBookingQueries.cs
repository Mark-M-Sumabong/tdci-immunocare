using System.Globalization;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>One slot's lock and bookings, for every command that moves a submitted request's appointment.</summary>
internal static class SlotBookingQueries
{
    /// <summary>The same advisory lock as submission (section 14.5), so no two commands overbook a slot together.</summary>
    public static Task LockAsync(ImmunoCareDbContext db, int clientId, int clinicId, DateOnly date, TimeOnly startTime, CancellationToken cancellationToken)
    {
        var slot = string.Create(
            CultureInfo.InvariantCulture, $"slot:{clientId}:{clinicId}:{date:yyyy-MM-dd}:{startTime:HH\\:mm}");
        return db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({slot}, 0))", cancellationToken);
    }

    /// <summary>Every request of the client holding the slot (<see cref="MedicalRequest.HoldsSlot"/>), not <paramref name="exceptRequestId"/>.</summary>
    public static Task<int> CountAsync(
        ImmunoCareDbContext db, int exceptRequestId, int clinicId, DateOnly date, TimeOnly startTime, CancellationToken cancellationToken) =>
        db.MedicalRequests.AsNoTracking()
            .CountAsync(
                r => r.Id != exceptRequestId
                     && r.ClinicId == clinicId && r.AppointmentDate == date && r.AppointmentStartTime == startTime
                     && r.Stage != MedicalRequestStage.Draft
                     && r.Stage != MedicalRequestStage.Rejected
                     && r.Stage != MedicalRequestStage.Cancelled,
                cancellationToken);
}
