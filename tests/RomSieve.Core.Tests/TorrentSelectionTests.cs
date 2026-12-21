using System.IO.Hashing;
using System.Text;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.Core.Tests;

/// <summary>
/// Choice of the files of a torrent to download (<see cref="SortProcessorService.SelectTorrentFilesAsync"/>): each file is
/// matched by its name with a game of the DAT, the releases the torrent holds are chosen as a sort of the whole torrent
/// would choose them, and the list and the report are written whole or not at all.
/// </summary>
public sealed class TorrentSelectionTests : IDisposable
{
    private const string GameBoy = "Nintendo - Game Boy";
    private const string Nes = "Nintendo - Nintendo Entertainment System";
    private const string PlayStation = "Sony - PlayStation";

    private readonly TempDirectoryFixture _tmp = new();
    private readonly CoreTestServices _services = new();

    public void Dispose() => _tmp.Dispose();

    private static string Crc(string text) => Crc32.HashToUInt32(Encoding.ASCII.GetBytes(text)).ToString("x8");

    private static string Rom(string name, long size = 1024) => $"""<rom name="{name}" size="{size}" crc="{Crc(name)}"/>""";

    private static (string Game, string Roms) Game(string name, string extension = ".gb", long size = 1024) => (name, Rom(name + extension, size));

    private string WriteDat(string path, string name, string homepage, params (string Game, string Roms)[] games) =>
        _tmp.WriteText(path, $"""
            <?xml version="1.0"?>
            <datafile>
            	<header><name>{name}</name><description>{name}</description><homepage>{homepage}</homepage></header>
            {string.Concat(games.Select(g => $"	<game name=\"{g.Game}\"><description>{g.Game}</description>{g.Roms}</game>\n"))}
            </datafile>
            """);

    private static SortConfig Config(string dat, Action<SortConfig>? configure = null)
    {
        var config = new SortConfig
        {
            SourceDir = string.Empty,
            DestinationDir = string.Empty,
            DatFile = dat,
            DatRecursive = true,
            Pattern = "{title}",
            Filters = new FilterConfig { OneGameOneRom = true, PriorityLanguages = ["en"], PriorityCountries = ["US", "EU", "JP"] }
        };
        configure?.Invoke(config);
        return config;
    }

    // A torrent of files "path" or "path:size"; a path ending with "#pad" is a padding file
    private static TorrentFileList Torrent(params string[] files) => NamedTorrent("Some Set", files);

    private static TorrentFileList NamedTorrent(string name, params string[] files)
    {
        var list = files.Select((text, index) =>
        {
            var parts = text.Split(':');
            var isPadding = parts[0].EndsWith("#pad", StringComparison.Ordinal);
            return new TorrentFile(index + 1, parts[0].Split('/'), parts.Length > 1 ? long.Parse(parts[1]) : 1024, isPadding, true);
        }).ToList();
        return new TorrentFileList(name, false, list, list.Where(f => !f.IsPadding).Sum(f => f.Size), string.Empty);
    }

    private Task<TorrentSelectionResult> SelectAsync(SortConfig config, params string[] files) =>
        _services.Processor.SelectTorrentFilesAsync(config, Torrent(files));

    private static string[] Chosen(TorrentSelectionResult result) =>
        [.. result.Files.Where(f => f.Status == TorrentFileStatus.Chosen).Select(f => f.File.FullPath)];

    private static TorrentFileChoice FileOf(TorrentSelectionResult result, string path) => result.Files.Single(f => f.File.FullPath == path);

    private string WriteGameBoyDat(params string[] games) => WriteDat("gb.xml", GameBoy, "No-Intro", [.. games.Select(g => Game(g))]);

    // =========================================================================
    // Which game a file is of
    // =========================================================================

    [Fact]
    public async Task Names_ShouldDesignateAGame_ByItsRomItsArchiveOrItsFolder()
    {
        var dat = WriteGameBoyDat("Alpha (USA)", "Bravo (USA)", "Charlie (USA)", "Delta (USA)");

        var result = await SelectAsync(Config(dat), "ALPHA (usa).gb", "Some Folder/Bravo (USA).7z", "Charlie (USA)/rom.bin:7", "Echo (USA).zip", "readme.txt");

        result.Files.Select(f => (f.Status, f.Rule, f.Game)).Should().Equal(
            (TorrentFileStatus.Chosen, TorrentMatchRule.RomName, "Alpha (USA)"),
            (TorrentFileStatus.Chosen, TorrentMatchRule.GameName, "Bravo (USA)"),
            (TorrentFileStatus.Chosen, TorrentMatchRule.Folder, "Charlie (USA)"),
            (TorrentFileStatus.Unknown, TorrentMatchRule.None, null),
            (TorrentFileStatus.Unknown, TorrentMatchRule.None, null));
        result.Files.Take(3).Should().OnlyContain(f => f.Dat == GameBoy);
        (result.ChosenCount, result.ChosenSize, result.UnknownCount).Should().Be((3, 1024 + 1024 + 7, 2));
        result.UnknownTitles.Should().Be(1, "readme.txt is not named as a release");
        result.HasManyUnknownFiles.Should().BeTrue();
    }

    [Fact]
    public async Task RootFolder_ShouldNotDesignateAGame()
    {
        var dat = WriteGameBoyDat("Alpha (USA)");

        var result = await _services.Processor.SelectTorrentFilesAsync(Config(dat), NamedTorrent("Alpha (USA)", "readme.txt"));

        result.RecognizesNothing.Should().BeTrue();
    }

    [Fact]
    public async Task UnusablePath_ShouldStayUnknown()
    {
        var dat = WriteGameBoyDat("Alpha (USA)");
        var torrent = new TorrentFileList("Set", false, [new TorrentFile(1, ["..", "Alpha (USA).gb"], 1024, false, false)], 1024, string.Empty);

        var result = await _services.Processor.SelectTorrentFilesAsync(Config(dat), torrent);

        result.Files.Single().Status.Should().Be(TorrentFileStatus.Unknown);
    }

    [Fact]
    public async Task RomNameOfSeveralGames_ShouldBeSettledByTheFolderOnly()
    {
        var dat = WriteDat("shared.xml", "Commodore Amiga - Games - [ADF]", "TOSEC",
            ("Alpha (1990)(Some)", Rom("data.adf")),
            ("Bravo (1991)(Some)", Rom("data.adf")));

        var result = await SelectAsync(Config(dat), "Bravo (1991)(Some)/data.adf", "data.adf");

        FileOf(result, "Bravo (1991)(Some)/data.adf").Game.Should().Be("Bravo (1991)(Some)");
        FileOf(result, "data.adf").Status.Should().Be(TorrentFileStatus.Unknown);
    }

    [Fact]
    public async Task OtherExtension_ShouldDesignateTheRomOfTheSameSize()
    {
        var dat = WriteDat("snes.xml", "Nintendo - Super Nintendo Entertainment System", "No-Intro",
            Game("Alpha (USA)", ".sfc", 2048), Game("Bravo (USA)", ".sfc", 2048), Game("Charlie (USA)", ".sfc", 2048));

        var result = await SelectAsync(Config(dat), "Alpha (USA).smc:2048", "Bravo (USA).smc:2560", "Charlie (USA).smc:4096");

        Chosen(result).Should().Equal("Alpha (USA).smc", "Bravo (USA).smc");
        FileOf(result, "Charlie (USA).smc").Status.Should().Be(TorrentFileStatus.Unknown);
    }

    // =========================================================================
    // Names the DATs have changed since
    // =========================================================================

