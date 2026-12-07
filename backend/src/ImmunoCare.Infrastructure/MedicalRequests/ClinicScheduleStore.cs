using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Step 3 of drafts in the database (docs/architecture/medical-request-draft.md, section 12). Like the Step 1 and 2
/// stores: every query is limited to the current client by the DbContext's filters, drafts to the current user's own,
/// and the change history of each save (including <c>ScheduleWarningsAcknowledged</c>) is written in the same
/// transaction by the interceptor.
/// </summary>
internal sealed class ClinicScheduleStore(ImmunoCareDbContext db, ICurrentUser currentUser) : IClinicScheduleStore
{
    public Task<DraftScheduleFacts?> GetDraftFactsAsync(int draftId, CancellationToken cancellationToken) =>
        DraftFactsAsync(OwnRequests().Where(r => r.Id == draftId), cancellationToken);

    public Task<ClinicFacts?> GetClinicAsync(int clinicId, CancellationToken cancellationToken) =>
        ClinicQueries.FactsAsync(db, clinicId, cancellationToken);

    public async Task<IReadOnlyList<ClinicFacts>> ListOfferedClinicsAsync(
        IReadOnlyCollection<int> serviceTypeIds, CancellationToken cancellationToken)
    {
        if (serviceTypeIds.Count == 0)
        {
            return [];
        }

        var clinics = await ClinicQueries.Offering(db, serviceTypeIds.Distinct().ToList())
            .AsNoTracking()
            .AsSplitQuery()
            .Include(c => c.ServiceTypes)
            .Include(c => c.OperatingHours)
            .Include(c => c.Closures)
            .OrderBy(c => c.Name)
            .ToListAsync(cancellationToken);
        return clinics.Select(ClinicQueries.ToFacts).ToList();
    }

    public async Task<SlotBookings> CountBookingsAsync(
        IReadOnlyCollection<int> clinicIds, DateOnly from, DateOnly to, int? excludeDraftId, CancellationToken cancellationToken)
    {
        if (clinicIds.Count == 0)
        {
            return SlotBookings.None;
        }

        // Every request of the client counts, not just the user's own (section 12.3); drafts never do, and a rejected
        // or cancelled request has released its slot (MedicalRequest.HoldsSlot; written out here for SQL).
        var ids = clinicIds.Distinct().ToList();
        var counts = await db.MedicalRequests.AsNoTracking()
            .Where(r => r.ClinicId != null && ids.Contains(r.ClinicId.Value)
                        && r.Stage != MedicalRequestStage.Draft
                        && r.Stage != MedicalRequestStage.Rejected
                        && r.Stage != MedicalRequestStage.Cancelled
                        && r.AppointmentDate != null && r.AppointmentDate >= from && r.AppointmentDate <= to
                        && r.AppointmentStartTime != null
                        && (excludeDraftId == null || r.Id != excludeDraftId))
            .GroupBy(r => new { ClinicId = r.ClinicId!.Value, Date = r.AppointmentDate!.Value, Time = r.AppointmentStartTime!.Value })
            .Select(g => new { g.Key.ClinicId, g.Key.Date, g.Key.Time, Count = g.Count() })
            .ToListAsync(cancellationToken);
        return new SlotBookings(counts.ToDictionary(c => (c.ClinicId, c.Date, c.Time), c => c.Count));
    }

    public async Task<DraftUpdateOutcome> UpdateAsync(int draftId, uint version, ClinicScheduleDetails details, CancellationToken cancellationToken)
    {
        var request = await OwnRequests().SingleOrDefaultAsync(r => r.Id == draftId, cancellationToken);
        if (request is null)
        {
            return new DraftUpdateOutcome(DraftSaveOutcome.NotFound);
        }

        if (request.Stage != MedicalRequestStage.Draft)
        {
            return new DraftUpdateOutcome(DraftSaveOutcome.NotADraft);
        }

        if (request.Version != version)
        {
            return new DraftUpdateOutcome(DraftSaveOutcome.StaleVersion);
        }

        request.UpdateClinicSchedule(details);
        // As in Step 2: the row is always updated, so the UPDATE carries "WHERE xmin = version" and the version moves
        // on even when nothing changed.
        var entry = db.Entry(request);
        entry.Property(r => r.Version).OriginalValue = version;
        entry.Property(r => r.ModifiedAt).IsModified = true;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new DraftUpdateOutcome(DraftSaveOutcome.StaleVersion);
        }

