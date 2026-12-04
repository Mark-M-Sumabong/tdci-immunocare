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
        await RecordViewAsync("changes", page.Items.Count, cancellationToken);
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
        await RecordViewAsync("access", page.Items.Count, cancellationToken);
        return Ok(page);
    }

    /// <summary>Which log was read, with the filter used (no personal data in the query itself).</summary>
    private Task RecordViewAsync(string log, int entries, CancellationToken cancellationToken)
    {
        var filter = string.Join('&', Request.Query.Select(q => $"{q.Key}={q.Value}"));
        var detail = string.Create(CultureInfo.InvariantCulture, $"{log}: {entries} entries{(filter.Length > 0 ? $" ({filter})" : "")}");
        return accessLog.RecordAsync(new AccessEntry(AccessEvents.AuditViewed, Detail: detail), cancellationToken);
    }
}
