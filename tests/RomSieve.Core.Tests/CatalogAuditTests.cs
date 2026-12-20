using System.IO.Hashing;
using System.Text;
using System.Text.Json;
using CsCheck;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.Core.Tests;

/// <summary>
/// Audit of the catalog (<see cref="SortProcessorService.AuditCatalogAsync"/>): the games it reports kept are those of the
/// filtered DAT of the catalog, each with the reason of its status and its 1G1R winner; in a lot, the DAT it says a sort
/// writes each file with is the one a simulation of a complete collection named after the DATs gives that file; the 1G1R
/// winners of each game are checked; the report is written whole or not at all.
/// </summary>
public sealed class CatalogAuditTests : IDisposable
{
    private const string AtariSt = "Atari ST - Games - [ST]";
    private const string Amiga = "Commodore Amiga - Games - [ADF]";
    private const string PlayStation = "Sony - PlayStation";

    private readonly TempDirectoryFixture _tmp = new();
    private readonly CoreTestServices _services = new();

    public void Dispose() => _tmp.Dispose();

    private static string Crc(byte[] data) => Crc32.HashToUInt32(data).ToString("x8");

    private static string Sha1(byte[] data) => Convert.ToHexStringLower(System.Security.Cryptography.SHA1.HashData(data));

    private static byte[] Data(string text) => Encoding.ASCII.GetBytes(text);

    private static string Rom(string name, byte[] data, string? sha1 = null) =>
        $"""<rom name="{name}" size="{data.Length}" crc="{Crc(data)}"{(sha1 is null ? string.Empty : $" sha1=\"{sha1}\"")}/>""";

    private static string Cue(string bin) => $"FILE \"{bin}\" BINARY\r\n  TRACK 01 MODE2/2352\r\n    INDEX 01 00:00:00\r\n";

    // A Logiqx DAT in a folder: its header (name, homepage), then its games (name, ROMs)
    private static void WriteDat(TempDirectoryFixture tmp, string path, string name, string homepage, params (string Game, string Roms)[] games) =>
        tmp.WriteText(path, $"""
            <?xml version="1.0"?>
            <datafile>
            	<header><name>{name}</name><description>{name}</description><homepage>{homepage}</homepage></header>
            {string.Concat(games.Select(g => $"""
            	<game name="{g.Game}"><description>{g.Game}</description>{g.Roms}</game>

            """))}
            </datafile>
            """);

    private void WriteDat(string relativePath, string name, string homepage, params (string Game, string Roms)[] games) =>
        WriteDat(_tmp, Path.Combine("dats", relativePath), name, homepage, games);

    private SortConfig Config(Action<SortConfig>? configure = null)
    {
        var config = new SortConfig
        {
            SourceDir = string.Empty,
            DestinationDir = string.Empty,
            DatFile = _tmp.GetFilePath("dats"),
            DatRecursive = true,
            Pattern = "{title}",
            Filters = new FilterConfig { OneGameOneRom = true, PriorityLanguages = ["en"] }
        };
        configure?.Invoke(config);
        return config;
    }

    private async Task<(CatalogAuditResult Result, JsonDocument Report)> AuditAsync(SortConfig config, List<LogMessage>? logs = null)
    {
        var path = _tmp.GetFilePath($"audit-{Guid.NewGuid():N}.json");
        var result = await _services.Processor.AuditCatalogAsync(
            config,
            path,
            logProgress: logs is null ? null : new SynchronousProgress<LogMessage>(logs.Add));
        return (result, JsonDocument.Parse(await File.ReadAllTextAsync(path)));
    }

    private static IEnumerable<JsonElement> Dats(JsonDocument report) => report.RootElement.GetProperty("dats").EnumerateArray();

    private static JsonElement Game(JsonDocument report, string dat, string game) =>
        Dats(report).Single(d => d.GetProperty("name").GetString() == dat)
            .GetProperty("games").EnumerateArray().Single(g => g.GetProperty("game").GetString() == game);

    private static string[] Names(JsonElement game, string property) =>
        game.TryGetProperty(property, out var names) ? [.. names.EnumerateArray().Select(n => n.GetString()!)] : [];

    private static string? Text(JsonElement game, string property) =>
        game.TryGetProperty(property, out var value) ? value.GetString() : null;

    /// <summary>The games the report keeps, by DAT.</summary>
    private static Dictionary<string, HashSet<string>> KeptByDat(JsonDocument report) => Dats(report).ToDictionary(
        d => d.GetProperty("name").GetString()!,
        d => d.GetProperty("games").EnumerateArray()
            .Where(g => g.GetProperty("status").GetString() == "valid")
            .Select(g => g.GetProperty("game").GetString()!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase));

