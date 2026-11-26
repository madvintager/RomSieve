using System.IO.Hashing;
using System.Security;
using System.Text;
using FluentAssertions;
using RomSieve.Core.Models;
using RomSieve.Core.Tests.Fixtures;
using Xunit;

namespace RomSieve.Core.Tests;

/// <summary>
/// A game whose releases are all incomplete sets, with the complete sets option: it is excluded with the reason of its
/// completeness, before the languages, the countries and their fallbacks. A file its DAT game calls a disk of a set, but
/// whose name gives no disk number (<c>Wingding Mix (19xx)(Disk 1 of 2)[XXX]</c>, the disk read as the publisher),
/// escapes the multi-disk evaluation: it was excluded as having "no release in the priority languages", or kept by their
/// fallback. The names are those of the real TOSEC DATs.
/// </summary>
public sealed class IncompleteReleaseReasonTests : IDisposable
{
    private readonly TempDirectoryFixture _temp = new();
    private readonly CoreTestServices _services = new("fr");

    public void Dispose() => _temp.Dispose();

    private const string Wingding = "Wingding Mix (19xx)(Disk 1 of 2)[XXX]";

    private string WriteDat(params string[] games) => _temp.WriteText(
        $"dat_{Guid.NewGuid():N}.dat",
        $"""
        <?xml version="1.0"?>
        <datafile>
          <header><name>Commodore C64 - Music - [D64]</name><description>Test</description><homepage>TOSEC</homepage></header>
        {string.Concat(games.Select(game =>
        {
            var data = Encoding.UTF8.GetBytes(game);
            var name = SecurityElement.Escape(game);
            return $"""  <game name="{name}"><description>{name}</description><rom name="{name}.d64" size="{data.Length}" crc="{Crc32.HashToUInt32(data):x8}"/></game>""";
        }))}
        </datafile>
        """);

    private async Task<CatalogSelectionResult> SelectAsync(string dat, Action<FilterConfig>? configure = null)
    {
        var filters = new FilterConfig
        {
            OneGameOneRom = true,
            PriorityLanguages = ["fr", "en"],
            FilterLanguages = true,
            FallbackUnmatchedLanguages = false,
            CompleteMultidiskSetsOnly = true
        };
        configure?.Invoke(filters);
        return await _services.Processor.SelectFromCatalogAsync(
            new SortConfig { SourceDir = string.Empty, DestinationDir = string.Empty, DatFile = dat, Pattern = "{title}", Filters = filters });
    }

    private string Reason(ProcessItem item) => _services.I18n.Format(item.StatusReason);

    [Fact]
    public async Task DiskWithoutANumber_ShouldBeExcludedForItsCompleteness_NotForTheLanguages()
    {
        var item = (await SelectAsync(WriteDat(Wingding))).Items.Single();

        item.Status.Should().Be(FileStatus.Excluded);
        item.StatusReason!.Key.Should().Be("reason.multidisk_without_number");
        Reason(item).Should().Be("Disque d'un set multi-disquettes (d'après le DAT) dont le nom ne donne pas le numéro");
        item.Is1G1RWinner.Should().BeFalse();
    }

    [Fact]
    public async Task FallbackOfTheLanguages_ShouldNotKeepAnIncompleteSet()
    {
        var item = (await SelectAsync(WriteDat(Wingding), f => f.FallbackUnmatchedLanguages = true)).Items.Single();

        item.Status.Should().Be(FileStatus.Excluded, "the fallback chose among the incomplete sets");
        item.StatusReason!.Key.Should().Be("reason.multidisk_without_number");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CountryFirst_ShouldExcludeForTheCompletenessToo(bool fallbackCountries)
    {
        var item = (await SelectAsync(WriteDat(Wingding), f =>
        {
            f.RegionPriorityMode = RegionPriorityMode.CountryFirst;
            f.PriorityCountries = ["FR", "WO"];
            f.FilterCountries = true;
            f.FallbackUnmatchedCountries = fallbackCountries;
        })).Items.Single();

        item.Status.Should().Be(FileStatus.Excluded);
        item.StatusReason!.Key.Should().Be("reason.multidisk_without_number");
    }

    [Fact]
    public async Task WithoutTheCompleteSetsOption_TheDiskShouldStayKept()
    {
        var item = (await SelectAsync(WriteDat(Wingding), f => f.CompleteMultidiskSetsOnly = false)).Items.Single();

        item.Status.Should().Be(FileStatus.Valid);
    }

    [Fact]
    public async Task NumberedDiskOfAnIncompleteSet_ShouldKeepItsReason()
    {
        // The multi-disk evaluation counts the numbered disks: it excludes this one first, as before
        var item = (await SelectAsync(WriteDat("Game (1990)(Pub)(Disk 1 of 2)"))).Items.Single();

        item.Status.Should().Be(FileStatus.Excluded);
        Reason(item).Should().Be("Set multi-disquettes incomplet (1/2 disques trouvés)");
    }

    [Fact]
    public async Task CompleteSet_ShouldStillWinOverAnIncompleteOne()
    {
        var result = await SelectAsync(WriteDat(
            "Game (1990)(Pub)(Disk 1 of 2)", "Game (1990)(Pub)(Disk 2 of 2)", "Game (1990)(Pub)(Disk 1 of 2)[a]"));

        result.Items.Where(it => it.Status == FileStatus.Valid).Select(it => it.DatGameName)
            .Should().BeEquivalentTo("Game (1990)(Pub)(Disk 1 of 2)", "Game (1990)(Pub)(Disk 2 of 2)");
        result.Items.Single(it => it.DatGameName == "Game (1990)(Pub)(Disk 1 of 2)[a]").Status.Should().Be(FileStatus.Excluded);
    }
}
