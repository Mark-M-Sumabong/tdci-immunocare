namespace ImmunoCare.Application.Dashboard;

/// <summary>Reads and calculates every dashboard figure from the database.</summary>
public interface IDashboardQueries
{
    Task<DashboardResponse> GetAsync(CancellationToken cancellationToken);
}