    [Theory]
    [InlineData("Alpha (Europe) (v1.1)", "Alpha (Europe) (Rev 1)")]
    [InlineData("Alpha (Europe) (v1.0)", "Alpha (Europe)")]
    [InlineData("Alpha (Europe) (No EDC)", "Alpha (Europe)")]
    [InlineData("Alpha (Europe) (En,Fr)", "Alpha (Europe, Australia) (En,Fr)")]
    [InlineData("Alpha (Europe, Australia)", "Alpha (Europe)")]
    [InlineData("Alpha (Europe) (Disc 2) (v1.3) (No EDC)", "Alpha (Europe, Australia) (Disc 2) (Rev 3)")]
    public async Task FormerName_ShouldDesignateTheGameOfToday(string former, string today)
    {
        var dat = WriteDiscDat((today, 2352), ("Bravo (Europe)", 2352));

        var result = await SelectAsync(Config(dat), $"{former}.7z", $"SBI/{former}.sbi");

        result.Files.Should().OnlyContain(f => f.Status == TorrentFileStatus.Chosen && f.Game == today && f.IsFormerName);
        result.Files.Select(f => f.Rule).Should().Equal(TorrentMatchRule.GameName, TorrentMatchRule.Companion);
        result.FormerNameCount.Should().Be(1, "the companion file only follows its game");
        result.DescribeSummary(OneGameOneRomState.Active).Should().Contain(m => m.Key == "torrent.summary_former_names");
    }

    [Theory]
    [InlineData("Alpha (Europe) (EDC)", "Alpha (Europe)")] // Still another disc
    [InlineData("Alpha (Europe) (v1.1)", "Alpha (Europe)")]
    [InlineData("Alpha (Europe) (v2.1)", "Alpha (Europe) (Rev 1)")]
    [InlineData("Alpha - Europe", "Alpha - Europe, Australia")] // Not the tag of the regions
    [InlineData("Alfa (Europe) (v1.1)", "Alpha (Europe) (Rev 1)")]
    public async Task OtherName_ShouldStayUnknown(string name, string game)
    {
        var dat = WriteDiscDat((game, 2352));

        var result = await SelectAsync(Config(dat), $"{name}.7z");

        result.Files.Single().Status.Should().Be(TorrentFileStatus.Unknown);
        result.DescribeSummary(OneGameOneRomState.Active).Should().NotContain(m => m.Key == "torrent.summary_former_names");
    }

    [Fact]
    public async Task FormerNameOfTwoGames_ShouldStayUnknown_UnlessTheOtherIsInTheTorrent()
    {
        var dat = WriteDiscDat(("Alpha (Europe)", 2352), ("Alpha (Europe, Australia)", 2352), ("Bravo (Europe)", 2352), ("Bravo (Europe, Australia)", 2352));

        var result = await SelectAsync(Config(dat), "Alpha (Europe) (No EDC).7z", "Bravo (Europe).7z", "Bravo (Europe) (No EDC).7z");

        FileOf(result, "Alpha (Europe) (No EDC).7z").Status.Should().Be(TorrentFileStatus.Unknown, "nothing is chosen between two games");
        FileOf(result, "Bravo (Europe).7z").Should().Match<TorrentFileChoice>(f => f.Game == "Bravo (Europe)" && !f.IsFormerName);
        FileOf(result, "Bravo (Europe) (No EDC).7z").Game.Should().Be("Bravo (Europe, Australia)");
    }

    [Fact]
    public async Task NameOfToday_ShouldKeepItsGame_FromAFormerNameOfIt()
    {
        var dat = WriteDiscDat(("Alpha (Europe) (Rev 1)", 2352));

        var result = await SelectAsync(Config(dat), "Alpha (Europe) (v1.1).7z", "Alpha (Europe) (Rev 1).7z");

        Chosen(result).Should().Equal("Alpha (Europe) (Rev 1).7z");
        result.UnknownCount.Should().Be(1);
    }

    [Fact]
    public async Task FormerNameOfALooseRom_ShouldNeedItsSize()
    {
        var dat = WriteGameBoyDat("Alpha (Europe) (Rev 1)", "Bravo (Europe) (Rev 1)");

        var result = await SelectAsync(Config(dat), "Alpha (Europe) (v1.1).gb", "Bravo (Europe) (v1.1).gb:2048");

        FileOf(result, "Alpha (Europe) (v1.1).gb").Should().Match<TorrentFileChoice>(f =>
            f.Status == TorrentFileStatus.Chosen && f.Rule == TorrentMatchRule.RomName && f.Game == "Alpha (Europe) (Rev 1)" && f.IsFormerName);
        FileOf(result, "Bravo (Europe) (v1.1).gb").Status.Should().Be(TorrentFileStatus.Unknown);
    }

    [Fact]
    public async Task FormerNameOfLooseTracks_ShouldTakeTheWholeDisc()
    {
        var dat = WriteDiscDat(("Alpha (Europe) (Rev 1)", 2352));

        // The descriptor names its track: its size has changed with the name
        var result = await SelectAsync(Config(dat), "Alpha (Europe) (v1.1).cue:99", "Alpha (Europe) (v1.1).bin:2352");

        result.Files.Should().OnlyContain(f => f.Status == TorrentFileStatus.Chosen && f.Game == "Alpha (Europe) (Rev 1)");
        result.MissingGames.Should().BeEmpty();
    }

    [Fact]
    public async Task FormerNames_ShouldCompeteInTheOneGameOneRom()
    {
        var dat = WriteDiscDat(("Alpha (Europe) (Rev 1)", 2352), ("Alpha (Europe)", 2352));

        var result = await SelectAsync(Config(dat), "Alpha (Europe) (v1.0).7z", "Alpha (Europe) (v1.1).7z");

        Chosen(result).Should().Equal("Alpha (Europe) (v1.1).7z");
        FileOf(result, "Alpha (Europe) (v1.0).7z").Status.Should().Be(TorrentFileStatus.Excluded);
    }

    [Fact]
    public async Task FormerName_ShouldNotClaimAFileThatAnotherDatNamesToday()
    {
        WriteDat(Path.Combine("dats", "nes.xml"), Nes, "No-Intro", Game("Castle (Europe, Australia)", ".nes"));
        WriteDat(Path.Combine("dats", "gb.xml"), GameBoy, "No-Intro", Game("Castle (Europe)"));

        var result = await SelectAsync(Config(_tmp.GetFilePath("dats")), "Castle (Europe).zip");

        result.Files.Single().Should().Match<TorrentFileChoice>(f => f.Dat == GameBoy && !f.IsFormerName && !f.IsAmbiguous);
    }

    [Theory]
    [InlineData("Alpha World 20th Anniversary (Europe)", "Alpha World - 20th Anniversary (Europe)")]
    [InlineData("Alpha League 99 (Europe) (En,Fr)", "Alpha League '99 (Europe) (En,Fr)")]
    [InlineData("Alpha's Story - Bravo (Europe)", "Alphas Bravo - Story (Europe)")]
    [InlineData("La Cite des Alphas (France)", "Cité des Alphas, La (France)")]
    [InlineData("Alpha & Bravo (Europe)", "Alpha + Bravo (Europe)")]
    [InlineData("ALPHA ! (Europe) (v1.1)", "Alpha! (Europe) (Rev 1)")]
    public async Task OtherSpellingOfTheTitle_ShouldDesignateTheGame(string spelling, string today)
    {
        var dat = WriteDiscDat((today.Replace("&", "&amp;", StringComparison.Ordinal), 2352), ("Zulu (Europe)", 2352));

        var result = await SelectAsync(Config(dat), $"{spelling}.7z");

        result.Files.Single().Should().Match<TorrentFileChoice>(f => f.Status == TorrentFileStatus.Chosen && f.Game == today && f.IsFormerName);
    }

