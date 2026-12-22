using System.IO.Hashing;
using System.Text;
using System.Text.RegularExpressions;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAssertions;
using RomSieve.App.Services;
using RomSieve.App.ViewModels;
using RomSieve.App.Views;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.App.Tests;

/// <summary>
/// Screenshots of the user guide and of the README (docs/images), taken from a real simulation of a small Amiga TOSEC
/// collection with its DAT, the France preset and 1G1R, of the preferences window, of a small torrent of invented games,
/// and of the window of qBittorrent on a fake one. Only with ROMSIEVE_DOC_CAPTURE_DIR (output folder, usually docs/images) and ROMSIEVE_HEADLESS_SKIA=1
/// (rendering). English images go to the folder, French ones to its fr/ subfolder; each one exists in the light and the
/// dark theme (suffix _dark).
/// </summary>
public sealed partial class GuiTests
{
    private const double DocScale = 2;

    /// <summary>Files of the sample collection; the ones marked absent are only listed in the DAT.</summary>
    private static readonly (string Name, bool Present)[] DocCollection =
    [
        ("Another World (1991)(Delphine)(FR)[!].adf", true),
        ("Another World (1991)(Delphine)(GB)[!].adf", true),
        ("Another World (1991)(Delphine)(GB)[cr Quartex].adf", true),
        ("Cannon Fodder (1993)(Virgin)(GB)(Disk 1 of 3)[!].adf", true),
        ("Cannon Fodder (1993)(Virgin)(GB)(Disk 2 of 3)[!].adf", true),
        ("Cannon Fodder (1993)(Virgin)(GB)(Disk 3 of 3)[!].adf", true),
        ("Dune (1992)(Cryo)(FR)[!].adf", true),
        ("Dune (1992)(Cryo)(GB)[!].adf", true),
        ("Lemmings (1991)(Psygnosis)(DE)[a].adf", true),
        ("Lemmings (1991)(Psygnosis)(FR)[!].adf", true),
        ("Lemmings (1991)(Psygnosis)(GB)[!].adf", true),
        ("Lionheart (1993)(Thalion)(GB)[!].adf", false),
        ("Pinball Dreams (1992)(21st Century)(GB)[!].adf", true),
        ("Pinball Dreams (1992)(21st Century)(GB)[h Sharks].adf", true),
        ("Prince of Persia (1990)(Broderbund)(FR)[!].adf", true),
        ("Prince of Persia (1990)(Broderbund)(US)[!].adf", true),
        ("Secret of Monkey Island, The (1990)(Lucasfilm)(FR)(Disk 1 of 4)[!].adf", true),
        ("Secret of Monkey Island, The (1990)(Lucasfilm)(FR)(Disk 2 of 4)[!].adf", true),
        ("Secret of Monkey Island, The (1990)(Lucasfilm)(FR)(Disk 3 of 4)[!].adf", true),
        ("Secret of Monkey Island, The (1990)(Lucasfilm)(FR)(Disk 4 of 4)[!].adf", true),
        ("Sensible Soccer v1.1 (1992)(Renegade)(GB)[!].adf", true),
        ("Shadow of the Beast (1989)(Psygnosis)(GB)(Disk 1 of 2)[!].adf", true),
        ("Shadow of the Beast (1989)(Psygnosis)(GB)(Disk 2 of 2)[!].adf", true),
        ("Speedball 2 - Brutal Deluxe (1990)(Bitmap Brothers)(GB)[!].adf", true),
        ("Speedball 2 - Brutal Deluxe (1990)(Bitmap Brothers)(GB)[t +2 Skid Row].adf", true),
        ("Turrican II - The Final Fight (1991)(Rainbow Arts)(DE)[!].adf", true),
        ("Turrican II - The Final Fight (1991)(Rainbow Arts)(GB)[b].adf", true),
        ("Zool (1992)(Gremlin)(GB)[!].adf", false)
    ];

