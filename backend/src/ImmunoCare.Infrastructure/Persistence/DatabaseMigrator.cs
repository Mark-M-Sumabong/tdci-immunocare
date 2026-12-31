using System.Text.RegularExpressions;
using ImmunoCare.Application.Abstractions;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ImmunoCare.Infrastructure.Persistence;

internal sealed partial class DatabaseMigrator(ImmunoCareDbContext dbContext) : IDatabaseMigrator
{
    /// <summary>Tables the runtime account may only append to and read (Module 12a).</summary>
    private static readonly string[] AppendOnlyTables =
    [
        "AuditLogs", "AccessLogs", "MedicalRequestStatusHistory", "DataProtectionKeys",

        // The request journal (medical-request-audit-communication.md, A4, Q2); also in docs/operations/sql/audit-append-only.sql.
        "MedicalRequestEvents", "MedicalRequestVersions", "AuditIntegrityChecks",

        // Generated medical summaries and their files never change (crew-medical-records.md, E4).
        "MedicalSummaries", "CrewGeneratedDocuments",
    ];

    /// <summary>EF Core's own table: the runtime account reads it (readiness check) but never writes it.</summary>
    private const string MigrationHistoryTable = "__EFMigrationsHistory";

    /// <summary>A plain PostgreSQL role name: no quoting tricks possible.</summary>
    [GeneratedRegex("^[a-z_][a-z0-9_]{0,62}$")]
    private static partial Regex RoleName();

    public async Task<IReadOnlyList<string>> GetPendingMigrationsAsync(CancellationToken cancellationToken) =>
        [.. await dbContext.Database.GetPendingMigrationsAsync(cancellationToken)];

    public Task MigrateAsync(CancellationToken cancellationToken) => dbContext.Database.MigrateAsync(cancellationToken);

    public async Task GrantRuntimeAccessAsync(string runtimeRole, CancellationToken cancellationToken)
    {
        if (!RoleName().IsMatch(runtimeRole))
        {
            throw new RuntimeAccessException(
                $"'{runtimeRole}' is not a valid role name (lower-case letters, digits and underscores, starting with a letter).");
        }

        var connection = (NpgsqlConnection)dbContext.Database.GetDbConnection();
        var opened = connection.State != System.Data.ConnectionState.Open;
        if (opened)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            await CheckRoleAsync(connection, runtimeRole, cancellationToken);

            var role = $"\"{runtimeRole}\"";
            var appendOnly = string.Join(", ", AppendOnlyTables.Select(t => $"\"{t}\""));
            // One transaction: either all rights are set or none change.
            var sql = $"""
                GRANT USAGE ON SCHEMA public TO {role};
                REVOKE ALL ON ALL TABLES IN SCHEMA public FROM {role};
                GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO {role};
                REVOKE UPDATE, DELETE ON {appendOnly} FROM {role};
                REVOKE INSERT, UPDATE, DELETE ON "{MigrationHistoryTable}" FROM {role};
                GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO {role};
                """;
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using (var command = new NpgsqlCommand(sql, connection, transaction))
            {
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
        }
        finally
        {
            if (opened)
            {
                await connection.CloseAsync();
            }
        }
    }

    /// <summary>
    /// Refuses a role the grants would not limit: unknown, a superuser (bypasses all rights), or the owner of
    /// the tables (owners keep every right, including DROP and TRUNCATE).
    /// </summary>
    private static async Task CheckRoleAsync(NpgsqlConnection connection, string runtimeRole, CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT r.rolsuper,
                   r.rolname = current_user,
                   EXISTS (SELECT 1 FROM pg_tables t WHERE t.schemaname = 'public' AND t.tableowner = r.rolname)
            FROM pg_roles r
            WHERE r.rolname = @role
            """;
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("role", runtimeRole);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new RuntimeAccessException($"The runtime role '{runtimeRole}' does not exist. Create it first (see docs/operations/database-accounts.md).");
        }

        if (reader.GetBoolean(0))
        {
            throw new RuntimeAccessException($"The runtime role '{runtimeRole}' is a superuser, so no rights would limit it.");
        }

        if (reader.GetBoolean(1) || reader.GetBoolean(2))
        {
            throw new RuntimeAccessException(
                $"The runtime role '{runtimeRole}' is the migration account or owns tables; it must be a separate account.");
        }
    }
}