    [Theory]
    [InlineData("Alpha Demo 04-98", "Alpha Demo 98-04")]
    [InlineData("Alpha+", "Alpha")]
    [InlineData("Alpha Alpha", "Alpha")]
    [InlineData("Alpha Korea Japan", "Alpha")]
    [InlineData("Alpha II", "Alpha 2")]
    [InlineData("がんばれ", "かんはれ")]
    [InlineData("!!!", "???")]
    public void TitleOfOtherWords_ShouldStayAnotherName(string title, string other)
    {
        FormerNames.SpellingKeyOf($"{title} (Europe)").Should().NotBe(FormerNames.SpellingKeyOf($"{other} (Europe)"));
        FormerNames.SpellingKeyOf($"{title} (Europe)").Should().NotBe(FormerNames.SpellingKeyOf($"{title} (France)"), "the tags are compared as they are");
    }

    [Fact]
    public void NameWithoutTags_ShouldOnlyHaveItsOwnSpelling() =>
        FormerNames.SpellingKeyOf("read-me.txt").Should().Be("read-me.txt");

    [Fact]
    public async Task SpellingOfTwoGames_ShouldStayUnknown_UnlessOneIsSpelledTheSame()
    {
        var dat = WriteDiscDat(("Alpha - Bravo (Europe) (Rev 1)", 2352), ("Alpha, Bravo (Europe) (Rev 1)", 2352));

        var result = await SelectAsync(Config(dat), "Alpha Bravo (Europe) (v1.1).7z", "Alpha, Bravo (Europe) (v1.1).7z");

        result.Files.Select(f => f.Game).Should().Equal(null, "Alpha, Bravo (Europe) (Rev 1)");
    }

    // =========================================================================
    // Files that no game of the DAT is named as
    // =========================================================================

    private Task<TorrentSelectionResult> SelectWithUnknownAsync(SortConfig config, params string[] files) =>
        _services.Processor.SelectTorrentFilesAsync(config, Torrent(files), chooseUnknown: found => Task.FromResult(found.ProposedReleases));

    [Fact]
    public async Task UnknownFiles_ShouldOnlyBeChosenWhenAsked()
    {
        var dat = WriteDiscDat(("Alpha (USA)", 2352));
        string[] files = ["Alpha (USA).7z", "Bravo Cup Renamed (USA).7z:500", "readme.txt"];

        var without = await SelectAsync(Config(dat), files);
        var with = await SelectWithUnknownAsync(Config(dat), files);

        Chosen(without).Should().Equal("Alpha (USA).7z");
        without.KeptByName.Select(f => f.File.FullPath).Should().Equal("Bravo Cup Renamed (USA).7z");
        (without.KeptByNameSize, without.UnknownCount, without.UnknownTitles, without.UnknownChosenCount).Should().Be((500, 2, 1, 0));
        Chosen(with).Should().Equal("Alpha (USA).7z", "Bravo Cup Renamed (USA).7z");
        (with.ChosenSize, with.UnknownCount, with.UnknownTitles, with.UnknownChosenCount).Should().Be((1524, 1, 0, 1));
        with.DescribeSummary(OneGameOneRomState.Active).Should().Contain(m => m.Key == "torrent.summary_unknown_chosen");
        without.DescribeSummary(OneGameOneRomState.Active).Should().NotContain(m => m.Key == "torrent.summary_unknown_chosen");
        without.DescribeSummary(OneGameOneRomState.Active).Should().Contain(m => m.Key == "torrent.summary_unknown");
        with.DescribeSummary(OneGameOneRomState.Active).Should().Contain(m => m.Key == "torrent.summary_unknown_same_titles")
            .And.NotContain(m => m.Key == "torrent.summary_unknown", "a count of zero title says nothing");
    }

    [Theory]
    [InlineData(true, "en", null)]
    [InlineData(true, null, "torrent.summary_no_1g1r")]
    [InlineData(false, "en", "torrent.summary_1g1r_off")]
    [InlineData(false, null, "torrent.summary_1g1r_off")]
    public async Task Summary_ShouldSayWhyTheOneGameOneRomDoesNotAct(bool isOn, string? language, string? expected)
    {
        var config = Config(WriteDiscDat(("Alpha (USA)", 2352)), c => c.Filters = new FilterConfig { OneGameOneRom = isOn, PriorityLanguages = language is null ? [] : [language] });
        var result = await SelectAsync(config, "Alpha (USA).7z");

        result.DescribeSummary(ReleaseSelector.Get1G1RState(config.Filters)).Select(m => m.Key)
            .Where(k => k.Contains("1g1r", StringComparison.Ordinal)).Should().Equal(expected is null ? [] : [expected]);
    }

    [Fact]
    public async Task UnknownFiles_ShouldFollowTheFiltersAndTheOneGameOneRom_WithoutLeavingOutAGameOfTheDat()
    {
        var dat = WriteDiscDat(("Alpha (Europe)", 2352), ("Bravo (USA)", 2352), ("Charlie (USA)", 2352), ("Delta (USA)", 2352), ("Echo (USA)", 2352));
        var config = Config(dat, c =>
        {
            c.Filters.NoIntroExcludeDemos = true;
            c.Filters.FilterLanguages = true;
        });

        var result = await SelectWithUnknownAsync(config,
            "Alpha (Europe).7z", "Alpha (USA) (Reprint).7z", // Better than the game of the DAT, which stays
            "Bravo (USA).7z", "Bravo (Europe) (Reprint).7z", // Not as good
            "Zulu (Europe).7z", "Zulu (USA).7z",
            "Yankee (USA) (Demo).7z",
            "Charlie (USA).7z", "Delta (USA).7z", "Echo (USA).7z");

        Chosen(result).Take(4).Should().Equal("Alpha (Europe).7z", "Alpha (USA) (Reprint).7z", "Bravo (USA).7z", "Zulu (USA).7z");
        result.ChosenCount.Should().Be(7);
    }

    [Theory]
    [InlineData("Alpha (Europe) (v1.0).7z", "Alpha (Europe) (v1.1).7z", false)] // Both were downloaded
    [InlineData("Alpha (Europe).7z", "Alpha (Europe) (Rev 2).7z", false)]
    [InlineData("Alpha (Europe).7z", "Alpha (Europe) (Reprint) (Rev 2).7z", true)]
    [InlineData("Alpha (Europe).7z", "Alpha (USA) (v1.1).7z", true)]
    [InlineData("Delta (Europe) (En,Fr).7z", "Delta (Europe) (v1.1).7z", true)] // Other languages
    [InlineData("Bravo (USA) (Disc 1).7z", "Bravo (USA) (Disc 1) (v1.1).7z", false)]
    [InlineData("Charlie's World (USA).7z", "Charlies World (USA) (v1.1).7z", false)]
    public async Task UnknownVersionOfAGameChosen_ShouldNotBeProposed(string known, string unknown, bool isProposed)
    {
        var dat = WriteDiscDat(("Alpha (Europe)", 2352), ("Bravo (USA) (Disc 1)", 2352), ("Charlie's World (USA)", 2352), ("Delta (Europe) (En,Fr)", 2352));

        var result = await SelectAsync(Config(dat), known, unknown);

        Chosen(result).Should().Equal(known);
        var release = result.UnknownReleases.Should().ContainSingle().Subject;
        release.IsProposed.Should().Be(isProposed);
        release.Reason?.Key.Should().Be("torrent.unknown_other_version");
        result.KeptByName.Should().HaveCount(isProposed ? 1 : 0);
    }

