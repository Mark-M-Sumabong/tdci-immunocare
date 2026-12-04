using ImmunoCare.Application.Abstractions;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Crew;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Readiness;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Persistence.Seeding;

/// <summary>
/// Generates fictional but internally consistent demo data, anchored on today's date:
/// every "For Action" crew member has an open case, expired-certificate cases match an
/// expired certificate, appointments fall on today and the next days, and completed
/// requests carry real request/clearance dates for turnaround time.
/// A fixed random seed makes every run produce the same data.
/// </summary>
internal sealed class DemoDataSeeder(ImmunoCareDbContext db, TimeProvider clock) : IDemoDataSeeder
{
    private const int RandomSeed = 20260625;

    // Headline figures (match the dashboard mockup).
    private const int ReadyCount = 982;
    private const int InProcessCount = 201;
    private const int ForActionCount = 65;
    private const int AvailableForDeploymentCount = 92;

    // Open requests per stage (mockup pipeline); completed requests = one per ready crew member.
    private static readonly (MedicalRequestStage Stage, int Count)[] OpenRequestStages =
    [
        (MedicalRequestStage.Requested, 316),
        (MedicalRequestStage.Scheduled, 298),
        (MedicalRequestStage.InProgress, 201),
        (MedicalRequestStage.ForReview, 112),
    ];

    // Share of each request type (mockup: 42.3 / 23.5 / 15.8 / 11.2 / 7.2 %).
    private static readonly (MedicalRequestType Type, double Weight)[] RequestTypeWeights =
    [
        (MedicalRequestType.Peme, 42.3),
        (MedicalRequestType.FitToWork, 23.5),
        (MedicalRequestType.Periodic, 15.8),
        (MedicalRequestType.SpecialExam, 11.2),
        (MedicalRequestType.Other, 7.2),
    ];

    // Validity period and target compliance per certificate type.
    private static readonly (CertificateType Type, int ValidDays, double ValidShare)[] CertificateRules =
    [
        (CertificateType.Peme, 730, 0.962),
        (CertificateType.MedicalCertificate, 730, 0.981),
        (CertificateType.Vaccination, 1095, 0.947),
        (CertificateType.TrainingMedicalFit, 365, 0.974),
    ];

    private static readonly (string Requirement, MedicalCaseStatus Status)[] CaseKinds =
    [
        ("PEME – Incomplete Tests", MedicalCaseStatus.PendingResults),
        ("Expired Medical Certificate", MedicalCaseStatus.ForRenewal),
        ("Additional Diagnostics (CXR)", MedicalCaseStatus.InProcess),
        ("Fit-to-Work Clearance", MedicalCaseStatus.ForReview),
        ("Expired Vaccination Record", MedicalCaseStatus.ForRenewal),
        ("Pending Laboratory Results", MedicalCaseStatus.PendingResults),
        ("Fitness Evaluation Review", MedicalCaseStatus.ForReview),
    ];

    private static readonly string[] FamilyNames =
    [
        "Dela Cruz", "Santos", "Reyes", "Villanueva", "Garcia", "Mendoza", "Torres", "Ramos", "Aquino", "Bautista",
        "Castillo", "Flores", "Gonzales", "Navarro", "Pascual", "Rivera", "Salazar", "Tan", "Lim", "Cruz",
        "Domingo", "Fernandez", "Lopez", "Marquez", "Morales", "Ocampo", "Perez", "Soriano", "Valdez", "Zamora",
    ];

    private static readonly string[] GivenNames =
    [
        "Mark", "Miron", "Alvin", "Carlo", "Jose", "Juan", "Paolo", "Rafael", "Miguel", "Gabriel",
        "Angelo", "Christian", "John", "Jerome", "Kevin", "Ryan", "Arnel", "Ramon", "Dennis", "Edwin",
        "Maria", "Ana", "Grace", "Joy", "Kristine", "Liza", "Rose", "Camille", "Andrea", "Patricia",
    ];

    private static readonly string[] Positions =
    [
        "Master", "Chief Officer", "Second Officer", "Third Officer", "Chief Engineer", "Second Engineer",
        "Third Engineer", "Electrician", "Bosun", "Able Seaman", "Ordinary Seaman", "Oiler", "Wiper",
        "Chief Cook", "Messman", "Fitter",
    ];

