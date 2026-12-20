using System.Reflection;
using Avalonia.Threading;
using RomSieve.App.ViewModels;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using static RomSieve.Core.Tests.Fixtures.TorrentTestEncoder;

namespace RomSieve.App.Tests;

/// <summary>The files of a torrent to download, chosen from the Export menu: questions, files written, outcome told, stop.</summary>
public sealed class TorrentExportViewModelTests : IDisposable
{
    private const int Aria2 = 0;
    private const int Paths = 1;
    private const int Qbittorrent = 2;
    private const int WithReport = 0;
    private const int WithoutReport = 1;

    private readonly TempDirectoryFixture _tmp = new();
    private readonly CoreTestServices _services = new("fr");
    private readonly HeadlessDialogService _dialogs = new();
    private readonly List<LogMessage> _logs = [];
    private readonly Lock _logLock = new();

    public void Dispose() => _tmp.Dispose();

    [Fact]
    public async Task SelectTorrentFiles_ForAria2WithAReport_ShouldWriteBothAndTellTheNumbers()
    {
        var torrent = WriteTorrent("Space Quest (USA).zip", "Space Quest (France).zip", "Puzzle Time (Japan).zip", "Readme.txt");
        var list = _tmp.GetFilePath("liste.txt");
        Answer(torrent, list, Aria2, WithReport);
        var vm = CreateExport();

        await vm.SelectTorrentFilesCommand.ExecuteAsync(null);

        (await System.IO.File.ReadAllLinesAsync(list)).Should().Equal(torrent, "  select-file=2-3");
        System.IO.File.Exists(_tmp.GetFilePath("liste.csv")).Should().BeTrue();
        var (level, title, message) = _dialogs.ShownMessages.Should().HaveCount(3).And.Subject.Last();
        level.Should().Be("INFO");
        title.Should().Be("Liste écrite");
        message.Should().Contain("Fichiers à télécharger : 2 sur 4")
            .And.Contain("• Écartés par les filtres ou le 1G1R : 1")
            .And.Contain("• Inconnus du DAT, non choisis : 1")
            .And.Contain($"Liste des fichiers à télécharger écrite : {list}")
            .And.Contain(_tmp.GetFilePath("liste.csv"))
            .And.Contain($"aria2c --input-file=\"{list}\"");
        message.Should().NotContain("D'une autre taille", "there is none");
        AssertAtRest(vm);
    }

    [Fact]
    public async Task SelectTorrentFiles_AsPathsWithoutReport_ShouldWriteTheListAlone()
    {
        var torrent = WriteTorrent("Space Quest (USA).zip", "Space Quest (France).zip");
        var list = _tmp.GetFilePath("liste");
        Answer(torrent, list, Paths, WithoutReport);

        await CreateExport().SelectTorrentFilesAsync();

        (await System.IO.File.ReadAllLinesAsync(list + ".txt")).Should().Equal("Space Quest (France).zip");
        System.IO.File.Exists(list + ".csv").Should().BeFalse();
        _dialogs.ShownMessages[^1].Message.Should().NotContain("aria2c");
    }

    [Fact]
    public async Task SelectTorrentFiles_AReportAlreadyThere_ShouldBeSaidBeforeItIsReplaced()
    {
        var report = _tmp.WriteText("liste.csv", "mine");
        Answer(WriteTorrent("Space Quest (USA).zip"), _tmp.GetFilePath("liste.txt"), Aria2, WithoutReport);

        await CreateExport().SelectTorrentFilesAsync();

        _dialogs.ShownMessages[1].Message.Should().Be(_services.I18n.Tr("dialog.torrent_report_choice_replace", ("path", report)));
        (await System.IO.File.ReadAllTextAsync(report)).Should().Be("mine");
    }

