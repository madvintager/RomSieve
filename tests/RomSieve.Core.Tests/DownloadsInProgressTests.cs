using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.Core.Tests;

/// <summary>
/// Files of the source a download still writes: neither sorted nor isolated with the unmatched files, with the other
/// files of their game on disc, and told in the log.
/// </summary>
public sealed class DownloadsInProgressTests : IDisposable
{
    private const string WaitingKey = "log.downloads_in_progress";
    private const string FoldersKey = "log.download_folders_unfinished";

    private readonly TempDirectoryFixture _tmp = new();
    private readonly CoreTestServices _services = new("fr");
    private readonly List<(LogLevel Level, LocalizedMessage Message)> _logs = [];

    public void Dispose() => _tmp.Dispose();

    [Theory]
    [InlineData("Game (USA).zip|Game (USA).zip.aria2")]
    [InlineData("Game (USA).zip.!qB")]
    [InlineData("Game (USA).zip.part")]
    [InlineData("Game (USA).zip.crdownload")]
    public void AFileBeingDownloaded_ShouldBeLeftOutAndTold(string files)
    {
        Write([.. files.Split('|'), "Other (USA).sfc"]);

        Scan().Should().Equal("Other (USA).sfc");

        var (level, message) = _logs.Should().ContainSingle(l => l.Message.Key == WaitingKey).Subject;
        level.Should().Be(LogLevel.Warn);
        _services.I18n.Format(message).Should()
            .Contain("(1)")
            .And.Contain(files.Split('|')[0])
            .And.NotContain(".aria2", "the control file is not a file to wait for");
    }

    [Theory]
    [InlineData("Game (Europe).zip.aria2")]
    [InlineData(".0123456789abcdef.parts")]
    public void AFileThatOnlyServesADownload_ShouldBeLeftOutWithoutAWord(string name)
    {
        // The file of the control file is not there: another name does not hide the files next to it
        Write("Game (USA).zip", name);

        Scan().Should().Equal("Game (USA).zip");

        _logs.Should().NotContain(l => l.Message.Key == WaitingKey || l.Message.Key == FoldersKey);
    }

    [Fact]
    public void OrdinaryFiles_ShouldAllBeRead()
    {
        Write("Game (USA).part1.rar", "Parts (USA).sfc", "aria2", "part");

        Scan().Should().HaveCount(4);

        _logs.Should().NotContain(l => l.Message.Key == WaitingKey);
    }

    [Theory]
    [InlineData("Disc (Track 2).bin", "Disc (Track 2).bin.aria2")]
    [InlineData("Disc (Track 2).bin.!qB", null)]
    [InlineData("Disc (Track 2).bin.aria2", null)]
    public void AGameOnDisc_WithATrackBeingDownloaded_ShouldWaitWhole(string track, string? control)
    {
        WriteCue("Disc.cue", "Disc (Track 1).bin", "Disc (Track 2).bin");
        WriteCue("Ready.cue", "Ready.bin");
        Write("Disc (Track 1).bin", "Ready.bin", track);
        if (control is not null)
        {
            Write(control);
        }

        // Neither the descriptor nor its complete track, which would be sorted without it
        Scan().Should().Equal("Ready.cue");

        _logs.Should().ContainSingle(l => l.Message.Key == WaitingKey);
    }

    [Fact]
    public void AGameOnDisc_InAnotherFolderOfTheSameNames_ShouldBeRead()
    {
        WriteCue(Path.Combine("a", "Disc.cue"), "Disc.bin");
        WriteCue(Path.Combine("b", "Disc.cue"), "Disc.bin");
        Write(Path.Combine("a", "Disc.bin"), Path.Combine("a", "Disc.bin.aria2"), Path.Combine("b", "Disc.bin"));

        Scan().Should().Equal("b/Disc.cue");
    }

    [Fact]
    public void AGameWithTwoDescriptors_ShouldWaitWithBoth()
    {
        WriteCue("Disc.cue", "Disc.img");
        Write("Disc.ccd", "Disc.img", "Disc.sub", "Disc.sub.aria2");

        // The .ccd names the .sub being downloaded; the .cue only the .img, that the .ccd makes wait
        Scan().Should().BeEmpty();
    }