    [Fact]
    public async Task DocumentationScreenshots_WhenRequested()
    {
        var outputDir = Environment.GetEnvironmentVariable("ROMSIEVE_DOC_CAPTURE_DIR");
        if (string.IsNullOrEmpty(outputDir) || Environment.GetEnvironmentVariable("ROMSIEVE_HEADLESS_SKIA") != "1")
        {
            return;
        }

        var (source, destination, dat) = CreateDocCollection();
        MainViewModel? vm = null;
        MainWindow? window = null;
        SortConfig? config = null;
        SortConfig? patchConfig = null;
        var patches = CreateDocPatches();

        await RunOnUiThreadAsync(() =>
        {
            vm = CreateViewModel();
            vm.Directories.SourceDir = source;
            vm.Directories.DestinationDir = destination;
            vm.Directories.DatFilePath = dat;
            vm.Directories.Pattern = "{publisher}/{title}/";
            vm.Priorities.Apply1G1RPreset("france");

            // The window of the patches comes from a simulation of its own, with a folder of patches, so that the
            // other screenshots do not change
            vm.Directories.PatchDir = patches;
            patchConfig = vm.BuildConfigUnchecked();
            vm.Directories.PatchDir = string.Empty;
            config = vm.BuildConfigUnchecked();
        });

        // The simulation runs out of the UI thread and without any open window, then its result is shown
        // (see the pitfall of the Headless tests)
        var core = new CoreTestServices("en");
        var result = await core.Processor.ExecuteAsync(config!, isDryRun: true);
        var patchResult = await core.Processor.ExecuteAsync(patchConfig!, isDryRun: true);

        await RunOnUiThreadAsync(() =>
        {
            window = new MainWindow(vm!) { Width = 1280, Height = 960 };
            window.Show();
            try
            {
                vm!.Execution.PlayRunForTests(config!, isDryRun: true, result);
                foreach (var (locale, folder) in new[] { ("en", outputDir), ("fr", Path.Combine(outputDir, "fr")) })
                {
                    vm.UiLocale = locale;
                    ShowSamplePaths(vm, dat, source);
                    // The sample paths replace the temporary folders the simulation ran with: the summary of the sort
                    // shows them as if the simulation had used them. No row is selected, since the detail panel would
                    // show the full temporary paths
                    vm.Execution.AdoptCurrentSettingsAsSimulatedForTests();
                    vm.SelectedPreviewItem = null;
                    Directory.CreateDirectory(folder);
                    foreach (var theme in new[] { UiTheme.Light, UiTheme.Dark })
                    {
                        vm.UiTheme = theme;
                        var suffix = theme == UiTheme.Dark ? "_dark" : string.Empty;

                        vm.Navigation.ShowResults();
                        HideSampleSourceIndicator(vm);
                        Settle(window!);
                        var frame = RenderWindow(window!);
                        Save(frame, null, Path.Combine(folder, $"window{suffix}.png"));
                        Save(frame, BoundsIn(window!, PreviewTabs(window!)), Path.Combine(folder, $"simulation_preview{suffix}.png"));
                        Save(frame, BoundsIn(window!, StatsBanner(window!)), Path.Combine(folder, $"stats_banner{suffix}.png"));

                        // View grouped by game, with a version chosen by hand in the first game. The game is
                        // recalculated with the destination of the simulation, under which its targets are shown
                        vm.Directories.DestinationDir = destination;
                        vm.PreviewTable.IsGroupedByGame = true;
                        vm.PreviewTable.Force1G1RWinner(vm.PreviewTable.AllPreviewItems.Single(r => r.SourceName == "Another World (1991)(Delphine)(GB)[!].adf"));
                        vm.SelectedPreviewItem = null;
                        Settle(window!);
                        frame = RenderWindow(window!);
                        Save(frame, BoundsIn(window!, PreviewTabs(window!)), Path.Combine(folder, $"simulation_grouped{suffix}.png"));
                        vm.PreviewTable.ClearAll1G1ROverrides();
                        vm.PreviewTable.IsGroupedByGame = false;
                        ShowSamplePaths(vm, dat, source);
                        vm.Execution.AdoptCurrentSettingsAsSimulatedForTests();

                        // The pages of the settings steps, down to the end of their content
                        foreach (var (step, image) in new[]
                                 {
                                     (WorkflowStep.Collection, "collection"),
                                     (WorkflowStep.Filters, "filters"),
                                     (WorkflowStep.Languages, "1g1r_settings"),
                                     (WorkflowStep.Output, "output_settings")
                                 })
                        {
                            // The output step shows the folder of the patched versions with the line of its preview, for
                            // this screenshot only: a subfolder of the folder of the original ROM, named in the language
                            var showsPatches = step == WorkflowStep.Output;
                            if (showsPatches)
                            {
                                vm.Directories.PatchDir = patches;
                                vm.Directories.PresetPatchedSubfolderCommand.Execute(null);
                                vm.Directories.Preview.Refresh();
                                UseWindowsSeparators(vm.Directories.Preview);

                                // The results are not shown out of date for an option of the screenshot
                                vm.Execution.AdoptCurrentSettingsAsSimulatedForTests();
                            }

                            vm.Navigation.CurrentStep = step;
                            HideSampleSourceIndicator(vm);
                            Settle(window!);
                            frame = RenderWindow(window!);
                            Save(frame, StepPageBounds(window!, step), Path.Combine(folder, $"{image}{suffix}.png"));
                            if (showsPatches)
                            {
                                vm.Directories.PatchedPattern = string.Empty;
                                vm.Directories.PatchDir = string.Empty;
                                vm.Directories.Preview.Refresh();
                                UseWindowsSeparators(vm.Directories.Preview);
                                vm.Execution.AdoptCurrentSettingsAsSimulatedForTests();
                            }
                        }

                        // The Source card with several sources: sample folders on other disks and a NAS. The sample paths
                        // are shown again afterwards, which stops the listing of these folders by the pattern preview
                        vm.Navigation.CurrentStep = WorkflowStep.Collection;
                        vm.Directories.SourceExists = _ => true;
                        vm.Directories.ExtraSourceDirs = [@"E:\Old collection\Amiga", @"\\NAS\Retro\Amiga\New"];
                        vm.Directories.SelectedSourceRow = vm.Directories.SourceRows[1];
                        HideSampleSourceIndicator(vm);
                        Settle(window!);
                        frame = RenderWindow(window!);
                        Save(frame, BoundsIn(window!, window!.FindControl<Border>("CardSource")!), Path.Combine(folder, $"collection_sources{suffix}.png"));
                        vm.Directories.ExtraSourceDirs = [];
                        vm.Directories.SourceExists = Directory.Exists;
                        ShowSamplePaths(vm, dat, source);
                        vm.Execution.AdoptCurrentSettingsAsSimulatedForTests();

                        var preferences = new PreferencesWindow { DataContext = vm.Preferences };
                        preferences.Show();
                        try
                        {
                            Settle(preferences);
                            Save(RenderWindow(preferences), null, Path.Combine(folder, $"preferences{suffix}.png"));
                        }
                        finally
                        {
                            preferences.Close();
                        }

                        // The window of the patches, on its own simulation: an IPS without CRC32 checked, with the
                        // ROMs its name proposes, then an IPS applied thanks to its readme
                        var patchesVm = new PatchesViewModel(
                            vm.Localization,
                            new HeadlessDialogService(),
                            new PatchNamingService(core.Patches),
                            new PatchLinkService(
                                // In the temporary folder of the collection, next to the patches
                                Path.Combine(Path.GetDirectoryName(patches)!, PatchLinkService.FileName),
                                core.ChecksumService,
                                core.CrcCache),
                            () => patchResult.Items,
                            () => patchResult.Stats,
                            () => patchConfig,
                            () => false,
                            () => Task.CompletedTask,
                            (_, _) => { });
                        patchesVm.Load();
                        while (patchesVm.Rows.Any(r => !r.FormsLoading.IsCompleted))
                        {
                            Dispatcher.UIThread.RunJobs();
                        }

                        var patchesWindow = new PatchesWindow { DataContext = patchesVm };
                        patchesWindow.Show();
                        try
                        {
                            Settle(patchesWindow);
                            Save(RenderWindow(patchesWindow), null, Path.Combine(folder, $"patches_window{suffix}.png"));
                        }
                        finally
                        {
                            patchesWindow.Close();
                        }
                    }
                }
            }
            finally
            {
                MainWindow.ApplyTheme(UiTheme.Light);
                window!.Close();
            }
        });

        // The Export menu with a DAT and before any simulation: the exports of the catalog alone are possible
        await RunOnUiThreadAsync(() =>
        {
            var menuViewModel = CreateViewModel();
            menuViewModel.Directories.DatFilePath = dat;
            var menuWindow = new MainWindow(menuViewModel) { Width = 1280, Height = 960 };
            menuWindow.Show();
            try
            {
                foreach (var (locale, folder) in new[] { ("en", outputDir), ("fr", Path.Combine(outputDir, "fr")) })
                {
                    menuViewModel.UiLocale = locale;
                    foreach (var theme in new[] { UiTheme.Light, UiTheme.Dark })
                    {
                        menuViewModel.UiTheme = theme;
                        var suffix = theme == UiTheme.Dark ? "_dark" : string.Empty;
                        var button = menuWindow.FindControl<DropDownButton>("BtnExportMenu")!;
                        Settle(menuWindow);
                        button.Flyout!.ShowAt(button);
                        Settle(menuWindow);
                        var menu = menuWindow.FindControl<MenuItem>("MenuExportCatalogAudit")!.FindAncestorOfType<MenuFlyoutPresenter>()!;

                        // With the button that opens it, just above or below
                        var region = BoundsIn(menuWindow, menu).Union(BoundsIn(menuWindow, button)).Inflate(8);
                        Save(RenderWindow(menuWindow), region, Path.Combine(folder, $"export_menu{suffix}.png"));
                        button.Flyout.Hide();
                    }
                }
            }
            finally
            {
                MainWindow.ApplyTheme(UiTheme.Light);
                menuWindow.Close();
            }
        });

        // The confirmations of the purge of a non-empty destination and of the undo of the last sort, as the real dialog
        // service shows them. Their messages are built with the keys and arguments of ExecutionViewModel
        // (ConfirmRealSortAsync, UndoLastSortAsync), with the sample paths of the other screenshots: a real run would
        // name the temporary folders of the test
        await RunOnUiThreadAsync(async () =>
        {
            var dialogViewModel = CreateViewModel();
            var dialogOwner = new MainWindow(dialogViewModel) { Width = 1280, Height = 960 };
            dialogOwner.Show();
            try
            {
                var dialogs = new AvaloniaDialogService(() => dialogOwner);
                foreach (var (locale, folder) in new[] { ("en", outputDir), ("fr", Path.Combine(outputDir, "fr")) })
                {
                    dialogViewModel.UiLocale = locale;
                    string Tr(string key, params (string, object?)[] args) => dialogViewModel.Localization.Tr(key, args);
                    const string sampleSource = @"D:\Retro\Amiga\Unsorted";
                    const string sampleDestination = @"D:\Retro\Amiga\Sorted";
                    var sortDate = new DateTime(2026, 12, 20, 21, 14, 0)
                        .ToString("g", System.Globalization.CultureInfo.GetCultureInfo(locale == "fr" ? "fr-FR" : "en-US"));
                    foreach (var theme in new[] { UiTheme.Light, UiTheme.Dark })
                    {
                        dialogViewModel.UiTheme = theme;
                        var suffix = theme == UiTheme.Dark ? "_dark" : string.Empty;
                        Settle(dialogOwner);
                        await CaptureDialogAsync(
                            () => dialogs.ShowConfirmationAsync(
                                Tr("dialog.dest_not_empty_title"),
                                Tr("dialog.dest_not_empty_html",
                                    ("dest_dir", sampleDestination),
                                    ("source_dir", sampleSource),
                                    ("mode_name", Tr("mode.copy")))),
                            Path.Combine(folder, $"purge_confirmation{suffix}.png"));
                        await CaptureDialogAsync(
                            () => dialogs.ShowConfirmationAsync(
                                Tr("undo.title"),
                                Tr("undo.confirm_html",
                                    ("date", sortDate),
                                    ("count", 1248),
                                    ("mode_name", Tr("mode.copy")),
                                    ("source_dir", sampleSource),
                                    ("dest_dir", sampleDestination))),
                            Path.Combine(folder, $"undo_confirmation{suffix}.png"));
                    }
                }
            }
            finally
            {
                MainWindow.ApplyTheme(UiTheme.Light);
                dialogOwner.Close();
            }

            async Task CaptureDialogAsync(Func<Task> show, string path)
            {
                var shown = show();
                var dialog = dialogOwner.OwnedWindows.Should().ContainSingle().Subject;
                try
                {
                    Settle(dialog);
                    Save(RenderWindow(dialog), null, path);
                }
                finally
                {
                    dialog.Close();
                }

                await shown;
            }
        });

        // The window of the audit of the catalog: the same DAT and options, audited without the source, a game left out
        // by 1G1R selected
        await RunOnUiThreadAsync(async () =>
        {
            var audit = new CatalogAuditViewModel(core.Processor, vm!.Localization, new HeadlessDialogService(), () => config!);
            await audit.StartAsync();
            await audit.FilterTask;
            try
            {
                foreach (var (locale, folder) in new[] { ("en", outputDir), ("fr", Path.Combine(outputDir, "fr")) })
                {
                    vm.UiLocale = locale;
                    audit.RefreshTranslations();
                    audit.SelectedGame = audit.Games.First(g => g.Status == FileStatus.Excluded && g.CriterionText.Length > 0);
                    foreach (var theme in new[] { UiTheme.Light, UiTheme.Dark })
                    {
                        MainWindow.ApplyTheme(theme);
                        var suffix = theme == UiTheme.Dark ? "_dark" : string.Empty;
                        var auditWindow = new CatalogAuditWindow { DataContext = audit, Width = 1180, Height = 700 };
                        auditWindow.Show();
                        try
                        {
                            Settle(auditWindow);
                            Save(RenderWindow(auditWindow), null, Path.Combine(folder, $"catalog_audit{suffix}.png"));
                        }
                        finally
                        {
                            auditWindow.Close();
                        }
                    }
                }
            }
            finally
            {
                MainWindow.ApplyTheme(UiTheme.Light);
            }
        });

        // The games of a torrent in the table: a version forced, a game unchecked, and a file the DAT does not know
        await RunOnUiThreadAsync(async () =>
        {
            var (torrent, torrentDat, _) = CreateDocTorrentSet();
            var torrentViewModel = CreateViewModel(new ConfigurableDialogService { OnPickOpenFile = (_, _, _) => torrent });
            torrentViewModel.Directories.DatFilePath = torrentDat;
            await torrentViewModel.Directories.DatLoadTask;
            torrentViewModel.Priorities.Apply1G1RPreset("france");
            var torrentWindow = new MainWindow(torrentViewModel) { Width = 1280, Height = 800 };
            torrentWindow.Show();
            try
            {
                await torrentViewModel.Torrent.OpenAsync();

                // Laid out before the language changes, as in the application: its texts would else keep their former width
                Settle(torrentWindow);
                PreviewItemViewModel Row(string game) => torrentViewModel.AllPreviewItems.Single(r => r.Item.DatGameName == game);
                torrentViewModel.Force1G1RWinner(Row("Night Harbor (USA)"));
                torrentViewModel.PartialSort.SetChecked([Row("Puzzle Orchard (Japan)")], false);
                torrentViewModel.SelectedPreviewItem = null;
                foreach (var (locale, folder) in new[] { ("en", outputDir), ("fr", Path.Combine(outputDir, "fr")) })
                {
                    torrentViewModel.UiLocale = locale;
                    foreach (var theme in new[] { UiTheme.Light, UiTheme.Dark })
                    {
                        torrentViewModel.UiTheme = theme;
                        Settle(torrentWindow);
                        Save(RenderWindow(torrentWindow), null, Path.Combine(folder, $"torrent_table{(theme == UiTheme.Dark ? "_dark" : string.Empty)}.png"));
                    }
                }
            }
            finally
            {
                MainWindow.ApplyTheme(UiTheme.Light);
                torrentWindow.Close();
            }
        });

        // The same torrent compared with a collection: games already there, two of them in a release that is not the best,
        // and a release the torrent lacks
        await RunOnUiThreadAsync(async () =>
        {
            var (torrent, torrentDat, collection) = CreateDocTorrentSet(withCollection: true);
            var comparedViewModel = CreateViewModel(new ConfigurableDialogService { OnPickOpenFile = (_, _, _) => torrent });
            comparedViewModel.Directories.SourceDir = collection;
            comparedViewModel.Directories.DatFilePath = torrentDat;
            await comparedViewModel.Directories.DatLoadTask;
            comparedViewModel.Priorities.Apply1G1RPreset("france");
            var comparedWindow = new MainWindow(comparedViewModel) { Width = 1280, Height = 800 };
            comparedWindow.Show();
            try
            {
                await comparedViewModel.Torrent.OpenAsync();
                await comparedViewModel.TorrentCollection.CompareWithSourcesAsync();
                comparedViewModel.TorrentCollection.SampleFoldersForTests = [@"D:\ROMs\Game Boy"];
                Settle(comparedWindow);
                comparedViewModel.SelectedPreviewItem = null;
                foreach (var (locale, folder) in new[] { ("en", outputDir), ("fr", Path.Combine(outputDir, "fr")) })
                {
                    comparedViewModel.UiLocale = locale;
                    comparedViewModel.TorrentCollection.RefreshTranslations();
                    foreach (var theme in new[] { UiTheme.Light, UiTheme.Dark })
                    {
                        comparedViewModel.UiTheme = theme;
                        Settle(comparedWindow);
                        Save(RenderWindow(comparedWindow), null, Path.Combine(folder, $"torrent_collection{(theme == UiTheme.Dark ? "_dark" : string.Empty)}.png"));
                    }
                }
            }
            finally
            {
                MainWindow.ApplyTheme(UiTheme.Light);
                comparedWindow.Close();
            }
        });

        // The window that sends the files chosen in a torrent to qBittorrent: a torrent it already has, with the files
        // of an earlier choice and a few others checked
        await RunOnUiThreadAsync(async () =>
        {
            using var tmp = new TempDirectoryFixture();
            var (torrentPath, selection, fake) = CreateDocTorrent(tmp);
            CreateQbittorrentService(tmp, fake).SaveConnection(QbittorrentConnection.Create(QbittorrentConnection.DefaultAddress));
            try
            {
                foreach (var (locale, folder) in new[] { ("en", outputDir), ("fr", Path.Combine(outputDir, "fr")) })
                {
                    vm!.UiLocale = locale;
                    var sending = new QbittorrentViewModel(
                        CreateQbittorrentService(tmp, fake),
                        new HeadlessDialogService(),
                        vm.Localization,
                        new QbittorrentSendRequest(torrentPath, selection, OneGameOneRomState.Active, null),
                        (_, _) => { });
                    foreach (var theme in new[] { UiTheme.Light, UiTheme.Dark })
                    {
                        MainWindow.ApplyTheme(theme);
                        var suffix = theme == UiTheme.Dark ? "_dark" : string.Empty;
                        var sendingWindow = new QbittorrentWindow { DataContext = sending };
                        sendingWindow.Show();
                        try
                        {
                            // The window connects by itself to the address kept
                            await WaitUntilAsync(() => sending is { IsBusy: false, TotalText.Length: > 0 });
                            Settle(sendingWindow);
                            Save(RenderWindow(sendingWindow), null, Path.Combine(folder, $"qbittorrent_window{suffix}.png"));
                        }
                        finally
                        {
                            sendingWindow.Close();
                        }
                    }
                }
            }
            finally
            {
                MainWindow.ApplyTheme(UiTheme.Light);
            }
        });
    }

