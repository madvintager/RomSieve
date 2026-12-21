using System.Diagnostics;
using System.IO.Hashing;
using System.Text;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using Xunit.Abstractions;

namespace RomSieve.Core.Tests;

/// <summary>
/// Simulation of a torrent (<see cref="SortProcessorService.SimulateTorrentAsync"/>): the games it holds are shown as those
/// of a source, with the status and the reason a sort of its files gives them; the files to download are always those that
/// <see cref="SortProcessorService.SelectTorrentFilesAsync"/> chooses, and no file of the torrent is left untold.
/// </summary>
public sealed class TorrentSimulationTests(ITestOutputHelper output) : IDisposable
{
    private const string GameBoy = "Nintendo - Game Boy";
    private const string Nes = "Nintendo - Nintendo Entertainment System";
    private const string PlayStation = "Sony - PlayStation";
    private const string Cas = "MSX MSX - Games - [CAS]";
    private const string Dsk = "MSX MSX - Games - [DSK]";
    private const string Cartridge = "MSX MSX - Games - [ROM]";
    private const long CasSize = 300;
    private const long DskSize = 7200;
    private const long RomSize = 1024;

    private readonly TempDirectoryFixture _tmp = new();
    private readonly CoreTestServices _services = new();

    public void Dispose() => _tmp.Dispose();

    private static string Crc(string text) => Crc32.HashToUInt32(Encoding.ASCII.GetBytes(text)).ToString("x8");

    private static string Rom(string name, long size = 1024) => $"""<rom name="{name}" size="{size}" crc="{Crc(name)}"/>""";

    private static (string Game, string Roms) Game(string name, string extension = ".gb", long size = 1024) => (name, Rom(name + extension, size));

    private string WriteDat(string path, string name, string homepage, params (string Game, string Roms)[] games) =>
        _tmp.WriteText(path, $"""
            <?xml version="1.0"?>
            <datafile>
            	<header><name>{name}</name><description>{name}</description><homepage>{homepage}</homepage></header>
            {string.Concat(games.Select(g => $"	<game name=\"{g.Game}\"><description>{g.Game}</description>{g.Roms}</game>\n"))}
            </datafile>
            """);

    private string WriteGameBoyDat(params string[] games) => WriteDat("gb.xml", GameBoy, "No-Intro", [.. games.Select(g => Game(g))]);

    private string WriteDiscDat(params string[] games) => WriteDat("psx.xml", PlayStation, "redump.org",
        [.. games.Select(g => (g, Rom(g + ".cue", 100) + Rom(g + ".bin", 2352)))]);

    // Two DATs that share Castle (USA) and Castle (Europe); only the NES one knows Alpha, only the Game Boy one Bravo
    private string WriteLot()
    {
        WriteDat(Path.Combine("dats", "nes.xml"), Nes, "No-Intro",
            Game("Castle (USA)", ".bin", 4096), Game("Castle (Europe)", ".bin", 4096), Game("Alpha (USA)", ".bin", 4096));
        WriteDat(Path.Combine("dats", "gb.xml"), GameBoy, "No-Intro",
            Game("Castle (USA)"), Game("Castle (Europe)"), Game("Bravo (USA)"));
        return _tmp.GetFilePath("dats");
    }

    // A game in the three formats of the MSX, and one of the tapes alone
    private string WriteMsxLot()
    {
        WriteDat(Path.Combine("dats", "cas.dat"), Cas, "TOSEC",
            Game("Tetris (1987)(Mirrorsoft)(GB)", ".cas", CasSize), Game("Buzz Off! (1984)(Electric Software)(GB)", ".cas", CasSize));
        WriteDat(Path.Combine("dats", "dsk.dat"), Dsk, "TOSEC", Game("Tetris (1987)(Mirrorsoft)(GB)", ".dsk", DskSize));
        WriteDat(Path.Combine("dats", "rom.dat"), Cartridge, "TOSEC", Game("Tetris (1987)(Mirrorsoft)(GB)", ".rom", RomSize));
        return _tmp.GetFilePath("dats");
    }

    private static SortConfig Config(string dat, Action<SortConfig>? configure = null)
    {
        var config = new SortConfig
        {
            SourceDir = string.Empty,
            DestinationDir = string.Empty,
            DatFile = dat,
            DatRecursive = true,
            Pattern = "{title}",
            Filters = new FilterConfig { OneGameOneRom = true, PriorityLanguages = ["en"], PriorityCountries = ["US", "EU", "JP"] }
        };
        configure?.Invoke(config);
        return config;
    }

    private static void ForMiSTer(SortConfig config)
    {
        config.Frontend = FrontendTarget.MiSTer;
        config.OneGameOneRomPerPlatform = true;
        config.Filters.PreferredMediaType = MediaPreference.Cartridge;
    }

    // A torrent of files "path" or "path:size"; a path ending with "#pad" is a padding file
    private static TorrentFileList Torrent(params string[] files)
    {
        var list = files.Select((text, index) =>
        {
            var parts = text.Split(':');
            var isPadding = parts[0].EndsWith("#pad", StringComparison.Ordinal);
            return new TorrentFile(index + 1, parts[0].Split('/'), parts.Length > 1 ? long.Parse(parts[1]) : 1024, isPadding, true);
        }).ToList();
        return new TorrentFileList("Some Set", false, list, list.Where(f => !f.IsPadding).Sum(f => f.Size), string.Empty);
    }

    /// <summary>
    /// Simulates a torrent, and checks what is true of every one: the files to download are those the choice of the files
    /// gives, those of the items kept; each file is of an item at least; the volumes are those of the torrent.
    /// </summary>
    private async Task<TorrentSimulation> SimulateAsync(SortConfig config, TorrentFileList torrent)
    {
        var simulation = await _services.Processor.SimulateTorrentAsync(config, torrent);
        var selection = await _services.Processor.SelectTorrentFilesAsync(config, torrent);
        Check(simulation, selection);
        return simulation;
    }

    private Task<TorrentSimulation> SimulateAsync(SortConfig config, params string[] files) => SimulateAsync(config, Torrent(files));

