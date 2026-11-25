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
/// The TOSEC names of compilations, title by title (<c>A (1988)(Elite) &amp; B (1987)(Elite)-[m Fuzion]</c>), and of
/// the files TOSEC has not identified (<c>ZZZ-UNK-…</c>): they were non-conforming, or a compilation was read up to its
/// last date as one title, with the flags of its last title only. The names are those of the real TOSEC DATs.
/// </summary>
public sealed class CompilationNameTests : IDisposable
{
    private readonly TosecParser _parser = new();
    private readonly TempDirectoryFixture _temp = new();
    private readonly CoreTestServices _services = new("fr");

    public void Dispose() => _temp.Dispose();

    // Unknown files

    [Fact]
    public void UnknownFileWithoutTheMinimalForm_ShouldBeAGameOfItsOwn()
    {
        var p = _parser.ParseFilename("ZZZ-UNK-10.p");

        p.IsTosecConform.Should().BeTrue();
        p.Title.Should().Be("ZZZ-UNK-10");
        p.Publisher.Should().Be("-");
        p.Date.Should().BeEmpty();
        p.Version.Should().BeEmpty();
        p.Extension.Should().Be(".p");
    }

    [Theory]
    [InlineData("ZZZ-UNK-jumpbc_(nl).p", "ZZZ-UNK-jumpbc_(nl)")]
    [InlineData("ZZZ-UNK-explosion#2#games for emulator explosion (1996).dsk", "ZZZ-UNK-explosion#2#games for emulator explosion (1996)")]
    [InlineData("ZZZ-UNK-Main Hall & Beginners Cave (-).dsk", "ZZZ-UNK-Main Hall & Beginners Cave (-)")]
    public void UnknownParenthesis_ShouldStayInTheTitle(string name, string title)
    {
        var p = _parser.ParseFilename(name);

        p.IsTosecConform.Should().BeTrue();
        p.Title.Should().Be(title);
        p.LanguageCodes.Should().BeEmpty();
        p.IsCompilation.Should().BeFalse("an unknown file is never read as a compilation");
    }

    [Fact]
    public void KnownFlagsThatEndAnUnknownName_ShouldBeRead()
    {
        var pd = _parser.ParseFilename("ZZZ-UNK-Choplifter by Jum High (PD).lnx");
        pd.Title.Should().Be("ZZZ-UNK-Choplifter by Jum High");
        pd.Copyright.Should().Be("PD");

        var disk = _parser.ParseFilename("ZZZ-UNK-Ultima II - The Revenge of the Enchantress (alt) (Disk 3 of 3).dsk");
        disk.Title.Should().Be("ZZZ-UNK-Ultima II - The Revenge of the Enchantress (alt)");
        disk.DiscNumber.Should().Be(3);
        disk.DiscTotal.Should().Be(3);

        var image = _parser.ParseFilename("ZZZ-UNK-A-Kusha (y) [unk image format].dim");
        image.Title.Should().Be("ZZZ-UNK-A-Kusha (y)");
        image.MoreInfo.Should().Equal("[unk image format]");

        var overdump = _parser.ParseFilename("ZZZ-UNK-[compil3] Night & Stalker+ [o].dsk");
        overdump.Title.Should().Be("ZZZ-UNK-[compil3] Night & Stalker+");
        overdump.IsOverdump.Should().BeTrue();
    }

    [Fact]
    public void UnknownFileInTheMinimalForm_ShouldBeReadAsBefore()
    {
        var p = _parser.ParseFilename("ZZZ-UNK-Jeux (19xx)(-).dsk");

        p.Title.Should().Be("ZZZ-UNK-Jeux");
        p.Date.Should().Be("19xx");
        p.Publisher.Should().Be("-");
    }

    // Compilations

    [Fact]
    public void Compilation_ShouldBeReadTitleByTitle_WithTheFlagsOfTheImage()
    {
        var p = _parser.ParseFilename("Buggy Boy (1988)(Elite) & Ikari Warriors (1987)(Elite)-[m Fuzion].st");

        p.IsTosecConform.Should().BeTrue();
        p.IsCompilation.Should().BeTrue();
        p.Title.Should().Be("Buggy Boy & Ikari Warriors");
        p.Date.Should().Be("1988", "the most recent title");
        p.Publisher.Should().Be("Elite", "the publisher of every title");
        p.IsModified.Should().BeTrue();
        p.SoftwareMods.Should().Equal("[m Fuzion]");
        p.Extension.Should().Be(".st");
    }

    [Fact]
    public void CompilationThatTheMinimalFormAccepted_ShouldNoLongerTakeItsFirstTitlesIntoTheTitle()
    {
        var p = _parser.ParseFilename("Buggy Boy (1988)(Elite)[No Title Screen] & Tetris (1987)(MirrorSoft).st");

        p.Title.Should().Be("Buggy Boy & Tetris");
        p.Date.Should().Be("1988");
        p.Publisher.Should().Be("-", "the titles have different publishers");
        p.MoreInfo.Should().Equal("[No Title Screen]");
    }