    /// <summary>
    /// A torrent with an archive per release, of invented games, and its DAT, which lacks one of them; with
    /// <paramref name="withCollection"/>, a folder that holds some of these games, one in a release only the DAT has.
    /// </summary>
    private (string Torrent, string Dat, string Collection) CreateDocTorrentSet(bool withCollection = false)
    {
        const string onlyOwned = "Night Harbor (France)";
        static byte[] Rom(string name)
        {
            var data = new byte[262_144];
            Encoding.ASCII.GetBytes(name, data);
            return data;
        }

        string[] releases =
        [
            "Astro Miner (Europe) (En,Fr,De)", "Astro Miner (Japan)", "Astro Miner (USA)",
            "Castle Keeper (USA)", "Castle Keeper (USA) (Rev 1)",
            "Deep Reef (France)", "Deep Reef (Japan)",
            "Forest Run (Europe) (En,Fr)", "Forest Run (USA) (Beta)",
            "Moon Rally (World)",
            "Night Harbor (Europe)", "Night Harbor (USA)",
            "Puzzle Orchard (Japan)",
            "River Pilot (Europe) (En,Fr,De)", "River Pilot (USA)",
            "Sky Courier (France)", "Sky Courier (USA)"
        ];
        string[] known = withCollection ? [.. releases, onlyOwned] : releases;
        var dat = Path.Combine(_tempDir, "Nintendo - Game Boy.dat");
        File.WriteAllText(dat, $"""
            <?xml version="1.0"?>
            <datafile>
              <header><name>Nintendo - Game Boy</name><homepage>No-Intro</homepage></header>
            {string.Join('\n', known.Select(name => $"  <game name=\"{name}\"><description>{name}</description><rom name=\"{name}.gb\" size=\"262144\" crc=\"{Crc32.HashToUInt32(Rom(name)):x8}\"/></game>"))}
            </datafile>
            """);
        var torrent = Path.Combine(_tempDir, "Game Boy.torrent");
        File.WriteAllBytes(torrent, TorrentTestEncoder.Encode(TorrentTestEncoder.Torrent(
            "Game Boy",
            [.. releases.Append("Glacier Patrol (France)").Order(StringComparer.Ordinal)
                .Select((name, i) => TorrentTestEncoder.File(name + ".zip", 90_000 + (i * 7_919 % 140_000)))])));
        var collection = Directory.CreateDirectory(Path.Combine(_tempDir, "Game Boy (owned)")).FullName;
        if (withCollection)
        {
            foreach (var name in new[] { "Astro Miner (Europe) (En,Fr,De)", "Castle Keeper (USA)", "Moon Rally (World)", "River Pilot (USA)", "Sky Courier (France)", onlyOwned })
            {
                File.WriteAllBytes(Path.Combine(collection, name + ".gb"), Rom(name));
            }
        }

        return (torrent, dat, collection);
    }

