using System.Globalization;
using ImmunoCare.Application.Tracking;

namespace ImmunoCare.Application.Clinics;

/// <summary>The directory as a CSV file: what the list shows this viewer, with the clinic's own contact details. No staff names.</summary>
public static class ClinicExport
{
    public static readonly IReadOnlyList<string> Columns =
    [
        "Clinic", "City", "Status", "Address", "Phone", "Email", "Services", "Accreditations", "Contract Until", "Next Open Day",
        "Appointments in 30 Days", "Booked %", "Attention",
    ];

    public static byte[] Write(IEnumerable<(ClinicListItemView View, ClinicRow Row)> clinics) => CsvWriter.Write(Columns, clinics.Select(c => (IReadOnlyList<string?>)
    [
        c.View.Name, c.View.City, Label(c.View.Status), c.Row.Address, c.Row.Phone, c.Row.Email,
        string.Join("; ", c.View.Services.Select(s => s.Name)),
        string.Join("; ", c.View.Accreditations.Select(a => a.ExpiresOn is { } last ? $"{a.Name} (until {Date(last)})" : a.Name)),
        Date(c.View.ContractUntil), Date(c.View.NextOpenDay),
        c.View.Booked.ToString(CultureInfo.InvariantCulture), c.View.BookedPercent?.ToString("0.0", CultureInfo.InvariantCulture),
        string.Join("; ", c.View.Attention.Select(Label)),
    ]));

    /// <summary>"export, filters city, search: 12 clinics". Never a filter's value.</summary>
    public static string Detail(ClinicFilter filter, int rows)
    {
        (bool Used, string Name)[] filters =
        [
            (filter.City is not null, "city"),
            (filter.ServiceTypeId is not null, "service"),
            (filter.AccreditationCode is not null, "accreditation"),
            (filter.Status is not null, "status"),
            (filter.Attention is not null, "attention"),
            (filter.Preset is not null, "tile"),
            (filter.Text is not null, "search"),
        ];
        List<string> used = [.. filters.Where(f => f.Used).Select(f => f.Name)];
        return string.Create(CultureInfo.InvariantCulture, $"export{(used.Count > 0 ? $", filters {string.Join(", ", used)}" : "")}: {rows} clinics");
    }

    private static string? Date(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // The page's own labels, in the app's one language: the file is made on the server.
    private static string Label(string code) => code switch
    {
        "active" => "Active",
        "not-accredited" => "Not accredited",
        "inactive" => "Inactive",
        ClinicAttentionCodes.AppointmentsAffected => "Appointments affected",
        ClinicAttentionCodes.NoServices => "No services",
        ClinicAttentionCodes.NoHours => "No opening hours",
        ClinicAttentionCodes.AccreditationExpired => "Accreditation expired",
        ClinicAttentionCodes.ContractExpired => "Contract expired",
        ClinicAttentionCodes.NoContract => "No contract",
        ClinicAttentionCodes.NoPrices => "No prices",
        ClinicAttentionCodes.AccreditationExpiring => "Accreditation expiring",
        ClinicAttentionCodes.ContractExpiring => "Contract expiring",
        _ => code,
    };
}