    /// <summary>The games the selection on the catalog alone keeps, by DAT, all DATs selected at once.</summary>
    private static Dictionary<string, HashSet<string>> KeptByDat(CatalogSelectionResult selection, string singleDatName) => selection.Items
        .Where(it => it.Status == FileStatus.Valid)
        .GroupBy(it => it.DatName ?? singleDatName, StringComparer.OrdinalIgnoreCase)
        .ToDictionary(g => g.Key, g => g.Select(it => it.DatGameName!).ToHashSet(StringComparer.OrdinalIgnoreCase));

    // =========================================================================
    // What the audit reports: the selection of the filtered DAT of the catalog
    // =========================================================================

    private static readonly string[] SnesRoms =
    [
        "Super Game (Europe).sfc",
        "Super Game (USA).sfc",
        "Super Game (Japan).sfc",
        "Other Game (Japan).sfc",
        "Space Quest (USA) (Beta).sfc"
    ];

    private void WriteSnesDat(string relativePath = "snes.xml") =>
        WriteDat(relativePath, "Nintendo - Super Nintendo Entertainment System", "No-Intro",
        [
            .. SnesRoms.Select(name => (Path.GetFileNameWithoutExtension(name), Rom(name, Data("DATA OF " + name)))),
            ("Never Dumped (USA)", """<rom name="Never Dumped (USA).sfc" size="1024" status="nodump"/>""")
        ]);

    private SortConfig SnesConfig() => Config(c =>
    {
        c.DatFile = _tmp.GetFilePath(Path.Combine("dats", "snes.xml"));
        c.NamingConvention = NamingConvention.NoIntro;
        c.Filters.PriorityLanguages = ["en"];
        c.Filters.PriorityCountries = ["US", "EU"];
        c.Filters.NoIntroExcludeDevVersions = true;
    });

    [Fact]
    public async Task SingleDat_ShouldKeepTheGamesOfTheFilteredDat_WithTheReasonOfEachStatus()
    {
        WriteSnesDat();

        var (result, report) = await AuditAsync(SnesConfig());
        var selection = await _services.Processor.SelectFromCatalogAsync(SnesConfig());

        var kept = KeptByDat(report).Single().Value;
        kept.Should().BeEquivalentTo(selection.FilteredDat.Games.Select(g => g.Name));
        result.KeptCount.Should().Be(selection.KeptCount);
        result.GameCount.Should().Be(SnesRoms.Length, "a game never dumped has no file in any collection");
        result.DatCount.Should().Be(1);

        // The release 1G1R leaves out names its winner and the criterion that decided
        var usa = Game(report, "Nintendo - Super Nintendo Entertainment System", "Super Game (USA)");
        var japan = Game(report, "Nintendo - Super Nintendo Entertainment System", "Super Game (Japan)");
        usa.GetProperty("status").GetString().Should().Be("valid");
        usa.GetProperty("is_1g1r_winner").GetBoolean().Should().BeTrue();
        usa.GetProperty("status_reason_key").GetString().Should().Be("reason.1g1r_winner");
        japan.GetProperty("status").GetString().Should().Be("excluded");
        japan.GetProperty("status_reason_key").GetString().Should().Be("reason.1g1r_discarded");
        japan.GetProperty("winner").GetString().Should().Be("Super Game (USA).sfc");
        japan.GetProperty("eliminated_by").GetString().Should().NotBeNullOrEmpty();
        japan.GetProperty("status_reason").GetString().Should().Contain("Super Game (USA)");
        japan.GetProperty("game_key").GetString().Should().Be(usa.GetProperty("game_key").GetString());

        // A filter names itself as well, and nothing is said of other DATs without a lot
        var beta = Game(report, "Nintendo - Super Nintendo Entertainment System", "Space Quest (USA) (Beta)");
        beta.GetProperty("status").GetString().Should().Be("excluded");
        beta.GetProperty("eliminated_by").GetString().Should().BeEmpty();
        report.RootElement.GetProperty("shared_roms").GetArrayLength().Should().Be(0);
        Text(beta, "duplicate").Should().BeNull();

        // The numbers of the DAT and of the report
        var dat = Dats(report).Single();
        dat.GetProperty("kept").GetInt32().Should().Be(kept.Count);
        dat.GetProperty("reasons").GetProperty("reason.1g1r_discarded").GetInt32().Should().Be(2);
        result.ReasonCounts.Should().Contain(("reason.1g1r_discarded", 2));
        report.RootElement.GetProperty("summary").GetProperty("kept").GetInt32().Should().Be(result.KeptCount);
    }

