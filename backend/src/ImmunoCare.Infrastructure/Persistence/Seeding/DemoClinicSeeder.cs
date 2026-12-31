using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Infrastructure.Auditing;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Persistence.Seeding;

/// <summary>
/// DEVELOPMENT SEED DATA ONLY. The three sample clinics of Create Medical Request Step 3 for the fictional demo
/// client (docs/architecture/medical-request-draft.md, section 12.11, item 4). Names, addresses, phone numbers and
/// e-mail addresses are made up; the e-mail domains use the reserved ".example" top-level domain.
/// </summary>
internal sealed class DemoClinicSeeder(ImmunoCareDbContext db, TimeProvider clock, ChangeHistoryScope changeHistory)
    : IDemoClinicSeeder
{
    private static readonly OpeningInterval Morning = new(new TimeOnly(8, 0), new TimeOnly(12, 0));
    private static readonly OpeningInterval Afternoon = new(new TimeOnly(13, 0), new TimeOnly(17, 0));

    private static readonly DayOfWeek[] Weekdays =
        [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday];

    /// <summary>The sample clinics, each with the name of the original demo clinic it takes over.</summary>
    internal static readonly IReadOnlyList<DemoClinic> Clinics =
    [
        new(
            "HealthFirst Medical Center",
            "Pasay City",
            Replaces: "HealthFirst Clinic – Pasay",
            Address: "2F Harbor Point Building, 1200 Roxas Boulevard, Pasay City, Metro Manila (fictional)",
            Phone: "+63 2 8555 0101",
            Email: "appointments@healthfirst-medical.example",
            SlotLengthMinutes: 30,
            CapacityPerSlot: 4,
            Hours:
            [
                .. Weekdays.SelectMany(d => new[] { (d, Morning), (d, Afternoon) }),
                (DayOfWeek.Saturday, Morning),
            ],
            ServiceTypeCodes:
            [
                StandardLookups.PemeCode, StandardLookups.FitToWorkCode, StandardLookups.PeriodicCode,
                StandardLookups.VaccinationCode, StandardLookups.DiagnosticCode,
            ],
            Accreditations: [("DOH", "Department of Health"), ("MARINA", "Maritime Industry Authority"), ("ISO-9001", "ISO 9001:2015")],
            Closures: [(12, 25, "Christmas Day"), (12, 30, "Rizal Day"), (1, 1, "New Year's Day")],
            Contacts:
            [
                new("Maria Santos", "Clinic Coordinator", "m.santos@healthfirst-medical.example", "+63 2 8555 0111"),
                new("Dr. Paolo Reyes", "Examining Physician", "p.reyes@healthfirst-medical.example", null),
            ]),
        new(
            "WellCare Family Medical Clinic",
            "Makati City",
            Replaces: "PrimeCare Medical Center",
            Address: "Unit 305, Ayala Crest Tower, 88 Paseo de Roxas, Makati City, Metro Manila (fictional)",
            Phone: "+63 2 8555 0202",
            Email: "frontdesk@wellcare-family.example",
            SlotLengthMinutes: 30,
            CapacityPerSlot: 2,
            Hours:
            [
                .. Weekdays.SelectMany(d => new[]
                {
                    (d, new OpeningInterval(new TimeOnly(9, 0), new TimeOnly(12, 0))),
                    (d, new OpeningInterval(new TimeOnly(13, 0), new TimeOnly(18, 0))),
                }),
            ],
            // No PEME: shows a clinic that can't deliver every selection.
            ServiceTypeCodes:
            [
                StandardLookups.FitToWorkCode, StandardLookups.PeriodicCode, StandardLookups.VaccinationCode,
                StandardLookups.DiagnosticCode,
            ],
            Accreditations: [("DOH", "Department of Health")],
            Closures: [(12, 25, "Christmas Day"), (1, 1, "New Year's Day")],
            Contacts: [new("Ana Villanueva", "Front Desk Supervisor", "a.villanueva@wellcare-family.example", "+63 2 8555 0212")]),
        new(
            "MetroHealth Diagnostic Center",
            "Parañaque City",
            Replaces: "MetroHealth Clinic",
            Address: "Ground Floor, Bayside Medical Plaza, 45 Ninoy Aquino Avenue, Parañaque City, Metro Manila (fictional)",
            Phone: "+63 2 8555 0303",
            Email: "bookings@metrohealth-diagnostic.example",
            // Open without a lunch break, with shorter slots.
            SlotLengthMinutes: 20,
            CapacityPerSlot: 3,
            Hours:
            [
                .. Weekdays.Append(DayOfWeek.Saturday)
                    .Select(d => (d, new OpeningInterval(new TimeOnly(7, 0), new TimeOnly(15, 0)))),
            ],
            ServiceTypeCodes: [StandardLookups.PemeCode, StandardLookups.PeriodicCode, StandardLookups.DiagnosticCode],
            Accreditations: [("DOH", "Department of Health"), ("MARINA", "Maritime Industry Authority")],
            Closures: [(12, 25, "Christmas Day"), (1, 1, "New Year's Day")],
            Contacts: [new("Jose Bautista", "Bookings Officer", "j.bautista@metrohealth-diagnostic.example", "+63 2 8555 0313")]),
    ];

    public async Task<DemoClinicSeedResult> SeedAsync(CancellationToken cancellationToken)
    {
        // Fictional development data: no change history entries for it, as with the rest of the demo data.
        changeHistory.Suppressed = true;

        var client = await db.Clients.AsNoTracking()
            .Where(c => c.Code == DemoDataSeeder.DemoClientCode)
            .Select(c => new { c.Id, c.TimeZoneId })
            .SingleOrDefaultAsync(cancellationToken);
        if (client is null)
        {
            return new DemoClinicSeedResult(false, []);
        }

        var names = Clinics.SelectMany(c => new[] { c.Name, c.Replaces }).ToList();
        var existing = await db.Clinics.IgnoreQueryFilters()
            .Where(c => c.ClientId == client.Id && names.Contains(c.Name))
            .Include(c => c.Accreditations)
            .Include(c => c.ServiceTypes)
            .Include(c => c.OperatingHours)
            .Include(c => c.Closures)
            .ToListAsync(cancellationToken);
        var serviceTypeIds = await db.MedicalServiceTypes.IgnoreQueryFilters()
            .Where(s => s.ClientId == client.Id)
            .ToDictionaryAsync(s => s.Code, s => s.Id, cancellationToken);
        var today = DateOnly.FromDateTime(
            TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(client.TimeZoneId)).DateTime);

        var outcomes = new List<DemoClinicSeedOutcome>();
        foreach (var sample in Clinics)
        {
            var change = DemoClinicChange.Updated;
            var clinic = existing.SingleOrDefault(c => c.Name == sample.Name);
            if (clinic is null && existing.SingleOrDefault(c => c.Name == sample.Replaces) is { } original)
            {
                clinic = original;
                change = DemoClinicChange.TakenOver;
            }

            if (clinic is null)
            {
                clinic = new Clinic { ClientId = client.Id, Name = sample.Name, City = sample.City };
                db.Clinics.Add(clinic);
                change = DemoClinicChange.Added;
            }

            // Every change made in the application saves the clinic's row in somebody's name; this seeder never does.
            if (clinic.CreatedBy is not null || clinic.ModifiedBy is not null)
            {
                outcomes.Add(new DemoClinicSeedOutcome(sample.Name, DemoClinicChange.KeptAsEdited));
                continue;
            }

            Apply(sample, clinic, client.Id, client.TimeZoneId, serviceTypeIds, today);
            if (change == DemoClinicChange.Updated && !db.ChangeTracker.HasChanges())
            {
                change = DemoClinicChange.Unchanged;
            }

            await db.SaveChangesAsync(cancellationToken);
            await SyncContactsAsync(sample, clinic, client.Id, cancellationToken);
            outcomes.Add(new DemoClinicSeedOutcome(sample.Name, change));
        }

        return new DemoClinicSeedResult(true, outcomes);
    }

    private static void Apply(
        DemoClinic sample,
        Clinic clinic,
        int clientId,
        string timeZoneId,
        IReadOnlyDictionary<string, int> serviceTypeIds,
        DateOnly today)
    {
        clinic.Name = sample.Name;
        clinic.City = sample.City;
        clinic.Address = sample.Address;
        clinic.Phone = sample.Phone;
        clinic.Email = sample.Email;
        clinic.TimeZoneId = timeZoneId;
        clinic.SlotLengthMinutes = sample.SlotLengthMinutes;
        clinic.CapacityPerSlot = sample.CapacityPerSlot;
        clinic.IsAccredited = true;
        clinic.IsActive = true;

        Sync(
            clinic.Accreditations,
            sample.Accreditations,
            a => a.Code,
            s => s.Code,
            s => new ClinicAccreditation { ClientId = clientId, Code = s.Code, Name = s.Name },
            (a, s) => a.Name = s.Name);

        // A service type the client doesn't have (renamed code) is skipped.
        Sync(
            clinic.ServiceTypes,
            sample.ServiceTypeCodes.Where(serviceTypeIds.ContainsKey).Select(code => serviceTypeIds[code]).ToList(),
            s => s.ServiceTypeId,
            id => id,
            id => new ClinicServiceType { ClientId = clientId, ServiceTypeId = id },
            (_, _) => { });

        Sync(
            clinic.OperatingHours,
            sample.Hours,
            h => (h.DayOfWeek, h.OpensAt),
            s => (s.Day, s.Interval.OpensAt),
            s => new ClinicOperatingHours
            {
                ClientId = clientId, DayOfWeek = s.Day, OpensAt = s.Interval.OpensAt, ClosesAt = s.Interval.ClosesAt,
            },
            (h, s) => h.ClosesAt = s.Interval.ClosesAt);

        // The next occurrence of each holiday, so the closures are always ahead of today.
        Sync(
            clinic.Closures,
            sample.Closures.Select(c => (Date: NextOccurrence(today, c.Month, c.Day), c.Reason)).ToList(),
            c => c.Date,
            s => s.Date,
            s => new ClinicClosure { ClientId = clientId, Date = s.Date, Reason = s.Reason },
            (c, s) => c.Reason = s.Reason);
    }

    /// <summary>
    /// E7: the clinic's sample contacts, by name. A contact no longer in the list is made inactive, never deleted: threads
    /// may still name them.
    /// </summary>
    private async Task SyncContactsAsync(DemoClinic sample, Clinic clinic, int clientId, CancellationToken cancellationToken)
    {
        var contacts = await db.ClinicContacts.IgnoreQueryFilters()
            .Where(c => c.ClientId == clientId && c.ClinicId == clinic.Id)
            .ToListAsync(cancellationToken);
        foreach (var wanted in sample.Contacts)
        {
            var contact = contacts.SingleOrDefault(c => c.Name == wanted.Name);
            if (contact is null)
            {
                contact = new ClinicContact { ClientId = clientId, ClinicId = clinic.Id, Name = wanted.Name };
                db.ClinicContacts.Add(contact);
            }

            contact.Title = wanted.Title;
            contact.Email = wanted.Email;
            contact.Phone = wanted.Phone;
            contact.IsActive = true;
        }

        foreach (var gone in contacts.Where(c => sample.Contacts.All(w => w.Name != c.Name)))
        {
            gone.IsActive = false;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Makes the rows match the wanted ones by key: updates kept rows, adds missing ones, removes the rest.</summary>
    private static void Sync<TRow, TWanted, TKey>(
        List<TRow> rows,
        IReadOnlyList<TWanted> wanted,
        Func<TRow, TKey> rowKey,
        Func<TWanted, TKey> wantedKey,
        Func<TWanted, TRow> create,
        Action<TRow, TWanted> update)
        where TKey : notnull
    {
        var wantedByKey = wanted.ToDictionary(wantedKey);
        rows.RemoveAll(row => !wantedByKey.ContainsKey(rowKey(row)));
        foreach (var row in rows)
        {
            update(row, wantedByKey[rowKey(row)]);
        }

        var present = rows.Select(rowKey).ToHashSet();
        rows.AddRange(wanted.Where(w => !present.Contains(wantedKey(w))).Select(create));
    }

    internal static DateOnly NextOccurrence(DateOnly today, int month, int day)
    {
        var thisYear = new DateOnly(today.Year, month, day);
        return thisYear >= today ? thisYear : thisYear.AddYears(1);
    }
}

/// <param name="Replaces">The original demo clinic this one takes over, keeping its requests and appointments.</param>
/// <param name="Closures">Holidays by month and day.</param>
internal sealed record DemoClinic(
    string Name,
    string City,
    string Replaces,
    string Address,
    string Phone,
    string Email,
    int SlotLengthMinutes,
    int CapacityPerSlot,
    IReadOnlyList<(DayOfWeek Day, OpeningInterval Interval)> Hours,
    IReadOnlyList<string> ServiceTypeCodes,
    IReadOnlyList<(string Code, string Name)> Accreditations,
    IReadOnlyList<(int Month, int Day, string Reason)> Closures,
    IReadOnlyList<DemoClinicContact> Contacts);

/// <summary>A sample clinic contact (E7). Fictional; e-mail domains use ".example".</summary>
internal sealed record DemoClinicContact(string Name, string Title, string Email, string? Phone);
