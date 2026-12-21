using Avalonia.Threading;
using RomSieve.App.ViewModels;
using RomSieve.Core.Models;
using RomSieve.Core.Tests.Fixtures;
using static RomSieve.Core.Tests.Fixtures.TorrentTestEncoder;
using File = System.IO.File;

namespace RomSieve.App.Tests;

/// <summary>
/// "Download…", in place of the sort button while a torrent is open: what it takes of the table, its questions, the files
/// written or sent, the outcome told.
/// </summary>
public sealed class TorrentDownloadTests : IDisposable
{
    private const int Aria2 = 0;
    private const int Paths = 1;
    private const int Qbittorrent = 2;
    private const int WithReport = 0;
    private const int WithoutReport = 1;
    private const string Usa = "Space Quest (USA)";
    private const string France = "Space Quest (France)";
    private const string Puzzle = "Puzzle Time (Japan)";
    private const string Beta = "Puzzle Time (Japan) (Beta)";

    private readonly TempDirectoryFixture _tmp = new();
    private readonly CoreTestServices _services = new("fr");
    private readonly HeadlessDialogService _dialogs = new();

    public void Dispose() => _tmp.Dispose();

    private string ListPath => _tmp.GetFilePath("liste.txt");

    private string ReportPath => _tmp.GetFilePath("liste.csv");

    [Fact]
    public async Task ForAria2WithAReport_ShouldWriteBothAndTellTheNumbers()
    {
        var vm = await OpenAsync($"{Usa}.zip", $"{France}.zip", $"{Puzzle}.zip", "Readme.txt");
        Answer(Aria2, WithReport);

        vm.PartialSort.StartButtonText.Should().Be("Télécharger…");
        vm.PartialSort.StartButtonTooltip.Should().Be(_services.I18n.Tr("panel4.tooltip_download"));
        vm.PartialSort.IsStartPutForward.Should().BeTrue();
        vm.PartialSort.StartCommand.CanExecute(null).Should().BeTrue();
        await vm.PartialSort.StartCommand.ExecuteAsync(null);

        (await File.ReadAllLinesAsync(ListPath)).Should().Equal(vm.Torrent.FilePath, "  select-file=2-3");
        File.Exists(ReportPath).Should().BeTrue();
        var (level, title, message) = _dialogs.ShownMessages.Should().HaveCount(3).And.Subject.Last();
        level.Should().Be("INFO");
        title.Should().Be("Liste écrite");
        message.Should().Contain("Fichiers à télécharger : 2 sur 4")
            .And.Contain("• Écartés par les filtres ou le 1G1R : 1")
            .And.Contain("• Inconnus du DAT, non choisis : 1")
            .And.Contain($"Liste des fichiers à télécharger écrite : {ListPath}")
            .And.Contain(ReportPath)
            .And.Contain($"aria2c --input-file=\"{ListPath}\"");
        message.Should().NotContain("Taille différente", "there is none")
            .And.NotContain("Versions forcées", "none was");
        vm.Torrent.IsOpen.Should().BeTrue();
        vm.AllPreviewItems.Should().HaveCount(4, "the choice stays in the table");
        vm.PartialSort.StartCommand.CanExecute(null).Should().BeTrue("it can be given again");
        vm.Log.Entries.TakeLast(2).Select(e => e.Source).Should().Equal(
            LocalizedMessage.Create("log.torrent_selection_written", ("path", ListPath)),
            LocalizedMessage.Create("log.torrent_report_written", ("path", ReportPath)));
    }

    [Fact]
    public async Task AsPathsWithoutReport_ShouldWriteTheListAlone()
    {
        var vm = await OpenAsync($"{Usa}.zip", $"{France}.zip");
        Answer(Paths, WithoutReport, _tmp.GetFilePath("liste"));

        await vm.PartialSort.StartAsync();

        (await File.ReadAllLinesAsync(ListPath)).Should().Equal($"{France}.zip");
        File.Exists(ReportPath).Should().BeFalse();
        _dialogs.ShownMessages[^1].Message.Should().NotContain("aria2c");
    }

    [Fact]
    public async Task ReportAlreadyThere_ShouldBeSaidBeforeItIsReplaced()
    {
        _tmp.WriteText("liste.csv", "mine");
        var vm = await OpenAsync($"{Usa}.zip");
        Answer(Aria2, WithoutReport);

        await vm.PartialSort.StartAsync();

        _dialogs.ShownMessages[1].Message.Should().Be(_services.I18n.Tr("dialog.torrent_report_choice_replace", ("path", ReportPath)));
        (await File.ReadAllTextAsync(ReportPath)).Should().Be("mine");
    }