    [Fact]
    public async Task UnknownVersionsOfAGameChosen_ShouldAllNameIt_EvenThoseLeftOutForAnother()
    {
        var dat = WriteDiscDat(("Alpha (Europe)", 2352), ("Bravo (Europe)", 2352));

        var result = await SelectAsync(Config(dat), "Alpha (Europe).7z", "Alpha (Europe) (v1.1).7z", "Alpha (Europe) (v1.2).7z", "Bravo (Europe).7z");

        result.UnknownReleases.Select(r => (r.IsProposed, r.Reason)).Should().Equal(
            Enumerable.Repeat((false, (LocalizedMessage?)LocalizedMessage.Create("torrent.unknown_other_version", ("game", "Alpha (Europe)"))), 2),
            (a, b) => a.IsProposed == b.Item1 && _services.I18n.Format(a.Reason!) == _services.I18n.Format(b.Item2!));
    }

    [Fact]
    public async Task UnknownVersion_ShouldKeepTheVerdictOfTheSelection_WithoutTheOneGameOneRom_OrWithoutAChosenGameLikeIt()
    {
        var dat = WriteDiscDat(("Alpha (Europe)", 2352), ("Alpha (USA)", 2352), ("Bravo (Europe)", 2352));
        string[] files = ["Alpha (Europe).7z", "Alpha (Europe) (v1.1).7z", "Bravo (Europe).7z"];

        var withoutIt = await SelectAsync(Config(dat, c => c.Filters.OneGameOneRom = false), files);
        var versionOfNoGameChosen = await SelectAsync(Config(dat), "Alpha (Europe).7z", "Zulu (Europe) (v1.1).7z");
        var beaten = await SelectAsync(Config(dat), [.. files, "Alpha (USA).7z"]);

        withoutIt.ProposedReleases.Should().ContainSingle();
        versionOfNoGameChosen.ProposedReleases.Should().ContainSingle();
        beaten.UnknownReleases.Should().ContainSingle().Which.Reason!.Key.Should().Be("reason.1g1r_discarded");
    }

    [Fact]
    public async Task UnknownFiles_ShouldBeOfThePlatformOfTheirFolder()
    {
        var dat = WriteDiscDat(("Alpha (USA)", 2352), ("Bravo (USA)", 2352));

        var result = await SelectWithUnknownAsync(Config(dat),
            "PlayStation/Alpha (USA).7z", "PlayStation/Zulu (USA).7z",
            "Saturn/Bravo (USA).7z", "Saturn/Xray (USA).7z", "Saturn/Yankee (USA).7z", // Mostly another platform
            "Dreamcast/Whiskey (USA).7z");

        Chosen(result).Should().Equal("PlayStation/Alpha (USA).7z", "PlayStation/Zulu (USA).7z", "Saturn/Bravo (USA).7z");
    }

    [Fact]
    public async Task UnknownLooseDisc_ShouldBeTakenWhole_WithTheFilesThatGoWithIt()
    {
        var dat = WriteDiscDat(("Alpha (USA)", 2352));

        var result = await SelectWithUnknownAsync(Config(dat),
            "Alpha (USA).7z",
            "Zulu (USA)/Zulu (USA).cue", "Zulu (USA)/Zulu (USA) (Track 1).bin", "Zulu (USA)/Zulu (USA) (Track 2).bin",
            "SBI/Zulu (USA).sbi", "SBI/Yankee (USA).sbi");

        Chosen(result).Should().Equal(
            "Alpha (USA).7z", "Zulu (USA)/Zulu (USA).cue", "Zulu (USA)/Zulu (USA) (Track 1).bin", "Zulu (USA)/Zulu (USA) (Track 2).bin", "SBI/Zulu (USA).sbi");
        result.CountSortIssues(TorrentSortIssue.Companion).Should().Be(1);
        result.MissingGames.Should().BeEmpty();
    }

    [Theory]
    [InlineData("Zulu (USA).chd", "torrent.unknown_container")] // Only identified by the name of a game of the DAT
    [InlineData("Zulu (USA).rvz", "torrent.unknown_container")]
    [InlineData("Zulu (USA).txt", "torrent.unknown_extension")]
    [InlineData("Zulu.7z", "torrent.unknown_no_tags")]
    public async Task UnknownFileASortCouldNotIdentify_ShouldNeverBeProposed(string file, string reason)
    {
        var dat = WriteDiscDat(("Alpha (USA)", 2352));
        var asked = false;

        var result = await _services.Processor.SelectTorrentFilesAsync(Config(dat), Torrent("Alpha (USA).7z", file), chooseUnknown: found =>
        {
            asked = true;
            return Task.FromResult(found.UnknownReleases);
        });

        Chosen(result).Should().Equal("Alpha (USA).7z");
        asked.Should().BeFalse();
        var release = result.UnknownReleases.Should().ContainSingle().Subject;
        (release.Name, release.IsProposed, release.Reason?.Key).Should().Be((file, false, reason));
    }

    [Fact]
    public async Task UnknownReleases_ShouldTellWhyTheyAreNotProposed_AndTheFilesChosenOfTheirTitle()
    {
        var dat = WriteDiscDat(("Alpha World (USA)", 2352), ("Bravo (USA)", 2352), ("Charlie (USA)", 2352));
        var config = Config(dat, c => c.Filters.NoIntroExcludeDemos = true);

        var result = await SelectAsync(config,
            "Bravo (USA).7z", "Alpha World (USA).7z", "Charlie (USA).7z",
            "World Alpha (USA) (Reprint).7z:10", "Bravo (Europe) (Reprint).7z", "Zulu (USA) (Demo).7z",
            "Scans/Cover.png", "SBI/Yankee (USA).sbi:4", "Other/Xray (USA).cue:1", "Other/Xray (USA).bin:2");

        result.UnknownReleases.Select(r => (r.Name, r.IsProposed, Files: r.Files.Count, r.Size)).Should().Equal(
            ("World Alpha (USA) (Reprint).7z", true, 1, 10),
            ("Bravo (Europe) (Reprint).7z", false, 1, 1024),
            ("Zulu (USA) (Demo).7z", false, 1, 1024),
            ("Cover.png", false, 1, 1024),
            ("Yankee (USA).sbi", false, 1, 4),
            ("Xray (USA)", false, 2, 3));
        result.UnknownReleases.Select(r => string.Join(',', r.ChosenOfTitle.Select(f => f.FullPath))).Should().Equal(
            "Alpha World (USA).7z", "Bravo (USA).7z", "", "", "", "");
        result.ProposedReleases.Should().ContainSingle().Which.Reason.Should().BeNull();
        result.UnknownReleases[1].Reason!.Key.Should().StartWith("reason.1g1r");
        result.UnknownReleases[2].Reason!.Key.Should().StartWith("reason.");
        result.UnknownReleases.Skip(3).Select(r => r.Reason!.Key).Should().Equal("torrent.unknown_no_tags", "torrent.unknown_extension", "torrent.unknown_folder");
    }

    [Fact]
    public async Task ReleasesChosenByHand_ShouldReplaceThoseProposed_AndBeToldSo()
    {
        var dat = WriteDiscDat(("Alpha (USA)", 2352), ("Bravo (USA)", 2352), ("Charlie (USA)", 2352));
        var config = Config(dat, c => c.Filters.NoIntroExcludeDemos = true);

        var result = await _services.Processor.SelectTorrentFilesAsync(
            config,
            Torrent("Alpha (USA).7z", "Zulu (USA).7z", "Yankee (USA) (Demo).7z:5", "Xray (USA).rvz", "Bravo (USA).7z", "Charlie (USA).7z"),
            Output(TorrentListFormat.Aria2, report: true),
            found => Task.FromResult<IReadOnlyList<TorrentUnknownRelease>>([.. found.UnknownReleases.Where(r => !r.IsProposed)]));

        Chosen(result).Should().Equal("Alpha (USA).7z", "Yankee (USA) (Demo).7z", "Xray (USA).rvz", "Bravo (USA).7z", "Charlie (USA).7z");
        (result.UnknownChosenCount, result.UnknownCount, result.CountSortIssues(TorrentSortIssue.RvzNotRead)).Should().Be((2, 1, 1));
        (await File.ReadAllLinesAsync(_tmp.GetFilePath("list.txt")))[1].Should().Be("  select-file=1,3-6");
        (await File.ReadAllLinesAsync(_tmp.GetFilePath("report.csv"))).Skip(2).Take(3).Select(l => string.Join(';', l.Split(';').Skip(3).Take(2)))
            .Should().Equal("unknown;kept_by_name", "chosen;chosen_by_hand", "chosen;chosen_by_hand");
    }