    private static void Check(TorrentSimulation simulation, TorrentSelectionResult selection)
    {
        ShouldBeSame(simulation.Selection, selection);

        var items = simulation.Items;
        items.Should().OnlyContain(it => it.Torrent != null && it.Torrent.Files.Count > 0);
        items.Select(SortSelection.GetItemKey).ToHashSet().Should().HaveCount(items.Count, "each row has its own key");
        SortedSet<int> NumbersOf(IEnumerable<ProcessItem> some) => [.. some.SelectMany(it => it.Torrent!.Files).Select(f => f.Number)];
        NumbersOf(items).SetEquals(selection.Files.Select(f => f.File.Number)).Should().BeTrue("each file is in a row");
        NumbersOf(items.Where(it => it.Status == FileStatus.Valid))
            .SetEquals(selection.Files.Where(f => f.Status == TorrentFileStatus.Chosen).Select(f => f.File.Number)).Should().BeTrue("the rows kept give the files chosen");

        var stats = simulation.Stats;
        (stats.ValidBytes, stats.TotalBytes, stats.TotalScanned).Should().Be((selection.ChosenSize, simulation.Torrent.TotalSize, items.Count));
        if (stats.DuplicateCount == 0)
        {
            // The volume of the duplicates is not told, as for a sort
            (stats.ValidBytes + stats.ExcludedBytes + stats.UnmatchedBytes).Should().Be(stats.TotalBytes);
        }

        (stats.NotIsolatedCount, stats.NotIsolatedBytes).Should().Be((stats.UnmatchedCount, stats.UnmatchedBytes), "a file of no game stays in the torrent");
        items.Where(it => it.Status == FileStatus.Unmatched).Any(it => SelectionFilter.IsWritten(it) || SelectionFilter.IsReleaseWritten(it)).Should().BeFalse();
    }

    // Two selections, told whole; the first difference only, since a torrent may have thousands of files
    private static void ShouldBeSame(TorrentSelectionResult actual, TorrentSelectionResult expected)
    {
        static List<string> Tell(TorrentSelectionResult result) =>
        [
            .. result.Files.Select(f => $"{f.File.FullPath}: {f.Status} {f.Rule} {f.Dat} {f.Game} [{string.Join(",", f.OtherDats)}] {Describe(f.Reason)} better:{f.BetterVersion} {f.SortIssue} {f.IsKeptByName}"),
            .. result.MissingGames.Select(g => $"missing: {g.Dat} {g.Game} {g.Size}"),
            .. result.UnknownReleases.Select(u => $"unknown: {u.Name} {u.IsProposed} {Describe(u.Reason)} [{string.Join(",", u.ChosenOfTitle.Select(f => f.Number))}]")
        ];
        var (one, other) = (Tell(actual), Tell(expected));
        one.Zip(other).FirstOrDefault(pair => pair.First != pair.Second).Should().Be(default((string, string)));
        one.Should().HaveCount(other.Count);
    }

    private static string Describe(LocalizedMessage? message) =>
        message is null ? "-" : $"{message.Key}({string.Join(", ", message.Args.Select(a => $"{a.Key}={(a.Value is LocalizedMessage nested ? Describe(nested) : a.Value)}"))})";

    private static string TellRow(ProcessItem it) =>
        $"{it.Torrent!.Key} {it.Status} {it.Is1G1RWinner} {it.WinnerReference} {it.EliminatedBy} {Describe(it.StatusReason)} better:{TorrentRelease.BetterVersionOf(it)}";

    // As the table does: the choice is kept, then the game selected again among the rows
    private void Force(TorrentSimulation simulation, SortConfig config, string path, bool isForced = true)
    {
        var item = ItemOf(simulation, path);
        var key = _services.FilterService.SerializeCanonicalGameKey(item.Parsed);
        if (isForced)
        {
            config.Filters.Manual1G1RWinners[key] = item.DisplayName;
        }
        else
        {
            config.Filters.Manual1G1RWinners.Remove(key);
        }

        _services.Processor.RecalculateGameItems(
            simulation.Items.Where(it => it.Parsed.IsConform && _services.FilterService.SerializeCanonicalGameKey(it.Parsed) == key).ToList(),
            config, simulation.DatCatalog, simulation.Items);
    }

    /// <summary>
    /// Forces versions in a simulation, and checks that its rows and its files are those of the whole selection made again
    /// with these choices, then that taking them back gives the first simulation.
    /// </summary>
    private async Task<(TorrentSimulation Simulation, TorrentSelectionResult Files)> ForceAsync(SortConfig config, string[] forced, params string[] files)
    {
        var simulation = await SimulateAsync(config, files);
        var before = simulation.Items.Select(TellRow).ToList();
        foreach (var path in forced)
        {
            Force(simulation, config, path);
        }

        var chosen = _services.Processor.ChooseTorrentFiles(simulation, config);
        var again = await SimulateAsync(config, files);
        simulation.Items.Select(TellRow).Should().Equal(again.Items.Select(TellRow));
        ShouldBeSame(chosen, again.Selection);
        _services.Processor.RecomputeStats(simulation.Items, simulation.Stats).Should().BeEquivalentTo(again.Stats);

        // The choices taken back, on the simulation made with them
        foreach (var path in forced)
        {
            Force(again, config, path, isForced: false);
        }

        again.Items.Select(TellRow).Should().Equal(before);
        ShouldBeSame(_services.Processor.ChooseTorrentFiles(again, config), simulation.Selection);
        return (simulation, chosen);
    }

    private static string[] Chosen(TorrentSelectionResult result) =>
        [.. result.Files.Where(f => f.Status == TorrentFileStatus.Chosen).Select(f => f.File.FullPath)];

    private static ProcessItem ItemOf(TorrentSimulation simulation, string path) =>
        simulation.Items.Single(it => it.Torrent!.Files.Any(f => f.FullPath == path));

    private string KeyOf(TorrentSimulation simulation, string game) =>
        _services.FilterService.SerializeCanonicalGameKey(simulation.Items.Single(it => it.DatGameName == game).Parsed);

    private static string[] Kept(TorrentSimulation simulation) =>
        [.. simulation.Items.Where(it => it.Status == FileStatus.Valid).Select(it => $"{it.DatName}: {it.DatGameName}")];

    // =========================================================================
    // A row per game
    // =========================================================================

