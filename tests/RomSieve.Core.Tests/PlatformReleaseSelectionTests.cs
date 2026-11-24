using System.IO.Hashing;
using System.Text;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.Core.Tests;

/// <summary>
/// The 1G1R across the DATs of a lot that a frontend gathers in the folder of a platform
/// (<see cref="SortConfig.OneGameOneRomPerPlatform"/>): the CAS, DSK and ROM DATs of the TOSEC MSX all go to <c>MSX</c>
/// for MiSTer, and each kept its own copy of a game (261 titles written two or three times in a user's sort). With the
/// option, a game is written with the best DAT by the cascade, the preferred media type choosing the format; a winner
/// chosen by hand wins, and the recalculation of a game gives what the run gave. Without the option, a frontend or a
/// second DAT, nothing changes; DATs of two conventions keep their games.
/// </summary>
public sealed class PlatformReleaseSelectionTests : IDisposable
{
    private const string Cas = "MSX MSX - Games - [CAS]";
    private const string Dsk = "MSX MSX - Games - [DSK]";
    private const string Rom = "MSX MSX - Games - [ROM]";

    private readonly TempDirectoryFixture _tmp = new();
    private readonly CoreTestServices _services = new();
    private readonly string _dats;
    private readonly string _src;
    private readonly string _dst;

    public PlatformReleaseSelectionTests()
    {
        _dats = _tmp.CreateSubdirectory("dats");
        _src = _tmp.CreateSubdirectory("src");
        _dst = _tmp.GetFilePath("dst");
    }

    public void Dispose() => _tmp.Dispose();

    private static byte[] Data(string text) => Encoding.ASCII.GetBytes(text);

    private static string RomOf(string name, string text) =>
        $"""<rom name="{name}" size="{text.Length}" crc="{Crc32.HashToUInt32(Data(text)):x8}"/>""";

    private void WriteDat(string fileName, string name, string homepage, params (string Game, string Text)[] games) =>
        _tmp.WriteText(Path.Combine("dats", fileName), $"""
            <?xml version="1.0"?>
            <datafile>
            	<header><name>{name}</name><description>{name}</description><homepage>{homepage}</homepage></header>
            {string.Concat(games.Select(g => $"""
            	<game name="{Path.GetFileNameWithoutExtension(g.Game)}"><description>{Path.GetFileNameWithoutExtension(g.Game)}</description>{RomOf(g.Game, g.Text)}</game>

            """))}
            </datafile>
            """);

    // The three MSX DATs of a user, reduced to two games: Tetris in the three formats, on two sides of a tape, and a game
    // of the tapes alone
    private void WriteMsxLot()
    {
        WriteDat("MSX MSX - Games - [CAS] (TOSEC-v2025-01-15_CM).dat", Cas, "TOSEC",
            ("Tetris (1987)(Mirrorsoft)(GB)(Side A).cas", "TETRIS TAPE SIDE A"),
            ("Tetris (1987)(Mirrorsoft)(GB)(Side B).cas", "TETRIS TAPE SIDE B"),
            ("Buzz Off! (1984)(Electric Software)(GB).cas", "BUZZ OFF TAPE"));
        WriteDat("MSX MSX - Games - [DSK] (TOSEC-v2025-01-15_CM).dat", Dsk, "TOSEC",
            ("Tetris (1987)(Mirrorsoft)(GB).dsk", "TETRIS DISK IMAGE"));
        WriteDat("MSX MSX - Games - [ROM] (TOSEC-v2025-01-15_CM).dat", Rom, "TOSEC",
            ("Tetris (1987)(Mirrorsoft)(GB).rom", "TETRIS CARTRIDGE"));
        foreach (var (name, text) in new[]
        {
            ("tetris_a.cas", "TETRIS TAPE SIDE A"), ("tetris_b.cas", "TETRIS TAPE SIDE B"), ("buzz.cas", "BUZZ OFF TAPE"),
            ("tetris.dsk", "TETRIS DISK IMAGE"), ("tetris.rom", "TETRIS CARTRIDGE")
        })
        {
            _tmp.WriteBytes(Path.Combine("src", name), Data(text));
        }
    }

    private SortConfig Config(Action<SortConfig>? configure = null)
    {
        var config = new SortConfig
        {
            SourceDir = _src,
            DestinationDir = _dst,
            DatFile = _dats,
            Pattern = string.Empty,
            Frontend = FrontendTarget.MiSTer,
            OneGameOneRomPerPlatform = true,
            Filters = new FilterConfig { OneGameOneRom = true, PriorityLanguages = ["en"], PreferredMediaType = MediaPreference.Cartridge }
        };
        configure?.Invoke(config);
        return config;
    }

    private Task<SortExecutionResult> SimulateAsync(SortConfig config, bool isDryRun = true) =>
        _services.Processor.ExecuteAsync(config, isDryRun: isDryRun);

    private static ProcessItem ItemOf(SortExecutionResult result, string sourceName) =>
        result.Items.Single(it => Path.GetFileName(it.SourcePath) == sourceName);

