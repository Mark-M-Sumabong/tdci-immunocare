using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ImmunoCare.Infrastructure.CrewRecords;

/// <summary>
/// Adds the standard certificate types and update reasons a client is missing, by code, and the standard requirements
/// matrix of a client that has none. Rows a client has edited are never changed.
/// </summary>
internal static class StandardCrewRecordSync
{
    public static async Task SyncClientAsync(ImmunoCareDbContext db, int clientId, CancellationToken cancellationToken)
    {
        var types = await db.CrewCertificateTypes.IgnoreQueryFilters()
            .Where(t => t.ClientId == clientId).Select(t => t.Code).ToListAsync(cancellationToken);
        db.CrewCertificateTypes.AddRange(StandardCrewRecords.CertificateTypes
            .Where(t => !types.Contains(t.Code))
            .Select(t => new CrewCertificateType
            {
                ClientId = clientId,
                Code = t.Code,
                Name = t.Name,
                SortOrder = t.SortOrder,
                NeedsExpiry = t.NeedsExpiry,
                NeedsOutcome = t.NeedsOutcome,
                UsesClearanceValidity = t.UsesClearanceValidity,
                AllowsSeveral = t.AllowsSeveral,
            }));

        var reasons = await db.RecordUpdateReasons.IgnoreQueryFilters()
            .Where(r => r.ClientId == clientId).Select(r => r.Code).ToListAsync(cancellationToken);
        db.RecordUpdateReasons.AddRange(StandardCrewRecords.UpdateReasons
            .Where(r => !reasons.Contains(r.Code))
            .Select(r => new RecordUpdateReason { ClientId = clientId, Code = r.Code, Name = r.Name, SortOrder = r.SortOrder }));
        await db.SaveChangesAsync(cancellationToken);

        if (await db.CertificateRequirements.IgnoreQueryFilters().AnyAsync(r => r.ClientId == clientId, cancellationToken))
        {
            return;
        }

        var typeIds = await db.CrewCertificateTypes.IgnoreQueryFilters()
            .Where(t => t.ClientId == clientId).ToDictionaryAsync(t => t.Code, t => t.Id, cancellationToken);
        db.CertificateRequirements.AddRange(StandardCrewRecords.Requirements.Select(r => new CertificateRequirement
        {
            ClientId = clientId,
            CertificateTypeId = typeIds[r.TypeCode],
            IsCritical = r.IsCritical,
            Condition = r.Condition,
        }));
        await db.SaveChangesAsync(cancellationToken);
    }
}

/// <summary>Writes the records of requests finalized before this module existed, then works every profile out again.</summary>
internal sealed class CrewRecordMaintenance(ImmunoCareDbContext db, TimeProvider clock, ILogger<CrewRecordMaintenance> logger) : ICrewRecordMaintenance
{
    public async Task<CrewRecordMaintenanceResult> RunAsync(CancellationToken cancellationToken)
    {
        var (added, failed, changed) = (0, 0, 0);
        foreach (var clientId in await db.Clients.AsNoTracking().OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(cancellationToken))
        {
            await StandardCrewRecordSync.SyncClientAsync(db, clientId, cancellationToken);
            db.ChangeTracker.Clear();

            // Oldest first, so a later certificate replaces an earlier one, as if each had been written when it was finalized.
            var missing = await Finalized(clientId)
                .OrderBy(r => r.CompletedAt).ThenBy(r => r.Id)
                .Select(r => new { r.Id, r.CrewMemberId })
                .ToListAsync(cancellationToken);
            foreach (var request in missing)
            {
                try
                {
                    added += await AddAsync(clientId, request.Id, request.CrewMemberId, cancellationToken) ? 1 : 0;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    // One request that can't be written mustn't keep the others out; the next run tries it again.
                    failed++;
                    logger.LogError(exception, "Could not write the medical record of finalized request {RequestId}.", request.Id);
                }
                finally
                {
                    db.ChangeTracker.Clear();
                }
            }

            changed += await CrewProfiles.RebuildAsync(db, clientId, cancellationToken);
        }

        if (added + failed + changed > 0)
        {
            // Counts only: never a crew member, an outcome or a client name.
            logger.LogInformation("Crew records: {Added} added from finalized requests, {Failed} failed, {Changed} profiles changed.", added, failed, changed);
        }

        return new CrewRecordMaintenanceResult(added, failed, changed);
    }

    /// <summary>Under the profile's lock, which finalizing takes too: whoever comes second finds the record.</summary>
    private async Task<bool> AddAsync(int clientId, int requestId, int crewMemberId, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await CrewProfiles.LockAsync(db, clientId, crewMemberId, cancellationToken);
        if (await Finalized(clientId).SingleOrDefaultAsync(r => r.Id == requestId, cancellationToken) is not { } request)
        {
            return false;
        }

        await FinalizedRecordWriter.WriteAsync(db, request, Guid.NewGuid(), clock.GetUtcNow(), cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    /// <summary>
    /// Finalized requests that never had a record. A record that was updated since is superseded but still counts. Completed
    /// requests from before the Final stage have no outcome to record.
    /// </summary>
    private IQueryable<Domain.Medical.MedicalRequest> Finalized(int clientId) => db.MedicalRequests.IgnoreQueryFilters().AsNoTracking()
        .Where(r => r.ClientId == clientId && r.FinalizedBy != null
            && !db.MedicalRecordEntries.IgnoreQueryFilters().Any(e => e.ClientId == clientId && e.MedicalRequestId == r.Id
                && e.Source == RecordEntrySource.MedicalRequest));
}
