using System.Reflection;
using RomSieve.App.ViewModels;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using static RomSieve.Core.Tests.Fixtures.TorrentTestEncoder;

namespace RomSieve.App.Tests;

/// <summary>
/// A torrent open in place of the source: its games in the table, simulated and chosen as those of a source, without any
/// sort, until it is closed or another source is chosen.
/// </summary>
public sealed class TorrentSessionTests : IDisposable
{
    private const string Usa = "Space Quest (USA)";
    private const string France = "Space Quest (France)";
    private const string Puzzle = "Puzzle Time (Japan)";

    private readonly TempDirectoryFixture _tmp = new();
    private readonly CoreTestServices _services = new("fr");
    private readonly HeadlessDialogService _dialogs = new();

    public void Dispose() => _tmp.Dispose();

    [Fact]
    public async Task Open_ShouldShowTheGamesOfTheTorrent_WithNeitherSourceNorDestination()
    {
        var vm = await CreateAsync();

        await OpenAsync(vm, $"USA/{Usa}.zip", $"Europe/{France}.zip", $"{Puzzle}.zip", "Other Game (USA).zip");

        _dialogs.ShownMessages.Should().BeEmpty();
        vm.Torrent.IsOpen.Should().BeTrue();
        vm.Torrent.Title.Should().Be("Torrent : Roms");
        vm.Navigation.IsResultsShown.Should().BeTrue();
        vm.ActiveBottomTabIndex.Should().Be(0, "the games are in the table");
        vm.AllPreviewItems.Should().HaveCount(4);

        var kept = Row(vm, France);
        kept.Status.Should().Be(FileStatus.Valid);
        kept.SourceName.Should().Be($"{France}.zip", "the file of the torrent, not the ROM of the DAT");
        kept.TargetPathDisplay.Should().Be($"Europe/{France}.zip");
        kept.FullTargetPath.Should().Be($"Europe/{France}.zip");
        kept.SourcePathDisplay.Should().Be(France, "the game of the DAT");
        kept.Crc32Text.Should().Be("-", "nothing read the file");
        kept.DetailChecksumText.Should().BeEmpty();
        kept.TooltipText.Should().Contain("Taille : 100 o").And.NotContain("CRC32");
        Row(vm, Usa).Status.Should().Be(FileStatus.Excluded);

        var unknown = vm.AllPreviewItems.Single(r => r.SourceName == "Other Game (USA).zip");
        unknown.Status.Should().Be(FileStatus.Unmatched);
        unknown.CanBeSortChecked.Should().BeFalse();
        unknown.SourcePathDisplay.Should().BeEmpty("it is of no game of the DAT");

        vm.PreviewColumnHeaders[PreviewTableViewModel.TargetColumnIndex].Should().Be("Chemin dans le torrent");
        vm.PreviewTable.DetailSourceLabel.Should().Be("Jeu du DAT");
        vm.PreviewTable.DetailTargetLabel.Should().Be("Chemin dans le torrent");
        vm.PartialSort.FooterSummaryText.Should().Be("À télécharger : 2 fichiers (200 o)");
        vm.StatsBanner.VolumeText.Should().Be("Volume : 400 o → 200 o");
        vm.StatsBanner.DatStatsText.Should().Be("Complétude : 75.0% (3/4, par le nom)");
        vm.StatsBanner.DatStatsTooltip.Should().Be(_services.I18n.Tr("panel4.tooltip_dat_stats_torrent"));
        vm.StatsBanner.IsFat32WarningVisible.Should().BeFalse();
        vm.Navigation.CollectionEntry.IndicatorText.Should().Be("Torrent ouvert");
        vm.Navigation.OutputEntry.HasIndicator.Should().BeFalse("nothing is written there");
        vm.Navigation.ResultsEntry.IndicatorText.Should().Be("4 lignes");
        vm.Log.Entries.Should().Contain(e => e.FormattedLine.Contains("Torrent : Roms"));
    }

