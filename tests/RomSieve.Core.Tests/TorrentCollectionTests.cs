using System.IO.Hashing;
using System.Text;
using FluentAssertions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.Core.Tests;

/// <summary>
/// A torrent compared with a collection: the releases are selected among those of both, and only what the collection lacks
/// is downloaded. The collection is made of real files; so is the torrent when a real sort of both tells what is expected.
/// </summary>
public sealed class TorrentCollectionTests : IDisposable
{
    private const string GameBoy = "Nintendo - Game Boy";
    private const string PlayStation = "Sony - PlayStation";
    private const string Usa = "Racer (USA)";
    private const string Europe = "Racer (Europe)";
    private const string Japan = "Racer (Japan)";

    private readonly TempDirectoryFixture _tmp = new();
    private readonly CoreTestServices _services = new();
    private readonly List<LogMessage> _logs = [];

    public void Dispose() => _tmp.Dispose();

    // The content of every file is its name
    private static byte[] Bytes(string name) => Encoding.ASCII.GetBytes(name);

    private static string Rom(string name) => $"""<rom name="{name}" size="{Bytes(name).Length}" crc="{Crc32.HashToUInt32(Bytes(name)):x8}"/>""";

    private static (string Game, string[] Roms) Cartridge(string name) => (name, [name + ".gb"]);

    // Two tracks without a descriptor: two files of one game
    private static (string Game, string[] Roms) Disc(string name) => (name, [name + " (Track 1).bin", name + " (Track 2).bin"]);

    private string WriteDat(string path, string name, string homepage, params (string Game, string[] Roms)[] games) =>
        _tmp.WriteText(path, $"""
            <?xml version="1.0"?>
            <datafile>
            	<header><name>{name}</name><description>{name}</description><version>1</version><homepage>{homepage}</homepage></header>
            {string.Concat(games.Select(g => $"	<game name=\"{g.Game}\"><description>{g.Game}</description>{string.Concat(g.Roms.Select(Rom))}</game>\n"))}
            </datafile>
            """);

    private string WriteGameBoyDat(params string[] games) => WriteDat("gb.xml", GameBoy, "No-Intro", [.. games.Select(Cartridge)]);

    private string WriteDiscDat(params string[] games) => WriteDat("psx.xml", PlayStation, "redump.org", [.. games.Select(Disc)]);

    private void Own(params string[] files)
    {
        Directory.CreateDirectory(_tmp.GetFilePath(Path.Combine("all", "owned")));
        foreach (var file in files)
        {
            _tmp.WriteBytes(Path.Combine("all", "owned", file), Bytes(file));
        }
    }

    private static SortConfig Config(string dat, Action<SortConfig>? configure = null)
    {
        var config = new SortConfig
        {
            SourceDir = string.Empty,
            DestinationDir = string.Empty,
            DatFile = dat,
            DatRecursive = true,
            Filters = new FilterConfig { OneGameOneRom = true, PriorityLanguages = ["en"], PriorityCountries = ["US", "EU", "JP"] }
        };
        configure?.Invoke(config);
        return config;
    }

    private static void TakeBetterVersions(SortConfig config) => config.DownloadBetterVersions = true;

    // A torrent of these files, each of the size of its content; "path:size" gives another one
    private static TorrentFileList Torrent(params string[] files)
    {
        var list = files.Select((text, index) =>
        {
            var parts = text.Split(':');
            var path = parts[0].Split('/');
            return new TorrentFile(index + 1, path, parts.Length > 1 ? long.Parse(parts[1]) : Bytes(path[^1]).Length, false, true);
        }).ToList();
        return new TorrentFileList("Some Set", false, list, list.Sum(f => f.Size), string.Empty);
    }

    private Task<OwnedCollection> ReadAsync(SortConfig config) =>
        _services.Processor.ReadCollectionAsync(config, [_tmp.GetFilePath(Path.Combine("all", "owned"))]);

    /// <summary>
    /// Simulates a torrent compared with the collection, and checks that the choice of the files alone gives the same files,
    /// and that the rows, the files and the volumes agree.
    /// </summary>
    private async Task<TorrentSimulation> CompareAsync(SortConfig config, params string[] files)
    {
        var collection = await ReadAsync(config);
        var simulation = await _services.Processor.SimulateTorrentAsync(
            config, Torrent(files), logProgress: new ListProgress(_logs), collection: collection);
        var selection = await _services.Processor.SelectTorrentFilesAsync(config, Torrent(files), collection: collection);
        Tell(simulation.Selection).Should().Equal(Tell(selection));

        simulation.Items.Should().NotContain(it => it.Torrent == null && it.Owned == null);
        simulation.Items.Select(SortSelection.GetItemKey).Should().OnlyHaveUniqueItems();
        SortedSet<int> NumbersOf(FileStatus status) => [.. simulation.Items.Where(it => it.Status == status && it.Torrent != null).SelectMany(it => it.Torrent!.Files).Select(f => f.Number)];
        var chosen = selection.Files.Where(f => f.Status == TorrentFileStatus.Chosen).Select(f => f.File.Number).ToHashSet();
        NumbersOf(FileStatus.Valid).Should().BeEquivalentTo(chosen);
        simulation.Items.Should().NotContain(it => it.Torrent == null && it.Status == FileStatus.Valid, "a version the torrent lacks is not downloaded");
        simulation.Stats.ValidBytes.Should().Be(selection.ChosenSize);
        simulation.Stats.TotalBytes.Should().Be(simulation.Torrent.TotalSize, "the versions of the collection are not of the torrent");
        return simulation;
    }

