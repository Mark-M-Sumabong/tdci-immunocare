using System.Reflection;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>The medical summary's PDF, and the library that makes it (crew-medical-records.md, E5).</summary>
public sealed class SummaryPdfTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly DateOnly Day = new(2031, 6, 16);

    private static readonly SummaryContent Status = new(
        1, Day, "full", Day.AddYears(-1), Day, ["personal-info", "certificates", "fit-to-work", "immunizations", "compliance-notes", "insights"],
        ["medical-history", "examinations", "attachments"], new SummaryCrew(8, "CRW-00815", "Peña, Åsa"),
        new SummaryPersonal("Oiler", "MV Test", "onboard"),
        new SummaryFitness("fit-with-restrictions", "ready-with-restrictions", "restrictions", Day.AddDays(200)),
        [new SummaryCertificate("MEDICAL_CERTIFICATE", "Medical Certificate", "valid", Day.AddDays(-10), Day.AddDays(200), true, true, false)],
        [],
        new SummaryCompliance("compliant", 1, 1, Day.AddDays(200)),
        new SummaryNextDue(new SummaryDue(Day.AddDays(200), 200), null, []),
        [new SummaryInsight("all-certificates-valid", "ok", new Dictionary<string, string> { ["count"] = "1", ["total"] = "1" })],
        [new SummaryStep("exam-done", "done"), new SummaryStep("ready", "done")]);

    private static readonly SummaryContent Clinical = Status with
    {
        Restricted = [],
        Certificates = [Status.Certificates![0] with { Issuer = "Secret Issuer", Number = "SECRET-9" }],
        Compliance = Status.Compliance! with { Restrictions = "Secret restriction" },
        Medical = new SummaryMedical(
            new SummaryOutcome("CMR-2031-000001", Day.AddDays(-9), FitnessOutcome.FitWithRestrictions),
            new SummaryOutcome("CMR-2031-000001", Day.AddDays(-9), FitnessOutcome.FitWithRestrictions),
            [new SummaryAssessment("Audiometry", ProcedureKind.Diagnostic, "Borderline", ResultStatus.Flagged)], "Secret restriction", "fit-with-restrictions"),
        Examinations = [new SummaryExam("CMR-2031-000001", RecordPurpose.Peme, null, Day.AddDays(-9), "Secret Clinic", FitnessOutcome.FitWithRestrictions, [])],
        History = [.. Enumerable.Range(1, 60).Select(i => new SummaryHistoryEntry(
            $"CMR-2031-{i:D6}", RecordEntryKind.MedicalRecord, RecordPurpose.Peme, null, Day, "Secret Clinic", "Dr. Secret", FitnessOutcome.FitToWork, null))],
        Attachments = [new SummaryAttachment("Laboratory Report", "CMR-2031-000001", Day.AddDays(-9))],
    };

    private string Text(SummaryContent content, bool clinical, string? notes = null) => PdfText.Of(
        factory.Services.GetRequiredService<ISummaryPdfWriter>().Write(new SummaryDocument(
            "Demo Maritime", "MSU-2031-000001", "ABCDEFGH12345678", new DateTimeOffset(2031, 6, 16, 9, 30, 0, TimeSpan.FromHours(8)), "Omar Officer", notes, clinical, content)));

    [Fact]
    public void TheStatusLevelFile_SaysWhatItsContentSays_AndNothingClinical()
    {
        var text = Text(Status, clinical: false);

        foreach (var words in new[]
        {
            "Full Medical Summary", "MSU-2031-000001", "ABCD-EFGH-1234-5678", "Peña, Åsa (CRW-00815)", "16 Jun 2031, 09:30 by Omar Officer", "Ready with Restrictions",
            "Medical Certificate (required)", "2 Jan 2032 (200 days left)", "All certificates are valid (1).", "No action is required.",
            "clinical access only: Medical History, PEME / Exams, Attachments", "It is not a medical certificate.", "Page 1 of",
        })
        {
            Assert.Contains(words, text, StringComparison.Ordinal);
        }

        foreach (var words in new[] { "Issuer", "Medical result", "Key assessments", "recommendation", "contains clinical" })
        {
            Assert.DoesNotContain(words, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheClinicalFile_HasItsParts_OnAsManyPagesAsItNeeds()
    {
        var text = Text(Clinical, clinical: true, "Seen with the master.");

        foreach (var words in new[]
        {
            "Secret Issuer, SECRET-9", "Secret restriction", "Audiometry: Borderline (flagged)", "Fit for work within the restrictions above.", "Laboratory Report",
            "CMR-2031-000060", "Secret Clinic, Dr. Secret", "Medical History (60)", "Seen with the master.", "Confidential: contains clinical information", "Page 3 of 3",
        })
        {
            Assert.Contains(words, text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void SeveralAtOnce_AreEachWhole()
    {
        var texts = Enumerable.Range(0, 8).AsParallel().Select(i => Text(i % 2 == 0 ? Status : Clinical, i % 2 != 0)).ToList();

        Assert.Equal(4, texts.Count(t => t.Contains("Secret restriction", StringComparison.Ordinal)));
        Assert.All(texts, t => Assert.Contains("Full Medical Summary", t, StringComparison.Ordinal));
    }

    /// <summary>
    /// 6.2.4 is the last version under the MIT licence. Later ones are AGPL-3.0 or commercial, so an update isn't a routine
    /// one: read E5 and ask before changing this.
    /// </summary>
    [Fact]
    public void ThePdfLibrary_StaysAtItsLastMitVersion()
    {
        foreach (var assembly in new[] { typeof(PdfSharp.Pdf.PdfDocument).Assembly, typeof(MigraDoc.DocumentObjectModel.Document).Assembly, typeof(MigraDoc.Rendering.PdfDocumentRenderer).Assembly })
        {
            Assert.StartsWith("6.2.4", assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheFont_ComesWithItsLicence()
    {
        var names = Assembly.Load("ImmunoCare.Infrastructure").GetManifestResourceNames();
        Assert.Contains("NotoSans-Regular.ttf", names);
        Assert.Contains("NotoSans-OFL.txt", names);
    }
}