    /// <summary>
    /// A torrent of a whole set with the files chosen in it, and a qBittorrent that has it, stopped, with a part of them
    /// checked and other files too, some of them unknown to the DAT.
    /// </summary>
    private static (string Path, TorrentSelectionResult Selection, FakeQbittorrent Fake) CreateDocTorrent(TempDirectoryFixture tmp)
    {
        const int count = 640;
        var path = tmp.GetFilePath("set.torrent");
        File.WriteAllBytes(path, TorrentTestEncoder.Encode(TorrentTestEncoder.Torrent(
            "Set",
            [.. Enumerable.Range(0, count).Select(i => TorrentTestEncoder.File($"Game {i:000} (Europe).zip", 90_000 + (i * 7_919 % 400_000)))])));
        var torrent = new TorrentReader().Read(path);

        // Out of 20 files, 8 chosen, 11 left out by 1G1R, and one unknown every other time
        static TorrentFileStatus StatusOf(int i) => (i % 20) switch
        {
            < 8 => TorrentFileStatus.Chosen,
            19 when i % 40 == 39 => TorrentFileStatus.Unknown,
            _ => TorrentFileStatus.Excluded
        };
        var selection = new TorrentSelectionResult(
            torrent,
            [.. torrent.Files.Select((f, i) => new TorrentFileChoice(f, StatusOf(i), Game: StatusOf(i) == TorrentFileStatus.Unknown ? null : $"Game {i:000} (Europe)"))],
            [],
            []);

        static bool IsChecked(int i) => StatusOf(i) switch
        {
            TorrentFileStatus.Chosen => i < 400,
            TorrentFileStatus.Unknown => i < 120,
            _ => i % 80 == 10
        };
        var fake = new FakeQbittorrent { DefaultSavePath = @"D:\Downloads", Folders = [@"D:\Downloads"] };
        fake.Torrents.Add(new FakeQbittorrent.TorrentState(
            torrent.InfoHashV1,
            "Set",
            [.. torrent.Files.Select((f, i) => new FakeQbittorrent.FileState("Set/" + f.FullPath, f.Size, IsChecked(i) ? 1 : 0))])
        {
            SavePath = fake.DefaultSavePath,
            State = "stoppedDL"
        });
        return (path, selection, fake);
    }