    [Fact]
    public async Task Open_ShouldWaitForADatThatNamesTheGames()
    {
        var vm = TestMainViewModel.Create(_dialogs, _tmp.GetFilePath("config.json"));
        vm.Torrent.OpenCommand.CanExecute(null).Should().BeFalse("no DAT is chosen");

        vm.Directories.DatFilePath = WriteDat();
        await vm.Directories.DatLoadTask;
        vm.Torrent.OpenCommand.CanExecute(null).Should().BeTrue();

        vm.Directories.SelectedNamingConvention = NamingConvention.Mame;
        vm.Torrent.OpenCommand.CanExecute(null).Should().BeFalse("a MAME set may hold the games of other sets");
    }

    [Fact]
    public async Task Open_FilesOfADisc_ShouldBeOneRowNamedByItsDescriptor()
    {
        var vm = await CreateAsync("""
            <game name="Star Racer (France)"><description>Star Racer (France)</description>
            <rom name="Star Racer (France).cue" size="100" crc="00000011"/>
            <rom name="Star Racer (France) (Track 1).bin" size="2000" crc="00000012"/>
            <rom name="Star Racer (France) (Track 2).bin" size="3000" crc="00000013"/></game>
            """);

        await OpenAsync(vm, ("Star Racer (France).sbi", 10), ("Star Racer (France) (Track 1).bin", 2000), ("Star Racer (France) (Track 2).bin", 3000), ("Star Racer (France).cue", 100));

        var row = vm.AllPreviewItems.Should().ContainSingle().Subject;
        row.SourceName.Should().Be("Star Racer (France).cue");
        row.RelatedCount.Should().Be(3);
        row.RelatedFilesBadge.Should().Be("+ 3 fichiers");
        row.RelatedFiles.Select(f => (f.Name, f.SizeText)).Should().Equal(
            ("Star Racer (France).sbi", "10 o"),
            ("Star Racer (France) (Track 1).bin", "1.95 Ko"),
            ("Star Racer (France) (Track 2).bin", "2.93 Ko"));
        row.TooltipText.Should().Contain("Taille : 4.99 Ko").And.Contain("• Star Racer (France).sbi (10 o)");
        vm.PartialSort.FooterSummaryText.Should().Be("À télécharger : 4 fichiers (4.99 Ko)");
    }

    [Fact]
    public async Task Open_AVersionTheTorrentLacks_ShouldBeToldInTheDetail()
    {
        var vm = await CreateAsync();

        await OpenAsync(vm, $"{Usa}.zip");

        var row = Row(vm, Usa);
        row.Status.Should().Be(FileStatus.Valid);
        row.DetailBetterVersionText.Should().Be($"{France}.sfc, absente du torrent");
        row.TooltipText.Should().Contain($"Meilleure version du DAT, absente du torrent : {France}.sfc");
    }

    [Fact]
    public async Task ChangedOption_ShouldMakeTheSimulationOutdated_ThenBeComparedOnTheSameRows()
    {
        var vm = await CreateAsync();
        vm.NoIntroFilters.ExcludeDevVersions = true;
        await OpenAsync(vm, $"{Usa}.zip", $"{France}.zip", $"{Puzzle} (Beta).zip");
        var beta = Row(vm, $"{Puzzle} (Beta)");
        beta.Status.Should().Be(FileStatus.Excluded);
        vm.Execution.IsSimulationCurrent.Should().BeTrue();

        vm.NoIntroFilters.ExcludeDevVersions = false;

        vm.Execution.IsSimulationCurrent.Should().BeFalse();
        vm.Navigation.ResultsEntry.IndicatorText.Should().Be("3 lignes, périmées");
        vm.PartialSort.FooterSummaryText.Should().BeEmpty();

        await vm.Execution.SimulateAsync();

        vm.PreviewTable.HasComparison.Should().BeTrue();
        vm.AllPreviewItems.Should().Contain(beta, "the row of a game keeps its place");
        beta.Status.Should().Be(FileStatus.Valid);
        beta.ChangeDescription.Should().Be("Modifié depuis la simulation précédente (avant : Exclu)");
        vm.PreviewTable.ChangedRowCount.Should().Be(1);
        vm.Execution.IsSimulationCurrent.Should().BeTrue();
    }

