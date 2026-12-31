using System.Globalization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Domain.CrewRecords;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;

namespace ImmunoCare.Infrastructure.Documents;

/// <summary>
/// A medical summary as a PDF (crew-medical-records.md, E5). It prints the content it is given and knows nothing else about
/// the crew member, so a status-level content makes a status-level file.
/// </summary>
internal sealed class SummaryPdfWriter : ISummaryPdfWriter
{
    private const double PageWidthCm = 17;

    private static readonly Color Ink = new(31, 41, 55);
    private static readonly Color Muted = new(75, 85, 99);
    private static readonly Color Line = new(209, 213, 219);
    private static readonly Color HeaderFill = new(243, 244, 246);

    /// <summary>PDFsharp keeps shared font state, so one file is made at a time.</summary>
    internal static readonly Lock Rendering = new();

    public byte[] Write(SummaryDocument document)
    {
        lock (Rendering)
        {
            NotoSans.Use();
            var renderer = new PdfDocumentRenderer { Document = Compose(document) };
            renderer.RenderDocument();
            using var file = new MemoryStream();
            renderer.PdfDocument.Save(file, closeStream: false);
            return file.ToArray();
        }
    }

    private static Document Compose(SummaryDocument document)
    {
        var content = document.Content;
        var pdf = new Document { Info = { Title = $"Medical summary {document.Number}", Author = document.CompanyName, Subject = "Medical summary" } };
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
        Footer(section, document);

        var company = section.AddParagraph(document.CompanyName);
        company.Format.Font.Color = Muted;
        var title = section.AddParagraph(SummaryText.Of(SummaryCodes.Types[content.Type]));
        title.Format.Font.Size = 16;
        title.Format.Font.Bold = true;
        title.Format.SpaceAfter = "6pt";

        Facts(section,
        [
            ("Crew member", $"{content.Crew.Name} ({content.Crew.EmployeeNumber})"),
            ("Summary number", document.Number),
            ("Verification code", VerificationCode.Display(document.VerificationCode)),
            ("Period", $"{SummaryText.Of(content.From)} to {SummaryText.Of(content.To)}"),
            ("Generated", $"{document.GeneratedAt.ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture)} by {document.GeneratedByName}"),
            ("Statuses as of", SummaryText.Of(content.AsOf)),
        ]);

        if (content.Personal is { } personal)
        {
            Heading(section, SummarySection.PersonalInfo);
            Facts(section, [("Rank", personal.Rank), ("Vessel", personal.Vessel ?? "–"), ("Assignment", SummaryText.Code(personal.Assignment))]);
        }

        if (content.Fitness is { } fitness)
        {
            Heading(section, SummarySection.FitToWork);
            Facts(section,
            [
                ("Overall readiness", SummaryText.Code(fitness.Readiness)),
                ("Medical status", SummaryText.Code(fitness.MedicalStatus)),
                ("Reason", SummaryText.Code(fitness.Reason)),
                ("Clearance valid until", SummaryText.Of(fitness.ValidUntil)),
            ]);
        }

        if (content.Medical is { } medical)
        {
            section.AddParagraph("Medical result", StyleNames.Heading1);
            Facts(section,
            [
                ("PEME result", medical.Peme is { } peme ? Outcome(peme) : "No PEME in this period"),
                ("Latest deciding examination", medical.Deciding is { } deciding ? Outcome(deciding) : SummaryText.NotRecorded),
                ("Key assessments", medical.Assessments is { } assessments
                    ? string.Join("; ", assessments.Select(a => $"{a.Name}: {SummaryText.Of(a)}"))
                    : SummaryText.NotRecorded),
                ("Restrictions", medical.Restrictions ?? "None"),
                ("Medical recommendation", SummaryText.Recommendation(medical.Recommendation)),
            ]);
        }

        if (content.Insights is { } insights)
        {
            Heading(section, SummarySection.Insights);
            Bullets(section, insights.Select(SummaryText.Of), "Nothing to report.");
        }

        if (content.Certificates is { } certificates)
        {
            Heading(section, SummarySection.Certificates, certificates.Count);
            Certificates(section, certificates);
        }

        if (content.NextDue is { } due)
        {
            section.AddParagraph("Next due and actions", StyleNames.Heading1);
            Facts(section, [("Next medical renewal", SummaryText.Of(due.MedicalRenewal)), ("Next vaccine or booster", SummaryText.Of(due.Vaccine))]);
            Bullets(section, due.Actions.Select(SummaryText.Of), "No action is required.");
        }

        if (content.Immunizations is { } immunizations)
        {
            Heading(section, SummarySection.Immunizations);
            Certificates(section, immunizations);
        }

        if (content.Compliance is { } compliance)
        {
            Heading(section, SummarySection.ComplianceNotes);
            List<(string, string)> notes =
            [
                ("Compliance", SummaryText.Code(compliance.Compliance)),
                ("Required certificates in place", string.Create(CultureInfo.InvariantCulture, $"{compliance.Met} of {compliance.Required}")),
                ("Next expiry", SummaryText.Of(compliance.NextExpiry)),
            ];
            if (compliance.Restrictions is { } restrictions)
            {
                notes.Add(("Restrictions", restrictions));
            }

            Facts(section, notes);
        }

        if (content.Examinations is { } examinations)
        {
            Heading(section, SummarySection.Examinations, examinations.Count);
            Table(section, "No examination in this period.", [("Record", 3.2), ("Date", 2.2), ("Purpose", 2.4), ("Clinic", 3.4), ("Outcome", 2.6), ("Results", 3.2)],
                examinations.Select(e => (IReadOnlyList<string>)
                [
                    e.RecordNumber, SummaryText.Of(e.ExamDate), SummaryText.Purpose(e.Purpose, e.PurposeOtherText), e.Provider ?? "–", SummaryText.Of(e.Outcome),
                    e.Assessments.Count == 0 ? SummaryText.NotRecorded : string.Join("; ", e.Assessments.Select(a => $"{a.Name}: {SummaryText.Of(a)}")),
                ]));
        }

        if (content.History is { } history)
        {
            Heading(section, SummarySection.MedicalHistory, history.Count);
            Table(section, "No record in this period.", [("Record", 3.2), ("Date", 2.2), ("Purpose", 2.4), ("Clinic and physician", 3.8), ("Outcome", 2.4), ("Restrictions", 3)],
                history.Select(h => (IReadOnlyList<string>)
                [
                    h.RecordNumber, SummaryText.Of(h.On), SummaryText.Purpose(h.Purpose, h.PurposeOtherText),
                    string.Join(", ", new[] { h.Provider, h.PhysicianName }.Where(t => !string.IsNullOrEmpty(t))), SummaryText.Of(h.Outcome), h.Restrictions ?? "–",
                ]));
        }

        if (content.Attachments is { } attachments)
        {
            Heading(section, SummarySection.Attachments, attachments.Count);
            Table(section, "No document in this period.", [("Document type", 8), ("Record", 5), ("Added", 4)],
                attachments.Select(a => (IReadOnlyList<string>)[a.DocumentType, a.RecordNumber, SummaryText.Of(a.AddedOn)]));
        }

        if (content.Timeline is { } timeline)
        {
            section.AddParagraph("Readiness timeline", StyleNames.Heading1);
            Table(section, "", [("Step", 8), ("State", 5), ("Date", 4)],
                timeline.Select(s => (IReadOnlyList<string>)[SummaryText.Of(s), s.State == "done" ? "Done" : "Not yet", SummaryText.Of(s.On)]));
        }

        if (document.Notes is { } text)
        {
            section.AddParagraph("Notes", StyleNames.Heading1);
            section.AddParagraph(text);
        }

        if (content.Restricted.Count > 0)
        {
            var left = section.AddParagraph(
                $"Left out, for readers with clinical access only: {string.Join(", ", content.Restricted.Select(code => SummaryText.Of(SummaryCodes.Sections[code])))}.");
            left.Format.SpaceBefore = "12pt";
            left.Format.Font.Color = Muted;
        }

        return pdf;
    }