    [Fact]
    public async Task Lot_ShouldKeepInEachDatTheGamesTheSelectionOfTheWholeCatalogKeeps()
    {
        WriteSnesDat(Path.Combine("No-Intro", "snes.xml"));
        WriteDat(Path.Combine("TOSEC", "amiga.dat"), Amiga, "TOSEC",
            ("Lemmings (1991)(Psygnosis)", Rom("Lemmings (1991)(Psygnosis).adf", Data("LEMMINGS"))),
            ("Lemmings (1991)(Psygnosis)[cr PDX]", Rom("Lemmings (1991)(Psygnosis)[cr PDX].adf", Data("LEMMINGS CRACKED"))),
            ("Lemmings (1991)(Psygnosis)[a]", Rom("Lemmings (1991)(Psygnosis)[a].adf", Data("LEMMINGS ALT"))),
            ("Turrican (1990)(Rainbow Arts)", Rom("Turrican (1990)(Rainbow Arts).adf", Data("TURRICAN"))));
        var config = Config(c => c.Filters.PriorityCountries = ["US", "EU"]);

        var (result, report) = await AuditAsync(config);
        var selection = await _services.Processor.SelectFromCatalogAsync(Config(c => c.Filters.PriorityCountries = ["US", "EU"]));

        KeptByDat(report).Where(pair => pair.Value.Count > 0).Should().BeEquivalentTo(KeptByDat(selection, string.Empty));
        result.KeptCount.Should().Be(selection.KeptCount);
        result.DatCount.Should().Be(2);
        Dats(report).Select(d => d.GetProperty("path").GetString()).Should().Equal("No-Intro/snes.xml", "TOSEC/amiga.dat");
    }

    // =========================================================================
    // ROMs shared by several DATs of a lot
    // =========================================================================

    private static readonly byte[] SharedData = Data("SHARED DISK DATA");
    private static readonly byte[] OwnData = Data("OWN DISK DATA OF B");
    private static readonly byte[] SameData = Data("SAME GAME IN TWO DATS");
    private static readonly byte[] TrackData = Data("TRACK DATA SHARED");

    private void WriteSharingLot()
    {
        WriteDat("A.dat", AtariSt, "TOSEC",
            ("Shared (1990)(Pub)", Rom("Shared (1990)(Pub).st", SharedData)),
            ("Same (1990)(Pub)", Rom("Same (1990)(Pub).st", SameData)),
            ("Track (1990)(Pub)", Rom("Track (1990)(Pub).st", TrackData)));
        WriteDat("B.dat", Amiga, "TOSEC",
            ("Twin (1990)(Pub)", Rom("Twin (1990)(Pub)(Disk 1 of 2).adf", SharedData) + Rom("Twin (1990)(Pub)(Disk 2 of 2).adf", OwnData)),
            ("Same (1990)(Pub)", Rom("Same (1990)(Pub).adf", SameData)));
        var cue = Data(Cue("Disc (USA).bin"));
        WriteDat("C.dat", PlayStation, "redump.org",
            ("Disc (USA)", Rom("Disc (USA).cue", cue) + Rom("Disc (USA).bin", TrackData)));
    }

    [Fact]
    public async Task SharedRoms_ShouldSayWhereASortWritesEachFile()
    {
        WriteSharingLot();

        var (result, report) = await AuditAsync(Config());

        // A game whose single file an earlier DAT knows never reaches its own DAT
        var same = Game(report, Amiga, "Same (1990)(Pub)");
        Text(same, "duplicate").Should().Be("elsewhere");
        Names(same, "sorted_with").Should().Equal(AtariSt);
        Names(same, "also_in").Should().Equal(AtariSt);

        // A game of two files, one of them known by an earlier DAT, is split between the two DATs
        var twin = Game(report, Amiga, "Twin (1990)(Pub)");
        Text(twin, "duplicate").Should().Be("split");
        Names(twin, "sorted_with").Should().Equal(AtariSt);
        twin.GetProperty("roms").GetInt32().Should().Be(2);

        // The earlier DAT keeps its files and names the later DATs that know them
        var shared = Game(report, AtariSt, "Shared (1990)(Pub)");
        Text(shared, "duplicate").Should().Be("shared");
        Names(shared, "sorted_with").Should().BeEmpty();
        Names(shared, "also_in").Should().Equal(Amiga);

        // The tracks of a descriptor go with it, whatever earlier DAT knows them
        var disc = Game(report, PlayStation, "Disc (USA)");
        Text(disc, "duplicate").Should().Be("shared");
        Names(disc, "sorted_with").Should().BeEmpty();
        Names(disc, "also_in").Should().Equal(AtariSt);
        Names(Game(report, AtariSt, "Track (1990)(Pub)"), "also_in").Should().Equal(PlayStation);

        // A game no other DAT shares says nothing
        Text(Game(report, AtariSt, "Shared (1990)(Pub)"), "anomaly").Should().BeNull();

        result.SharedRomCount.Should().Be(3);
        result.GamesSortedElsewhere.Should().Be(1);
        result.GamesSplit.Should().Be(1);
        var sharedRoms = report.RootElement.GetProperty("shared_roms").EnumerateArray().ToList();
        sharedRoms.Should().HaveCount(3);
        var track = sharedRoms.Single(r => r.GetProperty("crc32").GetString() == Crc(TrackData));
        track.GetProperty("games").EnumerateArray()
            .Select(g => $"{g.GetProperty("dat").GetString()}|{g.GetProperty("rom").GetString()}|{g.GetProperty("sorted_with").GetString()}")
            .Should().Equal($"{AtariSt}|Track (1990)(Pub).st|{AtariSt}", $"{PlayStation}|Disc (USA).bin|{PlayStation}");
    }

