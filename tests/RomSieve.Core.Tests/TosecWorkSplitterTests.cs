using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.Core.Tests;

/// <summary>
/// The different TOSEC games that share a title (<see cref="TosecWorkSplitter"/>): the 1G1R joined every game of a
/// title, and kept the Defender of a 1994 magazine in place of Atari's. Two publishers years apart, or one without a
/// year, are two games, unless they share a word, one of them is a re-release, a label or a localized edition; a game
/// is never stretched year after year, and a re-release joins one game only. The names are those of the real TOSEC DATs
/// of a user.
/// </summary>
public sealed class TosecWorkSplitterTests : IDisposable
{
    private readonly TempDirectoryFixture _tmp = new();
    private readonly CoreTestServices _services = new();

    public void Dispose() => _tmp.Dispose();

    private async Task<SortExecutionResult> SimulateAsync(params string[] names) =>
        await SimulateAsync(f => { }, names);

    private async Task<SortExecutionResult> SimulateAsync(Action<FilterConfig> configure, params string[] names)
    {
        var src = _tmp.CreateSubdirectory($"src{Guid.NewGuid():N}");
        foreach (var name in names)
        {
            File.WriteAllText(Path.Combine(src, name), name);
        }

        var filters = new FilterConfig { OneGameOneRom = true, PriorityLanguages = ["en", "de"] };
        configure(filters);
        return await _services.Processor.ExecuteAsync(
            new SortConfig { SourceDir = src, DestinationDir = _tmp.GetFilePath($"dst{Guid.NewGuid():N}"), Filters = filters },
            isDryRun: true);
    }