    // Fictional demo clinics.
    private static readonly (string Name, string City)[] ClinicSeeds =
    [
        ("HealthFirst Clinic – Pasay", "Pasay"),
        ("PrimeCare Medical Center", "Makati"),
        ("MetroHealth Clinic", "Manila"),
        ("SeaMed Diagnostics", "Cebu City"),
        ("Harbor Medical Center", "Iloilo City"),
        ("MariStar Health Clinic", "Davao City"),
        ("BayView Medical Clinic", "Batangas City"),
        ("Northport Medical Center", "Manila"),
    ];

    // Today's appointment slots (mockup): local time, clinic index, type, crew count.
    private static readonly (TimeOnly Time, int Clinic, AppointmentType Type, int Crew)[] TodaySlots =
    [
        (new TimeOnly(8, 0), 0, AppointmentType.Peme, 12),
        (new TimeOnly(10, 30), 1, AppointmentType.FitToWork, 8),
        (new TimeOnly(13, 30), 2, AppointmentType.LaboratoryDiagnostics, 15),
        (new TimeOnly(15, 0), 3, AppointmentType.Vaccination, 2),
    ];

    private static readonly TimeOnly[] LaterSlotTimes = [new(8, 0), new(10, 30), new(13, 30), new(15, 0)];

    private readonly Random _random = new(RandomSeed);

    public async Task<DemoSeedResult> SeedAsync(CancellationToken cancellationToken)
    {
        if (await db.CrewMembers.AnyAsync(cancellationToken))
        {
            return new DemoSeedResult(false, new Dictionary<string, int>());
        }

        var now = clock.GetLocalNow();
        var today = DateOnly.FromDateTime(now.DateTime);

        var clinics = CreateClinics();
        var crew = CreateCrew(today);
        var cases = CreateCases(crew, now, today);
        var certificates = CreateCertificates(crew, cases, today);
        var requests = CreateRequests(crew, clinics, now);
        var appointments = CreateAppointments(requests, clinics, now, today);
        var snapshots = CreateSnapshots(today);

        db.ChangeTracker.AutoDetectChangesEnabled = false;
        db.Clinics.AddRange(clinics);
        db.CrewMembers.AddRange(crew);
        db.MedicalCases.AddRange(cases);
        db.MedicalCertificates.AddRange(certificates);
        db.MedicalRequests.AddRange(requests);
        db.Appointments.AddRange(appointments);
        db.ReadinessSnapshots.AddRange(snapshots);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new DemoSeedResult(true, new Dictionary<string, int>
        {
            ["clinics"] = clinics.Count,
            ["crew_members"] = crew.Count,
            ["medical_cases"] = cases.Count,
            ["medical_certificates"] = certificates.Count,
            ["medical_requests"] = requests.Count,
            ["appointments"] = appointments.Count,
            ["readiness_snapshots"] = snapshots.Count,
        });
    }

    private static List<Clinic> CreateClinics() =>
        ClinicSeeds.Select(c => new Clinic { Id = Guid.CreateVersion7(), Name = c.Name, City = c.City }).ToList();

    private List<CrewMember> CreateCrew(DateOnly today)
    {
        var statuses = Enumerable.Repeat(MedicalReadiness.Ready, ReadyCount)
            .Concat(Enumerable.Repeat(MedicalReadiness.InProcess, InProcessCount))
            .Concat(Enumerable.Repeat(MedicalReadiness.ForAction, ForActionCount))
            .ToArray();
        _random.Shuffle(statuses);

        var crew = statuses.Select((status, i) => new CrewMember
        {
            Id = Guid.CreateVersion7(),
            EmployeeNumber = $"CRW-{i + 1:D5}",
            FamilyName = Pick(FamilyNames),
            GivenName = Pick(GivenNames),
            Position = Pick(Positions),
            Readiness = status,
            IsActive = true,
            JoinedOn = today.AddDays(-_random.Next(60, 6 * 365)),
        }).ToList();

        foreach (var member in crew.Where(c => c.Readiness == MedicalReadiness.Ready)
                     .OrderBy(_ => _random.Next()).Take(AvailableForDeploymentCount))
        {
            member.AvailableForDeployment = true;
        }

        return crew;
    }

