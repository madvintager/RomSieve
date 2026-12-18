namespace RomSieve.Core.Models;

/// <summary>What a block of release notes is, whatever the way it is drawn.</summary>
public enum ReleaseNoteBlockKind
{
    /// <summary>Heading of a part of the notes (<c>#</c> or <c>##</c>).</summary>
    Title,

    /// <summary>Heading under a title (<c>###</c> and below).</summary>
    Subtitle,

    Paragraph,

    /// <summary>Entry of a list, at <see cref="ReleaseNoteBlock.Level"/>.</summary>
    Bullet
}

/// <summary>A piece of text of a block, with its emphasis.</summary>
public sealed record ReleaseNoteSpan(string Text, bool IsBold = false, bool IsItalic = false, bool IsCode = false);

/// <summary>A block of release notes; <paramref name="Level"/> is the depth of a bullet (0 for the outer list).</summary>
public sealed record ReleaseNoteBlock(ReleaseNoteBlockKind Kind, IReadOnlyList<ReleaseNoteSpan> Spans, int Level = 0)
{
    /// <summary>The text of the block, without its emphasis.</summary>
    public string Text => string.Concat(Spans.Select(span => span.Text));
}