    [Theory]
    [InlineData(false, "elsewhere")]
    [InlineData(true, null)]
    public async Task SameCrcWithAnotherSha1_ShouldOnlyShareTheRomWhenSha1IsNotVerified(bool verifySha1, string? expected)
    {
        WriteDat("A.dat", AtariSt, "TOSEC",
            ("Shared (1990)(Pub)", Rom("Shared (1990)(Pub).st", SharedData, sha1: new string('0', 40))));
        WriteDat("B.dat", Amiga, "TOSEC",
            ("Shared (1990)(Pub)", Rom("Shared (1990)(Pub).adf", SharedData, sha1: Sha1(SharedData))));

        var (result, report) = await AuditAsync(Config(c => c.VerifySha1 = verifySha1));

        Text(Game(report, Amiga, "Shared (1990)(Pub)"), "duplicate").Should().Be(expected);
        result.SharedRomCount.Should().Be(verifySha1 ? 0 : 1);
    }

    [Fact]
    public async Task CrcAloneInAnEarlierDat_ShouldNotCount_WhenTheDatOfTheRomKnowsItsSize()
    {
        // An earlier DAT with a single entry of the CRC32, of another size, does not take the file its own DAT knows by
        // its size and CRC32 (an Atari ST and a C64 image of the real TOSEC DATs share a CRC32)
        WriteDat("A.dat", AtariSt, "TOSEC",
            ("Other Size (1990)(Pub)", $"""<rom name="Other Size (1990)(Pub).st" size="{SharedData.Length + 100}" crc="{Crc(SharedData)}"/>"""));
        WriteDat("B.dat", Amiga, "TOSEC",
            ("Shared (1990)(Pub)", Rom("Shared (1990)(Pub).adf", SharedData)));
        _tmp.WriteBytes(Path.Combine("src", "Shared (1990)(Pub).adf"), SharedData);
        var config = Config(c =>
        {
            c.SourceDir = _tmp.GetFilePath("src");
            c.DestinationDir = _tmp.GetFilePath("dst");
        });

        var (_, report) = await AuditAsync(config);
        var simulation = await _services.Processor.ExecuteAsync(config);

        var game = Game(report, Amiga, "Shared (1990)(Pub)");
        Names(game, "sorted_with").Should().BeEmpty("a sort writes it with its own DAT");
        Names(game, "also_in").Should().BeEmpty();
        var item = simulation.Items.Single();
        item.DatName.Should().Be(Amiga);
        item.OtherDats.Should().BeEmpty();
        item.Status.Should().Be(FileStatus.Valid);
    }

    [Fact]
    public async Task RomInSeveralGamesOfADat_ShouldNameTheOtherGames()
    {
        WriteDat("A.dat", AtariSt, "TOSEC",
            ("Compilation (1990)(Pub)", Rom("Game One (1990)(Pub).st", SharedData) + Rom("Game Two (1990)(Pub).st", OwnData)),
            ("Game One (1990)(Pub)", Rom("Game One (1990)(Pub).st", SharedData)),
            ("Alone (1990)(Pub)", Rom("Alone (1990)(Pub).st", SameData)));

        var (_, report) = await AuditAsync(Config(c => c.DatFile = _tmp.GetFilePath(Path.Combine("dats", "A.dat"))));

        Names(Game(report, AtariSt, "Compilation (1990)(Pub)"), "same_dat_games").Should().Equal("Game One (1990)(Pub)");
        Names(Game(report, AtariSt, "Game One (1990)(Pub)"), "same_dat_games").Should().Equal("Compilation (1990)(Pub)");
        Names(Game(report, AtariSt, "Alone (1990)(Pub)"), "same_dat_games").Should().BeEmpty();
    }

