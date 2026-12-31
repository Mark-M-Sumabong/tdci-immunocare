using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Clinics;

// Which appointments a change of a clinic's calendar or services affects (docs/architecture/clinic-management.md,
// section 3.3). It uses the slots the wizard offers, so the two can't disagree. Nothing here moves an appointment.

/// <summary>An appointment held by a submitted request.</summary>
public sealed record ClinicAppointment(
    int RequestId,
    MedicalRequestStage Stage,
    DateOnly Date,
    TimeOnly StartTime,
    string TimeZoneId,
    IReadOnlyCollection<int> ServiceTypeIds);

/// <summary>Why an appointment doesn't fit; the first that applies.</summary>
public enum AppointmentMisfit
{
    /// <summary>Closed that day.</summary>
    Closed,

    /// <summary>Open that day, but no slot starts at that time.</summary>
    NotASlot,

    /// <summary>The clinic doesn't offer one of the request's services. Today's rules still let the appointment go ahead.</summary>
    ServiceNotOffered,
}

/// <param name="Affected">Appointments that fit before the change and don't after it, by date and time.</param>
/// <param name="OverbookedSlots">Upcoming slots that get more bookings than the new capacity and had room before.</param>
public sealed record ClinicChangeImpact(IReadOnlyList<ClinicAppointment> Affected, int OverbookedSlots)
{
    public static readonly ClinicChangeImpact None = new([], 0);
}

public static class ClinicImpact
{
    /// <summary>Still to come, on a request whose examination hasn't started.</summary>
    public static bool IsUpcoming(ClinicAppointment appointment, DateTimeOffset now) =>
        appointment.Stage is MedicalRequestStage.PendingApproval or MedicalRequestStage.Approved or MedicalRequestStage.Scheduled
        && !AppointmentTimes.HasStarted(appointment.Date, appointment.StartTime, appointment.TimeZoneId, now);

    /// <summary>Null when it fits the clinic as given.</summary>
    public static AppointmentMisfit? MisfitOf(ClinicAppointment appointment, ClinicFacts clinic)
    {
        var slots = clinic.Calendar.SlotsOn(appointment.Date);
        return slots.Count == 0 ? AppointmentMisfit.Closed
            : !slots.Contains(appointment.StartTime) ? AppointmentMisfit.NotASlot
            : !appointment.ServiceTypeIds.All(clinic.ServiceTypeIds.Contains) ? AppointmentMisfit.ServiceNotOffered
            : null;
    }

    /// <summary>The upcoming appointments that don't fit the clinic as it is: the <c>appointments-affected</c> attention.</summary>
    public static IReadOnlyList<ClinicAppointment> Misfits(ClinicFacts clinic, IEnumerable<ClinicAppointment> appointments, DateTimeOffset now) =>
        InOrder(appointments.Where(a => IsUpcoming(a, now) && MisfitOf(a, clinic) is not null));

    /// <summary>
    /// What changing <paramref name="before"/> into <paramref name="after"/> does. An appointment that didn't fit before
    /// isn't counted again, so an unrelated later change doesn't ask about it once more.
    /// </summary>
    public static ClinicChangeImpact Of(ClinicFacts before, ClinicFacts after, IEnumerable<ClinicAppointment> appointments, DateTimeOffset now)
    {
        var upcoming = appointments.Where(a => IsUpcoming(a, now)).ToList();
        var affected = InOrder(upcoming.Where(a => MisfitOf(a, before) is null && MisfitOf(a, after) is not null));
        var overbooked = upcoming
            .Where(a => MisfitOf(a, after) is null or AppointmentMisfit.ServiceNotOffered)
            .GroupBy(a => (a.Date, a.StartTime))
            .Count(slot => slot.Count() > after.Calendar.CapacityPerSlot && slot.Count() <= before.Calendar.CapacityPerSlot);
        return new ClinicChangeImpact(affected, overbooked);
    }

    /// <summary>
    /// An appointment keeps the zone it was booked in while slots are counted on the clinic's clock, so the zone can't
    /// change while one is still to come.
    /// </summary>
    public static bool MayChangeTimeZone(IEnumerable<ClinicAppointment> appointments, DateTimeOffset now) => !appointments.Any(a => IsUpcoming(a, now));

    private static List<ClinicAppointment> InOrder(IEnumerable<ClinicAppointment> appointments) =>
        appointments.OrderBy(a => a.Date).ThenBy(a => a.StartTime).ThenBy(a => a.RequestId).ToList();
}
