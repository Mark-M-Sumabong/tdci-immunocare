using ImmunoCare.Application.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Persistence;

internal sealed class ClientDirectory(ImmunoCareDbContext db) : IClientDirectory
{
    public async Task<int?> FindActiveClientIdAsync(string code, CancellationToken cancellationToken)
    {
        var normalized = code.Trim().ToUpperInvariant();
        return await db.Clients.AsNoTracking()
            .Where(c => c.Code == normalized && c.IsActive)
            .Select(c => (int?)c.Id)
            .SingleOrDefaultAsync(cancellationToken);
    }
}