    /// <summary>One open case per "For Action" crew member, plus resolved cases for history.</summary>
    private List<MedicalCase> CreateCases(List<CrewMember> crew, DateTimeOffset now, DateOnly today)
    {
        var cases = new List<MedicalCase>();

        foreach (var member in crew.Where(c => c.Readiness == MedicalReadiness.ForAction))
        {
            var kind = Pick(CaseKinds);
            cases.Add(new MedicalCase
            {
                Id = Guid.CreateVersion7(),
                CrewMemberId = member.Id,
                Requirement = kind.Requirement,
                Status = kind.Status,
                DueDate = today.AddDays(_random.Next(-5, 22)), // a few already overdue
                OpenedAt = now.AddDays(-_random.Next(1, 31)).ToUniversalTime(),
            });
        }

        foreach (var member in crew.Where(c => c.Readiness == MedicalReadiness.Ready).OrderBy(_ => _random.Next()).Take(150))
        {
            var kind = Pick(CaseKinds);
            var opened = now.AddDays(-_random.Next(30, 180));
            cases.Add(new MedicalCase
            {
                Id = Guid.CreateVersion7(),
                CrewMemberId = member.Id,
                Requirement = kind.Requirement,
                Status = kind.Status,
                DueDate = DateOnly.FromDateTime(opened.AddDays(21).DateTime),
                OpenedAt = opened.ToUniversalTime(),
                ResolvedAt = opened.AddDays(_random.Next(2, 20)).ToUniversalTime(),
            });
        }

        return cases;
    }

    /// <summary>
    /// Four certificates per crew member. A share of each type is expired to give the target compliance,
    /// and crew with an open "Expired …" case always hold the matching expired certificate.
    /// </summary>
    private List<MedicalCertificate> CreateCertificates(List<CrewMember> crew, List<MedicalCase> cases, DateOnly today)
    {
        var mustBeExpired = cases
            .Where(c => c.ResolvedAt is null)
            .Select(c => c.Requirement switch
            {
                "Expired Medical Certificate" => (c.CrewMemberId, CertificateType.MedicalCertificate),
                "Expired Vaccination Record" => (c.CrewMemberId, CertificateType.Vaccination),
                _ => ((Guid, CertificateType)?)null,
            })
            .OfType<(Guid, CertificateType)>()
            .ToHashSet();

        var certificates = new List<MedicalCertificate>(crew.Count * CertificateRules.Length);
        foreach (var (type, validDays, validShare) in CertificateRules)
        {
            var expiredQuota = (int)Math.Round(crew.Count * (1 - validShare));
            var forced = crew.Where(c => mustBeExpired.Contains((c.Id, type))).Select(c => c.Id).ToHashSet();
            var expired = crew.Where(c => !forced.Contains(c.Id) && c.Readiness != MedicalReadiness.Ready)
                .Concat(crew.Where(c => c.Readiness == MedicalReadiness.Ready && !c.AvailableForDeployment))
                .OrderBy(_ => _random.Next())
                .Take(Math.Max(expiredQuota - forced.Count, 0))
                .Select(c => c.Id)
                .Concat(forced)
                .ToHashSet();

            foreach (var member in crew)
            {
                DateOnly issued, expires;
                if (expired.Contains(member.Id))
                {
                    expires = today.AddDays(-_random.Next(1, 121));
                    issued = expires.AddDays(-validDays);
                }
                else
                {
                    issued = today.AddDays(-_random.Next(0, validDays - 30));
                    expires = issued.AddDays(validDays);
                }

                certificates.Add(new MedicalCertificate
                {
                    Id = Guid.CreateVersion7(),
                    CrewMemberId = member.Id,
                    Type = type,
                    IssuedOn = issued,
                    ExpiresOn = expires,
                });
            }
        }

        return certificates;
    }

