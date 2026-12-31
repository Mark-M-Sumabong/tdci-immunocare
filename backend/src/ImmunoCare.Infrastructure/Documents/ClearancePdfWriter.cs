using System.Globalization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Domain.CrewRecords;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;

namespace ImmunoCare.Infrastructure.Documents;

/// <summary>
/// A deployment clearance as a PDF of one page (crew-medical-records.md, E6). It is made once, when the clearance is
/// issued. The signature is the approval itself, in words: there is no picture of a signature.
/// </summary>
internal sealed class ClearancePdfWriter : IClearancePdfWriter
{
    private const double PageWidthCm = 17;

    private static readonly Color Ink = new(31, 41, 55);
    private static readonly Color Muted = new(75, 85, 99);
    private static readonly Color Line = new(209, 213, 219);
    private static readonly Color Fill = new(243, 244, 246);

    public byte[] Write(ClearanceDocument document)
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

    private static Document Compose(ClearanceDocument document)
    {
        var pdf = new Document { Info = { Title = $"Deployment medical clearance {document.Number}", Author = document.CompanyName, Subject = "Deployment medical clearance" } };
        var normal = pdf.Styles[StyleNames.Normal]!;
        normal.Font.Name = NotoSans.Family;
        normal.Font.Size = 10;
        normal.Font.Color = Ink;
        var heading = pdf.Styles[StyleNames.Heading1]!;
        heading.Font.Size = 11;
        heading.Font.Bold = true;
        heading.ParagraphFormat.SpaceBefore = "14pt";
        heading.ParagraphFormat.SpaceAfter = "4pt";
        heading.ParagraphFormat.KeepWithNext = true;

        var section = pdf.AddSection();
        section.PageSetup.PageFormat = PageFormat.A4;
        section.PageSetup.LeftMargin = section.PageSetup.RightMargin = "2cm";
        section.PageSetup.TopMargin = "2cm";
        section.PageSetup.BottomMargin = "2.4cm";
        Footer(section, document);

        section.AddParagraph(document.CompanyName).Format.Font.Color = Muted;
        var title = section.AddParagraph("Deployment Medical Clearance");
        title.Format.Font.Size = 18;
        title.Format.Font.Bold = true;
        title.Format.SpaceAfter = "8pt";
        Facts(section, [("Clearance number", document.Number), ("Issued", At(document.IssuedAt))]);

        var status = section.AddParagraph(document.WithRestrictions ? "Cleared with restrictions" : "Cleared for deployment");
        status.Format.Font.Size = 14;
        status.Format.Font.Bold = true;
        status.Format.Alignment = ParagraphAlignment.Center;
        status.Format.Shading.Color = Fill;
        status.Format.SpaceBefore = "12pt";
        status.Format.Borders.Distance = "6pt";
        if (document.WithRestrictions)
        {
            var note = section.AddParagraph("The restrictions are not printed here. Ask the medical department before assigning duties.");
            note.Format.Alignment = ParagraphAlignment.Center;
            note.Format.SpaceBefore = "8pt";
        }

        section.AddParagraph("Crew member", StyleNames.Heading1);
        Facts(section, [("Name", document.CrewName), ("Crew ID", document.EmployeeNumber), ("Position", document.Position ?? "–")]);

        section.AddParagraph("Deployment", StyleNames.Heading1);
        Facts(section, [("Type", document.DeploymentType), ("Vessel or assignment", document.Vessel), ("Planned join date", On(document.JoinDate))]);

        section.AddParagraph("Validity", StyleNames.Heading1);
        Facts(section, [("Valid from", On(document.ValidFrom)), ("Valid until", On(document.ValidUntil))]);

        section.AddParagraph("Approval", StyleNames.Heading1);
        section.AddParagraph($"Approved electronically by {document.Signatory.Name}, {document.Signatory.Title} on {At(document.ApprovedAt)}.");

        section.AddParagraph("Verification", StyleNames.Heading1);
        Facts(section, [("Clearance number", document.Number), ("Verification code", VerificationCode.Display(document.VerificationCode))]);
        var check = section.AddParagraph(
            "A clearance can be revoked or stop being valid after it is printed. Before relying on this page, check the number and code in Synapse ImmunoCare, under Verify a document.");
        check.Format.SpaceBefore = "4pt";
        return pdf;
    }

    private static void Footer(Section section, ClearanceDocument document)
    {
        var footer = section.Footers.Primary.AddParagraph();
        footer.Format.Font.Size = 7.5;
        footer.Format.Font.Color = Muted;
        footer.Format.Borders.Top = new Border { Color = Line, Width = 0.5 };
        footer.Format.Borders.DistanceFromTop = "3pt";
        footer.AddText($"{document.Number} · Confidential");
        footer.AddLineBreak();
        footer.AddText("Issued by the company from its crew medical records. It does not replace the seafarer's medical certificate.");
    }

    private static string On(DateOnly date) => date.ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    private static string At(DateTimeOffset time) => time.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);

    private static void Facts(Section section, IReadOnlyList<(string Label, string Value)> facts)
    {
        var table = section.AddTable();
        table.AddColumn(Unit.FromCentimeter(5));
        table.AddColumn(Unit.FromCentimeter(PageWidthCm - 5));
        foreach (var (label, value) in facts)
        {
            var row = table.AddRow();
            row.TopPadding = row.BottomPadding = "2pt";
            row.Cells[0].AddParagraph(label).Format.Font.Color = Muted;
            row.Cells[1].AddParagraph(value);
        }
    }
}
