using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// The Cost &amp; Coverage tab's reads (medical-request-detail.md, section 17.3): a request's snapshots with their rows,
/// and the purpose's benchmark. Read-only and untracked; the client query filter scopes both to the current client.
/// </summary>
internal sealed class CostCoverageStore(ImmunoCareDbContext db) : ICostCoverageStore
{
    public async Task<IReadOnlyList<MedicalRequestCostEstimate>> EstimatesAsync(int requestId, CancellationToken cancellationToken) =>
        await db.MedicalRequestCostEstimates
            .AsNoTracking()
            .Include(e => e.Items)
            .Where(e => e.MedicalRequestId == requestId)
            .OrderBy(e => e.Sequence)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

    public Task<CostBenchmarkRange?> BenchmarkAsync(int purposeId, string currency, CancellationToken cancellationToken) =>
        db.ClientCostBenchmarks
            .AsNoTracking()
            .Where(b => b.PurposeId == purposeId && b.Currency == currency)
            .Select(b => new CostBenchmarkRange(b.MinAmount, b.MaxAmount))
            .FirstOrDefaultAsync(cancellationToken);
}