    [Fact]
    public async Task Games_ShouldBeRowsInTheOrderOfTheTorrent_WithTheirReasonAndTheirVolume()
    {
        var dat = WriteGameBoyDat("Alpha (USA)", "Alpha (Europe)", "Bravo (Europe)", "Bravo (USA)", "Charlie (USA)");

        var simulation = await SimulateAsync(Config(dat), "Bravo (Europe).7z:10", "Alpha (Europe).7z:20", "Alpha (USA).7z:30");

        simulation.Items.Select(it => (it.DatGameName, it.Status, it.Torrent!.Size)).Should().Equal(
            ("Bravo (Europe)", FileStatus.Valid, 10),
            ("Alpha (Europe)", FileStatus.Excluded, 20),
            ("Alpha (USA)", FileStatus.Valid, 30));
        simulation.Items.Should().OnlyContain(it => it.DatName == GameBoy);
        ItemOf(simulation, "Alpha (Europe).7z").StatusReason!.Key.Should().Be("reason.1g1r_discarded");
        ItemOf(simulation, "Alpha (Europe).7z").WinnerReference.Should().Be("Alpha (USA).gb");
        TorrentRelease.BetterVersionOf(ItemOf(simulation, "Bravo (Europe).7z")).Should().Be("Bravo (USA).gb");
        TorrentRelease.BetterVersionOf(ItemOf(simulation, "Alpha (USA).7z")).Should().BeNull();
        simulation.Selection.MissingGames.Select(g => g.Game).Should().Equal("Charlie (USA)");
        simulation.Stats.Should().Match<ProcessStats>(s =>
            s.DatTotalRoms == 5 && s.DatMatchedCount == 0 && s.DatNameMatchedCount == 3 && s.DatMissingCount == 2 && s.PerDat == null);
        simulation.Stats.DatCompletionPct.Should().BeApproximately(60.0, 0.001);
    }

    /// <summary>What the table tells of each version is what the simulation of a sort tells of it, once downloaded.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Rows_ShouldBeThoseOfASimulationOfTheFilesDownloaded(bool oneGameOneRom)
    {
        string[] present =
        [
            "Alpha (Europe)", "Alpha (Japan)", "Bravo (USA)", "Bravo (USA) (Rev 1)", "Charlie (Japan)", "Delta (USA) (Beta)",
            "Echo (Europe) (En,Fr,De)", "Echo (Germany)", "Foxtrot (USA) (Unl)"
        ];
        static string Content(string name) => "DATA OF " + name;
        var dat = WriteDat("gb.xml", GameBoy, "No-Intro", [.. present.Append("Alpha (USA)").Select(name =>
            (name, $"""<rom name="{name}.gb" size="{Content(name).Length}" crc="{Crc(Content(name))}"/>"""))]);
        foreach (var name in present)
        {
            _tmp.WriteText(Path.Combine("source", name + ".gb"), Content(name));
        }

        var config = Config(dat, c =>
        {
            c.Filters.OneGameOneRom = oneGameOneRom;
            c.Filters.NoIntroExcludeDevVersions = true;
        });
        var simulation = await SimulateAsync(config, [.. present.Select(name => $"{name}.gb:{Content(name).Length}")]);
        config.SourceDir = _tmp.GetFilePath("source");
        config.DestinationDir = _tmp.GetFilePath("dest");
        var sort = await _services.Processor.ExecuteAsync(config, isDryRun: true);

        IEnumerable<string> Tell(IEnumerable<ProcessItem> items) => items.Select(it => string.Join(" | ",
            it.DatGameName, it.DatName, it.Status, it.Is1G1RWinner, it.WinnerReference, it.EliminatedBy, it.StatusReason is { } reason ? _services.I18n.Format(reason) : null));
        Tell(simulation.Items).Should().BeEquivalentTo(Tell(sort.Items));
        (simulation.Stats.ValidCount, simulation.Stats.ExcludedCount, simulation.Stats.DatTotalRoms, simulation.Stats.DatMissingCount, simulation.Stats.DatCompletionPct)
            .Should().Be((sort.Stats.ValidCount, sort.Stats.ExcludedCount, sort.Stats.DatTotalRoms, sort.Stats.DatMissingCount, sort.Stats.DatCompletionPct));
    }

    [Fact]
    public async Task DiscInAFolder_ShouldBeOneRow_WithItsTracksAndTheFilesThatGoWithIt()
    {
        var dat = WriteDiscDat("Alpha (USA)", "Alpha (Europe)", "Bravo (USA)");

        var simulation = await SimulateAsync(Config(dat),
            "SBI/Alpha (USA).sbi:8", "SBI/Bravo (USA).sbi:9", "Alpha (USA)/Alpha (USA).cue:100", "Alpha (USA)/Alpha (USA).bin:2352",
            "Alpha (Europe).7z:900", "pad/1#pad:50");

        var kept = ItemOf(simulation, "Alpha (USA)/Alpha (USA).cue");
        kept.Torrent!.Files.Select(f => f.Number).Should().Equal(1, 3, 4);
        kept.Torrent.Roms.Should().BeEquivalentTo("Alpha (USA).cue", "Alpha (USA).bin");
        ItemOf(simulation, "Alpha (Europe).7z").Torrent!.Roms.Should().BeNull("an archive stands for all of them");
        ItemOf(simulation, "SBI/Bravo (USA).sbi").Status.Should().Be(FileStatus.Unmatched, "its game is not in the torrent");
        simulation.Items.Should().HaveCount(3);
        simulation.Stats.DatNameMatchedCount.Should().Be(4);
    }

    [Fact]
    public async Task TrackAbsentFromTheTorrent_ShouldMakeItsRowIncomplete()
    {
        var dat = WriteDiscDat("Alpha (USA)", "Bravo (USA)");

        var simulation = await SimulateAsync(
            Config(dat, c => c.Filters.NoIntroCompleteMultimediaSetsOnly = true),
            "Alpha (USA).cue:100", "Bravo (USA).cue:100", "Bravo (USA).bin:2352");

        ItemOf(simulation, "Alpha (USA).cue").StatusReason!.Key.Should().Be("reason.incomplete_disc");
        ItemOf(simulation, "Alpha (USA).cue").Torrent!.Roms.Should().Equal("Alpha (USA).cue");
        ItemOf(simulation, "Bravo (USA).cue").Status.Should().Be(FileStatus.Valid);
        simulation.Stats.DatNameMatchedCount.Should().Be(3);
    }

    [Fact]
    public async Task FormerNameAndCopies_ShouldBeOfTheRowOfTheirGame()
    {
        var dat = WriteDiscDat("Alpha (Europe) (Rev 1)");

        var simulation = await SimulateAsync(Config(dat), "one/Alpha (Europe) (v1.1).7z:10", "two/Alpha (Europe) (v1.1).zip:11");

        var item = simulation.Items.Should().ContainSingle().Subject;
        (item.DatGameName, item.Torrent!.Files.Count, item.Torrent.Size).Should().Be(("Alpha (Europe) (Rev 1)", 2, 21));
    }

