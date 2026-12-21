using System.IO.Compression;
using System.IO.Hashing;
using System.Text;
using FluentAssertions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.Core.Tests;

/// <summary>
/// The games of a DAT that the folders of a collection hold (<see cref="SortProcessorService.ReadCollectionAsync"/>): whole,
/// incomplete or known by the name of a disc image, found by content whatever the filters say. Every read is checked to
/// leave the files of the collection as they were.
/// </summary>
public sealed class OwnedCollectionTests : IDisposable
{
    private const string GameBoy = "Nintendo - Game Boy";
    private const string Color = "Nintendo - Game Boy Color";
    private const string Racer = "Racer (Europe)";
    private const string RacerJapan = "Racer (Japan)";

    private readonly TempDirectoryFixture _tmp = new();
    private readonly CoreTestServices _services = new();
    private readonly List<LogMessage> _logs = [];

    public void Dispose() => _tmp.Dispose();

    private static byte[] Bytes(string text) => Encoding.ASCII.GetBytes(text);

    private static string Rom(string name, byte[] content) =>
        $"""<rom name="{name}" size="{content.Length}" crc="{Crc32.HashToUInt32(content):x8}"/>""";

    // A game of one ROM, whose content is its name
    private static (string Game, string Roms) Game(string name) => (name, Rom(name + ".gb", Bytes(name)));

    private static byte[] Cue(string game) => Bytes(
        $"FILE \"{game} (Track 1).bin\" BINARY\r\n  TRACK 01 MODE2/2352\r\n    INDEX 01 00:00:00\r\n" +
        $"FILE \"{game} (Track 2).bin\" BINARY\r\n  TRACK 02 AUDIO\r\n    INDEX 01 00:00:00\r\n");

    // A disc of two tracks, whose audio is that of every other disc
    private static (string Name, byte[] Content)[] DiscFiles(string game) =>
    [
        (game + ".cue", Cue(game)),
        (game + " (Track 1).bin", Bytes("data of " + game)),
        (game + " (Track 2).bin", Bytes("audio shared by every disc"))
    ];

    private static (string Game, string Roms) Disc(string game) => (game, string.Concat(DiscFiles(game).Select(f => Rom(f.Name, f.Content))));

    private string WriteDat(string path, string name, string homepage, params (string Game, string Roms)[] games) =>
        _tmp.WriteText(path, $"""
            <?xml version="1.0"?>
            <datafile>
            	<header><name>{name}</name><description>{name}</description><version>1</version><homepage>{homepage}</homepage></header>
            {string.Concat(games.Select(g => $"	<game name=\"{g.Game}\"><description>{g.Game}</description>{g.Roms}</game>\n"))}
            </datafile>
            """);

    private string WriteGameBoyDat(params string[] games) => WriteDat("gb.xml", GameBoy, "No-Intro", [.. games.Select(Game)]);

    private string WriteDiscDat(params string[] games) => WriteDat("psx.xml", "Sony - PlayStation", "redump.org", [.. games.Select(Disc)]);

    private void WriteDisc(string folder, string game, Func<string, bool>? keep = null)
    {
        foreach (var (name, content) in DiscFiles(game).Where(f => keep?.Invoke(f.Name) != false))
        {
            _tmp.WriteBytes(Path.Combine(folder, name), content);
        }
    }

