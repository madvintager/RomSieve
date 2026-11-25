using System.IO.Hashing;
using System.Text;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.Core.Tests;

/// <summary>
/// The targets of a sort for a frontend (<see cref="SortConfig.Frontend"/>): the folder of the platform of each DAT
/// above the pattern, for a single DAT as for a lot (in place of the folder of each DAT), in the case of an existing
/// folder of the destination; a DAT the table does not know keeps its name, with a warning; an Amiga release goes to the
/// folder of its machine; an archive the frontend does not read is reported once per DAT. With it, the playlists read as
/// a game (<see cref="M3uPlacementMode.GameFolder"/>) and the folder per disc game (<see cref="SortConfig.FolderPerDiscGame"/>).
/// </summary>
public sealed class FrontendTargetTests : IDisposable
{
    private const string GameBoy = "Nintendo - Game Boy";
    private const string GameBoyColor = "Nintendo - Game Boy Color";
    private const string Amiga = "Commodore Amiga - Games - [ADF]";
    private const string PlayStation = "Sony - PlayStation";

    private static readonly byte[] Tetris = Encoding.ASCII.GetBytes("TETRIS GB WORLD");
    private static readonly byte[] TetrisColor = Encoding.ASCII.GetBytes("TETRIS GBC WORLD");
    private static readonly byte[] Lemmings = Encoding.ASCII.GetBytes("LEMMINGS DISK");
    private static readonly byte[] Banshee = Encoding.ASCII.GetBytes("BANSHEE AGA DISK");
    private static readonly byte[] Disc1 = Encoding.ASCII.GetBytes("ODYSSEY DISC ONE");
    private static readonly byte[] Disc2 = Encoding.ASCII.GetBytes("ODYSSEY DISC TWO");
    private static readonly byte[] Single = Encoding.ASCII.GetBytes("SINGLE DISC IMAGE");
    private static readonly byte[] Track = Encoding.ASCII.GetBytes("CUE GAME TRACK ONE");
    private static readonly byte[] Cue = Encoding.ASCII.GetBytes("FILE \"Cue Game (USA).bin\" BINARY\r\n  TRACK 01 MODE2/2352\r\n    INDEX 01 00:00:00\r\n");

    private readonly TempDirectoryFixture _tmp = new();
    private readonly CoreTestServices _services = new();
    private readonly string _dats;
    private readonly string _src;
    private readonly string _dst;

    public FrontendTargetTests()
    {
        _dats = _tmp.CreateSubdirectory("dats");
        _src = _tmp.CreateSubdirectory("src");
        _dst = _tmp.GetFilePath("dst");
    }

    public void Dispose() => _tmp.Dispose();

    private static string Rom(string name, byte[] data) =>
        $"""<rom name="{name}" size="{data.Length}" crc="{Crc32.HashToUInt32(data):x8}"/>""";

    private string WriteDat(string fileName, string name, params (string Game, string Roms)[] games) =>
        _tmp.WriteText(Path.Combine("dats", fileName), $"""
            <?xml version="1.0"?>
            <datafile>
            	<header><name>{name}</name><description>{name}</description></header>
            {string.Concat(games.Select(g => $"""
            	<game name="{g.Game}"><description>{g.Game}</description>{g.Roms}</game>

            """))}
            </datafile>
            """);

    private string WriteGameBoy() => WriteDat("gb.dat", GameBoy, ("Tetris (World)", Rom("Tetris (World).gb", Tetris)));

    private string WriteGameBoyColor() => WriteDat("gbc.dat", GameBoyColor, ("Tetris (World)", Rom("Tetris (World).gbc", TetrisColor)));

    private string WriteAmiga() => WriteDat("amiga.dat", Amiga,
        ("Lemmings (1991)(Psygnosis)", Rom("Lemmings (1991)(Psygnosis).adf", Lemmings)),
        ("Banshee (1994)(Core)(AGA)", Rom("Banshee (1994)(Core)(AGA).adf", Banshee)));

    private string WritePlayStation() => WriteDat("psx.dat", PlayStation,
        ("Odyssey (USA) (Disc 1)", Rom("Odyssey (USA) (Disc 1).iso", Disc1)),
        ("Odyssey (USA) (Disc 2)", Rom("Odyssey (USA) (Disc 2).iso", Disc2)),
        ("Single (USA)", Rom("Single (USA).iso", Single)),
        ("Cue Game (USA)", Rom("Cue Game (USA).cue", Cue) + Rom("Cue Game (USA).bin", Track)));

    private void WriteSource(string name, byte[] data) => _tmp.WriteBytes(Path.Combine("src", name), data);

