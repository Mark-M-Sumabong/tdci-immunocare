using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>The file types Step 4 accepts.</summary>
public enum AttachmentFileKind
{
    Pdf,
    Jpeg,
    Png,
}

/// <summary>What <see cref="AttachmentFileInspector"/> found in a file.</summary>
/// <param name="Kind">The type its content starts with; null when it is none of the accepted types.</param>
/// <param name="Corrupt">An accepted type, but cut short, malformed or (PDF) password-protected.</param>
/// <param name="Length">The bytes read.</param>
/// <param name="Sha256">Lower-case hexadecimal SHA-256 of the content.</param>
public sealed record InspectedFile(AttachmentFileKind? Kind, bool Corrupt, long Length, string Sha256)
{
    public string? ContentType => Kind is { } kind ? AttachmentFileTypes.ContentType(kind) : null;
}

/// <summary>Content types and extensions of the accepted file types.</summary>
public static class AttachmentFileTypes
{
    public static string ContentType(AttachmentFileKind kind) => kind switch
    {
        AttachmentFileKind.Pdf => "application/pdf",
        AttachmentFileKind.Jpeg => "image/jpeg",
        _ => "image/png",
    };

    public static string Extension(AttachmentFileKind kind) => kind switch
    {
        AttachmentFileKind.Pdf => ".pdf",
        AttachmentFileKind.Jpeg => ".jpg",
        _ => ".png",
    };
}

/// <summary>
/// Decides a file's type from its first bytes (magic bytes), never from its name or the browser's content type, and
/// checks that it isn't cut short (section 13.3). Images aren't decoded (that would need a new package).
/// </summary>
public static class AttachmentFileInspector
{
    /// <summary>How far into the file the PDF header may start, and how much of its end is searched for the trailer.</summary>
    private const int Window = 1024;

    private static readonly byte[] PdfHeader = "%PDF-"u8.ToArray();
    private static readonly byte[] PdfEnd = "%%EOF"u8.ToArray();
    private static readonly byte[] PdfEncrypt = "/Encrypt"u8.ToArray();
    private static readonly byte[] JpegStart = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] JpegEnd = [0xFF, 0xD9];
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly byte[] PngHeaderChunk = "IHDR"u8.ToArray();
    private static readonly byte[] PngEndChunk = "IEND"u8.ToArray();

    /// <summary>
    /// Reads <paramref name="content"/> once from the start (it must be seekable) and leaves it at position 0.
    /// </summary>
    public static async Task<InspectedFile> InspectAsync(Stream content, CancellationToken cancellationToken)
    {
        if (!content.CanSeek || !content.CanRead)
        {
            throw new ArgumentException("The upload must be a readable, seekable stream.", nameof(content));
        }

        content.Position = 0;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        var head = new List<byte>(Window);
        var tail = new byte[Window];
        var tailLength = 0;
        var carry = Array.Empty<byte>();
        var encrypted = false;
        long length = 0;

        int read;
        while ((read = await content.ReadAsync(buffer, cancellationToken)) > 0)
        {
            var chunk = buffer.AsSpan(0, read);
            hash.AppendData(chunk);
            length += read;

            if (head.Count < Window)
            {
                head.AddRange(chunk[..Math.Min(read, Window - head.Count)].ToArray());
            }

            // "/Encrypt" may straddle two reads: search the end of the previous read joined to this one.
            if (!encrypted)
            {
                var joined = new byte[carry.Length + read];
                carry.CopyTo(joined, 0);
                chunk.CopyTo(joined.AsSpan(carry.Length));
                encrypted = joined.AsSpan().IndexOf(PdfEncrypt) >= 0;
                carry = joined[Math.Max(0, joined.Length - (PdfEncrypt.Length - 1))..];
            }

            KeepTail(tail, ref tailLength, chunk);
        }

        content.Position = 0;
        var headBytes = head.ToArray().AsSpan();
        var tailBytes = tail.AsSpan(0, tailLength);
        var digest = Convert.ToHexStringLower(hash.GetHashAndReset());

        if (headBytes.IndexOf(PdfHeader) >= 0)
        {
            return new InspectedFile(AttachmentFileKind.Pdf, encrypted || tailBytes.IndexOf(PdfEnd) < 0, length, digest);
        }

        if (headBytes.StartsWith(JpegStart))
        {
            return new InspectedFile(AttachmentFileKind.Jpeg, length < 4 || tailBytes.IndexOf(JpegEnd) < 0, length, digest);
        }

        if (headBytes.StartsWith(PngSignature))
        {
            var hasHeader = headBytes.Length >= 16 && headBytes[12..16].SequenceEqual(PngHeaderChunk);
            return new InspectedFile(AttachmentFileKind.Png, !hasHeader || tailBytes.IndexOf(PngEndChunk) < 0, length, digest);
        }

        return new InspectedFile(null, false, length, digest);
    }

    /// <summary>Keeps the last <see cref="Window"/> bytes read so far.</summary>
    private static void KeepTail(byte[] tail, ref int tailLength, ReadOnlySpan<byte> chunk)
    {
        if (chunk.Length >= tail.Length)
        {
            chunk[^tail.Length..].CopyTo(tail);
            tailLength = tail.Length;
            return;
        }

        var keep = Math.Min(tailLength, tail.Length - chunk.Length);
        Array.Copy(tail, tailLength - keep, tail, 0, keep);
        chunk.CopyTo(tail.AsSpan(keep));
        tailLength = keep + chunk.Length;
    }
}

