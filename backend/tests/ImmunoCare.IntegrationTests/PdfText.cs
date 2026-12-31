using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// The words of a PDF the application made, one line per piece of text: what a reader would find by searching it. Only for
/// our own files. Text is in the Windows alphabet, or glyph numbers with a table back to letters when it needs more.
/// </summary>
internal static partial class PdfText
{
    public static string Of(byte[] file)
    {
        using var stream = new MemoryStream(file);
        using var pdf = PdfReader.Open(stream, PdfDocumentOpenMode.Import);
        var text = new StringBuilder();
        foreach (var page in pdf.Pages)
        {
            var fonts = Fonts(page);
            var content = Encoding.Latin1.GetString(page.Contents.CreateSingleContent().Stream!.UnfilteredValue);
            IReadOnlyDictionary<int, string>? font = null;
            foreach (Match part in Parts().Matches(content))
            {
                if (part.Groups["font"].Success)
                {
                    font = fonts[part.Groups["font"].Value];
                    continue;
                }

                var bytes = part.Groups["hex"].Success ? Convert.FromHexString(part.Groups["hex"].Value) : Literal(part.Groups["text"].Value);
                if (font is null)
                {
                    text.Append(Windows.GetString(bytes));
                }
                else
                {
                    for (var i = 0; i + 1 < bytes.Length; i += 2)
                    {
                        text.Append(font.GetValueOrDefault((bytes[i] << 8) | bytes[i + 1], "?"));
                    }
                }

                text.Append(' ');
            }

            text.Append('\n');
        }

        // Words are drawn one by one, and split after a hyphen.
        return Spaces().Replace(text.ToString(), " ").Replace("- ", "-", StringComparison.Ordinal);
    }

    private static readonly Encoding Windows = CodePagesEncodingProvider.Instance.GetEncoding(1252)!;

    private static byte[] Literal(string text) => Encoding.Latin1.GetBytes(Escapes().Replace(text, escape => escape.Groups[1].Value switch
    {
        "n" => "\n",
        "r" => "\r",
        "t" => "\t",
        { Length: 3 } octal => ((char)Convert.ToInt32(octal, 8)).ToString(),
        var other => other,
    }));

    /// <summary>Each font's glyphs; null for one in the Windows alphabet.</summary>
    private static Dictionary<string, IReadOnlyDictionary<int, string>?> Fonts(PdfPage page)
    {
        var result = new Dictionary<string, IReadOnlyDictionary<int, string>?>(StringComparer.Ordinal);
        var fonts = page.Elements.GetDictionary("/Resources")!.Elements.GetDictionary("/Font")!;
        foreach (var name in fonts.Elements.Keys)
        {
            if (fonts.Elements.GetDictionary(name)!.Elements["/ToUnicode"] is not PdfReference unicode)
            {
                result[name] = null;
                continue;
            }

            var map = ((PdfDictionary)unicode.Value).Stream!.UnfilteredValue;
            var letters = new Dictionary<int, string>();
            foreach (Match range in Ranges().Matches(Encoding.Latin1.GetString(map)))
            {
                var (from, to, letter) = (Hex(range.Groups[1].Value), Hex(range.Groups[2].Value), Hex(range.Groups[3].Value));
                for (var glyph = from; glyph <= to; glyph++)
                {
                    letters[glyph] = char.ConvertFromUtf32(letter + glyph - from);
                }
            }

            result[name] = letters;
        }

        return result;
    }

    private static int Hex(string value) => int.Parse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"(?<font>/F\d+) [-\d.]+ Tf|<(?<hex>[0-9A-Fa-f]+)>|\((?<text>(?:\\.|[^\\)])*)\)", RegexOptions.Singleline)]
    private static partial Regex Parts();

    [GeneratedRegex(@"<([0-9A-Fa-f]{4})>\s*<([0-9A-Fa-f]{4})>\s*<([0-9A-Fa-f]{4})>")]
    private static partial Regex Ranges();

    [GeneratedRegex(@"\\([0-7]{3}|.)", RegexOptions.Singleline)]
    private static partial Regex Escapes();

    [GeneratedRegex(@"[ \r]+")]
    private static partial Regex Spaces();
}
