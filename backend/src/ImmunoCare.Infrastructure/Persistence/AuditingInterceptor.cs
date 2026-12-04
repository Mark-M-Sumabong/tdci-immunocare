using ImmunoCare.Application.Abstractions;
using ImmunoCare.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ImmunoCare.Infrastructure.Persistence;

/// <summary>
/// Runs before every save:
/// fills the audit fields (CreatedAt/By on insert, ModifiedAt/By on update, created fields never change),
/// and guards client ownership (new rows default to the current client; rows of another client,
/// or a change of ClientId, are refused).
/// </summary>
internal sealed class AuditingInterceptor(TimeProvider clock, ICurrentUser currentUser, ICurrentClient currentClient)
    : SaveChangesInterceptor
{
    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return result;
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return ValueTask.FromResult(result);
    }

    private void Apply(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        context.ChangeTracker.DetectChanges();
        var now = clock.GetUtcNow();

        foreach (var entry in context.ChangeTracker.Entries<AuditableEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.CreatedAt = now;
                    entry.Entity.CreatedBy = currentUser.UserId;
                    entry.Entity.ModifiedAt = null;
                    entry.Entity.ModifiedBy = null;
                    break;
                case EntityState.Modified:
                    entry.Entity.ModifiedAt = now;
                    entry.Entity.ModifiedBy = currentUser.UserId;
                    entry.Property(e => e.CreatedAt).IsModified = false;
                    entry.Property(e => e.CreatedBy).IsModified = false;
                    break;
            }
        }

        foreach (var entry in context.ChangeTracker.Entries<IClientOwned>())
        {
            if (entry.State == EntityState.Modified && entry.Property(e => e.ClientId).IsModified)
            {
                throw new InvalidOperationException("A record cannot be moved to another client.");
            }

            if (entry.State is not (EntityState.Added or EntityState.Modified) || currentClient.ClientId is not { } clientId)
            {
                continue; // Without a current client (seeding, maintenance) the database constraints still apply.
            }

            if (entry.State == EntityState.Added && entry.Entity.ClientId == 0)
            {
                entry.Entity.ClientId = clientId;
            }
            else if (entry.Entity.ClientId != clientId)
            {
                throw new InvalidOperationException("Cannot save a record that belongs to another client.");
            }
        }
    }
}