    [Theory]
    [InlineData("torrent")]
    [InlineData("form")]
    [InlineData("list")]
    [InlineData("report")]
    public async Task SelectTorrentFiles_AQuestionCancelled_ShouldWriteNothing(string cancelled)
    {
        var list = _tmp.GetFilePath("liste.txt");
        Answer(
            cancelled == "torrent" ? null : WriteTorrent("Space Quest (USA).zip"),
            cancelled == "list" ? null : list,
            cancelled == "form" ? null : Aria2,
            cancelled == "report" ? null : WithReport);

        await CreateExport().SelectTorrentFilesAsync();

        System.IO.File.Exists(list).Should().BeFalse();
        _dialogs.ShownMessages.Should().NotContain(m => m.Level != "CHOICE");
        _logs.Should().BeEmpty("nothing was chosen");
    }

    [Fact]
    public async Task SelectTorrentFiles_AFileThatIsNoTorrent_ShouldBeRefusedBeforeAnyQuestion()
    {
        Answer(_tmp.WriteText("faux.torrent", "not a torrent"), _tmp.GetFilePath("liste.txt"), Aria2, WithReport);

        await CreateExport().SelectTorrentFilesAsync();

        var (level, title, message) = _dialogs.ShownMessages.Should().ContainSingle().Subject;
        (level, title).Should().Be(("ERROR", "Torrent illisible"));
        message.Should().Contain(_tmp.GetFilePath("faux.torrent")).And.Contain(_services.I18n.Tr("torrent.not_a_torrent"));
    }

    [Theory]
    [InlineData("Other Game (USA).zip", "log.torrent_nothing_recognized")]
    [InlineData("Puzzle Time (Japan) (Beta).zip", "log.torrent_nothing_chosen")]
    public async Task SelectTorrentFiles_NoFileToDownload_ShouldSayWhyAndWriteNothing(string file, string reason)
    {
        var list = _tmp.GetFilePath("liste.txt");
        Answer(WriteTorrent(file), list, Aria2, WithReport);

        await CreateExport().SelectTorrentFilesAsync();

        var (level, _, message) = _dialogs.ShownMessages[^1];
        level.Should().Be("WARN");
        message.Should().StartWith(_services.I18n.Tr(reason)).And.Contain("Fichiers à télécharger : 0 sur 1");
        System.IO.File.Exists(list).Should().BeFalse();
        System.IO.File.Exists(_tmp.GetFilePath("liste.csv")).Should().BeFalse();
    }

