using System.Globalization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// The submission's database work (section 14.5). Limited to the current client by the DbContext's filters and to
/// the current user's own requests here. The session's transaction is the DbContext's, so the readiness check, which
/// uses the same scoped DbContext, reads inside it.
/// </summary>
internal sealed class SubmissionStore(ImmunoCareDbContext db, ICurrentClient currentClient, ICurrentUser currentUser, ICurrentPermissions permissions) : ISubmissionStore
{
    public Task<SubmissionState?> FindAsync(int requestId, CancellationToken cancellationToken) =>
        States(OwnRequests().AsNoTracking().Where(r => r.Id == requestId)).SingleOrDefaultAsync(cancellationToken);

    public async Task<ISubmissionSession?> BeginAsync(int requestId, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId || currentUser.UserId is not { } userId)
        {
            return null;
        }

        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // Lock the caller's request row until the transaction ends: a second submission of the same request
            // (another tab, a double click) waits here, and so do uploads, deletes and edits (they lock it too, or
            // update it). A lock doesn't change xmin.
            var locked = await db.Database
                .SqlQuery<int>($"""
                    SELECT "Id" AS "Value" FROM "MedicalRequests"
                    WHERE "Id" = {requestId} AND "ClientId" = {clientId} AND "CreatedBy" = {userId}
                    FOR UPDATE
                    """)
                .ToListAsync(cancellationToken);
            if (locked.Count == 0)
            {
                await transaction.DisposeAsync();
                return null;
            }

            // Read under the lock, tracked: the session submits this very instance.
            var request = await OwnRequests().SingleAsync(r => r.Id == requestId, cancellationToken);
            return new SubmissionSession(db, transaction, request, clientId, RequestScopeViewer.From(userId, permissions));
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    private IQueryable<Domain.Medical.MedicalRequest> OwnRequests()
    {
        var userId = currentUser.UserId;
        return db.MedicalRequests.Where(r => userId != null && r.CreatedBy == userId);
    }

    private static IQueryable<SubmissionState> States(IQueryable<Domain.Medical.MedicalRequest> requests) =>
        requests.Select(r => new SubmissionState(
            r.Id, r.RequestNumber, r.Stage, r.Version, r.SubmissionIdempotencyKey, r.SubmissionNumber, r.RequestedAt,
            r.ReadinessSnapshot, r.ClinicId, r.AppointmentDate, r.AppointmentStartTime));

    internal static SubmissionState StateOf(Domain.Medical.MedicalRequest r) => new(
        r.Id, r.RequestNumber, r.Stage, r.Version, r.SubmissionIdempotencyKey, r.SubmissionNumber, r.RequestedAt,
        r.ReadinessSnapshot, r.ClinicId, r.AppointmentDate, r.AppointmentStartTime);
}

/// <summary>One submission transaction; disposing it without <see cref="CommitAsync"/> rolls everything back.</summary>
internal sealed class SubmissionSession(
    ImmunoCareDbContext db,
    IDbContextTransaction transaction,
    Domain.Medical.MedicalRequest request,
    int clientId,
    RequestScopeViewer viewer) : ISubmissionSession
{
    private bool committed;

    public SubmissionState State { get; } = SubmissionStore.StateOf(request);

    /// <summary>
    /// Serialises submissions for one slot of the client (pg_advisory_xact_lock, released at commit or rollback).
    /// The key is a 64-bit hash of the slot: a collision only makes two slots wait for each other briefly.
    /// </summary>
    public Task LockSlotAsync(int clinicId, DateOnly date, TimeOnly startTime, CancellationToken cancellationToken)
    {
        var slot = string.Create(
            CultureInfo.InvariantCulture, $"slot:{clientId}:{clinicId}:{date:yyyy-MM-dd}:{startTime:HH\\:mm}");
        return db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({slot}, 0))", cancellationToken);
    }

    public async Task<OpenRequests> OtherOpenRequestsAsync(CancellationToken cancellationToken)
    {
        var pair = string.Create(CultureInfo.InvariantCulture, $"open-request:{clientId}:{request.CrewMemberId}:{request.PurposeId}");
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({pair}, 0))", cancellationToken);
        return await OpenRequestQueries.OthersAsync(db, request.Id, request.CrewMemberId, request.PurposeId, viewer, cancellationToken);
    }

    public Task<string> NextSubmissionNumberAsync(int year, CancellationToken cancellationToken) =>
        RequestNumbers.NextSubmissionAsync(db, clientId, year, cancellationToken);

    public async Task<IReadOnlyList<int>> IncludedAttachmentIdsAsync(CancellationToken cancellationToken) =>
        await db.MedicalRequestAttachments.AsNoTracking()
            .Where(a => a.MedicalRequestId == request.Id && a.DeletedAt == null && a.IncludeInRequest && a.Stage != DocumentStage.Communication)
            .OrderBy(a => a.Id)
            .Select(a => a.Id)
            .ToListAsync(cancellationToken);

    public Task<(int ClientId, int CrewMemberId)> OwnerAsync(CancellationToken cancellationToken) =>
        Task.FromResult((request.ClientId, request.CrewMemberId));

    public async Task<uint> CommitAsync(SubmissionDetails details, MedicalRequestSubmittedEvent submitted, CancellationToken cancellationToken)
    {
        // The row is locked, so the version can't have moved; the UPDATE still carries "WHERE xmin = version".
        db.Entry(request).Property(r => r.Version).OriginalValue = State.Version;
        request.Submit(details);

        // D1, D2: the requirements as they stand now, and the review of the request's documents, in the same save.
        await RequirementSnapshots.AddAsync(db, request, cancellationToken);

        // Process tracking (D1, C1): the process definition as it stands now, in the same save.
        await ProcessSnapshots.AddAsync(db, request, cancellationToken);
        db.OutboxMessages.Add(new OutboxMessage
        {
            ClientId = clientId,
            Type = MedicalRequestSubmittedEvent.Type,
            PayloadVersion = MedicalRequestSubmittedEvent.PayloadVersion,
            Payload = submitted.ToJson(),
            OccurredAt = details.SubmittedAt,
        });

        // The change history (the request's update, the history and outbox inserts) is written in this same save.
        await db.SaveChangesAsync(cancellationToken);

        // The first cost estimate (Cost & Coverage tab, C2). If it can't be written, nothing is committed.
        await CostEstimates.WriteOnSubmitAsync(db, request, details.SubmittedAt, details.SubmittedBy, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        committed = true;
        return request.Version;
    }

    public async ValueTask DisposeAsync()
    {
        await transaction.DisposeAsync();
        if (!committed)
        {
            // A refused or failed submission leaves nothing behind, not even in the change tracker.
            db.ChangeTracker.Clear();
        }
    }
}