    private void WritePlayStationSources()
    {
        WriteSource("odyssey1.iso", Disc1);
        WriteSource("odyssey2.iso", Disc2);
        WriteSource("single.iso", Single);
        WriteSource("Cue Game (USA).cue", Cue);
        WriteSource("Cue Game (USA).bin", Track);
    }

    private SortConfig Config(string datFile, FrontendTarget frontend, Action<SortConfig>? configure = null)
    {
        var config = new SortConfig
        {
            SourceDir = _src,
            DestinationDir = _dst,
            DatFile = datFile,
            Pattern = "{title}",
            Frontend = frontend
        };
        configure?.Invoke(config);
        return config;
    }

    private async Task<(SortExecutionResult Result, List<LogMessage> Logs)> RunAsync(SortConfig config, bool isDryRun = true)
    {
        var logs = new List<LogMessage>();
        var result = await _services.Processor.ExecuteAsync(config, isDryRun: isDryRun, logProgress: new SynchronousProgress<LogMessage>(logs.Add));
        return (result, logs);
    }

    private string TargetOf(SortExecutionResult result, string sourceName) =>
        Path.GetRelativePath(_dst, result.Items.Single(it => Path.GetFileName(it.SourcePath) == sourceName).FinalTargetPath!).Replace('\\', '/');

    private static int Count(List<LogMessage> logs, string key) => logs.Count(l => l.Message.Key == key);

    // =========================================================================
    // Folder of the platform
    // =========================================================================