    // =========================================================================
    // Anomalies of the 1G1R winners
    // =========================================================================

    [Fact]
    public async Task MultiDiskRelease_ShouldHaveAWinnerPerDisk_WithoutAnomaly()
    {
        WriteDat("A.dat", Amiga, "TOSEC",
            ("Quest (1990)(Pub)(Disk 1 of 2)", Rom("Quest (1990)(Pub)(Disk 1 of 2).adf", Data("QUEST 1"))),
            ("Quest (1990)(Pub)(Disk 2 of 2)", Rom("Quest (1990)(Pub)(Disk 2 of 2).adf", Data("QUEST 2"))),
            ("Quest (1990)(Pub)(de)(Disk 1 of 2)", Rom("Quest (1990)(Pub)(de)(Disk 1 of 2).adf", Data("QUEST 1 DE"))),
            ("Quest (1990)(Pub)(de)(Disk 2 of 2)", Rom("Quest (1990)(Pub)(de)(Disk 2 of 2).adf", Data("QUEST 2 DE"))));
        var logs = new List<LogMessage>();

        var (result, report) = await AuditAsync(Config(c => c.DatFile = _tmp.GetFilePath(Path.Combine("dats", "A.dat"))), logs);

        Dats(report).Single().GetProperty("games").EnumerateArray().Count(g => g.GetProperty("is_1g1r_winner").GetBoolean()).Should().Be(2,
            string.Join(" / ", Dats(report).Single().GetProperty("games").EnumerateArray().Select(g => $"{g.GetProperty("game").GetString()}={g.GetProperty("status").GetString()}:{g.GetProperty("status_reason_key").GetString()}:{g.GetProperty("game_key").GetString()}")));
        result.AnomalyCount.Should().Be(0);
        report.RootElement.GetProperty("anomalies").GetArrayLength().Should().Be(0);
        logs.Should().NotContain(l => l.Level == LogLevel.Warn);
    }

    private ProcessItem Winner(string name) => new()
    {
        SourcePath = name,
        FileSize = 10,
        Parsed = _services.NoIntroParser.ParseRomFilename(name, name, 10, NamingConvention.Tosec),
        DatGameName = Path.GetFileNameWithoutExtension(name),
        Status = FileStatus.Valid,
        Is1G1RWinner = true
    };

    private (CatalogAuditor Auditor, List<LogMessage> Logs) Auditor()
    {
        var logs = new List<LogMessage>();
        var config = Config();
        var auditor = new CatalogAuditor(
            config,
            new DatCatalog { Header = new DatHeader { Name = Amiga } },
            _services.FilterService,
            _services.OpticalCompanionService,
            _ => throw new InvalidOperationException("No other DAT to read"),
            (level, message) => logs.Add(new LogMessage(level, message)));
        return (auditor, logs);
    }

    [Fact]
    public void TwoWinnersOfOneMedium_ShouldBeAnAnomaly()
    {
        var (auditor, logs) = Auditor();
        var first = Winner("Lemmings (1991)(Psygnosis).adf");
        var second = Winner("Lemmings (1991)(Psygnosis)[a].adf");
        _services.FilterService.SerializeCanonicalGameKey(first.Parsed)
            .Should().Be(_services.FilterService.SerializeCanonicalGameKey(second.Parsed), "both are releases of one game");

        var dat = auditor.Audit(Amiga, null, NamingConvention.Tosec, -1, new DatCatalog(), [first, second], CancellationToken.None);

        dat.Games.Should().OnlyContain(g => g.Anomaly != CatalogAuditAnomaly.None);
        auditor.Anomalies.Should().ContainSingle().Which.Winners.Should().BeEquivalentTo("Lemmings (1991)(Psygnosis)", "Lemmings (1991)(Psygnosis)[a]");
        auditor.Complete().AnomalyCount.Should().Be(1);
        logs.Should().ContainSingle(l => l.Level == LogLevel.Warn && l.Message.Key.StartsWith("log.audit_", StringComparison.Ordinal));
    }

    [Fact]
    public void WinnersOfTwoDisksOfOneRelease_ShouldNotBeAnAnomaly()
    {
        var (auditor, logs) = Auditor();

        auditor.Audit(Amiga, null, NamingConvention.Tosec, -1, new DatCatalog(),
            [Winner("Quest (1990)(Pub)(Disk 1 of 2).adf"), Winner("Quest (1990)(Pub)(Disk 2 of 2).adf")], CancellationToken.None);

        auditor.Anomalies.Should().BeEmpty();
        logs.Should().BeEmpty();
    }

