using System.Text.Json;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using static RomSieve.Core.Tests.Fixtures.TorrentTestEncoder;

namespace RomSieve.Cli.Tests;

/// <summary>
/// The <c>torrent</c> command: the files of a torrent to download, chosen on the DAT alone, written as a list for aria2 or
/// as paths with a CSV report, and a summary written even with <c>--quiet</c>. Every run uses a configuration of a
/// temporary directory; the torrents are synthetic.
/// </summary>
public sealed class CliTorrentTests : IDisposable
{
    private const string GameBoy = "Nintendo - Game Boy";
    private const string GameBoyColor = "Nintendo - Game Boy Color";

    private readonly TempDirectoryFixture _temp = new();
    private readonly string _configPath;
    private readonly string _torrent;
    private readonly string _list;
    private readonly string _report;

    public CliTorrentTests()
    {
        _configPath = Path.Combine(_temp.CreateSubdirectory("config"), "config.json");
        _list = Path.Combine(_temp.Path, "list.txt");
        _report = Path.Combine(_temp.Path, "report.csv");
        WriteDat("gb.dat", GameBoy, "Alpha (USA)", "Alpha (Europe)", "Bravo (Japan)", "Charlie (USA)");
        WriteDat("gbc.dat", GameBoyColor, "Delta (USA)");
        _torrent = WriteTorrent("set.torrent", "Alpha (USA).zip", "Alpha (Europe).zip", ".pad/0", "Bravo (Japan).zip", "Delta (USA).zip", "Zulu (USA).zip");
        WriteConfig();
    }

    public void Dispose() => _temp.Dispose();

    private string DatPath(string name) => Path.Combine(_temp.Path, "dats", name);

    private void WriteDat(string file, string name, params string[] games) =>
        _temp.WriteText(Path.Combine("dats", file), $"""
            <?xml version="1.0"?>
            <datafile>
              <header><name>{name}</name><description>{name}</description><homepage>No-Intro</homepage></header>
            {string.Concat(games.Select((g, i) => $"  <game name=\"{g}\"><description>{g}</description><rom name=\"{g}.gb\" size=\"1024\" crc=\"0000000{i}\"/></game>\n"))}
            </datafile>
            """);

    private string WriteTorrent(string name, params string[] files) =>
        _temp.WriteBytes(name, Encode(Torrent("Some Set", [.. files.Select(f => File(f, 1024 * 1024, f.StartsWith(".pad", StringComparison.Ordinal) ? "p" : null))])));

    private void WriteConfig(Action<SortSettings>? configure = null)
    {
        var settings = new SortSettings
        {
            SourceDir = Path.Combine(_temp.Path, "no-source"),
            DestinationDir = Path.Combine(_temp.Path, "destination"),
            DatFile = DatPath("gb.dat"),
            OneGameOneRom = true,
            PriorityLanguages = ["en"],
            PriorityCountries = ["US", "EU"]
        };
        configure?.Invoke(settings);
        var data = new Dictionary<string, object?>(StringComparer.Ordinal) { ["ui_locale"] = "en" };
        SortSettingsSerializer.Write(settings, data);
        System.IO.File.WriteAllText(_configPath, JsonSerializer.Serialize(data));
    }

    private sealed record CliResult(int ExitCode, string Output, string Error);

    private async Task<CliResult> RunAsync(params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = await new CliApplication(output, error, _configPath).RunAsync(args);
        return new CliResult(exitCode, output.ToString(), error.ToString());
    }

    [Fact]
    public async Task WithOutput_ShouldWriteTheListForAria2AndTheReport_AndSummarizeThem()
    {
        var result = await RunAsync("torrent", "--torrent", _torrent, "-o", _list, "--report", _report);

        result.ExitCode.Should().Be(ExitCodes.Success, result.Error);
        (await System.IO.File.ReadAllLinesAsync(_list)).Should().Equal(_torrent, "  select-file=1,4");
        (await System.IO.File.ReadAllLinesAsync(_report)).Should().HaveCount(1 + 5 + 1, "a line per file, then Charlie, which the torrent lacks");
        result.Output.Should().Contain("Files to download: 2 out of 5 (2.00 MB out of 5.00 MB)")
            .And.Contain("Left out by the filters or the 1G1R: 1")
            .And.Contain("Unknown to the DAT, not chosen: 2, 2 of them")
            .And.Contain("absent from the torrent: 1")
            .And.Contain($"aria2c --input-file=\"{_list}\"")
            .And.NotContain("RVZ").And.NotContain("log.");
        Directory.Exists(Path.Combine(_temp.Path, "destination")).Should().BeFalse();
    }