    [Theory]
    [InlineData("as proposed", "  select-file=1-2,4")]
    [InlineData("unchecked", "  select-file=1,4")]
    [InlineData("another", "  select-file=1-4")]
    [InlineData("cancelled", null)]
    public async Task SelectTorrentFiles_UnknownFilesTheOptionsKeep_ShouldBeShownToCheck(string answer, string? selection)
    {
        var list = _tmp.GetFilePath("liste.txt");
        Answer(WriteTorrent("Space Quest (France).zip", "Renamed Game (France).zip", "Renamed Game (USA).zip", "Puzzle Time (Japan).zip"), list, Aria2, WithoutReport);
        _dialogs.OnShowTorrentUnknown = unknown =>
        {
            System.IO.File.Exists(list).Should().BeFalse("nothing is written before the files are checked");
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
        var vm = CreateExport();

        await vm.SelectTorrentFilesAsync();

        _dialogs.ShownTorrentUnknowns.Should().ContainSingle();
        if (selection is null)
        {
            System.IO.File.Exists(list).Should().BeFalse();
            _dialogs.ShownMessages.Should().HaveCount(2, "cancelling the window cancels the choice");
            _logs.Should().Contain(l => l.Message.Key == "log.torrent_cancelled");
        }
        else
        {
            (await System.IO.File.ReadAllLinesAsync(list))[1].Should().Be(selection);
            _dialogs.ShownMessages[^1].Level.Should().Be("INFO");
        }

        AssertAtRest(vm);
    }

    [Fact]
    public Task SelectTorrentFiles_UnknownFiles_ShouldBeShownOnTheUiThread() => HeadlessTestSession.RunOnUiThreadAsync(async () =>
    {
        Answer(WriteTorrent("Space Quest (France).zip", "Renamed Game (France).zip"), _tmp.GetFilePath("liste.txt"), Aria2, WithoutReport);
        var shown = new List<bool>();
        _dialogs.OnShowTorrentUnknown = _ =>
        {
            shown.Add(Dispatcher.UIThread.CheckAccess());
            return Task.FromResult(true);
        };

        await CreateExport().SelectTorrentFilesAsync();

        shown.Should().Equal(true);
        System.IO.File.Exists(_tmp.GetFilePath("liste.txt")).Should().BeTrue();
    });

    [Fact]
    public async Task SelectTorrentFiles_WithoutProposedFile_ShouldNotShowTheUnknownOnes()
    {
        Answer(WriteTorrent("Space Quest (France).zip", "Readme.txt"), _tmp.GetFilePath("liste.txt"), Aria2, WithoutReport);

        await CreateExport().SelectTorrentFilesAsync();

        _dialogs.ShownTorrentUnknowns.Should().BeEmpty();
    }

    [Theory]
    [InlineData("success")]
    [InlineData("nothing chosen")]
    [InlineData("error")]
    public async Task SelectTorrentFiles_ShouldPutTheFooterAtRestBeforeTellingTheOutcome(string outcome)
    {
        var list = _tmp.GetFilePath("liste.txt");
        if (outcome == "error")
        {
            // A directory cannot be written as a file
            Directory.CreateDirectory(list);
        }

        Answer(WriteTorrent(outcome == "nothing chosen" ? "Other (USA).zip" : "Space Quest (USA).zip"), list, Aria2, WithoutReport);
        var vm = CreateExport();
        var shown = 0;
        _dialogs.OnMessageShown = () =>
        {
            shown++;
            AssertAtRest(vm);
        };

        await vm.SelectTorrentFilesAsync();

        shown.Should().Be(1);
        _dialogs.ShownMessages[^1].Level.Should().Be(outcome switch { "success" => "INFO", "error" => "ERROR", _ => "WARN" });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SelectTorrentFiles_ForQbittorrent_ShouldShowItsWindowAfterTheUnknownFilesAndWriteNothing(bool goesOn)
    {
        Answer(WriteTorrent("Space Quest (France).zip", "Renamed Game (France).zip", "Renamed Game (USA).zip", "Puzzle Time (Japan) (Beta).zip"), null, Qbittorrent, null);
        _dialogs.OnShowTorrentUnknown = unknown =>
        {
            _dialogs.ShownQbittorrents.Should().BeEmpty();
            unknown.GoOnText.Should().Be("Continuer");
            unknown.Shown = TorrentUnknownShown.Others;
            unknown.CheckShown();
            return Task.FromResult(goesOn);
        };
        var vm = CreateExport();
        _dialogs.OnShowQbittorrent = window =>
        {
            AssertAtRest(vm);
            window.SummaryText.Should().StartWith("Fichiers à télécharger : 3 sur 4");
            window.NeedsCloseConfirmation.Should().BeTrue("a box was changed by hand");
            return Task.CompletedTask;
        };

        await vm.SelectTorrentFilesAsync();

        _dialogs.ShownTorrentUnknowns.Should().ContainSingle();
        _dialogs.ShownQbittorrents.Should().HaveCount(goesOn ? 1 : 0);
        _dialogs.ShownMessages.Should().ContainSingle("neither a list nor a report is asked").Which.Level.Should().Be("CHOICE");
        _logs.Exists(l => l.Message.Key == "log.torrent_cancelled_send").Should().Be(!goesOn);
        Directory.GetFiles(_tmp.Path).Select(Path.GetFileName).Should().BeEquivalentTo("console.torrent", "console.xml");
        AssertAtRest(vm);
    }

    [Fact]
    public async Task SelectTorrentFiles_ForQbittorrentWithoutFileToDownload_ShouldOnlySayWhy()
    {
        Answer(WriteTorrent("Other Game (USA).zip"), null, Qbittorrent, null);

        await CreateExport().SelectTorrentFilesAsync();

        _dialogs.ShownQbittorrents.Should().BeEmpty();
        _dialogs.ShownMessages[^1].Message.Should().StartWith(_services.I18n.Tr("log.torrent_nothing_recognized"));
    }

    [Fact]
    public async Task SelectTorrentFiles_Stopped_ShouldLeaveNothingAndSayIt()
    {
        var processor = DispatchProxy.Create<ISortProcessorService, WaitingProcessor>();
        var list = _tmp.GetFilePath("liste.txt");
        Answer(WriteTorrent("Space Quest (USA).zip"), list, Aria2, WithReport);
        var vm = CreateExport(processor);

        var run = vm.SelectTorrentFilesAsync();
        await ((WaitingProcessor)(object)processor).Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        vm.IsExporting.Should().BeTrue();
        vm.CanSelectTorrentFiles.Should().BeFalse();
        vm.ExportProgressText.Should().Be("Torrent : " + _services.I18n.Tr("progress.reading_catalog_games"));
        vm.CancelExportCommand.Execute(null);
        await run.WaitAsync(TimeSpan.FromSeconds(10));

        AssertAtRest(vm);
        System.IO.File.Exists(list).Should().BeFalse();
        _dialogs.ShownMessages.Should().NotContain(m => m.Level != "CHOICE");
        _logs.Should().ContainSingle().Which.Message.Key.Should().Be("log.torrent_cancelled");
    }

    [Fact]
    public async Task Command_ShouldNeedADatThatIsNotOfMame()
    {
        var vm = TestMainViewModel.Create(_dialogs, _tmp.GetFilePath("config.json"));
        var notified = 0;
        vm.Export.SelectTorrentFilesCommand.CanExecuteChanged += (_, _) => notified++;
        vm.Export.SelectTorrentFilesCommand.CanExecute(null).Should().BeFalse("no DAT is chosen");

        vm.Directories.DatFilePath = WriteDat();
        await vm.Directories.DatLoadTask;
        vm.Export.SelectTorrentFilesCommand.CanExecute(null).Should().BeTrue();

        notified = 0;
        vm.Directories.DatFilePath = _tmp.WriteText("gamegear.xml", """
            <?xml version="1.0"?>
            <softwarelist name="gamegear" description="Sega Game Gear cartridges">
            	<software name="sonic"><description>Sonic The Hedgehog (World)</description><year>1991</year><publisher>Sega</publisher>
            		<part name="cart" interface="gamegear_cart"><dataarea name="rom" size="16"><rom name="sonic.bin" size="16" crc="12345678"/></dataarea></part>
            	</software>
            </softwarelist>
            """);
        await vm.Directories.DatLoadTask;

        vm.Directories.EffectiveConvention.Should().Be(NamingConvention.MameSoftwareList);
        notified.Should().BePositive();
        vm.Export.SelectTorrentFilesCommand.CanExecute(null).Should().BeFalse("a set may hold the games of other sets");
        vm.Export.ExportCatalogDatCommand.CanExecute(null).Should().BeTrue("the other exports of the DAT stay");
        vm.Export.CanExportAny.Should().BeTrue();
    }

    [Fact]
    public async Task Command_ShouldChooseWithTheOptionsOfTheInterface()
    {
        var vm = TestMainViewModel.Create(_dialogs, _tmp.GetFilePath("config.json"));
        vm.Directories.DatFilePath = WriteDat();
        await vm.Directories.DatLoadTask;
        vm.NoIntroFilters.ExcludeDevVersions = false;
        var list = _tmp.GetFilePath("liste.txt");
        Answer(WriteTorrent("Puzzle Time (Japan) (Beta).zip"), list, Paths, WithoutReport);

        await vm.Export.SelectTorrentFilesAsync();

        (await System.IO.File.ReadAllLinesAsync(list)).Should().Equal("Puzzle Time (Japan) (Beta).zip");
    }

    // The answers of the user, in the order of the questions
    private void Answer(string? torrent, string? list, int? form, int? report)
    {
        _dialogs.NextPickedOpenFile = torrent;
        _dialogs.NextPickedSaveFile = list;
        _dialogs.NextChoiceResults.Enqueue(form);
        _dialogs.NextChoiceResults.Enqueue(report);
    }

    private ExportViewModel CreateExport(ISortProcessorService? processor = null)
    {
        var dat = WriteDat();
        return new ExportViewModel(
            processor ?? _services.Processor,
            _dialogs,
            _services.I18n,
            () => [],
            () => null,
            () => null,
            () => [],
            () => false,
            () => false,
            () => false,
            (level, message) =>
            {
                // The logs of the selection are reported from the thread pool
                lock (_logLock)
                {
                    _logs.Add(new LogMessage(level, message));
                }
            },
            () => new SortConfig
            {
                SourceDir = string.Empty,
                DestinationDir = string.Empty,
                DatFile = dat,
                Filters = new FilterConfig
                {
                    NoIntroExcludeDevVersions = true,
                    OneGameOneRom = true,
                    PriorityCountries = ["FR"],
                    PriorityLanguages = ["fr"]
                }
            },
            () => true,
            torrentReader: new TorrentReader(),
            qbittorrent: new QbittorrentService(_tmp.GetFilePath("qbittorrent.json"), new HttpClient(new FakeQbittorrent()), new TorrentReader()));
    }

    private static void AssertAtRest(ExportViewModel vm)
    {
        vm.IsExporting.Should().BeFalse();
        vm.IsExportProgressIndeterminate.Should().BeFalse();
        vm.ExportProgressText.Should().BeEmpty();
        vm.CancelExportCommand.CanExecute(null).Should().BeFalse();
    }

    private string WriteDat() => _tmp.WriteText("console.xml", """
        <?xml version="1.0"?>
        <datafile>
        	<header><name>Nintendo - Super Nintendo Entertainment System</name><homepage>No-Intro</homepage></header>
        	<game name="Space Quest (USA)"><description>Space Quest (USA)</description><rom name="Space Quest (USA).sfc" size="16" crc="00000001"/></game>
        	<game name="Space Quest (France)" cloneof="Space Quest (USA)"><description>Space Quest (France)</description><rom name="Space Quest (France).sfc" size="17" crc="00000002"/></game>
        	<game name="Puzzle Time (Japan)"><description>Puzzle Time (Japan)</description><rom name="Puzzle Time (Japan).sfc" size="18" crc="00000003"/></game>
        	<game name="Puzzle Time (Japan) (Beta)" cloneof="Puzzle Time (Japan)"><description>Puzzle Time (Japan) (Beta)</description><rom name="Puzzle Time (Japan) (Beta).sfc" size="19" crc="00000004"/></game>
        </datafile>
        """);

    private string WriteTorrent(params string[] files)
    {
        var path = _tmp.GetFilePath("console.torrent");
        System.IO.File.WriteAllBytes(path, Encode(Torrent("Roms", [.. files.Select(f => TorrentTestEncoder.File(f, 100))])));
        return path;
    }

    /// <summary>A processor whose choice of the files waits until it is stopped.</summary>
    public class WaitingProcessor : DispatchProxy
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == nameof(ISortProcessorService.SelectTorrentFilesAsync)
                ? WaitAsync((CancellationToken)args![^1]!)
                : throw new NotSupportedException(targetMethod?.Name);

        private async Task<TorrentSelectionResult> WaitAsync(CancellationToken cancellationToken)
        {
            Started.SetResult();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException();
        }
    }
}
