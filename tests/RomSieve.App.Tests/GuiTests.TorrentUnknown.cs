using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using RomSieve.App.Services;
using RomSieve.App.ViewModels;
using RomSieve.App.Views;

namespace RomSieve.App.Tests;

/// <summary>
/// The window of the files of a torrent unknown to the DAT: the lines and their boxes, the total, the keyboard, its
/// result; nothing cut at its minimum size, in each language.
/// </summary>
public sealed partial class GuiTests
{
    [Fact]
    public async Task TorrentUnknownWindow_ShouldFollowItsBoxes_ItsFilterAndTheSpaceBar()
    {
        await RunOnUiThreadAsync(() =>
        {
            var vm = new TorrentUnknownViewModel(TorrentUnknownViewModelTests.Found(), CreateViewModel().Localization);
            var window = new TorrentUnknownWindow { DataContext = vm };
            window.Show();
            try
            {
                Settle(window);
                var grid = window.FindControl<DataGrid>("GridTorrentUnknown")!;
                List<CheckBox> Boxes() => grid.GetVisualDescendants().OfType<CheckBox>().Where(b => b.IsEffectivelyVisible).ToList();
                Boxes().Should().HaveCount(2).And.OnlyContain(b => b.IsChecked == true);
                var total = window.FindControl<TextBlock>("LblTorrentUnknownTotal")!;
                total.Text.Should().Be(vm.TotalText);

                // A click on the box of the first line
                var box = Boxes()[0];
                var center = box.TranslatePoint(new Point(box.Bounds.Width / 2, box.Bounds.Height / 2), window)!.Value;
                window.MouseDown(center, MouseButton.Left);
                window.MouseUp(center, MouseButton.Left);
                Settle(window);
                vm.Rows[0].IsChecked.Should().BeFalse();
                total.Text.Should().Contain(": 2 ");

                // The space bar on both lines: one is unchecked, so both are checked, then both are unchecked
                grid.SelectAll();
                grid.Focus();
                window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                vm.CheckedReleases.Should().HaveCount(2);
                window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                vm.CheckedReleases.Should().BeEmpty();

                window.FindControl<ComboBox>("ComboTorrentUnknownShown")!.SelectedIndex = 1;
                window.FindControl<TextBox>("EditTorrentUnknownSearch")!.Text = "nhl";
                Settle(window);
                vm.Shown.Should().Be(TorrentUnknownShown.Others);
                grid.ItemsSource.Cast<object>().Should().ContainSingle();
                window.FindControl<Button>("BtnClearTorrentUnknownSearch")!.Command!.Execute(null);
                window.FindControl<Button>("BtnTorrentUnknownCheckShown")!.Command!.Execute(null);
                vm.CheckedReleases.Should().HaveCount(2);
            }
            finally
            {
                window.Close();
            }

            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData("BtnTorrentUnknownWrite", true)]
    [InlineData("BtnTorrentUnknownCancel", false)]
    [InlineData(null, false)]
    public async Task TorrentUnknownWindow_ShouldOnlyWriteTheListWhenToldTo(string? button, bool writes)
    {
        await RunOnUiThreadAsync(async () =>
        {
            var main = CreateViewModel();
            var owner = new MainWindow(main);
            owner.Show();
            try
            {
                var shown = new AvaloniaDialogService(() => owner).ShowTorrentUnknownAsync(
                    new TorrentUnknownViewModel(TorrentUnknownViewModelTests.Found(), main.Localization));
                var window = owner.OwnedWindows.Should().ContainSingle().Subject;
                Settle(window);
                if (button is null)
                {
                    window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                }
                else
                {
                    window.FindControl<Button>(button)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                }

                (await shown).Should().Be(writes);
            }
            finally
            {
                owner.Close();
            }
        });
    }

    /// <summary>Measured with the real fonts only (ROMSIEVE_HEADLESS_SKIA=1).</summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    [InlineData("es")]
    public async Task TorrentUnknownWindow_AtItsMinimumSize_ShouldCutNothing(string locale)
    {
        if (Environment.GetEnvironmentVariable("ROMSIEVE_HEADLESS_SKIA") != "1")
        {
            return;
        }

        await RunOnUiThreadAsync(() =>
        {
            var main = CreateViewModel();
            main.UiLocale = locale;
            var vm = new TorrentUnknownViewModel(TorrentUnknownViewModelTests.Found(), main.Localization) { Shown = TorrentUnknownShown.Others };
            var window = new TorrentUnknownWindow { DataContext = vm };
            window.Width = window.MinWidth;
            window.Height = window.MinHeight;
            window.Show();
            try
            {
                Settle(window);
                foreach (var name in new[]
                {
                    "BtnTorrentUnknownWrite", "BtnTorrentUnknownCancel", "BtnTorrentUnknownCheckShown", "BtnTorrentUnknownUncheckShown",
                    "ComboTorrentUnknownShown", "LblTorrentUnknownShownCount"
                })
                {
                    AssertNotTrimmed(window.FindControl<Control>(name)!, $"{name} ({locale})");
                }

                window.FindControl<DataGrid>("GridTorrentUnknown")!.Bounds.Height.Should().BeGreaterThan(120, "the table keeps some rows ({0})", locale);

                // With the captures of the themes (ROMSIEVE_THEME_CAPTURE_DIR), to look at the window
                if (Environment.GetEnvironmentVariable("ROMSIEVE_THEME_CAPTURE_DIR") is { Length: > 0 } outputDir)
                {
                    Directory.CreateDirectory(outputDir);
                    window.CaptureRenderedFrame();
                    window.CaptureRenderedFrame()!.Save(Path.Combine(outputDir, $"romsieve_torrent_unknown_{locale}.png"));
                }
            }
            finally
            {
                window.Close();
            }

            return Task.CompletedTask;
        });
    }
}