    [Fact]
    public void MediaOfTheImage_ShouldBeThoseAfterTheLastTitle()
    {
        var sides = _parser.ParseFilename(
            "Crush, Crumble And Chomp! (1983)(Epyx)(US) & Gruds In Space (1983)(Sirius Software)(US)-(Side A).dsk");
        sides.Title.Should().Be("Crush, Crumble And Chomp! & Gruds In Space");
        sides.MediaType.Should().Be("Side A");
        sides.CountryCodes.Should().Equal("US");

        var crackerDisk = _parser.ParseFilename(
            "Cougar Force (1990)(CVS)(fr)(Disk 1 of 3)[cr Empire] & Spindizzy Worlds (1989)(Activision)[cr Empire]-[m The Light].st");
        crackerDisk.MediaType.Should().BeNull("the first disk of a game on a cracker's disk is not a disk of the image");
        crackerDisk.DiscNumber.Should().BeNull();
        crackerDisk.IsMultiMedia.Should().BeFalse();
    }

    [Fact]
    public void TitlesOfACompilation_ShouldKeepTheirVersionAndTheirArticle()
    {
        _parser.ParseFilename("Key Perfect v2.0 (19xx)(McCandless, Ken)[cr Mr Electron] & Key Perfect v4.0 (19xx)(McCandless, Ken)[cr Mr Electron].dsk")
            .Should().BeEquivalentTo(new { Title = "Key Perfect v2.0 & Key Perfect v4.0", Date = "19xx", Publisher = "McCandless, Ken" });
        _parser.ParseFilename("Light Corridor, The (1990)(Infogrames) & No Exit (1990)(CVS)-[cr Light].st")
            .Title.Should().Be("The Light Corridor & No Exit");
    }

    [Fact]
    public void LanguagesOfACompilation_ShouldBeThoseOfItsTitles_OnlyWhenEachGivesSome()
    {
        // A title without a language counts as English: the compilation stays admitted as that title would be
        var oneWithout = _parser.ParseFilename("Fernandez Must Die (1988)(Image Works) & Minos (19xx)(Raumer, JP)(fr).st");
        oneWithout.LanguageCodes.Should().BeEmpty();
        oneWithout.Language.Should().BeNull();

        var each = _parser.ParseFilename("Game A (1990)(Pub)(fr) & Game B (1991)(Pub)(de).adf");
        each.LanguageCodes.Should().Equal("M", "fr", "de");
        each.IsMultilingual.Should().BeTrue();
    }

    [Fact]
    public void ContentStatus_ShouldOnlyBeThatOfACompilationWhoseTitlesAllHaveIt()
    {
        var allFree = _parser.ParseFilename("Amiganoid v2.9c (1993)(Digital Illusions)(PD) & Friends (19xx)(Jensen, A.)(AGA)(PD)-[WB].adf");
        allFree.Copyright.Should().Be("PD");
        allFree.System.Should().Be("AGA", "a title for the AGA Amigas needs one for the disk");
        allFree.Title.Should().Be("Amiganoid v2.9c & Friends");

        _parser.ParseFilename("Borrowed Time (1986)(Interplay)[cr Swabian Cracker Association] & Diamond Miner v1.91 (1987-06-16)(Hollfelder, Juergen)(PD)[monochrome].st")
            .Copyright.Should().BeNull("a commercial game is on the disk");

        _parser.ParseFilename("Cataclysm (demo-playable) (1991)(The Fourth Dimension)(GB) & James Pond 2 - Robocod (demo-playable) (199x)(Eclipse)(GB).adf")
            .Demo.Should().Be("demo-playable");
        _parser.ParseFilename("Cataclysm (demo-playable) (1991)(The Fourth Dimension)(GB) & James Pond 2 - Robocod (199x)(Eclipse)(GB).adf")
            .Demo.Should().BeNull();
    }

    [Fact]
    public void BadDumpOfOneTitle_ShouldNotMakeTheImageABadDump()
    {
        var oneTitle = _parser.ParseFilename("Asteroyder (19xx)(T. Akiyama)[b] & Human Fly (1982)(CPU) & Pool v1.5 (19xx)(-).dsk");
        oneTitle.IsBadDump.Should().BeFalse();
        oneTitle.HasBadDumpTitle.Should().BeTrue();
        oneTitle.DumpFlags.Should().Equal("[b]");

        var image = _parser.ParseFilename("Dung Beetles (1982)(Datasoft) & Moon Patrol (19xx)(-)-[b][stop the madness].dsk");
        image.IsBadDump.Should().BeTrue();
        image.HasBadDumpTitle.Should().BeFalse();
    }