    private sealed class ListProgress(List<LogMessage> logs) : IProgress<LogMessage>
    {
        public void Report(LogMessage value) => logs.Add(value);
    }

    private static List<string> Tell(TorrentSelectionResult result) =>
    [
        .. result.Files.Select(f => $"{f.File.FullPath}: {f.Status} {f.Dat} {f.Game} {Describe(f.Reason)} better:{f.BetterVersion} owned:{f.OwnedVersion} completes:{f.CompletesOwned} {f.IsKeptByName}"),
        .. result.MissingGames.Select(g => $"missing: {g.Dat} {g.Game}"),
        .. result.UnknownReleases.Select(u => $"unknown: {u.Name} {u.IsProposed} {Describe(u.Reason)}")
    ];

    private static string TellRow(ProcessItem it) =>
        $"{it.Torrent?.Key} {it.DatGameName} {it.Status} {it.ReleaseStatus} {it.Is1G1RWinner} {it.WinnerReference} {it.EliminatedBy} {Describe(it.StatusReason)} than:{it.BetterThanOwned} completes:{it.CompletesOwned}";

    private static string Describe(LocalizedMessage? message) =>
        message is null ? "-" : $"{message.Key}({string.Join(", ", message.Args.Select(a => $"{a.Key}={(a.Value is LocalizedMessage nested ? Describe(nested) : a.Value)}"))})";

    private static string[] Chosen(TorrentSelectionResult result) =>
        [.. result.Files.Where(f => f.Status == TorrentFileStatus.Chosen).Select(f => f.File.FullPath)];

    private static string[] Chosen(TorrentSimulation simulation) => Chosen(simulation.Selection);

    private static ProcessItem ItemOf(TorrentSimulation simulation, string game) => simulation.Items.Single(it => it.DatGameName == game);

    private static TorrentFileChoice FileOf(TorrentSimulation simulation, string path) => simulation.Selection.Files.Single(f => f.File.FullPath == path);

    private static (FileStatus Status, string? Reason) StateOf(TorrentSimulation simulation, string game) =>
        ItemOf(simulation, game) is var item ? (item.Status, item.StatusReason?.Key) : default;

    private static string[] SummaryOf(TorrentSimulation simulation) =>
        [.. simulation.Selection.DescribeSummary(OneGameOneRomState.Active).Select(line => line.Key)];

    // As the table does: the choice is kept, then the game is selected again among the rows
    private void Force(TorrentSimulation simulation, SortConfig config, string game)
    {
        var item = ItemOf(simulation, game);
        var key = _services.FilterService.SerializeCanonicalGameKey(item.Parsed);
        config.Filters.Manual1G1RWinners[key] = item.DisplayName;
        _services.Processor.RecalculateGameItems(
            simulation.Items.Where(it => it.Parsed.IsConform && _services.FilterService.SerializeCanonicalGameKey(it.Parsed) == key).ToList(),
            config, simulation.DatCatalog, simulation.Items);
    }

    // =========================================================================
    // The rule
    // =========================================================================

    [Fact]
    public async Task GameNotOwned_ShouldBeDownloaded_AsWithoutACollection()
    {
        var dat = WriteGameBoyDat(Usa, Europe, "Other (USA)");
        Own("Other (USA).gb");

        var simulation = await CompareAsync(Config(dat), Usa + ".gb", Europe + ".gb");

        Chosen(simulation).Should().Equal(Usa + ".gb");
        simulation.Items.Select(it => it.DatGameName).Should().Equal([Usa, Europe], "a game the torrent does not hold is not shown");
        FileOf(simulation, Usa + ".gb").OwnedVersion.Should().BeNull();
        SummaryOf(simulation).Should().NotContain(key => key.Contains("owned"));
    }

    [Fact]
    public async Task OwnedVersionLeftOutByTheFilters_ShouldNotCount()
    {
        var dat = WriteGameBoyDat(Usa, "Racer (Europe) (Beta)");
        Own("Racer (Europe) (Beta).gb");

        var simulation = await CompareAsync(Config(dat, c => c.Filters.NoIntroExcludeDevVersions = true), Usa + ".gb");

        Chosen(simulation).Should().Equal(Usa + ".gb");
        ItemOf(simulation, "Racer (Europe) (Beta)").Status.Should().Be(FileStatus.Excluded);
    }

