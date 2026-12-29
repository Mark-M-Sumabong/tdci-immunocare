using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.CrewRecords;

/// <summary>
/// Writes a finalized medical request into the crew member's record (crew-medical-records.md, decision 2), in the caller's
/// transaction: Finalize &amp; Release and the backfill use the same code. A failure throws, so a request is never finalized
/// without its record. Nothing here logs an outcome.
/// </summary>
internal static class FinalizedRecordWriter
{
    /// <param name="request">Finalized and already saved.</param>
    /// <param name="recordedAt">When the record is made: its number has this moment's year on the client's calendar.</param>
    public static async Task WriteAsync(
        ImmunoCareDbContext db, MedicalRequest request, Guid idempotencyKey, DateTimeOffset recordedAt, CancellationToken cancellationToken)
    {
        if (request is not { FinalizedBy: { } finalizedBy, CompletedAt: { } finalizedAt, Clearance: { } clearance, ResultsReleasedAt: { } releasedAt })
        {
            throw new InvalidOperationException($"Request {request.Id} isn't finalized.");
        }

        var clientId = request.ClientId;
        var profile = await CrewProfiles.LockAsync(db, clientId, request.CrewMemberId, cancellationToken);
        var rules = await CrewRecordRules.ReadAsync(db, clientId, cancellationToken);
        var names = await (
                from p in db.MedicalRequestPurposes.IgnoreQueryFilters()
                where p.ClientId == clientId && p.Id == request.PurposeId
                select new
                {
                    p.Code,
                    p.Name,
                    Clinic = db.Clinics.IgnoreQueryFilters().Where(c => c.ClientId == clientId && c.Id == request.ClinicId).Select(c => c.Name).FirstOrDefault(),
                    TimeZoneId = db.Clients.Where(c => c.Id == clientId).Select(c => c.TimeZoneId).Single(),
                })
            .SingleAsync(cancellationToken);
        var zone = TimeZoneInfo.FindSystemTimeZoneById(names.TimeZoneId);
        DateOnly Day(DateTimeOffset instant) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(instant, zone).DateTime);
        var documents = await DocumentsAsync(db, clientId, request.Id, cancellationToken);
        int? Latest(string type) => documents.Where(d => d.IsFinal && d.DocumentTypeCode == type).Select(d => (int?)d.Id).Max();

        var entries = await db.MedicalRecordEntries.IgnoreQueryFilters()
            .Where(e => e.ClientId == clientId && e.CrewMemberId == request.CrewMemberId && e.Status == RecordEntryStatus.Active)
            .ToListAsync(cancellationToken);
        var certificates = await db.CrewCertificates.IgnoreQueryFilters()
            .Include(c => c.Entry)
            .Where(c => c.ClientId == clientId && c.CrewMemberId == request.CrewMemberId && c.State == CertificateState.Current)
            .ToListAsync(cancellationToken);

        var record = FinalizedRecords.Create(
            new FinalizedRequestFacts(
                clientId,
                request.CrewMemberId,
                request.Id,
                names.Code,
                names.Name,
                clearance,
                request.RestrictionSummary,
                Day(request.CheckedInAt ?? releasedAt),
                Day(releasedAt),
                request.ClearanceValidUntil,
                request.ClinicId,
                names.Clinic,
                Latest(StandardDocumentTypes.ClearanceCertificateCode),
                Latest(StandardDocumentTypes.FitToWorkAssessmentCode),
                finalizedBy,
                finalizedAt,
                idempotencyKey),
            await RequestNumbers.NextRecordAsync(db, clientId, Day(recordedAt).Year, cancellationToken),
            entries,
            certificates,
            rules.Types);
        db.MedicalRecordEntries.Add(record.Entry);
        db.CrewCertificates.AddRange(record.Certificates);
        await db.SaveChangesAsync(cancellationToken);

        await CrewProfiles.RecalculateAsync(db, profile, rules, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
    }

    private static async Task<IReadOnlyList<FinalDocumentState>> DocumentsAsync(
        ImmunoCareDbContext db, int clientId, int requestId, CancellationToken cancellationToken) =>
        await db.MedicalRequestAttachments.IgnoreQueryFilters().AsNoTracking()
            .Where(a => a.ClientId == clientId && a.MedicalRequestId == requestId && a.IncludeInRequest && a.DeletedAt == null && a.Stage != DocumentStage.Communication)
            .Select(a => new FinalDocumentState(
                a.Id,
                a.DocumentType.Code,
                a.Stage,
                db.MedicalRequestResultDocuments.IgnoreQueryFilters()
                    .Any(d => d.ClientId == clientId && d.MedicalRequestId == requestId && d.MedicalRequestAttachmentId == a.Id)))
            .ToListAsync(cancellationToken);
}
