using System.IO.Compression;
using System.IO.Hashing;
using System.Reflection;
using System.Text;
using RomSieve.App.ViewModels;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using static RomSieve.Core.Tests.Fixtures.TorrentTestEncoder;
using File = System.IO.File;

namespace RomSieve.App.Tests;

/// <summary>
/// The versions forced in the table of a torrent, from the download of its files to their sort: kept once the list is
/// written or sent, proposed when the files received are simulated, forced there only if the user says so.
/// </summary>
public sealed class TorrentChoicesTests : IDisposable
{
    private const int Paths = 1;
    private const int Qbittorrent = 2;
    private const int WithoutReport = 1;
    private const int Take = 0;
    private const int Leave = 1;
    private const string France = "Space Quest (France)";
    private const string Beta = "Space Quest (Japan) (Beta)";
    private const string Puzzle = "Puzzle Time (Japan) (Beta)";

    private readonly TempDirectoryFixture _tmp = new();
    private readonly CoreTestServices _services = new("fr");
    private readonly HeadlessDialogService _dialogs = new();

    public void Dispose() => _tmp.Dispose();

    private string Source => _tmp.GetFilePath("downloads");

    private string ChoicesPath => _tmp.GetFilePath(TorrentChoiceService.FileName);

    [Fact]
    public async Task ListWritten_ThenFilesReceived_ShouldProposeTheVersionsForced_AndSortThemOnceTaken()
    {
        var vm = await DownloadAsync(Beta, $"{Beta}.zip", $"{Puzzle}.zip");
        _dialogs.ShownMessages[^1].Message.Should().Contain("RomSieve vous proposera de les y forcer aussi");
        vm = Create(); // Another session: the torrent is no longer open

        // Received under the former name of its archive: only its content tells the game
        Receive("Space Quest (J) (Beta).zip", Beta);
        Receive($"{France}.zip", France);
        await SimulateSourceAsync(vm, Take);

        var (level, title, message) = _dialogs.ShownMessages.Should().ContainSingle().Subject;
        (level, title).Should().Be(("CHOICE", "Versions forcées dans un torrent"));
        message.Should().StartWith($"Le tri va écarter une version que vous aviez forcée dans le torrent « Roms » :\n{Beta}\n\n");
        Row(vm, Beta).IsForcedWinner.Should().BeTrue();
        Row(vm, Beta).Status.Should().Be(FileStatus.Valid);
        Row(vm, France).Status.Should().Be(FileStatus.Excluded);
        vm.Execution.IsSimulationCurrent.Should().BeTrue();
        vm.PreviewTable.HasManual1G1ROverrides.Should().BeTrue();
        vm.Log.Entries[^1].Source.Should().Be(LocalizedMessage.Create("log.torrent_choices_taken", ("count", 1), ("torrent", "Roms")));

        await vm.Execution.StartSortAsync();

        Directory.GetFiles(_tmp.GetFilePath("sorted"), "*.sfc", SearchOption.AllDirectories).Select(Path.GetFileName).Should().Equal($"{Beta}.sfc");
    }

    [Theory]
    [InlineData(Leave, false)]
    [InlineData(null, true)]
    public async Task NotTaken_ShouldForceNothing_AndBeAskedAgainOnlyWhenCancelled(int? answer, bool isAskedAgain)
    {
        await DownloadAsync(Beta, $"{Beta}.zip");
        var vm = Create();
        Receive($"{Beta}.zip", Beta);

        await SimulateSourceAsync(vm, answer);

        _dialogs.ShownMessages.Should().ContainSingle();
        vm.PreviewTable.HasManual1G1ROverrides.Should().BeFalse();
        Row(vm, Beta).Status.Should().Be(FileStatus.Excluded);

        // In this session, then in another one
        foreach (var again in new[] { vm, Create() })
        {
            _dialogs.ShownMessages.Clear();
            await SimulateSourceAsync(again, answer);
            _dialogs.ShownMessages.Should().HaveCount(isAskedAgain ? 1 : 0);
        }
    }