    private void WriteZip(string path, params (string Name, byte[] Content)[] members)
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, content) in members)
            {
                using var entry = zip.CreateEntry(name).Open();
                entry.Write(content);
            }
        }

        _tmp.WriteBytes(path, stream.ToArray());
    }

    private static SortConfig Config(string? dat, Action<SortConfig>? configure = null)
    {
        var config = new SortConfig { SourceDir = string.Empty, DestinationDir = string.Empty, DatFile = dat, DatRecursive = true };
        configure?.Invoke(config);
        return config;
    }

    private Task<OwnedCollection> ReadAsync(string dat, params string[] folders) => ReadAsync(Config(dat), folders);

    private async Task<OwnedCollection> ReadAsync(SortConfig config, params string[] folders)
    {
        var paths = folders.Length == 0 ? [_tmp.GetFilePath("owned")] : folders.Select(_tmp.GetFilePath).ToArray();
        var before = Snapshot();
        var collection = await _services.Processor.ReadCollectionAsync(config, paths, logProgress: new ListProgress(_logs));
        Snapshot().Should().Equal(before, "a collection is only read");
        return collection;
    }

    private List<string> Snapshot() => [.. new DirectoryInfo(_tmp.Path).EnumerateFiles("*", SearchOption.AllDirectories)
        .Select(f => $"{f.FullName}|{f.Length}|{f.LastWriteTimeUtc.Ticks}|{Crc32.HashToUInt32(File.ReadAllBytes(f.FullName))}")
        .Order(StringComparer.Ordinal)];

    private sealed class ListProgress(List<LogMessage> logs) : IProgress<LogMessage>
    {
        public void Report(LogMessage value) => logs.Add(value);
    }

    private static IReadOnlyDictionary<string, OwnedGame> GamesOf(OwnedCollection collection) => collection.Dats.Should().ContainSingle().Subject.Games;

    [Fact]
    public async Task Files_ShouldBeFoundByTheirContent_WhateverTheirNameAndTheirContainer()
    {
        var dat = WriteGameBoyDat("Alpha (USA)", "Bravo (USA)", "Charlie (USA)", "Delta (USA)");
        _tmp.WriteBytes(Path.Combine("owned", "Alpha (USA).gb"), Bytes("Alpha (USA)"));
        _tmp.WriteBytes(Path.Combine("owned", "sub", "wrong name.gb"), Bytes("Bravo (USA)"));
        WriteZip(Path.Combine("owned", "pack.zip"), ("c.gb", Bytes("Charlie (USA)")));
        _tmp.WriteBytes(Path.Combine("owned", "Delta (USA).gb"), Bytes("another content"));

        var collection = await ReadAsync(dat);

        GamesOf(collection).Should().BeEquivalentTo(new Dictionary<string, OwnedGame>
        {
            ["Alpha (USA)"] = new(_tmp.GetFilePath(Path.Combine("owned", "Alpha (USA).gb"))),
            ["Bravo (USA)"] = new(_tmp.GetFilePath(Path.Combine("owned", "sub", "wrong name.gb"))),
            ["Charlie (USA)"] = new(_tmp.GetFilePath(Path.Combine("owned", "pack.zip")))
        });
        (collection.FileCount, collection.UnknownCount, collection.WholeCount, collection.IncompleteCount).Should().Be((4, 1, 3, 0));
        _logs.Should().ContainSingle(m => m.Message.Key == "log.collection_read");
    }

    [Fact]
    public async Task CopierHeader_ShouldNotHideAGame()
    {
        var content = Enumerable.Range(0, 16384).Select(i => (byte)(i * 7)).ToArray();
        var dat = WriteDat("nes.xml", "Nintendo - Nintendo Entertainment System", "No-Intro", ("Echo (USA)", Rom("Echo (USA).nes", content)));
        byte[] header = [(byte)'N', (byte)'E', (byte)'S', 0x1A, 1, 0, .. new byte[10]];
        _tmp.WriteBytes(Path.Combine("owned", "Echo (USA).nes"), [.. header, .. content]);

        GamesOf(await ReadAsync(dat)).Should().ContainKey("Echo (USA)").WhoseValue.IsWhole.Should().BeTrue();
        GamesOf(await ReadAsync(Config(dat, c => c.Filters.DetectCopierHeaders = false))).Should().BeEmpty();
    }

    [Fact]
    public async Task VersionTheFiltersExclude_ShouldBeOwnedAllTheSame()
    {
        var dat = WriteGameBoyDat("Alpha (USA)", "Alpha (Japan)", "Alpha (USA) (Beta)");
        foreach (var game in new[] { "Alpha (USA)", "Alpha (Japan)", "Alpha (USA) (Beta)" })
        {
            _tmp.WriteBytes(Path.Combine("owned", game + ".gb"), Bytes(game));
        }

        var collection = await ReadAsync(Config(dat, c => c.Filters = new FilterConfig
        {
            OneGameOneRom = true,
            PriorityLanguages = ["en"],
            PriorityCountries = ["US"]
        }));

        GamesOf(collection).Should().HaveCount(3);
    }

    [Fact]
    public async Task Disc_ShouldBeWholeWithAllItsTracks_OnTheDiskAsInAnArchive()
    {
        var dat = WriteDiscDat(Racer, "Pilot (Europe)");
        WriteDisc(Path.Combine("owned", Racer), Racer);
        WriteZip(Path.Combine("owned", "Pilot (Europe).zip"), DiscFiles("Pilot (Europe)"));

        var collection = await ReadAsync(dat);

        GamesOf(collection).Should().BeEquivalentTo(new Dictionary<string, OwnedGame>
        {
            [Racer] = new(_tmp.GetFilePath(Path.Combine("owned", Racer, Racer + ".cue"))),
            ["Pilot (Europe)"] = new(_tmp.GetFilePath(Path.Combine("owned", "Pilot (Europe).zip")))
        });
        collection.UnknownCount.Should().Be(0);
    }

    [Fact]
    public async Task DiscThatLacksATrack_ShouldBeIncomplete_WithTheRomsItHas()
    {
        var dat = WriteDiscDat(Racer);
        WriteDisc("owned", Racer, name => !name.Contains("Track 1"));

        var collection = await ReadAsync(dat);

        var game = GamesOf(collection).Should().ContainKey(Racer).WhoseValue;
        game.IsWhole.Should().BeFalse();
        game.Roms.Should().BeEquivalentTo(Racer + ".cue", Racer + " (Track 2).bin");
        (collection.WholeCount, collection.IncompleteCount).Should().Be((0, 1));
    }

    [Fact]
    public async Task TrackSharedByTwoDiscs_ShouldNotMakeAnIncompleteDiscOfTheOneNotOwned()
    {
        var dat = WriteDiscDat(RacerJapan, Racer);
        WriteDisc("owned", Racer);

        var collection = await ReadAsync(dat);

        GamesOf(collection).Keys.Should().Equal(Racer);
        GamesOf(collection)[Racer].IsWhole.Should().BeTrue("its shared track is a file of its own");
    }

    [Fact]
    public async Task GameWhoseContentIsThatOfAnother_ShouldBeOwnedToo_AtTheSamePlace()
    {
        var content = Bytes("one content");
        var dat = WriteDat("gb.xml", GameBoy, "No-Intro", ("Alpha (USA)", Rom("Alpha (USA).gb", content)), ("Alpha (Europe)", Rom("Alpha (Europe).gb", content)));
        _tmp.WriteBytes(Path.Combine("owned", "Alpha (Europe).gb"), content);

        var games = GamesOf(await ReadAsync(dat));

        games.Keys.Should().BeEquivalentTo("Alpha (USA)", "Alpha (Europe)");
        games.Values.Should().OnlyContain(g => g.IsWhole && g.Path == _tmp.GetFilePath(Path.Combine("owned", "Alpha (Europe).gb")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ChdAndRvz_ShouldBeKnownByTheirName_WhateverTheOption(bool matchChdByName)
    {
        var dat = WriteDiscDat(Racer, RacerJapan, "Pilot (Europe) (Rev 1)", "Broken (Europe)", "Absent (Europe)");
        _tmp.WriteBytes(Path.Combine("owned", Racer + ".chd"), ChdTestFile.Create("racer"));
        _tmp.WriteBytes(Path.Combine("owned", RacerJapan + ".rvz"), Bytes("RVZ"));
        _tmp.WriteBytes(Path.Combine("owned", "Pilot (Europe) (v1.1).chd"), ChdTestFile.Create("pilot"));
        _tmp.WriteBytes(Path.Combine("owned", "Broken (Europe).chd"), ChdTestFile.Create("broken")[..50]);
        _tmp.WriteBytes(Path.Combine("owned", "Not In The Dat (Europe).chd"), ChdTestFile.Create("other"));
        _tmp.WriteBytes(Path.Combine("owned", "Absent (Europe).txt"), Bytes("a note"));

        var collection = await ReadAsync(Config(dat, c => c.MatchChdByName = matchChdByName));

        GamesOf(collection).Keys.Should().BeEquivalentTo([Racer, RacerJapan, "Pilot (Europe) (Rev 1)"], "a damaged CHD is of no game");
        GamesOf(collection).Values.Should().OnlyContain(g => g.IsWhole && g.IsKnownByName);
        GamesOf(collection)[Racer].Path.Should().Be(_tmp.GetFilePath(Path.Combine("owned", Racer + ".chd")));
        (collection.KnownByNameCount, collection.UnknownCount).Should().Be((3, 3));
        _logs.Should().ContainSingle(m => m.Message.Key == "log.collection_known_by_name");
    }

    [Fact]
    public async Task Chd_ShouldCompleteAGameOwnedInPart_AndNeverHideOneOwnedByItsContent()
    {
        var dat = WriteDiscDat(Racer, RacerJapan);
        WriteDisc(Path.Combine("owned", "tracks"), Racer, name => !name.Contains("Track 1"));
        WriteDisc(Path.Combine("owned", "tracks"), RacerJapan);
        _tmp.WriteBytes(Path.Combine("owned", "chd", Racer + ".chd"), ChdTestFile.Create("racer"));
        _tmp.WriteBytes(Path.Combine("owned", "chd", RacerJapan + ".chd"), ChdTestFile.Create("japan"));

        var games = GamesOf(await ReadAsync(dat));

        games[Racer].Should().Be(new OwnedGame(_tmp.GetFilePath(Path.Combine("owned", "chd", Racer + ".chd")), IsKnownByName: true));
        games[RacerJapan].Should().Be(new OwnedGame(_tmp.GetFilePath(Path.Combine("owned", "tracks", RacerJapan + ".cue"))));
    }

    [Fact]
    public async Task RomOfTwoDatsOfALot_ShouldBeOwnedInBoth()
    {
        var shared = Bytes("Dual (World)");
        WriteDat(Path.Combine("dats", "gb.xml"), GameBoy, "No-Intro", ("Dual (World)", Rom("Dual (World).gb", shared)), Game("Alpha (USA)"));
        WriteDat(Path.Combine("dats", "gbc.xml"), Color, "No-Intro", ("Dual (World) (GB Compatible)", Rom("Dual (World) (GB Compatible).gbc", shared)));
        WriteDat(Path.Combine("dats", "other.xml"), "Sega - Game Gear", "No-Intro", Game("Unrelated (USA)"));
        var path = _tmp.WriteBytes(Path.Combine("owned", "dual.gb"), shared);

        var collection = await ReadAsync(_tmp.GetFilePath("dats"));

        collection.Dats.Select(d => (d.Name, string.Join(',', d.Games.Keys))).Should().Equal(
            (GameBoy, "Dual (World)"), (Color, "Dual (World) (GB Compatible)"), ("Sega - Game Gear", string.Empty));
        collection.Dats.SelectMany(d => d.Games.Values).Should().OnlyContain(g => g.IsWhole && g.Path == path);
    }

    [Fact]
    public async Task ChdInALot_ShouldBeOfTheDatThatNamesIt()
    {
        WriteDat(Path.Combine("dats", "a.xml"), "Sega - Saturn", "redump.org", Disc("Pilot (Europe)"));
        WriteDat(Path.Combine("dats", "b.xml"), "Sony - PlayStation", "redump.org", Disc(Racer));
        _tmp.WriteBytes(Path.Combine("owned", Racer + ".chd"), ChdTestFile.Create("racer"));

        var collection = await ReadAsync(_tmp.GetFilePath("dats"));

        collection.Dats.Select(d => d.Games.Count).Should().Equal(0, 1);
        collection.Dats[1].Games.Keys.Should().Equal(Racer);
    }

    [Fact]
    public async Task SortedDestination_ShouldBeReadWithItsSubfolders_WithoutWhatAPurgeSetAside()
    {
        var dat = WriteGameBoyDat("Alpha (USA)", "Bravo (USA)");
        _tmp.WriteBytes(Path.Combine("source", "a.gb"), Bytes("Alpha (USA)"));
        await _services.Processor.ExecuteAsync(
            new SortConfig { SourceDir = _tmp.GetFilePath("source"), DestinationDir = _tmp.GetFilePath("sorted"), DatFile = dat, Pattern = "{title}" }, isDryRun: false);
        _tmp.WriteBytes(Path.Combine("sorted", "_purged", "2026-12-01", "b.gb"), Bytes("Bravo (USA)"));

        var collection = await ReadAsync(Config(dat, c => c.Recursive = false), "sorted");

        GamesOf(collection).Keys.Should().Equal("Alpha (USA)");
        collection.FileCount.Should().Be(1, "neither the marker nor the quarantine is of the collection");
    }

    [Fact]
    public async Task FolderInsideAnother_ShouldBeReadOnce()
    {
        var dat = WriteGameBoyDat("Alpha (USA)", "Bravo (USA)");
        _tmp.WriteBytes(Path.Combine("owned", "sub", "a.gb"), Bytes("Alpha (USA)"));
        _tmp.WriteBytes(Path.Combine("more", "b.gb"), Bytes("Bravo (USA)"));

        var collection = await ReadAsync(dat, Path.Combine("owned", "sub"), "owned", "more", "owned");

        collection.FileCount.Should().Be(2);
        GamesOf(collection).Should().HaveCount(2);
        collection.Folders.Should().HaveCount(4, "it tells what was asked");
    }

    [Fact]
    public async Task FolderWithoutAnyFile_ShouldGiveAnEmptyCollection()
    {
        var dat = WriteGameBoyDat("Alpha (USA)");
        _tmp.CreateSubdirectory("owned");

        var collection = await ReadAsync(dat);

        GamesOf(collection).Should().BeEmpty();
        _logs.Where(m => m.Level == LogLevel.Warn).Should().ContainSingle().Which.Message.Key.Should().Be("log.collection_empty");
    }

    [Fact]
    public async Task Refusals_ShouldComeBeforeAnyRead()
    {
        var dat = WriteGameBoyDat("Alpha (USA)");
        _tmp.CreateSubdirectory("owned");
        var mame = _tmp.WriteText("mame.xml", """
            <?xml version="1.0"?>
            <mame build="0.289"><machine name="pacman"><description>Pac-Man</description><rom name="a" size="1" crc="00000001"/></machine></mame>
            """);

        (await FluentActions.Awaiting(() => ReadAsync(dat, "owned", "gone")).Should().ThrowAsync<DirectoryNotFoundException>())
            .Which.Message.Should().Contain("gone");
        await FluentActions.Awaiting(() => ReadAsync(Config(null))).Should().ThrowAsync<InvalidOperationException>();
        await FluentActions.Awaiting(() => ReadAsync(Config(mame, c => c.NamingConvention = NamingConvention.Mame)))
            .Should().ThrowAsync<TorrentCatalogException>();
    }

    [Fact]
    public async Task InterruptedRead_ShouldKeepTheChecksumsAlreadyComputed()
    {
        var dat = WriteGameBoyDat("Alpha (USA)", "Bravo (USA)");
        var first = _tmp.WriteBytes(Path.Combine("owned", "a.gb"), Bytes("Alpha (USA)"));
        _tmp.WriteBytes(Path.Combine("owned", "b.gb"), Bytes("Bravo (USA)"));
        var cachePath = _tmp.GetFilePath(Path.Combine("cache", "crc_cache.json"));
        var crcCache = new CrcCacheService(cachePath);
        var processor = new SortProcessorService(
            _services.ChecksumService, _services.DatService, _services.NoIntroParser, _services.FilterService, _services.Organizer,
            _services.I18n, _services.OpticalCompanionService, _services.MameParser, _services.Patches, crcCache, _services.PatchLinks, _services.Frontends);
        using var stop = new CancellationTokenSource();
        var progress = new StopOnFirstFile(stop);

        await FluentActions.Awaiting(() => processor.ReadCollectionAsync(Config(dat), [_tmp.GetFilePath("owned")], progress, cancellationToken: stop.Token))
            .Should().ThrowAsync<OperationCanceledException>();

        new CrcCacheService(cachePath).Get(first).Should().NotBeNull();
    }

    private sealed class StopOnFirstFile(CancellationTokenSource stop) : IProgress<SortProgress>
    {
        public void Report(SortProgress value)
        {
            if (value.Message?.Key == "progress.analyzing_file")
            {
                stop.Cancel();
            }
        }
    }

    [Fact]
    public async Task Collection_ShouldOnlyBeReadAgain_WhenItsFoldersItsDatsOrItsIdentificationChange()
    {
        var dat = WriteGameBoyDat("Alpha (USA)");
        _tmp.WriteBytes(Path.Combine("owned", "a.gb"), Bytes("Alpha (USA)"));
        var owned = _tmp.GetFilePath("owned");
        var collection = await ReadAsync(dat);

        collection.IsReadFor(Config(dat), [owned + Path.DirectorySeparatorChar]).Should().BeTrue();
        collection.IsReadFor(Config(dat, c =>
        {
            c.Filters.OneGameOneRom = true;
            c.Filters.PriorityLanguages = ["fr"];
            c.MatchChdByName = true;
            c.Recursive = false;
            c.SourceDir = _tmp.GetFilePath("elsewhere");
        }), [owned]).Should().BeTrue("the filters say nothing of what is owned");

        collection.IsReadFor(Config(dat), [owned, _tmp.GetFilePath("more")]).Should().BeFalse();
        collection.IsReadFor(Config(dat + "2"), [owned]).Should().BeFalse();
        foreach (var change in new Action<SortConfig>[]
                 {
                     c => c.DatRecursive = false, c => c.ExcludedDats = ["x"], c => c.VerifySha1 = true, c => c.VerifyArchiveContents = true,
                     c => c.Filters.ScanArchives = !c.Filters.ScanArchives, c => c.Filters.DetectCopierHeaders = !c.Filters.DetectCopierHeaders,
                     c => c.PatchDir = _tmp.GetFilePath("patches")
                 })
        {
            collection.IsReadFor(Config(dat, change), [owned]).Should().BeFalse();
        }
    }

    [Fact]
    public async Task CatalogReadAgain_ShouldBeRecognizedUntilTheDatChanges()
    {
        var dat = WriteGameBoyDat("Alpha (USA)");
        _tmp.WriteBytes(Path.Combine("owned", "a.gb"), Bytes("Alpha (USA)"));
        var collection = await ReadAsync(dat);

        collection.IsReadWith(await _services.DatService.ParseDatFileAsync(dat), dat).Should().BeTrue();
        WriteGameBoyDat("Alpha (USA)", "Bravo (USA)");
        collection.IsReadWith(await _services.DatService.ParseDatFileAsync(dat), dat).Should().BeFalse();
    }
}
