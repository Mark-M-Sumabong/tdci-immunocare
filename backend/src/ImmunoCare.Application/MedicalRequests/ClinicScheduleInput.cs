namespace ImmunoCare.Application.MedicalRequests;

/// <summary>
/// Step 3 of the Create Medical Request wizard, as the browser sends it (PUT .../drafts/{id}/clinic-schedule).
/// Everything is optional so that a missing or malformed value becomes a field error with the contract's key;
/// <see cref="Mode"/> and <see cref="AppointmentStartTime"/> (<c>HH:mm</c>) arrive as text and are checked by
/// <see cref="ClinicScheduleValidator"/>.
/// </summary>
/// <param name="Version">The concurrency token the draft had when it was loaded.</param>
/// <param name="Mode"><c>draft</c> (Save as Draft) or <c>advance</c> (Next): see <see cref="ClinicScheduleMode"/>.</param>
/// <param name="AppointmentDate">The clinic-local date (<c>YYYY-MM-DD</c>).</param>
/// <param name="AppointmentStartTime">The clinic-local start time, 24-hour <c>HH:mm</c>.</param>
public sealed record ClinicScheduleInput(
    uint? Version,
    string? Mode,
    int? ClinicId,
    DateOnly? AppointmentDate,
    string? AppointmentStartTime,
    bool? ScheduleWarningsAcknowledged);

/// <summary>How strictly Step 3 is checked (docs/architecture/medical-request-draft.md, section 12.8).</summary>
public enum ClinicScheduleMode
{
    /// <summary>Save as Draft: Step 3 may be incomplete; only formats and references are checked.</summary>
    Draft,

    /// <summary>Next: an open, available slot at an accredited clinic offering the services; warnings acknowledged.</summary>
    Advance,
}

/// <summary>
/// Field keys of Step 3's validation errors: the camelCase JSON names of <see cref="ClinicScheduleInput"/> and of the
/// clinic lookup parameters (section 12.10).
/// </summary>
public static class ClinicScheduleFields
{
    public const string Version = "version";
    public const string Mode = "mode";
    public const string ClinicId = "clinicId";
    public const string AppointmentDate = "appointmentDate";
    public const string AppointmentStartTime = "appointmentStartTime";
    public const string ScheduleWarningsAcknowledged = "scheduleWarningsAcknowledged";
    public const string ServiceTypeIds = "serviceTypeIds";
    public const string Search = "search";
    public const string City = "city";
    public const string Accreditation = "accreditation";
    public const string PackageId = "packageId";
    public const string Page = "page";
    public const string PageSize = "pageSize";
    public const string Month = "month";
    public const string Date = "date";
    public const string DraftId = "draftId";
}

/// <summary>How Step 3 writes dates and times in the API (section 12.5).</summary>
public static class ClinicScheduleFormats
{
    /// <summary>A time of day: 24-hour <c>HH:mm</c>, e.g. "09:00".</summary>
    public const string Time = "HH:mm";

    /// <summary>A month: <c>yyyy-MM</c>, e.g. "2026-02".</summary>
    public const string Month = "yyyy-MM";

    /// <summary>A date in English messages, e.g. "Feb 20, 2026".</summary>
    public const string MessageDate = "MMM d, yyyy";

    public static string FormatTime(TimeOnly time) => time.ToString(Time, System.Globalization.CultureInfo.InvariantCulture);

    public static string FormatMessageDate(DateOnly date) => date.ToString(MessageDate, System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>Reads <c>HH:mm</c>; null when the text isn't exactly that.</summary>
    public static TimeOnly? ParseTime(string? text) =>
        TimeOnly.TryParseExact(text?.Trim(), Time, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var time)
            ? time
            : null;

    /// <summary>Reads <c>yyyy-MM</c> as the first day of that month; null when the text isn't exactly that.</summary>
    public static DateOnly? ParseMonth(string? text) =>
        DateOnly.TryParseExact(text?.Trim(), Month, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var month)
            ? month
            : null;
}
