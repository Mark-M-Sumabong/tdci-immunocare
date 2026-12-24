using System.Data.Common;
using System.Globalization;
using Dapper;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Infrastructure.Auditing;

/// <summary>The kinds of history row the journal is projected from (A1, A1.2), with their source key prefixes.</summary>
internal enum HistoryKind
{
    Status,
    Edit,
    Schedule,
    Procedure,
    Result,
    Review,
    Upload,
    Estimate,
    Escalation,
}

/// <summary>
/// Which history rows to project: given ids (a live save) or the missing ones of a client (the backfill). Rows that are
/// already in the journal (by source key) are never returned.
/// </summary>
internal sealed record ProjectionScope(int? ClientId, IReadOnlyDictionary<HistoryKind, int[]>? Ids, int Limit)
{
    public static ProjectionScope Live(IReadOnlyDictionary<HistoryKind, int[]> ids) => new(null, ids, int.MaxValue);

    public static ProjectionScope Missing(int clientId, int limit) => new(clientId, null, limit);

    public bool Includes(HistoryKind kind) => Ids is null || (Ids.TryGetValue(kind, out var ids) && ids.Length > 0);
}

/// <summary>
/// Projects history rows onto journal events (A2): the one mapping both live saves and the backfill use, so a change is
/// described the same way whenever it is recorded. Reads with Dapper on the given connection and transaction.
/// </summary>
internal static class JournalProjection
{
    public static string Key(HistoryKind kind, int id) => kind.ToString().ToLowerInvariant() + ":" + id.ToString(CultureInfo.InvariantCulture);