    [Fact]
    public async Task OtherDumpOfADisk_ShouldBeADuplicate_LeftInTheTorrent()
    {
        var dat = WriteDat("amiga.xml", "Commodore Amiga - Games - [ADF]", "TOSEC",
            Game("Alpha (1990)(Some)(Disk 1 of 2)", ".adf"), Game("Alpha (1990)(Some)(Disk 1 of 2)[docs]", ".adf"), Game("Alpha (1990)(Some)(Disk 2 of 2)", ".adf"));

        var simulation = await SimulateAsync(Config(dat),
            "Alpha (1990)(Some)(Disk 1 of 2)[docs].adf", "Alpha (1990)(Some)(Disk 1 of 2).adf", "Alpha (1990)(Some)(Disk 2 of 2).adf");

        simulation.Items.Select(it => it.Status).Should().Equal(FileStatus.Duplicate, FileStatus.Valid, FileStatus.Valid);
        simulation.Selection.Files[0].Should().Match<TorrentFileChoice>(f => f.Status == TorrentFileStatus.Excluded && f.Reason!.Key == "reason.duplicate_1g1r");
        simulation.Stats.ValidBytes.Should().Be(2048);
    }

    // =========================================================================
    // The files of no game
    // =========================================================================

    [Fact]
    public async Task FilesOfNoGame_ShouldBeNonConformingRows_SayingWhy()
    {
        var dat = WriteDiscDat("Alpha (USA)", "Bravo (USA)");

        var simulation = await SimulateAsync(Config(dat),
            "Alpha (USA).7z", "Bravo (USA)/Bravo (USA).cue:100", "Bravo (USA)/Bravo (USA).bin:4704",
            "Zulu (USA).cue:7", "Zulu (USA).bin:8", "readme.txt:9");

        ItemOf(simulation, "Bravo (USA)/Bravo (USA).bin").Should().Match<ProcessItem>(it =>
            it.Status == FileStatus.Unmatched && it.StatusReason!.Key == "reason.torrent_size_differs" && it.Torrent!.Files.Count == 2);
        ItemOf(simulation, "Zulu (USA).bin").Should().Match<ProcessItem>(it =>
            it.Status == FileStatus.Unmatched && it.StatusReason!.Key == "reason.unmatched_not_in_dat" && it.Torrent!.Files.Count == 2);
        ItemOf(simulation, "readme.txt").Status.Should().Be(FileStatus.Unmatched);
        simulation.Items.Should().HaveCount(4);
        (simulation.Stats.ValidCount, simulation.Stats.UnmatchedCount).Should().Be((1, 3));
    }

    [Fact]
    public async Task UnusablePath_ShouldBeARow_NeverDownloaded()
    {
        var dat = WriteGameBoyDat("Alpha (USA)");
        var torrent = new TorrentFileList("Set", false, [new TorrentFile(1, ["..", "Alpha (USA).gb"], 1024, false, false)], 1024, string.Empty);

        var simulation = await SimulateAsync(Config(dat), torrent);

        simulation.Items.Single().Status.Should().Be(FileStatus.Unmatched);
        simulation.Stats.DatNameMatchedCount.Should().Be(0);
    }

    // =========================================================================
    // Several DATs
    // =========================================================================

    [Fact]
    public async Task Lot_ShouldGiveEachDatItsRows_AndCountThoseTheTorrentHoldsNothingOf()
    {
        var dats = WriteLot();

        var both = await SimulateAsync(Config(dats), $"{GameBoy}/Castle (USA).zip", $"{Nes}/Castle (USA).zip", $"{Nes}/Alpha (USA).zip");
        var one = await SimulateAsync(Config(dats), "Bravo (USA).zip");

        Kept(both).Should().Equal($"{GameBoy}: Castle (USA)", $"{Nes}: Castle (USA)", $"{Nes}: Alpha (USA)");
        both.Stats.PerDat!.Select(d => (d.Name, d.TotalRoms, d.NameMatchedCount, d.MissingCount, d.GamesFound)).Should().BeEquivalentTo(
            [(GameBoy, 3, 1, 2, 1), (Nes, 3, 2, 1, 2)]);
        one.Stats.PerDat!.Select(d => (d.Name, d.TotalRoms, d.NameMatchedCount, d.MissingCount, d.GamesFound)).Should().BeEquivalentTo(
            [(GameBoy, 3, 1, 2, 1), (Nes, 3, 0, 3, 0)]);
        (one.Stats.DatTotalRoms, one.Stats.DatNameMatchedCount, one.Stats.DatMissingCount).Should().Be((6, 1, 5));
    }

    [Fact]
    public async Task FileSeveralDatsKnow_ShouldBeOfARowOfEach_AndCountedOnce()
    {
        var simulation = await SimulateAsync(Config(WriteLot()), "Castle (USA).zip:10", "Castle (Europe).zip:20", "Alpha (USA).zip:30", "Bravo (USA).zip:40");

        var castles = simulation.Items.Where(it => it.DatGameName == "Castle (USA)").ToList();
        castles.Should().HaveCount(2).And.OnlyContain(it => it.Status == FileStatus.Valid && it.OtherDats.Count == 1);
        castles.Select(it => it.DatName).Should().BeEquivalentTo(GameBoy, Nes);
        ItemOf(simulation, "Alpha (USA).zip").OtherDats.Should().BeEmpty();
        (simulation.Stats.ValidBytes, simulation.Stats.ExcludedBytes).Should().Be((80, 20));
    }

    [Fact]
    public async Task GameOfThePlatform_ShouldBeDownloadedWithOneDatOnly_AsASortWritesIt()
    {
        var config = Config(WriteMsxLot(), ForMiSTer);

        var simulation = await SimulateAsync(config,
            $"Tetris (1987)(Mirrorsoft)(GB).cas:{CasSize}", $"Tetris (1987)(Mirrorsoft)(GB).dsk:{DskSize}", $"Tetris (1987)(Mirrorsoft)(GB).rom:{RomSize}",
            $"Buzz Off! (1984)(Electric Software)(GB).cas:{CasSize}");

        Kept(simulation).Should().Equal($"{Cartridge}: Tetris (1987)(Mirrorsoft)(GB)", $"{Cas}: Buzz Off! (1984)(Electric Software)(GB)");
        var tape = ItemOf(simulation, "Tetris (1987)(Mirrorsoft)(GB).cas");
        tape.StatusReason!.Key.Should().Be("reason.1g1r_other_dat");
        TorrentRelease.BetterVersionOf(tape).Should().BeNull();
        simulation.Selection.Files[0].Should().Match<TorrentFileChoice>(f =>
            f.Status == TorrentFileStatus.Excluded && f.Reason!.Key == "reason.1g1r_other_dat" && f.BetterVersion == null);
    }

