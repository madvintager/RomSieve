using System.Text.RegularExpressions;
using CsCheck;
using FluentAssertions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using Xunit;

namespace RomSieve.Core.Tests;

/// <summary>
/// The notes of a release read into blocks: the Markdown RomSieve writes its notes with (headings, nested lists, lines cut
/// at a fixed width, bold, italic, code, links), and any other Markdown kept as text, without ever throwing.
/// </summary>
public sealed class ReleaseNotesParserTests
{
    private static ReleaseNoteSpan Plain(string text) => new(text);

    private static ReleaseNoteSpan Bold(string text) => new(text, IsBold: true);

    private static ReleaseNoteSpan Code(string text) => new(text, IsCode: true);

    private static IReadOnlyList<ReleaseNoteSpan> SpansOf(string line) =>
        ReleaseNotesParser.Parse(line).Should().ContainSingle().Subject.Spans;

    [Theory]
    [InlineData("\n")]
    [InlineData("\r\n")]
    public void Notes_ShouldBeReadBlockByBlock(string newLine)
    {
        // Extract of the notes of RomSieve 1.6.0
        var notes = string.Join(newLine,
            "RomSieve 1.6.0 reads the data of RetroAchievements: 1G1R can prefer, among the releases of a game, the one whose",
            "achievements trigger.",
            "",
            "## New",
            "",
            "### RetroAchievements",
            "",
            "- **The release that has achievements.** [RetroAchievements](https://retroachievements.org) only triggers the",
            "  achievements of a game with the dumps it recognizes.",
            "- **On the command line**: `romsieve-cli retroachievements status` shows the downloaded data.",
            "  - The key comes from the `ROMSIEVE_RA_API_KEY` environment variable.",
            "",
            "## Good to know",
            "",
            "- The key is kept in plain text.",
            "");

        var blocks = ReleaseNotesParser.Parse(notes);

        blocks.Select(b => (b.Kind, b.Level, b.Text)).Should().Equal(
            (ReleaseNoteBlockKind.Paragraph, 0, "RomSieve 1.6.0 reads the data of RetroAchievements: 1G1R can prefer, among the releases of a game, the one whose achievements trigger."),
            (ReleaseNoteBlockKind.Title, 0, "New"),
            (ReleaseNoteBlockKind.Subtitle, 0, "RetroAchievements"),
            (ReleaseNoteBlockKind.Bullet, 0, "The release that has achievements. RetroAchievements (https://retroachievements.org) only triggers the achievements of a game with the dumps it recognizes."),
            (ReleaseNoteBlockKind.Bullet, 0, "On the command line: romsieve-cli retroachievements status shows the downloaded data."),
            (ReleaseNoteBlockKind.Bullet, 1, "The key comes from the ROMSIEVE_RA_API_KEY environment variable."),
            (ReleaseNoteBlockKind.Title, 0, "Good to know"),
            (ReleaseNoteBlockKind.Bullet, 0, "The key is kept in plain text."));
        blocks[4].Spans.Should().Equal(
            Bold("On the command line"),
            Plain(": "),
            Code("romsieve-cli retroachievements status"),
            Plain(" shows the downloaded data."));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \r\n\r\n ")]
    [InlineData("<!-- generated\nby GitHub -->")]
    [InlineData("<!-- hidden <!-->")]
    public void NotesWithoutText_ShouldGiveNoBlock(string? notes)
    {
        ReleaseNotesParser.Parse(notes).Should().BeEmpty();
    }

    [Fact]
    public void Lists_ShouldKeepTheirDepthAndStartAgainAfterAParagraph()
    {
        var blocks = ReleaseNotesParser.Parse("- a\n    - b\n        * c\n    - d\n- e\n\ntext\n\n  - f");

        blocks.Select(b => (b.Text, b.Level)).Should().Equal(("a", 0), ("b", 1), ("c", 2), ("d", 1), ("e", 0), ("text", 0), ("f", 0));
    }

    [Fact]
    public void Emphasis_ShouldBeReadInsideOtherEmphasis()
    {
        SpansOf("**bold `code ** here` and *both***, *italic*, __strong__ and _soft_").Should().Equal(
            Bold("bold "),
            new ReleaseNoteSpan("code ** here", IsBold: true, IsCode: true),
            Bold(" and "),
            new ReleaseNoteSpan("both", IsBold: true, IsItalic: true),
            Plain(", "),
            new ReleaseNoteSpan("italic", IsItalic: true),
            Plain(", "),
            Bold("strong"),
            Plain(" and "),
            new ReleaseNoteSpan("soft", IsItalic: true));
    }

    [Theory]
    [InlineData("crc_cache.json and header_cache.json")]
    [InlineData("**never closed, 2 * 3 * 4, `nor this")]
    [InlineData("| a | table |")]
    [InlineData("<b>html</b> and [no link] here")]
    [InlineData("#hashtag")]
    public void TextThatIsNotRecognizedMarkdown_ShouldBeKeptAsItIs(string text)
    {
        SpansOf(text).Should().Equal(Plain(text));
    }

    [Theory]
    [InlineData(@"\*not italic\* and C:\Games", "*not italic* and C:\\Games")]
    [InlineData("see <https://example.org/a>.", "see https://example.org/a.")]
    [InlineData("[https://example.org](https://example.org)", "https://example.org")]
    [InlineData("![shot](https://example.org/a.png)", "shot (https://example.org/a.png)")]
    [InlineData("``a ` b``", "a ` b")]
    public void EscapesAddressesAndCode_ShouldReadAsText(string markdown, string expected)
    {
        ReleaseNotesParser.Parse(markdown).Should().ContainSingle().Which.Text.Should().Be(expected);
    }

    [Fact]
    public void AnyText_ShouldNeverThrowNorLoseItsWords()
    {
        // Pieces of Markdown in any order: whatever they mean together, the words are all shown, in order. Each word is
        // unique, since a link whose text is its address shows it once; no HTML comment, whose words are hidden.
        var piece = Gen.OneOfConst(
            "word", "*", "**", "***", "_", "__", "`", "``", "[", "]", "(", ")", "![", "<", ">", "#", "## ", "- ", "  ", "\n", "\r\n", "\n\n", "\\", " ");
        piece.Array[0, 40].Sample(pieces =>
        {
            var text = string.Concat(pieces.Select((p, index) => p == "word" ? $"word{index}." : p));
            var words = pieces.Select((p, index) => (p, index)).Where(x => x.p == "word").Select(x => $"word{x.index}.");
            var blocks = ReleaseNotesParser.Parse(text);
            var shown = string.Join(' ', blocks.Select(b => b.Text));
            return Regex.Matches(shown, @"word\d+\.").Select(m => m.Value).SequenceEqual(words)
                && blocks.All(b => b.Spans.All(span => span.Text.Length > 0));
        });
    }
}
