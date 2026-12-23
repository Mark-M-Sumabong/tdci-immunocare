using System.Text.Json;
using ImmunoCare.Application.Communication;

namespace ImmunoCare.UnitTests.Communication;

/// <summary>The message format (B2): parsed to a tree on the server; nothing becomes HTML, and only safe links survive.</summary>
public sealed class MessageTextTests
{
    private static readonly IReadOnlySet<int> Nobody = new HashSet<int>();

    private static IReadOnlyList<MessageSpan> Spans(string text, IReadOnlySet<int>? eligible = null) =>
        Assert.Single(MessageText.Parse(text, eligible ?? Nobody).Blocks).Spans!;

    private static string Json(MessageDocument document) => JsonSerializer.Serialize(document, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    [Fact]
    public void AScriptTag_IsPlainText()
    {
        var span = Assert.Single(Spans("<script>alert('x')</script>"));

        Assert.Equal(MessageSpan.Plain("<script>alert('x')</script>"), span);
    }

    [Fact]
    public void EventHandlerAttributes_ArePlainText()
    {
        var span = Assert.Single(Spans("<img src=x onerror=\"alert(1)\"> and <a href=\"#\" onclick=\"steal()\">hi</a>"));

        Assert.Equal("text", span.Type);
        Assert.Contains("onerror", span.Text);
        Assert.Null(span.Href);
    }

    [Theory]
    [InlineData("[click](javascript:alert(1))")]
    [InlineData("[click](JavaScript:alert(1))")]
    [InlineData("[click](data:text/html;base64,PHNjcmlwdD4=)")]
    [InlineData("[click](vbscript:msgbox)")]
    [InlineData("[click](//evil.example/x)")]
    [InlineData("[click](file:///etc/passwd)")]
    public void UnsafeLinks_StayPlainText(string text)
    {
        var spans = Spans(text);

        Assert.All(spans, span => Assert.Equal("text", span.Type));
        Assert.DoesNotContain(spans, span => span.Href is not null);
        Assert.Equal(text, string.Concat(spans.Select(span => span.Text)));
    }

    [Theory]
    [InlineData("[portal](https://clinic.example/booking)", "https://clinic.example/booking")]
    [InlineData("[site](http://clinic.example)", "http://clinic.example")]
    [InlineData("[mail](mailto:desk@clinic.example)", "mailto:desk@clinic.example")]
    public void SafeLinks_AreLinks(string text, string href)
    {
        var span = Assert.Single(Spans(text));

        Assert.Equal(("link", href), (span.Type, span.Href));
    }

    [Fact]
    public void BoldAndItalic_Nest()
    {
        var spans = Spans("**bold *and italic***, then *italic **and bold***");

        Assert.Equal("bold", spans[0].Type);
        var bold = spans[0].Children!;
        Assert.Equal(["text", "italic"], bold.Select(s => s.Type));
        Assert.Equal("bold ", bold[0].Text);
        Assert.Equal(MessageSpan.Plain("and italic"), Assert.Single(bold[1].Children!));
        Assert.Equal(MessageSpan.Plain(", then "), spans[1]);
        Assert.Equal("italic", spans[2].Type);
        Assert.Equal("bold", spans[2].Children![1].Type);
    }

    [Fact]
    public void FormattingInsideFormatting_DoesntRecurseWithoutLimit()
    {
        // Bold can't hold bold, nor italic italic: the inner markers are text.
        var spans = Spans("**a **b** c**");

        Assert.Equal("bold", spans[0].Type);
        Assert.DoesNotContain(spans[0].Children!, child => child.Type == "bold");
    }

    [Fact]
    public void UnclosedMarkers_AreText()
    {
        Assert.Equal([MessageSpan.Plain("**not bold and *not italic")], Spans("**not bold and *not italic"));
    }

    [Fact]
    public void Lists_AndParagraphs_AreBlocks()
    {
        var document = MessageText.Parse("Please bring:\n- passport\n- **two** photos\n\nThanks", Nobody);

        Assert.Equal(["paragraph", "list", "paragraph"], document.Blocks.Select(b => b.Type));
        Assert.Equal(2, document.Blocks[1].Items!.Count);
        Assert.Equal("bold", document.Blocks[1].Items![1][0].Type);
    }

    [Fact]
    public void LineBreaksInAParagraph_AreBreaks()
    {
        Assert.Equal([MessageSpan.Plain("one"), MessageSpan.Break, MessageSpan.Plain("two")], Spans("one\r\ntwo"));
    }

    [Fact]
    public void Mentions_OnlyForEligibleUsers()
    {
        var spans = Spans("@[Ana Reyes](user:12) and @[Ben Cruz](user:13)", new HashSet<int> { 12 });

        Assert.Equal(new MessageSpan("mention", Text: "Ana Reyes", UserId: 12), spans[0]);
        Assert.Equal(MessageSpan.Plain(" and @Ben Cruz"), spans[1]);
        Assert.Equal([12, 13], MessageText.MentionedUserIds("@[Ana Reyes](user:12) and @[Ben Cruz](user:13) @[Ana](user:12)"));
    }

    [Fact]
    public void TheTree_KeepsMarkupAsText_AndHasOnlyKnownSpanTypes()
    {
        var document = MessageText.Parse("<b>x</b> **y** [z](https://a.example)", Nobody);
        var spans = Assert.Single(document.Blocks).Spans!;

        Assert.Equal(MessageSpan.Plain("<b>x</b> "), spans[0]);
        Assert.Equal(["text", "bold", "text", "link"], spans.Select(s => s.Type));
        Assert.Contains("\"type\":\"bold\"", Json(document));
    }

    [Fact]
    public void Normalize_TrimsAndRefusesBlank()
    {
        Assert.Null(MessageText.Normalize("  \r\n  "));
        Assert.Equal("a\nb", MessageText.Normalize("  a\r\nb  "));
    }

    [Fact]
    public void PlainText_DropsTheFormatting()
    {
        Assert.Equal("Hi @Ana, see portal\n- one", MessageText.PlainText(MessageText.Parse("Hi @[Ana](user:1), see [portal](https://a.example)\n- one", new HashSet<int> { 1 })));
    }
}