    [Fact]
    public async Task OwnedWinner_ShouldNotBeDownloaded()
    {
        var dat = WriteGameBoyDat(Usa, Europe);
        Own(Usa + ".gb");

        var simulation = await CompareAsync(Config(dat, TakeBetterVersions), Usa + ".gb", Europe + ".gb");

        Chosen(simulation).Should().BeEmpty();
        StateOf(simulation, Usa).Should().Be((FileStatus.Duplicate, "reason.owned"));
        ItemOf(simulation, Usa).Is1G1RWinner.Should().BeTrue();
        FileOf(simulation, Usa + ".gb").Should().Match<TorrentFileChoice>(f => f.Status == TorrentFileStatus.Owned && f.OwnedVersion == Usa + ".gb");
        FileOf(simulation, Europe + ".gb").Status.Should().Be(TorrentFileStatus.Excluded);
        simulation.Selection.OwnedCount.Should().Be(1);
        SummaryOf(simulation).Should().Contain("torrent.summary_owned").And.NotContain("torrent.summary_sort_with_collection");
        _logs.Should().Contain(l => l.Message.Key == "log.torrent_nothing_lacking").And.NotContain(l => l.Message.Key == "log.torrent_nothing_chosen");
    }

    [Fact]
    public async Task OwnedWinnerAbsentFromTheTorrent_ShouldLeaveOutTheOtherVersions_AndBeShownAfterThem()
    {
        var dat = WriteGameBoyDat(Usa, Europe, Japan, "Other (USA)");
        Own(Usa + ".gb");

        var simulation = await CompareAsync(Config(dat), Japan + ".gb", Europe + ".gb", "Other (USA).gb");

        Chosen(simulation).Should().Equal("Other (USA).gb");
        simulation.Items.Select(it => it.DatGameName).Should().Equal(Japan, Usa, Europe, "Other (USA)");
        var owned = ItemOf(simulation, Usa);
        (owned.Status, owned.StatusReason?.Key, owned.Torrent).Should().Be((FileStatus.Duplicate, "reason.owned_only", null));
        owned.Owned!.Path.Should().Be(_tmp.GetFilePath(Path.Combine("all", "owned", Usa + ".gb")));
        ItemOf(simulation, Europe).WinnerReference.Should().Be(Usa + ".gb");
        simulation.Selection.MissingGames.Should().BeEmpty("the collection has it");
    }

    [Fact]
    public async Task BetterVersion_ShouldOnlyBeDownloaded_WithTheOption()
    {
        var dat = WriteGameBoyDat(Usa, Europe);
        Own(Europe + ".gb");

        var kept = await CompareAsync(Config(dat), Usa + ".gb", Europe + ".gb");
        var replaced = await CompareAsync(Config(dat, TakeBetterVersions), Usa + ".gb", Europe + ".gb");

        Chosen(kept).Should().BeEmpty();
        StateOf(kept, Usa).Should().Be((FileStatus.Excluded, "reason.owned_better_why"));
        ItemOf(kept, Usa).BetterThanOwned.Should().Be(Europe + ".gb");
        StateOf(kept, Europe).Should().Be((FileStatus.Duplicate, "reason.owned"));
        kept.Selection.BetterThanOwned.Should().Equal(Usa);
        SummaryOf(kept).Should().Contain("torrent.summary_better_than_owned").And.NotContain("torrent.summary_sort_with_collection");

        Chosen(replaced).Should().Equal(Usa + ".gb");
        StateOf(replaced, Usa).Should().Be((FileStatus.Valid, "reason.owned_replaced_why"));
        StateOf(replaced, Europe).Status.Should().Be(FileStatus.Excluded);
        FileOf(replaced, Usa + ".gb").OwnedVersion.Should().Be(Europe + ".gb");
        replaced.Selection.ReplacingOwned.Should().Equal(Usa);
        SummaryOf(replaced).Should().Contain(["torrent.summary_replacing_owned", "torrent.summary_sort_with_collection"]);
    }

    [Fact]
    public async Task AnotherVersion_ShouldBeDownloaded_WhenSeveralAreKept()
    {
        var dat = WriteGameBoyDat(Usa, Europe);
        Own(Europe + ".gb");

        var simulation = await CompareAsync(Config(dat, c => c.Filters.OneGameOneRom = false), Usa + ".gb", Europe + ".gb");

        Chosen(simulation).Should().Equal(Usa + ".gb");
        ItemOf(simulation, Usa).BetterThanOwned.Should().BeNull();
        StateOf(simulation, Europe).Should().Be((FileStatus.Duplicate, "reason.owned"));
    }

