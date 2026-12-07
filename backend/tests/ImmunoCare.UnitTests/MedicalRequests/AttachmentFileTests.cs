using System.Security.Cryptography;
using System.Text;
using ImmunoCare.Application.MedicalRequests;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>Step 4's upload checks: the type from magic bytes, damaged and encrypted files, and file name cleaning.</summary>
public sealed class AttachmentFileTests
{
    internal static byte[] Pdf(string body = "1 0 obj << /Type /Catalog >> endobj", int padding = 0) =>
        Encoding.ASCII.GetBytes($"%PDF-1.7\n{body}\n{new string(' ', padding)}trailer << /Root 1 0 R >>\n%%EOF\n");

    internal static byte[] Jpeg(int padding = 16) => [0xFF, 0xD8, 0xFF, 0xE0, .. new byte[padding], 0xFF, 0xD9];

    internal static byte[] Png() =>
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13, .. "IHDR"u8.ToArray(), .. new byte[17], 0, 0, 0, 0, .. "IEND"u8.ToArray(), 0xAE, 0x42, 0x60, 0x82];

    /// <summary>The start of a Windows program ("MZ"), as a renamed .exe would be.</summary>
    internal static byte[] Exe() => [0x4D, 0x5A, 0x90, 0x00, 0x03, 0x00, 0x00, 0x00, .. new byte[200]];

    private static Task<InspectedFile> Inspect(byte[] bytes) => AttachmentFileInspector.InspectAsync(new MemoryStream(bytes), CancellationToken.None);

    [Fact]
    public async Task A_pdf_is_detected_with_its_length_and_hash()
    {
        var bytes = Pdf();
        var file = await Inspect(bytes);
        Assert.Equal(AttachmentFileKind.Pdf, file.Kind);
        Assert.False(file.Corrupt);
        Assert.Equal(bytes.Length, file.Length);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), file.Sha256);
        Assert.Equal("application/pdf", file.ContentType);
    }

    [Fact]
    public async Task A_pdf_header_after_a_little_leading_junk_is_still_a_pdf()
    {
        var file = await Inspect([.. "\r\n\r\n"u8.ToArray(), .. Pdf()]);
        Assert.Equal(AttachmentFileKind.Pdf, file.Kind);
        Assert.False(file.Corrupt);
    }

    [Fact]
    public async Task A_large_pdf_keeps_its_trailer_across_reads()
    {
        var file = await Inspect(Pdf(padding: 300_000));
        Assert.Equal(AttachmentFileKind.Pdf, file.Kind);
        Assert.False(file.Corrupt);
    }

    [Fact]
    public async Task A_pdf_cut_short_is_corrupt()
    {
        var bytes = Pdf();
        var file = await Inspect(bytes[..(bytes.Length - 8)]);
        Assert.Equal(AttachmentFileKind.Pdf, file.Kind);
        Assert.True(file.Corrupt);
    }

    [Fact]
    public async Task A_password_protected_pdf_is_corrupt()
    {
        var file = await Inspect(Pdf("trailer << /Encrypt 5 0 R >>"));
        Assert.True(file.Corrupt);
    }

    [Fact]
    public async Task An_encrypt_entry_split_across_two_reads_is_still_found()
    {
        // The inspector reads 81,920 bytes at a time: put "/Encrypt" across that boundary.
        var prefix = "%PDF-1.7\n"u8.ToArray();
        var filler = new byte[81_920 - prefix.Length - 4];
        Array.Fill(filler, (byte)' ');
        var file = await Inspect([.. prefix, .. filler, .. "/Encrypt 5 0 R\n%%EOF\n"u8.ToArray()]);
        Assert.True(file.Corrupt);
    }

    [Fact]
    public async Task A_jpeg_is_detected_and_one_cut_short_is_corrupt()
    {
        var whole = await Inspect(Jpeg());
        Assert.Equal(AttachmentFileKind.Jpeg, whole.Kind);
        Assert.False(whole.Corrupt);
        Assert.Equal("image/jpeg", whole.ContentType);

        var cut = await Inspect(Jpeg()[..^2]);
        Assert.Equal(AttachmentFileKind.Jpeg, cut.Kind);
        Assert.True(cut.Corrupt);
    }

    [Fact]
    public async Task A_png_is_detected_and_one_without_its_header_or_end_is_corrupt()
    {
        var whole = await Inspect(Png());
        Assert.Equal(AttachmentFileKind.Png, whole.Kind);
        Assert.False(whole.Corrupt);

        var noHeader = Png();
        noHeader[12] = (byte)'X';
        Assert.True((await Inspect(noHeader)).Corrupt);

        Assert.True((await Inspect(Png()[..^8])).Corrupt);
    }

    [Fact]
    public async Task A_program_renamed_to_pdf_is_not_an_accepted_type()
    {
        var file = await Inspect(Exe());
        Assert.Null(file.Kind);
        Assert.Null(file.ContentType);
    }

    [Theory]
    [InlineData("plain text that says %PDF- later on")]
    [InlineData("GIF89a")]
    [InlineData("<html><body>hello</body></html>")]
    public async Task Other_content_is_not_an_accepted_type(string text)
    {
        // "%PDF-" is searched in the first 1 KB, so text containing it counts as a PDF header: only the GIF and HTML
        // are refused here; the first case must then be judged corrupt (no trailer).
        var file = await Inspect(Encoding.ASCII.GetBytes(text));
        Assert.True(file.Kind is null || file.Corrupt);
    }

    [Fact]
    public async Task The_stream_is_left_at_the_start()
    {
        var stream = new MemoryStream(Pdf());
        stream.Position = 5;
        await AttachmentFileInspector.InspectAsync(stream, CancellationToken.None);
        Assert.Equal(0, stream.Position);
    }

    [Fact]
    public async Task A_stream_that_cannot_seek_is_refused()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => AttachmentFileInspector.InspectAsync(new ForwardOnlyStream(Pdf()), CancellationToken.None));
    }

    [Theory]
    [InlineData("Crew Information Sheet.pdf", AttachmentFileKind.Pdf, "Crew Information Sheet.pdf")]
    [InlineData("../../etc/passwd.pdf", AttachmentFileKind.Pdf, "passwd.pdf")]
    [InlineData(@"C:\Users\crew\Desktop\passport.jpg", AttachmentFileKind.Jpeg, "passport.jpg")]
    [InlineData("..\\..\\boot.ini", AttachmentFileKind.Pdf, "boot.pdf")]
    [InlineData("photo.jpeg", AttachmentFileKind.Png, "photo.png")]
    [InlineData("scan.final.v2.pdf", AttachmentFileKind.Pdf, "scan.final.v2.pdf")]
    [InlineData("re<port>:\"x|y?z*.pdf", AttachmentFileKind.Pdf, "reportxyz.pdf")]
    [InlineData("  ...hidden  .pdf", AttachmentFileKind.Pdf, "hidden.pdf")]
    [InlineData("a   b\t\tc.pdf", AttachmentFileKind.Pdf, "a b c.pdf")]
    [InlineData("CON.pdf", AttachmentFileKind.Pdf, "_CON.pdf")]
    [InlineData("nul.backup.pdf", AttachmentFileKind.Pdf, "_nul.backup.pdf")]
    [InlineData("", AttachmentFileKind.Pdf, "document.pdf")]
    [InlineData(null, AttachmentFileKind.Jpeg, "document.jpg")]
    [InlineData("....", AttachmentFileKind.Pdf, "document.pdf")]
    [InlineData("ID card ñ José.png", AttachmentFileKind.Png, "ID card ñ José.png")]
    public void File_names_are_cleaned(string? name, AttachmentFileKind kind, string expected) =>
        Assert.Equal(expected, AttachmentFileName.Clean(name, kind));

    [Fact]
    public void A_right_to_left_override_cannot_disguise_the_extension()
    {
        // "invoice‮fdp.exe" shows as "invoiceexe.pdf" in some viewers.
        Assert.Equal("invoicefdp.pdf", AttachmentFileName.Clean("invoice\u202Efdp.exe", AttachmentFileKind.Pdf));
    }

    [Fact]
    public void Control_characters_are_removed()
    {
        Assert.Equal("ab.pdf", AttachmentFileName.Clean("a\u0000\u001Fb\u007F.pdf", AttachmentFileKind.Pdf));
    }

    [Fact]
    public void Names_are_normalised_to_composed_characters()
    {
        var decomposed = "Jose\u0301.pdf";
        Assert.Equal("Jos\u00E9.pdf", AttachmentFileName.Clean(decomposed, AttachmentFileKind.Pdf));
    }

    [Fact]
    public void Very_long_names_are_cut_to_120_characters_before_the_extension()
    {
        var cleaned = AttachmentFileName.Clean(new string('a', 500) + ".pdf", AttachmentFileKind.Pdf);
        Assert.Equal(new string('a', AttachmentFileName.MaxBaseLength) + ".pdf", cleaned);
        Assert.True(cleaned.Length <= Domain.Medical.MedicalRequestAttachment.OriginalFileNameMaxLength);
    }

    [Fact]
    public void Cutting_never_splits_a_character_made_of_two_code_units()
    {
        // 119 letters, then an emoji (two UTF-16 units) that would end at 121: it is left out whole.
        var cleaned = AttachmentFileName.Clean(new string('a', 119) + "😀" + "tail.pdf", AttachmentFileKind.Pdf);
        Assert.Equal(new string('a', 119) + ".pdf", cleaned);
    }

    /// <summary>A stream that can only be read forward, like a network body.</summary>
    private sealed class ForwardOnlyStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override bool CanSeek => false;
    }
}