    private static void Footer(Section section, SummaryDocument document)
    {
        var footer = section.Footers.Primary.AddParagraph();
        footer.Format.Font.Size = 7.5;
        footer.Format.Font.Color = Muted;
        footer.Format.Borders.Top = new Border { Color = Line, Width = 0.5 };
        footer.Format.Borders.DistanceFromTop = "3pt";
        footer.Format.TabStops.ClearAll();
        footer.Format.TabStops.AddTabStop(Unit.FromCentimeter(PageWidthCm), TabAlignment.Right);
        footer.AddText(document.Clinical ? $"{document.Number} · Confidential: contains clinical information" : $"{document.Number} · Confidential");
        footer.AddTab();
        footer.AddText("Page ");
        footer.AddPageField();
        footer.AddText(" of ");
        footer.AddNumPagesField();
        footer.AddLineBreak();
        footer.AddText("Made from the crew medical record as it was then. It is not a medical certificate.");
    }

    private static string Outcome(SummaryOutcome outcome) => $"{SummaryText.Of(outcome.Outcome)}, {SummaryText.Of(outcome.ExamDate)} ({outcome.RecordNumber})";

    private static void Heading(Section section, SummarySection of, int? count = null) =>
        section.AddParagraph(count is { } total ? $"{SummaryText.Of(of)} ({total.ToString(CultureInfo.InvariantCulture)})" : SummaryText.Of(of), StyleNames.Heading1);