    [Theory]
    [InlineData("Spy Vs Spy 1 & 2 (1990)(First Star).dsk", "Spy Vs Spy 1 & 2")]
    [InlineData("Rock & Roll (1990)(Rainbow Arts).adf", "Rock & Roll")]
    [InlineData("Hits (Vol 1) & Hits (Vol 2) (1990)(Pub).adf", "Hits (Vol 1) & Hits (Vol 2)")]
    public void TitleThatHoldsAnAmpersand_ShouldNotBeACompilation(string name, string title)
    {
        var p = _parser.ParseFilename(name);

        p.IsCompilation.Should().BeFalse();
        p.Title.Should().Be(title);
    }

    // Selection

    private async Task<SortExecutionResult> SimulateAsync(params string[] names)
    {
        var src = _temp.CreateSubdirectory($"src{Guid.NewGuid():N}");
        foreach (var name in names)
        {
            File.WriteAllText(Path.Combine(src, name), name);
        }

        return await _services.Processor.ExecuteAsync(
            new SortConfig { SourceDir = src, DestinationDir = _temp.GetFilePath($"dst{Guid.NewGuid():N}"), Filters = Filters() },
            isDryRun: true);
    }

    private static FilterConfig Filters() =>
        new() { OneGameOneRom = true, PriorityLanguages = ["en"], ExcludeModifications = false, ExcludeBadDumps = true };

    [Fact]
    public async Task UnknownFilesAndCompilations_ShouldBeSorted()
    {
        var result = await SimulateAsync(
            "ZZZ-UNK-10.p",
            "Axel's Magic Hammer (19xx)(Core Design) & Switchblade (1989)(Core Design)-[cr Delight].st");

        result.Items.Should().OnlyContain(it => it.Status == FileStatus.Valid);
    }

    [Fact]
    public async Task AlternativesOfACompilation_ShouldBeOneGame()
    {
        var result = await SimulateAsync(
            "Hollywood Poker Pro (1989)(ReLINE Software)[cr Mikel and Nic] & Mission Elevator (1989)(Euro Gold Starline)[cr Deltaforce][t Chaos]-[a].st",
            "Hollywood Poker Pro (1989)(ReLINE Software)[cr Mikel and Nic] & Mission Elevator (1989)(Euro Gold Starline)[cr Deltaforce][t Chaos]-[a2].st");

        result.Items.Where(it => it.Status == FileStatus.Valid).Should().ContainSingle();
    }

    [Fact]
    public async Task CompilationWithABadDumpTitle_ShouldBeKept_ButRankAfterTheSameWithoutOne()
    {
        var alone = await SimulateAsync("Asteroyder (19xx)(T. Akiyama)[b] & Human Fly (1982)(CPU).dsk");
        alone.Items.Single().Status.Should().Be(FileStatus.Valid, "the other titles are good and the disk has no other release");

        var result = await SimulateAsync(
            "Asteroyder (19xx)(T. Akiyama)[b] & Human Fly (1982)(CPU).dsk",
            "Asteroyder (19xx)(T. Akiyama) & Human Fly (1982)(CPU).dsk");
        result.Items.Single(it => it.Status == FileStatus.Valid).DisplayName.Should().Be("Asteroyder (19xx)(T. Akiyama) & Human Fly (1982)(CPU).dsk");
        var loser = result.Items.Single(it => it.Status != FileStatus.Valid);
        loser.EliminatedBy.Should().Be(TiebreakCriterion.GoodDump);
        _services.I18n.Format(loser.EliminationDetail).Should().Be("bon dump vs mauvais dump");
    }

    [Fact]
    public async Task CompilationOfADatNamingTheDiskOfATitle_ShouldNotBeAnIncompleteSet()
    {
        // The DAT game name holds "(Disk 1 of 3)", which made its game a multi-disk set of one disk
        const string game = "Cougar Force (1990)(CVS)(fr)(Disk 1 of 3)[cr Empire] & Spindizzy Worlds (1989)(Activision)[cr Empire]-[m The Light]";
        var data = Encoding.UTF8.GetBytes("COUGAR FORCE AND SPINDIZZY WORLDS");
        var crc = Crc32.HashToUInt32(data).ToString("x8");
        var dat = _temp.WriteText(
            "compilations.dat",
            $"""
            <?xml version="1.0"?>
            <datafile>
              <header><name>Atari ST - Compilations - Games - [ST]</name><description>Test</description><homepage>TOSEC</homepage></header>
              <game name="{SecurityElement.Escape(game)}"><description>{SecurityElement.Escape(game)}</description><rom name="{SecurityElement.Escape(game)}.st" size="{data.Length}" crc="{crc}"/></game>
            </datafile>
            """);
        var src = _temp.CreateSubdirectory("src_dat");
        File.WriteAllBytes(Path.Combine(src, "cougar.st"), data);

        var result = await _services.Processor.ExecuteAsync(
            new SortConfig { SourceDir = src, DestinationDir = _temp.GetFilePath("dst_dat"), DatFile = dat, Filters = Filters() },
            isDryRun: true);

        var item = result.Items.Single();
        item.Status.Should().Be(FileStatus.Valid);
        item.IsMultiMedia.Should().BeFalse();
    }
}
