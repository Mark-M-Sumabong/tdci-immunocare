using System.Globalization;
using ImmunoCare.Application.CrewRecords;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;

namespace ImmunoCare.Infrastructure.Documents;

/// <summary>The Compliance Report as a PDF (crew-medical-records.md, H2). Status level only, whoever saves it.</summary>
internal sealed class CompliancePdfWriter : ICompliancePdfWriter
{
    private const double PageWidthCm = 17;

    private static readonly Color Ink = new(31, 41, 55);
    private static readonly Color Muted = new(75, 85, 99);
    private static readonly Color Line = new(209, 213, 219);
    private static readonly Color HeaderFill = new(243, 244, 246);

    public byte[] Write(ComplianceDocument document)
    {
        lock (SummaryPdfWriter.Rendering)
        {
            NotoSans.Use();
            var renderer = new PdfDocumentRenderer { Document = Compose(document) };
            renderer.RenderDocument();
            using var file = new MemoryStream();
            renderer.PdfDocument.Save(file, closeStream: false);
            return file.ToArray();
        }
    }

    private static Document Compose(ComplianceDocument document)
    {
        var report = document.Report;
        var pdf = new Document { Info = { Title = "Compliance report", Author = document.CompanyName, Subject = "Medical compliance of crew" } };
        var normal = pdf.Styles[StyleNames.Normal]!;
        normal.Font.Name = NotoSans.Family;
        normal.Font.Size = 9;
        normal.Font.Color = Ink;
        var heading = pdf.Styles[StyleNames.Heading1]!;
        heading.Font.Size = 11;
        heading.Font.Bold = true;
        heading.ParagraphFormat.SpaceBefore = "12pt";
        heading.ParagraphFormat.SpaceAfter = "4pt";
        heading.ParagraphFormat.KeepWithNext = true;

        var section = pdf.AddSection();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.LeftMargin = section.PageSetup.RightMargin = "2cm";
        section.PageSetup.TopMargin = "2cm";
        section.PageSetup.BottomMargin = "2.4cm";
        Footer(section);

        section.AddParagraph(document.CompanyName).Format.Font.Color = Muted;
        var title = section.AddParagraph("Compliance Report");
        title.Format.Font.Size = 16;
        title.Format.Font.Bold = true;
        title.Format.SpaceAfter = "6pt";
        Text(section, $"As of {On(report.Today)}. Trends compare {On(report.To)} with {On(report.PreviousTo)}.");
        Text(section, document.Filters.Count == 0 ? "All active crew." : $"Filtered by {string.Join("; ", document.Filters)}.");
        Text(section, $"Made on {document.MadeAt.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture)} by {document.MadeBy}.");

        section.AddParagraph("Key figures", StyleNames.Heading1);
        Table(section, "", [("Measure", 7), ("Crew", 2.5), ("Share", 3), ("Change", 4.5)],
        [
            Tile("Compliant", report.Compliant),
            Tile("Valid clearances", report.ValidClearances),
            Tile("Expiring in 30 days", report.ExpiringSoon),
            Tile("Action required or non-compliant", report.NeedsAction),
            Tile("Pending updates", report.PendingUpdates),
        ]);
        Text(section, report.RenewalGap.AverageDays is { } days
            ? string.Create(CultureInfo.InvariantCulture, $"Average renewal gap: {days:0.0} days over {report.RenewalGap.Renewals} renewals in the period.")
            : "Average renewal gap: no renewals in the period.");

        section.AddParagraph($"Overall compliance (target {report.TargetPercent}%)", StyleNames.Heading1);
        Table(section, "", [("Category", 9), ("Crew", 4), ("Share", 4)],
            [.. report.Categories.Select(c => (string[])[ComplianceFiles.Label(c.Category), Whole(c.Count), Percent(c.Percent)]), ["Total", Whole(report.TotalCrew), ""]]);

        section.AddParagraph("Required certificates", StyleNames.Heading1);
        Table(section, "No certificate type.", [("Certificate", 9), ("Valid", 2.5), ("Required", 2.5), ("Share", 3)],
            report.Certificates.Select(c => (string[])[c.TypeName, Whole(c.Valid), Whole(c.Needed), c.Needed == 0 ? "Not required" : Percent(c.Percent)]));

        section.AddParagraph("Compliance by vessel", StyleNames.Heading1);
        Table(section, "No crew.", [("Vessel", 4.6), ("Crew", 1.6), ("Compliant", 2.2), ("Expiring", 2), ("Action", 1.8), ("Non-compl.", 2.4), ("Share", 2.4)],
            report.Vessels.Select(v => Vessel(v.Name ?? "No vessel", v)).Append(Vessel("Total", report.VesselTotal)));

        section.AddParagraph($"Expired or expiring within 30 days ({Whole(document.AtRiskTotal)})", StyleNames.Heading1);
        Table(section, "None.", [("Crew ID", 2.6), ("Name", 3.9), ("Vessel", 2.9), ("Certificate", 3.5), ("Expires", 2.5), ("Days left", 1.6)],
            document.AtRisk.Select(r => (string[])[r.EmployeeNumber, r.Name, r.Vessel ?? "–", r.TypeName, On(r.ExpiresOn), Whole(r.DaysLeft)]));
        if (document.AtRiskTotal > document.AtRisk.Count)
        {
            Text(section, $"The first {Whole(document.AtRisk.Count)} of {Whole(document.AtRiskTotal)} are shown. The CSV file has every crew member.");
        }

        section.AddParagraph("Insights and recommendations", StyleNames.Heading1);
        foreach (var insight in report.Insights.Concat(report.Recommendations))
        {
            var line = section.AddParagraph($"• {ComplianceFiles.Of(insight)}");
            line.Format.LeftIndent = "0.4cm";
            line.Format.FirstLineIndent = "-0.4cm";
        }

        if (report.Insights.Count + report.Recommendations.Count == 0)
        {
            section.AddParagraph("Nothing to report.");
        }

        return pdf;
    }