    private static void Bullets(Section section, IEnumerable<string> lines, string empty)
    {
        var any = false;
        foreach (var line in lines)
        {
            any = true;
            var paragraph = section.AddParagraph($"• {line}");
            paragraph.Format.LeftIndent = "0.4cm";
            paragraph.Format.FirstLineIndent = "-0.4cm";
        }

        if (!any)
        {
            section.AddParagraph(empty);
        }
    }

    private static void Facts(Section section, IReadOnlyList<(string Label, string Value)> facts)
    {
        var table = section.AddTable();
        table.AddColumn(Unit.FromCentimeter(5));
        table.AddColumn(Unit.FromCentimeter(PageWidthCm - 5));
        foreach (var (label, value) in facts)
        {
            var row = table.AddRow();
            row.TopPadding = row.BottomPadding = "1.5pt";
            row.Cells[0].AddParagraph(label).Format.Font.Color = Muted;
            row.Cells[1].AddParagraph(value);
        }
    }

    private static void Certificates(Section section, IReadOnlyList<SummaryCertificate> certificates)
    {
        // Issuer and number are only there at clinical level: without them, their column isn't either.
        var clinical = certificates.Any(c => c.Issuer is not null || c.Number is not null);
        List<(string, double)> columns = clinical
            ? [("Certificate", 5), ("Issuer and number", 4.2), ("Issued", 2.4), ("Expires", 2.4), ("Status", 3)]
            : [("Certificate", 7), ("Issued", 3.2), ("Expires", 3.2), ("Status", 3.6)];
        Table(section, "None.", columns, certificates.Select(c =>
        {
            var status = c switch
            {
                { HasProblem: true } => "Not acceptable",
                { ToBeConfirmed: true, IssuedOn: null } => "To be confirmed",
                _ => SummaryText.Code(c.Status),
            };
            List<string> cells = [c.Required ? $"{c.TypeName} (required)" : c.TypeName, SummaryText.Of(c.IssuedOn), SummaryText.Of(c.ExpiresOn), status];
            if (clinical)
            {
                cells.Insert(1, string.Join(", ", new[] { c.Issuer, c.Number }.Where(t => !string.IsNullOrEmpty(t))));
            }

            return (IReadOnlyList<string>)cells;
        }));
    }

    private static void Table(Section section, string empty, IReadOnlyList<(string Name, double Cm)> columns, IEnumerable<IReadOnlyList<string>> rows)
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
        header.TopPadding = header.BottomPadding = "2.5pt";
        for (var i = 0; i < columns.Count; i++)
        {
            header.Cells[i].AddParagraph(columns[i].Name);
        }

        foreach (var line in lines)
        {
            var row = table.AddRow();
            row.TopPadding = row.BottomPadding = "2.5pt";
            for (var i = 0; i < line.Count; i++)
            {
                row.Cells[i].AddParagraph(line[i]);
            }
        }
    }
}
