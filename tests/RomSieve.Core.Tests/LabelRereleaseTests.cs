using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.Core.Tests;

/// <summary>
/// The original of a TOSEC game over the later re-release of a label that only re-released the games of others
/// (<see cref="TosecWorkSplitter.ReissueOnlyLabels"/>, <see cref="RankedRelease.IsLaterLabelRerelease"/>): the 1G1R kept
/// the Encore Dragon's Lair of 1990 in place of the Software Projects one of 1986, as the most recent. The labels that
/// also published games of their own keep the order of the date, a less modified dump still wins, and a game of labels
/// alone is ranked as before. The names are those of the real TOSEC DATs.
/// </summary>
public sealed class LabelRereleaseTests : IDisposable
{
    private readonly TempDirectoryFixture _tmp = new();
    private readonly CoreTestServices _services = new();

    public void Dispose() => _tmp.Dispose();

    private async Task<SortExecutionResult> SimulateAsync(params string[] names)
    {
        var src = _tmp.CreateSubdirectory($"src{Guid.NewGuid():N}");
        foreach (var name in names)
        {
            File.WriteAllText(Path.Combine(src, name), name);
        }

        return await _services.Processor.ExecuteAsync(
            new SortConfig
            {
                SourceDir = src,
                DestinationDir = _tmp.GetFilePath($"dst{Guid.NewGuid():N}"),
                Filters = new FilterConfig { OneGameOneRom = true, PriorityLanguages = ["en"] }
            },
            isDryRun: true);
    }

    private static string[] Kept(SortExecutionResult result) =>
        [.. result.Items.Where(it => it.Status == FileStatus.Valid).Select(it => it.DisplayName)];

    [Theory]
    [InlineData("Dragon's Lair (1986)(Software Projects).tzx", "Dragon's Lair (1990)(Encore).tzx", "Encore")]
    [InlineData("After Burner (1988)(Activision)(Side A).tap", "After Burner (1990)(Hit Squad)(Side A).tap", "Hit Squad")]
    [InlineData("Harrier Attack! (1983)(Durell)(16K).tzx", "Harrier Attack! (1986)(2.99 Classics)(16K).tzx", "2.99 Classics")]
    [InlineData("Steve Davis Snooker (1985)(CDS).uef", "Steve Davis Snooker (1988)(Blue Ribbon).uef", "Blue Ribbon")]
    [InlineData("Ikari Warriors (1988)(Firebird).tzx", "Ikari Warriors (1990)(Encore).tzx", "Encore")]
    [InlineData("Strike Force Harrier (1988)(Mirrorsoft)[2312].ipf", "Strike Force Harrier (1991)(Mirror Image)[budget][2005].ipf", "Mirror Image")]
    public async Task Original_ShouldWinOverTheLaterRereleaseOfALabel(string original, string rerelease, string label)
    {
        var result = await SimulateAsync(rerelease, original);

        Kept(result).Should().Equal(original);
        var loser = result.Items.Single(it => it.DisplayName == rerelease);
        loser.EliminatedBy.Should().Be(TiebreakCriterion.OriginalRelease);
        loser.EliminationDetail!.Key.Should().Be("reason.1g1r_reason_original_over_rerelease");
        loser.EliminationDetail.Args["tag"].Should().Be(label);
    }

    [Fact]
    public async Task LabelThatAlsoPublishedGamesOfItsOwn_ShouldKeepTheOrderOfTheDate()
    {
        // Cult Games published its own Striker, which the date kept, rather than a magazine's of 1985
        var result = await SimulateAsync("Striker (1985)(Computer Gamer).tap", "Striker (1989)(Cult Games).tap");

        Kept(result).Should().Equal("Striker (1989)(Cult Games).tap");
    }

    [Fact]
    public async Task LessModifiedRerelease_ShouldStillWinOverACrackedOriginal()
    {
        var result = await SimulateAsync("Turbo Esprit (1986)(Durell)[cr Bitman].tzx", "Turbo Esprit (1988)(Encore).tzx");

        Kept(result).Should().Equal("Turbo Esprit (1988)(Encore).tzx");
    }

    [Fact]
    public async Task GameOfLabelsAlone_ShouldBeRankedAsBefore()
    {
        var result = await SimulateAsync("Chase H.Q. (1990)(Kixx).adf", "Chase H.Q. (1991)(The Hit Squad).adf");

        Kept(result).Should().Equal(["Chase H.Q. (1991)(The Hit Squad).adf"], "no original: the most recent wins");
    }

    [Fact]
    public void ReissueOnlyLabels_ShouldBeRereleaseLabels()
    {
        // Each is also a re-release label, which the work splitter joins to the game it re-released
        TosecWorkSplitter.ReissueOnlyLabels.Should().OnlyContain(label => TosecWorkSplitter.IsRereleaseLabel(label));
        TosecWorkSplitter.IsReissueOnlyLabel("Ocean - The Hit Squad").Should().BeTrue();
        TosecWorkSplitter.IsReissueOnlyLabel("Mastertronic").Should().BeFalse("Mastertronic published games of its own");
        TosecWorkSplitter.IsReissueOnlyLabel("Mastertronic Plus").Should().BeTrue();
        TosecWorkSplitter.IsReissueOnlyLabel("Encore Software Ltd").Should().BeTrue();
        TosecWorkSplitter.IsReissueOnlyLabel("Encoreware").Should().BeFalse("a label is compared as whole words");
    }
}