    /// <summary>The events for the history rows in scope, oldest first; channel and backfilled as given.</summary>
    public static async Task<IReadOnlyList<PendingEvent>> LoadAsync(
        DbConnection connection, DbTransaction? transaction, ProjectionScope scope, EventChannel? liveChannel, CancellationToken cancellationToken)
    {
        var events = new List<PendingEvent>();
        var backfilled = liveChannel is null;
        EventChannel ChannelOf(int? actor) => liveChannel ?? (actor is null ? EventChannel.System : EventChannel.WebPortal);

        if (scope.Includes(HistoryKind.Status))
        {
            foreach (var s in await QueryAsync<StatusRow>(connection, transaction, scope, HistoryKind.Status, StatusSql, cancellationToken))
            {
                if (FromStatus(s) is { } draft)
                {
                    events.Add(new PendingEvent(s.ClientId, draft, s.ChangedBy, Utc(s.ChangedAt), ChannelOf(s.ChangedBy), backfilled, Key(HistoryKind.Status, s.Id)));
                }
            }
        }

        if (scope.Includes(HistoryKind.Edit))
        {
            foreach (var e in await QueryAsync<EditRow>(connection, transaction, scope, HistoryKind.Edit, EditSql, cancellationToken))
            {
                var draft = RequestEventDraft.Of(e.MedicalRequestId, RequestEventCodes.RequestEdited,
                    (EventParams.Fields, e.ChangedFields.Split(',', StringSplitOptions.RemoveEmptyEntries)));
                events.Add(new PendingEvent(e.ClientId, draft, e.EditedBy, Utc(e.EditedAt), ChannelOf(e.EditedBy), backfilled, Key(HistoryKind.Edit, e.Id)));
            }
        }

        if (scope.Includes(HistoryKind.Schedule))
        {
            foreach (var c in await QueryAsync<ScheduleRow>(connection, transaction, scope, HistoryKind.Schedule, ScheduleSql, cancellationToken))
            {
                var draft = RequestEventDraft.Of(c.MedicalRequestId, RequestEventCodes.ScheduleRescheduled,
                    (EventParams.FromClinicId, c.FromClinicId), (EventParams.FromDate, DateOnly.FromDateTime(c.FromDate)),
                    (EventParams.ToClinicId, c.ToClinicId), (EventParams.ToDate, DateOnly.FromDateTime(c.ToDate)),
                    (EventParams.ToTime, TimeOnly.FromTimeSpan(c.ToStartTime)), (EventParams.ReasonCode, c.ReasonCode));
                events.Add(new PendingEvent(c.ClientId, draft, c.ChangedBy, Utc(c.ChangedAt), ChannelOf(c.ChangedBy), backfilled, Key(HistoryKind.Schedule, c.Id)));
            }
        }

        if (scope.Includes(HistoryKind.Procedure))
        {
            foreach (var p in await QueryAsync<ProcedureGroupRow>(connection, transaction, scope, HistoryKind.Procedure, ProcedureSql, cancellationToken))
            {
                var draft = RequestEventDraft.Of(p.MedicalRequestId, RequestEventCodes.ExaminationProgress,
                    (EventParams.Changed, p.Changed), (EventParams.Waived, p.Waived),
                    (EventParams.WaiveReasonCodes, p.WaiveReasonCodes.Length == 0 ? null : p.WaiveReasonCodes.Split(',').Order(StringComparer.Ordinal).ToArray()));
                events.Add(new PendingEvent(p.ClientId, draft, p.ChangedBy, Utc(p.ChangedAt), ChannelOf(p.ChangedBy), backfilled, Key(HistoryKind.Procedure, p.Id)));
            }
        }

        if (scope.Includes(HistoryKind.Result))
        {
            foreach (var r in await QueryAsync<ResultRow>(connection, transaction, scope, HistoryKind.Result, ResultSql, cancellationToken))
            {
                var draft = r.IsCorrection
                    ? RequestEventDraft.Of(r.MedicalRequestId, RequestEventCodes.ResultsCorrected, (EventParams.ReasonCode, r.ReasonCode), (EventParams.Clearance, r.Clearance))
                    : RequestEventDraft.Of(r.MedicalRequestId, RequestEventCodes.ResultsRecorded, (EventParams.Clearance, r.Clearance));
                events.Add(new PendingEvent(r.ClientId, draft, r.ChangedBy, Utc(r.ChangedAt), ChannelOf(r.ChangedBy), backfilled, Key(HistoryKind.Result, r.Id)));
            }
        }

        if (scope.Includes(HistoryKind.Review))
        {
            foreach (var d in await QueryAsync<ReviewRow>(connection, transaction, scope, HistoryKind.Review, ReviewSql, cancellationToken))
            {
                if (FromReview(d) is { } draft)
                {
                    events.Add(new PendingEvent(d.ClientId, draft, d.ActedBy, Utc(d.ActedAt), ChannelOf(d.ActedBy), backfilled, Key(HistoryKind.Review, d.Id)));
                }
            }
        }

        if (scope.Includes(HistoryKind.Upload))
        {
            foreach (var a in await QueryAsync<UploadRow>(connection, transaction, scope, HistoryKind.Upload, UploadSql, cancellationToken))
            {
                var draft = DocumentDraft(a.MedicalRequestId, RequestEventCodes.DocumentUploaded, a.DocumentTypeId, a.Sensitivity,
                    (EventParams.Stage, a.Stage), (EventParams.AttachmentId, a.Id));
                events.Add(new PendingEvent(a.ClientId, draft, a.CreatedBy, Utc(a.CreatedAt), ChannelOf(a.CreatedBy), backfilled, Key(HistoryKind.Upload, a.Id)));
            }
        }

        if (scope.Includes(HistoryKind.Estimate))
        {
            foreach (var c in await QueryAsync<EstimateRow>(connection, transaction, scope, HistoryKind.Estimate, EstimateSql, cancellationToken))
            {
                var draft = RequestEventDraft.Of(c.MedicalRequestId, RequestEventCodes.CostEstimated,
                    (EventParams.Reason, c.Reason), (EventParams.Amount, c.Total.ToString("0.00", CultureInfo.InvariantCulture)), (EventParams.Currency, c.Currency));
                events.Add(new PendingEvent(c.ClientId, draft, c.TakenBy, Utc(c.TakenAt), ChannelOf(c.TakenBy), backfilled, Key(HistoryKind.Estimate, c.Id)));
            }
        }

        if (scope.Includes(HistoryKind.Escalation))
        {
            foreach (var x in await QueryAsync<EscalationRow>(connection, transaction, scope, HistoryKind.Escalation, EscalationSql, cancellationToken))
            {
                // Ids, the level and the reason's code only: never a note or a summary.
                var draft = RequestEventDraft.Of(x.MedicalRequestId, FromEscalation(x.Kind),
                    (EventParams.ChangeRequestId, x.ChangeRequestId), (EventParams.Level, x.Level),
                    (EventParams.ReasonCode, x.Kind == nameof(EscalationEventKind.Opened) ? x.ReasonCode : null));
                events.Add(new PendingEvent(x.ClientId, draft, x.ActedBy, Utc(x.ActedAt), ChannelOf(x.ActedBy), backfilled, Key(HistoryKind.Escalation, x.Id)));
            }
        }

        return events.OrderBy(e => e.At).ThenBy(e => e.SourceKey, StringComparer.Ordinal).ToList();
    }