    [Fact]
    public void AFolderOfATorrentOfAria2_ShouldBeRead_AndToldAsPerhapsUnfinished()
    {
        Write(Path.Combine("Set", "Game (USA).zip"), "Set.aria2");

        Scan().Should().Equal("Set/Game (USA).zip");

        _logs.Should().NotContain(l => l.Message.Key == WaitingKey);
        var (level, message) = _logs.Should().ContainSingle(l => l.Message.Key == FoldersKey).Subject;
        level.Should().Be(LogLevel.Info);
        _services.I18n.Format(message).Should().Contain(_tmp.GetFilePath(Path.Combine("src", "Set")));
    }

    [Fact]
    public void AFolderOfATorrentOfAria2_ThatTheScanDoesNotRead_ShouldNotBeTold()
    {
        Write(Path.Combine("Set", "Game (USA).zip"), "Set.aria2", "Other (USA).sfc");

        Scan(recursive: false).Should().Equal("Other (USA).sfc");

        _logs.Should().NotContain(l => l.Message.Key == FoldersKey);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SeveralSources_ShouldEachTellTheirOwnDownload(bool trailingSeparator)
    {
        Write("Game (USA).zip");
        _tmp.WriteText("src.aria2", "control");
        _tmp.WriteText(Path.Combine("second", "Puzzle (USA).zip"), "puzzle");
        _tmp.WriteText(Path.Combine("second", "Puzzle (USA).zip.aria2"), "control");
        _tmp.WriteText(Path.Combine("second", "Quest (USA).zip"), "quest");
        var first = _tmp.GetFilePath("src") + (trailingSeparator ? Path.DirectorySeparatorChar : string.Empty);

        Scan(sources: [first, _tmp.GetFilePath("second")])
            .Should().Equal("Game (USA).zip", "../second/Quest (USA).zip");

        _services.I18n.Format(_logs.Single(l => l.Message.Key == WaitingKey).Message).Should().Contain("Puzzle (USA).zip");
        _logs.Single(l => l.Message.Key == FoldersKey).Message.Args["count"].Should().Be(1);
    }

    [Fact]
    public async Task ASort_ShouldNotIsolateAFileBeingDownloaded()
    {
        Write("Game (USA).zip", "Game (USA).zip.aria2", "Unknown.bin");
        var destination = _tmp.GetFilePath("dst");

        await _services.Processor.ExecuteAsync(
            new SortConfig
            {
                SourceDir = _tmp.GetFilePath("src"),
                DestinationDir = destination,
                TransferMode = TransferMode.Move,
                IsolateUnmatched = true
            },
            isDryRun: false);

        File.Exists(_tmp.GetFilePath(Path.Combine("src", "Game (USA).zip"))).Should().BeTrue();
        File.Exists(_tmp.GetFilePath(Path.Combine("src", "Game (USA).zip.aria2"))).Should().BeTrue();
        Directory.EnumerateFiles(destination, "*", SearchOption.AllDirectories)
            .Where(f => !DestinationGuard.IsGuardPath(f))
            .Select(Path.GetFileName).Should().Equal("Unknown.bin");
    }

    private void Write(params string[] names)
    {
        foreach (var name in names)
        {
            _tmp.WriteText(Path.Combine("src", name), name);
        }
    }

    private void WriteCue(string name, params string[] tracks) => _tmp.WriteText(
        Path.Combine("src", name),
        string.Concat(tracks.Select((track, i) => $"FILE \"{track}\" BINARY\n  TRACK {i + 1:00} MODE1/2352\n    INDEX 01 00:00:00\n")));

    /// <summary>The entries of a scan, relative to the first source; a track is not an entry but comes with its descriptor.</summary>
    private List<string> Scan(bool recursive = true, params string[] sources)
    {
        var config = new SortConfig
        {
            SourceDir = sources.Length > 0 ? sources[0] : _tmp.GetFilePath("src"),
            ExtraSourceDirs = [.. sources.Skip(1)],
            DestinationDir = _tmp.GetFilePath("dst"),
            Recursive = recursive,
            Filters = new FilterConfig { ScanArchives = false }
        };
        var scanner = new SourceScanner(
            config, _services.ChecksumService, _services.I18n, _services.OpticalCompanionService, (level, message) => _logs.Add((level, message)));
        return [.. scanner.Scan().Entries.Select(e => Path.GetRelativePath(_tmp.GetFilePath("src"), e.SourcePath).Replace('\\', '/'))];
    }
}