    private static void Footer(Section section)
    {
        var footer = section.Footers.Primary.AddParagraph();
        footer.Format.Font.Size = 7.5;
        footer.Format.Font.Color = Muted;
        footer.Format.Borders.Top = new Border { Color = Line, Width = 0.5 };
        footer.Format.Borders.DistanceFromTop = "3pt";
        footer.Format.TabStops.ClearAll();
        footer.Format.TabStops.AddTabStop(Unit.FromCentimeter(PageWidthCm), TabAlignment.Right);
        footer.AddText("Confidential");
        footer.AddTab();
        footer.AddText("Page ");
        footer.AddPageField();
        footer.AddText(" of ");
        footer.AddNumPagesField();
        footer.AddLineBreak();
        footer.AddText("Measured against the company's own requirements. It is not a statement of legal compliance.");
    }

    private static string[] Tile(string name, CrewTileView tile) =>
    [
        name, Whole(tile.Count), Percent(tile.Percent),
        tile.Trend.ChangePoints is { } points ? string.Create(CultureInfo.InvariantCulture, $"{tile.Trend.Change:+0;-0;0} ({points:+0.0;-0.0;0.0} points)") : "–",
    ];

    private static string[] Vessel(string name, ComplianceVesselView v) =>
        [name, Whole(v.Total), Whole(v.Compliant), Whole(v.ExpiringSoon), Whole(v.ActionRequired), Whole(v.NonCompliant), Percent(v.Percent)];

    private static string Whole(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Percent(decimal? value) => value is { } v ? string.Create(CultureInfo.InvariantCulture, $"{v:0.0}%") : "–";

    private static string On(DateOnly date) => date.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    private static void Text(Section section, string text) => section.AddParagraph(text).Format.SpaceAfter = "2pt";

    private static void Table(Section section, string empty, IReadOnlyList<(string Name, double Cm)> columns, IEnumerable<string[]> rows)
    {
        var lines = rows.ToList();
        if (lines.Count == 0)
        {
            section.AddParagraph(empty);
            return;
        }

        var table = section.AddTable();
        table.Borders.Bottom.Color = Line;
        table.Borders.Bottom.Width = 0.5;
        foreach (var (_, width) in columns)
        {
            table.AddColumn(Unit.FromCentimeter(width));
        }

        var header = table.AddRow();
        header.HeadingFormat = true;
        header.Shading.Color = HeaderFill;
        header.Format.Font.Bold = true;
        for (var i = 0; i < columns.Count; i++)
        {
            header.Cells[i].AddParagraph(columns[i].Name);
        }

        foreach (var line in lines)
        {
            var row = table.AddRow();
            row.TopPadding = row.BottomPadding = "2.5pt";
            for (var i = 0; i < line.Length; i++)
            {
                row.Cells[i].AddParagraph(line[i]);
            }
        }
    }
}