    /// <summary>
    /// One completed request per ready crew member over the last 180 days (turnaround improving
    /// from about 6 to 4 days), and open requests per stage: in-process crew first, then ready crew renewing.
    /// </summary>
    private List<MedicalRequest> CreateRequests(List<CrewMember> crew, List<Clinic> clinics, DateTimeOffset now)
    {
        var requests = new List<MedicalRequest>();

        foreach (var member in crew.Where(c => c.Readiness == MedicalReadiness.Ready))
        {
            var ageDays = _random.Next(5, 181);
            var turnaroundDays = Math.Max(1.0, 4.0 + ageDays / 180.0 * 2.0 + (_random.NextDouble() - 0.5) * 2.0);
            var requestedAt = now.AddDays(-ageDays).AddHours(-_random.Next(0, 9));
            requests.Add(new MedicalRequest
            {
                Id = Guid.CreateVersion7(),
                CrewMemberId = member.Id,
                Type = PickRequestType(),
                Stage = MedicalRequestStage.Completed,
                ClinicId = Pick(clinics).Id,
                RequestedAt = requestedAt.ToUniversalTime(),
                CompletedAt = requestedAt.AddDays(turnaroundDays).ToUniversalTime(),
            });
        }

        var owners = crew.Where(c => c.Readiness == MedicalReadiness.InProcess).OrderBy(_ => _random.Next())
            .Concat(crew.Where(c => c.Readiness == MedicalReadiness.Ready).OrderBy(_ => _random.Next()))
            .GetEnumerator();

        foreach (var (stage, count) in OpenRequestStages)
        {
            var (minAge, maxAge) = stage switch
            {
                MedicalRequestStage.Requested => (0, 6),
                MedicalRequestStage.Scheduled => (2, 10),
                MedicalRequestStage.InProgress => (5, 16),
                _ => (7, 21),
            };

            for (var i = 0; i < count && owners.MoveNext(); i++)
            {
                requests.Add(new MedicalRequest
                {
                    Id = Guid.CreateVersion7(),
                    CrewMemberId = owners.Current.Id,
                    Type = PickRequestType(),
                    Stage = stage,
                    ClinicId = stage == MedicalRequestStage.Requested ? null : Pick(clinics).Id,
                    RequestedAt = now.AddDays(-_random.Next(minAge, maxAge + 1)).AddHours(-_random.Next(0, 9)).ToUniversalTime(),
                });
            }
        }

        return requests;
    }

    /// <summary>Appointments for scheduled requests: today's slots as in the mockup, the rest over the next 9 days.</summary>
    private List<Appointment> CreateAppointments(List<MedicalRequest> requests, List<Clinic> clinics, DateTimeOffset now, DateOnly today)
    {
        var scheduled = new Queue<MedicalRequest>(requests.Where(r => r.Stage == MedicalRequestStage.Scheduled));
        var appointments = new List<Appointment>();

        foreach (var (time, clinicIndex, type, crewCount) in TodaySlots)
        {
            for (var i = 0; i < crewCount && scheduled.Count > 0; i++)
            {
                var request = scheduled.Dequeue();
                request.ClinicId = clinics[clinicIndex].Id;
                appointments.Add(NewAppointment(request, clinics[clinicIndex], type, today, time, now.Offset));
            }
        }

        var day = 1;
        while (scheduled.Count > 0)
        {
            foreach (var time in LaterSlotTimes)
            {
                var clinic = Pick(clinics);
                var type = Pick(Enum.GetValues<AppointmentType>());
                for (var i = _random.Next(3, 13); i > 0 && scheduled.Count > 0; i--)
                {
                    var request = scheduled.Dequeue();
                    request.ClinicId = clinic.Id;
                    appointments.Add(NewAppointment(request, clinic, type, today.AddDays(day), time, now.Offset));
                }
            }

            day = day % 9 + 1;
        }

        return appointments;
    }

    private static Appointment NewAppointment(
        MedicalRequest request, Clinic clinic, AppointmentType type, DateOnly date, TimeOnly time, TimeSpan offset) => new()
    {
        Id = Guid.CreateVersion7(),
        CrewMemberId = request.CrewMemberId,
        ClinicId = clinic.Id,
        Type = type,
        ScheduledAt = new DateTimeOffset(date.ToDateTime(time), offset).ToUniversalTime(),
    };

    /// <summary>Month-end history for the six months before this one: readiness and compliance improving steadily.</summary>
    private static List<ReadinessSnapshot> CreateSnapshots(DateOnly today)
    {
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        int[] totals = [1180, 1188, 1195, 1201, 1205, 1209];
        decimal[] readyPercents = [72.4m, 74.0m, 75.9m, 76.8m, 77.8m, 78.3m];
        decimal[] compliance = [95.1m, 95.6m, 96.0m, 96.4m, 96.8m, 97.2m];

        return Enumerable.Range(0, 6).Select(i => new ReadinessSnapshot
        {
            Month = thisMonth.AddMonths(i - 6),
            TotalCrew = totals[i],
            MedicallyReady = (int)Math.Round(totals[i] * readyPercents[i] / 100m),
            CompliancePercent = compliance[i],
            TargetPercent = 95m,
        }).ToList();
    }

    private T Pick<T>(IReadOnlyList<T> items) => items[_random.Next(items.Count)];

    private MedicalRequestType PickRequestType()
    {
        var roll = _random.NextDouble() * RequestTypeWeights.Sum(w => w.Weight);
        foreach (var (type, weight) in RequestTypeWeights)
        {
            if ((roll -= weight) < 0)
            {
                return type;
            }
        }

        return MedicalRequestType.Other;
    }
}
