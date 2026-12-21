using System.IO.Hashing;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.VisualTree;
using RomSieve.App.ViewModels;
using RomSieve.App.Views;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.App.Tests;

/// <summary>A torrent open in place of the source: its button, its banner, and what the table says of its games.</summary>
public sealed partial class GuiTests
{
    [Fact]
    public async Task OpenTorrentButton_ShouldBeGreyed_WithItsReason_UntilADatIsChosen()
    {
        await RunOnUiThreadAsync(async () =>
        {
            var vm = CreateViewModel();
            var window = new MainWindow(vm) { Width = 1280, Height = 800 };
            window.Show();
            try
            {
                Settle(window);
                var button = window.FindControl<Button>("BtnOpenTorrent")!;
                button.IsEffectivelyEnabled.Should().BeFalse();
                button.Content.Should().Be(vm.Localization.Tr("tab1.btn_open_torrent"));
                ToolTip.GetTip(button).Should().Be(vm.Localization.Tr("tab1.tooltip_open_torrent"));
                ToolTip.GetShowOnDisabled(button).Should().BeTrue();
                window.FindControl<Border>("PanelTorrent")!.IsVisible.Should().BeFalse();

                vm.Directories.DatFilePath = WriteTorrentDat();
                await vm.Directories.DatLoadTask;
                Settle(window);
                button.IsEffectivelyEnabled.Should().BeTrue();
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task Torrent_ShouldBeNamedAboveTheTable_AndGreyWhatItHasNot()
    {
        await RunOnUiThreadAsync(async () =>
        {
            var (vm, window) = await ShowTorrentAsync();
            try
            {
                window.FindControl<Border>("PanelTorrent")!.IsVisible.Should().BeTrue();
                window.FindControl<TextBlock>("LblTorrentName")!.Text.Should().Be("Torrent : Roms");
                window.FindControl<DataGrid>("TablePreview")!.Columns[PreviewTableViewModel.TargetColumnIndex].Header.Should().Be("Chemin dans le torrent");

                // The button of the sort and its menu download the files
                var start = window.FindControl<Button>("BtnStart")!;
                start.Content.Should().Be("Télécharger…");
                start.IsEffectivelyEnabled.Should().BeTrue();
                start.Classes.Should().Contain("primary");
                var parts = window.FindControl<DropDownButton>("BtnPartialSortMenu")!;
                parts.IsEffectivelyEnabled.Should().BeTrue();
                vm.PartialSort.SetChecked([vm.AllPreviewItems.First(r => r.CanBeSortChecked)], false);
                parts.Flyout!.ShowAt(parts);
                Settle(window);
                window.FindControl<MenuItem>("MenuSortAll")!.IsVisible.Should().BeTrue();
                window.FindControl<TextBlock>("LblSortAllSummary")!.Text.Should().StartWith("À télécharger : 4 fichiers");
                ToolTip.GetTip(window.FindControl<MenuItem>("MenuSortDisplayed")!).Should().Be(vm.Localization.Tr("panel4.tooltip_menu_sort_displayed_torrent"));
                parts.Flyout.Hide();

                vm.NoIntroFilters.ExcludeDemos = !vm.NoIntroFilters.ExcludeDemos;
                Settle(window);
                foreach (Control control in new Control[] { start, parts })
                {
                    control.IsEffectivelyEnabled.Should().BeFalse("what is downloaded is what the table shows");
                    ToolTip.GetShowOnDisabled(control).Should().BeTrue();
                    ToolTip.GetTip(control).Should().Be(vm.Localization.Tr("panel4.tooltip_download_outdated"));
                }

                vm.NoIntroFilters.ExcludeDemos = !vm.NoIntroFilters.ExcludeDemos;
                Settle(window);
                start.IsEffectivelyEnabled.Should().BeTrue();

                vm.PreviewTable.SelectedPreviewItem = vm.AllPreviewItems.Single(r => r.Item.DatGameName == "Star Racer (USA)");
                Settle(window);
                window.FindControl<TextBlock>("LblDetailSourceLabel")!.Text.Should().Be("Jeu du DAT");
                window.FindControl<TextBlock>("LblDetailTargetLabel")!.Text.Should().Be("Chemin dans le torrent");
                window.FindControl<SelectableTextBlock>("LblDetailBetterVersion")!.Text.Should().Be("Star Racer (France).cue, absente du torrent");
                window.FindControl<SelectableTextBlock>("LblDetailBetterVersion")!.IsVisible.Should().BeTrue();

                var menu = window.FindControl<DropDownButton>("BtnExportMenu")!;
                menu.Flyout!.ShowAt(menu);
                Settle(window);
                window.FindControl<MenuItem>("MenuExportReport")!.Header.Should().Be("Rapport du torrent (CSV)...");
                foreach (var (name, reason) in new[]
                {
                    ("MenuExportDat", "panel4.tooltip_torrent_no_dat"),
                    ("MenuExportMissList", "panel4.tooltip_torrent_no_miss_list")
                })
                {
                    var item = window.FindControl<MenuItem>(name)!;
                    item.IsEffectivelyEnabled.Should().BeFalse();
                    ToolTip.GetShowOnDisabled(item).Should().BeTrue();
                    ToolTip.GetTip(item).Should().Be(vm.Localization.Tr(reason));
                }

                menu.Flyout.Hide();
                window.FindControl<Button>("BtnCloseTorrent")!.Command!.Execute(null);
                Settle(window);
                window.FindControl<Border>("PanelTorrent")!.IsVisible.Should().BeFalse();
                window.FindControl<DataGrid>("TablePreview")!.Columns[PreviewTableViewModel.TargetColumnIndex].Header.Should().Be("Chemin cible calculé");
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>Measured with the real fonts only (ROMSIEVE_HEADLESS_SKIA=1).</summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    [InlineData("es")]
    public async Task Torrent_InTheSmallestWindow_ShouldCutNothing(string locale)
    {
        if (Environment.GetEnvironmentVariable("ROMSIEVE_HEADLESS_SKIA") != "1")
        {
            return;
        }

        await RunOnUiThreadAsync(async () =>
        {
            var (vm, window) = await ShowTorrentAsync();
            try
            {
                vm.UiLocale = locale;
                window.Width = 960;
                window.Height = 580;
                vm.PreviewTable.SelectedPreviewItem = vm.AllPreviewItems.First(r => r.RelatedCount > 0);
                Settle(window);
                var panel = BoundsIn(window, window.FindControl<Border>("PanelTorrent")!);
                foreach (var name in new[] { "LblTorrentName", "LblTorrentNote", "BtnCloseTorrent" })
                {
                    var control = window.FindControl<Control>(name)!;
                    AssertNotTrimmed(control, $"{name} ({locale})");
                    panel.Contains(BoundsIn(window, control)).Should().BeTrue($"{name} ({locale}) is inside the banner");
                }

                foreach (var name in new[] { "BtnStart", "BtnUndo", "BtnExportMenu" })
                {
                    AssertNotTrimmed(window.FindControl<Control>(name)!, $"{name} ({locale})");
                }

                Settle(window);
                var grid = window.FindControl<DataGrid>("TablePreview")!;
                grid.Bounds.Height.Should().BeGreaterThan(60, "the table keeps some rows");
                CaptureTorrent(window, $"romsieve_torrent_{locale}_small.png");

                window.Width = 1280;
                window.Height = 800;
                Settle(window);
                foreach (var header in grid.GetVisualDescendants().OfType<DataGridColumnHeader>().Where(h => h.IsVisible && h.Content is string).ToList())
                {
                    var text = header.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == (string)header.Content!);
                    var full = text.Bounds.Width;
                    text.Measure(Size.Infinity);
                    text.DesiredSize.Width.Should().BeLessThanOrEqualTo(full + 0.5, $"the header '{header.Content}' ({locale}) must not be trimmed");
                    text.InvalidateMeasure();
                }

                CaptureTorrent(window, $"romsieve_torrent_{locale}.png");
                vm.Navigation.CollectionEntry.SelectCommand.Execute(null);
                Settle(window);
                AssertNotTrimmed(window.FindControl<Button>("BtnOpenTorrent")!, $"BtnOpenTorrent ({locale})");
                CaptureTorrent(window, $"romsieve_torrent_{locale}_collection.png");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public async Task ComparedCollection_ShouldBeNamedInTheBanner_AndItsFilesInTheDetail()
    {
        await RunOnUiThreadAsync(async () =>
        {
            var (vm, window) = await ShowTorrentAsync(WriteTorrentCollection());
            try
            {
                var compare = window.FindControl<DropDownButton>("BtnCompareCollection")!;
                compare.IsEffectivelyEnabled.Should().BeTrue();
                compare.Content.Should().Be("Comparer à ma collection");
                window.FindControl<TextBlock>("LblComparedCollection")!.IsEffectivelyVisible.Should().BeFalse();

                // Without a folder, what would read it is greyed and says so
                compare.Flyout!.ShowAt(compare);
                Settle(window);
                window.FindControl<MenuItem>("MenuCompareSources")!.IsEffectivelyEnabled.Should().BeTrue();
                window.FindControl<MenuItem>("MenuCompareDestination")!.IsEffectivelyEnabled.Should().BeFalse();
                window.FindControl<MenuItem>("MenuCompareBoth")!.IsEffectivelyEnabled.Should().BeFalse();
                window.FindControl<MenuItem>("MenuCompareFolders")!.IsEffectivelyEnabled.Should().BeTrue();
                window.FindControl<MenuItem>("MenuReadCollectionAgain")!.IsVisible.Should().BeFalse();
                window.FindControl<MenuItem>("MenuStopComparing")!.IsVisible.Should().BeFalse();
                compare.Flyout.Hide();

                await vm.TorrentCollection.CompareWithSourcesAsync();
                Settle(window);

                var label = window.FindControl<TextBlock>("LblComparedCollection")!;
                label.IsEffectivelyVisible.Should().BeTrue();
                label.Text.Should().StartWith("Comparé à votre collection. Jeux du DAT entiers : 2, incomplets : 0.");
                ToolTip.GetTip(label).Should().Be(vm.TorrentCollection.SummaryTooltip);
                compare.Flyout.ShowAt(compare);
                Settle(window);
                window.FindControl<MenuItem>("MenuReadCollectionAgain")!.IsEffectivelyEnabled.Should().BeTrue();
                window.FindControl<MenuItem>("MenuStopComparing")!.IsEffectivelyEnabled.Should().BeTrue();
                compare.Flyout.Hide();

                // A version the torrent has too, then one it lacks: the latter has no place in the torrent
                vm.PreviewTable.SelectedPreviewItem = vm.AllPreviewItems.Single(r => r.Item.DatGameName == "Space Quest (USA)");
                Settle(window);
                window.FindControl<SelectableTextBlock>("LblDetailOwned")!.Text.Should().EndWith("Space Quest (USA).cue");
                window.FindControl<SelectableTextBlock>("LblDetailTarget")!.IsVisible.Should().BeTrue();
                vm.PreviewTable.SelectedPreviewItem = vm.AllPreviewItems.Single(r => r.Item.DatGameName == "Star Racer (France)");
                Settle(window);
                window.FindControl<SelectableTextBlock>("LblDetailOwned")!.IsVisible.Should().BeTrue();
                window.FindControl<SelectableTextBlock>("LblDetailTarget")!.IsVisible.Should().BeFalse();
                window.FindControl<TextBlock>("LblDetailTargetLabel")!.IsVisible.Should().BeFalse();
                vm.PreviewTable.SelectedPreviewItem = vm.AllPreviewItems.Single(r => r.Item.DatGameName == "Star Racer (USA)");
                Settle(window);
                window.FindControl<SelectableTextBlock>("LblDetailOwned")!.IsVisible.Should().BeFalse();

                // The box chooses again, and what may be started follows the run
                var box = window.FindControl<CheckBox>("ChkBetterVersions")!;
                box.IsEffectivelyEnabled.Should().BeTrue();
                vm.PartialSort.FooterSummaryText.Should().StartWith("Rien à télécharger");
                box.IsChecked = true;
                await vm.TorrentCollection.ChoosingAgain;
                Settle(window);
                vm.PartialSort.FooterSummaryText.Should().StartWith("À télécharger : 1 fichier");
                box.IsEffectivelyEnabled.Should().BeTrue();

                await vm.TorrentCollection.StopAsync();
                Settle(window);
                label.IsEffectivelyVisible.Should().BeFalse();
                box.IsChecked.Should().BeFalse();
            }
            finally
            {
                window.Close();
            }
        });
    }

    /// <summary>Measured with the real fonts only (ROMSIEVE_HEADLESS_SKIA=1).</summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    [InlineData("es")]
    public async Task ComparedCollection_InTheSmallestWindow_ShouldOnlyCutItsFolders(string locale)
    {
        if (Environment.GetEnvironmentVariable("ROMSIEVE_HEADLESS_SKIA") != "1")
        {
            return;
        }

        await RunOnUiThreadAsync(async () =>
        {
            var (vm, window) = await ShowTorrentAsync(WriteTorrentCollection());
            try
            {
                vm.UiLocale = locale;
                await vm.TorrentCollection.CompareWithSourcesAsync();
                window.Width = 960;
                window.Height = 580;
                vm.PreviewTable.SelectedPreviewItem = vm.AllPreviewItems.Single(r => r.Item.DatGameName == "Star Racer (France)");
                Settle(window);
                var panel = BoundsIn(window, window.FindControl<Border>("PanelTorrent")!);
                foreach (var name in new[] { "LblTorrentName", "LblTorrentNote", "BtnCompareCollection", "BtnCloseTorrent", "ChkBetterVersions" })
                {
                    var control = window.FindControl<Control>(name)!;
                    AssertNotTrimmed(control, $"{name} ({locale})");
                    panel.Contains(BoundsIn(window, control)).Should().BeTrue($"{name} ({locale}) is inside the banner");
                }

                var label = window.FindControl<TextBlock>("LblComparedCollection")!;
                var numbers = new TextBlock { FontSize = label.FontSize, FontFamily = label.FontFamily, Text = label.Text![..label.Text!.IndexOf(vm.Directories.SourceDir[..3], StringComparison.Ordinal)] };
                numbers.Measure(Size.Infinity);
                numbers.DesiredSize.Width.Should().BeLessThan(label.Bounds.Width - 40, $"the numbers and the start of the folder are read ({locale})");
                Settle(window);
                window.FindControl<DataGrid>("TablePreview")!.Bounds.Height.Should().BeGreaterThan(60, "the table keeps some rows");
                CaptureTorrent(window, $"romsieve_torrent_collection_{locale}_small.png");

                window.Width = 1280;
                window.Height = 800;
                var compare = window.FindControl<DropDownButton>("BtnCompareCollection")!;
                compare.Flyout!.ShowAt(compare);
                Settle(window);
                CaptureTorrent(window, $"romsieve_torrent_collection_{locale}.png");
                compare.Flyout.Hide();
            }
            finally
            {
                window.Close();
            }
        });
    }

    // With the captures of the themes (ROMSIEVE_THEME_CAPTURE_DIR), to look at the window
    private static void CaptureTorrent(Window window, string name)
    {
        if (Environment.GetEnvironmentVariable("ROMSIEVE_THEME_CAPTURE_DIR") is { Length: > 0 } outputDir)
        {
            Directory.CreateDirectory(outputDir);
            window.CaptureRenderedFrame();
            window.CaptureRenderedFrame()!.Save(Path.Combine(outputDir, name));
        }
    }

    // The window with a torrent open: a disc whose best version it lacks, two versions of a game, and an unknown file
    private async Task<(MainViewModel ViewModel, MainWindow Window)> ShowTorrentAsync(string? source = null)
    {
        var torrent = Path.Combine(_tempDir, "romset.torrent");
        await File.WriteAllBytesAsync(torrent, TorrentTestEncoder.Encode(TorrentTestEncoder.Torrent(
            "Roms",
            TorrentTestEncoder.File("Discs/Star Racer (USA)/Star Racer (USA).cue", 100),
            TorrentTestEncoder.File("Discs/Star Racer (USA)/Star Racer (USA).bin", 2_352_000),
            TorrentTestEncoder.File("Discs/Star Racer (USA)/Star Racer (USA).sbi", 452),
            TorrentTestEncoder.File("Discs/Space Quest (USA).zip", 1_200_000),
            TorrentTestEncoder.File("Discs/Space Quest (France).zip", 1_250_000),
            TorrentTestEncoder.File("Extras/Other Game (USA).zip", 900_000))));
        var vm = CreateViewModel(new ConfigurableDialogService { OnPickOpenFile = (_, _, _) => torrent });
        vm.Directories.SourceDir = source ?? string.Empty; // Before the torrent, which another source would close
        vm.Directories.DatFilePath = WriteTorrentDat();
        await vm.Directories.DatLoadTask;
        vm.Priorities.OneGameOneRom = true;
        vm.Priorities.CountryPriority.SetPriorityCodes(["FR"]);
        var window = new MainWindow(vm) { Width = 1280, Height = 800 };
        window.Show();
        Settle(window);
        await vm.Torrent.OpenAsync();
        Settle(window);
        return (vm, window);
    }

    private string WriteTorrentDat()
    {
        static string Disc(string name)
        {
            var (cue, bin) = DiscFiles(name);
            return $"""
                <game name="{name}"><description>{name}</description><rom name="{name}.cue" size="100" crc="{Crc32.HashToUInt32(cue):x8}"/><rom name="{name}.bin" size="2352000" crc="{Crc32.HashToUInt32(bin):x8}"/></game>
                """;
        }

        var path = Path.Combine(_tempDir, "discs.xml");
        File.WriteAllText(path, $"""
            <?xml version="1.0"?>
            <datafile>
            <header><name>Sony - PlayStation</name><homepage>redump.org</homepage></header>
            {Disc("Star Racer (USA)")}
            {Disc("Star Racer (France)")}
            {Disc("Space Quest (USA)")}
            {Disc("Space Quest (France)")}
            </datafile>
            """);
        return path;
    }

    // A collection that has the version of a game the options like less, and the version of another the torrent lacks
    private string WriteTorrentCollection()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_tempDir, "collection")).FullName;
        foreach (var game in new[] { "Space Quest (USA)", "Star Racer (France)" })
        {
            var (cue, bin) = DiscFiles(game);
            File.WriteAllBytes(Path.Combine(folder, game + ".cue"), cue);
            File.WriteAllBytes(Path.Combine(folder, game + ".bin"), bin);
        }

        return folder;
    }

    private static (byte[] Cue, byte[] Bin) DiscFiles(string game)
    {
        var bin = new byte[2_352_000];
        Encoding.ASCII.GetBytes(game, bin);
        return (Encoding.ASCII.GetBytes($"FILE \"{game}.bin\" BINARY\n  TRACK 01 MODE2/2352\n    INDEX 01 00:00:00\n".PadRight(100)), bin);
    }
}
