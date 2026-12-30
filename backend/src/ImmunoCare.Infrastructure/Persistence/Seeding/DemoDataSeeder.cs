using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clients;
using ImmunoCare.Infrastructure.Auditing;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Crew;
using ImmunoCare.Domain.Deployments;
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
internal sealed class DemoDataSeeder(
    ImmunoCareDbContext db,
    TimeProvider clock,
    ChangeHistoryScope changeHistory,
    IStandardLookupSync standardLookups,
    IStandardServiceCoverageSync standardServiceCoverage,
    IDemoClinicSeeder demoClinics,
    IDemoCostSeeder demoCosts) : IDemoDataSeeder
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
        (MedicalRequestStage.PendingApproval, 316),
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

    // Fictional demo clinics. The first three are Step 3's sample clinics: DemoClinicSeeder gives them their
    // details (section 12.11, item 4). The others have no hours or services, so Step 3 doesn't offer them.
    private static readonly (string Name, string City)[] ClinicSeeds =
    [
        (DemoClinicSeeder.Clinics[0].Name, DemoClinicSeeder.Clinics[0].City),
        (DemoClinicSeeder.Clinics[1].Name, DemoClinicSeeder.Clinics[1].City),
        (DemoClinicSeeder.Clinics[2].Name, DemoClinicSeeder.Clinics[2].City),
        ("SeaMed Diagnostics", "Cebu City"),
        ("Harbor Medical Center", "Iloilo City"),
        ("MariStar Health Clinic", "Davao City"),
        ("BayView Medical Clinic", "Batangas City"),
        ("Northport Medical Center", "Manila"),
    ];

    // Fictional demo vessels; the IMO numbers are made up (7 digits, not real ships).
    private static readonly (string Name, string Imo)[] VesselSeeds =
    [
        ("MV Ocean Star", "9000001"),
        ("MV Pacific Dawn", "9000002"),
        ("MV Coral Horizon", "9000003"),
        ("MT Visayan Pride", "9000004"),
        ("MV Northern Light", "9000005"),
        ("MV Silver Tide", "9000006"),
    ];

    // Today's appointment slots (mockup): local time, clinic index, type, crew count.
    private static readonly (TimeOnly Time, int Clinic, AppointmentType Type, int Crew)[] TodaySlots =
    [
        (new TimeOnly(8, 0), 0, AppointmentType.Peme, 12),
        (new TimeOnly(10, 30), 1, AppointmentType.FitToWork, 8),
        (new TimeOnly(13, 30), 2, AppointmentType.LaboratoryDiagnostics, 15),
        (new TimeOnly(15, 0), 3, AppointmentType.Vaccination, 2),
    ];

    /// <summary>
    /// The 2026 Philippine regular holidays (medical-request-detail.md, decision 2). Eid'l Fitr, Eid'l Adha and the
    /// special non-working days are left out until confirmed. The RequestDetail migration adds the same rows to
    /// existing Manila clients.
    /// </summary>
    internal static readonly (DateOnly Date, string Name)[] PhilippineHolidays2026 =
    [
        (new(2026, 1, 1), "New Year's Day"),
        (new(2026, 4, 2), "Maundy Thursday"),
        (new(2026, 4, 3), "Good Friday"),
        (new(2026, 4, 9), "Araw ng Kagitingan"),
        (new(2026, 5, 1), "Labor Day"),
        (new(2026, 6, 12), "Independence Day"),
        (new(2026, 8, 31), "National Heroes Day"),
        (new(2026, 11, 30), "Bonifacio Day"),
        (new(2026, 12, 25), "Christmas Day"),
        (new(2026, 12, 30), "Rizal Day"),
    ];

    private static readonly TimeOnly[] LaterSlotTimes = [new(8, 0), new(10, 30), new(13, 30), new(15, 0)];

    /// <summary>Fictional client that receives all the demo data.</summary>
    public const string DemoClientCode = "DEMO";

    /// <summary>Fictional client with no data: shows that clients are isolated and how an empty dashboard looks.</summary>
    public const string EmptyClientCode = "NEWCO";

    public const string DemoTimeZoneId = "Asia/Manila";

    private readonly Random _random = new(RandomSeed);

    // A second generator for the data added in the medical-request module, so the original figures stay the same.
    private readonly Random _requestRandom = new(RandomSeed + 1);
    private int _clientId;

    public async Task<DemoSeedResult> SeedAsync(CancellationToken cancellationToken)
    {
        // Thousands of fictional rows: no change history entries for them (Development, and the staging fixtures).
        changeHistory.Suppressed = true;

        // Clients are not client-owned, so this check sees every client regardless of the current one.
        if (await db.Clients.AnyAsync(cancellationToken))
        {
            return new DemoSeedResult(false, new Dictionary<string, int>());
        }

        // Demo data is laid out in the demo clients' own time zone (08:00 Manila time, not server time).
        var now = TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(DemoTimeZoneId));
        var today = DateOnly.FromDateTime(now.DateTime);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Save the clients first: every other row needs a real ClientId.
        var demo = new Client
        {
            Code = DemoClientCode, Name = "Demo Maritime Services (fictional)", TimeZoneId = DemoTimeZoneId,
        };
        var empty = new Client
        {
            Code = EmptyClientCode, Name = "New Client Co. (fictional, no data yet)", TimeZoneId = DemoTimeZoneId,
        };
        db.Clients.AddRange(demo, empty);
        await db.SaveChangesAsync(cancellationToken);
        _clientId = demo.Id;

        // Every client gets the standard purposes and requesting units.
        await standardLookups.SyncClientAsync(demo.Id, cancellationToken);
        await standardLookups.SyncClientAsync(empty.Id, cancellationToken);
        await standardServiceCoverage.SyncClientAsync(demo.Id, cancellationToken);
        await standardServiceCoverage.SyncClientAsync(empty.Id, cancellationToken);
        var purposeIds = await db.MedicalRequestPurposes.IgnoreQueryFilters()
            .Where(p => p.ClientId == demo.Id).ToDictionaryAsync(p => p.Code, p => p.Id, cancellationToken);
        var hrUnitId = await db.RequestingUnits.IgnoreQueryFilters()
            .Where(u => u.ClientId == demo.Id && u.Code == StandardLookups.HrManningCode).Select(u => u.Id).SingleAsync(cancellationToken);

        var clinics = CreateClinics();
        var crew = CreateCrew(today);
        var cases = CreateCases(crew, now, today);
        var certificates = CreateCertificates(crew, cases, today);
        var requests = CreateRequests(crew, clinics, now);
        var appointments = CreateAppointments(requests, clinics, now, today);
        var snapshots = CreateSnapshots(today);
        var counters = CompleteRequestDetails(requests, purposeIds, hrUnitId);
        var vessels = CreateVessels();
        var deployments = CreateDeployments(crew, vessels, today);

        db.ChangeTracker.AutoDetectChangesEnabled = false;
        db.Clinics.AddRange(clinics);
        db.CrewMembers.AddRange(crew);
        db.MedicalCases.AddRange(cases);
        db.MedicalCertificates.AddRange(certificates);
        db.MedicalRequests.AddRange(requests);
        db.Appointments.AddRange(appointments);
        db.ReadinessSnapshots.AddRange(snapshots);
        db.RequestNumberCounters.AddRange(counters);
        db.Vessels.AddRange(vessels);
        db.CrewDeployments.AddRange(deployments);
        // The demo client's coverage policy (fictional): company covered by default. The empty client has none,
        // like a real client whose policy hasn't been decided (docs/architecture/medical-request-draft.md, 11.10).
        db.CoveragePolicies.Add(new CoveragePolicy
        {
            ClientId = demo.Id,
            CoverageType = CoverageType.CompanyCovered,
            Name = CoveragePolicy.DefaultName(CoverageType.CompanyCovered),
        });
        // Both demo clients work on Manila time: the 2026 Philippine regular holidays (medical-request-detail.md, decision 2).
        var holidays = new[] { demo.Id, empty.Id }
            .SelectMany(clientId => PhilippineHolidays2026.Select(h => new ClientHoliday { ClientId = clientId, Date = h.Date, Name = h.Name }))
            .ToList();
        db.ClientHolidays.AddRange(holidays);

        await db.SaveChangesAsync(cancellationToken);

        // Step 3's sample clinics: contact details, hours, services, accreditations and closures.
        db.ChangeTracker.AutoDetectChangesEnabled = true;
        await demoClinics.SeedAsync(cancellationToken);

        // The Cost & Coverage tab's PEME policy, prices and benchmark (for business review). The start-up backfill
        // prices the demo requests from them.
        await demoCosts.SeedAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new DemoSeedResult(true, new Dictionary<string, int>
        {
            ["Clients"] = 2,
            ["Clinics"] = clinics.Count,
            ["CrewMembers"] = crew.Count,
            ["MedicalCases"] = cases.Count,
            ["MedicalCertificates"] = certificates.Count,
            ["MedicalRequests"] = requests.Count,
            ["Appointments"] = appointments.Count,
            ["ReadinessSnapshots"] = snapshots.Count,
            ["Vessels"] = vessels.Count,
            ["CrewDeployments"] = deployments.Count,
            ["CoveragePolicies"] = 2,
            ["ClientHolidays"] = holidays.Count,
        });
    }

    private List<Clinic> CreateClinics() =>
        ClinicSeeds.Select(c => new Clinic { ClientId = _clientId, Name = c.Name, City = c.City, TimeZoneId = DemoTimeZoneId }).ToList();

    private List<CrewMember> CreateCrew(DateOnly today)
    {
        var statuses = Enumerable.Repeat(MedicalReadiness.Ready, ReadyCount)
            .Concat(Enumerable.Repeat(MedicalReadiness.InProcess, InProcessCount))
            .Concat(Enumerable.Repeat(MedicalReadiness.ForAction, ForActionCount))
            .ToArray();
        _random.Shuffle(statuses);

        var crew = statuses.Select((status, i) => new CrewMember
        {
            ClientId = _clientId,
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
                ClientId = _clientId,
                CrewMember = member,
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
                ClientId = _clientId,
                CrewMember = member,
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
                "Expired Medical Certificate" => (c.CrewMember, CertificateType.MedicalCertificate),
                "Expired Vaccination Record" => (c.CrewMember, CertificateType.Vaccination),
                _ => ((CrewMember, CertificateType)?)null,
            })
            .OfType<(CrewMember, CertificateType)>()
            .ToHashSet();

        var certificates = new List<MedicalCertificate>(crew.Count * CertificateRules.Length);
        foreach (var (type, validDays, validShare) in CertificateRules)
        {
            var expiredQuota = (int)Math.Round(crew.Count * (1 - validShare));
            var forced = crew.Where(c => mustBeExpired.Contains((c, type))).ToHashSet();
            var expired = crew.Where(c => !forced.Contains(c) && c.Readiness != MedicalReadiness.Ready)
                .Concat(crew.Where(c => c.Readiness == MedicalReadiness.Ready && !c.AvailableForDeployment))
                .OrderBy(_ => _random.Next())
                .Take(Math.Max(expiredQuota - forced.Count, 0))
                .Concat(forced)
                .ToHashSet();

            foreach (var member in crew)
            {
                DateOnly issued, expires;
                if (expired.Contains(member))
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
                    ClientId = _clientId,
                    CrewMember = member,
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
                ClientId = _clientId,
                CrewMember = member,
                Type = PickRequestType(),
                Stage = MedicalRequestStage.Completed,
                Clinic = Pick(clinics),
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
                MedicalRequestStage.PendingApproval => (0, 6),
                MedicalRequestStage.Scheduled => (2, 10),
                MedicalRequestStage.InProgress => (5, 16),
                _ => (7, 21),
            };

            for (var i = 0; i < count && owners.MoveNext(); i++)
            {
                requests.Add(new MedicalRequest
                {
                    ClientId = _clientId,
                    CrewMember = owners.Current,
                    Type = PickRequestType(),
                    Stage = stage,
                    Clinic = stage == MedicalRequestStage.PendingApproval ? null : Pick(clinics),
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
                request.Clinic = clinics[clinicIndex];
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
                    request.Clinic = clinic;
                    appointments.Add(NewAppointment(request, clinic, type, today.AddDays(day), time, now.Offset));
                }
            }

            day = day % 9 + 1;
        }

        return appointments;
    }

    private Appointment NewAppointment(
        MedicalRequest request, Clinic clinic, AppointmentType type, DateOnly date, TimeOnly time, TimeSpan offset) => new()
    {
        ClientId = _clientId,
        CrewMember = request.CrewMember,
        Clinic = clinic,
        Type = type,
        ScheduledAt = new DateTimeOffset(date.ToDateTime(time), offset).ToUniversalTime(),
    };

    /// <summary>Month-end history for the six months before this one: readiness and compliance improving steadily.</summary>
    private List<ReadinessSnapshot> CreateSnapshots(DateOnly today)
    {
        var thisMonth = new DateOnly(today.Year, today.Month, 1);
        int[] totals = [1180, 1188, 1195, 1201, 1205, 1209];
        decimal[] readyPercents = [72.4m, 74.0m, 75.9m, 76.8m, 77.8m, 78.3m];
        decimal[] compliance = [95.1m, 95.6m, 96.0m, 96.4m, 96.8m, 97.2m];

        return Enumerable.Range(0, 6).Select(i => new ReadinessSnapshot
        {
            ClientId = _clientId,
            Month = thisMonth.AddMonths(i - 6),
            TotalCrew = totals[i],
            MedicallyReady = (int)Math.Round(totals[i] * readyPercents[i] / 100m),
            CompliancePercent = compliance[i],
            TargetPercent = 95m,
        }).ToList();
    }

    /// <summary>
    /// The Step 1 details of the demo requests (all submitted, none drafts): the purpose matching their category,
    /// HR as the requester, a few urgent ones, a target a week after the request, and request numbers in request
    /// order per Manila year, each with its final number (section 14.4) in the same order. Returns the matching
    /// counters of both series.
    /// </summary>
    private List<RequestNumberCounter> CompleteRequestDetails(
        List<MedicalRequest> requests,
        IReadOnlyDictionary<string, int> purposeIds,
        int requestingUnitId)
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(DemoTimeZoneId);
        var counters = new List<RequestNumberCounter>();
        foreach (var year in requests
                     .Select(r => (Request: r, Local: TimeZoneInfo.ConvertTime(r.RequestedAt!.Value, zone)))
                     .OrderBy(r => r.Local)
                     .GroupBy(r => r.Local.Year))
        {
            var sequence = 0;
            foreach (var (request, local) in year)
            {
                request.RequestNumber = RequestNumber.Format(year.Key, ++sequence);
                request.SubmissionNumber = SubmissionNumber.Format(year.Key, sequence);
                request.RequestType = MedicalRequestKind.MedicalService;
                request.PurposeId = purposeIds[StandardLookups.PurposeCodeFor(request.Type)];
                request.RequestingUnitId = requestingUnitId;
                request.Priority = _requestRandom.NextDouble() switch
                {
                    < 0.03 => MedicalRequestPriority.Critical,
                    < 0.15 => MedicalRequestPriority.Urgent,
                    _ => MedicalRequestPriority.Standard,
                };
                request.TargetCompletionDate = DateOnly.FromDateTime(local.DateTime).AddDays(7);
            }

            counters.Add(new RequestNumberCounter { ClientId = _clientId, Year = year.Key, LastNumber = sequence });
            counters.Add(new RequestNumberCounter
            {
                ClientId = _clientId, Series = SubmissionNumber.Series, Year = year.Key, LastNumber = sequence,
            });
        }

        return counters;
    }

    private List<Vessel> CreateVessels() => CreateVessels(_clientId);

    internal static List<Vessel> CreateVessels(int clientId) =>
        VesselSeeds.Select(v => new Vessel { ClientId = clientId, Name = v.Name, ImoNumber = v.Imo }).ToList();

    /// <summary>
    /// Crew available for deployment have a planned joining in the next two months; some other ready crew are on
    /// board; a few have finished assignments (which can no longer be chosen for a request).
    /// </summary>
    private List<CrewDeployment> CreateDeployments(List<CrewMember> crew, List<Vessel> vessels, DateOnly today)
    {
        var deployments = new List<CrewDeployment>();

        CrewDeployment Assign(CrewMember member, DeploymentStatus status, DateOnly joiningDate) => new()
        {
            ClientId = _clientId,
            CrewMember = member,
            Vessel = vessels[_requestRandom.Next(vessels.Count)],
            Position = member.Position,
            JoiningDate = joiningDate,
            Status = status,
        };

        foreach (var member in crew.Where(c => c.AvailableForDeployment))
        {
            deployments.Add(Assign(member, DeploymentStatus.Planned, today.AddDays(_requestRandom.Next(7, 61))));
        }

        foreach (var member in crew.Where(c => c.Readiness == MedicalReadiness.Ready && !c.AvailableForDeployment).Take(300))
        {
            deployments.Add(Assign(member, DeploymentStatus.Onboard, today.AddDays(-_requestRandom.Next(10, 200))));
        }

        foreach (var member in crew.Where(c => c.Readiness != MedicalReadiness.Ready).Take(100))
        {
            deployments.Add(Assign(member, DeploymentStatus.Completed, today.AddDays(-_requestRandom.Next(250, 500))));
        }

        return deployments;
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