    [Fact]
    public async Task TakenVersionGivenUp_ShouldNotBeProposedAgain_ButThoseReceivedSinceAre()
    {
        await DownloadAsync([Beta, Puzzle], $"{Beta}.zip", $"{Puzzle}.zip");
        var vm = Create();
        Receive($"{Beta}.zip", Beta);
        await SimulateSourceAsync(vm, Take);
        vm.Reset1G1ROverrideForGame(Row(vm, Beta));
        _dialogs.ShownMessages.Clear();

        await SimulateSourceAsync(vm, Take);
        _dialogs.ShownMessages.Should().BeEmpty();

        Receive($"{Puzzle}.zip", Puzzle);
        await SimulateSourceAsync(vm, Take);
        _dialogs.ShownMessages.Should().ContainSingle().Which.Message.Should().StartWith("Le tri va écarter une version").And.Contain($"\n{Puzzle}\n").And.NotContain(Beta);
        Row(vm, Puzzle).IsForcedWinner.Should().BeTrue();
        Row(vm, Beta).IsForcedWinner.Should().BeFalse();
    }

    [Fact]
    public async Task SeveralVersions_ShouldBeForcedAtOnce_WithoutTurningThe1G1ROn()
    {
        await DownloadAsync([Beta, Puzzle], $"{Beta}.zip", $"{Puzzle}.zip");
        var vm = Create();
        vm.Priorities.OneGameOneRom = false;
        Receive($"{Beta}.zip", Beta);
        Receive($"{Puzzle}.zip", Puzzle);

        await SimulateSourceAsync(vm, Take);

        _dialogs.ShownMessages[^1].Message.Should().StartWith("Le tri va écarter 2 versions que vous aviez forcées dans le torrent « Roms » :\n");
        vm.AllPreviewItems.Should().HaveCount(2).And.OnlyContain(r => r.Status == FileStatus.Valid);
        vm.PreviewTable.Manual1G1RWinners.Should().HaveCount(2);
        vm.Priorities.OneGameOneRom.Should().BeFalse();
        vm.Execution.IsSimulationCurrent.Should().BeTrue();

        // As a whole simulation with these choices
        var rows = vm.AllPreviewItems.Select(r => (r.SourceName, r.Status)).ToList();
        await SimulateSourceAsync(vm, null);
        vm.AllPreviewItems.Select(r => (r.SourceName, r.Status)).Should().Equal(rows);
    }

    [Fact]
    public async Task OtherDatOrNoVersionForcedThere_ShouldAskNothing()
    {
        await DownloadAsync(Beta, $"{Beta}.zip");
        Receive($"{France}.zip", France);
        await SimulateSourceAsync(Create(), Take);
        _dialogs.ShownMessages.Should().BeEmpty("the version forced is not received yet");

        Receive($"{Beta}.zip", Beta);
        await SimulateSourceAsync(Create(WriteDat("other.xml")), Take);
        _dialogs.ShownMessages.Should().BeEmpty("it was forced with another DAT");
    }

    [Fact]
    public async Task OpenTorrent_ShouldNotBeAskedAboutItsOwnVersions()
    {
        var vm = await DownloadAsync(Beta, $"{Beta}.zip");
        Receive($"{Beta}.zip", Beta);
        _dialogs.ShownMessages.Clear();

        await vm.Execution.SimulateAsync();

        _dialogs.ShownMessages.Should().BeEmpty();
        Row(vm, Beta).IsForcedWinner.Should().BeTrue();
    }