    [Fact]
    public async Task UnknownFilesOfALot_ShouldBeSelectedWithTheDatOfTheirFolder()
    {
        WriteDat(Path.Combine("dats", "nes.xml"), Nes, "No-Intro", Game("Alpha (USA)", ".nes"));
        WriteDat(Path.Combine("dats", "gb.xml"), GameBoy, "No-Intro", Game("Bravo (USA)"));

        var result = await SelectWithUnknownAsync(Config(_tmp.GetFilePath("dats")),
            "nes/Alpha (USA).zip", "nes/Zulu (USA).zip", "nes/Zulu (Europe).zip", "nes/Alpha (Europe).zip", "nes/Alpha (USA).nes",
            "nes/Alpha (Japan).nes", "gb/Bravo (USA).zip", "gb/Zulu (Europe).gb");

        Chosen(result).Where(p => p.Contains("Zulu", StringComparison.Ordinal)).Should().Equal("gb/Zulu (Europe).gb");
    }

    [Fact]
    public async Task ReportAndList_ShouldTellTheUnknownFilesTheOptionsKeep()
    {
        var dat = WriteDiscDat(("Alpha (USA)", 2352));
        var torrent = Torrent("Alpha (USA).7z", "Zulu (USA).7z");

        foreach (var (included, status, list) in new[] { (true, "chosen", "1-2"), (false, "unknown", "1") })
        {
            await _services.Processor.SelectTorrentFilesAsync(
                Config(dat), torrent, Output(TorrentListFormat.Aria2, report: true), found => Task.FromResult(included ? found.ProposedReleases : []));

            (await File.ReadAllLinesAsync(_tmp.GetFilePath("list.txt")))[1].Should().Be($"  select-file={list}");
            (await File.ReadAllLinesAsync(_tmp.GetFilePath("report.csv")))[2].Split(';').Skip(3).Take(3).Should().Equal(status, "kept_by_name", "");
        }
    }

    [Fact]
    public async Task StoppedAtTheQuestion_ShouldWriteNothing()
    {
        var dat = WriteDiscDat(("Alpha (USA)", 2352));
        using var cancellation = new CancellationTokenSource();

        await FluentActions.Awaiting(() => _services.Processor.SelectTorrentFilesAsync(
            Config(dat), Torrent("Alpha (USA).7z", "Zulu (USA).7z"), Output(TorrentListFormat.Aria2), async found =>
            {
                await cancellation.CancelAsync();
                return found.ProposedReleases;
            }, cancellationToken: cancellation.Token)).Should().ThrowAsync<OperationCanceledException>();

        File.Exists(_tmp.GetFilePath("list.txt")).Should().BeFalse();
    }

    // =========================================================================
    // Sizes
    // =========================================================================

    [Theory]
    [InlineData(40960, TorrentFileStatus.Chosen)]
    [InlineData(40976, TorrentFileStatus.Chosen)] // iNES header
    [InlineData(41024, TorrentFileStatus.Chosen)] // Lynx header
    [InlineData(41472, TorrentFileStatus.Chosen)] // Super Nintendo copier header
    [InlineData(40961, TorrentFileStatus.SizeDiffers)]
    [InlineData(40448, TorrentFileStatus.SizeDiffers)]
    public async Task Size_ShouldBeTheOneOfTheDat_OrThatOfACopierHeaderMore(long size, TorrentFileStatus expected)
    {
        var dat = WriteDat("nes.xml", Nes, "No-Intro", Game("Alpha (USA)", ".nes", 40960));

        var result = await SelectAsync(Config(dat), $"Alpha (USA).nes:{size}");

        result.Files.Single().Status.Should().Be(expected);
        result.SizeDiffersCount.Should().Be(expected == TorrentFileStatus.SizeDiffers ? 1 : 0);
    }

    [Fact]
    public async Task TrackOfAnotherSize_ShouldSetTheLooseFilesOfItsGameAside_ButNotItsArchive()
    {
        var dat = WriteDiscDat(("Alpha (USA)", 2352), ("Bravo (USA)", 2352));

        var result = await SelectAsync(Config(dat),
            "Alpha (USA)/Alpha (USA).cue:100", "Alpha (USA)/Alpha (USA).bin:4704", "Alpha (USA)/notes.txt",
            "Bravo (USA).cue:100", "Bravo (USA).bin:4704", "Bravo (USA).7z");

        result.Files.Take(5).Should().OnlyContain(f => f.Status == TorrentFileStatus.SizeDiffers);
        Chosen(result).Should().Equal("Bravo (USA).7z");
    }

    [Fact]
    public async Task DescriptorLongerBySixteenBytes_ShouldNotPassForACopierHeader()
    {
        var dat = WriteDiscDat(("Alpha (USA)", 2352));

        var result = await SelectAsync(Config(dat), "Alpha (USA).cue:116", "Alpha (USA).bin:2352");

        Chosen(result).Should().BeEmpty();
    }

    // =========================================================================
    // What the next sort will identify
    // =========================================================================

    private string WriteDiscDat(params (string Game, long TrackSize)[] games) => WriteDat("psx.xml", PlayStation, "redump.org",
        [.. games.Select(g => (g.Game, Rom(g.Game + ".cue", 100) + Rom(g.Game + ".bin", g.TrackSize)))]);

    [Theory]
    [InlineData(false, TorrentSortIssue.ChdByNameOff)]
    [InlineData(true, TorrentSortIssue.None)]
    public async Task ChdAndRvz_ShouldBeChosen_AndSayWhatTheSortWillNotIdentify(bool matchChdByName, TorrentSortIssue chdIssue)
    {
        var dat = WriteDiscDat(("Alpha (USA)", 2352), ("Bravo (USA)", 2352), ("Charlie (USA)", 2352));

        var result = await SelectAsync(Config(dat, c => c.MatchChdByName = matchChdByName), "Alpha (USA).chd", "Bravo (USA).rvz", "Charlie (USA).zip");

        result.Files.Select(f => (f.Status, f.SortIssue)).Should().Equal(
            (TorrentFileStatus.Chosen, chdIssue),
            (TorrentFileStatus.Chosen, TorrentSortIssue.RvzNotRead),
            (TorrentFileStatus.Chosen, TorrentSortIssue.None));
        result.CountSortIssues(TorrentSortIssue.RvzNotRead).Should().Be(1);
    }