    /// <summary>Writes the sample collection, a duplicate and a non-conforming file, and the DAT of the collection.</summary>
    private (string Source, string Destination, string Dat) CreateDocCollection()
    {
        var root = Path.Combine(_tempDir, "doc");
        var source = Path.Combine(root, "Amiga (unsorted)");
        Directory.CreateDirectory(Path.Combine(source, "backup"));
        var games = new StringBuilder();
        // As in TOSEC DATs, one game per file, except the disks of a multi-disk game
        foreach (var group in DocCollection.GroupBy(f => DiskLabel().Replace(f.Name, string.Empty).Replace(".adf", string.Empty, StringComparison.Ordinal)))
        {
            var game = System.Security.SecurityElement.Escape(group.Key);
            games.Append($"  <game name=\"{game}\"><description>{game}</description>");
            foreach (var (name, present) in group)
            {
                var data = AdfImage(name);
                if (present)
                {
                    File.WriteAllBytes(Path.Combine(source, name), data);
                }

                games.Append($"<rom name=\"{System.Security.SecurityElement.Escape(name)}\" size=\"{data.Length}\" crc=\"{Crc32.HashToUInt32(data):x8}\"/>");
            }

            games.AppendLine("</game>");
        }

        File.Copy(Path.Combine(source, "Lemmings (1991)(Psygnosis)(FR)[!].adf"), Path.Combine(source, "backup", "Lemmings (1991)(Psygnosis)(FR)[!].adf"));
        File.WriteAllText(Path.Combine(source, "readme.txt"), "Downloaded from an old BBS");

        var dat = Path.Combine(root, "Commodore Amiga - Games (TOSEC).dat");
        File.WriteAllText(dat, $"""
            <?xml version="1.0"?>
            <datafile>
              <header><name>Commodore Amiga - Games</name><description>Commodore Amiga - Games (TOSEC)</description><version>2025-06-01</version><homepage>TOSEC</homepage></header>
            {games}</datafile>
            """);
        return (source, Path.Combine(root, "Amiga (sorted)"), dat);
    }

