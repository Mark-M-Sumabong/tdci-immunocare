using System.Text.Json.Serialization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// The Documents tab (medical-request-documents-tab.md): GET /{id}/documents. Every included document of the request,
// at every stage, as metadata only. Opening one goes through GET /{id}/documents/{attachmentId}/content.

/// <summary>
/// A document of the request (Q1, Q3). A clinical or clearance document the viewer can't read (M6, R3) keeps only its
/// type, stage and upload time, with <paramref name="Restricted"/> true: no id, file name, content type, size, uploader
/// or Final.
/// </summary>
/// <param name="Stage">One of <see cref="DocumentStage"/>.</param>
/// <param name="UploadedBy">The display name; null when restricted or when that user no longer exists.</param>
/// <param name="Final">Linked to the results, or uploaded at Results &amp; Clearance (R12, F4).</param>
public sealed record RequestDocumentView(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Id,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FileName,
    string DocumentType,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ContentType,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? SizeBytes,
    string Stage,
    string? UploadedBy,
    DateTimeOffset UploadedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Final = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Restricted = false);

public sealed record DocumentStageCountView(string Stage, int Count);

/// <param name="ByStage">Only stages with documents, in workflow order.</param>
/// <param name="Final">Readable final documents only: a restricted row never says whether it is final.</param>
/// <param name="Restricted">The documents this viewer can't open.</param>
/// <param name="LastUploadedAt">Null without documents.</param>
public sealed record DocumentSummaryView(int Total, IReadOnlyList<DocumentStageCountView> ByStage, int Final, int Restricted, DateTimeOffset? LastUploadedAt);

/// <param name="CrewMemberId">For the access log only; not sent.</param>
public sealed record DocumentsTabView(IReadOnlyList<RequestDocumentView> Documents, DocumentSummaryView Summary, [property: JsonIgnore] int CrewMemberId);

/// <summary>Builds the Documents tab. Pure.</summary>
public static class DocumentsTabBuilder
{
    /// <param name="documents">The request's included documents (the store's read, in upload order).</param>
    /// <param name="userNames">Display names of the uploaders; unknown ids are left out.</param>
    public static DocumentsTabView Build(
        RequestDetailData data, RequestViewerContext viewer, IReadOnlyList<RequestDocumentData> documents, IReadOnlyDictionary<int, string> userNames)
    {
        var finalIds = data.Results?.FinalDocumentIds ?? [];
        var rows = documents
            .OrderBy(d => StageOrder(d.Stage))
            .ThenBy(d => d.UploadedAt)
            .ThenBy(d => d.Id)
            .Select(d => ClinicalAccess.CanRead(d.Sensitivity, viewer)
                ? new RequestDocumentView(
                    d.Id, d.FileName, d.DocumentType, d.ContentType, d.SizeBytes, d.Stage,
                    d.UploadedBy is { } by && userNames.TryGetValue(by, out var name) ? name : null,
                    d.UploadedAt,
                    Final: FinalDocuments.IsFinal(finalIds.Contains(d.Id), d.Stage))
                : new RequestDocumentView(null, null, d.DocumentType, null, null, d.Stage, null, d.UploadedAt, Restricted: true))
            .ToList();

        var summary = new DocumentSummaryView(
            rows.Count,
            rows.GroupBy(r => r.Stage).Select(g => new DocumentStageCountView(g.Key, g.Count())).ToList(),
            rows.Count(r => r.Final),
            rows.Count(r => r.Restricted),
            rows.Count == 0 ? null : rows.Max(r => r.UploadedAt));
        return new DocumentsTabView(rows, summary, data.Crew.Id);
    }

    /// <summary>The uploaders whose names the tab shows.</summary>
    public static IEnumerable<int> Uploaders(IReadOnlyList<RequestDocumentData> documents) =>
        documents.Where(d => d.UploadedBy is not null).Select(d => d.UploadedBy!.Value);

    /// <summary>Workflow order (Q2); a stage this code doesn't know goes last rather than failing.</summary>
    private static int StageOrder(string stage)
    {
        for (var i = 0; i < DocumentStage.All.Count; i++)
        {
            if (DocumentStage.All[i] == stage)
            {
                return i;
            }
        }

        return int.MaxValue;
    }
}