    private static string[] Kept(SortExecutionResult result) =>
        [.. result.Items.Where(it => it.Status == FileStatus.Valid).Select(it => it.DisplayName).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task PublishersYearsApart_ShouldBeGamesOfTheirOwn()
    {
        var result = await SimulateAsync(
            "Kalah (1980)(Cursor Magazine).d64",
            "Kalah (1984)(Talent Computer Systems).d64",
            "Kalah (1989)(RUN-IDG Communications).d64");

        Kept(result).Should().HaveCount(3, "three magazines and publishers, five years apart at least");
        result.Items.Should().OnlyContain(it => it.Is1G1RWinner);
    }

    [Fact]
    public async Task PublisherWithoutAYear_ShouldBeAGameOfItsOwn()
    {
        var result = await SimulateAsync("Worm (19xx)(Downer, Josephine).tzx", "Worm (1983)(Sinclair Programs).tzx");

        Kept(result).Should().HaveCount(2);
    }

    [Theory]
    [InlineData("Moon Patrol (1983)(Atari).d64", "Moon Patrol (1984)(Atarisoft).d64")]
    [InlineData("Jackal (1987)(Konami).d64", "Jackal (1989)(Imagine - Konami).d64")]
    [InlineData("Manic Miner (1983)(Bug-Byte).tzx", "Manic Miner (1990)(Silverbird)[re-release].tzx")]
    [InlineData("Bubble Bobble (1988)(Firebird).adf", "Bubble Bobble (1991)(The Hit Squad).adf")]
    [InlineData("Duel (1983)(Pioneer Software).d64", "Duel (19xx)(-).d64")]
    [InlineData("Defender (1983)(Atari).d64", "Defender (1984)(HC)(de).d64")]
    // A localized edition years later, that shares a word with the publisher of the game
    [InlineData("Mole Attack (1982)(Commodore).prg", "Mole Attack (1988)(Commodore Info)(nl).prg")]
    // Labels of non-English distributors whose re-releases are in English
    [InlineData("Steve Davis Snooker (1984)(CDS Microsystems).tzx", "Steve Davis Snooker (1987)(Z Cobra)(ES)(en).tzx")]
    [InlineData("Rocket Ranger (1988)(Mirrorsoft).ipf", "Rocket Ranger (1991)(Mirror Image)(DE)(en).ipf")]
    public async Task ReleasesOfOneGame_ShouldStayOneGame(string kept, string other)
    {
        // Two years apart at most, a word in common, a re-release, a label, a localized edition close to the game, an
        // unknown publisher
        var result = await SimulateAsync(kept, other);

        Kept(result).Should().ContainSingle();
        result.Items.Single(it => it.Status != FileStatus.Valid).StatusReason!.Key.Should().Be("reason.1g1r_discarded");
    }

    [Fact]
    public async Task GameShouldNeverBeStretchedYearAfterYear()
    {
        // 1981, 1983, 1984, 1985: two years apart from one to the next, but Sega's and a magazine's are two games
        var result = await SimulateAsync(
            "Frogger (1981)(Sega).d64",
            "Frogger (1983)(Parker Brothers).d64",
            "Frogger (1984)(C+VG).d64",
            "Frogger (1985)(Coplin Software).d64");

        Kept(result).Should().HaveCount(2);
        Kept(result).Should().Contain(name => name.Contains("(1981)") || name.Contains("(1983)"))
            .And.Contain(name => name.Contains("(1984)") || name.Contains("(1985)"));
    }

    [Fact]
    public async Task ReleaseInEnglishOfANonEnglishCountry_ShouldNotBeALocalizedEdition()
    {
        // A homebrew in English of a German author, ten years after the game of CCS: it was taken for a German edition
        // of it and joined it
        var result = await SimulateAsync("Keycode (1983)(CCS).tzx", "Keycode (1993)(LeCount, Darryl)(DE)(en).tzx");

        Kept(result).Should().Equal("Keycode (1983)(CCS).tzx", "Keycode (1993)(LeCount, Darryl)(DE)(en).tzx");
    }

    [Fact]
    public async Task ReleaseInEnglishOfALabel_ShouldStillJoinTheGame()
    {
        // No longer a localized edition, the Spanish re-release in English of MCM still joins the game as a label's;
        // MCM also published games of its own, so that the newest release is kept: only the single game is checked
        var result = await SimulateAsync("Back to the Future (1985)(Electric Dreams).tzx", "Back to the Future (1988)(MCM)(ES)(en).tzx");

        Kept(result).Should().ContainSingle();
    }

    [Fact]
    public async Task LocalizedEditions_ShouldJoinTheNearestGame_WithoutJoiningTwoGames()
    {
        // Two German editions: they joined Atari's and the 1994 magazine's into one game, which kept the magazine's
        var result = await SimulateAsync(
            "Defender (1983)(Atari).d64",
            "Defender (1984)(HC)(de).d64",
            "Defender (1985)(Computer Kontakt)(de).d64",
            "Defender (1994)(Magna Media).d64");

        Kept(result).Should().Equal("Defender (1983)(Atari).d64", "Defender (1994)(Magna Media).d64");
        var german = result.Items.Single(it => it.DisplayName == "Defender (1984)(HC)(de).d64");
        german.WinnerReference.Should().Be("Defender (1983)(Atari).d64");
    }

    [Fact]
    public async Task LocalizedEditionOlderThanEveryGame_ShouldBeAGameOfItsOwn()
    {
        // A translation never comes before its original: the French magazine's Tank of 1984 is another game than Ocean's
        // of 1987, which it replaced, French being the first language
        var result = await SimulateAsync(
            f => f.PriorityLanguages = ["fr", "en"],
            "Tank (1984)(Hebdogiciel)(fr).d64",
            "Tank (1987)(Ocean).d64");

        Kept(result).Should().Equal("Tank (1984)(Hebdogiciel)(fr).d64", "Tank (1987)(Ocean).d64");
        // One release each: the oldest game keeps the key of the title
        result.Items.Single(it => it.DisplayName.Contains("Ocean")).Parsed.WorkKey.Should().Be("ocean|1987");
    }

    [Theory]
    // A localized edition three years or more after a game of another publisher, without a shared word: taken for a
    // translation, it joined that game, which is most often another one (about 90 % of the TOSEC pack); a French one
    // replaced the original for who prefers French (Coktel Vision's Inca of 1992 in place of Hayden's of 1985)
    [InlineData("Inca v1.2 (1985)(Hayden Software).dsk", "Inca (1992)(Coktel Vision)(DE).dsk")]
    [InlineData("Escape (1986)(Kelline).prg", "Escape (1995)(TimSoft)(pl).prg")]
    [InlineData("Tank (1987)(Ocean).d64", "Tank (1990)(Hebdogiciel)(fr).d64")]
    // Localized by its country, by a written language other than English, or multilingual
    [InlineData("Keycode (1983)(CCS).tzx", "Keycode (1993)(LeCount, Darryl)(DE).tzx")]
    [InlineData("Keycode (1983)(CCS).tzx", "Keycode (1993)(LeCount, Darryl)(DE)(de-en).tzx")]
    [InlineData("Keycode (1983)(CCS).tzx", "Keycode (1993)(LeCount, Darryl)(DE)(M2).tzx")]
    public async Task LocalizedEditionYearsAfterTheGame_ShouldBeAGameOfItsOwn(string game, string localized)
    {
        var result = await SimulateAsync(f => f.PriorityLanguages = ["fr", "en", "de", "pl", "m"], game, localized);

        Kept(result).Should().HaveCount(2);
    }

    [Theory]
    [InlineData("Tank (1985)(Hebdogiciel)(fr).d64", "two years before Ocean's game only")]
    [InlineData("Tank (1989)(Hebdogiciel)(fr).d64", "two years after Ocean's game only")]
    public async Task LocalizedEditionWithinTwoYearsOfTheGame_ShouldStillJoinIt(string localized, string because)
    {
        var result = await SimulateAsync(f => f.PriorityLanguages = ["fr", "en"], localized, "Tank (1987)(Ocean).d64");

        Kept(result).Should().Equal([localized], because);
    }

    [Fact]
    public async Task WorkKey_ShouldOnlyBeGivenToTheGamesToldApart_AndBeTheSameFromOneRunToTheNext()
    {
        string[] names = ["Golf (1983)(Lyversoft).tzx", "Golf (1987)(Your Computer).tzx", "Golf (1987)(Your Computer)[a].tzx", "Chess (1983)(Pub).tzx"];
        var first = await SimulateAsync(f => f.ExcludeAlternate = false, names);
        var again = await SimulateAsync(f => f.ExcludeAlternate = false, names);

        // A title of one game keeps its key; of two, the game of the most releases keeps it
        first.Items.Single(it => it.DisplayName.StartsWith("Chess", StringComparison.Ordinal)).Parsed.WorkKey.Should().BeNull();
        first.Items.Where(it => it.DisplayName.Contains("Your Computer")).Should().OnlyContain(it => it.Parsed.WorkKey == null);
        var lyversoft = first.Items.Single(it => it.DisplayName.Contains("Lyversoft"));
        lyversoft.Parsed.WorkKey.Should().Be("lyversoft|1983");
        again.Items.Single(it => it.DisplayName.Contains("Lyversoft")).Parsed.WorkKey.Should().Be(lyversoft.Parsed.WorkKey);
        _services.FilterService.SerializeCanonicalGameKey(lyversoft.Parsed)
            .Should().NotBe(_services.FilterService.SerializeCanonicalGameKey(first.Items.First(it => it.DisplayName.Contains("Your Computer")).Parsed));
    }

    [Fact]
    public async Task WinnerChosenByHand_ShouldApplyToItsOwnGame()
    {
        string[] names = ["Kalah (1980)(Cursor Magazine).d64", "Kalah (1980)(Cursor Magazine)[a].d64", "Kalah (1989)(RUN-IDG Communications).d64"];
        var first = await SimulateAsync(f => f.ExcludeAlternate = false, names);
        var alternate = first.Items.Single(it => it.DisplayName == "Kalah (1980)(Cursor Magazine)[a].d64");
        alternate.Status.Should().Be(FileStatus.Excluded);

        var key = _services.FilterService.SerializeCanonicalGameKey(alternate.Parsed);
        var forced = await SimulateAsync(f =>
        {
            f.ExcludeAlternate = false;
            f.Manual1G1RWinners[key] = "Kalah (1980)(Cursor Magazine)[a].d64";
        }, names);

        Kept(forced).Should().Equal("Kalah (1980)(Cursor Magazine)[a].d64", "Kalah (1989)(RUN-IDG Communications).d64");
    }

    [Fact]
    public async Task NoIntroNames_ShouldKeepTheirKeys()
    {
        var result = await SimulateAsync("Golf (USA).nes", "Golf (Japan).nes");

        result.Items.Should().OnlyContain(it => it.Parsed.WorkKey == null);
        Kept(result).Should().ContainSingle();
    }
}
