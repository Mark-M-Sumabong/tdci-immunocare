using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Drafts in the database. Every query is limited to the current client by the DbContext's filters, and to the
/// current user's own drafts here: another user's draft is reported as not found. The change history of each
/// save is written in the same transaction by the change-history interceptor (Module 12a).
/// </summary>
internal sealed class MedicalRequestDraftStore(
    ImmunoCareDbContext db,
    ClientCalendars calendars,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions) : IMedicalRequestDraftStore
{
    public async Task<DateOnly> GetClientTodayAsync(CancellationToken cancellationToken) =>
        (await calendars.GetAsync(cancellationToken)).Today;

    public async Task<DraftReferenceFacts> CheckReferencesAsync(ParsedDraft draft, CancellationToken cancellationToken)
    {
        var crewMemberAvailable = await db.CrewMembers.AnyAsync(c => c.Id == draft.CrewMemberId && c.IsActive, cancellationToken);
        var reportingType = await db.MedicalRequestPurposes
            .Where(p => p.Id == draft.PurposeId && p.IsActive)
            .Select(p => (MedicalRequestType?)p.ReportingType)
            .SingleOrDefaultAsync(cancellationToken);
        var unitAvailable = await db.RequestingUnits.AnyAsync(u => u.Id == draft.RequestingUnitId && u.IsActive, cancellationToken);
        var deploymentMatches = draft.DeploymentId is not { } deploymentId
            || await db.CrewDeployments.AnyAsync(
                d => d.Id == deploymentId
                     && d.CrewMemberId == draft.CrewMemberId
                     && (d.Status == DeploymentStatus.Planned || d.Status == DeploymentStatus.Onboard),
                cancellationToken);

        // An updated record can still be the one being renewed: it may have been updated while the wizard was open.
        var recordAvailable = draft.RenewsRecordId is not { } recordId
            || (permissions.Has(Permissions.CrewRecordsView) && await db.MedicalRecordEntries.AnyAsync(
                e => e.Id == recordId && e.CrewMemberId == draft.CrewMemberId && e.Kind == RecordEntryKind.MedicalRecord && e.Status != RecordEntryStatus.Draft,
                cancellationToken));

        return new DraftReferenceFacts(crewMemberAvailable, reportingType, unitAvailable, deploymentMatches) { RenewedRecordAvailable = recordAvailable };
    }

    public async Task<DraftSaved> CreateAsync(MedicalRequestDraftDetails details, DateOnly clientToday, CancellationToken cancellationToken)
    {
        var clientId = currentClient.ClientId ?? throw new InvalidOperationException("Creating a draft needs a current client.");
        if (currentUser.UserId is null)
        {
            throw new InvalidOperationException("Creating a draft needs a signed-in user.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var number = await RequestNumbers.NextAsync(db, clientId, clientToday.Year, cancellationToken);
        var request = MedicalRequest.CreateDraft(number, details, clientToday);
        db.MedicalRequests.Add(request);
        await db.SaveChangesAsync(cancellationToken);
        if (details.RenewsRecordId is { } recordId)
        {
            db.MedicalRequestRenewals.Add(new MedicalRequestRenewal
            {
                ClientId = clientId,
                CrewMemberId = details.CrewMemberId,
                MedicalRequestId = request.Id,
                RecordEntryId = recordId,
            });
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        return Saved(request);
    }

    public async Task<DraftUpdateOutcome> UpdateAsync(
        int id,
        uint version,
        MedicalRequestDraftDetails details,
        DateOnly clientToday,
        CancellationToken cancellationToken)
    {
        var request = await OwnRequests().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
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

        // The UPDATE carries "WHERE xmin = version": a save by someone else in between makes it fail.
        db.Entry(request).Property(r => r.Version).OriginalValue = version;
        if (request.CrewMemberId != details.CrewMemberId)
        {
            // Another crew member's request doesn't renew the first one's record.
            db.MedicalRequestRenewals.RemoveRange(await db.MedicalRequestRenewals.Where(r => r.MedicalRequestId == id).ToListAsync(cancellationToken));
        }

        request.UpdateDraft(details, clientToday);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new DraftUpdateOutcome(DraftSaveOutcome.StaleVersion);
        }

        return new DraftUpdateOutcome(DraftSaveOutcome.Saved, Saved(request));
    }

    public async Task<MedicalRequestDraftView?> GetAsync(int id, CancellationToken cancellationToken)
    {
        var row = await (
                from r in OwnRequests().AsNoTracking()
                where r.Id == id && r.Stage == MedicalRequestStage.Draft
                // The lookups are client-filtered too, and their foreign keys include ClientId.
                join p in db.MedicalRequestPurposes on r.PurposeId equals p.Id
                join u in db.RequestingUnits on r.RequestingUnitId equals u.Id
                select new
                {
                    Request = r,
                    r.CrewMember.FamilyName,
                    r.CrewMember.GivenName,
                    r.CrewMember.EmployeeNumber,
                    PurposeName = p.Name,
                    UnitName = u.Name,
                    Deployment = db.CrewDeployments
                        .Where(d => d.Id == r.DeploymentId)
                        .Select(d => new { d.Id, VesselName = d.Vessel.Name, d.JoiningDate, d.Status })
                        .SingleOrDefault(),
                    ReopenedFromNumber = db.MedicalRequests
                        .Where(c => c.Id == r.ReopenedFromId)
                        .Select(c => c.SubmissionNumber ?? c.RequestNumber)
                        .SingleOrDefault(),
                })
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var draft = row.Request;
        return new MedicalRequestDraftView(
            draft.Id,
            draft.RequestNumber,
            draft.Stage,
            draft.Version,
            draft.RequestType,
            draft.RequestTypeOtherText,
            new CrewReference(draft.CrewMemberId, MedicalRequestDisplay.CrewMember(row.FamilyName, row.GivenName, row.EmployeeNumber), row.EmployeeNumber),
            new NamedReference(draft.PurposeId, row.PurposeName),
            row.Deployment is { } d
                ? new DeploymentReference(d.Id, d.VesselName, d.JoiningDate, d.Status, MedicalRequestDisplay.Deployment(d.VesselName, d.Status, d.JoiningDate))
                : null,
            draft.Priority,
            new NamedReference(draft.RequestingUnitId, row.UnitName),
            draft.TargetCompletionDate,
            draft.Remarks,
            draft.CreatedAt,
            draft.ModifiedAt)
        {
            ReopenedFromNumber = row.ReopenedFromNumber,
        };
    }

    public async Task<DraftDiscardOutcome> DiscardAsync(int id, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId || currentUser.UserId is not { } userId)
        {
            return DraftDiscardOutcome.Refused(DraftSaveOutcome.NotFound);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // The same lock as an upload and a submission: neither can happen between this check and the delete.
        var stage = await db.Database
            .SqlQuery<string>($"""
                SELECT "Stage" AS "Value" FROM "MedicalRequests"
                WHERE "Id" = {id} AND "ClientId" = {clientId} AND "CreatedBy" = {userId}
                FOR UPDATE
                """)
            .SingleOrDefaultAsync(cancellationToken);
        if (stage is null)
        {
            return DraftDiscardOutcome.Refused(DraftSaveOutcome.NotFound);
        }

        if (stage != nameof(MedicalRequestStage.Draft))
        {
            return DraftDiscardOutcome.Refused(DraftSaveOutcome.NotADraft);
        }

        // Tracked deletes, so the change history keeps who discarded what (file names and keys stay masked there).
        var request = await db.MedicalRequests.Include(r => r.Services).SingleAsync(r => r.Id == id, cancellationToken);
        var attachments = await db.MedicalRequestAttachments.Where(a => a.MedicalRequestId == id).ToListAsync(cancellationToken);
        db.MedicalRequestRenewals.RemoveRange(await db.MedicalRequestRenewals.Where(r => r.MedicalRequestId == id).ToListAsync(cancellationToken));
        db.MedicalRequestAttachments.RemoveRange(attachments);
        db.MedicalRequestServices.RemoveRange(request.Services);
        db.MedicalRequests.Remove(request);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // One of its files was changed or removed in between, in another tab.
            return DraftDiscardOutcome.Refused(DraftSaveOutcome.StaleVersion);
        }

        await transaction.CommitAsync(cancellationToken);
        return new DraftDiscardOutcome(DraftSaveOutcome.Saved, [.. attachments.Select(a => a.StorageKey)]);
    }

    /// <summary>The current user's requests (none without a signed-in user).</summary>
    private IQueryable<MedicalRequest> OwnRequests()
    {
        var userId = currentUser.UserId;
        return db.MedicalRequests.Where(r => userId != null && r.CreatedBy == userId);
    }

    private static DraftSaved Saved(MedicalRequest request) =>
        new(request.Id, request.RequestNumber, request.Stage, request.Version);
}