    /// <summary>
    /// The folder of patches of the window of the patches: two IPS without CRC32 in their name, which the simulation leaves
    /// out and whose names propose ROMs, and an IPS whose readme gives the CRC32 of its ROM.
    /// </summary>
    private string CreateDocPatches()
    {
        var patches = Path.Combine(_tempDir, "doc", "Patches");
        Directory.CreateDirectory(Path.Combine(patches, "Dune (T-En)"));
        byte[] Translate(string rom)
        {
            var data = AdfImage(rom);
            var translated = (byte[])data.Clone();
            translated[1024] ^= 0x5a;
            return PatchTestEncoder.IpsDiff(data, translated);
        }

        File.WriteAllBytes(Path.Combine(patches, "Lemmings (1991)(Psygnosis)[tr es].ips"), Translate("Lemmings (1991)(Psygnosis)(GB)[!].adf"));
        File.WriteAllBytes(Path.Combine(patches, "Pinball Dreams (1992)(21st Century)[h Turbo].ips"), Translate("Pinball Dreams (1992)(21st Century)(GB)[!].adf"));
        File.WriteAllBytes(Path.Combine(patches, "Dune (T-En)", "patch.ips"), Translate("Dune (1992)(Cryo)(FR)[!].adf"));
        var dune = AdfImage("Dune (1992)(Cryo)(FR)[!].adf");
        File.WriteAllText(Path.Combine(patches, "Dune (T-En)", "readme.txt"), $"Dune - English translation\nROM CRC32: {Crc32.HashToUInt32(dune):X8}\n");
        return patches;
    }