    private static DateTimeOffset Utc(DateTime value) => new(DateTime.SpecifyKind(value, DateTimeKind.Utc));

    /// <summary>
    /// A status change's event; null for changes another history row already describes (ForReview: the results; back to
    /// Approved from Scheduled: the reschedule to another clinic).
    /// </summary>
    private static RequestEventDraft? FromStatus(StatusRow s)
    {
        var to = Enum.Parse<MedicalRequestStage>(s.ToStatus);
        var from = s.FromStatus is null ? (MedicalRequestStage?)null : Enum.Parse<MedicalRequestStage>(s.FromStatus);
        return to switch
        {
            MedicalRequestStage.PendingApproval => RequestEventDraft.Of(s.MedicalRequestId, RequestEventCodes.RequestSubmitted, (EventParams.Number, s.SubmissionNumber)),
            MedicalRequestStage.Approved when from != MedicalRequestStage.Scheduled => RequestEventDraft.Of(s.MedicalRequestId, RequestEventCodes.ApprovalApproved),
            MedicalRequestStage.Rejected => RequestEventDraft.Of(s.MedicalRequestId, RequestEventCodes.ApprovalRejected, (EventParams.HasReason, s.HasNote)),
            MedicalRequestStage.Cancelled => RequestEventDraft.Of(s.MedicalRequestId, RequestEventCodes.RequestCancelled, (EventParams.ReasonCode, s.CancelReasonCode)),
            MedicalRequestStage.Scheduled when from == MedicalRequestStage.Approved => RequestEventDraft.Of(
                s.MedicalRequestId, RequestEventCodes.ScheduleConfirmed,
                (EventParams.ClinicId, s.ConfirmedClinicId),
                (EventParams.Date, s.ConfirmedDate is { } date ? DateOnly.FromDateTime(date) : null),
                (EventParams.Time, s.ConfirmedTime is { } time ? TimeOnly.FromTimeSpan(time) : null)),
            MedicalRequestStage.InProgress => RequestEventDraft.Of(s.MedicalRequestId, RequestEventCodes.ExaminationCheckedIn, (EventParams.ClinicId, s.ClinicId)),
            MedicalRequestStage.Completed => RequestEventDraft.Of(
                s.MedicalRequestId, RequestEventCodes.RequestFinalized, (EventParams.Clearance, s.Clearance), (EventParams.Disposition, s.DispositionCode)),
            _ => null,
        };
    }

    private static string FromEscalation(string kind) => Enum.Parse<EscalationEventKind>(kind) switch
    {
        EscalationEventKind.Opened => RequestEventCodes.EscalationOpened,
        EscalationEventKind.Acknowledged => RequestEventCodes.EscalationAcknowledged,
        EscalationEventKind.NoteAdded => RequestEventCodes.EscalationNoteAdded,
        EscalationEventKind.EscalatedFurther => RequestEventCodes.EscalationEscalatedFurther,
        EscalationEventKind.Resolved => RequestEventCodes.EscalationResolved,
        EscalationEventKind.Withdrawn => RequestEventCodes.EscalationWithdrawn,
        _ => RequestEventCodes.EscalationClosed,
    };