    [Fact]
    public void WinnersWithout1G1R_ShouldNotBeChecked()
    {
        var config = Config(c => c.Filters.OneGameOneRom = false);
        var auditor = new CatalogAuditor(
            config, new DatCatalog(), _services.FilterService, _services.OpticalCompanionService, _ => throw new InvalidOperationException(), (_, _) => { });

        auditor.Audit(Amiga, null, NamingConvention.Tosec, -1, new DatCatalog(),
            [Winner("Lemmings (1991)(Psygnosis).adf"), Winner("Lemmings (1991)(Psygnosis)[a].adf")], CancellationToken.None);

        auditor.Anomalies.Should().BeEmpty();
    }

    // =========================================================================
    // The report
    // =========================================================================

    [Fact]
    public async Task CsvReport_ShouldHaveItsHeadersAndALinePerGame()
    {
        WriteSharingLot();
        var path = _tmp.GetFilePath("audit.csv");

        var result = await _services.Processor.AuditCatalogAsync(Config(), path);

        var lines = await File.ReadAllLinesAsync(path);
        lines[0].Should().Be(string.Join(";", CsvCatalogAuditWriter.Headers));
        lines.Should().HaveCount(1 + result.GameCount);
        var header = lines[0].Split(';');
        var same = lines.Single(l => l.StartsWith(Amiga + ";Same (1990)(Pub);", StringComparison.Ordinal)).Split(';');
        same[Array.IndexOf(header, "duplicate")].Should().Be("elsewhere");
        same[Array.IndexOf(header, "sorted_with")].Should().Be(AtariSt);
        same[Array.IndexOf(header, "status")].Should().Be("valid");
    }

    [Fact]
    public async Task UnknownExtension_ShouldBeRefusedBeforeAnythingIsRead()
    {
        WriteSnesDat();
        var path = _tmp.GetFilePath("audit.txt");

        var audit = () => _services.Processor.AuditCatalogAsync(SnesConfig(), path);

        await audit.Should().ThrowAsync<ArgumentException>();
        File.Exists(path).Should().BeFalse();
    }

    [Fact]
    public async Task StoppedAudit_ShouldLeaveNoReport()
    {
        WriteSharingLot();
        var path = _tmp.GetFilePath("audit.json");
        using var cancellation = new CancellationTokenSource();
        var progress = new SynchronousProgress<LogMessage>(message =>
        {
            if (message.Message.Key == "log.catalog_selection_starting")
            {
                cancellation.Cancel();
            }
        });

        var audit = () => _services.Processor.AuditCatalogAsync(Config(), path, logProgress: progress, cancellationToken: cancellation.Token);

        await audit.Should().ThrowAsync<OperationCanceledException>();
        File.Exists(path).Should().BeFalse();
    }

    // =========================================================================
    // The audit in memory, for the interface
    // =========================================================================

    // The text of a report without its timestamp, which differs from one writing to the next
    private static string WithoutTimestamp(string report) =>
        string.Join("\n", report.Split('\n').Where(line => !line.Contains("\"timestamp\"", StringComparison.Ordinal)));

    [Theory]
    [InlineData("json")]
    [InlineData("csv")]
    public async Task AuditInMemory_ExportedLater_ShouldWriteTheReportOfTheCommand(string extension)
    {
        WriteSharingLot();
        var written = _tmp.GetFilePath($"written.{extension}");
        var exported = _tmp.GetFilePath($"exported.{extension}");

        await _services.Processor.AuditCatalogAsync(Config(), written);
        var report = await _services.Processor.AuditCatalogAsync(Config());
        await _services.Processor.ExportCatalogAuditAsync(report, exported);

        WithoutTimestamp(await File.ReadAllTextAsync(exported)).Should().Be(WithoutTimestamp(await File.ReadAllTextAsync(written)));
    }

    [Fact]
    public async Task AuditInMemory_ShouldHoldEveryDatWithItsGames_AndWhatItFound()
    {
        WriteSharingLot();

        var report = await _services.Processor.AuditCatalogAsync(Config());

        report.IsLot.Should().BeTrue();
        report.OneGameOneRom.Should().Be(OneGameOneRomState.Active, "1G1R is checked with a priority language");
        report.Dats.Select(d => d.Name).Should().Equal(AtariSt, Amiga, PlayStation);
        report.Dats.Sum(d => d.Games.Count).Should().Be(report.Result.GameCount);
        report.SharedRoms.Should().HaveCount(report.Result.SharedRomCount);
        var same = report.Dats[1].Games.Single(g => g.Game == "Same (1990)(Pub)");
        same.Duplicate.Should().Be(CatalogDuplicateKind.SortedElsewhere);
        same.SortedWith.Should().Equal(AtariSt);
        same.StatusReason.Should().NotBeNull("the reason stays a structured message, translated when shown");
        report.Dats[1].SortedElsewhereCount.Should().Be(1);
        report.Dats[1].SplitCount.Should().Be(1);
        report.Dats[1].SharingCount.Should().Be(2);
    }

