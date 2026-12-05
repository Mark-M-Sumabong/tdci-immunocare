using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Gives out medical request numbers. One atomic statement adds 1 to the client's counter for the year (or starts
/// it at 1) and returns the result. The counter row stays locked until the surrounding transaction ends, so
/// concurrent creates in one client and year wait for each other for a few milliseconds and never get the same
/// number; a failed save rolls the counter back too, so numbers have no gaps. The unique index on
/// (ClientId, RequestNumber) is the final guarantee.
/// </summary>
internal static class RequestNumbers
{
    /// <summary>Must run inside the transaction that inserts the request.</summary>
    public static async Task<string> NextAsync(ImmunoCareDbContext db, int clientId, int year, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A request number must be taken in the transaction that saves the request.");
        }

        var next = await db.Database.SqlQuery<long>($"""
            INSERT INTO "RequestNumberCounters" ("ClientId", "Year", "LastNumber", "CreatedAt") VALUES ({clientId}, {year}, 1, now())
            ON CONFLICT ("ClientId", "Year") DO UPDATE
                SET "LastNumber" = "RequestNumberCounters"."LastNumber" + 1, "ModifiedAt" = now()
            RETURNING "LastNumber" AS "Value"
            """).ToListAsync(cancellationToken);

        return RequestNumber.Format(year, next.Single());
    }
}