    [Theory]
    [InlineData("use")]
    [InlineData("list")]
    [InlineData("report")]
    public async Task QuestionCancelled_ShouldChangeNothing(string cancelled)
    {
        var vm = await OpenAsync($"{Usa}.zip");
        var logCount = vm.Log.Entries.Count;
        Answer(cancelled == "use" ? null : Aria2, cancelled == "report" ? null : WithReport);
        if (cancelled == "list")
        {
            _dialogs.NextPickedSaveFile = null;
        }

        await vm.PartialSort.StartAsync();

        File.Exists(ListPath).Should().BeFalse();
        _dialogs.ShownMessages.Should().HaveCount(cancelled == "report" ? 2 : 1).And.OnlyContain(m => m.Level == "CHOICE");
        vm.Log.Entries.Should().HaveCount(logCount);
        vm.Execution.IsSimulationCurrent.Should().BeTrue();
    }

    [Theory]
    [InlineData("Other Game (Demo).zip", "log.torrent_nothing_recognized")]
    [InlineData($"{Beta}.zip", "log.torrent_nothing_chosen")]
    public async Task NoFileToDownload_ShouldSayWhyBeforeAnyQuestion(string file, string reason)
    {
        var vm = await OpenAsync(file);

        await vm.PartialSort.StartAsync();

        var (level, title, message) = _dialogs.ShownMessages.Should().ContainSingle().Subject;
        (level, title).Should().Be(("WARN", "Aucun fichier à télécharger"));
        message.Should().StartWith(_services.I18n.Tr(reason)).And.Contain("Fichiers à télécharger : 0 sur 1");
    }

