using System.IO;
using System.IO.Hashing;
using System.Security;
using System.Text;
using FluentAssertions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using Xunit;

namespace RomSieve.Core.Tests;

/// <summary>
/// The other numberings of a medium in the TOSEC names: a file of a program in several files (<c>File 1 of 3</c>), a disk
/// of an unknown total (<c>Disk 1 of y</c>), a disk numbered by a letter (<c>Disk A</c>, <c>Disk B Side 1</c>), a side
/// numbered among the sides of a tape (<c>Side 1 of 2</c>). The files of such a set shared one release, of which the 1G1R
/// kept one file (508 parts of sets lost in the TOSEC pack); each is now a medium of its set.
/// </summary>
public sealed class OtherMediaNumberingTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();
    private readonly CoreTestServices _services = new("fr");
    private readonly TosecParser _parser = new();

    public void Dispose() => _temp.Dispose();

    // Real names of the TOSEC pack
    [Theory]
    [InlineData("Novaterm v9.5 (1993-04-01)(Rossi, Nick)(File 1 of 3).d64", "File 1 of 3", 1, 3)]
    [InlineData("Quadra (1990)(Mike White)(PD)(File 7 of 7).prg", "File 7 of 7", 7, 7)]
    [InlineData("Explora - Time run (1988)(Infomedia)(fr)(Disk 1 of y).adf", "Disk 1 of y", 1, null)]
    [InlineData("Nheredia (20xx)(ESP Soft)(ES)(Disk B).dsk", "Disk B", 2, null)]
    [InlineData("Black Belt (1984)(Earthware Computer Services)(II+)(Disk A)[cr The Tiger].dsk", "Disk A", 1, null)]
    [InlineData("Reading Workshop - Running Free (1987)(Scott, Foresman & Company)(II+)(Disk B Side 1)[64K].dsk", "Disk B Side 1", 2, null)]
    [InlineData("BBC Bonanza (1987)(Audiogenic)(Side 2 of 2)[h TSTH].ssd", "Side 2 of 2", 2, 2)]
    public void OtherNumberings_ShouldBeTheMediumOfTheRelease(string filename, string media, int disk, int? total)
    {
        var p = _parser.ParseFilename(filename);

        p.IsTosecConform.Should().BeTrue();
        (p.MediaType, p.DiscNumber, p.DiscTotal).Should().Be((media, disk, total));
        p.IsMultiMedia.Should().BeTrue();
        MultiDiskEvaluator.ExtractDiskNumber(p).Should().Be(disk);
    }

    [Fact]
    public void NumberingBeforeTheMedium_ShouldStillGiveTheLanguage_AndASideItsSide()
    {
        _parser.ParseFilename("Explora - Time run (1988)(Infomedia)(fr)(Disk 1 of y).adf").LanguageCodes.Should().Equal("fr");

        var sideOne = _parser.ParseFilename("Reading Workshop - Running Free (1987)(Scott, Foresman & Company)(II+)(Disk B Side 1)[64K].dsk");
        MultiDiskEvaluator.ExtractSide(sideOne).Should().Be("1");
        EditionSides.PartOf(sideOne).Should().Be(2);
    }

    // A Roman numeral, a label after a medium, a parenthesis that only starts like a medium
    [Theory]
    [InlineData("Music Theory Flash Cards (1984-10-02)(Electronic Courseware Systems)(II+)(US)(Disk II).dsk", null, null)]
    [InlineData("Music Theory Flash Cards (1984-10-02)(Electronic Courseware Systems)(II+)(US)(Disk I).dsk", null, null)]
    [InlineData("Usagina Panic (19xx)(Softec)(JP)(Disk 1 of 3)(Disc A).dsk", "Disk 1 of 3", "(Disc A)")]
    [InlineData("Dungeon Buster Explores (1990)(Great)(JP)(Disk S - System).dsk", null, null)]
    public void OtherParentheses_ShouldNotBeAMedium(string filename, string? media, string? discLabel)
    {
        var p = _parser.ParseFilename(filename);

        (p.MediaType, p.DiscLabel).Should().Be((media, discLabel));
    }

    [Theory]
    [InlineData("Novaterm v9.5 (1993-04-01)(Rossi, Nick)(File 1 of 3)", true)]
    [InlineData("BBC Bonanza (1987)(Audiogenic)(Side 1 of 2)", true)]
    [InlineData("Explora - Time run (1988)(Infomedia)(fr)(Disk 1 of y)", true)]
    [InlineData("Nheredia (20xx)(ESP Soft)(ES)(Disk B)", true)]
    [InlineData("Reading Workshop - Running Free (1987)(Scott, Foresman & Company)(II+)(Disk A Side 1)", true)]
    [InlineData("Music Theory Flash Cards (1984-10-02)(Electronic Courseware Systems)(II+)(US)(Disk II)", false)]
    [InlineData("Dungeon Buster Explores (1990)(Great)(JP)(Disk S - System)", false)]
    [InlineData("Novaterm v9.5 (1993-04-01)(Rossi, Nick)", false)]
    public void DatGame_ShouldTellTheSameMediaAsTheParser(string name, bool isMultidisk)
    {
        new DatGame { Name = name }.IsMultidisk.Should().Be(isMultidisk);
    }

    // ---------------------------------------------------------------------------------------------------------------
    // A sort: every file of each set is kept, one set by a letter is told from a set by a number, a set lacking a file
    // is incomplete
    // ---------------------------------------------------------------------------------------------------------------

    private static readonly string[] Sets =
    [
        "Novaterm v9.5 (1993-04-01)(Rossi, Nick)(File 1 of 3).d64",
        "Novaterm v9.5 (1993-04-01)(Rossi, Nick)(File 2 of 3).d64",
        "Novaterm v9.5 (1993-04-01)(Rossi, Nick)(File 3 of 3).d64",
        "Black Belt (1984)(Earthware Computer Services)(II+)(Disk A)[cr The Tiger].dsk",
        "Black Belt (1984)(Earthware Computer Services)(II+)(Disk B)[cr The Tiger].dsk",
        "Reading Workshop - Running Free (1987)(Scott, Foresman & Company)(II+)(Disk A Side 1)[64K].dsk",
        "Reading Workshop - Running Free (1987)(Scott, Foresman & Company)(II+)(Disk A Side 2)[64K].dsk",
        "Reading Workshop - Running Free (1987)(Scott, Foresman & Company)(II+)(Disk B Side 1)[64K].dsk",
        "Reading Workshop - Running Free (1987)(Scott, Foresman & Company)(II+)(Disk B Side 2)[64K].dsk",
        "BBC Bonanza (1987)(Audiogenic)(Side 1 of 2)[h TSTH].ssd",
        "BBC Bonanza (1987)(Audiogenic)(Side 2 of 2)[h TSTH].ssd",
        "Video Toaster v4.04 (199x)(NewTek)(Disk 1 of y)[HD].adf",
        "Video Toaster v4.04 (199x)(NewTek)(Disk 2 of y)[HD].adf",
    ];

    // A TOSEC DAT of one ROM per game, each with the CRC32 of its content (its name), the names escaped for the XML
    private string WriteDat(string[] files) => _temp.WriteText(
        "set_" + Guid.NewGuid().ToString("N")[..8] + ".dat",
        $"""
        <?xml version="1.0"?>
        <datafile>
          <header><name>Test set</name><description>Test set</description><homepage>TOSEC</homepage></header>
        {string.Join(Environment.NewLine, files.Select(name =>
        {
            var game = SecurityElement.Escape(Path.GetFileNameWithoutExtension(name));
            var data = Encoding.UTF8.GetBytes(name);
            return $"""  <game name="{game}"><description>{game}</description><rom name="{SecurityElement.Escape(name)}" size="{data.Length}" crc="{Crc32.HashToUInt32(data):x8}"/></game>""";
        }))}
        </datafile>
        """);

    private SortConfig Config(string[] files)
    {
        var src = _temp.CreateSubdirectory("src_" + Guid.NewGuid().ToString("N")[..8]);
        foreach (var name in files)
        {
            File.WriteAllBytes(Path.Combine(src, name), Encoding.UTF8.GetBytes(name));
        }

        return new SortConfig
        {
            SourceDir = src,
            DestinationDir = _temp.CreateSubdirectory("dst_" + Guid.NewGuid().ToString("N")[..8]),
            DatFile = WriteDat(files),
            NamingConvention = NamingConvention.Tosec,
            Pattern = "{title}/",
            TransferMode = TransferMode.Copy,
            Filters = new FilterConfig
            {
                OneGameOneRom = true,
                PriorityLanguages = ["en"],
                ExcludeModifications = true,
                IgnoreModificationsInPriority = true,
                CompleteMultidiskSetsOnly = true,
                SmartMultidiskGrouping = true
            }
        };
    }

    [Fact]
    public async Task EveryFileOfASetOfAnotherNumbering_ShouldBeKept()
    {
        var items = (await _services.Processor.ExecuteAsync(Config(Sets), isDryRun: true)).Items;

        items.Where(it => it.Status == FileStatus.Valid).Select(it => it.DisplayName)
            .Should().BeEquivalentTo(Sets, "each file is a medium of its set, which the 1G1R keeps whole");
    }

    [Fact]
    public async Task SetOfFilesLackingOne_ShouldBeIncomplete()
    {
        string[] files = [Sets[0], Sets[2]];

        var items = (await _services.Processor.ExecuteAsync(Config(files), isDryRun: true)).Items;

        items.Should().OnlyContain(it => it.Status == FileStatus.Excluded);
        items.Select(it => it.StatusReason!.Key).Should().AllBe("reason.incomplete_multidisk_set");
    }
}
