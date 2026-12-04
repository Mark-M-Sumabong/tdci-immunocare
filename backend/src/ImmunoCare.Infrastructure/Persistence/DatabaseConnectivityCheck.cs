using ImmunoCare.Application.Abstractions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ImmunoCare.Infrastructure.Persistence;

/// <summary>
/// Opens a connection, then (until confirmed once) checks that every migration in the code is applied. A new
/// version deployed before its migration ran is therefore never "ready" and gets no traffic. Once the schema
/// is confirmed it stays confirmed for the life of the process: migrations only add, so it can't fall behind.
/// </summary>
internal sealed class DatabaseConnectivityCheck(NpgsqlDataSource dataSource, ImmunoCareDbContext dbContext, SchemaStatus schema)
    : IDatabaseConnectivityCheck
{
    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        await using (await dataSource.OpenConnectionAsync(cancellationToken))
        {
        }

        if (schema.Confirmed)
        {
            return;
        }

        var pending = (await dbContext.Database.GetPendingMigrationsAsync(cancellationToken)).Count();
        if (pending > 0)
        {
            throw new DatabaseSchemaOutdatedException(pending);
        }

        schema.Confirmed = true;
    }
}

/// <summary>Per process: whether the database schema was found up to date (see <see cref="DatabaseConnectivityCheck"/>).</summary>
internal sealed class SchemaStatus
{
    public volatile bool Confirmed;
}
