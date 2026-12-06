namespace ImmunoCare.Application.MedicalRequests;

/// <summary>
/// A non-blocking concern about the chosen schedule (section 12.7). Next needs the user to acknowledge it.
/// </summary>
/// <param name="Code"><see cref="ScheduleWarnings.TurnaroundAfterTarget"/> or <see cref="ScheduleWarnings.CloseToJoining"/>.</param>
/// <param name="Date">The projected completion date, or the joining date.</param>
public sealed record ScheduleWarning(string Code, string Message, DateOnly Date);

/// <summary>Step 3's settings; <c>MedicalRequests:MinDaysBeforeJoining</c> in the configuration.</summary>
public sealed class ClinicScheduleSettings
{
    public const int DefaultMinDaysBeforeJoining = 3;

    /// <summary>An appointment fewer days than this before the joining date is warned about.</summary>
    public int MinDaysBeforeJoining { get; init; } = DefaultMinDaysBeforeJoining;
}

/// <summary>What the warnings depend on, from the draft's Steps 1 and 2.</summary>
/// <param name="TurnaroundWorkingDays">The chosen package's typical turnaround; null without a package or a figure.</param>
/// <param name="JoiningDate">The joining date of the draft's deployment, if it has one.</param>
public sealed record ScheduleWarningFacts(DateOnly TargetCompletionDate, int? TurnaroundWorkingDays, DateOnly? JoiningDate);

/// <summary>Works out the schedule warnings (section 12.7). The browser applies the same rules.</summary>
public static class ScheduleWarnings
{
    public const string TurnaroundAfterTarget = "turnaround-after-target";
    public const string CloseToJoining = "close-to-joining";

    /// <summary>The warnings for an appointment on <paramref name="appointmentDate"/>, in a fixed order.</summary>
    public static IReadOnlyList<ScheduleWarning> For(DateOnly appointmentDate, ScheduleWarningFacts facts, int minDaysBeforeJoining)
    {
        var warnings = new List<ScheduleWarning>();

        if (facts.TurnaroundWorkingDays is int turnaround and > 0)
        {
            var results = AddWorkingDays(appointmentDate, turnaround);
            if (results > facts.TargetCompletionDate)
            {
                warnings.Add(new ScheduleWarning(
                    TurnaroundAfterTarget,
                    $"With a typical turnaround of {turnaround} working days, results are expected on "
                    + $"{ClinicScheduleFormats.FormatMessageDate(results)}, after the target completion date "
                    + $"({ClinicScheduleFormats.FormatMessageDate(facts.TargetCompletionDate)}).",
                    results));
            }
        }

        // An appointment after the joining date is an error, not a warning (ClinicScheduleValidator).
        if (facts.JoiningDate is { } joining)
        {
            var daysBefore = joining.DayNumber - appointmentDate.DayNumber;
            if (daysBefore >= 0 && daysBefore < minDaysBeforeJoining)
            {
                warnings.Add(new ScheduleWarning(
                    CloseToJoining,
                    $"The appointment is less than {minDaysBeforeJoining} days before the joining date "
                    + $"({ClinicScheduleFormats.FormatMessageDate(joining)}).",
                    joining));
            }
        }

        return warnings;
    }

    /// <summary>
    /// The date <paramref name="workingDays"/> working days (Monday–Friday; no holiday calendar) after
    /// <paramref name="date"/>. The start day itself doesn't count.
    /// </summary>
    public static DateOnly AddWorkingDays(DateOnly date, int workingDays)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(workingDays);
        var result = date;
        for (var added = 0; added < workingDays;)
        {
            result = result.AddDays(1);
            if (result.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday))
            {
                added++;
            }
        }

        return result;
    }
}
