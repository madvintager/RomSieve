using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using RomSieve.App.ViewModels;
using RomSieve.App.Views;

namespace RomSieve.App.Tests;

/// <summary>
/// The sources of the Collection step: with one source, the step keeps its look (the field of the source); with several,
/// a list in its place, which shows five whole lines at most and scrolls a line at a time, Browse beside it with one
/// set of buttons named for a screen reader, keys that move, remove and edit the selected line in place.
/// </summary>
public sealed partial class GuiTests
{
    private string SourceFolder(string name) => Path.Combine(_tempDir, name);

    // With the captures of the themes (ROMSIEVE_THEME_CAPTURE_DIR, real fonts): the Collection step with several
    // sources in each language, to look at the labels
    private static void CaptureSourcesStep(Window window, MainViewModel vm)
    {
        if (Environment.GetEnvironmentVariable("ROMSIEVE_THEME_CAPTURE_DIR") is not { Length: > 0 } outputDir)
        {
            return;
        }

        Directory.CreateDirectory(outputDir);
        var locale = vm.UiLocale;
        foreach (var language in new[] { "fr", "en", "es" })
        {
            vm.UiLocale = language;
            Settle(window);
            window.CaptureRenderedFrame()!.Save(Path.Combine(outputDir, $"romsieve_sources_{language}.png"));
        }

        vm.UiLocale = locale;
        Settle(window);
    }

