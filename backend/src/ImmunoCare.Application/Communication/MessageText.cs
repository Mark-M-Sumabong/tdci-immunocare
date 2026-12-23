using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ImmunoCare.Application.Communication;

// The message format (medical-request-audit-communication.md, B2): **bold**, *italic*, lines starting with "- " (a
// bulleted list), [text](https://…) and @[Name](user:42). The server parses the source text into this small tree and the
// browser builds React elements from it: no HTML is ever produced, stored or rendered, so "<script>" is just text.

/// <summary>A span of text: plain, bold or italic (with children), a link, or a mention.</summary>
/// <param name="Type"><c>text</c>, <c>bold</c>, <c>italic</c>, <c>link</c>, <c>mention</c> or <c>break</c> (a line break).</param>
/// <param name="Text">The text of <c>text</c>, <c>link</c> and <c>mention</c> spans.</param>
/// <param name="Children">The content of <c>bold</c> and <c>italic</c>.</param>
/// <param name="Href">A link's address: only https, http and mailto.</param>
/// <param name="UserId">A mention's user, already checked to be eligible.</param>
public sealed record MessageSpan(
    string Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Text = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<MessageSpan>? Children = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Href = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? UserId = null)
{
    public static MessageSpan Plain(string text) => new("text", Text: text);

    public static readonly MessageSpan Break = new("break");
}

/// <summary>A paragraph (its spans) or a bulleted list (one span list per item).</summary>
public sealed record MessageBlock(
    string Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<MessageSpan>? Spans = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<IReadOnlyList<MessageSpan>>? Items = null);

/// <summary>A parsed message: what the API returns in place of the source text.</summary>
public sealed record MessageDocument(IReadOnlyList<MessageBlock> Blocks)
{
    public static readonly MessageDocument Empty = new([]);
}

/// <summary>The message format's parser and limits (B2). Pure: no I/O, no HTML.</summary>
public static partial class MessageText
{
    private const string ListMarker = "- ";

    // Bold may hold italic and the reverse, one level deep each: enough for "**bold *and italic***", and it keeps
    // pathological input from recursing far.
    private const int MaxDepth = 2;

    private static readonly string[] AllowedSchemes = ["https", "http", "mailto"];

