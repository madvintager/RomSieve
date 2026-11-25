using System.IO;
using System.IO.Hashing;
using System.Text;
using FluentAssertions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using Xunit;

namespace RomSieve.Core.Tests;

/// <summary>
/// The Hobeta extensions of the ZX Spectrum (<c>.$b</c>, <c>.$c</c>, <c>.$0</c>...), files taken out of a TR-DOS disk:
/// the names of the TOSEC <c>[$B]</c> and <c>[Multipart]</c> DATs follow the convention, but their extension made them
/// non-conforming (1,922 games of the TOSEC pack). The files of one program, of different extensions, are of one format.
/// The names are those of the real TOSEC DATs.
/// </summary>
public sealed class HobetaTests : IDisposable
{
    private readonly TosecParser _parser = new();
    private readonly TempDirectoryFixture _temp = new();
    private readonly CoreTestServices _services = new("fr");

    public void Dispose() => _temp.Dispose();

    // Names

    [Fact]
    public void HobetaName_ShouldFollowTheConvention()
    {
        var p = _parser.ParseFilename("Klim Gift (1997)(Omega Hackers Group)(ru).$b");

        p.IsTosecConform.Should().BeTrue();
        p.Title.Should().Be("Klim Gift");
        p.Publisher.Should().Be("Omega Hackers Group");
        p.LanguageCodes.Should().Equal("ru");
        p.Extension.Should().Be(".$b");
    }

    [Theory]
    [InlineData("Mirror (1998)(Art Work Creative Group)(ru)(File 2 of 8).$0", ".$0", 2, 8)]
    [InlineData("Delight (1998)(Virtual Vision Group)(File 2 of 2).$!", ".$!", 2, 2)]
    [InlineData("7th Reality (1996)(Digital Reality)(File 2 of 3).$'", ".$'", 2, 3)]
    public void FileOfAProgram_ShouldBeReadWithItsExtensionAndItsNumber(string name, string extension, int number, int total)
    {
        var p = _parser.ParseFilename(name);

        p.IsTosecConform.Should().BeTrue();
        p.Extension.Should().Be(extension);
        p.DiscNumber.Should().Be(number);
        p.DiscTotal.Should().Be(total);
    }

    [Theory]
    [InlineData("Game (1990)(Pub).$")]
    [InlineData("Game (1990)(Pub).$bb")]
    public void OtherDollarExtension_ShouldStayNonConforming(string name)
    {
        _parser.ParseFilename(name).IsTosecConform.Should().BeFalse();
    }

    [Fact]
    public void CompilationAndUnknownFile_ShouldBeReadWithAHobetaExtension()
    {
        var compilation = _parser.ParseFilename("Cyrus IS Chess (1986)(Intelligent Software) & Cyrus II (1986)(Intelligent Software)-[h Jupiter 77].$b");
        compilation.IsCompilation.Should().BeTrue();
        compilation.Extension.Should().Be(".$b");

        var unknown = _parser.ParseFilename("ZZZ-UNK-tetris.$c");
        unknown.IsTosecConform.Should().BeTrue();
        unknown.Title.Should().Be("ZZZ-UNK-tetris");
    }

    // Format

    [Fact]
    public void HobetaExtensions_ShouldBeOneFormat_RankedAfterTheTapesAndDisks()
    {
        ReleaseScoringService.MediaExtensionOf("Mirror (File 1 of 3).$b").Should().Be(".$");
        ReleaseScoringService.MediaExtensionOf("Mirror (File 2 of 3).$0").Should().Be(".$");
        ReleaseScoringService.MediaExtensionOf("Game.TAP").Should().Be(".tap");

        var hobeta = ReleaseScoringService.MediaFidelityOf("Game.$b");
        hobeta.Should().BeLessThan(ReleaseScoringService.MediaFidelityOf("Game.tap"))
            .And.BeLessThan(ReleaseScoringService.MediaFidelityOf("Game.trd"))
            .And.BeLessThan(ReleaseScoringService.MediaFidelityOf("Game.tzx"));
    }

    // Selection

    private static byte[] Data(string text) => Encoding.UTF8.GetBytes(text);

    private static string Crc(byte[] data) => Crc32.HashToUInt32(data).ToString("x8");

    private static readonly (string Name, byte[] Data)[] MirrorFiles =
    [
        ("Mirror (1998)(Art Work Creative Group)(ru)(File 1 of 3).$b", Data("MIRROR LOADER BASIC")),
        ("Mirror (1998)(Art Work Creative Group)(ru)(File 2 of 3).$0", Data("MIRROR PART ONE CODE")),
        ("Mirror (1998)(Art Work Creative Group)(ru)(File 3 of 3).$1", Data("MIRROR PART TWO CODE"))
    ];

    private string WriteMultipartDat() => _temp.WriteText(
        "multipart.dat",
        $"""
        <?xml version="1.0"?>
        <datafile>
          <header><name>Sinclair ZX Spectrum - Games - [Multipart]</name><description>Test</description><homepage>TOSEC</homepage></header>
          <game name="Mirror (1998)(Art Work Creative Group)(ru)"><description>Mirror (1998)(Art Work Creative Group)(ru)</description>{string.Concat(MirrorFiles.Select(f =>
            $"""<rom name="{f.Name}" size="{f.Data.Length}" crc="{Crc(f.Data)}"/>"""))}</game>
        </datafile>
        """);

    private SortConfig Config(string? datFile, string src, string dst) => new()
    {
        SourceDir = src,
        DestinationDir = dst,
        DatFile = datFile,
        Pattern = "{title}",
        TransferMode = TransferMode.Copy,
        IsolateUnmatched = false,
        Filters = new FilterConfig { OneGameOneRom = true, PriorityLanguages = ["en", "ru"], CompleteMultidiskSetsOnly = true }
    };