    private static RequestEventDraft? FromReview(ReviewRow d) => Enum.Parse<DocumentReviewAction>(d.Action) switch
    {
        DocumentReviewAction.Verified => DocumentDraft(d.MedicalRequestId, RequestEventCodes.DocumentVerified, d.DocumentTypeId, d.Sensitivity,
            (EventParams.AttachmentId, d.AttachmentId)),
        DocumentReviewAction.Rejected => DocumentDraft(d.MedicalRequestId, RequestEventCodes.DocumentRejected, d.DocumentTypeId, d.Sensitivity,
            (EventParams.AttachmentId, d.AttachmentId), (EventParams.ReasonCode, d.Code)),
        DocumentReviewAction.Replaced => DocumentDraft(d.MedicalRequestId, RequestEventCodes.DocumentReplaced, d.DocumentTypeId, d.Sensitivity,
            (EventParams.AttachmentId, d.AttachmentId), (EventParams.NewAttachmentId, d.NewAttachmentId)),
        DocumentReviewAction.ApplicabilitySet => DocumentDraft(d.MedicalRequestId, RequestEventCodes.DocumentApplicabilitySet, d.DocumentTypeId, null,
            (EventParams.RequirementId, d.RequirementId), (EventParams.Applies, string.Equals(d.Code, "applies", StringComparison.Ordinal))),
        _ => null,
    };

    /// <summary>A document event takes the document type's sensitivity (A2): clearance documents are readable with view-clearance.</summary>
    private static RequestEventDraft DocumentDraft(int requestId, string code, int? documentTypeId, string? sensitivity, params (string, object?)[] extra)
    {
        var type = sensitivity is null ? DocumentSensitivity.Standard : Enum.Parse<DocumentSensitivity>(sensitivity);
        var parameters = new List<(string, object?)>(extra) { (EventParams.DocumentTypeId, documentTypeId) };
        if (type == DocumentSensitivity.Clearance)
        {
            parameters.Add((EventParams.Restricted, EventParams.RestrictedToClearance));
        }

        var draft = RequestEventDraft.Of(requestId, code, [.. parameters]);
        return draft with { Sensitivity = type == DocumentSensitivity.Standard ? EventSensitivity.Standard : EventSensitivity.Clinical };
    }

    private static async Task<IReadOnlyList<T>> QueryAsync<T>(
        DbConnection connection, DbTransaction? transaction, ProjectionScope scope, HistoryKind kind, string sql, CancellationToken cancellationToken)
    {
        // Each query exposes "Id", "ClientId" and the source key expression "SourceKeyExpr" through its placeholders.
        var where = new List<string> { "TRUE" };
        if (scope.ClientId is not null)
        {
            where.Add("x.\"ClientId\" = @ClientId");
        }

        if (scope.Ids is not null)
        {
            where.Add("x.\"Id\" = ANY(@Ids)");
        }

        var prefix = kind.ToString().ToLowerInvariant() + ":";
        var text = sql
            .Replace("{where}", string.Join(" AND ", where), StringComparison.Ordinal)
            .Replace("{missing}", $"""NOT EXISTS (SELECT 1 FROM "MedicalRequestEvents" e WHERE e."ClientId" = x."ClientId" AND e."SourceKey" = '{prefix}' || x."Id")""", StringComparison.Ordinal)
            .Replace("{limit}", scope.Limit == int.MaxValue ? string.Empty : "LIMIT @Limit", StringComparison.Ordinal);
        return (await connection.QueryAsync<T>(new CommandDefinition(
            text,
            new { scope.ClientId, Ids = scope.Ids?.GetValueOrDefault(kind) ?? [], scope.Limit },
            transaction,
            cancellationToken: cancellationToken))).ToList();
    }

    // Every query: rows of submitted requests only (drafts have no Audit Trail), oldest first.

    private const string StatusSql = """
        SELECT x."Id", x."ClientId", x."MedicalRequestId", x."FromStatus", x."ToStatus", x."ChangedAt", x."ChangedBy",
               (x."Note" IS NOT NULL AND x."Note" <> '') AS "HasNote",
               r."SubmissionNumber", r."CancelReasonCode", r."Clearance", r."DispositionCode", r."ClinicId",
               COALESCE(fs."FromClinicId", r."ClinicId") AS "ConfirmedClinicId",
               COALESCE(fs."FromDate", r."AppointmentDate")::timestamp AS "ConfirmedDate",
               COALESCE(fs."FromStartTime", r."AppointmentStartTime")::interval AS "ConfirmedTime"
        FROM "MedicalRequestStatusHistory" x
        JOIN "MedicalRequests" r ON r."Id" = x."MedicalRequestId"
        -- The slot a confirmation confirmed: the one the next reschedule moved from, or the present one.
        LEFT JOIN LATERAL (
            SELECT c."FromClinicId", c."FromDate", c."FromStartTime" FROM "MedicalRequestScheduleChanges" c
            WHERE c."MedicalRequestId" = x."MedicalRequestId" AND c."ChangedAt" > x."ChangedAt" ORDER BY c."ChangedAt", c."Id" LIMIT 1) fs ON TRUE
        WHERE {where} AND {missing}
          -- Only the changes that make an event (FromStatus below), so a missing row is never selected again and again.
          AND (x."ToStatus" IN ('PendingApproval', 'Rejected', 'Cancelled', 'InProgress', 'Completed')
               OR (x."ToStatus" = 'Approved' AND x."FromStatus" IS DISTINCT FROM 'Scheduled')
               OR (x."ToStatus" = 'Scheduled' AND x."FromStatus" = 'Approved'))
        ORDER BY x."Id" {limit}
        """;