    [Theory]
    [InlineData(FrontendTarget.None, "Tetris/Tetris (World).gb")]
    [InlineData(FrontendTarget.Batocera, "gb/Tetris/Tetris (World).gb")]
    [InlineData(FrontendTarget.MiSTer, "GAMEBOY/Tetris/Tetris (World).gb")]
    public async Task SingleDat_ShouldGoUnderTheFolderOfItsPlatform(FrontendTarget frontend, string target)
    {
        var dat = WriteGameBoy();
        WriteSource("tetris.gb", Tetris);

        var (result, logs) = await RunAsync(Config(dat, frontend));

        TargetOf(result, "tetris.gb").Should().Be(target);
        logs.Should().NotContain(l => l.Message.Key.StartsWith("log.frontend_", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task Lot_ShouldTakeThePlatformInPlaceOfTheFolderOfEachDat(bool folderPerDat, bool mirror)
    {
        WriteGameBoy();
        WriteGameBoyColor();
        WriteSource("tetris.gb", Tetris);
        WriteSource("tetris.gbc", TetrisColor);

        var (result, _) = await RunAsync(Config(_dats, FrontendTarget.Batocera, c =>
        {
            c.FolderPerDat = folderPerDat;
            c.DatFolderMirror = mirror;
        }));

        TargetOf(result, "tetris.gb").Should().Be("gb/Tetris/Tetris (World).gb");
        TargetOf(result, "tetris.gbc").Should().Be("gbc/Tetris/Tetris (World).gbc");
    }

    [Fact]
    public async Task Lot_WithoutFrontend_ShouldKeepTheFolderOfEachDat()
    {
        WriteGameBoy();
        WriteGameBoyColor();
        WriteSource("tetris.gb", Tetris);

        var (result, _) = await RunAsync(Config(_dats, FrontendTarget.None));

        TargetOf(result, "tetris.gb").Should().Be($"{GameBoy}/Tetris/Tetris (World).gb");
    }

    [Fact]
    public async Task UnknownDat_ShouldKeepItsNameAsFolder_WithOneWarning()
    {
        var dat = WriteDat("homebrew.dat", "Homebrew - Things",
            ("Alpha (World)", Rom("Alpha (World).gb", Tetris)),
            ("Beta (World)", Rom("Beta (World).gb", TetrisColor)));
        WriteSource("alpha.gb", Tetris);
        WriteSource("beta.gb", TetrisColor);

        var (result, logs) = await RunAsync(Config(dat, FrontendTarget.RetroPie));

        TargetOf(result, "alpha.gb").Should().Be("Homebrew - Things/Alpha/Alpha (World).gb");
        TargetOf(result, "beta.gb").Should().Be("Homebrew - Things/Beta/Beta (World).gb");
        Count(logs, "log.frontend_platform_unknown").Should().Be(1);
    }

    [Fact]
    public async Task PlatformTheFrontendLacks_ShouldKeepTheNameOfTheDat_WithOneWarning()
    {
        var dat = WriteDat("nds.dat", "Nintendo - Nintendo DS", ("Tetris DS (USA)", Rom("Tetris DS (USA).nds", Tetris)));
        WriteSource("tetris.nds", Tetris);

        var (result, logs) = await RunAsync(Config(dat, FrontendTarget.MiSTer));

        TargetOf(result, "tetris.nds").Should().Be("Nintendo - Nintendo DS/Tetris DS/Tetris DS (USA).nds");
        Count(logs, "log.frontend_platform_missing").Should().Be(1);
    }

    [Fact]
    public async Task ExistingFolder_ShouldKeepItsCase_AndANewOneTakeTheCaseOfTheTable()
    {
        var dat = WriteGameBoy();
        WriteSource("tetris.gb", Tetris);
        Directory.CreateDirectory(Path.Combine(_dst, "GameBoy"));

        var (result, _) = await RunAsync(Config(dat, FrontendTarget.MiSTer, c => c.AppendToDestination = true));
        TargetOf(result, "tetris.gb").Should().Be("GameBoy/Tetris/Tetris (World).gb");

        Directory.Delete(Path.Combine(_dst, "GameBoy"));
        (result, _) = await RunAsync(Config(dat, FrontendTarget.MiSTer));
        TargetOf(result, "tetris.gb").Should().Be("GAMEBOY/Tetris/Tetris (World).gb");
    }

    [Fact]
    public async Task RealSort_ShouldWriteIntoTheExistingFolderOfAnotherCase()
    {
        var dat = WriteGameBoy();
        WriteSource("tetris.gb", Tetris);
        Directory.CreateDirectory(Path.Combine(_dst, "gamEboy"));

        await RunAsync(Config(dat, FrontendTarget.MiSTer, c => c.AppendToDestination = true), isDryRun: false);

        File.Exists(Path.Combine(_dst, "gamEboy", "Tetris", "Tetris (World).gb")).Should().BeTrue();
        Directory.GetDirectories(_dst).Select(Path.GetFileName).Should().Equal("gamEboy");
    }

    [Fact]
    public async Task UnmatchedFile_ShouldStayInUnmatched()
    {
        var dat = WriteGameBoy();
        WriteSource("unknown.gb", Encoding.ASCII.GetBytes("NOT IN THE DAT"));

        var (result, _) = await RunAsync(Config(dat, FrontendTarget.Batocera));

        TargetOf(result, "unknown.gb").Should().Be($"{PathOrganizerService.UnmatchedFolderName}/unknown.gb");
    }

    [Fact]
    public async Task RunWithoutDat_ShouldKeepItsTargets_WithOneWarning()
    {
        WriteSource("Tetris (World).gb", Tetris);
        WriteSource("Tetris (Japan).gb", TetrisColor);

        var (result, logs) = await RunAsync(new SortConfig
        {
            SourceDir = _src,
            DestinationDir = _dst,
            Pattern = "{title}",
            NamingConvention = NamingConvention.NoIntro,
            Frontend = FrontendTarget.Batocera
        });

        TargetOf(result, "Tetris (World).gb").Should().Be("Tetris/Tetris (World).gb");
        Count(logs, "log.frontend_no_dat").Should().Be(1);
    }

    [Theory]
    [InlineData(FrontendTarget.Batocera, "amiga500", "amiga1200")]
    [InlineData(FrontendTarget.RetroPie, "amiga", "amiga")]
    [InlineData(FrontendTarget.Recalbox, "amiga600", "amiga1200")]
    [InlineData(FrontendTarget.MiSTer, "Amiga500", "Amiga500")]
    public async Task AmigaRelease_ShouldGoToTheFolderOfItsMachine(FrontendTarget frontend, string ocs, string aga)
    {
        var dat = WriteAmiga();
        WriteSource("lemmings.adf", Lemmings);
        WriteSource("banshee.adf", Banshee);

        var (result, _) = await RunAsync(Config(dat, frontend, c => c.Pattern = string.Empty));

        TargetOf(result, "lemmings.adf").Should().Be($"{ocs}/Lemmings (1991)(Psygnosis).adf");
        TargetOf(result, "banshee.adf").Should().Be($"{aga}/Banshee (1994)(Core)(AGA).adf");
    }

    // =========================================================================
    // Lot: DATs gathered under a platform
    // =========================================================================

    [Fact]
    public async Task DatsOfOnePlatform_ShouldShareItsFolder_TheirCollisionsResolved_AndBeReportedOnce()
    {
        WriteGameBoy();
        WriteDat("gb-private.dat", "Nintendo - Game Boy (Private)",
            ("Tetris (World)", Rom("Tetris (World).gb", TetrisColor)),
            ("Alleyway (World)", Rom("Alleyway (World).gb", Lemmings)));
        WriteSource("tetris.gb", Tetris);
        WriteSource("tetris-private.gb", TetrisColor);
        WriteSource("alleyway.gb", Lemmings);

        var (result, logs) = await RunAsync(Config(_dats, FrontendTarget.MiSTer, c => c.CollisionMode = CollisionMode.Rename));

        var tetris = new[] { TargetOf(result, "tetris.gb"), TargetOf(result, "tetris-private.gb") };
        tetris.Should().BeEquivalentTo("GAMEBOY/Tetris/Tetris (World).gb", "GAMEBOY/Tetris/Tetris (World)_01.gb");
        TargetOf(result, "alleyway.gb").Should().Be("GAMEBOY/Alleyway/Alleyway (World).gb");

        var shared = logs.Where(l => l.Message.Key == "log.frontend_platform_shared").ToList();
        shared.Should().ContainSingle();
        shared[0].Level.Should().Be(LogLevel.Info);
        var arguments = shared[0].Message.Args;
        arguments["folder"].Should().Be("GAMEBOY");
        arguments["count"].Should().Be(2);
        arguments["dats"].Should().Be("Nintendo - Game Boy, Nintendo - Game Boy (Private)");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GamesOfOneTitleFromTwoDatsOfAPlatform_ShouldEachHaveAGameFolder(bool isDryRun)
    {
        // The TOSEC C64 genre DATs a user sorted for MiSTer: one "Boom" in the arcade DAT, another in the misc DAT, both
        // kept by the 1G1R of their DAT, and their four sides written into C64/Boom, which MiSTer showed as one game
        const string arcade = "Commodore C64 - Games - Arcade - [D64]";
        const string misc = "Commodore C64 - Games - Misc - [D64]";
        byte[] Data(string text) => Encoding.ASCII.GetBytes(text);
        WriteDat("c64-arcade.dat", arcade,
            ("Boom (1991)(Brainstorm)(Side A)", Rom("Boom (1991)(Brainstorm)(Side A).d64", Data("BOOM BRAINSTORM A"))),
            ("Boom (1991)(Brainstorm)(Side B)", Rom("Boom (1991)(Brainstorm)(Side B).d64", Data("BOOM BRAINSTORM B"))),
            ("Baby Blues (1990)(Virgin)(Side A)[cr 3AD]", Rom("Baby Blues (1990)(Virgin)(Side A)[cr 3AD].d64", Data("BABY BLUES 3AD A"))),
            ("Baby Blues (1990)(Virgin)(Side B)[cr 3AD]", Rom("Baby Blues (1990)(Virgin)(Side B)[cr 3AD].d64", Data("BABY BLUES 3AD B"))),
            ("Hover (1988)(New Masters)(Side A)", Rom("Hover (1988)(New Masters)(Side A).d64", Data("HOVER SIDE A"))),
            ("Hover (1988)(New Masters)(Side B)", Rom("Hover (1988)(New Masters)(Side B).d64", Data("HOVER SIDE B"))));
        WriteDat("c64-misc.dat", misc,
            ("Boom (1996)(Comgame)(Side A)", Rom("Boom (1996)(Comgame)(Side A).d64", Data("BOOM COMGAME A"))),
            ("Boom (1996)(Comgame)(Side B)", Rom("Boom (1996)(Comgame)(Side B).d64", Data("BOOM COMGAME B"))),
            ("Baby Blues (1990)(Virgin)(Side A)[cr Shadow]", Rom("Baby Blues (1990)(Virgin)(Side A)[cr Shadow].d64", Data("BABY BLUES SHADOW A"))),
            ("Baby Blues (1990)(Virgin)(Side B)[cr Shadow]", Rom("Baby Blues (1990)(Virgin)(Side B)[cr Shadow].d64", Data("BABY BLUES SHADOW B"))));
        foreach (var (name, text) in new[]
        {
            ("brainstorm_a.d64", "BOOM BRAINSTORM A"), ("brainstorm_b.d64", "BOOM BRAINSTORM B"),
            ("comgame_a.d64", "BOOM COMGAME A"), ("comgame_b.d64", "BOOM COMGAME B"),
            ("3ad_a.d64", "BABY BLUES 3AD A"), ("3ad_b.d64", "BABY BLUES 3AD B"),
            ("shadow_a.d64", "BABY BLUES SHADOW A"), ("shadow_b.d64", "BABY BLUES SHADOW B"),
            ("hover_a.d64", "HOVER SIDE A"), ("hover_b.d64", "HOVER SIDE B")
        })
        {
            WriteSource(name, Data(text));
        }

        var (result, logs) = await RunAsync(
            Config(_dats, FrontendTarget.MiSTer, c =>
            {
                c.Pattern = string.Empty;
                c.Filters.ExcludeModifications = false;
            }),
            isDryRun);

        // Each game its folder, told apart by its year and its publisher, then by a number
        TargetOf(result, "brainstorm_a.d64").Should().Be("C64/Boom (1991)(Brainstorm)/Boom (1991)(Brainstorm)(Side A).d64");
        TargetOf(result, "brainstorm_b.d64").Should().Be("C64/Boom (1991)(Brainstorm)/Boom (1991)(Brainstorm)(Side B).d64");
        TargetOf(result, "comgame_a.d64").Should().Be("C64/Boom (1996)(Comgame)/Boom (1996)(Comgame)(Side A).d64");
        TargetOf(result, "comgame_b.d64").Should().Be("C64/Boom (1996)(Comgame)/Boom (1996)(Comgame)(Side B).d64");
        TargetOf(result, "3ad_b.d64").Should().Be("C64/Baby Blues (1990)(Virgin)/Baby Blues (1990)(Virgin)(Side B)[cr 3AD].d64");
        TargetOf(result, "shadow_b.d64").Should().Be("C64/Baby Blues (1990)(Virgin) (2)/Baby Blues (1990)(Virgin)(Side B)[cr Shadow].d64");

        // A game alone in the folder of its title keeps it
        TargetOf(result, "hover_a.d64").Should().Be("C64/Hover/Hover (1988)(New Masters)(Side A).d64");

        var separated = logs.Where(l => l.Message.Key == "log.game_folders_separated").ToList();
        separated.Should().ContainSingle();
        separated[0].Message.Args["count"].Should().Be(2);
        separated[0].Message.Args["folders"].Should().Be("Baby Blues, Boom");

        if (!isDryRun)
        {
            File.Exists(Path.Combine(_dst, "C64", "Boom (1996)(Comgame)", "Boom (1996)(Comgame)(Side B).d64")).Should().BeTrue();
            Directory.Exists(Path.Combine(_dst, "C64", "Boom")).Should().BeFalse();
        }
    }

    [Fact]
    public async Task VersionsOfOneGameKeptWithout1G1R_ShouldStillShareItsFolder()
    {
        WriteDat("c64.dat", "Commodore C64 - Games - Arcade - [D64]",
            ("Boom (1991)(Brainstorm)(Side A)", Rom("Boom (1991)(Brainstorm)(Side A).d64", Tetris)),
            ("Boom (1991)(Brainstorm)(Side B)", Rom("Boom (1991)(Brainstorm)(Side B).d64", TetrisColor)),
            ("Boom (1991)(Brainstorm)(Side A)[a]", Rom("Boom (1991)(Brainstorm)(Side A)[a].d64", Lemmings)),
            ("Boom (1991)(Brainstorm)(Side B)[a]", Rom("Boom (1991)(Brainstorm)(Side B)[a].d64", Banshee)));
        WriteSource("a.d64", Tetris);
        WriteSource("b.d64", TetrisColor);
        WriteSource("a2.d64", Lemmings);
        WriteSource("b2.d64", Banshee);

        var (result, logs) = await RunAsync(Config(_dats, FrontendTarget.MiSTer, c =>
        {
            c.Pattern = string.Empty;
            c.Filters.OneGameOneRom = false;
        }));

        result.Items.Select(it => Path.GetDirectoryName(TargetOf(result, Path.GetFileName(it.SourcePath)))!.Replace('\\', '/'))
            .Should().AllBe("C64/Boom", "the versions of one game are one game: a sort without 1G1R keeps them together");
        Count(logs, "log.game_folders_separated").Should().Be(0);
    }

    [Fact]
    public async Task DatsOfTwoPlatforms_ShouldNotBeReportedAsShared()
    {
        WriteGameBoy();
        WriteGameBoyColor();
        WriteSource("tetris.gb", Tetris);
        WriteSource("tetris.gbc", TetrisColor);

        var (_, logs) = await RunAsync(Config(_dats, FrontendTarget.Batocera));

        Count(logs, "log.frontend_platform_shared").Should().Be(0);
    }

    [Fact]
    public async Task UnknownDatOfALot_ShouldKeepItsName_BesideTheKnownOnes()
    {
        WriteGameBoy();
        WriteDat("homebrew.dat", "Homebrew - Things", ("Alpha (World)", Rom("Alpha (World).gb", TetrisColor)));
        WriteSource("tetris.gb", Tetris);
        WriteSource("alpha.gb", TetrisColor);

        var (result, logs) = await RunAsync(Config(_dats, FrontendTarget.EsDe));

        TargetOf(result, "tetris.gb").Should().Be("gb/Tetris/Tetris (World).gb");
        TargetOf(result, "alpha.gb").Should().Be("Homebrew - Things/Alpha/Alpha (World).gb");
        Count(logs, "log.frontend_platform_unknown").Should().Be(1);
    }

    // =========================================================================
    // Archives
    // =========================================================================

    [Theory]
    [InlineData(FrontendTarget.RetroPie, 1)]
    [InlineData(FrontendTarget.MiSTer, 1)]
    [InlineData(FrontendTarget.EsDe, 0)]
    public async Task ZipMode_ShouldWarnOncePerDat_WhenTheFrontendDoesNotReadZipArchivesThere(FrontendTarget frontend, int warnings)
    {
        var dat = WritePlayStation();
        WriteSource("single.iso", Single);
        WriteSource("odyssey1.iso", Disc1);

        var (result, logs) = await RunAsync(Config(dat, frontend, c => c.TransferMode = TransferMode.Zip));

        result.Items.Where(it => it.Status == FileStatus.Valid).Should().HaveCount(2);
        Count(logs, "log.frontend_archive_unsupported").Should().Be(warnings);
    }

    // =========================================================================
    // Formats
    // =========================================================================

    private static readonly byte[] AlienP00 = Encoding.ASCII.GetBytes("ALIEN PC64 FILE");
    private static readonly byte[] AlienD64 = Encoding.ASCII.GetBytes("ALIEN DISK IMAGE");
    private static readonly byte[] JackP00 = Encoding.ASCII.GetBytes("JACK PC64 FILE");

    private string WriteC64(string format, params (string Game, string File, byte[] Data)[] games) =>
        WriteDat($"c64-{format}.dat", $"Commodore C64 - Games - [{format.ToUpperInvariant()}]",
            [.. games.Select(g => (g.Game, Rom(g.File, g.Data)))]);

    [Theory]
    [InlineData(TransferMode.Copy)]
    [InlineData(TransferMode.Zip)]
    public async Task FormatTheCoreDoesNotLoad_ShouldBeReportedOncePerDat(TransferMode mode)
    {
        // The MiSTer C64 core loads D64, G64, T64, D81, PRG, CRT, REU and TAP, not the PC64 files of the [P00] DATs; in
        // ZIP mode, the format is that of the file inside the archive
        var dat = WriteC64("p00",
            ("Alien (1984)(Argus Press)", "Alien (1984)(Argus Press).p00", AlienP00),
            ("Jack (1985)(Pub)", "Jack (1985)(Pub).p00", JackP00));
        WriteSource("alien.p00", AlienP00);
        WriteSource("jack.p00", JackP00);

        var (result, logs) = await RunAsync(Config(dat, FrontendTarget.MiSTer, c => c.TransferMode = mode));

        result.Items.Where(it => it.Status == FileStatus.Valid).Should().HaveCount(2, "nothing is refused");
        var warning = logs.Should().ContainSingle(l => l.Message.Key == "log.frontend_format_unsupported").Subject;
        (warning.Message.Args["extension"], warning.Message.Args["folder"]).Should().Be((".p00", "C64"));
    }

    [Fact]
    public async Task HobetaFilesOfADat_ShouldBeReportedOnce_AsOneFormat()
    {
        // The MiSTer ZX Spectrum core loads no Hobeta file: .$b and .$c are one format, said once with the first met
        var basic = Encoding.ASCII.GetBytes("KLIM GIFT HOBETA BASIC");
        var code = Encoding.ASCII.GetBytes("POKE MONITOR HOBETA CODE");
        var dat = WriteDat("zx-hobeta.dat", "Sinclair ZX Spectrum - Games - [$B]",
            ("Klim Gift (1997)(Omega Hackers Group)", Rom("Klim Gift (1997)(Omega Hackers Group).$b", basic)),
            ("Poke Monitor (1993)(A. Evdokimov)", Rom("Poke Monitor (1993)(A. Evdokimov).$c", code)));
        WriteSource("klim.$b", basic);
        WriteSource("poke.$c", code);

        var (result, logs) = await RunAsync(Config(dat, FrontendTarget.MiSTer));

        result.Items.Where(it => it.Status == FileStatus.Valid).Should().HaveCount(2);
        var warning = logs.Should().ContainSingle(l => l.Message.Key == "log.frontend_format_unsupported").Subject;
        warning.Message.Args["extension"].Should().BeOneOf(".$b", ".$c");
    }

    [Theory]
    [InlineData(FrontendTarget.MiSTer)]
    [InlineData(FrontendTarget.Batocera)]
    public async Task FormatTheCoreLoads_OrAFormatTheTableDoesNotKnow_ShouldNotBeReported(FrontendTarget frontend)
    {
        var d64 = WriteC64("d64", ("Alien (1984)(Argus Press)", "Alien (1984)(Argus Press).d64", AlienD64));
        WriteSource("alien.d64", AlienD64);

        var (_, logs) = await RunAsync(Config(d64, frontend));

        Count(logs, "log.frontend_format_unsupported").Should().Be(0, "MiSTer loads a D64; Batocera's formats are not known");
    }

    [Fact]
    public async Task ZipMode_ShouldNotWarn_WhenTheFrontendReadsZipArchivesThere()
    {
        var dat = WriteGameBoy();
        WriteSource("tetris.gb", Tetris);

        var (result, logs) = await RunAsync(Config(dat, FrontendTarget.MiSTer, c => c.TransferMode = TransferMode.Zip));

        TargetOf(result, "tetris.gb").Should().Be("GAMEBOY/Tetris/Tetris (World).zip");
        Count(logs, "log.frontend_archive_unsupported").Should().Be(0);
    }

    // =========================================================================
    // Safety
    // =========================================================================

    [Fact]
    public async Task DatNamedToLeaveTheDestination_ShouldStayInside()
    {
        WriteDat("evil.dat", "../../Evil", ("Alpha (World)", Rom("Alpha (World).gb", Tetris)));
        WriteDat("purged.dat", "_purged", ("Beta (World)", Rom("Beta (World).gb", TetrisColor)));
        WriteSource("alpha.gb", Tetris);
        WriteSource("beta.gb", TetrisColor);

        var (result, _) = await RunAsync(Config(_dats, FrontendTarget.Batocera));

        foreach (var item in result.Items)
        {
            PathOrganizerService.IsInsideDirectory(item.FinalTargetPath!, _dst).Should().BeTrue(item.FinalTargetPath);
        }

        TargetOf(result, "beta.gb").Should().StartWith("_purged_/");
    }

    [Fact]
    public void PlatformFolder_ShouldBeSanitizedAndGuarded_AndGiveTheDatFolderOfThePatchedVersions()
    {
        var organizer = _services.Organizer;
        var parsed = _services.NoIntroParser.ParseNoIntroFilename("Tetris (World).gb");
        var config = new SortConfig
        {
            SourceDir = _src,
            DestinationDir = _dst,
            Pattern = "{title}",
            PatchedPattern = "Patched/{dat_folder}"
        };

        string Relative(string path) => Path.GetRelativePath(_dst, path).Replace('\\', '/');

        Relative(organizer.BuildTargetPath(parsed, "Tetris (World).gb", config, dat: new DatPlacement(GameBoy, PlatformFolder: "gb")))
            .Should().Be("gb/Tetris/Tetris (World).gb");
        Relative(organizer.BuildTargetPath(parsed, "Tetris (World).gb", config, dat: new DatPlacement(GameBoy, PlatformFolder: "a/b")))
            .Should().Be("a-b/Tetris/Tetris (World).gb");
        Relative(organizer.BuildTargetPath(parsed, "Tetris (World).gb", config, dat: new DatPlacement(GameBoy, PlatformFolder: "_purged")))
            .Should().Be("_purged_/Tetris/Tetris (World).gb");
        Relative(organizer.BuildTargetPath(parsed, "Tetris (World) [T-En].gb", config, dat: new DatPlacement(GameBoy, PlatformFolder: "gb"), patched: true))
            .Should().Be("Patched/gb/Tetris (World) [T-En].gb");
    }

    // =========================================================================
    // Playlists read as a game, folder per disc game
    // =========================================================================

    [Fact]
    public async Task GameFolderPlaylist_ShouldBeInAFolderOfItsOwnName()
    {
        var dat = WritePlayStation();
        WritePlayStationSources();

        var (result, _) = await RunAsync(Config(dat, FrontendTarget.EsDe, c =>
        {
            c.Pattern = string.Empty;
            c.GenerateM3u = true;
            c.M3uPlacement = M3uPlacementMode.GameFolder;
        }), isDryRun: false);

        TargetOf(result, "odyssey1.iso").Should().Be("psx/Odyssey (USA).m3u/Odyssey (USA) (Disc 1).iso");
        TargetOf(result, "odyssey2.iso").Should().Be("psx/Odyssey (USA).m3u/Odyssey (USA) (Disc 2).iso");
        TargetOf(result, "single.iso").Should().Be("psx/Single (USA).iso");

        var playlist = Path.Combine(_dst, "psx", "Odyssey (USA).m3u", "Odyssey (USA).m3u");
        File.ReadAllText(playlist).Should().Be("Odyssey (USA) (Disc 1).iso\nOdyssey (USA) (Disc 2).iso\n");
        Directory.GetFiles(Path.Combine(_dst, "psx"), "*.m3u").Should().BeEmpty("the playlist is in the folder of the game");
    }

    [Fact]
    public async Task GameFolderPlaylist_ShouldNeverBeRenamed_AnExistingOneBeingKept()
    {
        var dat = WritePlayStation();
        WritePlayStationSources();
        var existing = _tmp.WriteText(Path.Combine("dst", "psx", "Odyssey (USA).m3u", "Odyssey (USA).m3u"), "kept\n");

        var (_, logs) = await RunAsync(Config(dat, FrontendTarget.EsDe, c =>
        {
            c.Pattern = string.Empty;
            c.GenerateM3u = true;
            c.M3uPlacement = M3uPlacementMode.GameFolder;
            c.CollisionMode = CollisionMode.Rename;
            c.AppendToDestination = true;
        }), isDryRun: false);

        File.ReadAllText(existing).Should().Be("kept\n");
        Directory.GetFiles(Path.GetDirectoryName(existing)!, "*.m3u").Should().Equal(existing);
        Count(logs, "log.m3u_skipped_existing").Should().Be(1);
    }

    [Fact]
    public async Task GameFolderPlaylist_ShouldBeUndoneWithItsDiscs()
    {
        var dat = WritePlayStation();
        WritePlayStationSources();
        var crcCache = new CrcCacheService(_tmp.GetFilePath(Path.Combine("cache", "crc_cache.json")));
        var journal = new OperationJournalService(_tmp.GetFilePath("journals"), _services.ChecksumService, crcCache);
        var processor = new SortProcessorService(
            _services.ChecksumService, _services.DatService, _services.NoIntroParser, _services.FilterService,
            _services.Organizer, _services.I18n, _services.OpticalCompanionService, _services.MameParser, _services.Patches,
            crcCache, _services.PatchLinks, _services.Frontends, journal);

        await processor.ExecuteAsync(Config(dat, FrontendTarget.EsDe, c =>
        {
            c.Pattern = string.Empty;
            c.GenerateM3u = true;
            c.M3uPlacement = M3uPlacementMode.GameFolder;
        }), isDryRun: false);
        var game = Path.Combine(_dst, "psx", "Odyssey (USA).m3u");
        File.Exists(Path.Combine(game, "Odyssey (USA).m3u")).Should().BeTrue();

        var report = await journal.UndoAsync(journal.FindLastUndoableJournal()!.Path);

        report.Issues.Should().BeEmpty();
        File.Exists(Path.Combine(game, "Odyssey (USA).m3u")).Should().BeFalse();
        File.Exists(Path.Combine(game, "Odyssey (USA) (Disc 1).iso")).Should().BeFalse();
        File.Exists(Path.Combine(_src, "odyssey1.iso")).Should().BeTrue("a copy leaves its source");
    }

    [Theory]
    [InlineData(M3uPlacementMode.Parent, "psx/Odyssey/Odyssey (USA) (Disc 1).iso")]
    [InlineData(M3uPlacementMode.ParentHidden, "psx/.Odyssey/Odyssey (USA) (Disc 1).iso")]
    [InlineData(M3uPlacementMode.Subfolder, "psx/Odyssey/Odyssey (USA) (Disc 1).iso")]
    public async Task OtherPlacements_ShouldKeepTheTitleFolder(M3uPlacementMode placement, string target)
    {
        var dat = WritePlayStation();
        WritePlayStationSources();

        var (result, _) = await RunAsync(Config(dat, FrontendTarget.EsDe, c =>
        {
            c.Pattern = string.Empty;
            c.GenerateM3u = true;
            c.M3uPlacement = placement;
        }));

        TargetOf(result, "odyssey1.iso").Should().Be(target);
    }

    [Theory]
    [InlineData(true, "PSX/Single/Single (USA).iso", "PSX/Cue Game/Cue Game (USA).cue")]
    [InlineData(false, "PSX/Single (USA).iso", "PSX/Cue Game (USA).cue")]
    public async Task FolderPerDiscGame_ShouldPutEveryDiscGameInAFolder(bool folderPerDiscGame, string single, string cue)
    {
        var dat = WritePlayStation();
        WritePlayStationSources();

        var (result, _) = await RunAsync(Config(dat, FrontendTarget.MiSTer, c =>
        {
            c.Pattern = string.Empty;
            c.FolderPerDiscGame = folderPerDiscGame;
            c.SubfolderMultidisk = true;
        }));

        TargetOf(result, "single.iso").Should().Be(single);
        TargetOf(result, "Cue Game (USA).cue").Should().Be(cue);
        var track = result.Items.Single(it => Path.GetFileName(it.SourcePath) == "Cue Game (USA).cue").RelatedItems.Single();
        Path.GetDirectoryName(track.FinalTargetPath).Should().Be(Path.GetDirectoryName(Path.Combine(_dst, cue)));
        TargetOf(result, "odyssey1.iso").Should().Be("PSX/Odyssey/Odyssey (USA) (Disc 1).iso");
    }

    [Fact]
    public async Task FolderPerDiscGame_ShouldLeaveTheOtherFilesAlone_WithOrWithoutFrontend()
    {
        var dat = WriteGameBoy();
        WriteSource("tetris.gb", Tetris);

        var (result, _) = await RunAsync(Config(dat, FrontendTarget.None, c =>
        {
            c.Pattern = string.Empty;
            c.FolderPerDiscGame = true;
        }));

        TargetOf(result, "tetris.gb").Should().Be("Tetris (World).gb");
    }

    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
