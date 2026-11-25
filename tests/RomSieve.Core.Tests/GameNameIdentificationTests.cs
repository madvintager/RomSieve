using System.IO;
using System.IO.Hashing;
using System.Text;
using FluentAssertions;
using RomSieve.Core.Models;
using RomSieve.Core.Tests.Fixtures;
using Xunit;

namespace RomSieve.Core.Tests;

/// <summary>
/// A file identified with a DAT game whose ROM name follows no convention takes the release of its game name, with the
/// extension of the ROM: a TOSEC DAT names each game by the convention, but not always its ROMs (<c>lunland</c>,
/// <c>RACE.83P</c>, the IPF of an SPS dump), and the file was non-conforming, neither filtered nor kept, in a sort as in
/// the audit (26,465 games of the TOSEC pack). The file keeps the name of its ROM; a ROM name that follows the convention
/// keeps its own release.
/// </summary>
public sealed class GameNameIdentificationTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();
    private readonly CoreTestServices _services = new("fr");

    public void Dispose() => _temp.Dispose();

    private static byte[] Data(string text) => Encoding.UTF8.GetBytes(text);

    private static string Crc(byte[] data) => Crc32.HashToUInt32(data).ToString("x8");

    private static readonly byte[] LunarLander = Data("LUNAR LANDER BASIC LISTING");
    private static readonly byte[] Race = Data("RACE TI-83 PROGRAM");
    private static readonly byte[] Moktar = Data("MOKTAR IPF FLUX IMAGE");
    private static readonly byte[] NamDisk1 = Data("NAM DISK 1 IPF");
    private static readonly byte[] NamDisk2 = Data("NAM DISK 2 IPF");
    private static readonly byte[] Unnamed = Data("A GAME WITHOUT A TOSEC NAME");
    private static readonly byte[] German = Data("ALPHA GERMAN DISK");

    // A TOSEC DAT: each game by its name, with its ROMs (name, content)
    private string WriteDat(params (string Game, (string Name, byte[] Data)[] Roms)[] games) => _temp.WriteText(
        "dat_" + Guid.NewGuid().ToString("N")[..8] + ".dat",
        $"""
        <?xml version="1.0"?>
        <datafile>
          <header><name>Tandy Radio Shack TRS-80 Model I - Various</name><description>Test</description><homepage>TOSEC</homepage></header>
        {string.Join(Environment.NewLine, games.Select(g =>
            $"""  <game name="{g.Game}"><description>{g.Game}</description>{string.Concat(g.Roms.Select(r =>
                $"""<rom name="{r.Name}" size="{r.Data.Length}" crc="{Crc(r.Data)}"/>"""))}</game>"""))}
        </datafile>
        """);

    private string WriteStandardDat() => WriteDat(
        ("Lunar Lander (1978)(George Graef)[BAS]", [("lunland", LunarLander)]),
        ("Race v1.1 (1998)(Wingbermuehle, Joe)", [("RACE.83P", Race)]),
        ("Aventures de Moktar, Les (1991)(Titus)(FR)[1636]", [("AventuresDeMoktar,Les.ipf", Moktar)]),
        ("Nam 1965-1975 (1991)(Domark)(M4)[0249]", [("'Nam1965-1975_Disk1.ipf", NamDisk1), ("'Nam1965-1975_Disk2.ipf", NamDisk2)]),
        ("lunar lander", [("lander.bas", Unnamed)]),
        ("Alpha (1990)(Publisher)", [("Alpha (1990)(Publisher)(de).dsk", German)]));

    private SortConfig Config(string datFile, params (string Name, byte[] Data)[] files)
    {
        var src = _temp.CreateSubdirectory("src_" + Guid.NewGuid().ToString("N")[..8]);
        foreach (var (name, data) in files)
        {
            File.WriteAllBytes(Path.Combine(src, name), data);
        }

        return new SortConfig
        {
            SourceDir = src,
            DestinationDir = _temp.CreateSubdirectory("dst_" + Guid.NewGuid().ToString("N")[..8]),
            DatFile = datFile,
            Pattern = "{title}",
            TransferMode = TransferMode.Copy,
            IsolateUnmatched = false,
            Filters = new FilterConfig { OneGameOneRom = true, PriorityLanguages = ["en", "fr"], FilterLanguages = true }
        };
    }

    private static ProcessItem Named(IEnumerable<ProcessItem> items, string name) =>
        items.Single(it => it.DisplayName == name);

    [Fact]
    public async Task FreeRomNames_ShouldTakeTheReleaseOfTheirGame_AndKeepTheNameOfTheRom()
    {
        var config = Config(WriteStandardDat(),
            ("lunland", LunarLander), ("RACE.83P", Race), ("AventuresDeMoktar,Les.ipf", Moktar));

        var items = (await _services.Processor.ExecuteAsync(config, isDryRun: true)).Items;

        var lander = Named(items, "lunland");
        lander.Status.Should().Be(FileStatus.Valid);
        lander.Parsed.IsConform.Should().BeTrue();
        (lander.Parsed.Title, lander.Parsed.Publisher, lander.Parsed.Year).Should().Be(("Lunar Lander", "George Graef", "1978"));
        lander.Parsed.Extension.Should().BeEmpty("the ROM has no extension");
        lander.Parsed.RawFilename.Should().Be("Lunar Lander (1978)(George Graef)[BAS]");
        Path.GetFileName(lander.FinalTargetPath).Should().Be("lunland");

        var race = Named(items, "RACE.83P");
        race.Status.Should().Be(FileStatus.Valid);
        (race.Parsed.Title, race.Parsed.Version, race.Parsed.Extension).Should().Be(("Race", "v1.1", ".83P"));
        Path.GetFileName(race.FinalTargetPath).Should().Be("RACE.83P");
        Path.GetFileName(Path.GetDirectoryName(race.FinalTargetPath)).Should().Be("Race", "the pattern reads the release of the game");

        var moktar = Named(items, "AventuresDeMoktar,Les.ipf");
        moktar.Status.Should().Be(FileStatus.Valid);
        moktar.Parsed.CountryCodes.Should().Equal("FR");
        moktar.DatGameName.Should().Be("Aventures de Moktar, Les (1991)(Titus)(FR)[1636]");
    }

    [Fact]
    public async Task GameOfSeveralFreeRoms_ShouldBeOneRelease_WithAllItsFiles()
    {
        var config = Config(WriteStandardDat(), ("'Nam1965-1975_Disk1.ipf", NamDisk1), ("'Nam1965-1975_Disk2.ipf", NamDisk2));

        var items = (await _services.Processor.ExecuteAsync(config, isDryRun: true)).Items;

        var nam = items.Should().ContainSingle(it => it.DatGameName == "Nam 1965-1975 (1991)(Domark)(M4)[0249]").Subject;
        nam.Status.Should().Be(FileStatus.Valid);
        nam.Parsed.Title.Should().Be("Nam 1965-1975");
        nam.RelatedItems.Should().ContainSingle().Which.Parsed.Title.Should().Be("Nam 1965-1975");
        new[] { nam.FinalTargetPath, nam.RelatedItems[0].FinalTargetPath }.Select(Path.GetFileName)
            .Should().BeEquivalentTo("'Nam1965-1975_Disk1.ipf", "'Nam1965-1975_Disk2.ipf");
    }

    [Fact]
    public async Task GameNameThatFollowsNoConventionEither_ShouldLeaveTheFileNonConforming()
    {
        var config = Config(WriteStandardDat(), ("lander.bas", Unnamed));

        var items = (await _services.Processor.ExecuteAsync(config, isDryRun: true)).Items;

        var lander = Named(items, "lander.bas");
        lander.Status.Should().Be(FileStatus.Unmatched);
        lander.Parsed.IsConform.Should().BeFalse();
        lander.DatGameName.Should().Be("lunar lander");
    }

    [Fact]
    public async Task RomNameThatFollowsTheConvention_ShouldKeepItsOwnRelease()
    {
        var config = Config(WriteStandardDat(), ("Alpha (1990)(Publisher)(de).dsk", German));

        var items = (await _services.Processor.ExecuteAsync(config, isDryRun: true)).Items;

        var alpha = Named(items, "Alpha (1990)(Publisher)(de).dsk");
        alpha.Parsed.LanguageCodes.Should().Equal(["de"], "the ROM name says German, the game name nothing");
        alpha.Parsed.RawFilename.Should().Be("Alpha (1990)(Publisher)(de).dsk");
    }

    // The two disks of Interlace Demo 2 of the Enterprise, each of files of several extensions, the first of another
    private static readonly (string Name, byte[] Data)[] InterlaceDisk1 =
        [("ALMA.16", Data("INTERLACE 1 ALMA")), ("CICA.16", Data("INTERLACE 1 CICA")), ("IVIEW.COM", Data("INTERLACE 1 IVIEW"))];

    private static readonly (string Name, byte[] Data)[] InterlaceDisk2 =
        [("IVIEW.COM", Data("INTERLACE 2 IVIEW")), ("ALMA.16", Data("INTERLACE 2 ALMA")), ("CICA.16", Data("INTERLACE 2 CICA"))];

    private const string NavyMoves1 = "Navy Moves (1988)(Dinamic Software)(Part 1 of 2)";
    private const string NavyMoves2 = "Navy Moves (1988)(Dinamic Software)(Part 2 of 2)";

    private static readonly (string Name, byte[] Data)[] NavyMovesPart1 =
        [("NAV.PRG", Data("NAVY 1 PRG")), ("NAV.SCR", Data("NAVY 1 SCR")), (NavyMoves1 + ".COM", Data("NAVY 1 COM"))];

    private static readonly (string Name, byte[] Data)[] NavyMovesPart2 =
        [("NAP", Data("NAVY 2 PRG")), ("NAS", Data("NAVY 2 SCR")), (NavyMoves2 + ".COM", Data("NAVY 2 COM"))];

    private string WriteSetsOfMixedFiles() => WriteDat(
        ("Interlace Demo 2 (2008)(Zozosoft)(Disk 1 of 2)", InterlaceDisk1),
        ("Interlace Demo 2 (2008)(Zozosoft)(Disk 2 of 2)", InterlaceDisk2),
        (NavyMoves1, NavyMovesPart1),
        (NavyMoves2, NavyMovesPart2));

    private static SortConfig CompleteSetsOnly(SortConfig config)
    {
        config.Filters.CompleteMultidiskSetsOnly = true;
        return config;
    }

    [Fact]
    public async Task DisksOfASet_WhoseFirstFilesDiffer_ShouldBeOneCompleteSet()
    {
        // The format of each disk was that of its first file (ALMA.16, IVIEW.COM; NAV.PRG, NAP): two editions, each an
        // incomplete set "1/2"
        var files = InterlaceDisk1.Concat(InterlaceDisk2).Concat(NavyMovesPart1).Concat(NavyMovesPart2)
            .Select((f, i) => ($"file{i:00}{Path.GetExtension(f.Name)}", f.Data)).ToArray();
        var config = CompleteSetsOnly(Config(WriteSetsOfMixedFiles(), files));

        var items = (await _services.Processor.ExecuteAsync(config, isDryRun: true)).Items;

        items.Should().HaveCount(4, "one item per disk, with its other files").And.OnlyContain(it => it.Status == FileStatus.Valid);
        items.Where(it => it.DatGameName!.StartsWith("Interlace", StringComparison.Ordinal))
            .Should().OnlyContain(it => it.Parsed.Extension == ".16", "most of the files of each disk are .16");
        items.Where(it => it.DatGameName!.StartsWith("Navy", StringComparison.Ordinal))
            .Should().OnlyContain(it => it.Parsed.Extension == ".COM", "the file named after the game is a .COM");
    }

    [Fact]
    public async Task DisksOfASet_WhoseFirstFilesDiffer_ShouldBeOneCompleteSet_InTheAuditOfTheCatalog()
    {
        var config = CompleteSetsOnly(Config(WriteSetsOfMixedFiles()));
        config.SourceDir = string.Empty;

        var report = await _services.Processor.AuditCatalogAsync(config);

        report.Dats.Single().Games.Should().HaveCount(4).And.OnlyContain(g => g.Status == FileStatus.Valid);
    }

    [Fact]
    public async Task FormatOfAGameOfSeveralFiles_ShouldNotDependOnTheOrderOfItsFiles()
    {
        const string game = "Interlace Demo 2 (2008)(Zozosoft)(Disk 1 of 2)";
        var reversed = InterlaceDisk1.Reverse().ToArray();

        var first = await _services.Processor.SelectFromCatalogAsync(CatalogOnly(WriteDat((game, InterlaceDisk1))));
        var second = await _services.Processor.SelectFromCatalogAsync(CatalogOnly(WriteDat((game, reversed))));

        first.Items.Single().Parsed.Extension.Should().Be(".16");
        second.Items.Single().Parsed.Extension.Should().Be(".16", "IVIEW.COM comes first, but most files are .16");
    }

    [Fact]
    public async Task FileNamedAfterTheGame_ShouldStandForIt()
    {
        // The uncompressed and compressed releases of an Enterprise conversion: their first files GALAXIAN.PRG and
        // GALAXIAN.BIN decided by their names, in alphabetical order, and kept the compressed one
        const string plain = "Galaxians (1982)(Artic Computing)[h Attus][unreleased][ZX Spectrum]";
        const string compressed = plain + "[EP-Compression]";
        var dat = WriteDat(
            (plain, [("GALAXIAN.PRG", Data("GALAXIANS PRG")), (plain + ".COM", Data("GALAXIANS COM"))]),
            (compressed, [("GALAXIAN.BIN", Data("GALAXIANS BIN")), (compressed + ".COM", Data("GALAXIANS EP COM"))]));

        var config = CatalogOnly(dat);
        config.Filters.ExcludeModifications = false;
        var selection = await _services.Processor.SelectFromCatalogAsync(config);

        var kept = selection.Items.Single(it => it.Status == FileStatus.Valid);
        kept.DatGameName.Should().Be(plain);
        kept.TargetFilename.Should().Be(plain + ".COM", "the file named after the game stands for it");
        selection.Items.Single(it => it.DatGameName == compressed).EliminatedBy.Should().Be(TiebreakCriterion.Name);
    }

    [Fact]
    public async Task ExtensionThatEndsNoTosecName_ShouldNotBeTheFormatOfTheGame()
    {
        // Two .NO_ files of four: the game name with that extension followed no convention, and the game was not sorted
        const string game = "Elite Demo (1990)(Golden Orb Crew)";
        var dat = WriteDat((game,
        [
            ("DATA1_P1", Data("ELITE DATA 1")), ("ELITE.BAS", Data("ELITE BASIC")),
            ("MANDEL1.NO_", Data("ELITE MANDEL 1")), ("MANDEL2.NO_", Data("ELITE MANDEL 2"))
        ]));

        var selection = await _services.Processor.SelectFromCatalogAsync(CatalogOnly(dat));

        var item = selection.Items.Single();
        item.Status.Should().Be(FileStatus.Valid);
        item.Parsed.Extension.Should().Be(".BAS");
    }

    private SortConfig CatalogOnly(string datFile)
    {
        var config = Config(datFile);
        config.SourceDir = string.Empty;
        return config;
    }

    [Fact]
    public async Task SelectionOnTheCatalog_ShouldKeepTheGamesOfFreeRomNames()
    {
        var config = Config(WriteStandardDat());
        config.SourceDir = string.Empty;

        var selection = await _services.Processor.SelectFromCatalogAsync(config);

        var kept = selection.Items.Where(it => it.Status == FileStatus.Valid).Select(it => it.DatGameName).ToList();
        kept.Should().Contain([
            "Lunar Lander (1978)(George Graef)[BAS]",
            "Race v1.1 (1998)(Wingbermuehle, Joe)",
            "Aventures de Moktar, Les (1991)(Titus)(FR)[1636]",
            "Nam 1965-1975 (1991)(Domark)(M4)[0249]"]);
        selection.Items.Single(it => it.DatGameName == "lunar lander").Status.Should().Be(FileStatus.Unmatched);
        selection.Items.Single(it => it.DatGameName == "Nam 1965-1975 (1991)(Domark)(M4)[0249]").RelatedItems.Should().ContainSingle();
    }
}