/// <summary>
/// Cleans an uploaded file's name for storing and showing (section 13.3): only the last path segment, NFC, no control,
/// formatting (e.g. right-to-left override) or reserved characters, no leading or trailing dots and spaces, no
/// Windows device names, at most 120 characters before the extension, and the extension of the detected type.
/// </summary>
public static class AttachmentFileName
{
    public const int MaxBaseLength = 120;
    public const string Fallback = "document";

    private static readonly HashSet<string> DeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string Clean(string? name, AttachmentFileKind kind)
    {
        var text = (name ?? string.Empty).Normalize(NormalizationForm.FormC);
        var lastSeparator = text.LastIndexOfAny(['/', '\\']);
        if (lastSeparator >= 0)
        {
            text = text[(lastSeparator + 1)..];
        }

        var kept = new StringBuilder(text.Length);
        var lastWasSpace = false;
        foreach (var c in text)
        {
            // Whitespace of any kind (tab, newline, line separator) becomes one space; other control and invisible
            // format characters (e.g. a right-to-left override) are dropped.
            var isSpace = char.IsWhiteSpace(c);
            if (!isSpace && (char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format
                || "<>:\"/\\|?*".Contains(c, StringComparison.Ordinal)))
            {
                continue;
            }

            if (isSpace && lastWasSpace)
            {
                continue;
            }

            kept.Append(isSpace ? ' ' : c);
            lastWasSpace = isSpace;
        }

        var cleaned = kept.ToString();
        var dot = cleaned.LastIndexOf('.');
        if (dot > 0)
        {
            cleaned = cleaned[..dot];
        }

        cleaned = TrimEdges(cleaned);
        cleaned = TrimEdges(Truncate(cleaned, MaxBaseLength));
        if (cleaned.Length == 0)
        {
            cleaned = Fallback;
        }
        else if (DeviceNames.Contains(cleaned.Split('.')[0]))
        {
            cleaned = "_" + cleaned;
        }

        return cleaned + AttachmentFileTypes.Extension(kind);
    }

    private static string TrimEdges(string text) => text.Trim(' ', '.');

    /// <summary>At most <paramref name="max"/> UTF-16 units, without splitting a character made of several.</summary>
    private static string Truncate(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        var result = new StringBuilder(max);
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext())
        {
            var element = elements.GetTextElement();
            if (result.Length + element.Length > max)
            {
                break;
            }

            result.Append(element);
        }

        return result.ToString();
    }
}