    [Fact]
    public async Task ArchiveOfAGameOfThePlatform_ShouldBeDownloaded_ThoughOnlyOneDatKeepsIt()
    {
        var simulation = await SimulateAsync(Config(WriteMsxLot(), ForMiSTer), "Tetris (1987)(Mirrorsoft)(GB).zip:10");

        simulation.Items.Should().HaveCount(3, "nothing tells which format it holds");
        Kept(simulation).Should().Equal($"{Cartridge}: Tetris (1987)(Mirrorsoft)(GB)");
        (simulation.Selection.ChosenCount, simulation.Stats.ValidBytes, simulation.Stats.ExcludedBytes).Should().Be((1, 10, 0));
    }

    [Theory]
    [InlineData("option")]
    [InlineData("frontend")]
    [InlineData("1g1r")]
    public async Task GameOfThePlatform_ShouldBeDownloadedWithEachDat_WithoutTheOption(string missing)
    {
        var config = Config(WriteMsxLot(), c =>
        {
            ForMiSTer(c);
            c.OneGameOneRomPerPlatform = missing != "option";
            c.Frontend = missing == "frontend" ? FrontendTarget.None : c.Frontend;
            c.Filters.OneGameOneRom = missing != "1g1r";
        });

        var simulation = await SimulateAsync(config,
            $"Tetris (1987)(Mirrorsoft)(GB).cas:{CasSize}", $"Tetris (1987)(Mirrorsoft)(GB).dsk:{DskSize}", $"Tetris (1987)(Mirrorsoft)(GB).rom:{RomSize}");

        Kept(simulation).Should().HaveCount(3);
    }

    [Fact]
    public async Task GameAbsentOfADat_ShouldNotBeMissing_WhenAnotherOneOfThePlatformGivesIt()
    {
        var dats = WriteMsxLot();

        // The cartridge is not in the torrent; its DAT is one of it by another file
        WriteDat(Path.Combine("dats", "rom.dat"), Cartridge, "TOSEC",
            Game("Tetris (1987)(Mirrorsoft)(GB)", ".rom", RomSize), Game("Zulu (1988)(Some)(GB)", ".rom", RomSize), Game("Yankee (1988)(Some)(GB)", ".rom", RomSize));
        string[] files = [$"Tetris (1987)(Mirrorsoft)(GB).dsk:{DskSize}", $"Zulu (1988)(Some)(GB).rom:{RomSize}"];

        var with = await SimulateAsync(Config(dats, ForMiSTer), files);
        var without = await SimulateAsync(Config(dats), files);

        with.Selection.MissingGames.Select(g => g.Game).Should().Equal("Yankee (1988)(Some)(GB)");
        without.Selection.MissingGames.Select(g => g.Game).Should().BeEquivalentTo("Tetris (1987)(Mirrorsoft)(GB)", "Yankee (1988)(Some)(GB)");
    }

    // =========================================================================
    // Choices made by hand
    // =========================================================================

    [Fact]
    public async Task VersionForcedByHand_ShouldBeDownloaded_WithoutABetterVersion()
    {
        var config = Config(WriteGameBoyDat("Alpha (USA)", "Alpha (Europe)", "Alpha (Japan)"));
        string[] files = ["Alpha (Europe).7z", "Alpha (Japan).7z"];
        var before = await SimulateAsync(config, files);
        var japan = ItemOf(before, "Alpha (Japan).7z");
        config.Filters.Manual1G1RWinners[_services.FilterService.SerializeCanonicalGameKey(japan.Parsed)] = japan.DisplayName;

        var after = await SimulateAsync(config, files);

        TorrentRelease.BetterVersionOf(ItemOf(before, "Alpha (Europe).7z")).Should().Be("Alpha (USA).gb");
        Kept(after).Should().Equal($"{GameBoy}: Alpha (Japan)");
        TorrentRelease.BetterVersionOf(ItemOf(after, "Alpha (Japan).7z")).Should().BeNull();
        after.Items.Select(SortSelection.GetItemKey).Should().Equal(before.Items.Select(SortSelection.GetItemKey), "a row is the same from one simulation to the next");
    }

    [Fact]
    public async Task ForcedVersion_ShouldTakeThePlaceOfTheOneChosen()
    {
        var config = Config(WriteGameBoyDat("Alpha (USA)", "Alpha (Europe)", "Alpha (Japan)", "Bravo (USA)", "Bravo (Europe)"));

        var (simulation, files) = await ForceAsync(config, ["Alpha (Japan).7z", "Bravo (Europe).7z"],
            "Alpha (Europe).7z", "Alpha (Japan).7z", "Bravo (USA).7z", "Bravo (Europe).7z");

        Chosen(simulation.Selection).Should().Equal("Alpha (Europe).7z", "Bravo (USA).7z");
        Chosen(files).Should().Equal("Alpha (Japan).7z", "Bravo (Europe).7z");
        files.Files[1].Reason!.Key.Should().Be("reason.1g1r_winner_manual");
        files.BetterVersionCount.Should().Be(0);
    }

    [Fact]
    public async Task VersionTheFiltersExclude_ShouldBeForced_AndItsGameNoLongerMissing()
    {
        var config = Config(WriteGameBoyDat("Alpha (USA)", "Alpha (USA) (Beta)", "Bravo (USA)"), c => c.Filters.NoIntroExcludeDevVersions = true);

        var (simulation, files) = await ForceAsync(config, ["Alpha (USA) (Beta).7z"], "Alpha (USA) (Beta).7z", "Bravo (USA).7z");

        simulation.Selection.MissingGames.Select(g => g.Game).Should().Equal("Alpha (USA)");
        Chosen(files).Should().Equal("Alpha (USA) (Beta).7z", "Bravo (USA).7z");
        files.MissingGames.Should().BeEmpty();
    }

    [Fact]
    public async Task ForcedDisc_ShouldTakeEveryDiscOfItsVersion()
    {
        var config = Config(WriteDiscDat("Alpha (USA) (Disc 1)", "Alpha (USA) (Disc 2)", "Alpha (Europe) (Disc 1)", "Alpha (Europe) (Disc 2)"));

        var (_, files) = await ForceAsync(config, ["Alpha (Europe) (Disc 1).7z"],
            "Alpha (USA) (Disc 1).7z", "Alpha (USA) (Disc 2).7z", "Alpha (Europe) (Disc 1).7z", "Alpha (Europe) (Disc 2).7z");

        Chosen(files).Should().Equal("Alpha (Europe) (Disc 1).7z", "Alpha (Europe) (Disc 2).7z");
    }