    [Fact]
    public async Task IncompleteDisc_ShouldBeDownloadedWhole()
    {
        var dat = WriteDiscDat(Usa, Europe);
        Own(Usa + " (Track 1).bin");

        var simulation = await CompareAsync(Config(dat), Usa + " (Track 1).bin", Usa + " (Track 2).bin");

        Chosen(simulation).Should().Equal(Usa + " (Track 1).bin", Usa + " (Track 2).bin");
    }

    [Fact]
    public async Task IncompleteDisc_ShouldNotCount_WhenTheTorrentOnlyHasAnotherVersion()
    {
        var dat = WriteDiscDat(Usa, Europe);
        Own(Usa + " (Track 1).bin");

        var simulation = await CompareAsync(Config(dat), Europe + " (Track 1).bin", Europe + " (Track 2).bin");

        Chosen(simulation).Should().HaveCount(2);
        simulation.Items.Select(it => it.DatGameName).Distinct().Should().Equal(Europe);
    }

    [Fact]
    public async Task IncompleteDisc_ShouldNotBeDownloadedAgain_WhenTheTorrentHasNoMoreOfIt()
    {
        var dat = WriteDiscDat(Usa);
        Own(Usa + " (Track 1).bin");

        var simulation = await CompareAsync(Config(dat), Usa + " (Track 1).bin");

        Chosen(simulation).Should().BeEmpty();
        simulation.Items.Where(it => it.Status == FileStatus.Duplicate).Should().OnlyContain(it => it.StatusReason!.Key == "reason.owned_as_incomplete");
    }

    [Fact]
    public async Task HalvesOfADisc_ShouldNeverBeAddedUp()
    {
        var dat = WriteDiscDat(Usa, Europe);
        Own(Usa + " (Track 1).bin");
        void CompleteOnly(SortConfig config) => config.Filters.NoIntroCompleteMultimediaSetsOnly = true;

        var simulation = await CompareAsync(Config(dat, CompleteOnly), Usa + " (Track 2).bin", Europe + " (Track 1).bin", Europe + " (Track 2).bin");

        Chosen(simulation).Should().Equal(Europe + " (Track 1).bin", Europe + " (Track 2).bin");
    }

    // =========================================================================
    // Sets of several disks
    // =========================================================================

    [Fact]
    public async Task SetLackingADisk_ShouldOnlyDownloadThatDisk()
    {
        var dat = WriteGameBoyDat("Saga (USA) (Disc 1)", "Saga (USA) (Disc 2)", "Saga (Europe) (Disc 1)", "Saga (Europe) (Disc 2)");
        Own("Saga (USA) (Disc 1).gb");

        var simulation = await CompareAsync(
            Config(dat), "Saga (USA) (Disc 1).gb", "Saga (USA) (Disc 2).gb", "Saga (Europe) (Disc 1).gb", "Saga (Europe) (Disc 2).gb");

        Chosen(simulation).Should().Equal("Saga (USA) (Disc 2).gb");
        simulation.Selection.CompletingOwned.Should().Equal("Saga (USA) (Disc 2)");
        SummaryOf(simulation).Should().Contain(["torrent.summary_completing_owned", "torrent.summary_sort_with_collection"]);
    }