    // In each language: Browse keeps its width and its place when the list takes the place of the field, whatever the
    // length of its label (narrower than the row of the buttons of the selected source with the real fonts)
    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    [InlineData("es")]
    public async Task OneSource_ShouldKeepTheLookOfTheCollectionStep(string locale)
    {
        await RunOnUiThreadAsync(() =>
        {
            var vm = CreateViewModel();
            vm.UiLocale = locale;
            vm.Directories.SourceDir = SourceFolder("a");
            var window = new MainWindow(vm);
            window.Show();
            try
            {
                Settle(window);
                var card = window.FindControl<Border>("CardSource")!;
                var height = card.Bounds.Height;
                window.FindControl<TextBox>("EditSource")!.IsEffectivelyVisible.Should().BeTrue();
                window.FindControl<ListBox>("ListSources")!.IsVisible.Should().BeFalse();
                window.FindControl<Button>("BtnMoveSourceUp")!.IsEffectivelyVisible.Should().BeFalse();
                window.FindControl<Button>("BtnAddSource")!.IsEffectivelyVisible.Should().BeTrue();

                var field = window.FindControl<TextBox>("EditSource")!;
                var fieldTop = field.Bounds.Top;
                var browse = window.FindControl<Button>("BtnBrowseSource")!;
                var browseBounds = browse.Bounds;
                vm.Directories.ExtraSourceDirs = [SourceFolder("b")];
                Settle(window);
                field.IsEffectivelyVisible.Should().BeFalse("the list takes the place of the field");
                var list = window.FindControl<ListBox>("ListSources")!;
                list.IsEffectivelyVisible.Should().BeTrue();
                list.Bounds.Top.Should().Be(fieldTop);
                browse.IsEffectivelyVisible.Should().BeTrue("Browse stays in place, for the selected line");
                browse.Bounds.Top.Should().Be(browseBounds.Top);
                browse.Bounds.Left.Should().Be(browseBounds.Left, $"Browse does not widen when the buttons of the line appear ({locale})");
                browse.Bounds.Right.Should().Be(browseBounds.Right);
                var buttonsBottom = window.FindControl<Button>("BtnRemoveSource")!.TranslatePoint(new Point(0, 20), (Visual)list.Parent!)!.Value.Y;
                buttonsBottom.Should().BeLessThanOrEqualTo(list.Bounds.Bottom + 4, "the buttons of the line, side by side under Browse, hardly go below a list of two lines");

                list.SelectedIndex = 1;
                Settle(window);
                vm.Directories.RemoveSelectedSourceCommand.Execute(null);
                Settle(window);
                card.Bounds.Height.Should().Be(height, "one source left gives the step back its look");
                window.FindControl<TextBox>("EditSource")!.Text.Should().Be(SourceFolder("a"));
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>
    /// The Browse buttons of the Collection and Output steps share one width, at least that of the row of the buttons
    /// of the selected source under the Browse of the sources: none widens when the row appears, and they line up from
    /// one card to the next. Measured with the real fonts only (ROMSIEVE_HEADLESS_SKIA=1): the stand-in font of the
    /// session makes every label wider than the row.
    /// </summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    [InlineData("es")]
    public async Task BrowseButtons_ShouldShareOneWidthAtLeastThatOfTheButtonsOfTheSelectedSource(string locale)
    {
        if (Environment.GetEnvironmentVariable("ROMSIEVE_HEADLESS_SKIA") != "1")
        {
            return;
        }

        await RunOnUiThreadAsync(() =>
        {
            var vm = CreateViewModel();
            vm.UiLocale = locale;
            vm.Directories.SourceDir = SourceFolder("a");
            vm.Directories.ExtraSourceDirs = [SourceFolder("b")];
            var window = new MainWindow(vm);
            window.Show();
            try
            {
                Settle(window);
                var row = window.FindControl<StackPanel>("PanelSourceOrder")!;
                row.IsEffectivelyVisible.Should().BeTrue();
                var rowWidth = row.Bounds.Width;
                rowWidth.Should().BeGreaterThan(0);

                double WidthOf(string name)
                {
                    var button = window.FindControl<Button>(name)!;
                    button.IsEffectivelyVisible.Should().BeTrue($"{name} is shown ({locale})");
                    return button.Bounds.Width;
                }

                var widths = new[] { "BtnBrowseSource", "BtnBrowseDat", "BtnBrowseChdDir", "BtnBrowseMameCategoryFile", "BtnBrowseMameRatingFile", "BtnBrowsePatchDir" }
                    .ToDictionary(name => name, WidthOf);
                vm.Navigation.CurrentStep = WorkflowStep.Output;
                Settle(window);
                widths["BtnBrowseDest"] = WidthOf("BtnBrowseDest");

                widths.Values.Distinct().Should().ContainSingle($"every Browse has the same width ({locale}): {string.Join(", ", widths)}");
                widths.Values.First().Should().BeGreaterThanOrEqualTo(rowWidth, $"Browse is at least as wide as the buttons of the line under it ({locale})");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task ManySources_ShouldKeepTheHeightOfTheListBounded()
    {
        await RunOnUiThreadAsync(() =>
        {
            var vm = CreateViewModel();
            vm.Directories.SourceDir = SourceFolder("a");
            vm.Directories.ExtraSourceDirs = [.. Enumerable.Range(0, 5).Select(i => SourceFolder($"s{i:00}"))];
            var window = new MainWindow(vm);
            window.Show();
            try
            {
                // Beyond five lines, the list no longer grows, and shows five whole lines: none is cut
                Settle(window);
                var card = window.FindControl<Border>("CardSource")!;
                var list = window.FindControl<ListBox>("ListSources")!;
                var lineHeight = list.ContainerFromIndex(0)!.Bounds.Height;
                list.Bounds.Height.Should().Be(list.MaxHeight);
                list.Bounds.Height.Should().Be((5 * lineHeight) + list.BorderThickness.Top + list.BorderThickness.Bottom, "five whole lines");
                var heightWithSix = card.Bounds.Height;

                vm.Directories.ExtraSourceDirs = [.. Enumerable.Range(0, 15).Select(i => SourceFolder($"s{i:00}"))];
                Settle(window);

                list.Bounds.Height.Should().Be(list.MaxHeight);
                card.Bounds.Height.Should().Be(heightWithSix, "the list scrolls instead of growing");

                // From 9 to 10 and beyond, the folders of every line start at the same place
                double PathLeft(int index)
                {
                    list.ScrollIntoView(index);
                    Settle(window);
                    var path = list.ContainerFromIndex(index)!.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Classes.Contains("source-path"));
                    return path.TranslatePoint(new Point(0, 0), list)!.Value.X;
                }

                var firstLeft = PathLeft(0);
                foreach (var index in new[] { 8, 9, 15 })
                {
                    PathLeft(index).Should().Be(firstLeft, $"the folder of line {index + 1} lines up with the first");
                }

                list.ScrollIntoView(0);
                Settle(window);

                // The wheel scrolls it a whole line at a time
                var scroller = list.GetVisualDescendants().OfType<ScrollViewer>().First();
                var center = list.TranslatePoint(new Point(list.Bounds.Width / 2, list.Bounds.Height / 2), window)!.Value;
                window.MouseWheel(center, new Vector(0, -1));
                Settle(window);
                scroller.Offset.Y.Should().BeGreaterThan(0);
                (scroller.Offset.Y % lineHeight).Should().BeApproximately(0, 0.01, "no line is cut after a scroll");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task SeveralSources_ShouldShowAList_WithNamedButtons_AndKeysOnTheSelectedLine()
    {
        await RunOnUiThreadAsync(() =>
        {
            var vm = CreateViewModel();
            vm.Directories.SourceDir = SourceFolder("a");
            vm.Directories.ExtraSourceDirs = [SourceFolder("b"), SourceFolder("c")];
            var window = new MainWindow(vm);
            window.Show();
            try
            {
                Settle(window);
                var list = window.FindControl<ListBox>("ListSources")!;
                list.IsEffectivelyVisible.Should().BeTrue();
                list.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("source-path")).Select(t => t.Text)
                    .Should().Equal(SourceFolder("a"), SourceFolder("b"), SourceFolder("c"));
                list.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains("source-rank")).Select(t => t.Text)
                    .Should().Equal("1", "2", "3");
                CaptureSourcesStep(window, vm);

                var buttons = new[] { "BtnMoveSourceUp", "BtnMoveSourceDown", "BtnRemoveSource" }
                    .Select(name => window.FindControl<Button>(name)!).ToList();
                foreach (var button in buttons)
                {
                    AutomationProperties.GetName(button).Should().NotBeNullOrWhiteSpace(button.Name);
                    AutomationProperties.GetName(button).Should().Be(ToolTip.GetTip(button)?.ToString());
                }

                buttons[0].IsEffectivelyEnabled.Should().BeFalse("the first line, selected, cannot go up");

                // The selected line is in the accent color only while the list has the focus
                Color SelectedLineColor() =>
                    ((ISolidColorBrush)((ListBoxItem)list.ContainerFromIndex(list.SelectedIndex)!).GetVisualDescendants()
                        .OfType<ContentPresenter>().First(p => p.Name == "PART_ContentPresenter").Background!).Color;
                var inactive = ((ISolidColorBrush)window.FindResource(window.ActualThemeVariant, "InactiveSelectionBackgroundBrush")!).Color;
                Color Resource(string key) => ((ISolidColorBrush)window.FindResource(window.ActualThemeVariant, key)!).Color;
                Color BorderColor() => ((ISolidColorBrush)list.BorderBrush!).Color;
                window.FindControl<TextBox>("EditDat")!.Focus();
                Settle(window);
                SelectedLineColor().Should().Be(inactive, "another control has the focus");
                BorderColor().Should().Be(Resource("ControlBorderBrush"), "the border of the list is the one of the fields");
                list.Background.Should().BeSameAs(window.FindControl<TextBox>("EditDat")!.Background);
                ((ListBoxItem)list.ContainerFromIndex(0)!).Focus();
                Settle(window);
                SelectedLineColor().Should().NotBe(inactive, "the list has the focus");
                BorderColor().Should().Be(Resource("TextControlBorderBrushFocused"), "the border of a focused field");

                // A press on a part of the window that takes no focus (the title of the card) takes it from the list too,
                // and the line stays selected, the one Browse acts on
                ClickCenter(window, window.FindControl<Border>("CardSource")!.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("card-title")));
                Settle(window);
                list.IsKeyboardFocusWithin.Should().BeFalse();
                SelectedLineColor().Should().Be(inactive);
                list.SelectedIndex.Should().Be(0);

                // A press inside the list keeps it focused
                ((ListBoxItem)list.ContainerFromIndex(0)!).Focus();
                ClickCenter(window, (ListBoxItem)list.ContainerFromIndex(0)!);
                Settle(window);
                list.IsKeyboardFocusWithin.Should().BeTrue();

                // The keys of the selected line: Ctrl+Up puts the second source first, Delete removes it
                list.SelectedIndex = 1;
                Settle(window);
                buttons[0].IsEffectivelyEnabled.Should().BeTrue();
                list.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Up, KeyModifiers = KeyModifiers.Control });
                Settle(window);
                vm.Directories.Sources.Should().Equal(SourceFolder("b"), SourceFolder("a"), SourceFolder("c"));
                list.SelectedIndex.Should().Be(0, "the moved line stays selected");

                list.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Delete });
                Settle(window);
                vm.Directories.Sources.Should().Equal(SourceFolder("a"), SourceFolder("c"));
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task ALineOfTheSources_ShouldBeEditedInPlace_AndKeepItsPathOnEnterOrWhenLeft()
    {
        await RunOnUiThreadAsync(() =>
        {
            var vm = CreateViewModel();
            vm.Directories.SourceDir = SourceFolder("a");
            vm.Directories.ExtraSourceDirs = [SourceFolder("b"), SourceFolder("c")];
            var window = new MainWindow(vm);
            window.Show();
            try
            {
                Settle(window);
                var list = window.FindControl<ListBox>("ListSources")!;
                list.SelectedIndex = 1;
                ((ListBoxItem)list.ContainerFromIndex(1)!).Focus();
                Settle(window);
                TextBox Editor() => list.ContainerFromIndex(1)!.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "EditSourceLine");
                void Press(InputElement target, Key key) => target.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key });

                // F2: the line becomes a field, focused, with its whole path selected
                Editor().IsVisible.Should().BeFalse();
                Press(list, Key.F2);
                Settle(window);
                var editor = Editor();
                editor.IsEffectivelyVisible.Should().BeTrue();
                editor.IsFocused.Should().BeTrue();
                editor.SelectedText.Should().Be(SourceFolder("b"));
                editor.Bounds.Height.Should().BeLessThanOrEqualTo(list.ContainerFromIndex(1)!.Bounds.Height, "the line keeps its height");

                // The keys of the list are the field's while it is edited: Delete does not remove the source
                Press(editor, Key.Delete);
                Settle(window);
                vm.Directories.Sources.Should().HaveCount(3);

                // Escape gives up, Enter keeps the path typed, quotes of a copied path left out
                editor.Text = "anything";
                Press(editor, Key.Escape);
                Settle(window);
                vm.Directories.Sources.Should().Equal(SourceFolder("a"), SourceFolder("b"), SourceFolder("c"));
                Editor().IsVisible.Should().BeFalse();
                list.IsKeyboardFocusWithin.Should().BeTrue("the keys go back to the list");

                Press(list, Key.Enter);
                Settle(window);
                Editor().Text = $"\"{SourceFolder("d")}\"";
                Press(Editor(), Key.Enter);
                Settle(window);
                vm.Directories.Sources.Should().Equal(SourceFolder("a"), SourceFolder("d"), SourceFolder("c"));
                list.SelectedIndex.Should().Be(1, "the edited line stays selected");

                // An edit whose field never had the focus (the line kept it) still ends when the focus leaves the list,
                // without changing the path
                ((ListBoxItem)list.ContainerFromIndex(1)!).Focus();
                Editor().Focusable = false;
                vm.Directories.BeginEditSelectedSourceCommand.Execute(null);
                Settle(window);
                Editor().IsVisible.Should().BeTrue();
                Editor().IsFocused.Should().BeFalse();
                Editor().Focusable = true;
                ClickCenter(window, window.FindControl<Border>("CardSource")!.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("card-title")));
                Settle(window);
                Editor().IsVisible.Should().BeFalse("no line stays a field once the focus has left the list");
                vm.Directories.Sources.Should().Equal(SourceFolder("a"), SourceFolder("d"), SourceFolder("c"));

                // A press elsewhere keeps the path typed, as Enter does
                list.SelectedIndex = 1;
                vm.Directories.BeginEditSelectedSourceCommand.Execute(null);
                Settle(window);
                Editor().IsFocused.Should().BeTrue("the context menu edits in place too");
                Editor().Text = SourceFolder("e");
                ClickCenter(window, window.FindControl<Border>("CardSource")!.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("card-title")));
                Settle(window);
                vm.Directories.Sources.Should().Equal(SourceFolder("a"), SourceFolder("e"), SourceFolder("c"));
            }
            finally
            {
                window.Close();
            }
        });
    }
}