    [Fact]
    public async Task OptionsOfTheSortAlone_ShouldLeaveTheSimulationCurrent()
    {
        var vm = await CreateAsync();
        await OpenAsync(vm, $"{France}.zip");

        vm.Directories.DestinationDir = _tmp.GetFilePath("sorted");
        vm.Directories.SelectedTransferMode = TransferMode.Zip;

        vm.Execution.IsSimulationCurrent.Should().BeTrue("neither changes the files to download");
        vm.StatsBanner.VolumeText.Should().Be("Volume : 100 o → 100 o");
    }

    [Fact]
    public async Task ForcedVersion_ShouldBeTheOneToDownload_AndTheOneOfTheReport()
    {
        var vm = await CreateAsync();
        await OpenAsync(vm, (Usa + ".zip", 300), (France + ".zip", 100), (Puzzle + ".zip", 50));

        vm.Force1G1RWinner(Row(vm, Usa));

        Row(vm, Usa).Status.Should().Be(FileStatus.Valid);
        Row(vm, Usa).IsForcedWinner.Should().BeTrue();
        Row(vm, France).Status.Should().Be(FileStatus.Excluded);
        vm.Execution.IsSimulationCurrent.Should().BeTrue();
        vm.PartialSort.FooterSummaryText.Should().Be("À télécharger : 2 fichiers (350 o)");
        vm.StatsBanner.VolumeText.Should().Be("Volume : 450 o → 350 o");

        // A game unchecked is not downloaded
        vm.PartialSort.SetChecked([Row(vm, Puzzle)], false);
        vm.PartialSort.FooterSummaryText.Should().Be("À télécharger : 1 jeu (1 fichier) (300 o)");
        vm.StatsBanner.VolumeText.Should().Be("Volume : 450 o → 300 o (sélection)");
        Row(vm, Puzzle).SelectionText.Should().Be("Décochée : elle ne sera pas téléchargée");
        Row(vm, Usa).SelectionText.Should().Be("Cochée : elle sera téléchargée");

        vm.Export.ReportLabel.Should().Be("Rapport du torrent (CSV)...");
        var report = await ExportReportAsync(vm);
        report.Should().Contain(l => l.Contains(Usa + ".zip;300;chosen"))
            .And.Contain(l => l.Contains(France + ".zip;100;excluded"))
            .And.Contain(l => l.Contains(Puzzle + ".zip;50;excluded") && l.EndsWith("reason.torrent_not_wanted;;;"));

        // None at all is not every one
        vm.PartialSort.SetChecked(vm.AllPreviewItems, false);
        vm.PartialSort.FooterSummaryText.Should().Be("Cochez des jeux dans le tableau.");
        (await ExportReportAsync(vm)).Should().NotContain(l => l.Contains(";chosen;"));
    }

    [Fact]
    public async Task ForcedVersion_WithoutThe1G1R_ShouldTurnItOn()
    {
        var vm = await CreateAsync();
        vm.Priorities.OneGameOneRom = false;
        vm.Priorities.LanguagePriority.SetPriorityCodes([]);
        vm.Priorities.CountryPriority.SetPriorityCodes([]);
        await OpenAsync(vm, $"{Usa}.zip", $"{France}.zip");
        Row(vm, Usa).Status.Should().Be(FileStatus.Valid, "both versions are kept without the 1G1R");

        vm.Force1G1RWinner(Row(vm, Usa));

        vm.Priorities.OneGameOneRom.Should().BeTrue();
        Row(vm, France).Status.Should().Be(FileStatus.Excluded);
    }