    [Fact]
    public async Task ChoiceSentToQbittorrent_ShouldBeKeptAsAListWritten()
    {
        var vm = await OpenAsync($"{Beta}.zip");
        vm.Force1G1RWinner(Row(vm, Beta));
        _dialogs.NextChoiceResults.Enqueue(Qbittorrent);

        // As once sent: its window would reach a real qBittorrent
        _dialogs.OnShowQbittorrent = window =>
        {
            typeof(QbittorrentViewModel).GetField("_hasSent", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(window, true);
            return Task.CompletedTask;
        };
        await vm.PartialSort.StartAsync();

        vm = Create();
        Receive($"{Beta}.zip", Beta);
        await SimulateSourceAsync(vm, Take);
        Row(vm, Beta).IsForcedWinner.Should().BeTrue();
    }

    [Theory]
    [InlineData("list cancelled")]
    [InlineData("qBittorrent closed")]
    public async Task NothingDownloaded_ShouldKeepNothing(string how)
    {
        var vm = await OpenAsync($"{Beta}.zip");
        vm.Force1G1RWinner(Row(vm, Beta));
        _dialogs.NextChoiceResults.Enqueue(how == "list cancelled" ? Paths : Qbittorrent);
        _dialogs.NextPickedSaveFile = null;

        await vm.PartialSort.StartAsync();

        _dialogs.ShownQbittorrents.Should().HaveCount(how == "list cancelled" ? 0 : 1);
        File.Exists(ChoicesPath).Should().BeFalse();
    }

    [Fact]
    public async Task ChoicesThatCannotBeKept_ShouldBeSaid()
    {
        const string Newer = "{ \"version\": 99 }";
        _tmp.WriteText(TorrentChoiceService.FileName, Newer);

        await DownloadAsync(Beta, $"{Beta}.zip");

        var (level, _, message) = _dialogs.ShownMessages[^1];
        level.Should().Be("WARN");
        message.Should().StartWith("RomSieve n'a pas pu garder").And.Contain(ChoicesPath);
        (await File.ReadAllTextAsync(ChoicesPath)).Should().Be(Newer);
    }

    // A session of the interface, France first and the betas left out
    private MainViewModel Create(string? dat = null)
    {
        _dialogs.ShownMessages.Clear();
        var vm = TestMainViewModel.Create(_dialogs, _tmp.GetFilePath("config.json"));
        vm.Directories.DatFilePath = dat ?? WriteDat("console.xml");
        vm.NoIntroFilters.ExcludeDevVersions = true;
        vm.Priorities.OneGameOneRom = true;
        vm.Priorities.LanguagePriority.SetPriorityCodes(["fr"]);
        vm.Priorities.CountryPriority.SetPriorityCodes(["FR", "JP"]);
        return vm;
    }

    private async Task<MainViewModel> OpenAsync(params string[] files)
    {
        var vm = Create();
        await vm.Directories.DatLoadTask;
        var path = _tmp.GetFilePath("console.torrent");
        await File.WriteAllBytesAsync(path, Encode(Torrent("Roms", [.. files.Select(f => TorrentTestEncoder.File(f, 100))])));
        _dialogs.NextPickedOpenFile = path;
        await vm.Torrent.OpenAsync();
        return vm;
    }

    private Task<MainViewModel> DownloadAsync(string forced, params string[] files) => DownloadAsync([forced], files);

    // Opens a torrent, forces versions there, then writes the list of its files
    private async Task<MainViewModel> DownloadAsync(string[] forced, params string[] files)
    {
        var vm = await OpenAsync(files);
        foreach (var game in forced)
        {
            vm.Force1G1RWinner(Row(vm, game));
        }

        _dialogs.NextChoiceResults.Enqueue(Paths);
        _dialogs.NextChoiceResults.Enqueue(WithoutReport);
        _dialogs.NextPickedSaveFile = _tmp.GetFilePath("list.txt");
        await vm.PartialSort.StartAsync();
        File.Exists(_tmp.GetFilePath("list.txt")).Should().BeTrue();
        return vm;
    }

    private async Task SimulateSourceAsync(MainViewModel vm, int? answer)
    {
        await vm.Directories.DatLoadTask;
        vm.Directories.SourceDir = Source;
        vm.Directories.DestinationDir = _tmp.GetFilePath("sorted");
        _dialogs.NextChoiceResults.Clear();
        _dialogs.NextChoiceResult = answer;
        await vm.Execution.SimulateAsync();
    }

    private void Receive(string archive, string game)
    {
        Directory.CreateDirectory(Source);
        using var zip = ZipFile.Open(Path.Combine(Source, archive), ZipArchiveMode.Create);
        using var stream = zip.CreateEntry(Path.ChangeExtension(archive, ".sfc")).Open();
        stream.Write(Content(game));
    }

    private static byte[] Content(string game) => Encoding.ASCII.GetBytes(game);

    private static PreviewItemViewModel Row(MainViewModel vm, string game) => vm.AllPreviewItems.Single(r => r.Item.DatGameName == game);

    private string WriteDat(string file)
    {
        static string Rom(string game) =>
            $"<rom name=\"{game}.sfc\" size=\"{Content(game).Length}\" crc=\"{Crc32.HashToUInt32(Content(game)):x8}\"/>";
        return _tmp.WriteText(file, $"""
            <?xml version="1.0"?>
            <datafile>
            	<header><name>Nintendo - Super Nintendo Entertainment System</name><homepage>No-Intro</homepage></header>
            	<game name="{France}"><description>{France}</description>{Rom(France)}</game>
            	<game name="{Beta}" cloneof="{France}"><description>{Beta}</description>{Rom(Beta)}</game>
            	<game name="{Puzzle}"><description>{Puzzle}</description>{Rom(Puzzle)}</game>
            </datafile>
            """);
    }
}