    private const string EditSql = """
        SELECT x."Id", x."ClientId", x."MedicalRequestId", x."ChangedFields", x."EditedBy", x."EditedAt"
        FROM "MedicalRequestDetailEdits" x
        WHERE {where} AND {missing}
        ORDER BY x."Id" {limit}
        """;

    private const string ScheduleSql = """
        SELECT x."Id", x."ClientId", x."MedicalRequestId", x."FromClinicId", x."FromDate"::timestamp AS "FromDate", x."ToClinicId",
               x."ToDate"::timestamp AS "ToDate", x."ToStartTime"::interval AS "ToStartTime", x."ReasonCode", x."ChangedBy", x."ChangedAt"
        FROM "MedicalRequestScheduleChanges" x
        WHERE {where} AND {missing}
        ORDER BY x."Id" {limit}
        """;

    // One event per save of Update Progress: the rows sharing a key (or a time, for rows without one). The evaluation
    // that Record Results completes shares the results' key and is left out: the results event describes it.
    private const string ProcedureSql = """
        SELECT x."Id", x."ClientId", x."MedicalRequestId", x."ChangedBy", x."ChangedAt", g."Changed", g."Waived", g."WaiveReasonCodes"
        FROM (
            SELECT MIN(p."Id") AS "Id", COUNT(*)::int AS "Changed",
                   (COUNT(*) FILTER (WHERE p."ToStatus" = 'Waived'))::int AS "Waived",
                   COALESCE(string_agg(DISTINCT p."ReasonCode", ',') FILTER (WHERE p."ToStatus" = 'Waived' AND p."ReasonCode" IS NOT NULL), '') AS "WaiveReasonCodes"
            FROM "MedicalRequestProcedureChanges" p
            WHERE NOT EXISTS (
                SELECT 1 FROM "MedicalRequestResultChanges" rc
                WHERE rc."MedicalRequestId" = p."MedicalRequestId" AND rc."IdempotencyKey" = p."IdempotencyKey")
            GROUP BY p."MedicalRequestId", COALESCE(p."IdempotencyKey"::text, p."ChangedAt"::text)
        ) g
        JOIN "MedicalRequestProcedureChanges" x ON x."Id" = g."Id"
        WHERE {where} AND {missing}
        ORDER BY x."Id" {limit}
        """;

    private const string ResultSql = """
        SELECT x."Id", x."ClientId", x."MedicalRequestId", x."IsCorrection", x."ReasonCode", x."Clearance", x."ChangedBy", x."ChangedAt"
        FROM "MedicalRequestResultChanges" x
        WHERE {where} AND {missing}
        ORDER BY x."Id" {limit}
        """;

    private const string ReviewSql = """
        SELECT x."Id", x."ClientId", x."MedicalRequestId", x."Action", x."AttachmentId", x."NewAttachmentId", x."RequirementId",
               x."Code", x."ActedBy", x."ActedAt", COALESCE(a."DocumentTypeId", q."DocumentTypeId") AS "DocumentTypeId", t."Sensitivity"
        FROM "MedicalRequestDocumentReviews" x
        LEFT JOIN "MedicalRequestAttachments" a ON a."Id" = x."AttachmentId"
        LEFT JOIN "MedicalRequestDocumentRequirements" q ON q."Id" = x."RequirementId"
        LEFT JOIN "DocumentTypes" t ON t."Id" = COALESCE(a."DocumentTypeId", q."DocumentTypeId")
        WHERE {where} AND {missing}
        ORDER BY x."Id" {limit}
        """;

