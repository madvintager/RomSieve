using System.Text;
using System.Text.RegularExpressions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// Reads the notes of a release, written in Markdown, into blocks an interface can draw: headings, paragraphs and lists,
/// with bold, italic and code. The lines of a paragraph or of a list entry, cut at a fixed width in the notes, are joined.
/// A link is written as its text followed by its address. Any other Markdown is kept as the text it is; nothing throws.
/// </summary>
public static partial class ReleaseNotesParser
{
    public static IReadOnlyList<ReleaseNoteBlock> Parse(string? markdown)
    {
        var blocks = new List<ReleaseNoteBlock>();
        if (string.IsNullOrWhiteSpace(markdown))
        {
            return blocks;
        }

        // Indentation of each list still open, the outer one first: its count gives the depth of an entry
        var listIndents = new Stack<int>();
        var text = new StringBuilder();
        var kind = ReleaseNoteBlockKind.Paragraph;
        var level = 0;

        void EndBlock()
        {
            if (text.Length > 0)
            {
                blocks.Add(new ReleaseNoteBlock(kind, ParseSpans(text.ToString()), level));
                text.Clear();
            }

            kind = ReleaseNoteBlockKind.Paragraph;
            level = 0;
        }

        foreach (var rawLine in HtmlCommentRegex().Replace(markdown, string.Empty).Split('\n'))
        {
            var line = rawLine.TrimEnd();
            if (line.Length == 0)
            {
                EndBlock();
            }
            else if (HeadingRegex().Match(line) is { Success: true } heading)
            {
                EndBlock();
                listIndents.Clear();
                kind = heading.Groups[1].Length <= 2 ? ReleaseNoteBlockKind.Title : ReleaseNoteBlockKind.Subtitle;
                text.Append(heading.Groups[2].Value);
                EndBlock();
            }
            else if (BulletRegex().Match(line) is { Success: true } bullet)
            {
                EndBlock();
                var indent = bullet.Groups[1].Length;
                while (listIndents.Count > 0 && listIndents.Peek() > indent)
                {
                    listIndents.Pop();
                }

                if (listIndents.Count == 0 || listIndents.Peek() < indent)
                {
                    listIndents.Push(indent);
                }

                kind = ReleaseNoteBlockKind.Bullet;
                level = listIndents.Count - 1;
                text.Append(bullet.Groups[2].Value);
            }
            else
            {
                if (text.Length > 0)
                {
                    text.Append(' ');
                }
                else if (!char.IsWhiteSpace(line[0]))
                {
                    // A paragraph at the margin ends the lists above it
                    listIndents.Clear();
                }

                text.Append(line.TrimStart());
            }
        }

        EndBlock();
        return blocks;
    }

    private static List<ReleaseNoteSpan> ParseSpans(string text)
    {
        var spans = new List<ReleaseNoteSpan>();
        AddSpans(spans, text, isBold: false, isItalic: false);
        return spans;
    }