    [Fact]
    public async Task CompanionFile_ShouldFollowItsGame_WithoutMakingItPresent()
    {
        var dat = WriteDiscDat(("Alpha (USA)", 2352), ("Alpha (Europe)", 2352), ("Bravo (USA)", 2352));

        var result = await SelectAsync(Config(dat), "SBI/Alpha (USA).sbi", "SBI/Alpha (Europe).sbi", "SBI/Bravo (USA).sbi", "Alpha (USA).7z", "Alpha (Europe).7z");

        Chosen(result).Should().Equal("SBI/Alpha (USA).sbi", "Alpha (USA).7z");
        FileOf(result, "SBI/Alpha (USA).sbi").SortIssue.Should().Be(TorrentSortIssue.Companion);
        FileOf(result, "SBI/Alpha (Europe).sbi").Status.Should().Be(TorrentFileStatus.Excluded);
        FileOf(result, "SBI/Bravo (USA).sbi").Status.Should().Be(TorrentFileStatus.Unknown);
        result.MissingGames.Select(g => g.Game).Should().Equal("Bravo (USA)");
    }

    // =========================================================================
    // Filters and 1G1R among the versions of the torrent
    // =========================================================================

    [Fact]
    public async Task OneGameOneRom_ShouldChooseAmongTheVersionsOfTheTorrent_AndNameTheBetterOneItLacks()
    {
        var dat = WriteGameBoyDat("Alpha (USA)", "Alpha (Europe)", "Alpha (Japan)", "Bravo (USA)", "Bravo (Europe)", "Charlie (USA)", "Delta (USA) (Beta)");

        var result = await SelectAsync(
            Config(dat, c => c.Filters.NoIntroExcludeDevVersions = true),
            "Alpha (Japan).zip", "Alpha (Europe).zip", "Bravo (USA).zip", "Bravo (Europe).zip", "Delta (USA) (Beta).zip");

        Chosen(result).Should().Equal("Alpha (Europe).zip", "Bravo (USA).zip");
        FileOf(result, "Alpha (Europe).zip").BetterVersion.Should().Be("Alpha (USA).gb");
        FileOf(result, "Bravo (USA).zip").BetterVersion.Should().BeNull();
        FileOf(result, "Alpha (Japan).zip").Reason!.Key.Should().Be("reason.1g1r_discarded");
        FileOf(result, "Delta (USA) (Beta).zip").Status.Should().Be(TorrentFileStatus.Excluded);
        result.BetterVersionCount.Should().Be(1);
        result.MissingGames.Should().Equal([new TorrentMissingGame(GameBoy, "Charlie (USA)", 1024)], "Alpha has a version chosen");
    }

    [Fact]
    public async Task CloneWhoseParentIsAbsent_ShouldStillCompeteWithTheOtherClones()
    {
        var dat = _tmp.WriteText("clones.xml", $"""
            <?xml version="1.0"?>
            <datafile>
            	<header><name>{GameBoy}</name><homepage>No-Intro</homepage></header>
            	<game name="Alpha (USA)">{Rom("Alpha (USA).gb")}</game>
            	<game name="Alfa (Europe)" cloneof="Alpha (USA)">{Rom("Alfa (Europe).gb")}</game>
            	<game name="Arufa (Japan)" cloneof="Alpha (USA)">{Rom("Arufa (Japan).gb")}</game>
            </datafile>
            """);

        var result = await SelectAsync(Config(dat), "Arufa (Japan).zip", "Alfa (Europe).zip");

        Chosen(result).Should().Equal("Alfa (Europe).zip");
    }

    [Fact]
    public async Task MultiDiscGame_ShouldTakeEveryDisc_AndNameItsBetterVersionOnce()
    {
        var dat = WriteDiscDat(
            ("Alpha (USA) (Disc 1)", 2352), ("Alpha (USA) (Disc 2)", 2352),
            ("Alpha (Europe) (Disc 1)", 2352), ("Alpha (Europe) (Disc 2)", 2352));

        var both = await SelectAsync(Config(dat),
            "Alpha (Europe) (Disc 1).7z", "Alpha (USA) (Disc 1).7z", "Alpha (USA) (Disc 2).7z", "Alpha (Europe) (Disc 2).7z");
        var europe = await SelectAsync(Config(dat), "Alpha (Europe) (Disc 1).7z", "Alpha (Europe) (Disc 2).7z");

        Chosen(both).Should().Equal("Alpha (USA) (Disc 1).7z", "Alpha (USA) (Disc 2).7z");
        europe.ChosenCount.Should().Be(2);
        europe.MissingGames.Should().BeEmpty("the discs of the better version are told by the files chosen in their place");
    }

    [Fact]
    public async Task TrackAbsentFromTheTorrent_ShouldMakeTheGameIncomplete()
    {
        var dat = WriteDiscDat(("Alpha (USA)", 2352), ("Bravo (USA)", 2352));

        var result = await SelectAsync(
            Config(dat, c => c.Filters.NoIntroCompleteMultimediaSetsOnly = true),
            "Alpha (USA).cue:100", "Bravo (USA).cue:100", "Bravo (USA).bin:2352");

        Chosen(result).Should().Equal("Bravo (USA).cue", "Bravo (USA).bin");
        FileOf(result, "Alpha (USA).cue").Reason!.Key.Should().Be("reason.incomplete_disc");
    }

    /// <summary>
    /// The rule of the feature: the files chosen are those a sort of the whole torrent keeps, once downloaded.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Choice_ShouldBeTheOneOfASortOfTheWholeTorrent(bool oneGameOneRom)
    {
        string[] present =
        [
            "Alpha (Europe)", "Alpha (Japan)", "Bravo (USA)", "Bravo (USA) (Rev 1)", "Charlie (Japan)", "Delta (USA) (Beta)",
            "Echo (Europe) (En,Fr,De)", "Echo (Germany)", "Foxtrot (USA) (Unl)"
        ];
        string[] absent = ["Alpha (USA)", "Echo (USA)", "Golf (USA)"];
        static string Content(string name) => "DATA OF " + name;
        var dat = WriteDat("gb.xml", GameBoy, "No-Intro", [.. present.Concat(absent).Select(name =>
            (name, $"""<rom name="{name}.gb" size="{Content(name).Length}" crc="{Crc(Content(name))}"/>"""))]);
        foreach (var name in present)
        {
            _tmp.WriteText(Path.Combine("source", name + ".gb"), Content(name));
        }

        var config = Config(dat, c =>
        {
            c.Filters.OneGameOneRom = oneGameOneRom;
            c.Filters.NoIntroExcludeDevVersions = true;
        });
        var choice = await SelectAsync(config, [.. present.Select(name => $"{name}.gb:{Content(name).Length}")]);
        config.SourceDir = _tmp.GetFilePath("source");
        config.DestinationDir = _tmp.GetFilePath("dest");
        var sort = await _services.Processor.ExecuteAsync(config, isDryRun: true);

        var kept = sort.Items.Where(it => it.Status == FileStatus.Valid).Select(it => Path.GetFileName(it.SourcePath)).ToList();
        kept.Should().NotBeEmpty();
        Chosen(choice).Should().BeEquivalentTo(kept);
    }

    [Theory]
    [InlineData("{0}.zip")]
    [InlineData("{0}.gb")]
    [InlineData("{0}/{0}.gb")]
    public async Task TorrentOfTheWholeDat_ShouldGiveTheGamesOfTheFilteredDat(string form)
    {
        string[] games = ["Alpha (USA)", "Alpha (Europe)", "Alpha (Japan)", "Bravo (Japan)", "Charlie (USA) (Beta)", "Delta (France)", "Delta (Germany)"];
        var dat = WriteGameBoyDat(games);

        var result = await SelectAsync(Config(dat), [.. games.Select(g => string.Format(form, g))]);
        var catalog = await _services.Processor.SelectFromCatalogAsync(Config(dat));

        result.Files.Where(f => f.Status == TorrentFileStatus.Chosen).Select(f => f.Game)
            .Should().BeEquivalentTo(catalog.Items.Where(it => it.Status == FileStatus.Valid).Select(it => it.DatGameName));
        (result.BetterVersionCount, result.MissingGames.Count, result.UnknownCount).Should().Be((0, 0, 0));
    }