    [Theory]
    [InlineData("Alpha (USA).cue")]
    [InlineData("Alpha (Japan).7z")]
    public async Task DiscWithoutItsTrack_ShouldStayIncomplete_OnceItsGameIsTouched(string forced)
    {
        var config = Config(WriteDiscDat("Alpha (USA)", "Alpha (Europe)", "Alpha (Japan)"), c => c.Filters.NoIntroCompleteMultimediaSetsOnly = true);
        string[] torrent = ["Alpha (USA).cue:100", "Alpha (Europe).7z", "Alpha (Japan).7z"];

        await ForceAsync(config, [forced], torrent);

        // Any choice in the game selects its versions again: the one that lacks a track must not become whole
        var simulation = await SimulateAsync(config, torrent);
        Force(simulation, config, "Alpha (Japan).7z");
        Force(simulation, config, "Alpha (Japan).7z", isForced: false);
        ItemOf(simulation, "Alpha (USA).cue").StatusReason!.Key.Should().Be("reason.incomplete_disc");
        Chosen(_services.Processor.ChooseTorrentFiles(simulation, config)).Should().Equal("Alpha (Europe).7z");
    }

    [Theory]
    [InlineData("Tetris (1987)(Mirrorsoft)(GB).cas")]
    [InlineData("Tetris (1987)(Mirrorsoft)(GB).dsk")]
    public async Task FormatForced_ShouldBeTheOnlyOneOfThePlatform(string forced)
    {
        var (simulation, files) = await ForceAsync(Config(WriteMsxLot(), ForMiSTer), [forced],
            $"Tetris (1987)(Mirrorsoft)(GB).cas:{CasSize}", $"Tetris (1987)(Mirrorsoft)(GB).dsk:{DskSize}", $"Tetris (1987)(Mirrorsoft)(GB).rom:{RomSize}");

        Chosen(simulation.Selection).Should().Equal("Tetris (1987)(Mirrorsoft)(GB).rom");
        Chosen(files).Should().Equal(forced);
    }

    [Fact]
    public async Task ForcedVersion_ShouldChangeTheUnknownFilesProposed()
    {
        // Better than the Japanese version, and another version of the European one
        var config = Config(WriteDiscDat("Alpha (Europe)", "Alpha (Japan)", "Bravo (Japan)", "Bravo (Europe)", "Charlie (USA)"));

        var (simulation, files) = await ForceAsync(config, ["Alpha (Japan).7z", "Bravo (Europe).7z"],
            "Alpha (Europe).7z", "Alpha (Japan).7z", "Alpha (Europe) (v1.1).7z",
            "Bravo (Japan).7z", "Bravo (Europe).7z", "Bravo (USA) (Reprint).7z", "Charlie (USA).7z");

        simulation.Selection.UnknownReleases.Select(u => u.IsProposed).Should().Equal(false, true);
        files.UnknownReleases.Select(u => u.IsProposed).Should().Equal(false, false);
        files.UnknownReleases[0].Reason!.Key.Should().Be("reason.1g1r_discarded");
    }

    [Fact]
    public async Task UnknownFilesOfTheGame_ShouldStayNonConforming_OnceItIsSelectedAgain()
    {
        var config = Config(WriteDiscDat("Alpha (Europe)", "Alpha (Japan)"), c => c.Filters.NoIntroExcludeDevVersions = true);

        var (simulation, _) = await ForceAsync(config, ["Alpha (Japan).7z"],
            "Alpha (Europe).7z", "Alpha (Japan).7z", "Alpha (USA) (Beta) (Other).7z", "Alpha (USA).cue:7");

        simulation.Items.Skip(2).Should().OnlyContain(it => it.Status == FileStatus.Unmatched);
    }

    // =========================================================================
    // Games unchecked
    // =========================================================================

    private SortSelection AllBut(TorrentSimulation simulation, params string[] keys) => SelectionFilter.Create(
        simulation.Items, simulation.Items.Where(it => SelectionFilter.IsWritten(it) && !keys.Contains($"{it.DatName}: {it.DatGameName}")), _services.FilterService);

    [Fact]
    public async Task GameUnchecked_ShouldNotBeDownloaded_NorTakenForMissing()
    {
        var config = Config(WriteGameBoyDat("Alpha (USA)", "Alpha (Europe)", "Bravo (USA)", "Charlie (USA)"));
        var simulation = await SimulateAsync(config, "Alpha (Europe).7z", "Bravo (USA).7z", "Zulu (USA).7z");

        var files = _services.Processor.ChooseTorrentFiles(simulation, config, AllBut(simulation, $"{GameBoy}: Alpha (Europe)"));

        Chosen(files).Should().Equal("Bravo (USA).7z");
        files.Files[0].Should().Match<TorrentFileChoice>(f =>
            f.Status == TorrentFileStatus.Excluded && f.Reason!.Key == "reason.torrent_not_wanted" && f.BetterVersion == null);
        files.MissingGames.Select(g => g.Game).Should().Equal("Charlie (USA)");
        ItemOf(simulation, "Alpha (Europe).7z").Status.Should().Be(FileStatus.Valid, "the rows are only read");
        ShouldBeSame(_services.Processor.ChooseTorrentFiles(simulation, config, AllBut(simulation)), simulation.Selection);
    }

    [Fact]
    public async Task FileSeveralDatsKnow_ShouldBeDownloaded_UntilUncheckedInEachOfThem()
    {
        var config = Config(WriteLot());
        var simulation = await SimulateAsync(config, "Castle (USA).zip", "Alpha (USA).zip", "Bravo (USA).zip");

        var one = _services.Processor.ChooseTorrentFiles(simulation, config, AllBut(simulation, $"{Nes}: Castle (USA)"));
        var both = _services.Processor.ChooseTorrentFiles(simulation, config, AllBut(simulation, $"{Nes}: Castle (USA)", $"{GameBoy}: Castle (USA)"));

        one.Files[0].Should().Match<TorrentFileChoice>(f => f.Status == TorrentFileStatus.Chosen && f.Dat == GameBoy);
        Chosen(both).Should().Equal("Alpha (USA).zip", "Bravo (USA).zip");
    }

    // =========================================================================
    // What the rest of the application asks of the items
    // =========================================================================

