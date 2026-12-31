namespace ImmunoCare.Application.MedicalRequests;

/// <summary>
/// The forms' times have no seconds, but a check-in does: a time in the check-in's own minute, but before its seconds,
/// is taken as the check-in itself. Earlier minutes stay as they are, and are refused.
/// </summary>
internal static class CheckInMinute
{
    public static DateTimeOffset Adjust(DateTimeOffset time, DateTimeOffset? checkedInAt) =>
        checkedInAt is { } arrived && time < arrived && time.UtcTicks / TimeSpan.TicksPerMinute == arrived.UtcTicks / TimeSpan.TicksPerMinute
            ? arrived
            : time;
}