    [Theory]
    [InlineData("romset.torrent")]
    [InlineData("console.xml")]
    public async Task Report_ShouldNeverReplaceTheTorrentNorTheDat(string file)
    {
        var vm = await CreateAsync();
        await OpenAsync(vm, $"{France}.zip");

        // A report always ends with .csv: files of that name are the ones to protect
        var path = _tmp.GetFilePath(file + ".csv");
        if (file.EndsWith(".xml", StringComparison.Ordinal))
        {
            System.IO.File.Copy(_tmp.GetFilePath("console.xml"), path);
            vm.Directories.DatFilePath = path;
            await vm.Directories.DatLoadTask;
            await vm.Execution.SimulateAsync();
        }
        else
        {
            System.IO.File.Copy(vm.Torrent.FilePath!, path);
            _dialogs.NextPickedOpenFile = path;
            await vm.Torrent.OpenAsync();
        }

        var before = await System.IO.File.ReadAllBytesAsync(path);
        _dialogs.NextPickedSaveFile = path;

        await vm.ExportReportAsync();

        _dialogs.ShownMessages.Should().ContainSingle().Which.Level.Should().Be("ERROR");
        (await System.IO.File.ReadAllBytesAsync(path)).Should().Equal(before);
    }

    [Fact]
    public async Task Exports_ThatDescribeACollection_ShouldSayWhyATorrentHasNone()
    {
        var vm = await CreateAsync();
        vm.Export.DatTooltip.Should().Be(_services.I18n.Tr("panel4.tooltip_export_dat"));

        await OpenAsync(vm, $"{France}.zip");

        vm.ExportReportCommand.CanExecute(null).Should().BeTrue();
        vm.ExportDatCommand.CanExecute(null).Should().BeFalse();
        vm.Export.DatTooltip.Should().Be(_services.I18n.Tr("panel4.tooltip_torrent_no_dat"));
        vm.ExportMissListCommand.CanExecute(null).Should().BeFalse();
        vm.Export.MissListTooltip.Should().Be(_services.I18n.Tr("panel4.tooltip_torrent_no_miss_list"));
        vm.ExportCatalogDatCommand.CanExecute(null).Should().BeTrue("it only reads the DAT");
        vm.Patches.OpenCommand.CanExecute(null).Should().BeFalse();
    }

    [Fact]
    public async Task RealSort_ShouldBeRefused_EvenWhenAskedDirectly()
    {
        var vm = await CreateAsync();
        var (source, destination) = CreateSource(vm);
        await OpenAsync(vm, $"{France}.zip", $"{Usa}.zip");

        vm.Execution.CanStartSort.Should().BeFalse();
        vm.Execution.StartSortCommand.CanExecute(null).Should().BeFalse();

        await vm.Execution.StartSortAsync();
        await vm.Execution.ExecuteOperationAsync(isDryRun: false);
        await vm.Execution.StartPartialSortAsync(new PartialSortRequest(vm.PartialSort.DisplayedSelection!, "Copier 1 fichier"));

        var refusal = _services.I18n.Tr("panel4.tooltip_torrent_no_sort");
        _dialogs.ShownMessages.Should().HaveCount(3).And.OnlyContain(m => m.Level == "WARN" && m.Message == refusal);

        // The buttons of the sort download, without sorting either: here the user cancels their first question
        _dialogs.NextChoiceResult = null;
        await vm.PartialSort.StartAsync();
        await vm.PartialSort.SortAllAsync();
        await vm.PartialSort.SortCheckedAsync();
        await vm.PartialSort.SortDisplayedAsync();
        _dialogs.ShownMessages.Skip(3).Should().HaveCount(4).And.OnlyContain(m => m.Level == "CHOICE");
        Directory.Exists(destination).Should().BeFalse("nothing is written");
        Directory.GetFiles(source).Should().ContainSingle();
        vm.AllPreviewItems.Should().HaveCount(2, "the table still shows the torrent");
        vm.Execution.IsSimulationCurrent.Should().BeTrue();
    }

