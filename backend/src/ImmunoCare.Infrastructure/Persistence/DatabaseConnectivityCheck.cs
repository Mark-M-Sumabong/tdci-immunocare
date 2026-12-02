using ImmunoCare.Application.Abstractions;
using Npgsql;

namespace ImmunoCare.Infrastructure.Persistence;

internal sealed class DatabaseConnectivityCheck(NpgsqlDataSource dataSource) : IDatabaseConnectivityCheck
{
    public async Task CheckAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
    }
}