    [Theory]
    [InlineData("Alpha (USA) (Beta)", true)] // Excluded by a filter
    [InlineData("Alpha (Japan)", false)] // Beaten by the 1G1R only, by a version that is not downloaded
    public async Task ForcedVersion_ShouldBeToldWhenTheSortOfTheFilesReceivedWouldLeaveItOut(string forced, bool isLeftOut)
    {
        var config = Config(WriteGameBoyDat("Alpha (USA)", "Alpha (USA) (Beta)", "Alpha (Japan)", "Bravo (USA)"), c => c.Filters.NoIntroExcludeDevVersions = true);
        var simulation = await SimulateAsync(config, "Alpha (USA).zip", "Alpha (USA) (Beta).zip", "Alpha (Japan).zip", "Bravo (USA).zip");
        Force(simulation, config, $"{forced}.zip");
        var rows = simulation.Items.Select(TellRow).ToList();

        var chosen = _services.Processor.ChooseTorrentFiles(simulation, config);

        string[] expected = isLeftOut ? [forced] : [];
        chosen.ForcedLeftOutBySort.Should().Equal(expected);
        chosen.WithUnknownFiles([]).ForcedLeftOutBySort.Should().Equal(expected);

        // Told or not, the version forced is kept for the sort: the source may hold another one
        chosen.ForcedVersions.Should().Equal(new TorrentForcedVersion(GameBoy, forced, KeyOf(simulation, forced)));
        chosen.WithUnknownFiles([]).ForcedVersions.Should().Equal(chosen.ForcedVersions);
        chosen.WithUnknownFiles([]).ChosenGameKeys.Should().BeEquivalentTo([KeyOf(simulation, forced), KeyOf(simulation, "Bravo (USA)")]);
        chosen.DescribeSummary(OneGameOneRomState.Active).Any(m => m.Key == "torrent.summary_forced_left_out").Should().Be(isLeftOut);
        simulation.Items.Select(TellRow).Should().Equal(rows, "the rows are read, not selected again");

        // The same as a sort of the files received, without the choice
        var received = await SimulateAsync(config.WithoutManualChoices(), Chosen(chosen));
        Kept(received).Any(name => name.EndsWith(forced, StringComparison.Ordinal)).Should().Be(!isLeftOut);

        // Neither is told once the game is not downloaded
        var others = simulation.Items.Where(it => it.DatGameName == "Bravo (USA)").ToList();
        var bravo = _services.Processor.ChooseTorrentFiles(simulation, config, SelectionFilter.Create(simulation.Items, others, _services.FilterService));
        bravo.ForcedLeftOutBySort.Should().BeEmpty();
        bravo.ForcedVersions.Should().BeEmpty();
        bravo.ChosenGameKeys.Should().Equal(KeyOf(simulation, "Bravo (USA)"));
    }

    [Fact]
    public void Summary_ShouldNameTheFirstForcedVersionsOnly()
    {
        var result = new TorrentSelectionResult(Torrent("a.zip"), [], [], []) { ForcedLeftOutBySort = ["A", "B", "C", "D", "E", "F", "G"] };

        var line = result.DescribeSummary(OneGameOneRomState.Active).Single(m => m.Key == "torrent.summary_forced_left_out");

        _services.I18n.Format(line).Should().Contain(": 7 (A, B, C, D, E et 2 de plus).");
    }

    [Theory]
    [InlineData(TorrentListFormat.Aria2)]
    [InlineData(TorrentListFormat.Paths)]
    public async Task ChoiceOfTheTable_ShouldBeWrittenAsTheOneOfTheCommandLine(TorrentListFormat format)
    {
        var config = Config(WriteGameBoyDat("Alpha (USA)", "Alpha (Europe)", "Bravo (USA)"));
        var torrent = Torrent("Alpha (USA).zip", "Alpha (Europe).zip", "Bravo (USA).zip", "Other.zip");
        TorrentSelectionOutput Output(string name) =>
            new(_tmp.GetFilePath("set.torrent"), _tmp.GetFilePath(name + ".txt"), format, _tmp.GetFilePath(name + ".csv"));
        await _services.Processor.SelectTorrentFilesAsync(config, torrent, Output("expected"));
        var simulation = await SimulateAsync(config, torrent);

        await _services.Processor.WriteTorrentSelectionAsync(_services.Processor.ChooseTorrentFiles(simulation, config), Output("table"), simulation.DatCatalog);

        foreach (var extension in new[] { ".txt", ".csv" })
        {
            (await File.ReadAllTextAsync(_tmp.GetFilePath("table" + extension)))
                .Should().Be(await File.ReadAllTextAsync(_tmp.GetFilePath("expected" + extension))).And.NotBeEmpty();
        }

        // Nothing chosen, nothing written; and neither the DAT, the torrent nor the report is replaced by the list
        var none = _services.Processor.ChooseTorrentFiles(simulation, config, SelectionFilter.Create(simulation.Items, [], _services.FilterService));
        await _services.Processor.WriteTorrentSelectionAsync(none, Output("none"), simulation.DatCatalog);
        File.Exists(_tmp.GetFilePath("none.txt")).Should().BeFalse();
        foreach (var output in new[]
        {
            Output("expected") with { ListPath = _tmp.GetFilePath("set.torrent") },
            Output("expected") with { ListPath = _tmp.GetFilePath("expected.csv") },
            Output("expected") with { ListPath = config.DatFile! }
        })
        {
            var write = () => _services.Processor.WriteTorrentSelectionAsync(simulation.Selection, output, simulation.DatCatalog);
            await write.Should().ThrowAsync<InvalidOperationException>();
        }
    }

    [Theory]
    [InlineData("Alpha (USA).cue", "Alpha (USA).sbi", "Alpha (USA) (Track 1).bin", "Alpha (USA).cue")]
    [InlineData("Alpha (USA).zip", "Alpha (USA).sbi", "Alpha (USA).zip")]
    [InlineData("disk1.bin", "disk1.bin", "disk2.bin")]
    [InlineData("alone.SBI", "alone.SBI")]
    public void MainFile_ShouldBeTheDescriptor_OrTheFirstFileOfTheGame(string expected, params string[] files)
    {
        var release = new TorrentRelease("key", Torrent(files).Files);

        release.MainFile.Path.Should().Equal(expected);
        release.OtherFiles.Select(f => f.Path[^1]).Should().Equal(files.Where(f => f != expected));
    }

