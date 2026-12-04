using System.ComponentModel.DataAnnotations;
using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// The current client's audit trail (who changed what) and access log (sign-ins, sign-outs, who saw which
/// records). Read-only: there is no way to change or delete an entry, here or in the database.
/// Reading the logs is itself logged.
/// </summary>
[ApiController]
[Route("api/audit")]
[RequirePermission(Permissions.AuditView)]
public sealed class AuditController(IAuditQueries queries, IAccessLog accessLog) : ControllerBase
{
    /// <summary>Changes, newest first. Pass <c>before</c> = the previous page's <c>nextBefore</c> for older entries.</summary>
    [HttpGet("changes")]
    public async Task<ActionResult<AuditPage<ChangeEntry>>> Changes(
        [FromQuery, MaxLength(60)] string? entityType,
        [FromQuery] int? entityId,
        [FromQuery] int? userId,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] long? before,
        [FromQuery, Range(1, AuditPaging.MaxLimit)] int limit = AuditPaging.DefaultLimit,
        CancellationToken cancellationToken = default)
    {
        var page = await queries.ListChangesAsync(new ChangeFilter(entityType, entityId, userId, from, to, before, limit), cancellationToken);
        // A crew member's change history shows their data, so it counts as seeing them.
        var crewShown = page.Items.Where(i => i.EntityType == CrewMembersTable).Select(i => i.EntityId);
        await RecordViewAsync($"changes: {Entries(page.Items.Count)}", crewShown, includeFilter: true, cancellationToken);
        return Ok(page);
    }

    /// <summary>Access events, newest first. <c>subjectType=CrewMember&amp;subjectId=42</c>: who saw crew member 42.</summary>
    [HttpGet("access")]
    public async Task<ActionResult<AuditPage<AccessEntryView>>> Access(
        [FromQuery(Name = "event"), MaxLength(60)] string? accessEvent,
        [FromQuery] int? userId,
        [FromQuery, MaxLength(60)] string? subjectType,
        [FromQuery] int? subjectId,
        [FromQuery] DateTimeOffset? from,
        [FromQuery] DateTimeOffset? to,
        [FromQuery] long? before,
        [FromQuery, Range(1, AuditPaging.MaxLimit)] int limit = AuditPaging.DefaultLimit,
        CancellationToken cancellationToken = default)
    {
        var page = await queries.ListAccessAsync(
            new AccessFilter(accessEvent, userId, subjectType, subjectId, from, to, before, limit), cancellationToken);
        // The page names the crew members each entry is about.
        var crewShown = page.Items.Where(i => i.SubjectType == SubjectTypes.CrewMember).SelectMany(i => i.SubjectIds);
        await RecordViewAsync($"access: {Entries(page.Items.Count)}", crewShown, includeFilter: true, cancellationToken);
        return Ok(page);
    }

    /// <summary>
    /// Users (name or email) and crew members (name or employee number) matching <c>search</c>, to pick a filter
    /// such as "who saw this crew member". The search text is not logged (it may be a name); the crew members found are.
    /// </summary>
    [HttpGet("people")]
    public async Task<ActionResult<IReadOnlyList<PersonMatch>>> People(
        [FromQuery, Required, MinLength(2), MaxLength(100)] string search,
        CancellationToken cancellationToken = default)
    {
        var people = await queries.FindPeopleAsync(search, cancellationToken);
        var crewShown = people.Where(p => p.Type == SubjectTypes.CrewMember).Select(p => p.Id);
        await RecordViewAsync($"people search: {people.Count} {(people.Count == 1 ? "match" : "matches")}", crewShown, includeFilter: false, cancellationToken);
        return Ok(people);
    }

    private static string Entries(int count) => count == 1 ? "1 entry" : $"{count} entries";

    /// <summary>The table name the change history uses for crew members.</summary>
    private const string CrewMembersTable = "CrewMembers";

    /// <summary>
    /// Records what was read: which log, how many entries, the filter (ids and codes only, no names), and the crew
    /// members the page named. Fails closed like every access log write: nothing is returned if it can't be written.
    /// </summary>
    private Task RecordViewAsync(string what, IEnumerable<int> crewShown, bool includeFilter, CancellationToken cancellationToken)
    {
        var filter = includeFilter ? string.Join('&', Request.Query.Select(q => $"{q.Key}={q.Value}")) : "";
        var detail = string.Create(CultureInfo.InvariantCulture, $"{what}{(filter.Length > 0 ? $" ({filter})" : "")}");
        var crew = crewShown.Distinct().Order().ToList();
        return accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.AuditViewed,
                SubjectType: crew.Count > 0 ? SubjectTypes.CrewMember : null,
                SubjectIds: crew.Count > 0 ? crew : null,
                Detail: detail),
            cancellationToken);
    }
}