    /// <summary>A file of the size of an Amiga floppy disk image (880 KB), with a content of its own.</summary>
    private static byte[] AdfImage(string name)
    {
        var data = new byte[901_120];
        var seed = Encoding.UTF8.GetBytes(name);
        for (var i = 0; i < data.Length; i++)
        {
            data[i] = (byte)(seed[i % seed.Length] ^ (i / seed.Length));
        }

        return data;
    }

    /// <summary>
    /// Shows sample paths instead of the temporary folders of the test (which hold the name of the user), keeping the
    /// summary of the DAT read from the real file in the current language.
    /// </summary>
    private static void ShowSamplePaths(MainViewModel vm, string dat, string source)
    {
        var directories = vm.Directories;
        directories.DatFilePath = dat;

        // The summary comes from a read of the whole DAT off the UI thread, which ends on the UI thread
        while (!directories.DatLoadTask.IsCompleted)
        {
            Dispatcher.UIThread.RunJobs();
        }

        var (info, tone, detected) = (directories.DatInfoText, directories.DatInfoTone, directories.DetectedDatConvention);
        directories.SourceDir = @"D:\Retro\Amiga\Unsorted";
        directories.DestinationDir = @"D:\Retro\Amiga\Sorted";
        directories.DatFilePath = @"D:\Retro\DAT\Commodore Amiga - Games (TOSEC).dat";
        directories.DatInfoText = info;
        directories.DatInfoTone = tone;
        directories.UpdateConventionBadge(detected);

        // The pattern preview shows the files of the sample collection, at the sample destination, with the
        // separators of its Windows paths
        directories.Preview.ShowSourceFilesForTests(source);
        UseWindowsSeparators(directories.Preview);

        HideSampleSourceIndicator(vm);
    }

