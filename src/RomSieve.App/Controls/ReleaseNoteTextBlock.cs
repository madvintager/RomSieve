using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using RomSieve.Core.Models;

namespace RomSieve.App.Controls;

/// <summary>
/// Selectable text of a block of release notes: its <see cref="Spans"/> with their bold, italic and code, which a binding
/// on <see cref="TextBlock.Text"/> could not show.
/// </summary>
public sealed class ReleaseNoteTextBlock : SelectableTextBlock
{
    public static readonly StyledProperty<IReadOnlyList<ReleaseNoteSpan>?> SpansProperty =
        AvaloniaProperty.Register<ReleaseNoteTextBlock, IReadOnlyList<ReleaseNoteSpan>?>(nameof(Spans));

    // Explicit families: "Monospace" alone falls back on a proportional font under Windows
    private static readonly FontFamily CodeFontFamily = new("Consolas, Menlo, DejaVu Sans Mono, Liberation Mono, Monospace");

    public IReadOnlyList<ReleaseNoteSpan>? Spans
    {
        get => GetValue(SpansProperty);
        set => SetValue(SpansProperty, value);
    }

    protected override Type StyleKeyOverride => typeof(SelectableTextBlock);

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SpansProperty)
        {
            var inlines = new InlineCollection();
            inlines.AddRange((Spans ?? []).Select(CreateRun));
            Inlines = inlines;
        }
    }

    // Only what a span changes is set: the rest follows the style of the block (the weight of a heading)
    private static Run CreateRun(ReleaseNoteSpan span)
    {
        var run = new Run(span.Text);
        if (span.IsBold)
        {
            run.FontWeight = FontWeight.SemiBold;
        }

        if (span.IsItalic)
        {
            run.FontStyle = FontStyle.Italic;
        }

        if (span.IsCode)
        {
            run.FontFamily = CodeFontFamily;
        }

        return run;
    }
}