    // Uploads after submission only (drafts have no Audit Trail). A replacement upload is described by its "replaced" review.
    // A message's file (stage 'communication', DocumentStage.Communication) isn't a document: its message's own journal row
    // counts it, so it is not projected as an upload.
    private const string UploadSql = """
        SELECT x."Id", x."ClientId", x."MedicalRequestId", x."DocumentTypeId", t."Sensitivity", x."Stage", x."CreatedBy", x."CreatedAt"
        FROM "MedicalRequestAttachments" x
        JOIN "MedicalRequests" r ON r."Id" = x."MedicalRequestId"
        JOIN "DocumentTypes" t ON t."Id" = x."DocumentTypeId"
        WHERE {where} AND {missing}
          AND x."Stage" <> 'communication'
          AND r."RequestedAt" IS NOT NULL AND x."CreatedAt" > r."RequestedAt"
          AND NOT EXISTS (SELECT 1 FROM "MedicalRequestDocumentReviews" d WHERE d."NewAttachmentId" = x."Id")
        ORDER BY x."Id" {limit}
        """;

    private const string EstimateSql = """
        SELECT x."Id", x."ClientId", x."MedicalRequestId", x."Reason", x."Total", x."Currency", x."TakenBy", x."TakenAt"
        FROM "MedicalRequestCostEstimates" x
        WHERE {where} AND {missing}
        ORDER BY x."Id" {limit}
        """;

    private const string EscalationSql = """
        SELECT x."Id", x."ClientId", x."MedicalRequestId", x."ChangeRequestId", x."Kind", x."Level", c."ReasonCode", x."ActedBy", x."ActedAt"
        FROM "EscalationEvents" x
        JOIN "ChangeRequests" c ON c."Id" = x."ChangeRequestId"
        WHERE {where} AND {missing}
        ORDER BY x."Id" {limit}
        """;

    // Dapper maps by column name and type: dates are cast to timestamp (DateTime) and times to interval (TimeSpan) in the SQL.
    private sealed record StatusRow(
        int Id, int ClientId, int MedicalRequestId, string? FromStatus, string ToStatus, DateTime ChangedAt, int? ChangedBy, bool HasNote,
        string? SubmissionNumber, string? CancelReasonCode, string? Clearance, string? DispositionCode, int? ClinicId,
        int? ConfirmedClinicId, DateTime? ConfirmedDate, TimeSpan? ConfirmedTime);

    private sealed record EditRow(int Id, int ClientId, int MedicalRequestId, string ChangedFields, int EditedBy, DateTime EditedAt);

    private sealed record ScheduleRow(
        int Id, int ClientId, int MedicalRequestId, int FromClinicId, DateTime FromDate, int ToClinicId, DateTime ToDate, TimeSpan ToStartTime,
        string ReasonCode, int ChangedBy, DateTime ChangedAt);

    private sealed record ProcedureGroupRow(
        int Id, int ClientId, int MedicalRequestId, int ChangedBy, DateTime ChangedAt, int Changed, int Waived, string WaiveReasonCodes);

    private sealed record ResultRow(int Id, int ClientId, int MedicalRequestId, bool IsCorrection, string? ReasonCode, string Clearance, int ChangedBy, DateTime ChangedAt);

    private sealed record ReviewRow(
        int Id, int ClientId, int MedicalRequestId, string Action, int? AttachmentId, int? NewAttachmentId, int? RequirementId,
        string? Code, int ActedBy, DateTime ActedAt, int? DocumentTypeId, string? Sensitivity);

    private sealed record UploadRow(int Id, int ClientId, int MedicalRequestId, int DocumentTypeId, string Sensitivity, string Stage, int? CreatedBy, DateTime CreatedAt);

    private sealed record EscalationRow(
        int Id, int ClientId, int MedicalRequestId, int ChangeRequestId, string Kind, int Level, string? ReasonCode, int ActedBy, DateTime ActedAt);

    private sealed record EstimateRow(int Id, int ClientId, int MedicalRequestId, string Reason, decimal Total, string Currency, int? TakenBy, DateTime TakenAt);
}
