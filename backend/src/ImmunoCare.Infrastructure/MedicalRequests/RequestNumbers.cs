using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Gives out medical request numbers: the draft numbers (<c>MR-…</c>) and the final numbers given at submission
/// (<c>IMC-REQ-…</c>, section 14.4), each from its own counter series. One atomic statement adds 1 to the client's
/// counter for the series and year (or starts it at 1) and returns the result. The counter row stays locked until the surrounding transaction ends, so
/// concurrent creates in one client and year wait for each other for a few milliseconds and never get the same
/// number; a failed save rolls the counter back too, so numbers have no gaps. The unique indexes on
/// (ClientId, RequestNumber) and (ClientId, SubmissionNumber) are the final guarantee.
/// </summary>
internal static class RequestNumbers
{
    /// <summary>The next draft number. Must run inside the transaction that inserts the request.</summary>
    public static async Task<string> NextAsync(ImmunoCareDbContext db, int clientId, int year, CancellationToken cancellationToken) =>
        RequestNumber.Format(year, await NextInSeriesAsync(db, clientId, RequestNumberCounter.DraftSeries, year, cancellationToken));

    /// <summary>The next final number. Must run inside the submission's transaction.</summary>
    public static async Task<string> NextSubmissionAsync(ImmunoCareDbContext db, int clientId, int year, CancellationToken cancellationToken) =>
        SubmissionNumber.Format(year, await NextInSeriesAsync(db, clientId, SubmissionNumber.Series, year, cancellationToken));

    /// <summary>The next medical record number (<c>CMR-…</c>). Must run inside the transaction that creates the record.</summary>
    public static async Task<string> NextRecordAsync(ImmunoCareDbContext db, int clientId, int year, CancellationToken cancellationToken) =>
        RecordNumber.Format(year, await NextInSeriesAsync(db, clientId, RecordNumber.Series, year, cancellationToken));

    /// <summary>The next record update number (<c>MRU-…</c>). Must run inside the transaction that submits the update.</summary>
    public static async Task<string> NextRecordChangeAsync(ImmunoCareDbContext db, int clientId, int year, CancellationToken cancellationToken) =>
        RecordChangeNumber.Format(year, await NextInSeriesAsync(db, clientId, RecordChangeNumber.Series, year, cancellationToken));

    /// <summary>The next medical summary number (<c>MSU-…</c>). Must run inside the transaction that generates the summary.</summary>
    public static async Task<string> NextSummaryAsync(ImmunoCareDbContext db, int clientId, int year, CancellationToken cancellationToken) =>
        SummaryNumber.Format(year, await NextInSeriesAsync(db, clientId, SummaryNumber.Series, year, cancellationToken));

    /// <summary>The next deployment clearance number (<c>DCL-…</c>). Must run inside the transaction that issues the clearance.</summary>
    public static async Task<string> NextClearanceAsync(ImmunoCareDbContext db, int clientId, int year, CancellationToken cancellationToken) =>
        ClearanceNumber.Format(year, await NextInSeriesAsync(db, clientId, ClearanceNumber.Series, year, cancellationToken));

    private static async Task<long> NextInSeriesAsync(ImmunoCareDbContext db, int clientId, string series, int year, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A request number must be taken in the transaction that saves the request.");
        }

        var next = await db.Database.SqlQuery<long>($"""
            INSERT INTO "RequestNumberCounters" ("ClientId", "Series", "Year", "LastNumber", "CreatedAt") VALUES ({clientId}, {series}, {year}, 1, now())
            ON CONFLICT ("ClientId", "Series", "Year") DO UPDATE
                SET "LastNumber" = "RequestNumberCounters"."LastNumber" + 1, "ModifiedAt" = now()
            RETURNING "LastNumber" AS "Value"
            """).ToListAsync(cancellationToken);

        return next.Single();
    }
}