    [Fact]
    public async Task AuditInMemory_OfALot_ShouldReportEachDat()
    {
        WriteSharingLot();
        var steps = new List<SortProgress>();

        await _services.Processor.AuditCatalogAsync(Config(), new SynchronousProgress<SortProgress>(steps.Add));

        var dats = steps.Where(s => s.Message.Key == "progress.auditing_dats").ToList();
        dats.Select(s => s.ProcessedCount).Should().Equal(0, 1, 2);
        dats.Should().OnlyContain(s => s.TotalCount == 3);
        _services.I18n.Format(dats[^1].Message).Should().Contain("3");
    }

    [Fact]
    public async Task ExportOfAnAudit_ToAnotherFormat_ShouldBeRefusedWithoutFile()
    {
        WriteSharingLot();
        var report = await _services.Processor.AuditCatalogAsync(Config());
        var path = _tmp.GetFilePath("audit.xml");

        var export = () => _services.Processor.ExportCatalogAuditAsync(report, path);

        await export.Should().ThrowAsync<ArgumentException>();
        File.Exists(path).Should().BeFalse();
    }

    // =========================================================================
    // Property: the audit says what a sort of a complete collection does
    // =========================================================================

    /// <summary>
    /// Simulates a sort of a complete collection named after the DATs: a file per ROM of each game of each DAT, named as
    /// the ROM, in a folder per DAT. Returns the DAT the simulation gives each file, by its path relative to the source.
    /// </summary>
    private async Task<Dictionary<string, string?>> SimulateCompleteCollectionAsync(TempDirectoryFixture tmp, SortConfig config)
    {
        var source = tmp.CreateSubdirectory("complete");
        var dats = Directory.GetFiles(tmp.GetFilePath("dats"), "*.*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase).ToList();
        for (var index = 0; index < dats.Count; index++)
        {
            var catalog = await _services.DatService.ParseDatFileAsync(dats[index]);
            foreach (var rom in catalog.Games.SelectMany(g => g.Roms))
            {
                tmp.WriteBytes(Path.Combine(source, index.ToString(System.Globalization.CultureInfo.InvariantCulture), rom.Name), ContentOf(rom));
            }
        }

        var simulation = await _services.Processor.ExecuteAsync(new SortConfig
        {
            SourceDir = source,
            DestinationDir = tmp.GetFilePath("complete-dst"),
            DatFile = config.DatFile,
            DatRecursive = config.DatRecursive,
            VerifySha1 = config.VerifySha1,
            Pattern = config.Pattern,
            Filters = config.Filters
        });
        return simulation.Items.SelectMany(it => it.RelatedItems.Prepend(it))
            .ToDictionary(it => Path.GetRelativePath(source, it.SourcePath).Replace('\\', '/'), it => it.DatName);
    }

    // The contents of the ROMs of the DATs these tests write, by CRC32
    private readonly Dictionary<string, byte[]> _contents = new(StringComparer.OrdinalIgnoreCase);

    private byte[] ContentOf(DatRomEntry rom) => _contents[rom.Crc];

    private void Remember(params byte[][] contents)
    {
        foreach (var content in contents)
        {
            _contents[Crc(content)] = content;
        }
    }

    /// <summary>
    /// Each file of the complete collection is written with the DAT the audit says: that of the occurrence of its ROM in
    /// the ROMs several DATs share, its own DAT otherwise.
    /// </summary>
    private static void AssertSortedAsSimulated(JsonDocument report, Dictionary<string, string?> simulated)
    {
        var expectedOfShared = report.RootElement.GetProperty("shared_roms").EnumerateArray()
            .SelectMany(r => r.GetProperty("games").EnumerateArray())
            .ToDictionary(g => (g.GetProperty("dat").GetString()!, g.GetProperty("rom").GetString()!), g => g.GetProperty("sorted_with").GetString());
        var dats = Dats(report).ToList();
        foreach (var (path, datName) in simulated)
        {
            var folder = int.Parse(path[..path.IndexOf('/')], System.Globalization.CultureInfo.InvariantCulture);
            var ownDat = dats[folder].GetProperty("name").GetString()!;
            var rom = path[(path.IndexOf('/') + 1)..];
            var expected = expectedOfShared.GetValueOrDefault((ownDat, rom)) ?? ownDat;
            datName.Should().Be(expected, $"the audit says where a sort writes {path}");
        }
    }

    [Fact]
    public async Task SharedRoms_OfTheSharingLot_ShouldBeThoseOfTheSimulation()
    {
        Remember(SharedData, OwnData, SameData, TrackData, Data(Cue("Disc (USA).bin")));
        WriteSharingLot();

        var (_, report) = await AuditAsync(Config());

        AssertSortedAsSimulated(report, await SimulateCompleteCollectionAsync(_tmp, Config()));
    }

    public sealed record GameSpec(int Title, IReadOnlyList<int> Contents, bool IsDisc);

    public sealed record LotSpec(IReadOnlyList<IReadOnlyList<GameSpec>> Dats, bool OneGameOneRom)
    {
        public override string ToString() => $"1G1R {OneGameOneRom}: " + string.Join(" || ", Dats.Select(d =>
            string.Join("; ", d.Select(g => $"T{g.Title}{(g.IsDisc ? " disc" : string.Empty)} [{string.Join(",", g.Contents)}]"))));
    }

    private static readonly Gen<LotSpec> Lots =
        from dats in Gen.Select(Gen.Int[0, 1], Gen.Int[0, 5].Array[1, 2], Gen.Bool)
            .Select((title, contents, isDisc) => new GameSpec(title, [.. contents.Distinct()], isDisc))
            .List[1, 4]
            .Select(games => (IReadOnlyList<GameSpec>)games)
            .List[2, 3]
        from oneGameOneRom in Gen.Bool
        select new LotSpec(dats, oneGameOneRom);

    private static byte[] PoolContent(int id) => Data($"POOL CONTENT {id}");

    [Fact]
    public void RandomLots_ShouldKeepWhatTheSelectionKeeps_AndSortEachFileAsASimulationDoes()
    {
        Lots.Sample(lot => AuditAgainstSimulation(lot), iter: 30, threads: 1);
    }

    private void AuditAgainstSimulation(LotSpec lot)
    {
        using var tmp = new TempDirectoryFixture();
        var contents = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        for (var datIndex = 0; datIndex < lot.Dats.Count; datIndex++)
        {
            var games = new List<(string Game, string Roms)>();
            for (var gameIndex = 0; gameIndex < lot.Dats[datIndex].Count; gameIndex++)
            {
                var spec = lot.Dats[datIndex][gameIndex];
                var name = gameIndex == 0 ? $"Game {spec.Title} (1990)(Pub)" : $"Game {spec.Title} (1990)(Pub)[a{gameIndex}]";
                var roms = new StringBuilder();
                if (spec.IsDisc)
                {
                    var cue = Data(Cue(name + ".bin"));
                    var track = PoolContent(spec.Contents[0]);
                    contents[Crc(cue)] = cue;
                    contents[Crc(track)] = track;
                    roms.Append(Rom(name + ".cue", cue)).Append(Rom(name + ".bin", track));
                }
                else
                {
                    for (var k = 0; k < spec.Contents.Count; k++)
                    {
                        var data = PoolContent(spec.Contents[k]);
                        contents[Crc(data)] = data;
                        roms.Append(Rom(name + (k == 0 ? ".st" : ".msa"), data));
                    }
                }

                games.Add((name, roms.ToString()));
            }

            WriteDat(tmp, Path.Combine("dats", $"{datIndex}.dat"), $"Atari ST - Games - Part {datIndex}", "TOSEC", [.. games]);
        }

        var config = new SortConfig
        {
            SourceDir = string.Empty,
            DestinationDir = string.Empty,
            DatFile = tmp.GetFilePath("dats"),
            Pattern = "{title}",
            Filters = new FilterConfig { OneGameOneRom = lot.OneGameOneRom, PriorityLanguages = ["en"] }
        };
        var reportPath = tmp.GetFilePath("audit.json");
        _services.Processor.AuditCatalogAsync(config, reportPath).GetAwaiter().GetResult();
        using var report = JsonDocument.Parse(File.ReadAllText(reportPath));
        var selection = _services.Processor.SelectFromCatalogAsync(new SortConfig
        {
            SourceDir = string.Empty,
            DestinationDir = string.Empty,
            DatFile = config.DatFile,
            Pattern = config.Pattern,
            Filters = new FilterConfig { OneGameOneRom = lot.OneGameOneRom, PriorityLanguages = ["en"] }
        }).GetAwaiter().GetResult();

        KeptByDat(report).Where(pair => pair.Value.Count > 0).Should().BeEquivalentTo(KeptByDat(selection, string.Empty));

        foreach (var (crc, data) in contents)
        {
            _contents[crc] = data;
        }

        AssertSortedAsSimulated(report, SimulateCompleteCollectionAsync(tmp, config).GetAwaiter().GetResult());
    }

    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
