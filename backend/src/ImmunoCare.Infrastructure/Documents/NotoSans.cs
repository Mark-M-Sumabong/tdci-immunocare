using System.Reflection;
using PdfSharp.Fonts;

namespace ImmunoCare.Infrastructure.Documents;

/// <summary>
/// The one font of every PDF (crew-medical-records.md, E5). It is in the program, because the server image has no fonts, so
/// a PDF looks the same wherever it is made. Bold and italic are drawn from it.
/// </summary>
internal sealed class NotoSans : IFontResolver
{
    public const string Family = "Noto Sans";

    private const string Resource = "NotoSans-Regular.ttf";
    private static readonly Lazy<byte[]> File = new(Read);
    private static readonly Lock Setup = new();

    /// <summary>PDFsharp has one font resolver per process.</summary>
    public static void Use()
    {
        lock (Setup)
        {
            if (GlobalFontSettings.FontResolver is not NotoSans)
            {
                GlobalFontSettings.FontResolver = new NotoSans();
            }
        }
    }

    public FontResolverInfo ResolveTypeface(string familyName, bool isBold, bool isItalic) => new(Resource, isBold, isItalic);

    public byte[] GetFont(string faceName) => File.Value;

    private static byte[] Read()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(Resource)
            ?? throw new InvalidOperationException($"{Resource} isn't in the program.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
