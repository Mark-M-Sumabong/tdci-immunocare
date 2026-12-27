using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Record Results and corrections' database work (medical-request-detail.md, section 12). Limited to the current
/// client by the DbContext's filters and the lock's <c>ClientId</c>; visibility follows decision 8. Nothing here logs a
/// value: results and restrictions are health data.
/// </summary>
internal sealed class RequestResultsStore(ImmunoCareDbContext db, ICurrentClient currentClient) : IRequestResultsStore
{
    public async Task<IRequestResultsSession?> BeginAsync(
        int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId)
        {
            return null;
        }

        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // Lock the request row until the transaction ends: a double click or a second tab waits here, then sees the
            // first change. A lock doesn't change xmin.
            var locked = await db.Database
                .SqlQuery<int>($"""
                    SELECT "Id" AS "Value" FROM "MedicalRequests"
                    WHERE "Id" = {requestId} AND "ClientId" = {clientId} AND "Stage" <> 'Draft'
                      AND ("CreatedBy" = {viewerUserId} OR {viewerCanApprove}
                           OR EXISTS (SELECT 1 FROM "MedicalRequestAssignments" a
                                      WHERE a."ClientId" = {clientId} AND a."MedicalRequestId" = "MedicalRequests"."Id"
                                        AND a."AssigneeUserId" = {viewerUserId} AND a."EndedAt" IS NULL))
                    FOR UPDATE
                    """)
                .ToListAsync(cancellationToken);
            if (locked.Count == 0)
            {
                await transaction.DisposeAsync();
                return null;
            }

            // Read under the lock, tracked with what the domain changes: the session changes these very instances.
            var request = await db.MedicalRequests
                .Include(r => r.Procedures)
                .Include(r => r.ResultDocuments)
                .SingleAsync(r => r.Id == requestId, cancellationToken);
            var documents = await RequestDocumentsAsync(requestId, cancellationToken);
            return new RequestResultsSession(db, transaction, request, documents);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public async Task<ResultOptionsData?> OptionsAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
    {
        var purposeId = await db.MedicalRequests.AsNoTracking()
            .Where(r => r.Id == requestId && r.Stage != MedicalRequestStage.Draft && (r.CreatedBy == viewerUserId || viewerCanApprove
                || db.MedicalRequestAssignments.Any(a => a.MedicalRequestId == r.Id && a.AssigneeUserId == viewerUserId && a.EndedAt == null)))
            .Select(r => (int?)r.PurposeId)
            .SingleOrDefaultAsync(cancellationToken);
        if (purposeId is null)
        {
            return null;
        }

        return await OptionsDataAsync(requestId, purposeId.Value, cancellationToken);
    }

    public async Task<CorrectionOptionsData?> CorrectionOptionsAsync(
        int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
    {
        // The version is read first: values changed after it only make the correction stale.
        var request = await db.MedicalRequests.AsNoTracking()
            .Where(r => r.Id == requestId && r.Stage != MedicalRequestStage.Draft && (r.CreatedBy == viewerUserId || viewerCanApprove
                || db.MedicalRequestAssignments.Any(a => a.MedicalRequestId == r.Id && a.AssigneeUserId == viewerUserId && a.EndedAt == null)))
            .SingleOrDefaultAsync(cancellationToken);
        if (request is null)
        {
            return null;
        }

        var documentIds = await db.MedicalRequests.AsNoTracking()
            .Where(r => r.Id == requestId)
            .SelectMany(r => r.ResultDocuments)
            .Select(d => d.MedicalRequestAttachmentId)
            .OrderBy(id => id)
            .ToListAsync(cancellationToken);
        var names = await db.MedicalRequestProcedures.AsNoTracking()
            .Where(p => p.MedicalRequestId == requestId && p.ResultCode != null)
            .Select(p => new { p.Id, Name = db.ResultCodes.Where(c => c.Kind == p.Kind && c.Code == p.ResultCode).Select(c => c.Name).FirstOrDefault() })
            .ToListAsync(cancellationToken);
        var reasons = await db.ResultCorrectionReasons.AsNoTracking()
            .Where(r => r.IsActive)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name)
            .Select(r => new CorrectionReasonView(r.Code, r.Name))
            .ToListAsync(cancellationToken);
        return new CorrectionOptionsData(
            request.CrewMemberId, request.Stage, request.Version, request.AppointmentTimeZoneId, request.CheckedInAt,
            ResultCodes.Recorded(request, documentIds),
            names.Where(n => n.Name is not null).ToDictionary(n => n.Id, n => n.Name!),
            reasons,
            await OptionsDataAsync(requestId, request.PurposeId, cancellationToken));
    }

    private async Task<ResultOptionsData> OptionsDataAsync(int requestId, int purposeId, CancellationToken cancellationToken)
    {
        var procedures = await db.MedicalRequestProcedures.AsNoTracking()
            .Where(p => p.MedicalRequestId == requestId)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Id)
            .Select(p => new ProcedureResultState(p.Id, p.Name, p.Kind, p.IsConditional, p.Status, p.ResultCode, p.ResultStatus))
            .ToListAsync(cancellationToken);
        return new ResultOptionsData(
            purposeId, procedures, await ResultCodes.ActiveAsync(db, cancellationToken), await ResultCodes.ValidityRulesAsync(db, cancellationToken));
    }

    /// <summary>The request's attachments that can be final documents: included and not deleted, with their type's code.</summary>
    private async Task<IReadOnlyList<ResultDocumentState>> RequestDocumentsAsync(int requestId, CancellationToken cancellationToken) =>
        await db.MedicalRequestAttachments.AsNoTracking()
            .Where(a => a.MedicalRequestId == requestId && a.IncludeInRequest && a.DeletedAt == null && a.Stage != DocumentStage.Communication)
            .Select(a => new ResultDocumentState(a.Id, a.DocumentType.Code))
            .ToListAsync(cancellationToken);
}

