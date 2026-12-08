using System.Security.Cryptography;
using System.Text;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;

namespace RomSieve.Core.Tests;

/// <summary>
/// The RetroAchievements step of a run (<see cref="RetroAchievementsMatcher"/>), with data of the tests given by a fake
/// service (never real RetroAchievements data): the hash of each file by the rule of its system (the MD5 of the DAT when
/// it is the right one, otherwise computed after the header or in the big-endian order), the systems of the platform of
/// the DAT only, the files and DATs it says nothing of, the catalog without files, the filter, the 1G1R criterion and its
/// explanation, the recalculation of a game, and the lines of the log.
/// </summary>
public sealed class RetroAchievementsMatcherTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    private const string Nes = "Nintendo - Nintendo Entertainment System";
    private const string Snes = "Nintendo - Super Nintendo Entertainment System";
    private const string MegaDrive = "Sega - Mega Drive - Genesis";

    private readonly CoreTestServices _services = new();
    private readonly TempDirectoryFixture _temp = new();
    private readonly FakeRetroAchievements _retroAchievements = new();
    private readonly SortProcessorService _processor;
    private readonly string _src;

    public RetroAchievementsMatcherTests()
    {
        _processor = new SortProcessorService(
            _services.ChecksumService, _services.DatService, _services.NoIntroParser, _services.FilterService,
            _services.Organizer, _services.I18n, _services.OpticalCompanionService, _services.MameParser, _services.Patches,
            _services.CrcCache, _services.PatchLinks, _services.Frontends, journalService: null, retroAchievements: _retroAchievements)
        {
            Clock = new FixedClock(Now)
        };
        _src = _temp.CreateSubdirectory("src");
    }

    public void Dispose() => _temp.Dispose();

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeRetroAchievements : IRetroAchievementsService
    {
        public RetroAchievementsSnapshot Snapshot { get; set; } = new(RetroAchievementsData.Empty, null);

        public string CachePath => "unused";
        public string KeyPath => "unused";
        public IReadOnlyList<int> SupportedSystems => [];
        public RetroAchievementsSnapshot Load() => Snapshot;
        public string? LoadApiKey() => null;
        public void SaveApiKey(string? apiKey) => throw new NotSupportedException();

        public Task<RetroAchievementsUpdateResult> UpdateAsync(
            string apiKey,
            IReadOnlyCollection<int> systemIds,
            IProgress<RetroAchievementsUpdateProgress>? progress = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class LogCollector : IProgress<LogMessage>
    {
        public List<LogMessage> Messages { get; } = [];
        public void Report(LogMessage value) => Messages.Add(value);
        public IEnumerable<LocalizedMessage> Keyed(string key) => Messages.Select(m => m.Message).Where(m => m.Key == key);
    }

    /// <summary>A game of the data of the tests: its system, its number and the hashes it recognizes.</summary>
    private sealed record KnownGame(int System, int Id, params string[] Hashes);

    /// <summary>Gives the step data for <paramref name="systems"/>, each with its games (a system may have none).</summary>
    private void Knows(DateTimeOffset downloadedAt, int[] systems, params KnownGame[] games) =>
        _retroAchievements.Snapshot = new(
            new RetroAchievementsData(
                systems.ToDictionary(
                    id => id,
                    id => new RetroAchievementsSystemData(
                        id,
                        downloadedAt,
                        [.. games.Where(g => g.System == id).Select(g => new RetroAchievementsGame(g.Id, $"Game {g.Id}", 10, 50, g.Hashes))])),
                null),
            null);

    private void Knows(params KnownGame[] games) =>
        Knows(Now.AddDays(-2), [.. games.Select(g => g.System).Distinct()], games);

    private static byte[] Data(int size, int seed = 1)
    {
        var data = new byte[size];
        new Random(seed).NextBytes(data);
        return data;
    }

    private static byte[] Header(string signature, int size, int offset = 0)
    {
        var header = new byte[size];
        Encoding.ASCII.GetBytes(signature).CopyTo(header, offset);
        return header;
    }

    private static string Md5(ReadOnlySpan<byte> data) => Convert.ToHexStringLower(MD5.HashData(data));

    private static string Crc(byte[] data) => System.IO.Hashing.Crc32.HashToUInt32(data).ToString("x8");

    /// <summary>A ROM of a DAT: its file name, the data the DAT lists, and the MD5 the DAT gives (that of the data by default).</summary>
    private sealed record DatRom(string Name, byte[] Content, string? Md5 = "")
    {
        public string? DatMd5 => Md5 == "" ? RetroAchievementsMatcherTests.Md5(Content) : Md5;
    }

    private string WriteDat(string datName, params DatRom[] roms)
    {
        var games = string.Concat(roms.Select(rom =>
        {
            var game = Path.GetFileNameWithoutExtension(rom.Name);
            var md5 = rom.DatMd5 is null ? "" : $" md5=\"{rom.DatMd5}\"";
            return $"""<game name="{game}"><description>{game}</description><rom name="{rom.Name}" size="{rom.Content.Length}" crc="{Crc(rom.Content)}"{md5}/></game>""";
        }));
        return _temp.WriteText(
            $"dat/{Guid.NewGuid():N}.dat",
            $"""<?xml version="1.0"?><datafile><header><name>{datName}</name><description>{datName}</description><homepage>No-Intro</homepage></header>{games}</datafile>""");
    }

    private void WriteSource(string name, byte[] content) => _temp.WriteBytes(Path.Combine("src", name), content);

    private SortConfig Config(string dat, Action<FilterConfig>? filters = null)
    {
        var config = new SortConfig
        {
            SourceDir = _src,
            DestinationDir = _temp.GetFilePath("dst"),
            Pattern = string.Empty,
            DatFile = dat,
            NamingConvention = NamingConvention.NoIntro,
            Filters = new FilterConfig { UseRetroAchievements = true }
        };
        filters?.Invoke(config.Filters);
        return config;
    }

    private Task<SortExecutionResult> SimulateAsync(SortConfig config, LogCollector? log = null) =>
        _processor.ExecuteAsync(config, isDryRun: true, logProgress: log);

    private static ProcessItem Item(SortExecutionResult result, string game) => result.Items.Single(it => it.DatGameName == game);

    // The MD5 a DAT gives that is not the one of its data: recognized only if the step takes the MD5 of the DAT
    private const string DatOnlyMd5 = "0123456789abcdef0123456789abcdef";

    [Theory]
    [InlineData("nes")]
    [InlineData("snes")]
    public async Task FileIdentifiedWithoutItsCopierHeader_ShouldBeRecognizedByTheMd5OfTheDat(string kind)
    {
        // The DAT lists the data without the header, which the identification left out as RetroAchievements does
        var (dat, header, data, name, system) = kind == "nes"
            ? (Nes, Header("NES\x1A", 16), Data(4096), "Game (USA).nes", RetroAchievementsHash.Nes)
            : (Snes, new byte[512], Data(8192), "Game (USA).sfc", RetroAchievementsHash.SuperNintendo);
        WriteSource(name, [.. header, .. data]);
        Knows(new KnownGame(system, 1, DatOnlyMd5));

        var result = await SimulateAsync(Config(WriteDat(dat, new DatRom(name, data, DatOnlyMd5))));

        var item = Item(result, "Game (USA)");
        item.CopierHeaderSize.Should().Be(header.Length);
        item.Parsed.RetroAchievements.Should().Be(new RetroAchievementsRecognition(_retroAchievements.Snapshot.Data.Systems[system].Games[0], system));
    }

    [Fact]
    public async Task NesFileWithoutHeader_ShouldBeRecognizedByTheMd5OfTheDat()
    {
        var data = Data(4096);
        WriteSource("Game (USA).nes", data);
        Knows(new KnownGame(RetroAchievementsHash.Nes, 1, DatOnlyMd5));

        var result = await SimulateAsync(Config(WriteDat(Nes, new DatRom("Game (USA).nes", data, DatOnlyMd5))));

        Item(result, "Game (USA)").Parsed.RetroAchievements!.Game!.Id.Should().Be(1);
    }

    public static TheoryData<string, string, byte[], int, int> HeaderedFiles()
    {
        var a78v1 = Header("ATARI7800", 128, offset: 1);
        a78v1[0] = 1;
        var a78v3 = Header("ATARI7800", 128, offset: 1);
        a78v3[0] = 3;
        return new()
        {
            { Nes, ".nes", Header("NES\x1A", 16), 4096, RetroAchievementsHash.Nes },
            { "Nintendo - Family Computer Disk System", ".fds", Header("FDS\x1A", 16), 65500, RetroAchievementsHash.FamicomDiskSystem },
            { "Atari - Atari Lynx", ".lnx", Header("LYNX\0", 64), 4096, RetroAchievementsHash.Lynx },
            { "Atari - Atari 7800", ".a78", a78v1, 4096, RetroAchievementsHash.Atari7800 },
            { "Atari - Atari 7800", ".a78", a78v3, 4096, RetroAchievementsHash.Atari7800 },
            { Snes, ".sfc", new byte[512], 8192 * 2, RetroAchievementsHash.SuperNintendo },
            { "NEC - PC Engine - TurboGrafx-16", ".pce", new byte[512], 131072, RetroAchievementsHash.PcEngine },
            { "NEC - PC Engine SuperGrafx", ".pce", new byte[512], 131072, RetroAchievementsHash.PcEngine },
        };
    }

    [Theory]
    [MemberData(nameof(HeaderedFiles))]
    public async Task FileOfADatThatListsItsHeader_ShouldBeHashedAfterTheHeaderOfItsSystem(
        string dat, string extension, byte[] header, int dataSize, int system)
    {
        // The DAT lists the whole file, header included (its MD5 is that of the file, in upper case as some DATs write it)
        var data = Data(dataSize);
        byte[] file = [.. header, .. data];
        WriteSource("Game (USA)" + extension, file);
        Knows(new KnownGame(system, 7, Md5(data)));

        var result = await SimulateAsync(Config(WriteDat(dat, new DatRom("Game (USA)" + extension, file, Md5(file).ToUpperInvariant()))));

        var item = Item(result, "Game (USA)");
        item.CopierHeaderSize.Should().Be(0);
        item.Parsed.RetroAchievements!.Game!.Id.Should().Be(7);
        item.Parsed.RetroAchievements.SystemId.Should().Be(system);
    }

    [Theory]
    [InlineData(new byte[] { 0x80, 0x37, 0x12, 0x40 })]
    [InlineData(new byte[] { 0x37, 0x80, 0x40, 0x12 })]
    [InlineData(new byte[] { 0x40, 0x12, 0x37, 0x80 })]
    public async Task N64Rom_ShouldBeHashedInItsBigEndianFormWhateverItsOrder(byte[] signature)
    {
        var bigEndian = Data(4096, seed: 64);
        new byte[] { 0x80, 0x37, 0x12, 0x40 }.CopyTo(bigEndian, 0);
        var file = (byte[])bigEndian.Clone();
        var group = signature[0] == 0x37 ? 2 : signature[0] == 0x40 ? 4 : 1;
        for (var i = 0; i + group <= file.Length; i += group)
        {
            file.AsSpan(i, group).Reverse();
        }

        file.AsSpan(0, 4).ToArray().Should().Equal(signature);
        WriteSource("Game (USA).z64", file);
        Knows(new KnownGame(2, 3, Md5(bigEndian)));

        var result = await SimulateAsync(Config(WriteDat("Nintendo - Nintendo 64", new DatRom("Game (USA).z64", file))));

        Item(result, "Game (USA)").Parsed.RetroAchievements!.Game!.Id.Should().Be(3);
    }

    [Fact]
    public async Task MegaDriveRom_ShouldBeRecognizedByTheMd5OfTheDat_OrByItsOwnWithoutOne()
    {
        var withMd5 = Data(2048, seed: 2);
        var withoutMd5 = Data(2048, seed: 3);
        WriteSource("Game A (USA).md", withMd5);
        WriteSource("Game B (USA).md", withoutMd5);
        Knows(new KnownGame(1, 1, DatOnlyMd5), new KnownGame(1, 2, Md5(withoutMd5)));

        var result = await SimulateAsync(Config(WriteDat(
            MegaDrive,
            new DatRom("Game A (USA).md", withMd5, DatOnlyMd5),
            new DatRom("Game B (USA).md", withoutMd5, Md5: null))));

        Item(result, "Game A (USA)").Parsed.RetroAchievements!.Game!.Id.Should().Be(1);
        Item(result, "Game B (USA)").Parsed.RetroAchievements!.Game!.Id.Should().Be(2);
    }

    [Fact]
    public async Task HashOfAnotherSystem_ShouldNotRecognizeTheFileOfAPlatform()
    {
        // A Master System ROM that RetroAchievements has under the MSX: its achievements do not work on a Master System
        var data = Data(2048);
        WriteSource("Game (Japan).sms", data);
        Knows(Now.AddDays(-2), [11, 29], new KnownGame(11, 1, DatOnlyMd5), new KnownGame(29, 2, Md5(data)));

        var result = await SimulateAsync(Config(WriteDat("Sega - Master System - Mark III", new DatRom("Game (Japan).sms", data))));

        Item(result, "Game (Japan)").Parsed.RetroAchievements.Should().Be(RetroAchievementsRecognition.NotRecognized(11));
    }

    [Fact]
    public async Task TosecDat_ShouldNeverBeCovered()
    {
        var data = Data(2048);
        WriteSource("Game (1986)(Publisher).rom", data);
        Knows(new KnownGame(29, 1, Md5(data)));
        var config = Config(WriteDat("MSX MSX", new DatRom("Game (1986)(Publisher).rom", data)));
        config.NamingConvention = NamingConvention.Tosec;
        var log = new LogCollector();

        var result = await SimulateAsync(config, log);

        result.Items.Single(it => it.DatGameName is not null).Parsed.RetroAchievements.Should().BeNull();
        log.Keyed("log.retroachievements_dat_not_covered").Should().ContainSingle().Which.Args["dat"].Should().Be("MSX MSX");
    }

    [Fact]
    public async Task FileTheDatDoesNotKnow_ShouldStayUnknownAndKept()
    {
        var known = Data(4096, seed: 1);
        WriteSource("Game (USA).nes", known);
        WriteSource("Homebrew (World).nes", Data(4096, seed: 9));
        Knows(new KnownGame(RetroAchievementsHash.Nes, 1, DatOnlyMd5));

        var result = await SimulateAsync(Config(WriteDat(Nes, new DatRom("Game (USA).nes", known)), f =>
        {
            f.RetroAchievementsOnly = true;
            f.FilterNotInDat = false;
        }));

        var homebrew = result.Items.Single(it => it.DatGameName is null);
        homebrew.Parsed.RetroAchievements.Should().BeNull();
        homebrew.StatusReason?.Key.Should().NotBe("reason.retroachievements_not_recognized");
        Item(result, "Game (USA)").Status.Should().Be(FileStatus.Excluded, "a known file that is not recognized is excluded");
    }

    [Fact]
    public async Task OnlyRecognized_ShouldExcludeTheFilesOfACoveredDatThatAreNotRecognized()
    {
        var recognized = Data(4096, seed: 1);
        var other = Data(4096, seed: 2);
        WriteSource("Game A (USA).nes", recognized);
        WriteSource("Game B (USA).nes", other);
        Knows(new KnownGame(RetroAchievementsHash.Nes, 1, Md5(recognized)));
        var dat = WriteDat(Nes, new DatRom("Game A (USA).nes", recognized), new DatRom("Game B (USA).nes", other));

        var filtered = await SimulateAsync(Config(dat, f => f.RetroAchievementsOnly = true));
        Item(filtered, "Game A (USA)").Status.Should().Be(FileStatus.Valid);
        var excluded = Item(filtered, "Game B (USA)");
        excluded.Status.Should().Be(FileStatus.Excluded);
        excluded.StatusReason!.Key.Should().Be("reason.retroachievements_not_recognized");
        excluded.Parsed.RetroAchievements.Should().Be(RetroAchievementsRecognition.NotRecognized(RetroAchievementsHash.Nes));

        // Without the filter, or without the data, every file is kept
        var notFiltered = await SimulateAsync(Config(dat));
        Item(notFiltered, "Game B (USA)").Status.Should().Be(FileStatus.Valid);
        var withoutData = await SimulateAsync(Config(dat, f =>
        {
            f.UseRetroAchievements = false;
            f.RetroAchievementsOnly = true;
        }));
        Item(withoutData, "Game B (USA)").Status.Should().Be(FileStatus.Valid);
        withoutData.Items.Should().OnlyContain(it => it.Parsed.RetroAchievements == null);
    }

    private (string Dat, string Europe, string Usa) WriteTwoReleases()
    {
        var europe = Data(4096, seed: 1);
        var usa = Data(4096, seed: 2);
        WriteSource("Game (Europe) (En).nes", europe);
        WriteSource("Game (USA) (En).nes", usa);
        Knows(new KnownGame(RetroAchievementsHash.Nes, 1, Md5(usa)));
        return (WriteDat(Nes, new DatRom("Game (Europe) (En).nes", europe), new DatRom("Game (USA) (En).nes", usa)),
            "Game (Europe) (En).nes", "Game (USA) (En).nes");
    }

    private static void OneGameOneRom(FilterConfig filters)
    {
        filters.OneGameOneRom = true;
        filters.PriorityLanguages = ["en"];
        filters.PriorityCountries = ["EU", "US"];
    }

    private static string[] Kept(SortExecutionResult result) =>
        [.. result.Items.Where(it => it.Status == FileStatus.Valid).Select(it => it.DisplayName)];

    [Fact]
    public async Task OneGameOneRom_ShouldPreferTheReleaseRetroAchievementsRecognizes_OnlyWithTheOption()
    {
        var (dat, europe, usa) = WriteTwoReleases();

        var withData = await SimulateAsync(Config(dat, OneGameOneRom));
        Kept(withData).Should().Equal(usa);
        var loser = withData.Items.Single(it => it.DisplayName == europe);
        loser.EliminatedBy.Should().Be(TiebreakCriterion.RetroAchievements);
        loser.EliminationDetail!.Key.Should().Be("reason.1g1r_reason_retroachievements");
        loser.EliminationDetail.Args["id"].Should().Be(1);
        _services.I18n.Format(loser.EliminationDetail).Should().Contain("Game 1");

        var withoutData = await SimulateAsync(Config(dat, f =>
        {
            OneGameOneRom(f);
            f.UseRetroAchievements = false;
        }));
        Kept(withoutData).Should().Equal(europe);
        withoutData.Items.Single(it => it.DisplayName == usa).EliminatedBy.Should().Be(TiebreakCriterion.CountryRank);
    }

    [Fact]
    public async Task RecalculatedGame_ShouldKeepWhatRetroAchievementsSaidOfItsFiles()
    {
        var (dat, _, usa) = WriteTwoReleases();
        var config = Config(dat, OneGameOneRom);
        var result = await SimulateAsync(config);
        var items = result.Items.ToList();

        _processor.RecalculateGameItems(items, config, result.DatCatalog, items);

        Kept(result).Should().Equal(usa);
        items.Single(it => it.DisplayName == usa).Parsed.RetroAchievements!.IsRecognized.Should().BeTrue();
    }

    [Fact]
    public async Task Log_ShouldCountTheFilesOfEachDatAndGiveTheDateOfTheData()
    {
        var recognized = Data(4096, seed: 1);
        WriteSource("Game A (USA).nes", recognized);
        WriteSource("Game B (USA).nes", Data(4096, seed: 2));
        WriteSource("Game C (USA).nes", Data(4096, seed: 3));
        Knows(new KnownGame(RetroAchievementsHash.Nes, 1, Md5(recognized)));
        var log = new LogCollector();

        await SimulateAsync(Config(WriteDat(
            Nes,
            new DatRom("Game A (USA).nes", recognized),
            new DatRom("Game B (USA).nes", Data(4096, seed: 2)),
            new DatRom("Game C (USA).nes", Data(4096, seed: 3)))), log);

        var line = log.Keyed("log.retroachievements_dat").Should().ContainSingle().Subject;
        line.Args["dat"].Should().Be(Nes);
        line.Args["recognized"].Should().Be(LocalizedMessage.Count("retroachievements.recognized_files", 1));
        line.Args["not_recognized"].Should().Be(LocalizedMessage.Count("retroachievements.not_recognized_files", 2));
        log.Keyed("log.retroachievements_data_date").Should().ContainSingle();
        log.Keyed("log.retroachievements_data_old").Should().BeEmpty();
        log.Keyed("log.retroachievements_dat_unknown").Should().BeEmpty();
    }

    [Fact]
    public async Task Log_ShouldWarnWhenTheDataIsOld()
    {
        var data = Data(4096);
        WriteSource("Game (USA).nes", data);
        Knows(Now.AddDays(-45), [RetroAchievementsHash.Nes], new KnownGame(RetroAchievementsHash.Nes, 1, Md5(data)));
        var log = new LogCollector();

        await SimulateAsync(Config(WriteDat(Nes, new DatRom("Game (USA).nes", data))), log);

        var warning = log.Messages.Should().ContainSingle(m => m.Message.Key == "log.retroachievements_data_old").Subject;
        warning.Level.Should().Be(LogLevel.Warn);
        warning.Message.Args["days"].Should().Be(45);
        log.Keyed("log.retroachievements_data_date").Should().BeEmpty();
    }

    [Fact]
    public async Task Log_ShouldSayWhenThereIsNoDataOrNoneForTheSystemOfADat()
    {
        var data = Data(4096);
        WriteSource("Game (USA).nes", data);
        var dat = WriteDat(Nes, new DatRom("Game (USA).nes", data));

        var noData = new LogCollector();
        var result = await SimulateAsync(Config(dat), noData);
        noData.Messages.Should().ContainSingle(m => m.Message.Key == "log.retroachievements_no_data").Which.Level.Should().Be(LogLevel.Warn);
        result.Items.Should().OnlyContain(it => it.Parsed.RetroAchievements == null);

        Knows(new KnownGame(1, 1, Md5(data)));
        var otherSystem = new LogCollector();
        result = await SimulateAsync(Config(dat), otherSystem);
        otherSystem.Messages.Should().ContainSingle(m => m.Message.Key == "log.retroachievements_dat_not_downloaded")
            .Which.Level.Should().Be(LogLevel.Warn);
        otherSystem.Keyed("log.retroachievements_data_date").Should().BeEmpty("no data was compared with the files");
        result.Items.Should().OnlyContain(it => it.Parsed.RetroAchievements == null);

        // Without the option nothing is said
        var off = new LogCollector();
        await SimulateAsync(Config(dat, f => f.UseRetroAchievements = false), off);
        off.Messages.Should().NotContain(m => m.Message.Key.StartsWith("log.retroachievements", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Catalog_ShouldOnlyRecognizeTheGamesWhoseDatMd5IsKnown_WhenTheHashNeedsTheFile()
    {
        // A DAT of headered NES files: without the files, the header cannot be told, so a DAT MD5 RetroAchievements does
        // not know leaves the game unknown, never "not recognized"
        Knows(new KnownGame(RetroAchievementsHash.Nes, 1, DatOnlyMd5));
        var dat = WriteDat(
            Nes,
            new DatRom("Game A (USA).nes", Data(4112, seed: 1), DatOnlyMd5),
            new DatRom("Game B (USA).nes", Data(4112, seed: 2)));
        var config = Config(dat, f => f.RetroAchievementsOnly = true);
        config.SourceDir = string.Empty;
        config.DestinationDir = string.Empty;
        var log = new LogCollector();

        var catalog = await _processor.SelectFromCatalogAsync(config, logProgress: log);

        var recognized = catalog.Items.Single(it => it.DatGameName == "Game A (USA)");
        recognized.Parsed.RetroAchievements!.Game!.Id.Should().Be(1);
        var unknown = catalog.Items.Single(it => it.DatGameName == "Game B (USA)");
        unknown.Parsed.RetroAchievements.Should().BeNull();
        unknown.Status.Should().Be(FileStatus.Valid);
        log.Keyed("log.retroachievements_dat_unknown").Should().ContainSingle()
            .Which.Args["files"].Should().Be(LocalizedMessage.Count("retroachievements.unknown_files", 1));
    }

    [Fact]
    public async Task Catalog_ShouldTellRecognitionByTheDatMd5_WhenTheSizeTellsTheHeader()
    {
        Knows(new KnownGame(RetroAchievementsHash.SuperNintendo, 1, DatOnlyMd5));
        var dat = WriteDat(
            Snes,
            new DatRom("Game A (USA).sfc", Data(8192, seed: 1), DatOnlyMd5),
            new DatRom("Game B (USA).sfc", Data(8192, seed: 2)));
        var config = Config(dat, f => f.RetroAchievementsOnly = true);
        config.SourceDir = string.Empty;
        config.DestinationDir = string.Empty;

        var catalog = await _processor.SelectFromCatalogAsync(config);

        catalog.Items.Single(it => it.DatGameName == "Game A (USA)").Status.Should().Be(FileStatus.Valid);
        var excluded = catalog.Items.Single(it => it.DatGameName == "Game B (USA)");
        excluded.Status.Should().Be(FileStatus.Excluded);
        excluded.StatusReason!.Key.Should().Be("reason.retroachievements_not_recognized");
    }

    [Fact]
    public async Task UnreadableFile_ShouldStayUnknown()
    {
        Knows(new KnownGame(RetroAchievementsHash.Nes, 1, DatOnlyMd5));
        var parsed = _services.NoIntroParser.ParseRomFilename("Game (USA).nes", convention: NamingConvention.NoIntro);
        parsed.Convention.Should().Be(NamingConvention.NoIntro);
        var item = new ProcessItem
        {
            SourcePath = _temp.GetFilePath(Path.Combine("src", "missing.nes")),
            FileSize = 4112,
            Parsed = parsed,
            DatGameName = "Game (USA)",
            DatName = Nes,
            Md5 = Md5(Data(4112))
        };
        var log = new LogCollector();
        var matcher = new RetroAchievementsMatcher(
            Config(WriteDat(Nes)), _retroAchievements.Snapshot.Data, _services.Frontends, _services.ChecksumService,
            headerCache: null, _services.FilterService, (level, message) => log.Report(new LogMessage(level, message)), new FixedClock(Now));

        await matcher.MatchAsync([item], singleDatName: null, CancellationToken.None);

        item.Parsed.RetroAchievements.Should().BeNull();
        log.Keyed("log.retroachievements_unreadable").Should().ContainSingle().Which.Args["name"].Should().Be(item.DisplayName);
        log.Keyed("log.retroachievements_dat_unknown").Should().ContainSingle();
    }

    [Fact]
    public async Task ComputedHash_ShouldBeKeptInTheHeaderCache()
    {
        var data = Data(4096);
        byte[] file = [.. Header("NES\x1A", 16), .. data];
        var path = _temp.WriteBytes(Path.Combine("src", "Game (USA).nes"), file);
        Knows(new KnownGame(RetroAchievementsHash.Nes, 1, Md5(data)));
        var cache = new HeaderCacheService(_temp.GetFilePath(Path.Combine("cache", HeaderCacheService.FileName)));
        var matcher = new RetroAchievementsMatcher(
            Config(WriteDat(Nes)), _retroAchievements.Snapshot.Data, _services.Frontends, _services.ChecksumService,
            cache, _services.FilterService, (_, _) => { }, new FixedClock(Now));
        ProcessItem NewItem() => new()
        {
            SourcePath = path,
            FileSize = file.Length,
            Parsed = _services.NoIntroParser.ParseRomFilename("Game (USA).nes", convention: NamingConvention.NoIntro),
            DatGameName = "Game (USA)",
            DatName = Nes,
            Md5 = Md5(file)
        };

        await matcher.MatchAsync([NewItem()], null, CancellationToken.None);

        var computed = 0;
        (await cache.GetRetroAchievementsMd5Async(path, null, "md5afterheader:7", () => Task.FromResult<string?>(computed++.ToString())))
            .Should().Be(Md5(data));
        computed.Should().Be(0);
    }
}