    [Theory]
    [InlineData("as proposed", "  select-file=1-2,4")]
    [InlineData("unchecked", "  select-file=1,4")]
    [InlineData("another", "  select-file=1-4")]
    [InlineData("cancelled", null)]
    public async Task UnknownFilesTheOptionsKeep_ShouldBeShownToCheck(string answer, string? selection)
    {
        var vm = await OpenAsync($"{France}.zip", "Renamed Game (France).zip", "Renamed Game (USA).zip", $"{Puzzle}.zip");
        Answer(Aria2, WithoutReport);
        _dialogs.OnShowTorrentUnknown = unknown =>
        {
            File.Exists(ListPath).Should().BeFalse("nothing is written before the files are checked");
            unknown.GoOnText.Should().Be("Écrire la liste");
            unknown.Rows.Should().ContainSingle().Which.IsChecked.Should().BeTrue();
            switch (answer)
            {
                case "unchecked":
                    unknown.UncheckShown();
                    break;
                case "another":
                    unknown.Shown = TorrentUnknownShown.Others;
                    unknown.CheckShown();
                    break;
            }

            return Task.FromResult(answer != "cancelled");
        };

        await vm.PartialSort.StartAsync();

        _dialogs.ShownTorrentUnknowns.Should().ContainSingle();
        if (selection is null)
        {
            File.Exists(ListPath).Should().BeFalse();
            _dialogs.ShownMessages.Should().HaveCount(2, "cancelling the window cancels the download");
            vm.Log.Entries.Should().Contain(e => e.FormattedLine.Contains(_services.I18n.Tr("log.torrent_cancelled")));
        }
        else
        {
            (await File.ReadAllLinesAsync(ListPath))[1].Should().Be(selection);
            _dialogs.ShownMessages[^1].Level.Should().Be("INFO");
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnlyUnknownFilesToPropose_ShouldStillBeShown(bool isChecked)
    {
        var vm = await OpenAsync($"{Beta}.zip", "Renamed Game (France).zip"); // The options leave out the only game of the DAT
        Answer(Paths, WithoutReport);
        _dialogs.OnShowTorrentUnknown = unknown =>
        {
            if (!isChecked)
            {
                unknown.UncheckShown();
            }

            return Task.FromResult(true);
        };

        await vm.PartialSort.StartAsync();

        _dialogs.ShownTorrentUnknowns.Should().ContainSingle();
        File.Exists(ListPath).Should().Be(isChecked);
        _dialogs.ShownMessages[^1].Level.Should().Be(isChecked ? "INFO" : "WARN");
    }

    [Fact]
    public Task Windows_ShouldBeShownOnTheUiThread() => HeadlessTestSession.RunOnUiThreadAsync(async () =>
    {
        var vm = await OpenAsync($"{France}.zip", "Renamed Game (France).zip");
        var shown = new List<bool>();
        _dialogs.OnShowTorrentUnknown = _ =>
        {
            shown.Add(Dispatcher.UIThread.CheckAccess());
            return Task.FromResult(true);
        };
        _dialogs.OnMessageShown = () => shown.Add(Dispatcher.UIThread.CheckAccess());
        Answer(Aria2, WithoutReport);

        await vm.PartialSort.StartAsync();

        shown.Should().Equal(true, true);
        File.Exists(ListPath).Should().BeTrue();
    });

    [Fact]
    public async Task WithoutProposedFile_ShouldNotShowTheUnknownOnes()
    {
        var vm = await OpenAsync($"{France}.zip", "Readme.txt");
        Answer(Aria2, WithoutReport);

        await vm.PartialSort.StartAsync();

        _dialogs.ShownTorrentUnknowns.Should().BeEmpty();
    }

    [Theory]
    [InlineData("directory")]
    [InlineData("torrent")]
    public async Task ListThatCannotBeWritten_ShouldBeSaid(string target)
    {
        var vm = await OpenAsync($"{France}.zip");
        var path = ListPath;
        if (target == "directory")
        {
            Directory.CreateDirectory(path);
        }
        else
        {
            // A torrent whose name ends as a list
            File.Copy(vm.Torrent.FilePath!, path);
            _dialogs.NextPickedOpenFile = path;
            await vm.Torrent.OpenAsync();
        }

        Answer(Aria2, WithReport);
        await vm.PartialSort.StartAsync();

        _dialogs.ShownMessages[^1].Level.Should().Be("ERROR");
        _dialogs.ShownMessages[^1].Message.Should().Contain(path);
        File.Exists(ReportPath).Should().BeFalse();
        if (target == "torrent")
        {
            (await File.ReadAllBytesAsync(path)).Should().Equal(await File.ReadAllBytesAsync(_tmp.GetFilePath("console.torrent")));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ForQbittorrent_ShouldShowItsWindowAfterTheUnknownFilesAndWriteNothing(bool goesOn)
    {
        var vm = await OpenAsync($"{France}.zip", "Renamed Game (France).zip", "Renamed Game (USA).zip", $"{Beta}.zip");
        Answer(Qbittorrent, null);
        var before = Directory.GetFiles(_tmp.Path, "*", SearchOption.AllDirectories);
        _dialogs.OnShowTorrentUnknown = unknown =>
        {
            _dialogs.ShownQbittorrents.Should().BeEmpty();
            unknown.GoOnText.Should().Be("Continuer");
            unknown.Shown = TorrentUnknownShown.Others;
            unknown.CheckShown();
            return Task.FromResult(goesOn);
        };
        _dialogs.OnShowQbittorrent = async window =>
        {
            window.SummaryText.Should().StartWith("Fichiers à télécharger : 3 sur 4");
            window.NeedsCloseConfirmation.Should().BeTrue("a box was changed by hand");
            await window.ConfirmCloseAsync();
        };

        await vm.PartialSort.StartAsync();

        _dialogs.ShownTorrentUnknowns.Should().ContainSingle();
        _dialogs.ShownQbittorrents.Should().HaveCount(goesOn ? 1 : 0);
        _dialogs.ShownMessages.Select(m => m.Level).Should().Equal(goesOn ? ["CHOICE", "CONFIRM"] : ["CHOICE"]);
        if (goesOn)
        {
            _dialogs.ShownMessages[1].Message.Should().Contain("ceux de la table restent");
        }

        vm.Log.Entries.Any(e => e.FormattedLine.Contains(_services.I18n.Tr("log.torrent_cancelled_send"))).Should().Be(!goesOn);
        Directory.GetFiles(_tmp.Path, "*", SearchOption.AllDirectories).Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task ForQbittorrent_ChoicesOfTheTableAlone_ShouldNotBeLostByClosingItsWindow()
    {
        var vm = await OpenAsync($"{Usa}.zip", $"{France}.zip", $"{Puzzle}.zip");
        vm.Force1G1RWinner(Row(vm, Usa));
        vm.PartialSort.SetChecked([Row(vm, Puzzle)], false);
        Answer(Qbittorrent, null);

        await vm.PartialSort.StartAsync();

        var window = _dialogs.ShownQbittorrents.Should().ContainSingle().Subject;
        window.SummaryText.Should().StartWith("Fichiers à télécharger : 1 sur 3");
        window.NeedsCloseConfirmation.Should().BeFalse("they are still in the table");
        Row(vm, Usa).IsForcedWinner.Should().BeTrue();
        Row(vm, Puzzle).IsSortChecked.Should().BeFalse();
    }

    [Fact]
    public async Task ForcedVersionAndUncheckedGame_ShouldBeWhatIsDownloaded()
    {
        var vm = await OpenAsync($"{Usa}.zip", $"{France}.zip", $"{Puzzle}.zip");
        vm.Force1G1RWinner(Row(vm, Usa));
        vm.PartialSort.SetChecked([Row(vm, Puzzle)], false);
        vm.PartialSort.StartButtonText.Should().Be("Télécharger…", "whether every game is checked or not");

        Answer(Paths, WithoutReport);
        await vm.PartialSort.StartAsync();
        (await File.ReadAllLinesAsync(ListPath)).Should().Equal($"{Usa}.zip");
        _dialogs.ShownMessages[^1].Message.Should().NotContain("Versions forcées", "nothing beats it among the files received");

        // The whole simulation, from the menu
        Answer(Paths, WithoutReport);
        await vm.PartialSort.SortAllCommand.ExecuteAsync(null);
        (await File.ReadAllLinesAsync(ListPath)).Should().Equal($"{Usa}.zip", $"{Puzzle}.zip");
    }

    [Fact]
    public async Task ChoicesOfTheTable_ShouldStay_WhenTheTorrentIsSimulatedAgainWithOtherSettings()
    {
        var vm = await OpenAsync($"{Usa}.zip", $"{France}.zip", $"{Puzzle}.zip", $"{Beta}.zip");
        vm.Force1G1RWinner(Row(vm, Usa));
        vm.PartialSort.SetChecked([Row(vm, Puzzle)], false);

        vm.NoIntroFilters.ExcludeDevVersions = false;
        await vm.Execution.SimulateAsync();

        Row(vm, Usa).IsForcedWinner.Should().BeTrue();
        Row(vm, Puzzle).IsSortChecked.Should().BeFalse();
        Answer(Paths, WithoutReport);
        await vm.PartialSort.StartAsync();
        (await File.ReadAllLinesAsync(ListPath)).Should().Equal($"{Usa}.zip");
    }

    [Fact]
    public async Task GamesShown_ShouldBeDownloadedAlone_FromTheMenu()
    {
        var vm = await OpenAsync($"{France}.zip", $"{Puzzle}.zip");
        vm.PreviewTable.PreviewSearchText = "Puzzle";
        vm.PartialSort.SortDisplayedText.Should().Be("Télécharger les jeux cochés affichés…");
        vm.PartialSort.DisplayedSummaryText.Should().Be("À télécharger : 1 jeu (1 fichier) (100 o)");

        Answer(Paths, WithoutReport);
        await vm.PartialSort.SortDisplayedCommand.ExecuteAsync(null);

        (await File.ReadAllLinesAsync(ListPath)).Should().Equal($"{Puzzle}.zip");
    }

    [Fact]
    public async Task NoGameChecked_ShouldGreyTheButton_AndSayIt()
    {
        var vm = await OpenAsync($"{France}.zip");

        vm.PartialSort.SetChecked(vm.AllPreviewItems, false);

        vm.PartialSort.StartCommand.CanExecute(null).Should().BeFalse();
        vm.PartialSort.StartButtonTooltip.Should().Be("Cochez des jeux dans le tableau.");
        vm.PartialSort.SortAllCommand.CanExecute(null).Should().BeTrue("the menu still offers the whole simulation");
    }

    [Fact]
    public async Task OutdatedSimulation_ShouldNeverBeDownloaded()
    {
        var vm = await OpenAsync($"{France}.zip", $"{Beta}.zip");

        vm.NoIntroFilters.ExcludeDevVersions = false;

        foreach (var command in new[] { vm.PartialSort.StartCommand, vm.PartialSort.SortAllCommand, vm.PartialSort.SortDisplayedCommand })
        {
            command.CanExecute(null).Should().BeFalse();
        }

        vm.PartialSort.StartButtonTooltip.Should().Be(_services.I18n.Tr("panel4.tooltip_download_outdated"));
        vm.PartialSort.MenuTooltip.Should().Be(_services.I18n.Tr("panel4.tooltip_download_outdated"));
        await vm.PartialSort.StartAsync();
        await vm.PartialSort.SortAllAsync();
        await vm.PartialSort.SortDisplayedAsync();
        _dialogs.ShownMessages.Should().BeEmpty("even asked directly");

        await vm.Execution.SimulateAsync();
        Answer(Paths, WithoutReport);
        await vm.PartialSort.StartAsync();
        (await File.ReadAllLinesAsync(ListPath)).Should().Equal($"{France}.zip", $"{Beta}.zip");
    }

    [Fact]
    public async Task ForcedVersionTheFiltersExclude_ShouldBeNamed_AsTheNextSortWillLeaveItOut()
    {
        var vm = await OpenAsync($"{Puzzle}.zip", $"{Beta}.zip", $"{France}.zip");
        vm.Force1G1RWinner(Row(vm, Beta));
        Answer(Paths, WithoutReport);

        await vm.PartialSort.StartAsync();

        (await File.ReadAllLinesAsync(ListPath)).Should().Equal($"{Beta}.zip", $"{France}.zip");
        _dialogs.ShownMessages[^1].Message.Should().Contain(
            $"• Versions forcées que vos réglages écarteraient au tri : 1 ({Beta}).");
    }

    [Fact]
    public async Task ExportMenu_ShouldOpenATorrentToo()
    {
        var vm = await OpenAsync($"{France}.zip");
        vm.Torrent.Close();

        vm.PartialSort.StartButtonText.Should().Be("Démarrer le tri");
        vm.PartialSort.SortAllText.Should().Be("Trier toute la simulation");
        vm.Torrent.OpenCommand.CanExecute(null).Should().BeTrue();
        await vm.Export.DownloadTorrentFilesAsync(new TorrentSelectionResult(new TorrentFileList("Roms", false, [], 0, string.Empty), [], [], []));
        _dialogs.ShownMessages.Should().BeEmpty("no torrent is open");
    }

    // The answers of the user, in the order of the questions
    private void Answer(int? use, int? report, string? list = null)
    {
        _dialogs.NextChoiceResults.Clear();
        _dialogs.NextChoiceResults.Enqueue(use);
        _dialogs.NextChoiceResults.Enqueue(report);
        _dialogs.NextPickedSaveFile = list ?? ListPath;
    }

    private static PreviewItemViewModel Row(MainViewModel vm, string game) => vm.AllPreviewItems.Single(r => r.Item.DatGameName == game);

    // The interface with a torrent open, France first and the betas left out
    private async Task<MainViewModel> OpenAsync(params string[] files)
    {
        var vm = TestMainViewModel.Create(_dialogs, _tmp.GetFilePath("config.json"));
        vm.Directories.DatFilePath = WriteDat();
        await vm.Directories.DatLoadTask;
        vm.NoIntroFilters.ExcludeDevVersions = true;
        vm.Priorities.OneGameOneRom = true;
        vm.Priorities.LanguagePriority.SetPriorityCodes(["fr"]);
        vm.Priorities.CountryPriority.SetPriorityCodes(["FR"]);
        var path = _tmp.GetFilePath("console.torrent");
        await File.WriteAllBytesAsync(path, Encode(Torrent("Roms", [.. files.Select(f => TorrentTestEncoder.File(f, 100))])));
        _dialogs.NextPickedOpenFile = path;
        await vm.Torrent.OpenAsync();
        return vm;
    }

    private string WriteDat() => _tmp.WriteText("console.xml", $"""
        <?xml version="1.0"?>
        <datafile>
        	<header><name>Nintendo - Super Nintendo Entertainment System</name><homepage>No-Intro</homepage></header>
        	<game name="{Usa}"><description>{Usa}</description><rom name="{Usa}.sfc" size="16" crc="00000001"/></game>
        	<game name="{France}" cloneof="{Usa}"><description>{France}</description><rom name="{France}.sfc" size="17" crc="00000002"/></game>
        	<game name="{Puzzle}"><description>{Puzzle}</description><rom name="{Puzzle}.sfc" size="18" crc="00000003"/></game>
        	<game name="{Beta}" cloneof="{Puzzle}"><description>{Beta}</description><rom name="{Beta}.sfc" size="19" crc="00000004"/></game>
        </datafile>
        """);
}