    // =========================================================================
    // Names several DATs of a lot know
    // =========================================================================

    // Two DATs that share Castle (USA) and Castle (Europe); only the NES one knows Alpha, only the Game Boy one Bravo
    private SortConfig Lot()
    {
        WriteDat(Path.Combine("dats", "nes.xml"), Nes, "No-Intro",
            Game("Castle (USA)", ".bin", 4096), Game("Castle (Europe)", ".bin", 4096), Game("Alpha (USA)", ".bin", 4096));
        WriteDat(Path.Combine("dats", "gb.xml"), GameBoy, "No-Intro",
            Game("Castle (USA)", ".bin", 1024), Game("Castle (Europe)", ".bin", 1024), Game("Bravo (USA)", ".bin", 1024));
        return Config(_tmp.GetFilePath("dats"));
    }

    [Fact]
    public async Task SharedName_ShouldGoToTheDatNamedByItsFolder_WithoutCompetingInTheOtherOne()
    {
        var result = await SelectAsync(Lot(),
            $"{GameBoy} (20260101-000000)/Castle (USA).zip", $"{GameBoy} (20260101-000000)/Bravo (USA).zip",
            $"{Nes}/Castle (Europe).zip", $"{Nes}/Alpha (USA).zip");

        result.Files.Select(f => f.Dat).Should().Equal(GameBoy, GameBoy, Nes, Nes);
        result.ChosenCount.Should().Be(4, "each platform has its own Castle");
        FileOf(result, $"{Nes}/Castle (Europe).zip").BetterVersion.Should().Be("Castle (USA).bin");
        result.AmbiguousCount.Should().Be(0);
    }

    [Fact]
    public async Task SharedName_ShouldGoToTheDatNamedAsTheTorrent()
    {
        var result = await _services.Processor.SelectTorrentFilesAsync(Lot(), NamedTorrent(GameBoy, "Castle (USA).zip"));

        result.Files.Single().Dat.Should().Be(GameBoy);
        result.Files.Single().IsAmbiguous.Should().BeFalse();
    }

    [Fact]
    public async Task SharedName_ShouldGoToTheDatWithItsSize()
    {
        var result = await SelectAsync(Lot(), "Castle (USA).bin:1024", "Castle (Europe).bin:4096");

        result.Files.Select(f => f.Dat).Should().Equal(GameBoy, Nes);
        result.ChosenCount.Should().Be(2);
    }

    [Fact]
    public async Task NameOfARom_ShouldGoToItsDat_ThoughAnotherFormatHasItsSize()
    {
        WriteDat(Path.Combine("dats", "big.xml"), "Nintendo - Nintendo 64 (BigEndian)", "No-Intro", Game("Alpha (USA)", ".z64"), Game("Bravo (USA)", ".z64"));
        WriteDat(Path.Combine("dats", "swapped.xml"), "Nintendo - Nintendo 64 (ByteSwapped)", "No-Intro", Game("Alpha (USA)", ".v64"), Game("Charlie (USA)", ".v64"));

        var result = await SelectAsync(Config(_tmp.GetFilePath("dats")), "Alpha (USA).z64", "Alpha (USA).v64", "Bravo (USA).v64");

        result.Files.Select(f => (f.Dat, f.IsAmbiguous)).Should().Equal(
            ("Nintendo - Nintendo 64 (BigEndian)", false),
            ("Nintendo - Nintendo 64 (ByteSwapped)", false),
            ("Nintendo - Nintendo 64 (BigEndian)", false));
    }

    [Fact]
    public async Task SharedName_ShouldGoToTheDatThatKnowsTheMostFilesOfItsFolder()
    {
        var result = await SelectAsync(Lot(), "one/Castle (USA).zip", "one/Bravo (USA).zip", "two/Castle (Europe)/a.bin", "two/Alpha (USA)/a.bin");

        result.Files.Select(f => f.Dat).Should().Equal(GameBoy, GameBoy, Nes, Nes);
        result.AmbiguousCount.Should().Be(0);
    }

    [Fact]
    public async Task SharedNameNothingSettles_ShouldBeChosenWhenOneDatKeepsIt()
    {
        var result = await SelectAsync(Lot(), "Castle (USA).zip", "Castle (Europe).zip", "Alpha (USA).zip", "Bravo (USA).zip");

        result.AmbiguousCount.Should().Be(2);
        FileOf(result, "Castle (USA).zip").OtherDats.Should().ContainSingle();
        Chosen(result).Should().Equal("Castle (USA).zip", "Alpha (USA).zip", "Bravo (USA).zip");
    }

    [Fact]
    public async Task Lot_ShouldOnlyListTheAbsentGamesOfThePlatformsOfTheTorrent()
    {
        var logs = new List<LogMessage>();
        var result = await _services.Processor.SelectTorrentFilesAsync(
            Lot(), Torrent("Bravo (USA).zip"), logProgress: new SynchronousProgress<LogMessage>(logs.Add));

        Chosen(result).Should().Equal("Bravo (USA).zip");
        result.MissingGames.Should().OnlyContain(g => g.Dat == GameBoy, "the NES is not a platform of the torrent");
        logs.Should().Contain(l => l.Message.Key == "log.torrent_selection_summary");
    }

    // =========================================================================
    // Catalogs left out
    // =========================================================================

    [Fact]
    public async Task MameDat_ShouldBeRefused()
    {
        var dat = _tmp.WriteText("mame.xml", """
            <?xml version="1.0"?>
            <datafile>
            	<header><name>MAME</name></header>
            	<machine name="alpha"><description>Alpha</description><rom name="a" size="1" crc="00000001"/><driver status="good"/></machine>
            </datafile>
            """);

        await FluentActions.Awaiting(() => SelectAsync(Config(dat), "alpha.zip")).Should().ThrowAsync<TorrentCatalogException>();
    }

    [Fact]
    public async Task SoftwareList_ShouldBeRefused()
    {
        var dat = _tmp.WriteText("megadriv.xml", """
            <?xml version="1.0"?>
            <softwarelist name="megadriv" description="Sega Mega Drive/Genesis cartridges">
            	<software name="alpha"><description>Alpha (USA)</description><year>1990</year><publisher>Some</publisher>
            		<part name="cart" interface="megadriv_cart"><dataarea name="rom" size="1"><rom name="a.bin" size="1" crc="00000001"/></dataarea></part>
            	</software>
            </softwarelist>
            """);

        await FluentActions.Awaiting(() => SelectAsync(Config(dat), "alpha.zip")).Should().ThrowAsync<TorrentCatalogException>();
    }

    // =========================================================================
    // What is written
    // =========================================================================

    private TorrentSelectionOutput Output(TorrentListFormat format, bool report = false) => new(
        _tmp.GetFilePath("set.torrent"), _tmp.GetFilePath("list.txt"), format, report ? _tmp.GetFilePath("report.csv") : null);

    private static readonly string[] OutputGames = ["Alpha (USA)", "Bravo (USA)", "Charlie (USA)", "Charlie (Europe)", "Delta (USA)", "Echo (USA)"];

    private static readonly string[] OutputFiles =
    [
        "Alpha (USA).zip", "Charlie (Europe).zip", "Echo (USA).zip", "Delta (USA).zip", "0#pad", "sub/Bravo (USA).zip", "Charlie (USA).zip"
    ];