    [Fact]
    public async Task PathsFormat_ShouldWriteThePaths_AndQuietKeepTheSummary()
    {
        var result = await RunAsync("torrent", "-t", _torrent, "-o", _list, "--format", "paths", "--quiet");

        result.ExitCode.Should().Be(ExitCodes.Success, result.Error);
        (await System.IO.File.ReadAllLinesAsync(_list)).Should().Equal("Alpha (USA).zip", "Bravo (Japan).zip");
        result.Output.Should().Contain("Files to download: 2 out of 5").And.NotContain("[INFO]").And.NotContain("aria2c");
    }

    [Fact]
    public async Task IncludeUnknown_ShouldChooseTheFilesKeptByTheirName_WhichTheSummaryOffersWithoutIt()
    {
        var without = await RunAsync("torrent", "-t", _torrent, "--quiet");
        var with = await RunAsync("torrent", "-t", _torrent, "-o", _list, "--include-unknown", "--quiet");

        without.Output.Should().Contain("would keep 2 from their name (2.00 MB): --include-unknown");
        with.ExitCode.Should().Be(ExitCodes.Success, with.Error);
        (await System.IO.File.ReadAllLinesAsync(_list))[1].Should().Be("  select-file=1,4-6");
        with.Output.Should().Contain("Unknown to the DAT, chosen anyway: 2").And.NotContain("--include-unknown");
    }

    [Fact]
    public async Task WithoutOutput_ShouldOnlySummarize()
    {
        var before = Directory.GetFiles(_temp.Path);

        var result = await RunAsync("torrent", "-t", _torrent);

        result.ExitCode.Should().Be(ExitCodes.Success, result.Error);
        result.Output.Should().Contain("Files to download: 2 out of 5").And.NotContain("List written");
        Directory.GetFiles(_temp.Path).Should().Equal(before);
    }

    [Fact]
    public async Task Lot_ShouldUseEveryDat_OrThoseOfDatOnly()
    {
        var all = await RunAsync("torrent", "-t", _torrent, "--dat", Path.Combine(_temp.Path, "dats"));
        var one = await RunAsync("torrent", "-t", _torrent, "--dat", Path.Combine(_temp.Path, "dats"), "--dat-only", GameBoyColor);

        all.Output.Should().Contain("Files to download: 3 out of 5");
        one.Output.Should().Contain("Files to download: 1 out of 5");
    }

    [Fact]
    public async Task ChdAndRvz_ShouldBeCountedAsFilesTheSortWillNotIdentify()
    {
        var torrent = WriteTorrent("discs.torrent", "Alpha (USA).chd", "Bravo (Japan).rvz");

        var result = await RunAsync("torrent", "-t", torrent);

        result.Output.Should().Contain("\"Identify CHDs by their name\": 1").And.Contain("RVZ files chosen, which RomSieve cannot sort: 1");
    }

    [Fact]
    public async Task WithoutPriority_ShouldSayThatThe1G1RDoesNotAct()
    {
        WriteConfig(s =>
        {
            s.PriorityLanguages = [];
            s.PriorityCountries = [];
        });

        var result = await RunAsync("torrent", "-t", _torrent);

        result.Output.Should().Contain("1G1R has no effect");
    }

    [Fact]
    public async Task InconsistentOptions_ShouldBeRefused()
    {
        string[][] commands =
        [
            ["torrent"],
            ["torrent", "-t", _torrent, "--report", _report],
            ["torrent", "-t", _torrent, "--format", "paths"],
            ["torrent", "-t", _torrent, "-o", _list, "--format", "magnet"],
            ["torrent", "-t", _torrent, "-o", DatPath("gb.dat")],
            ["torrent", "-t", _torrent, "-o", _list, "--report", Path.Combine(_temp.Path, "report.json")],
            ["torrent", "-t", _torrent, "-o", _list, "--dat-only", GameBoy]
        ];
        foreach (var command in commands)
        {
            (await RunAsync(command)).ExitCode.Should().Be(ExitCodes.InvalidArguments, string.Join(' ', command));
        }

        System.IO.File.Exists(_list).Should().BeFalse();
    }