    private static void AddSpans(List<ReleaseNoteSpan> spans, string text, bool isBold, bool isItalic)
    {
        var plain = new StringBuilder();

        void EndPlain()
        {
            if (plain.Length > 0)
            {
                spans.Add(new ReleaseNoteSpan(plain.ToString(), isBold, isItalic));
                plain.Clear();
            }
        }

        var index = 0;
        while (index < text.Length)
        {
            var c = text[index];
            if (c == '\\' && index + 1 < text.Length && @"\`*_[]<>#-".Contains(text[index + 1]))
            {
                plain.Append(text[index + 1]);
                index += 2;
            }
            else if (c == '`' && TryReadCode(text, index, out var code, out var afterCode))
            {
                EndPlain();
                spans.Add(new ReleaseNoteSpan(code, isBold, isItalic, IsCode: true));
                index = afterCode;
            }
            else if (!isBold && c is ('*' or '_') && FindEmphasisEnd(text, index, 2) is > 0 and var boldEnd)
            {
                EndPlain();
                AddSpans(spans, text[(index + 2)..boldEnd], isBold: true, isItalic);
                index = boldEnd + 2;
            }
            else if (!isItalic && c is ('*' or '_') && FindEmphasisEnd(text, index, 1) is > 0 and var italicEnd)
            {
                EndPlain();
                AddSpans(spans, text[(index + 1)..italicEnd], isBold, isItalic: true);
                index = italicEnd + 1;
            }
            else if (c is ('[' or '!' or '<') && LinkRegex().Match(text, index) is { Success: true } link)
            {
                var address = link.Groups["address"].Value;
                var label = link.Groups["label"].Value;
                if (label.Length > 0 && label != address)
                {
                    EndPlain();
                    AddSpans(spans, label, isBold, isItalic);
                    plain.Append(" (").Append(address).Append(')');
                }
                else
                {
                    plain.Append(address);
                }

                index += link.Length;
            }
            else
            {
                plain.Append(c);
                index++;
            }
        }

        EndPlain();
    }

    /// <summary>Code between two runs of the same number of backquotes; a run that nothing closes is plain text.</summary>
    private static bool TryReadCode(string text, int start, out string code, out int after)
    {
        var length = RunLength(text, start);
        for (var index = start + length; index < text.Length;)
        {
            if (text[index] != '`')
            {
                index++;
                continue;
            }

            var closing = RunLength(text, index);
            if (closing == length)
            {
                code = text[(start + length)..index];
                after = index + closing;

                // `` `x` `` : a space on both sides only keeps the backquotes apart
                if (code.Length > 2 && code[0] == ' ' && code[^1] == ' ')
                {
                    code = code[1..^1];
                }

                return true;
            }

            index += closing;
        }

        code = string.Empty;
        after = start;
        return false;
    }

    /// <summary>
    /// Index of the marker that closes the emphasis opened at <paramref name="start"/> by <paramref name="length"/>
    /// markers, or -1 when there is none (the markers are then plain text). Code is skipped, and an underscore inside a
    /// word (<c>crc_cache</c>) is never a marker.
    /// </summary>
    private static int FindEmphasisEnd(string text, int start, int length)
    {
        var marker = text[start];
        var content = start + length;
        if (RunLength(text, start) < length || content >= text.Length || char.IsWhiteSpace(text[content])
            || (marker == '_' && start > 0 && char.IsLetterOrDigit(text[start - 1])))
        {
            return -1;
        }

        for (var index = content; index < text.Length;)
        {
            if (text[index] == '`' && TryReadCode(text, index, out _, out var afterCode))
            {
                index = afterCode;
                continue;
            }

            if (text[index] != marker)
            {
                index++;
                continue;
            }

            var run = RunLength(text, index);
            var end = index + run;
            var closes = index > content
                && !char.IsWhiteSpace(text[index - 1])
                && (length == 2 ? run >= 2 : run != 2)
                && (marker != '_' || end >= text.Length || !char.IsLetterOrDigit(text[end]));
            if (closes)
            {
                // The last markers of the run close the outer emphasis: **bold *and italic***
                return end - length;
            }

            index = end;
        }

        return -1;
    }

    private static int RunLength(string text, int start)
    {
        var end = start;
        while (end < text.Length && text[end] == text[start])
        {
            end++;
        }

        return end - start;
    }

    [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex HtmlCommentRegex();

    [GeneratedRegex(@"^ {0,3}(#{1,6})\s+(.+?)(?:\s+#+)?$")]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"^(\s*)[-*+]\s+(.+)$")]
    private static partial Regex BulletRegex();

    [GeneratedRegex(@"\G(?:!?\[(?<label>[^\[\]]*)\]\((?<address>[^()\s]+)\)|<(?<address>https?://[^<>\s]+)>)")]
    private static partial Regex LinkRegex();
}