    [Fact]
    public async Task Close_ShouldGoBackToTheSource_WithNothingLeftOfTheTorrent()
    {
        var vm = await CreateAsync();
        var (_, destination) = CreateSource(vm);
        await OpenAsync(vm, $"{France}.zip", $"{Usa}.zip");
        vm.Force1G1RWinner(Row(vm, Usa));
        vm.PartialSort.SetChecked(vm.AllPreviewItems, false);

        vm.Torrent.CloseCommand.Execute(null);

        vm.Torrent.IsOpen.Should().BeFalse();
        vm.Torrent.CloseCommand.CanExecute(null).Should().BeFalse();
        vm.AllPreviewItems.Should().BeEmpty();
        vm.HasManual1G1ROverrides.Should().BeFalse();
        vm.Execution.LastItems.Should().BeEmpty();
        vm.Execution.LastStats.Should().BeNull();
        vm.Execution.IsSimulationCurrent.Should().BeFalse();
        vm.StatsBanner.IsDatStatsVisible.Should().BeFalse();
        vm.StatsBanner.IsSelectionChipVisible.Should().BeFalse();
        vm.ExportReportCommand.CanExecute(null).Should().BeFalse();
        vm.Export.ReportLabel.Should().Be(_services.I18n.Tr("panel4.btn_export"));
        vm.PreviewColumnHeaders[PreviewTableViewModel.TargetColumnIndex].Should().Be("Chemin cible calculé");
        vm.PreviewTable.DetailSourceLabel.Should().Be("Fichier source");
        vm.Navigation.CollectionEntry.HasIndicator.Should().BeFalse();

        await vm.Execution.SimulateAsync();

        vm.AllPreviewItems.Should().ContainSingle().Which.TargetPathDisplay.Should().NotBeEmpty();
        vm.PreviewTable.HasComparison.Should().BeFalse("the rows of a torrent are not those of a source");
        vm.StatsBanner.DatStatsTooltip.Should().Be(_services.I18n.Tr("panel4.tooltip_dat_stats"));
        vm.Execution.StartSortCommand.CanExecute(null).Should().BeTrue();

        await vm.Execution.StartSortAsync();
        Directory.GetFiles(destination, "*", SearchOption.AllDirectories).Should().NotBeEmpty();
    }

    [Fact]
    public async Task Open_AfterASimulationOfTheSource_ShouldForgetItAndItsChoices()
    {
        var vm = await CreateAsync();
        CreateSource(vm);
        await vm.Execution.SimulateAsync();
        vm.Force1G1RWinner(vm.AllPreviewItems.Single());
        vm.HasManual1G1ROverrides.Should().BeTrue();

        await OpenAsync(vm, $"{France}.zip", $"{Usa}.zip");

        vm.HasManual1G1ROverrides.Should().BeFalse();
        vm.PreviewTable.HasComparison.Should().BeFalse();
        Row(vm, France).Status.Should().Be(FileStatus.Valid);
    }

    [Fact]
    public async Task Open_AnotherTorrent_ShouldReplaceTheFirst()
    {
        var vm = await CreateAsync();
        await OpenAsync(vm, $"{France}.zip", $"{Usa}.zip");
        vm.Force1G1RWinner(Row(vm, Usa));

        await OpenAsync(vm, $"{France}.zip", $"{Usa}.zip", $"{Puzzle}.zip");

        vm.AllPreviewItems.Should().HaveCount(3);
        vm.HasManual1G1ROverrides.Should().BeFalse("they were made for the other torrent");
        vm.PreviewTable.HasComparison.Should().BeFalse();
    }

