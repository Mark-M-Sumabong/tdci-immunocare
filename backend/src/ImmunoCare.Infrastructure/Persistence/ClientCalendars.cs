using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Dashboard;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Persistence;

/// <summary>
/// The current client's calendar: "today" and day boundaries in the client's own time zone. "Now" stays in UTC,
/// which Npgsql requires for timestamptz parameters.
/// </summary>
internal sealed class ClientCalendars(ImmunoCareDbContext db, TimeProvider clock, ICurrentClient currentClient)
{
    public async Task<ClientCalendar> GetAsync(CancellationToken cancellationToken)
    {
        var clientId = currentClient.ClientId
            ?? throw new InvalidOperationException("The client's calendar needs a current client.");
        var timeZoneId = await db.Clients.AsNoTracking()
            .Where(c => c.Id == clientId)
            .Select(c => c.TimeZoneId)
            .SingleAsync(cancellationToken);

        return new ClientCalendar(TimeZoneInfo.FindSystemTimeZoneById(timeZoneId), clock.GetUtcNow());
    }
}