    [Fact]
    public async Task ProgramOfSeveralHobetaFiles_ShouldBeWrittenWhole_WithItsDat()
    {
        // The game of the DAT holds the three files: its item stood for the first only, an incomplete set "1/3"
        var dat = WriteMultipartDat();
        var src = _temp.CreateSubdirectory("src_dat");
        for (var i = 0; i < MirrorFiles.Length; i++)
        {
            File.WriteAllBytes(Path.Combine(src, $"part{i}.bin"), MirrorFiles[i].Data);
        }

        var dst = _temp.CreateSubdirectory("dst_dat");
        var result = await _services.Processor.ExecuteAsync(Config(dat, src, dst), isDryRun: false);

        result.Items.Should().NotContain(it => it.Status == FileStatus.Unmatched || it.Status == FileStatus.Excluded);
        Directory.GetFiles(dst, "*", SearchOption.AllDirectories).Select(Path.GetFileName)
            .Should().Contain(MirrorFiles.Select(f => f.Name), "each file is written under the name of its ROM");
    }

    [Fact]
    public async Task ProgramOfSeveralFiles_ShouldBeOneCompleteGame_InTheAuditOfTheCatalog()
    {
        // The game of the catalog took the multi-disk status its ROM names gave, a set of no disk that the complete sets
        // option left out, said to have "no release in the priority languages"
        var demo = Data("DEMO 1996 LOADER");
        var code = Data("DEMO 1996 CODE");
        var dat = _temp.WriteText(
            "multipart_demos.dat",
            $"""
            <?xml version="1.0"?>
            <datafile>
              <header><name>Sinclair ZX Spectrum - Demos - [Multipart]</name><description>Test</description><homepage>TOSEC</homepage></header>
              <game name="1996 (1996)(Enigma)"><description>1996 (1996)(Enigma)</description><rom name="1996 (1996)(Enigma)(File 1 of 2).$b" size="{demo.Length}" crc="{Crc(demo)}"/><rom name="1996 (1996)(Enigma)(File 2 of 2).$c" size="{code.Length}" crc="{Crc(code)}"/></game>
            </datafile>
            """);
        var config = Config(dat, string.Empty, string.Empty);
        config.Filters = new FilterConfig
        {
            OneGameOneRom = true,
            PriorityLanguages = ["fr", "m", "en"],
            PriorityCountries = ["FR", "EU", "WO", "US", "GB"],
            FilterLanguages = true,
            FallbackUnmatchedLanguages = false,
            FilterCountries = true,
            CompleteMultidiskSetsOnly = true,
            SmartMultidiskGrouping = true,
            SpectrumTarget = SpectrumTarget.Zx128
        };

        var report = await _services.Processor.AuditCatalogAsync(config);

        var game = report.Dats.Single().Games.Single();
        game.Status.Should().Be(FileStatus.Valid);
    }

    [Fact]
    public async Task ProgramThatLacksAFile_ShouldBeAnIncompleteGame()
    {
        var dat = WriteMultipartDat();
        var src = _temp.CreateSubdirectory("src_missing");
        File.WriteAllBytes(Path.Combine(src, "part0.bin"), MirrorFiles[0].Data);
        File.WriteAllBytes(Path.Combine(src, "part2.bin"), MirrorFiles[2].Data);

        var result = await _services.Processor.ExecuteAsync(Config(dat, src, _temp.GetFilePath("dst_missing")), isDryRun: true);

        var item = result.Items.Single();
        item.Status.Should().Be(FileStatus.Excluded);
        _services.I18n.Format(item.StatusReason).Should().Be("Jeu incomplet : 2/3 fichiers du DAT trouvés");
    }

    [Fact]
    public async Task ProgramOfSeveralHobetaFiles_ShouldBeOneCompleteGame_WithoutADat()
    {
        // Without a DAT, each file is an item: of different extensions, they are still one edition, hence one complete set
        var src = _temp.CreateSubdirectory("src_nodat");
        foreach (var (name, data) in MirrorFiles)
        {
            File.WriteAllBytes(Path.Combine(src, name), data);
        }

        var result = await _services.Processor.ExecuteAsync(Config(null, src, _temp.GetFilePath("dst_nodat")), isDryRun: true);

        result.Items.Should().HaveCount(3).And.OnlyContain(it => it.Status == FileStatus.Valid);
    }

    [Theory]
    [InlineData("Game (1987)(Pub).tap")]
    [InlineData("Game (1987)(Pub).tzx")]
    public async Task TapeImage_ShouldWinOverTheHobetaFileOfItsGame(string tape)
    {
        // The Hobeta name is the shorter one: it won the last tiebreak, the formats being of the same fidelity
        var src = _temp.CreateSubdirectory($"src_{Path.GetExtension(tape)[1..]}");
        File.WriteAllText(Path.Combine(src, "Game (1987)(Pub).$b"), "HOBETA");
        File.WriteAllText(Path.Combine(src, tape), "TAPE");

        var result = await _services.Processor.ExecuteAsync(Config(null, src, _temp.GetFilePath($"dst_{Path.GetExtension(tape)[1..]}")), isDryRun: true);

        result.Items.Single(it => it.Status == FileStatus.Valid).DisplayName.Should().Be(tape);
        result.Items.Single(it => it.Status != FileStatus.Valid).EliminatedBy.Should().Be(TiebreakCriterion.MediaFidelity);
    }
}
