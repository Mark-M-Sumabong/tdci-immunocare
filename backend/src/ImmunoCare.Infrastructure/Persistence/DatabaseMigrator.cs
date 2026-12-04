using ImmunoCare.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Persistence;

internal sealed class DatabaseMigrator(ImmunoCareDbContext dbContext) : IDatabaseMigrator
{
    public Task MigrateAsync(CancellationToken cancellationToken) => dbContext.Database.MigrateAsync(cancellationToken);
}
