using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.CrewRecords;

/// <summary>Limited to the current client by the DbContext's filters.</summary>
internal sealed class RecordRenewals(ImmunoCareDbContext db) : IRecordRenewals
{
    public async Task<RecordRenewalView?> PrefillAsync(int crewId, string? certificateTypeCode, CancellationToken cancellationToken)
    {
        var crew = await db.CrewMembers.AsNoTracking()
            .Where(c => c.Id == crewId && c.IsActive)
            .Select(c => new { c.Id, c.EmployeeNumber, c.FamilyName, c.GivenName, c.Position })
            .SingleOrDefaultAsync(cancellationToken);
        if (crew is null)
        {
            return null;
        }

        var record = await (
                from p in db.CrewMedicalProfiles.AsNoTracking()
                where p.CrewMemberId == crewId
                join e in db.MedicalRecordEntries on p.CurrentEntryId equals e.Id
                select new { e.Id, e.Purpose })
            .SingleOrDefaultAsync(cancellationToken);
        var purposeCode = certificateTypeCode is null
            ? RenewalRules.PurposeCode(record?.Purpose)
            : RenewalRules.PurposeCodeFor(certificateTypeCode, record?.Purpose);
        var purposeId = await db.MedicalRequestPurposes
            .Where(p => p.Code == purposeCode && p.IsActive)
            .Select(p => (int?)p.Id)
            .SingleOrDefaultAsync(cancellationToken);
        return new RecordRenewalView(
            new CrewOption(
                crew.Id, crew.EmployeeNumber, crew.FamilyName, crew.GivenName, crew.Position,
                MedicalRequestDisplay.CrewMember(crew.FamilyName, crew.GivenName, crew.EmployeeNumber)),
            purposeId,
            record?.Id);
    }
}