    /// <summary>The source text, trimmed, with line endings made "\n"; null when it has nothing but white space.</summary>
    public static string? Normalize(string? text)
    {
        var normalized = text?.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    /// <summary>The user ids written as mentions, in order, without repeats (before eligibility is checked).</summary>
    public static IReadOnlyList<int> MentionedUserIds(string text) =>
        MentionPattern().Matches(text)
            .Select(match => int.TryParse(match.Groups["id"].ValueSpan, out var id) ? id : 0)
            .Where(id => id > 0)
            .Distinct()
            .ToList();

    /// <summary>
    /// Parses the source text. A mention of a user not in <paramref name="eligibleMentions"/> becomes the plain text
    /// "@Name"; a link with any scheme but https, http or mailto becomes its plain source text.
    /// </summary>
    public static MessageDocument Parse(string text, IReadOnlySet<int> eligibleMentions)
    {
        var blocks = new List<MessageBlock>();
        var paragraph = new List<string>();
        var list = new List<string>();

        void FlushParagraph()
        {
            if (paragraph.Count > 0)
            {
                var spans = new List<MessageSpan>();
                for (var i = 0; i < paragraph.Count; i++)
                {
                    if (i > 0)
                    {
                        spans.Add(MessageSpan.Break);
                    }

                    spans.AddRange(Inline(paragraph[i], eligibleMentions, depth: 0, inBold: false, inItalic: false));
                }

                blocks.Add(new MessageBlock("paragraph", Spans: spans));
                paragraph.Clear();
            }
        }

        void FlushList()
        {
            if (list.Count > 0)
            {
                blocks.Add(new MessageBlock("list", Items: list.Select(item => (IReadOnlyList<MessageSpan>)Inline(item, eligibleMentions, 0, false, false)).ToList()));
                list.Clear();
            }
        }

        foreach (var raw in (Normalize(text) ?? string.Empty).Split('\n'))
        {
            var line = raw.TrimEnd();
            if (line.Length == 0)
            {
                FlushParagraph();
                FlushList();
            }
            else if (line.StartsWith(ListMarker, StringComparison.Ordinal))
            {
                FlushParagraph();
                list.Add(line[ListMarker.Length..].Trim());
            }
            else
            {
                FlushList();
                paragraph.Add(line);
            }
        }

        FlushParagraph();
        FlushList();
        return new MessageDocument(blocks);
    }

    /// <summary>The text without formatting, for a notification's preview or a search (never logged).</summary>
    public static string PlainText(MessageDocument document)
    {
        var text = new StringBuilder();
        foreach (var block in document.Blocks)
        {
            if (text.Length > 0)
            {
                text.Append('\n');
            }

            if (block.Spans is { } spans)
            {
                AppendPlain(text, spans);
            }

            foreach (var item in block.Items ?? [])
            {
                text.Append("- ");
                AppendPlain(text, item);
                text.Append('\n');
            }
        }

        return text.ToString().TrimEnd();
    }

    private static void AppendPlain(StringBuilder text, IEnumerable<MessageSpan> spans)
    {
        foreach (var span in spans)
        {
            if (span.Type == "break")
            {
                text.Append('\n');
            }
            else if (span.Children is { } children)
            {
                AppendPlain(text, children);
            }
            else
            {
                text.Append(span.Type == "mention" ? "@" + span.Text : span.Text);
            }
        }
    }

    private static List<MessageSpan> Inline(string line, IReadOnlySet<int> eligible, int depth, bool inBold, bool inItalic)
    {
        var spans = new List<MessageSpan>();
        var plain = new StringBuilder();

        void FlushPlain()
        {
            if (plain.Length > 0)
            {
                // Adjacent plain text is one span, so "<script>" stays one piece of text.
                spans.Add(MessageSpan.Plain(plain.ToString()));
                plain.Clear();
            }
        }

        var i = 0;
        while (i < line.Length)
        {
            var rest = line.AsSpan(i);

            // @[Name](user:42)
            if (rest.StartsWith("@[") && MentionPattern().Match(line, i) is { Success: true, Index: var at } mention && at == i)
            {
                var name = mention.Groups["name"].Value;
                if (int.TryParse(mention.Groups["id"].ValueSpan, out var userId) && eligible.Contains(userId))
                {
                    FlushPlain();
                    spans.Add(new MessageSpan("mention", Text: name, UserId: userId));
                }
                else
                {
                    plain.Append('@').Append(name);
                }

                i += mention.Length;
                continue;
            }

            // [text](href)
            if (rest[0] == '[' && LinkPattern().Match(line, i) is { Success: true, Index: var linkAt } link && linkAt == i)
            {
                var href = link.Groups["href"].Value;
                if (IsAllowedHref(href))
                {
                    FlushPlain();
                    spans.Add(new MessageSpan("link", Text: link.Groups["text"].Value, Href: href));
                }
                else
                {
                    plain.Append(link.Value);
                }

                i += link.Length;
                continue;
            }

            // **bold**
            if (rest.StartsWith("**"))
            {
                var close = inBold || depth >= MaxDepth ? -1 : ClosingDouble(line, i + 2);
                if (close > i + 2)
                {
                    FlushPlain();
                    spans.Add(new MessageSpan("bold", Children: Inline(line[(i + 2)..close], eligible, depth + 1, inBold: true, inItalic)));
                    i = close + 2;
                    continue;
                }

                // An unmatched "**" is text, both stars: it never opens an italic.
                plain.Append("**");
                i += 2;
                continue;
            }

            // *italic* (a single star, not the start of "**")
            if (!inItalic && depth < MaxDepth && rest[0] == '*' && !rest.StartsWith("**"))
            {
                var close = ClosingStar(line, i + 1);
                if (close > i + 1)
                {
                    FlushPlain();
                    spans.Add(new MessageSpan("italic", Children: Inline(line[(i + 1)..close], eligible, depth + 1, inBold, inItalic: true)));
                    i = close + 1;
                    continue;
                }
            }

            plain.Append(line[i]);
            i++;
        }

        FlushPlain();
        return spans;
    }

    /// <summary>
    /// The next "**" after <paramref name="from"/>; in a run of three or more stars, the last two ("**bold *italic***"
    /// closes the italic first). -1 if none.
    /// </summary>
    private static int ClosingDouble(string line, int from)
    {
        var close = line.IndexOf("**", from, StringComparison.Ordinal);
        while (close >= 0 && close + 2 < line.Length && line[close + 2] == '*')
        {
            close++;
        }

        return close;
    }

    /// <summary>The next single '*' after <paramref name="from"/> (skipping "**" pairs, which belong to bold); -1 if none.</summary>
    private static int ClosingStar(string line, int from)
    {
        for (var j = from; j < line.Length; j++)
        {
            if (line[j] != '*')
            {
                continue;
            }

            if (j + 1 < line.Length && line[j + 1] == '*')
            {
                // "***" at the end of "*a **b***": the last star closes the italic.
                if (j + 2 < line.Length && line[j + 2] == '*')
                {
                    return j + 2;
                }

                j++;
                continue;
            }

            return j;
        }

        return -1;
    }

    /// <summary>Only https, http and mailto addresses, with no white space or control characters.</summary>
    public static bool IsAllowedHref(string href)
    {
        if (href.Length == 0 || href.Any(c => char.IsWhiteSpace(c) || char.IsControl(c)))
        {
            return false;
        }

        if (!Uri.TryCreate(href, UriKind.Absolute, out var uri))
        {
            return false;
        }

        return AllowedSchemes.Contains(uri.Scheme, StringComparer.OrdinalIgnoreCase)
            && (uri.Scheme == Uri.UriSchemeMailto || !string.IsNullOrEmpty(uri.Host));
    }

    [GeneratedRegex(@"@\[(?<name>[^\[\]\r\n]{1,100})\]\(user:(?<id>\d{1,9})\)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex MentionPattern();

    [GeneratedRegex(@"\[(?<text>[^\[\]\r\n]{1,200})\]\((?<href>[^()\s]{1,2000})\)", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 200)]
    private static partial Regex LinkPattern();
}