    [Fact]
    public async Task OutputOverTheDat_ShouldBeRefused()
    {
        WriteDat("gb.txt", GameBoy, "Alpha (USA)");
        var before = await System.IO.File.ReadAllTextAsync(DatPath("gb.txt"));

        var result = await RunAsync("torrent", "-t", _torrent, "--dat", DatPath("gb.txt"), "-o", DatPath("gb.txt"));

        result.ExitCode.Should().Be(ExitCodes.InvalidArguments);
        (await System.IO.File.ReadAllTextAsync(DatPath("gb.txt"))).Should().Be(before);
    }

    [Fact]
    public async Task UnreadableTorrentOrDat_ShouldExitWithCode3()
    {
        var notATorrent = _temp.WriteText("page.torrent", "<html></html>");
        var mame = _temp.WriteText("mame.xml", """
            <?xml version="1.0"?>
            <datafile><header><name>MAME</name></header>
            <machine name="alpha"><description>Alpha</description><rom name="a" size="1" crc="00000001"/><driver status="good"/></machine></datafile>
            """);

        var page = await RunAsync("torrent", "-t", notATorrent, "-o", _list);
        var missing = await RunAsync("torrent", "-t", Path.Combine(_temp.Path, "missing.torrent"));
        var noDat = await RunAsync("torrent", "-t", _torrent, "--dat", DatPath("missing.dat"));
        var machines = await RunAsync("torrent", "-t", _torrent, "--dat", mame, "-o", _list);

        new[] { page, missing, noDat, machines }.Should().OnlyContain(r => r.ExitCode == ExitCodes.InvalidConfiguration);
        page.Error.Should().Contain("page.torrent").And.Contain("not a .torrent file");
        machines.Error.Should().Contain("MAME");
        System.IO.File.Exists(_list).Should().BeFalse();
    }

    [Fact]
    public async Task NothingChosenOrOutputThatCannotBeWritten_ShouldExitWithCode4_AndLeaveNothing()
    {
        var other = WriteTorrent("other.torrent", "Nintendo - Game Boy.zip");
        var absent = Path.Combine(_temp.Path, "absent", "list.txt");

        var nothing = await RunAsync("torrent", "-t", other, "-o", _list);
        var unwritable = await RunAsync("torrent", "-t", _torrent, "-o", absent);

        nothing.ExitCode.Should().Be(ExitCodes.CompletedWithErrors);
        nothing.Output.Should().Contain("each of its archives may hold a whole set");
        nothing.Error.Should().Contain("nothing was written");
        System.IO.File.Exists(_list).Should().BeFalse();
        unwritable.ExitCode.Should().Be(ExitCodes.CompletedWithErrors);
        unwritable.Error.Should().Contain("could not be written");
    }

    // The collection in "owned": files whose content is their name, as in the DAT and the torrent this writes for them
    private string WriteCollection(string[] games, params string[] owned)
    {
        static string Crc(string game) => System.IO.Hashing.Crc32.HashToUInt32(System.Text.Encoding.ASCII.GetBytes(game)).ToString("x8");
        _temp.WriteText(Path.Combine("dats", "gb.dat"), $"""
            <?xml version="1.0"?>
            <datafile>
              <header><name>{GameBoy}</name><description>{GameBoy}</description><homepage>No-Intro</homepage></header>
            {string.Concat(games.Select(g => $"  <game name=\"{g}\"><description>{g}</description><rom name=\"{g}.gb\" size=\"{g.Length}\" crc=\"{Crc(g)}\"/></game>\n"))}
            </datafile>
            """);
        foreach (var game in owned)
        {
            // The name of the file says nothing
            _temp.WriteText(Path.Combine("owned", "sub", $"{Crc(game)}.gb"), game);
        }

        return _temp.GetFilePath("owned");
    }

    [Fact]
    public async Task Collection_ShouldLeaveOutTheGamesItHas_AndTheSummarySayItEvenWithQuiet()
    {
        var owned = WriteCollection(["Alpha (USA)", "Alpha (Europe)", "Bravo (Japan)", "Charlie (USA)"], "Bravo (Japan)");
        var before = System.IO.Directory.GetFiles(owned, "*", SearchOption.AllDirectories);

        var result = await RunAsync("torrent", "-t", _torrent, "--collection", owned, "-o", _list, "--report", _report, "--quiet");

        result.ExitCode.Should().Be(ExitCodes.Success, result.Error);
        (await System.IO.File.ReadAllLinesAsync(_list)).Should().Equal(_torrent, "  select-file=1");
        result.Output.Should().Contain("Files to download: 1 out of 5")
            .And.Contain("Already in your collection, not downloaded: 1 (1.00 MB)")
            .And.Contain($"Compared with the collection: {owned}. Whole games of the DAT: 1, incomplete: 0")
            .And.Contain("absent from the torrent and from your collection: 1")
            .And.NotContain("--better-versions").And.NotContain("[INFO]");
        (await System.IO.File.ReadAllLinesAsync(_report)).Should().Contain(l => l.Contains("Bravo (Japan).zip;1048576;owned;") && l.EndsWith(";Bravo (Japan).gb"));
        System.IO.Directory.GetFiles(owned, "*", SearchOption.AllDirectories).Should().Equal(before);
    }