    [Fact]
    public async Task Aria2List_ShouldHoldTheTorrentThenTheNumbersInRanges_PaddingCounted()
    {
        var dat = WriteGameBoyDat(OutputGames);

        await _services.Processor.SelectTorrentFilesAsync(Config(dat), Torrent(OutputFiles), Output(TorrentListFormat.Aria2));

        var bytes = await File.ReadAllBytesAsync(_tmp.GetFilePath("list.txt"));
        Encoding.UTF8.GetString(bytes).Split(Environment.NewLine).Should().Equal(
            _tmp.GetFilePath("set.torrent"), "  select-file=1,3-4,6-7", string.Empty);
    }

    [Theory]
    [InlineData(new[] { 1 }, "1")]
    [InlineData(new[] { 9, 8, 1, 4, 7 }, "1,4,7-9")]
    [InlineData(new[] { 1, 2, 4, 5 }, "1-2,4-5")]
    public void FormatNumbers_ShouldGatherConsecutiveNumbers(int[] numbers, string expected) =>
        TorrentSelectionWriter.FormatNumbers(numbers).Should().Be(expected);

    [Fact]
    public async Task PathList_ShouldHoldThePathsInTheOrderOfTheTorrent()
    {
        var dat = WriteGameBoyDat(OutputGames);

        await _services.Processor.SelectTorrentFilesAsync(Config(dat), Torrent(OutputFiles), Output(TorrentListFormat.Paths));

        (await File.ReadAllBytesAsync(_tmp.GetFilePath("list.txt")))[0].Should().Be((byte)'A', "no byte order mark");
        (await File.ReadAllLinesAsync(_tmp.GetFilePath("list.txt"))).Should().Equal(
            "Alpha (USA).zip", "Echo (USA).zip", "Delta (USA).zip", "sub/Bravo (USA).zip", "Charlie (USA).zip");
        Directory.GetFiles(_tmp.Path).Select(Path.GetFileName).Should().BeEquivalentTo("gb.xml", "list.txt");
    }

    [Fact]
    public async Task Report_ShouldHoldALinePerFile_ThenTheGamesAbsent()
    {
        var dat = WriteGameBoyDat(OutputGames);

        await _services.Processor.SelectTorrentFilesAsync(
            Config(dat), Torrent("Charlie (Europe).zip", "0#pad", "Foxtrot (USA).zip"), Output(TorrentListFormat.Aria2, report: true));

        var rows = (await File.ReadAllLinesAsync(_tmp.GetFilePath("report.csv"))).Select(line => line.Split(';')).ToList();
        rows[0].Should().Equal(TorrentSelectionWriter.ReportHeaders);
        rows.Should().OnlyContain(row => row.Length == rows[0].Length);
        rows[1].Should().Equal(
            "1", "Charlie (Europe).zip", "1024", "chosen", "game_name", "Charlie (Europe)", GameBoy, "",
            "1G1R : meilleure version", "reason.1g1r_winner", "Charlie (USA).gb", "", "");
        rows[2].Take(5).Should().Equal("3", "Foxtrot (USA).zip", "1024", "unknown", "kept_by_name");
        rows.Skip(3).Select(row => (row[3], row[5])).Should().BeEquivalentTo(
            [("missing", "Alpha (USA)"), ("missing", "Bravo (USA)"), ("missing", "Delta (USA)"), ("missing", "Echo (USA)")]);
    }

    [Fact]
    public async Task Report_ShouldTellAFormerName()
    {
        var dat = WriteDiscDat(("Alpha (Europe) (Rev 1)", 2352));

        await _services.Processor.SelectTorrentFilesAsync(
            Config(dat), Torrent("Alpha (Europe) (v1.1).7z", "Alpha (Europe) (v1.1).sbi"), Output(TorrentListFormat.Aria2, report: true));

        var rows = (await File.ReadAllLinesAsync(_tmp.GetFilePath("report.csv"))).Select(line => line.Split(';')).ToList();
        rows.Skip(1).Select(row => (row[4], row[5])).Should().Equal(("former_name", "Alpha (Europe) (Rev 1)"), ("companion", "Alpha (Europe) (Rev 1)"));
    }

    [Theory]
    [InlineData("Zulu (USA).zip", "log.torrent_nothing_recognized")]
    [InlineData("Alpha (USA) (Beta).zip", "log.torrent_nothing_chosen")]
    public async Task NoFileChosen_ShouldWriteNothing_AndSayWhy(string file, string expectedLog)
    {
        var dat = WriteGameBoyDat("Alpha (USA) (Beta)");
        var logs = new List<LogMessage>();
        _tmp.WriteText("list.txt", "kept");

        var result = await _services.Processor.SelectTorrentFilesAsync(
            Config(dat, c => c.Filters.NoIntroExcludeDevVersions = true), Torrent(file), Output(TorrentListFormat.Aria2, report: true),
            logProgress: new SynchronousProgress<LogMessage>(logs.Add));

        result.ChosenCount.Should().Be(0);
        File.ReadAllText(_tmp.GetFilePath("list.txt")).Should().Be("kept");
        File.Exists(_tmp.GetFilePath("report.csv")).Should().BeFalse();
        logs.Should().ContainSingle(l => l.Level == LogLevel.Warn).Which.Message.Key.Should().Be(expectedLog);
    }

    [Theory]
    [InlineData("set.torrent", null)]
    [InlineData("gb.xml", null)]
    [InlineData("list.txt", "set.torrent")]
    [InlineData("list.txt", "gb.xml")]
    [InlineData("list.txt", "list.txt")]
    public async Task OutputOverAFileReadOrTheOtherOutput_ShouldBeRefusedBeforeAnythingIsWritten(string list, string? report)
    {
        var dat = WriteGameBoyDat("Alpha (USA)");
        _tmp.WriteText("set.torrent", "torrent");
        var before = await File.ReadAllTextAsync(dat);
        var output = new TorrentSelectionOutput(
            _tmp.GetFilePath("set.torrent"), _tmp.GetFilePath(list), TorrentListFormat.Paths, report is null ? null : _tmp.GetFilePath(report));

        await FluentActions.Awaiting(() => _services.Processor.SelectTorrentFilesAsync(Config(dat), Torrent("Alpha (USA).zip"), output))
            .Should().ThrowAsync<InvalidOperationException>();

        (await File.ReadAllTextAsync(dat)).Should().Be(before);
        (await File.ReadAllTextAsync(_tmp.GetFilePath("set.torrent"))).Should().Be("torrent");
        Directory.GetFiles(_tmp.Path).Should().HaveCount(2);
    }

    [Fact]
    public async Task TorrentPathWithALineBreak_ShouldBeRefusedForAria2()
    {
        var dat = WriteGameBoyDat("Alpha (USA)");
        var output = new TorrentSelectionOutput(_tmp.GetFilePath("a\n  dir=b.torrent"), _tmp.GetFilePath("list.txt"), TorrentListFormat.Aria2);

        await FluentActions.Awaiting(() => _services.Processor.SelectTorrentFilesAsync(Config(dat), Torrent("Alpha (USA).zip"), output))
            .Should().ThrowAsync<InvalidOperationException>();
        File.Exists(_tmp.GetFilePath("list.txt")).Should().BeFalse();
    }

    [Fact]
    public async Task ReportThatCannotBeWritten_ShouldLeaveNoList()
    {
        var dat = WriteGameBoyDat("Alpha (USA)");
        var output = new TorrentSelectionOutput(
            _tmp.GetFilePath("set.torrent"), _tmp.GetFilePath("list.txt"), TorrentListFormat.Paths, _tmp.GetFilePath(Path.Combine("absent", "report.csv")));

        await FluentActions.Awaiting(() => _services.Processor.SelectTorrentFilesAsync(Config(dat), Torrent("Alpha (USA).zip"), output))
            .Should().ThrowAsync<IOException>();

        Directory.GetFiles(_tmp.Path).Select(Path.GetFileName).Should().Equal("gb.xml");
    }

    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