        return new DraftUpdateOutcome(DraftSaveOutcome.Saved, new DraftSaved(request.Id, request.RequestNumber, request.Stage, request.Version));
    }

    public async Task<StoredClinicSchedule?> GetStoredAsync(int draftId, CancellationToken cancellationToken)
    {
        var drafts = OwnRequests().Where(r => r.Id == draftId && r.Stage == MedicalRequestStage.Draft);
        var saved = await drafts.AsNoTracking()
            .Select(r => new { r.ClinicId, r.AppointmentDate, r.AppointmentStartTime, r.AppointmentTimeZoneId, r.ScheduleWarningsAcknowledged })
            .SingleOrDefaultAsync(cancellationToken);
        if (saved is null)
        {
            return null;
        }

        var draft = await DraftFactsAsync(drafts, cancellationToken);
        if (draft is null)
        {
            return null;
        }

        // Whatever the clinic's status now: its name shows even if it was deactivated since.
        var clinic = saved.ClinicId is { } clinicId ? await ClinicQueries.FactsAsync(db, clinicId, cancellationToken) : null;
        return new StoredClinicSchedule(
            clinic, saved.AppointmentDate, saved.AppointmentStartTime, saved.AppointmentTimeZoneId, saved.ScheduleWarningsAcknowledged, draft);
    }

    /// <summary>What Step 3 needs from the draft's Steps 1 and 2; null when <paramref name="draft"/> finds nothing.</summary>
    private async Task<DraftScheduleFacts?> DraftFactsAsync(IQueryable<MedicalRequest> draft, CancellationToken cancellationToken)
    {
        var row = await (
                from r in draft.AsNoTracking()
                select new
                {
                    r.Id,
                    r.PurposeId,
                    r.TargetCompletionDate,
                    r.PackageId,
                    r.CoverageType,
                    r.CompanySharePercent,
                    Turnaround = db.MedicalPackages.Where(p => p.Id == r.PackageId).Select(p => p.TypicalTurnaroundWorkingDays).FirstOrDefault(),
                    JoiningDate = db.CrewDeployments.Where(d => d.Id == r.DeploymentId).Select(d => (DateOnly?)d.JoiningDate).FirstOrDefault(),
                })
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var services = await (
                from s in db.MedicalRequestServices.AsNoTracking()
                where s.MedicalRequestId == row.Id
                join t in db.MedicalServiceTypes on s.ServiceTypeId equals t.Id
                orderby t.SortOrder, t.Name
                select new { s.ServiceTypeId, t.Name, t.RequiresOtherText, s.OtherText })
            .ToListAsync(cancellationToken);

        // Step 2 is complete when its saved values pass its advance rules (section 11.4), as GET drafts/{id} reports.
        var stepTwo = new ParsedServiceCoverage(
            ServiceCoverageMode.Advance,
            services.Select(s => s.ServiceTypeId).ToList(),
            services.FirstOrDefault(s => s.RequiresOtherText)?.OtherText,
            row.PackageId,
            row.CoverageType,
            row.CompanySharePercent);
        var stepTwoFacts = await ServiceCoverageQueries.FactsAsync(
            db, row.PurposeId, stepTwo.ServiceTypeIds, row.PackageId, withPolicy: false, cancellationToken);

        return new DraftScheduleFacts(
            new ScheduleWarningFacts(row.TargetCompletionDate, row.Turnaround, row.JoiningDate),
            stepTwo.ServiceTypeIds,
            services.Select(s => s.Name).ToList(),
            ServiceCoverageValidator.IsComplete(stepTwo, stepTwoFacts));
    }

    /// <summary>The current user's requests (none without a signed-in user).</summary>
    private IQueryable<MedicalRequest> OwnRequests()
    {
        var userId = currentUser.UserId;
        return db.MedicalRequests.Where(r => userId != null && r.CreatedBy == userId);
    }
}

/// <summary>Clinic queries shared by the Step 3 store and lookups, all within the current client.</summary>
internal static class ClinicQueries
{
    /// <summary>Active, accredited clinics: the only ones Step 3 offers.</summary>
    public static IQueryable<Clinic> Offered(ImmunoCareDbContext db) => db.Clinics.Where(c => c.IsActive && c.IsAccredited);

    /// <summary>Offered clinics offering every one of the (distinct) service types; all offered clinics for none.</summary>
    public static IQueryable<Clinic> Offering(ImmunoCareDbContext db, IReadOnlyList<int> distinctServiceTypeIds)
    {
        var offered = Offered(db);
        if (distinctServiceTypeIds.Count == 0)
        {
            return offered;
        }

        var count = distinctServiceTypeIds.Count;
        return offered.Where(c => c.ServiceTypes.Count(s => distinctServiceTypeIds.Contains(s.ServiceTypeId)) == count);
    }

    /// <summary>A clinic of the client with its calendar, whatever its status; null when it isn't in the client.</summary>
    public static async Task<ClinicFacts?> FactsAsync(ImmunoCareDbContext db, int clinicId, CancellationToken cancellationToken)
    {
        var clinic = await db.Clinics.AsNoTracking()
            .AsSplitQuery()
            .Include(c => c.ServiceTypes)
            .Include(c => c.OperatingHours)
            .Include(c => c.Closures)
            .SingleOrDefaultAsync(c => c.Id == clinicId, cancellationToken);
        return clinic is null ? null : ToFacts(clinic);
    }

    /// <summary>Needs the clinic's service types, operating hours and closures loaded.</summary>
    public static ClinicFacts ToFacts(Clinic clinic) => new(
        clinic.Id,
        clinic.Name,
        clinic.City,
        clinic.IsActive,
        clinic.IsAccredited,
        clinic.ServiceTypes.Select(s => s.ServiceTypeId).ToHashSet(),
        new ClinicCalendarFacts(
            clinic.TimeZoneId,
            clinic.SlotLengthMinutes,
            clinic.CapacityPerSlot,
            clinic.OperatingHours
                .GroupBy(h => h.DayOfWeek)
                .ToDictionary(
                    g => g.Key,
                    g => (IReadOnlyList<OpeningInterval>)g.OrderBy(h => h.OpensAt).Select(h => new OpeningInterval(h.OpensAt, h.ClosesAt)).ToList()),
            clinic.Closures.Select(c => c.Date).ToHashSet()));
}