    private static string[] Kept(SortExecutionResult result) =>
        [.. result.Items.Where(it => it.Status == FileStatus.Valid).Select(it => Path.GetFileName(it.SourcePath)).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task GameOfTheThreeMsxDats_ShouldBeWrittenOnce_InThePreferredFormat()
    {
        WriteMsxLot();

        var result = await SimulateAsync(Config());

        Kept(result).Should().Equal("buzz.cas", "tetris.rom");
        foreach (var loser in new[] { "tetris.dsk", "tetris_a.cas", "tetris_b.cas" })
        {
            var item = ItemOf(result, loser);
            item.Status.Should().Be(FileStatus.Excluded, loser);
            item.StatusReason!.Key.Should().Be("reason.1g1r_other_dat");
            item.StatusReason.Args["dat"].Should().Be(Rom);
            item.WinnerReference.Should().Be("Tetris (1987)(Mirrorsoft)(GB).rom");
            item.EliminatedBy.Should().Be(TiebreakCriterion.PreferredMediaType);
            _services.I18n.Format(item.StatusReason).Should().Be(
                $"1G1R : Tetris (1987)(Mirrorsoft)(GB).rom retenu avec le DAT {Rom} (format Cartouches préféré)");
        }

        ItemOf(result, "tetris.rom").Is1G1RWinner.Should().BeTrue();
        Relative(ItemOf(result, "tetris.rom").FinalTargetPath).Should().Be("MSX/Tetris (1987)(Mirrorsoft)(GB).rom");
    }

    [Fact]
    public async Task PreferredFloppies_ShouldKeepTheDisk_OverTheTwoSidesOfTheTape()
    {
        WriteMsxLot();

        var result = await SimulateAsync(Config(c => c.Filters.PreferredMediaType = MediaPreference.Floppy));

        Kept(result).Should().Equal("buzz.cas", "tetris.dsk");
        ItemOf(result, "tetris_b.cas").StatusReason!.Args["dat"].Should().Be(Dsk);
    }

    [Theory]
    [InlineData("option")]
    [InlineData("frontend")]
    [InlineData("1g1r")]
    public async Task WithoutTheOptionAFrontendOrThe1G1R_EachDatShouldKeepItsGames(string missing)
    {
        WriteMsxLot();

        var result = await SimulateAsync(Config(c =>
        {
            switch (missing)
            {
                case "option": c.OneGameOneRomPerPlatform = false; break;
                case "frontend": c.Frontend = FrontendTarget.None; break;
                default: c.Filters.OneGameOneRom = false; break;
            }
        }));

        Kept(result).Should().Equal("buzz.cas", "tetris.dsk", "tetris.rom", "tetris_a.cas", "tetris_b.cas");
        result.Items.Should().NotContain(it => it.StatusReason != null && it.StatusReason.Key == "reason.1g1r_other_dat");
    }

    [Fact]
    public async Task DatsOfTwoConventions_ShouldEachKeepTheirGames()
    {
        // A No-Intro MSX DAT goes to MSX too: its names and criteria do not compare with those of TOSEC
        WriteDat("Microsoft - MSX (20250101-000000).dat", "Microsoft - MSX", "No-Intro",
            ("Tetris (Europe).rom", "TETRIS NO-INTRO CART"));
        WriteDat("MSX MSX - Games - [DSK] (TOSEC-v2025-01-15_CM).dat", Dsk, "TOSEC",
            ("Tetris (1987)(Mirrorsoft)(GB).dsk", "TETRIS DISK IMAGE"));
        _tmp.WriteBytes(Path.Combine("src", "tetris_ni.rom"), Data("TETRIS NO-INTRO CART"));
        _tmp.WriteBytes(Path.Combine("src", "tetris.dsk"), Data("TETRIS DISK IMAGE"));

        var result = await SimulateAsync(Config());

        Kept(result).Should().Equal("tetris.dsk", "tetris_ni.rom");
    }

    [Fact]
    public async Task WinnerChosenByHand_ShouldWin_AndTheRecalculationOfTheGameShouldGiveWhatTheRunGives()
    {
        WriteMsxLot();
        var config = Config();
        var first = await SimulateAsync(config);
        var tape = ItemOf(first, "tetris_a.cas");

        // The tape of Tetris chosen by hand in the table: the game of its DAT is recalculated, then decided again
        // between the DATs of the platform
        config.Filters.Manual1G1RWinners[_services.FilterService.SerializeCanonicalGameKey(tape.Parsed)] = "tetris_a.cas";
        var allItems = first.Items.ToList();
        var gameItems = allItems
            .Where(it => _services.FilterService.SerializeCanonicalGameKey(it.Parsed) == _services.FilterService.SerializeCanonicalGameKey(tape.Parsed))
            .ToList();
        _services.Processor.RecalculateGameItems(gameItems, config, first.DatCatalog, allItems);

        Kept(new SortExecutionResult(first.Stats, allItems, [], first.DatCatalog)).Should().Equal("buzz.cas", "tetris_a.cas", "tetris_b.cas");
        var cartridge = ItemOf(first, "tetris.rom");
        cartridge.Status.Should().Be(FileStatus.Excluded);
        cartridge.StatusReason!.Args["dat"].Should().Be(Cas);
        cartridge.EliminationDetail!.Key.Should().Be("reason.1g1r_reason_manual");

        // A new run with the same choice gives the same
        var again = await SimulateAsync(config);
        Kept(again).Should().Equal("buzz.cas", "tetris_a.cas", "tetris_b.cas");

        // The choice removed, the recalculation gives the cartridge back
        config.Filters.Manual1G1RWinners.Clear();
        _services.Processor.RecalculateGameItems(gameItems, config, first.DatCatalog, allItems);
        Kept(new SortExecutionResult(first.Stats, allItems, [], first.DatCatalog)).Should().Equal("buzz.cas", "tetris.rom");
    }

    [Fact]
    public async Task RealSort_ShouldWriteTheGameOnce()
    {
        WriteMsxLot();

        await SimulateAsync(Config(), isDryRun: false);

        Directory.GetFiles(Path.Combine(_dst, "MSX"), "*", SearchOption.AllDirectories)
            .Select(Path.GetFileName)
            .Order(StringComparer.Ordinal)
            .Should().Equal("Buzz Off! (1984)(Electric Software)(GB).cas", "Tetris (1987)(Mirrorsoft)(GB).rom");
    }

    private string Relative(string? path) => Path.GetRelativePath(_dst, path!).Replace('\\', '/');
}