    [Fact]
    public async Task AnotherSource_ShouldCloseTheTorrent()
    {
        var vm = await CreateAsync();
        await OpenAsync(vm, $"{France}.zip");

        vm.Directories.SourceDir = _tmp.CreateSubdirectory("roms");

        vm.Torrent.IsOpen.Should().BeFalse();
        vm.AllPreviewItems.Should().BeEmpty();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Profile_ShouldCloseTheTorrentOnlyWhenItChangesTheSource(bool changesTheSource)
    {
        var vm = await CreateAsync();
        CreateSource(vm);
        _dialogs.NextPickedSaveFile = _tmp.GetFilePath("autre.json");
        await vm.Profiles.SaveProfileAsync();
        if (changesTheSource)
        {
            vm.Directories.SourceDir = _tmp.CreateSubdirectory("other");
        }

        await OpenAsync(vm, $"{France}.zip");
        _dialogs.NextPickedOpenFile = _tmp.GetFilePath("autre.json");
        await vm.Profiles.LoadProfileAsync();

        vm.Torrent.IsOpen.Should().Be(!changesTheSource);
        vm.AllPreviewItems.Should().HaveCount(changesTheSource ? 0 : 1);
    }

    [Fact]
    public async Task Torrent_ShouldLeaveNoTraceInTheConfigurationNorInTheProfiles()
    {
        var vm = await CreateAsync();
        var before = vm.ToConfigurationDictionary();

        await OpenAsync(vm, $"{France}.zip");
        await vm.SaveConfigurationAsync();
        _dialogs.NextPickedSaveFile = _tmp.GetFilePath("profil.json");
        await vm.Profiles.SaveProfileAsync();

        vm.ToConfigurationDictionary().Should().BeEquivalentTo(before);
        var written = Directory.GetFiles(_tmp.Path, "*.json", SearchOption.AllDirectories)
            .Where(f => !f.Contains("cache", StringComparison.Ordinal))
            .ToList();
        written.Should().HaveCountGreaterThanOrEqualTo(2, "the configuration and the profile");
        foreach (var file in written)
        {
            (await System.IO.File.ReadAllTextAsync(file)).Should().NotContain("romset.torrent").And.NotContain("Roms\"");
        }
    }

    [Fact]
    public async Task Open_AFileThatIsNoTorrent_OrNone_ShouldLeaveWhatIsShown()
    {
        var vm = await CreateAsync();
        await OpenAsync(vm, $"{France}.zip");
        var torrent = vm.Torrent.Torrent;

        _dialogs.NextPickedOpenFile = null;
        await vm.Torrent.OpenAsync();
        _dialogs.ShownMessages.Should().BeEmpty();

        _dialogs.NextPickedOpenFile = _tmp.WriteText("faux.torrent", "not a torrent");
        await vm.Torrent.OpenAsync();

        var (level, title, message) = _dialogs.ShownMessages.Should().ContainSingle().Subject;
        (level, title).Should().Be(("ERROR", "Torrent illisible"));
        message.Should().Contain("faux.torrent").And.Contain(_services.I18n.Tr("torrent.not_a_torrent"));
        vm.Torrent.Torrent.Should().BeSameAs(torrent);
        vm.AllPreviewItems.Should().ContainSingle();
    }

    [Theory]
    [InlineData("")]
    [InlineData("gone.xml")]
    public async Task Simulate_WithoutItsDat_ShouldSayIt(string dat)
    {
        var vm = await CreateAsync();
        await OpenAsync(vm, $"{France}.zip");

        vm.Directories.DatFilePath = dat.Length == 0 ? dat : _tmp.GetFilePath(dat);
        await vm.Directories.DatLoadTask;
        await vm.Execution.SimulateAsync();

        _dialogs.ShownMessages.Should().ContainSingle().Which.Message.Should().Contain(
            dat.Length == 0 ? _services.I18n.Tr("torrent.dat_needed") : dat);
        vm.Execution.IsSimulationCurrent.Should().BeFalse();
    }

    [Fact]
    public async Task ALotOfDats_ShouldNameTheDatOfEachGame()
    {
        var vm = await CreateAsync();
        var lot = _tmp.CreateSubdirectory("lot");
        System.IO.File.Copy(_tmp.GetFilePath("console.xml"), Path.Combine(lot, "console.xml"));
        System.IO.File.WriteAllText(Path.Combine(lot, "handheld.xml"), Dat("Nintendo - Game Boy", """
            <game name="Brick Fall (World)"><description>Brick Fall (World)</description><rom name="Brick Fall (World).gb" size="32" crc="00000021"/></game>
            """));
        vm.Directories.DatFilePath = lot;
        await vm.Directories.DatLoadTask;

        await OpenAsync(vm, $"SNES/{France}.zip", "GB/Brick Fall (World).zip");

        Row(vm, France).DatDisplay.Should().Be("Nintendo - Super Nintendo Entertainment System");
        Row(vm, "Brick Fall (World)").DatDisplay.Should().Be("Nintendo - Game Boy");
        vm.PreviewTable.HasDatFilter.Should().BeTrue();
        vm.StatsBanner.DatStatsTooltip.Should().Contain("Nintendo - Game Boy : 100.0 % (1/1), 1 jeux trouvés");
    }

    [Fact]
    public async Task LanguageChange_ShouldTranslateWhatIsSaidOfTheTorrent()
    {
        var vm = await CreateAsync();
        await OpenAsync(vm, $"{Usa}.zip");

        vm.UiLocale = "en";

        vm.Torrent.Title.Should().Be("Torrent: Roms");
        vm.PreviewColumnHeaders[PreviewTableViewModel.TargetColumnIndex].Should().Be("Path in the Torrent");
        vm.PreviewTable.DetailSourceLabel.Should().Be("Game of the DAT");
        vm.PartialSort.FooterSummaryText.Should().Be("To download: 1 file (100 B)");
        vm.Export.ReportLabel.Should().Be("Torrent Report (CSV)...");
        Row(vm, Usa).DetailBetterVersionText.Should().EndWith("not in the torrent");
    }

    [Fact]
    public async Task Stop_ShouldEndTheSimulationOfTheTorrent_WhichNothingClosesMeanwhile()
    {
        var processor = DispatchProxy.Create<ISortProcessorService, WaitingProcessor>();
        var directories = new DirectoriesViewModel(
            _services.I18n, _dialogs, _services.DatService, _services.NoIntroParser, _services.Organizer, _services.MameParser, _services.Frontends, TimeSpan.Zero)
        {
            DatFilePath = WriteDat()
        };
        await directories.DatLoadTask;
        ExecutionViewModel execution = null!;
        var session = new TorrentSessionViewModel(
            new TorrentReader(), _dialogs, _services.I18n, () => true, () => execution.IsRunning, () => execution.SimulateAsync());
        SortSettings Settings()
        {
            var settings = new SortSettings();
            directories.WriteTo(settings);
            return settings;
        }

        execution = new ExecutionViewModel(
            processor,
            new OperationJournalService(_tmp.CreateSubdirectory("journals"), _services.ChecksumService, _services.CrcCache),
            _dialogs,
            _services.I18n,
            directories,
            new LogViewModel(_services.I18n),
            () => SortSettingsSerializer.ToSortConfig(Settings()),
            Settings,
            () => Task.CompletedTask,
            _ => { },
            _tmp.CreateSubdirectory("logs"),
            () => session.Torrent);
        var cancelled = false;
        execution.RunCancelled += (_, _) => cancelled = true;
        _dialogs.NextPickedOpenFile = WriteTorrent(($"{France}.zip", 100));

        var opening = session.OpenAsync();
        await ((WaitingProcessor)(object)processor).Started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        execution.IsRunning.Should().BeTrue();
        session.CanOpen.Should().BeFalse();
        session.Close();
        session.IsOpen.Should().BeTrue("the run still reads it");

        execution.Stop();
        await opening.WaitAsync(TimeSpan.FromSeconds(30));

        cancelled.Should().BeTrue();
        execution.IsRunning.Should().BeFalse();
        execution.LastTorrentSimulation.Should().BeNull();
        execution.IsSimulationCurrent.Should().BeFalse();
        session.IsOpen.Should().BeTrue("it can be simulated again");
        session.CanClose.Should().BeTrue();
        _dialogs.ShownMessages.Should().BeEmpty();
    }

    // The interface with a DAT, the 1G1R and France first
    private async Task<MainViewModel> CreateAsync(string? games = null)
    {
        var vm = TestMainViewModel.Create(_dialogs, _tmp.GetFilePath("config.json"));
        vm.Directories.DatFilePath = WriteDat(games);
        await vm.Directories.DatLoadTask;
        vm.Priorities.OneGameOneRom = true;
        vm.Priorities.LanguagePriority.SetPriorityCodes(["fr"]);
        vm.Priorities.CountryPriority.SetPriorityCodes(["FR"]);
        return vm;
    }

    private Task OpenAsync(MainViewModel vm, params string[] files) => OpenAsync(vm, [.. files.Select(f => (f, 100L))]);

    private Task OpenAsync(MainViewModel vm, params (string Path, long Size)[] files)
    {
        _dialogs.NextPickedOpenFile = WriteTorrent(files);
        return vm.Torrent.OpenAsync();
    }

    private static PreviewItemViewModel Row(MainViewModel vm, string game) => vm.AllPreviewItems.Single(r => r.Item.DatGameName == game);

    private async Task<string[]> ExportReportAsync(MainViewModel vm)
    {
        var path = _tmp.GetFilePath("rapport.csv");
        _dialogs.NextPickedSaveFile = path;
        await vm.ExportReportAsync();
        _dialogs.ShownMessages.Should().OnlyContain(m => m.Level == "INFO");
        return await System.IO.File.ReadAllLinesAsync(path);
    }

    // A source of one ROM of the DAT, and a destination not created yet
    private (string Source, string Destination) CreateSource(MainViewModel vm)
    {
        var source = _tmp.CreateSubdirectory("source");
        System.IO.File.WriteAllBytes(Path.Combine(source, $"{Usa}.sfc"), new byte[16]);
        vm.Directories.SourceDir = source;
        vm.Directories.DestinationDir = _tmp.GetFilePath("sorted");
        return (source, vm.Directories.DestinationDir);
    }

    private string WriteDat(string? games = null) => _tmp.WriteText("console.xml", Dat("Nintendo - Super Nintendo Entertainment System", games ?? $"""
        <game name="{Usa}"><description>{Usa}</description><rom name="{Usa}.sfc" size="16" crc="ecbb4b55"/></game>
        <game name="{France}" cloneof="{Usa}"><description>{France}</description><rom name="{France}.sfc" size="17" crc="00000002"/></game>
        <game name="{Puzzle}"><description>{Puzzle}</description><rom name="{Puzzle}.sfc" size="18" crc="00000003"/></game>
        <game name="{Puzzle} (Beta)" cloneof="{Puzzle}"><description>{Puzzle} (Beta)</description><rom name="{Puzzle} (Beta).sfc" size="19" crc="00000004"/></game>
        """));

    private static string Dat(string name, string games) => $"""
        <?xml version="1.0"?>
        <datafile>
        <header><name>{name}</name><homepage>No-Intro</homepage></header>
        {games}
        </datafile>
        """;

    private string WriteTorrent(params (string Path, long Size)[] files)
    {
        var path = _tmp.GetFilePath("romset.torrent");
        System.IO.File.WriteAllBytes(path, Encode(Torrent("Roms", [.. files.Select(f => TorrentTestEncoder.File(f.Path, f.Size))])));
        return path;
    }

    /// <summary>A processor whose simulation of a torrent waits until it is stopped.</summary>
    public class WaitingProcessor : DispatchProxy
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == nameof(ISortProcessorService.SimulateTorrentAsync)
                ? WaitAsync(args!.OfType<CancellationToken>().Single())
                : throw new NotSupportedException(targetMethod?.Name);

        private async Task<TorrentSimulation> WaitAsync(CancellationToken cancellationToken)
        {
            Started.SetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException();
        }
    }
}
