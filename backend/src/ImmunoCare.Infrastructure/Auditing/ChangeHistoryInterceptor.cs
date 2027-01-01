using System.Data.Common;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Dapper;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Clients;
using ImmunoCare.Domain.Common;
using ImmunoCare.Domain.CrewRecords;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;

namespace ImmunoCare.Infrastructure.Auditing;

/// <summary>
/// Writes an <see cref="AuditLog"/> row for every inserted, updated or deleted record (every
/// <see cref="AuditableEntity"/>), with the changed values, in the same database transaction as the change:
/// either both are saved or neither. Runs after <c>AuditingInterceptor</c> has filled the audit fields.
/// </summary>
/// <remarks>
/// Not covered: bulk <c>ExecuteUpdate</c>/<c>ExecuteDelete</c>, which bypass change tracking. The only one is
/// the sign-in bookkeeping (failed-attempt count, last sign-in), which the access log covers instead.
/// </remarks>
internal sealed class ChangeHistoryInterceptor(
    TimeProvider clock,
    ICurrentUser currentUser,
    ICurrentClient currentClient,
    ChangeHistoryScope scope) : SaveChangesInterceptor
{
    /// <summary>
    /// Columns never shown as values (shown as "(changed)"): secrets, and Step 4's file names and storage keys, which can reveal a person's medical
    /// or identity documents (section 13.9). And the Notes &amp; Communication tab's free text (medical-request-audit-communication.md, E6):
    /// message bodies and their revisions, note item text, and thread subjects. And an escalation's notes, and the reason text of a change
    /// request (medical-request-actions.md, Part 2), and an unsent clarification's (Part 3). And restriction summaries, which are clinical (medical-request-detail.md, R13).
    /// </summary>
    private static readonly HashSet<string> Masked = ["PasswordHash", "OriginalFileName", "StorageKey", "Body", "Text", "Subject", "ReasonText", "DraftMessage", "RestrictionSummary"];

    /// <summary>
    /// Masked in the crew medical records only (crew-medical-records.md, smaller rules): other tables have columns with these
    /// names that aren't clinical.
    /// </summary>
    private static readonly Dictionary<Type, HashSet<string>> MaskedIn = new()
    {
        [typeof(MedicalRecordEntry)] =
        [
            nameof(MedicalRecordEntry.Outcome), nameof(MedicalRecordEntry.DecidesStatus), nameof(MedicalRecordEntry.Notes), nameof(MedicalRecordEntry.ReviewNotes),
            nameof(MedicalRecordEntry.PhysicianName), nameof(MedicalRecordEntry.PhysicianLicense), nameof(MedicalRecordEntry.ExternalProvider),
            nameof(MedicalRecordEntry.PurposeOtherText), nameof(MedicalRecordEntry.CoverageOtherText),
        ],
        [typeof(CrewCertificate)] = [nameof(CrewCertificate.Issuer), nameof(CrewCertificate.Number), nameof(CrewCertificate.Outcome), nameof(CrewCertificate.WithdrawnReason)],
        [typeof(CrewCertificateWithdrawal)] = [nameof(CrewCertificateWithdrawal.Reason)],
        [typeof(ReviewTask)] = [nameof(ReviewTask.Notes)],
        [typeof(RecordUpdate)] = [nameof(RecordUpdate.Changes)],
        [typeof(MedicalSummary)] =
        [
            nameof(MedicalSummary.Notes), nameof(MedicalSummary.StatusSnapshot), nameof(MedicalSummary.ClinicalSnapshot), nameof(MedicalSummary.VerificationCode),
        ],
        [typeof(DeploymentClearance)] = [nameof(DeploymentClearance.Restrictions), nameof(DeploymentClearance.RevokeNote), nameof(DeploymentClearance.VerificationCode)],
    };

    /// <summary>
    /// Not recorded: worked out from rows that are recorded themselves. A profile would also repeat the medical status that
    /// is masked there; a clinic's change key only remembers that a command ran.
    /// </summary>
    private static readonly HashSet<Type> Derived = [typeof(CrewMedicalProfile), typeof(Domain.Clinics.ClinicChangeKey)];

    /// <summary>Kept in the row itself (OccurredAt, UserId), so not repeated in Changes.</summary>
    private static readonly HashSet<string> Bookkeeping =
        [nameof(AuditableEntity.Id), nameof(AuditableEntity.CreatedAt), nameof(AuditableEntity.CreatedBy),
         nameof(AuditableEntity.ModifiedAt), nameof(AuditableEntity.ModifiedBy)];

    /// <summary>Enums as their names, like the database stores them.</summary>
    private static readonly JsonSerializerOptions JsonOptions = new() { Converters = { new JsonStringEnumConverter() } };

    private const string InsertSql = """
        INSERT INTO "AuditLogs" ("OccurredAt", "ClientId", "UserId", "Action", "EntityType", "EntityId", "Changes", "TraceId")
        VALUES (@OccurredAt, @ClientId, @UserId, @Action, @EntityType, @EntityId, @Changes::jsonb, @TraceId)
        """;

    private List<PendingChange> pending = [];
    private IDbContextTransaction? ownTransaction;

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (Capture(eventData.Context) is { } context && context.Database.CurrentTransaction is null)
        {
            ownTransaction = context.Database.BeginTransaction();
        }

        return result;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (Capture(eventData.Context) is { } context && context.Database.CurrentTransaction is null)
        {
            ownTransaction = await context.Database.BeginTransactionAsync(cancellationToken);
        }

        return result;
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        if (pending.Count > 0 && eventData.Context is { } context)
        {
            var (connection, transaction) = Connection(context);
            connection.Execute(InsertSql, Rows(), transaction);
            ownTransaction?.Commit();
        }

        Reset();
        return result;
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        if (pending.Count > 0 && eventData.Context is { } context)
        {
            var (connection, transaction) = Connection(context);
            await connection.ExecuteAsync(new CommandDefinition(InsertSql, Rows(), transaction, cancellationToken: cancellationToken));
            if (ownTransaction is not null)
            {
                await ownTransaction.CommitAsync(cancellationToken);
            }
        }

        await ResetAsync();
        return result;
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        ownTransaction?.Rollback();
        Reset();
    }

    public override async Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        if (ownTransaction is not null)
        {
            await ownTransaction.RollbackAsync(CancellationToken.None);
        }

        await ResetAsync();
    }

    public override void SaveChangesCanceled(DbContextEventData eventData) => SaveChangesFailed(null!);

    public override Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default) =>
        SaveChangesFailedAsync(null!, cancellationToken);

    /// <summary>Records what is about to change; returns the context when there is anything to write.</summary>
    private DbContext? Capture(DbContext? context)
    {
        Reset();
        if (context is null || scope.Suppressed)
        {
            return null;
        }

        context.ChangeTracker.DetectChanges();
        foreach (var entry in context.ChangeTracker.Entries<AuditableEntity>().Where(e => !Derived.Contains(e.Metadata.ClrType)))
        {
            var change = entry.State switch
            {
                // New rows: values are read after the save, when keys and foreign keys are final (not temporary).
                EntityState.Added => new PendingChange(entry, AuditActions.Insert, null),
                EntityState.Modified => Differences(entry),
                EntityState.Deleted => new PendingChange(entry, AuditActions.Delete, Values(entry, original: true)),
                _ => null,
            };
            if (change is not null)
            {
                pending.Add(change);
            }
        }

        return pending.Count > 0 ? context : null;
    }

    private static JsonObject Values(EntityEntry<AuditableEntity> entry, bool original)
    {
        var changes = new JsonObject();
        foreach (var property in entry.Properties.Where(p => !Bookkeeping.Contains(p.Metadata.Name)))
        {
            var value = original ? property.OriginalValue : property.CurrentValue;
            changes[property.Metadata.Name] = new JsonObject { [original ? "old" : "new"] = Value(entry, property.Metadata.Name, value) };
        }

        return changes;
    }

    private static PendingChange? Differences(EntityEntry<AuditableEntity> entry)
    {
        var changes = new JsonObject();
        foreach (var property in entry.Properties.Where(p => p.IsModified && !Bookkeeping.Contains(p.Metadata.Name)))
        {
            if (Equals(property.OriginalValue, property.CurrentValue))
            {
                continue;
            }

            changes[property.Metadata.Name] = new JsonObject
            {
                ["old"] = Value(entry, property.Metadata.Name, property.OriginalValue),
                ["new"] = Value(entry, property.Metadata.Name, property.CurrentValue),
            };
        }

        // Only bookkeeping changed (or values were set to what they already were): nothing to record.
        return changes.Count > 0 ? new PendingChange(entry, AuditActions.Update, changes) : null;
    }

    private static JsonNode? Value(EntityEntry entry, string column, object? value) =>
        Masked.Contains(column) || (MaskedIn.TryGetValue(entry.Metadata.ClrType, out var columns) && columns.Contains(column)) || IsRecordDecisionNote(entry, column)
            ? JsonValue.Create(value is null ? null : "(changed)")
            : value is null ? null : JsonSerializer.SerializeToNode(value, value.GetType(), JsonOptions);

    /// <summary>
    /// A note on the approval of a record update can be clinical (crew-medical-records.md, section 12); one on a change request
    /// is recorded as before. Both commands have the approval at hand; without it the note is masked.
    /// </summary>
    private static bool IsRecordDecisionNote(EntityEntry entry, string column) =>
        entry.Entity is ApprovalStepDecision decision && column == nameof(ApprovalStepDecision.Note)
        && entry.Context.Set<ApprovalInstance>().Local.FindEntry(decision.InstanceId)?.Entity is not { ChangeRequestId: not null };

    /// <summary>The rows to insert; identity keys of inserted records are known now.</summary>
    private IEnumerable<object> Rows()
    {
        var now = clock.GetUtcNow();
        var traceId = Activity.Current?.TraceId.ToString();
        // Within one save: deletes, then updates, then inserts (e.g. a role replaced: old removed, new added).
        return pending.OrderBy(change => ActionOrder(change.Action)).Select(change => new
        {
            OccurredAt = now,
            ClientId = change.Entry.Entity switch
            {
                IClientOwned owned => owned.ClientId,
                Client client => client.Id,
                _ => currentClient.ClientId,
            },
            UserId = currentUser.UserId,
            change.Action,
            EntityType = change.Entry.Metadata.GetTableName() ?? change.Entry.Metadata.ClrType.Name,
            EntityId = change.Entry.Entity.Id,
            Changes = (change.Changes ?? Values(change.Entry, original: false)).ToJsonString(),
            TraceId = traceId,
        }).ToList();
    }

    private static (DbConnection Connection, DbTransaction Transaction) Connection(DbContext context) =>
        (context.Database.GetDbConnection(),
         context.Database.CurrentTransaction?.GetDbTransaction()
            ?? throw new InvalidOperationException("Change history must be written inside the save's transaction."));

    private void Reset()
    {
        ownTransaction?.Dispose();
        ownTransaction = null;
        pending = [];
    }

    private async Task ResetAsync()
    {
        if (ownTransaction is not null)
        {
            await ownTransaction.DisposeAsync();
        }

        ownTransaction = null;
        pending = [];
    }

    private static int ActionOrder(string action) => action switch
    {
        AuditActions.Delete => 0,
        AuditActions.Update => 1,
        _ => 2,
    };

    /// <param name="Changes">Null for an insert until after the save.</param>
    private sealed record PendingChange(EntityEntry<AuditableEntity> Entry, string Action, JsonObject? Changes);
}

/// <summary>
/// Lets bulk loads of fictional data (the Development demo seeder) skip change history, which would otherwise
/// hold one entry per demo row. Never set for real data.
/// </summary>
internal sealed class ChangeHistoryScope
{
    public bool Suppressed { get; set; }
}