    // An order of the criteria that prefers an incomplete set of a better country to a whole one
    private static void PreferCountryToCompleteness(SortConfig config)
    {
        static List<TiebreakCriterion> CountryFirst(NamingConvention convention) =>
            [TiebreakCriterion.CountryRank, .. TiebreakOrder.Default(convention).Where(c => c != TiebreakCriterion.CountryRank)];
        config.Filters.NoIntroTiebreakOrder = CountryFirst(NamingConvention.NoIntro);
        config.Filters.RedumpTiebreakOrder = CountryFirst(NamingConvention.Redump);
        config.Filters.TosecTiebreakOrder = CountryFirst(NamingConvention.Tosec);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SetLackingADiskTheTorrentLacksToo_ShouldNotLeaveOutAWholeVersion(bool prefersCountry)
    {
        var dat = WriteGameBoyDat("Saga (USA) (Disc 1)", "Saga (USA) (Disc 2)", "Saga (Europe) (Disc 1)", "Saga (Europe) (Disc 2)");
        Own("Saga (USA) (Disc 1).gb");

        var simulation = await CompareAsync(
            Config(dat, c => { if (prefersCountry) { PreferCountryToCompleteness(c); } }), "Saga (Europe) (Disc 1).gb", "Saga (Europe) (Disc 2).gb");

        Chosen(simulation).Should().Equal("Saga (Europe) (Disc 1).gb", "Saga (Europe) (Disc 2).gb");
        ItemOf(simulation, "Saga (USA) (Disc 1)").Status.Should().Be(FileStatus.Excluded);
        simulation.Selection.NeedsASortWithTheCollection.Should().BeFalse();
    }

    [Fact]
    public async Task IncompleteSetBesideAWholeVersion_ShouldNotBeCompleted_WithoutTheOption()
    {
        // The set of the USA is better once completed, but the user has the European one whole
        string[] games = ["Saga (USA) (Disc 1)", "Saga (USA) (Disc 2)", "Saga (Europe) (Disc 1)", "Saga (Europe) (Disc 2)"];
        var dat = WriteGameBoyDat(games);
        Own("Saga (USA) (Disc 1).gb", "Saga (Europe) (Disc 1).gb", "Saga (Europe) (Disc 2).gb");

        var kept = await CompareAsync(Config(dat), "Saga (USA) (Disc 2).gb");
        var completed = await CompareAsync(Config(dat, TakeBetterVersions), "Saga (USA) (Disc 2).gb");

        Chosen(kept).Should().BeEmpty();
        kept.Items.Where(it => it.Status == FileStatus.Duplicate).Select(it => it.DatGameName)
            .Should().Contain(["Saga (Europe) (Disc 1)", "Saga (Europe) (Disc 2)"]);
        Chosen(completed).Should().Equal("Saga (USA) (Disc 2).gb");
        FileOf(completed, "Saga (USA) (Disc 2).gb").Should().Match<TorrentFileChoice>(f => f.CompletesOwned && f.OwnedVersion == "Saga (Europe) (Disc 1).gb");
    }

    // =========================================================================
    // Forced versions
    // =========================================================================

    [Fact]
    public async Task ForcedVersion_ShouldBeDownloaded_ThoughAnotherIsOwned()
    {
        var dat = WriteGameBoyDat(Usa, Europe, Japan);
        Own(Europe + ".gb");
        var config = Config(dat);
        string[] files = [Usa + ".gb", Japan + ".gb"];
        var simulation = await CompareAsync(config, files);

        Force(simulation, config, Japan);

        var chosen = _services.Processor.ChooseTorrentFiles(simulation, config);
        Chosen(chosen).Should().Equal(Japan + ".gb");
        chosen.ReplacingOwned.Should().Equal(Japan);
        chosen.ForcedVersions.Select(v => v.Game).Should().Equal(Japan);
        await ShouldBeAsSimulatedAgain(simulation, chosen, config, files);

        Force(simulation, config, Europe);

        chosen = _services.Processor.ChooseTorrentFiles(simulation, config);
        Chosen(chosen).Should().BeEmpty("the version forced is owned");
        StateOf(simulation, Europe).Should().Be((FileStatus.Duplicate, TorrentRelease.ForcedOwnedReason));
        chosen.ForcedVersions.Should().BeEmpty();
        await ShouldBeAsSimulatedAgain(simulation, chosen, config, files);
    }

    private async Task ShouldBeAsSimulatedAgain(TorrentSimulation simulation, TorrentSelectionResult chosen, SortConfig config, string[] files)
    {
        var again = await CompareAsync(config, files);
        simulation.Items.Select(TellRow).Should().Equal(again.Items.Select(TellRow));
        Tell(chosen).Should().Equal(Tell(again.Selection));
        _services.Processor.RecomputeStats(simulation.Items, simulation.Stats).Should().BeEquivalentTo(again.Stats);
    }

    // =========================================================================
    // Missing games and unknown files
    // =========================================================================

    [Fact]
    public async Task MissingGames_ShouldBeThoseOfNeither()
    {
        var dat = WriteGameBoyDat("Alpha (USA)", "Bravo (USA)", "Charlie (USA)");
        Own("Bravo (USA).gb");

        var simulation = await CompareAsync(Config(dat), "Alpha (USA).gb");

        simulation.Selection.MissingGames.Select(g => g.Game).Should().Equal("Charlie (USA)");
        SummaryOf(simulation).Should().Contain("torrent.summary_missing_from_both").And.NotContain("torrent.summary_missing");
    }

    [Fact]
    public async Task GameMissingFromBothUnderItsBestVersion_ShouldNotBeMissing_WhenAnotherVersionIsOwned()
    {
        var dat = WriteGameBoyDat(Usa, Europe, "Alpha (USA)");
        Own(Europe + ".gb");

        var simulation = await CompareAsync(Config(dat), "Alpha (USA).gb");

        simulation.Selection.MissingGames.Should().BeEmpty();
        _services.Processor.ChooseTorrentFiles(simulation, Config(dat)).MissingGames.Should().BeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnknownVersionOfAnOwnedGame_ShouldNotBeProposed(bool takesBetterVersions)
    {
        var dat = WriteGameBoyDat(Europe, "Alpha (USA)", "Bravo (USA)");
        Own(Europe + ".gb");

        var simulation = await CompareAsync(
            Config(dat, c => c.DownloadBetterVersions = takesBetterVersions), "Alpha (USA).gb", "Bravo (USA).gb", "Racer (USA) (Rev 9).gb", "Novel (USA).gb");

        simulation.Selection.UnknownTitles.Should().Be(1, "the collection has the other game");
        var releases = simulation.Selection.UnknownReleases.ToDictionary(r => r.Files[0].FullPath);
        releases["Novel (USA).gb"].IsProposed.Should().BeTrue();
        releases["Racer (USA) (Rev 9).gb"].Should().Match<TorrentUnknownRelease>(r => !r.IsProposed && r.Reason!.Key == "torrent.unknown_owned");
        Chosen(simulation.Selection.WithUnknownFiles([releases["Racer (USA) (Rev 9).gb"]])).Should().Contain("Racer (USA) (Rev 9).gb", "the user may still take it");
    }

    // =========================================================================
    // Discs known by name, refusals, report
    // =========================================================================

    [Fact]
    public async Task GameKnownByTheNameOfAChd_ShouldBeOwned()
    {
        var dat = WriteDiscDat(Usa);
        _tmp.WriteBytes(Path.Combine("all", "owned", Usa + ".chd"), ChdTestFile.Create("racer"));

        var simulation = await CompareAsync(Config(dat), Usa + ".zip:1000");

        Chosen(simulation).Should().BeEmpty();
        simulation.Items.Should().OnlyContain(it => it.StatusReason!.Key == "reason.owned_by_name");
    }

    [Fact]
    public async Task CollectionReadWithAnotherDatOrOtherOptions_ShouldBeRefused()
    {
        var dat = WriteGameBoyDat(Usa);
        Own(Usa + ".gb");
        var collection = await ReadAsync(Config(dat));

        var otherOptions = () => _services.Processor.SimulateTorrentAsync(Config(dat, c => c.VerifySha1 = true), Torrent(Usa + ".gb"), collection: collection);
        await otherOptions.Should().ThrowAsync<InvalidOperationException>();

        WriteGameBoyDat(Usa, Europe);
        var otherDat = () => _services.Processor.SelectTorrentFilesAsync(Config(dat), Torrent(Usa + ".gb"), collection: collection);
        await otherDat.Should().ThrowAsync<InvalidOperationException>().WithMessage("*relisez-la*");
    }

    [Fact]
    public async Task Report_ShouldTellTheOwnedVersions_InItsLastColumn()
    {
        var dat = WriteGameBoyDat(Usa, Europe, "Alpha (USA)", "Bravo (USA)", "Charlie (USA)");
        Own(Europe + ".gb", "Alpha (USA).gb");
        var simulation = await CompareAsync(Config(dat, TakeBetterVersions), Usa + ".gb", "Alpha (USA).gb", "Bravo (USA).gb");
        var report = _tmp.GetFilePath("report.csv");

        await _services.Processor.ExportTorrentReportAsync(simulation.Selection, _tmp.GetFilePath("some.torrent"), report);

        var rows = File.ReadAllLines(report).Select(line => line.Split(';')).ToList();
        rows.Should().OnlyContain(row => row.Length == rows[0].Length);
        rows[0][^1].Should().Be("owned_version");
        rows.Skip(1).Select(row => (row[3], row[^1])).Should().Equal(
            ("chosen", Europe + ".gb"), ("owned", "Alpha (USA).gb"), ("chosen", string.Empty), ("missing", string.Empty));
    }

    // =========================================================================
    // The DATs of a lot
    // =========================================================================

    private const string Buzz = "Buzz (1984)(Electric Software)(GB)";
    private const string Tetris = "Tetris (1987)(Mirrorsoft)(GB)";

    // Three DATs of one platform for MiSTer
    private string WriteMsxLot(params string[] games)
    {
        foreach (var (format, extension) in new[] { ("CAS", ".cas"), ("DSK", ".dsk"), ("ROM", ".rom") })
        {
            WriteDat(Path.Combine("dats", extension[1..] + ".dat"), $"MSX MSX - Games - [{format}]", "TOSEC", [.. games.Select(g => (g, new[] { g + extension }))]);
        }

        return _tmp.GetFilePath("dats");
    }

    private static void ForMiSTer(SortConfig config)
    {
        config.Frontend = FrontendTarget.MiSTer;
        config.OneGameOneRomPerPlatform = true;
        config.Filters.PreferredMediaType = MediaPreference.Cartridge;
    }

    [Fact]
    public async Task GameOwnedWithAnotherDatOfItsPlatform_ShouldOnlyBeDownloaded_WhenItsDatsDoNotShareTheirGames()
    {
        var dats = WriteMsxLot(Tetris, Buzz);
        Own(Tetris + ".rom");
        string[] files = [Tetris + ".cas", Buzz + ".cas"];

        var apart = await CompareAsync(Config(dats), files);
        var shared = await CompareAsync(Config(dats, ForMiSTer), files);

        Chosen(apart).Should().Equal(files);
        Chosen(shared).Should().Equal(Buzz + ".cas");
        shared.Items.Where(it => it.Torrent is null).Select(it => (it.DatGameName, it.Status)).Should().Equal((Tetris, FileStatus.Duplicate));
    }

    [Fact]
    public async Task BetterDatOfAPlatform_ShouldOnlyBeDownloaded_WithTheOption()
    {
        var dats = WriteMsxLot(Tetris);
        Own(Tetris + ".cas");
        string[] files = [Tetris + ".rom"];

        Chosen(await CompareAsync(Config(dats, ForMiSTer), files)).Should().BeEmpty();
        Chosen(await CompareAsync(Config(dats, c => { ForMiSTer(c); TakeBetterVersions(c); }), files)).Should().Equal(files);
    }

    [Fact]
    public async Task FileOfNoSingleDat_ShouldNotBeDownloaded_WhenItsGameIsOwnedWithOneOfThem()
    {
        // The two DATs know the name and the size: only the content of the collection tells which one it has
        WriteDat(Path.Combine("dats", "a.xml"), GameBoy, "No-Intro", Cartridge(Usa));
        WriteDat(Path.Combine("dats", "b.xml"), "Nintendo - Game Boy (Private)", "No-Intro", (Usa, [Usa + ".gb"]));
        _tmp.WriteText(Path.Combine("dats", "b.xml"), File.ReadAllText(_tmp.GetFilePath(Path.Combine("dats", "b.xml")))
            .Replace($"{Crc32.HashToUInt32(Bytes(Usa + ".gb")):x8}", "0badf00d", StringComparison.Ordinal));
        Own(Usa + ".gb");

        var simulation = await CompareAsync(Config(_tmp.GetFilePath("dats")), Usa + ".gb");

        FileOf(simulation, Usa + ".gb").IsAmbiguous.Should().BeTrue();
        Chosen(simulation).Should().BeEmpty();
    }

    // =========================================================================
    // What is true of any collection and any torrent
    // =========================================================================

    private static readonly string[] CartridgePool =
    [
        .. from title in new[] { "Alpha", "Bravo", "Racer" }
           from tags in new[] { "(USA)", "(Europe)", "(Japan)", "(USA) (Rev 1)", "(Europe) (En,Fr) (Rev 2)", "(USA) (Beta)" }
           select $"{title} {tags}",
        .. from tags in new[] { "(USA)", "(Europe)", "(Japan)" }
           from disc in new[] { 1, 2, 3 }
           select $"Saga {tags} (Disc {disc})"
    ];

    // Two games of one title that nothing but their year and their publisher tells apart, and disks some of which are shared
    private static readonly string[] TosecPool =
    [
        .. from work in new[] { "Storm (1984)(Alpha Soft)", "Storm (1992)(Beta Games)", "Racer (1987)(Mirrorsoft)" }
           from tags in new[] { "(US)", "(GB)", "(JP)(en)", "(GB)[a]", "(US)[cr Someone]" }
           select work + tags,
        .. from tags in new[] { "(US)", "(GB)", "(GB)[cr Someone]" }
           from disk in new[] { 1, 2 }
           select $"Saga (1990)(Gamma){tags}(Disk {disk} of 2)"
    ];

    public static TheoryData<string, int> Cases()
    {
        var data = new TheoryData<string, int>();
        foreach (var kind in new[] { "cartridges", "discs", "tosec", "lot", "platform" })
        {
            foreach (var seed in Enumerable.Range(0, 9).Append(45))
            {
                data.Add(kind, seed);
            }
        }

        return data;
    }

    private (SortConfig Config, string[] Files) Draw(string kind, Random random)
    {
        string[] some, files;
        string dat;
        switch (kind)
        {
            case "cartridges":
                some = [.. CartridgePool.Where(_ => random.Next(3) > 0)];
                dat = WriteGameBoyDat(some);
                files = [.. some.Select(g => g + ".gb")];
                break;
            case "discs":
                some = [.. CartridgePool.Where(_ => random.Next(3) > 0)];
                dat = WriteDiscDat(some);
                files = [.. some.SelectMany(g => Disc(g).Roms)];
                break;
            case "tosec":
                some = [.. TosecPool.Where(_ => random.Next(3) > 0)];
                dat = WriteDat("msx.dat", "MSX MSX - Games - [DSK]", "TOSEC", [.. some.Select(g => (g, new[] { g + ".dsk" }))]);
                files = [.. some.Select(g => g + ".dsk")];
                break;
            default:
                some = [.. TosecPool.Where(_ => random.Next(3) == 0)];
                dat = WriteMsxLot(some);
                files = [.. some.SelectMany(g => new[] { g + ".cas", g + ".dsk", g + ".rom" })];
                break;
        }

        return (Config(dat, config =>
        {
            if (kind == "platform")
            {
                ForMiSTer(config);
            }

            config.Filters.NoIntroExcludeDevVersions = random.Next(2) == 0;
        }), files);
    }

    /// <summary>
    /// With the better versions, what the collection has and what is downloaded are together what a real sort of the files
    /// of both keeps; and once downloaded, there is nothing left to download, with or without them.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Comparison_ShouldKeepWhatASortOfBothKeeps_AndLeaveNothingToDownloadAfterwards(string kind, int seed)
    {
        var random = new Random(seed);
        var (config, all) = Draw(kind, random);
        config.Filters.CompleteMultidiskSetsOnly = true;
        config.Filters.NoIntroCompleteMultimediaSetsOnly = true;
        config.DownloadBetterVersions = true;

        // Whole games: a sort would put together the halves of a disc that both have, which is never counted upon
        var games = all.GroupBy(file => file.Split(" (Track")[0]).ToList();
        string[] owned = [.. games.Where(_ => random.Next(3) == 0).SelectMany(g => g)];
        string[] files = [.. games.Where(_ => random.Next(2) == 0).SelectMany(g => g)];
        Own(owned);

        var simulation = await CompareAsync(config, files);

        // A copy of a file owned would count twice in the games that share a title, as no download makes one
        foreach (var file in files.Except(owned))
        {
            _tmp.WriteBytes(Path.Combine("all", "torrent", file), Bytes(file));
        }

        var sorted = Config(config.DatFile!, c =>
        {
            c.Filters = config.Filters;
            c.Frontend = config.Frontend;
            c.OneGameOneRomPerPlatform = config.OneGameOneRomPerPlatform;
            c.SourceDir = _tmp.GetFilePath("all");
            c.DestinationDir = _tmp.GetFilePath("sorted");
        });
        var sort = await _services.Processor.ExecuteAsync(sorted, isDryRun: true);
        string NameOf(ProcessItem it) => $"{it.DatName}: {it.DatGameName}";
        var kept = sort.Items.Where(it => it.Status == FileStatus.Valid).Select(NameOf).ToHashSet();
        simulation.Items.Where(it => it.Status is FileStatus.Valid or FileStatus.Duplicate).Select(NameOf)
            .Should().BeEquivalentTo(simulation.Items.Select(NameOf).Where(kept.Contains));

        Own(Chosen(simulation));
        Chosen(await CompareAsync(config, files)).Should().BeEmpty();
        config.DownloadBetterVersions = false;
        Chosen(await CompareAsync(config, files)).Should().BeEmpty();
    }

    /// <summary>
    /// Without the better versions, sets allowed to lack disks: nothing is downloaded twice, a collection of the whole
    /// torrent has nothing to download, an empty one changes nothing, and a version forced gives what a simulation made
    /// again gives.
    /// </summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Comparison_ShouldNeverDownloadTwice_AndBeTheSameSelectedAgain(string kind, int seed)
    {
        var random = new Random(1000 + seed);
        var (config, all) = Draw(kind, random);
        config.Filters.OneGameOneRom = seed % 4 != 0;
        if (seed % 2 == 1)
        {
            PreferCountryToCompleteness(config);
        }

        config.Filters.CompleteMultidiskSetsOnly = false;
        config.Filters.NoIntroCompleteMultimediaSetsOnly = false;
        string[] files = [.. all.Where(_ => random.Next(2) == 0)];

        Own();
        var alone = await _services.Processor.SelectTorrentFilesAsync(config, Torrent(files));
        Tell((await CompareAsync(config, files)).Selection).Should().Equal(Tell(alone));

        Own([.. all.Where(_ => random.Next(3) == 0)]);
        var simulation = await CompareAsync(config, files);
        var chosenAtFirst = Chosen(simulation);
        if (config.Filters.OneGameOneRom && simulation.Items.Count > 0)
        {
            var item = simulation.Items[random.Next(simulation.Items.Count)];
            var key = _services.FilterService.SerializeCanonicalGameKey(item.Parsed);
            config.Filters.Manual1G1RWinners[key] = item.DisplayName;
            _services.Processor.RecalculateGameItems(
                simulation.Items.Where(it => _services.FilterService.SerializeCanonicalGameKey(it.Parsed) == key).ToList(),
                config, simulation.DatCatalog, simulation.Items);
            await ShouldBeAsSimulatedAgain(simulation, _services.Processor.ChooseTorrentFiles(simulation, config), config, files);
            config.Filters.Manual1G1RWinners.Clear();
        }

        Own(chosenAtFirst);
        Chosen(await CompareAsync(config, files)).Should().BeEmpty("the files chosen are owned");

        Own(files);
        Chosen(await CompareAsync(config, files)).Should().BeEmpty("the whole torrent is owned");
    }
}