    /// <summary>The paths of the preview with the separators of the Windows paths of the sample collection.</summary>
    private static void UseWindowsSeparators(PatternPreviewViewModel preview)
    {
        preview.Examples.ReplaceAll(preview.Examples
            .Select(e => e with { TargetPath = e.TargetPath.Replace('/', '\\') })
            .ToList());
        preview.PatchedExampleText = preview.PatchedExampleText.Replace('/', '\\');
    }

    /// <summary>
    /// The sample source does not exist on this machine: the collection step would say so. Each change of step checks
    /// the source again, hence a call after each of them.
    /// </summary>
    private static void HideSampleSourceIndicator(MainViewModel vm) =>
        vm.Navigation.CollectionEntry.SetIndicator(StepIndicatorTone.None, string.Empty);

    [GeneratedRegex(@"\(Disk \d+ of \d+\)")]
    private static partial Regex DiskLabel();

    private static Control PreviewTabs(Window window) =>
        window.FindControl<AutoCompleteBox>("EditSearchPreview")!.FindAncestorOfType<TabControl>()!;

    private static Control StatsBanner(Window window) =>
        window.FindControl<ToggleButton>("ChipTotal")!.FindAncestorOfType<Border>()!;

    /// <summary>
    /// The page of a settings step, with the navigation on its left, cut below the end of its content (the languages
    /// step fills its page).
    /// </summary>
    private static Rect StepPageBounds(Window window, WorkflowStep step)
    {
        var page = window.FindControl<Border>($"Page{step}")!;
        var navigation = BoundsIn(window, window.FindControl<StackPanel>("NavigationPanel")!);
        var navigationHeight = BoundsIn(window, window.FindControl<ContentControl>("NavResults")!).Bottom - navigation.Y + 8;
        var bounds = BoundsIn(window, page);
        var height = page.Child is ScrollViewer { Content: Control content }
            ? content.Bounds.Height + page.Padding.Top + page.Padding.Bottom + 8
            // The languages step fills its page, its 1G1R card at the bottom: the whole page
            : bounds.Height;
        height = Math.Min(bounds.Height, Math.Max(height, navigationHeight));
        return new Rect(navigation.X, bounds.Y, bounds.Right - navigation.X, height);
    }

    private static Rect BoundsIn(Window window, Control control) =>
        new(control.TranslatePoint(default, window) ?? default, control.Bounds.Size);

    /// <summary>The whole window, at twice its size.</summary>
    private static RenderTargetBitmap RenderWindow(Window window)
    {
        var size = window.ClientSize;
        var bitmap = new RenderTargetBitmap(
            new PixelSize((int)(size.Width * DocScale), (int)(size.Height * DocScale)),
            new Vector(96 * DocScale, 96 * DocScale));
        bitmap.Render(window);
        return bitmap;
    }

    /// <summary>Saves the frame, or the region of it given in window coordinates.</summary>
    private static void Save(RenderTargetBitmap frame, Rect? region, string path)
    {
        if (region is not { } rect)
        {
            frame.Save(path);
            return;
        }

        using var crop = new RenderTargetBitmap(
            new PixelSize((int)(rect.Width * DocScale), (int)(rect.Height * DocScale)),
            new Vector(96 * DocScale, 96 * DocScale));
        using (var context = crop.CreateDrawingContext())
        {
            // The source rectangle is in pixels of the frame, the destination one in units of the crop
            var source = new Rect(rect.X * DocScale, rect.Y * DocScale, rect.Width * DocScale, rect.Height * DocScale);
            context.DrawImage(frame, source, new Rect(rect.Size));
        }

        crop.Save(path);
    }
}
