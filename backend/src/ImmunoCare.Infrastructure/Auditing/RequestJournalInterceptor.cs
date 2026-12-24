using System.Data.Common;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Common;
using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;

namespace ImmunoCare.Infrastructure.Auditing;

/// <summary>
/// Events added with <see cref="IRequestJournal.Append"/> during a unit of work (Part B's commands), written by
/// <see cref="RequestJournalInterceptor"/> with the next save.
/// </summary>
internal sealed class RequestJournal(TimeProvider clock, ICurrentUser currentUser, ICurrentClient currentClient, ICurrentChannel channel) : IRequestJournal
{
    private readonly List<PendingEvent> pending = [];

    public void Append(RequestEventDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var clientId = currentClient.ClientId ?? throw new InvalidOperationException("The request journal needs the current client.");
        _ = RequestEventCatalog.Get(draft.ActionCode);
        pending.Add(new PendingEvent(clientId, draft, currentUser.UserId, clock.GetUtcNow(), channel.Channel, Backfilled: false));
    }

    public IReadOnlyList<PendingEvent> Take()
    {
        var taken = pending.ToList();
        pending.Clear();
        return taken;
    }
}

/// <summary>
/// Records each save's changes to medical requests in the request journal and its versions (A1, A3, E3, E4), in the
/// save's own transaction, after the save (so the history rows have their ids). The events come from the history rows
/// the save added, through <see cref="JournalProjection"/>, the same mapping the backfill uses.
/// </summary>
/// <remarks>
/// A save inside a transaction (every request command) records atomically: if the journal write fails, the command
/// rolls back. A save without a transaction has already committed by now; its events are then written in a transaction
/// of their own, and anything that fails there is picked up by the backfill at the next start. Saves of the demo
/// seeder (change history suppressed) are left to the backfill too.
/// </remarks>
internal sealed class RequestJournalInterceptor(
    RequestJournal explicitEvents,
    ICurrentChannel channel,
    ChangeHistoryScope scope,
    ILogger<RequestJournalInterceptor> logger) : SaveChangesInterceptor
{
    private static readonly Dictionary<Type, HistoryKind> Kinds = new()
    {
        [typeof(MedicalRequestStatusChange)] = HistoryKind.Status,
        [typeof(MedicalRequestDetailEdit)] = HistoryKind.Edit,
        [typeof(MedicalRequestScheduleChange)] = HistoryKind.Schedule,
        [typeof(MedicalRequestProcedureChange)] = HistoryKind.Procedure,
        [typeof(MedicalRequestResultChange)] = HistoryKind.Result,
        [typeof(MedicalRequestDocumentReview)] = HistoryKind.Review,
        [typeof(MedicalRequestAttachment)] = HistoryKind.Upload,
        [typeof(MedicalRequestCostEstimate)] = HistoryKind.Estimate,
        [typeof(EscalationEvent)] = HistoryKind.Escalation,
    };

    private static readonly HashSet<HistoryKind> VersionKinds = [HistoryKind.Status, HistoryKind.Edit, HistoryKind.Schedule];

    // The history rows the current save adds; their ids are known only after it.
    private List<(HistoryKind Kind, AuditableEntity Entity)> added = [];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Capture(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Capture(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        RecordAsync(eventData.Context, CancellationToken.None).GetAwaiter().GetResult();
        return base.SavedChanges(eventData, result);
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        await RecordAsync(eventData.Context, cancellationToken);
        return await base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        added = [];
        base.SaveChangesFailed(eventData);
    }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        added = [];
        return base.SaveChangesFailedAsync(eventData, cancellationToken);
    }

    private void Capture(DbContext? context)
    {
        added = context is null || scope.Suppressed
            ? []
            : context.ChangeTracker.Entries()
                .Where(e => e.State == EntityState.Added && Kinds.ContainsKey(e.Entity.GetType()))
                .Select(e => (Kinds[e.Entity.GetType()], (AuditableEntity)e.Entity))
                .ToList();
    }

    private async Task RecordAsync(DbContext? context, CancellationToken cancellationToken)
    {
        var history = added;
        added = [];
        var explicitPending = explicitEvents.Take();
        if (context is null || (history.Count == 0 && explicitPending.Count == 0))
        {
            return;
        }

        var ids = history
            .GroupBy(h => h.Kind)
            .ToDictionary(g => g.Key, g => g.Select(h => h.Entity.Id).ToArray());
        var connection = context.Database.GetDbConnection();
        var current = context.Database.CurrentTransaction;
        if (current is not null)
        {
            await WriteAsync(connection, current.GetDbTransaction(), ids, explicitPending, cancellationToken);
            return;
        }

        // The save has committed already: write in a transaction of our own; the backfill repairs a failure.
        try
        {
            await context.Database.OpenConnectionAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await WriteAsync(connection, transaction, ids, explicitPending, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException && explicitPending.Count == 0)
        {
            logger.LogError(exception, "The request journal could not record a save made without a transaction; the backfill will add it.");
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }
    }

    private async Task WriteAsync(
        DbConnection connection, DbTransaction transaction, Dictionary<HistoryKind, int[]> ids, IReadOnlyList<PendingEvent> explicitPending,
        CancellationToken cancellationToken)
    {
        var pending = ids.Count == 0
            ? []
            : await JournalProjection.LoadAsync(connection, transaction, ProjectionScope.Live(ids), channel.Channel, cancellationToken);
        await JournalRows.WriteAsync(connection, transaction, [.. pending, .. explicitPending], cancellationToken);

        // Versions: the requests whose save added a status change, an edit or a reschedule.
        var liveKeys = ids.Where(i => VersionKinds.Contains(i.Key))
            .SelectMany(i => i.Value.Select(id => JournalProjection.Key(i.Key, id)))
            .ToHashSet(StringComparer.Ordinal);
        if (liveKeys.Count == 0)
        {
            return;
        }

        foreach (var request in pending.Where(p => p.SourceKey is { } key && liveKeys.Contains(key))
                     .Select(p => (p.ClientId, p.Draft.RequestId)).Distinct())
        {
            await RequestVersionSync.SyncAsync(connection, transaction, request.ClientId, request.RequestId, liveKeys, cancellationToken);
        }
    }
}