    [Fact]
    public async Task Report_ShouldBeTheOneOfTheChoiceOfTheFiles()
    {
        var config = Config(WriteGameBoyDat("Alpha (USA)", "Alpha (Europe)", "Bravo (USA)", "Charlie (USA)"));
        var torrent = Torrent("Alpha (USA).zip", "Alpha (Europe).zip", "Bravo (USA).zip", "Other.zip");
        var expected = _tmp.GetFilePath("expected.csv");
        await _services.Processor.SelectTorrentFilesAsync(
            config, torrent, new TorrentSelectionOutput(_tmp.GetFilePath("set.torrent"), _tmp.GetFilePath("list.txt"), TorrentListFormat.Paths, expected));
        var simulation = await SimulateAsync(config, torrent);
        var report = _tmp.GetFilePath("report.csv");

        await _services.Processor.ExportTorrentReportAsync(simulation.Selection, _tmp.GetFilePath("set.torrent"), report, simulation.DatCatalog);

        (await File.ReadAllTextAsync(report)).Should().Be(await File.ReadAllTextAsync(expected)).And.NotBeEmpty();
    }

    [Fact]
    public async Task Report_ShouldNeverReplaceTheTorrentNorTheDat()
    {
        var dat = WriteGameBoyDat("Alpha (USA)");
        var before = await File.ReadAllTextAsync(dat);
        var torrentPath = _tmp.WriteText("set.torrent", "torrent");
        var simulation = await SimulateAsync(Config(dat), "Alpha (USA).zip");

        foreach (var path in new[] { torrentPath, dat })
        {
            var export = () => _services.Processor.ExportTorrentReportAsync(simulation.Selection, torrentPath, path, simulation.DatCatalog);
            await export.Should().ThrowAsync<InvalidOperationException>();
        }

        (await File.ReadAllTextAsync(torrentPath)).Should().Be("torrent");
        (await File.ReadAllTextAsync(dat)).Should().Be(before);
    }

    [Fact]
    public async Task StatisticsOfItemsOfTheDisk_ShouldNotChange_NextToThoseOfATorrent()
    {
        var simulation = await SimulateAsync(Config(WriteGameBoyDat("Alpha (USA)")), "Alpha (USA).7z:10");
        var onDisk = new ProcessItem { SourcePath = "Bravo.gb", FileSize = 5, Status = FileStatus.Unmatched, Parsed = simulation.Items[0].Parsed };

        var stats = _services.Processor.RecomputeStats([.. simulation.Items, onDisk], new ProcessStats());

        (stats.TotalBytes, stats.ValidBytes, stats.UnmatchedBytes, stats.NotIsolatedCount).Should().Be((15, 10, 5, 0));
        SelectionFilter.IsWritten(onDisk).Should().BeTrue();
        SortSelection.GetItemKey(onDisk).Should().Be("Bravo.gb");
    }

    [Fact]
    public async Task MameDat_ShouldBeRefused()
    {
        var dat = _tmp.WriteText("mame.xml", """
            <?xml version="1.0"?>
            <datafile>
            	<header><name>MAME</name></header>
            	<machine name="alpha"><description>Alpha</description><rom name="a" size="1" crc="00000001"/><driver status="good"/></machine>
            </datafile>
            """);

        await FluentActions.Awaiting(() => _services.Processor.SimulateTorrentAsync(Config(dat), Torrent("alpha.zip"))).Should().ThrowAsync<TorrentCatalogException>();
    }

    // =========================================================================
    // Measures, by hand only
    // =========================================================================

    /// <summary>
    /// A torrent of every ROM of the DATs of <c>ROMSIEVE_PERF_DATS</c>, and those of the folder <c>ROMSIEVE_PERF_TORRENTS</c>,
    /// only read: what the simulation costs next to the choice of the files, whose results are compared.
    /// </summary>
    [PerformanceFact]
    [Trait("Category", "Performance")]
    public async Task Simulation_ShouldBeMeasured_NextToTheChoiceOfTheFiles()
    {
        var dats = Environment.GetEnvironmentVariable(PerformanceFactAttribute.FolderVariable)!;
        var config = Config(dats, ForMiSTer);
        var torrents = new List<TorrentFileList>();
        if (Environment.GetEnvironmentVariable("ROMSIEVE_PERF_TORRENTS") is { } folder && Directory.Exists(folder))
        {
            var reader = new TorrentReader();
            torrents.AddRange(Directory.EnumerateFiles(folder, "*.torrent").Order(StringComparer.Ordinal).Select(path => reader.Read(path)));
        }
        else
        {
            var catalog = await _services.Processor.SelectFromCatalogAsync(config);
            torrents.Add(Torrent([.. catalog.Items.Select(it => $"{it.DatName}/{it.DatGameName}.zip:{it.FileSize}")]));
        }

        foreach (var torrent in torrents)
        {
            var watch = Stopwatch.StartNew();
            var selection = await _services.Processor.SelectTorrentFilesAsync(config, torrent);
            var choice = watch.Elapsed;
            var before = GC.GetTotalMemory(forceFullCollection: true);
            watch.Restart();
            var simulation = await _services.Processor.SimulateTorrentAsync(config, torrent);
            var time = watch.Elapsed;
            var memory = GC.GetTotalMemory(forceFullCollection: true) - before;
            output.WriteLine($"{torrent.Name}: {selection.Files.Count} files, {simulation.Items.Count} rows, {selection.ChosenCount} chosen; choice {choice.TotalSeconds:F1} s, simulation {time.TotalSeconds:F1} s, {memory / 1024.0 / 1024.0:F0} MB kept");
            Check(simulation, selection);

            // Some versions forced one by one in the rows, then all at once in the whole selection
            var choices = Config(dats, ForMiSTer);
            var games = simulation.Items.Where(it => it.Parsed.IsConform).ToLookup(it => _services.FilterService.SerializeCanonicalGameKey(it.Parsed));
            var forced = games
                .Select(game => (Item: game.FirstOrDefault(it => it.Status == FileStatus.Excluded && it.DatGameName is not null), game.Key))
                .Where(it => it.Item is not null)
                .ToList();
            forced = [.. forced.Where((_, index) => index % Math.Max(1, forced.Count / 60) == 0)];
            watch.Restart();
            foreach (var (item, key) in forced)
            {
                choices.Filters.Manual1G1RWinners[key] = item!.DisplayName;
                _services.Processor.RecalculateGameItems(games[key].ToList(), choices, simulation.DatCatalog, simulation.Items);
            }

            var recalculation = watch.Elapsed;
            watch.Restart();
            var chosen = _services.Processor.ChooseTorrentFiles(simulation, choices);
            output.WriteLine($"  {forced.Count} versions forced in {recalculation.TotalSeconds:F1} s, files chosen in {watch.Elapsed.TotalSeconds:F1} s");
            ShouldBeSame(chosen, await _services.Processor.SelectTorrentFilesAsync(choices, torrent));
        }
    }
}