/// <summary>The recorded results, and the client's active result codes and validity rules, shared by the options and the session.</summary>
internal static class ResultCodes
{
    /// <summary>Null until recorded, and for older requests without a results record (R11).</summary>
    public static RecordedResults? Recorded(MedicalRequest request, IReadOnlyList<int> documentIds) =>
        request is { HasResults: true, MedicalResult: { } result, Clearance: { } clearance, ResultsReleasedAt: { } releasedAt }
            ? new RecordedResults(result, clearance, request.RestrictionSummary, releasedAt, request.ClearanceValidUntil, documentIds)
            : null;

    public static async Task<IReadOnlyDictionary<ProcedureKind, IReadOnlyList<ResultCodeView>>> ActiveAsync(
        ImmunoCareDbContext db, CancellationToken cancellationToken)
    {
        var codes = await db.ResultCodes.AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.SortOrder).ThenBy(c => c.Name)
            .Select(c => new { c.Kind, View = new ResultCodeView(c.Code, c.Name, c.SuggestedStatus) })
            .ToListAsync(cancellationToken);
        return codes
            .GroupBy(c => c.Kind)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<ResultCodeView>)g.Select(c => c.View).ToList());
    }

    public static async Task<IReadOnlyList<ValidityRuleFacts>> ValidityRulesAsync(ImmunoCareDbContext db, CancellationToken cancellationToken) =>
        await db.ClearanceValidityRules.AsNoTracking()
            .Where(r => r.IsActive)
            .Select(r => new ValidityRuleFacts(r.PurposeId, r.DefaultMonths, r.MaxMonths))
            .ToListAsync(cancellationToken);
}

/// <summary>One results transaction; disposing it without committing rolls everything back.</summary>
internal sealed class RequestResultsSession(
    ImmunoCareDbContext db,
    IDbContextTransaction transaction,
    MedicalRequest request,
    IReadOnlyList<ResultDocumentState> documents) : IRequestResultsSession
{
    private bool committed;

    public ResultsState State { get; } = new(
        request.Id,
        request.Stage,
        request.Version,
        request.ClientId,
        request.PurposeId,
        request.AppointmentTimeZoneId,
        request.CheckedInAt,
        ResultCodes.Recorded(request, request.ResultDocuments.Select(d => d.MedicalRequestAttachmentId).Order().ToList()),
        request.Procedures
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Id)
            .Select(p => new ProcedureResultState(p.Id, p.Name, p.Kind, p.IsConditional, p.Status, p.ResultCode, p.ResultStatus))
            .ToList(),
        documents);

    public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
        RequestKeyUses.FindAsync(db, request.Id, idempotencyKey, cancellationToken);

    public Task<IReadOnlyDictionary<ProcedureKind, IReadOnlyList<ResultCodeView>>> ResultCodesAsync(CancellationToken cancellationToken) =>
        ResultCodes.ActiveAsync(db, cancellationToken);

    public Task<IReadOnlyList<ValidityRuleFacts>> ValidityRulesAsync(CancellationToken cancellationToken) =>
        ResultCodes.ValidityRulesAsync(db, cancellationToken);

    public Task<bool> IsActiveCorrectionReasonAsync(string reasonCode, CancellationToken cancellationToken) =>
        db.ResultCorrectionReasons.AsNoTracking().AnyAsync(r => r.Code == reasonCode && r.IsActive, cancellationToken);

    public Task<uint> RecordAsync(ResultsRecord record, OutboxEvent outbox, CancellationToken cancellationToken) =>
        CommitAsync(() => request.RecordResults(record), outbox, record.RecordedAt, cancellationToken);

    public Task<uint> CorrectAsync(ResultsRecord record, string reasonCode, OutboxEvent outbox, CancellationToken cancellationToken) =>
        CommitAsync(() => request.CorrectResults(record, reasonCode), outbox, record.RecordedAt, cancellationToken);

    private async Task<uint> CommitAsync(Action change, OutboxEvent outbox, DateTimeOffset at, CancellationToken cancellationToken)
    {
        // The row is locked, so the version can't have moved; the UPDATE still carries "WHERE xmin = version".
        db.Entry(request).Property(r => r.Version).OriginalValue = State.Version;
        change();

        // A correction may change only procedure rows and links; touch the request's own row so its version moves on.
        db.Entry(request).Property(r => r.ModifiedAt).IsModified = true;
        db.OutboxMessages.Add(new OutboxMessage
        {
            ClientId = request.ClientId,
            Type = outbox.Type,
            PayloadVersion = outbox.PayloadVersion,
            Payload = outbox.Payload,
            OccurredAt = at,
        });

        // The request, the procedures, the history rows, the links and the outbox are in this one save.
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        committed = true;
        return request.Version;
    }

    public async ValueTask DisposeAsync()
    {
        await transaction.DisposeAsync();
        if (!committed)
        {
            db.ChangeTracker.Clear();
        }
    }
}