    [Fact]
    public async Task BetterVersion_ShouldBeOffered_ThenChosenWithTheOption()
    {
        var owned = WriteCollection(["Alpha (USA)", "Alpha (Europe)", "Bravo (Japan)"], "Alpha (Europe)");

        var without = await RunAsync("torrent", "-t", _torrent, "--collection", owned, "-o", _list, "--format", "paths");
        var lists = await System.IO.File.ReadAllLinesAsync(_list);
        var with = await RunAsync("torrent", "-t", _torrent, "--collection", owned, "--better-versions", "-o", _list, "--format", "paths");

        without.ExitCode.Should().Be(ExitCodes.Success, without.Error);
        lists.Should().Equal("Bravo (Japan).zip");
        without.Output.Should().Contain("Versions ranked higher than yours, not downloaded: 1 (Alpha (USA))")
            .And.Contain("--better-versions also chooses").And.Contain($"[INFO] Collection compared: {owned}");
        with.ExitCode.Should().Be(ExitCodes.Success, with.Error);
        (await System.IO.File.ReadAllLinesAsync(_list)).Should().Equal("Alpha (USA).zip", "Bravo (Japan).zip");
        with.Output.Should().Contain("Versions that replace yours: 1 (Alpha (USA))")
            .And.Contain("Sort these downloads together with your collection").And.NotContain("--better-versions");
    }

    [Fact]
    public async Task CollectionInSeveralFolders_WithEverything_ShouldExitWithCode4_AndWriteNothing()
    {
        var owned = WriteCollection(["Alpha (USA)", "Alpha (Europe)", "Bravo (Japan)"], "Alpha (USA)");
        var other = Path.GetDirectoryName(_temp.WriteText(Path.Combine("other", "b.gb"), "Bravo (Japan)"))!;

        var result = await RunAsync("torrent", "-t", _torrent, "--collection", owned, "--collection", other, "-o", _list);

        result.ExitCode.Should().Be(ExitCodes.CompletedWithErrors);
        result.Error.Should().Contain("already has everything").And.Contain("nothing was written");
        result.Output.Should().Contain($"{owned}, {other}. Whole games of the DAT: 2");
        System.IO.File.Exists(_list).Should().BeFalse();
    }

    [Fact]
    public async Task CollectionOptions_ShouldBeRefused_WithoutAFolderThatExists()
    {
        var owned = WriteCollection(["Alpha (USA)", "Bravo (Japan)"], "Alpha (USA)");
        var absent = Path.Combine(_temp.Path, "absent");

        var alone = await RunAsync("torrent", "-t", _torrent, "--better-versions", "-o", _list);
        var missing = await RunAsync("torrent", "-t", _torrent, "--collection", owned, "--collection", absent, "-o", _list);

        alone.ExitCode.Should().Be(ExitCodes.InvalidArguments);
        alone.Error.Should().Contain("--collection");
        missing.ExitCode.Should().Be(ExitCodes.InvalidConfiguration);
        missing.Error.Should().Contain(absent);
        System.IO.File.Exists(_list).Should().BeFalse();
    }

    [Fact]
    public async Task EmptyCollection_ShouldBeSaid_AndChangeNothing()
    {
        WriteCollection(["Alpha (USA)", "Bravo (Japan)"]);
        var empty = _temp.CreateSubdirectory("empty");

        var result = await RunAsync("torrent", "-t", _torrent, "--collection", empty, "-o", _list, "--quiet");

        result.ExitCode.Should().Be(ExitCodes.Success, result.Error);
        result.Output.Should().Contain("[WARN] No file in the folders of the collection");
        (await System.IO.File.ReadAllLinesAsync(_list)).Should().Equal(_torrent, "  select-file=1,4");
    }
}
