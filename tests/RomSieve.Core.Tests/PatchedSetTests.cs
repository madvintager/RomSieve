using System.IO.Compression;
using System.Text.Json;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using static RomSieve.Core.Tests.Fixtures.PatchTestEncoder;

namespace RomSieve.Core.Tests;

/// <summary>
/// The patches of games in several files, a disc and its descriptor: the patched version is the whole game, its tracks
/// patched or copied and its descriptor rewritten; the patches of one folder or of one archive for different tracks make
/// one version; a patch that would move the tracks after its own is refused. Then the writing of these versions by real
/// sorts: each transfer mode, the collisions, the failures, the journal and its undo, the discs of a game in several
/// discs, the reports and the DAT of the collection.
/// </summary>
public sealed class PatchedSetTests : IDisposable
{
    private readonly CoreTestServices _services = new();
    private readonly TempDirectoryFixture _temp = new();
    private readonly OperationJournalService _journal;
    private readonly SortProcessorService _processor;
    private readonly string _src;
    private readonly string _dst;
    private readonly string _patches;
    private readonly List<string> _games = [];

    private static readonly byte[] Track1 = Data(1, 0xA000);
    private static readonly byte[] Track2 = Data(2, 0x3000);
    private static readonly byte[] Track3 = Data(3, 0x4000);
    private static readonly byte[] Patched1 = Change(Track1);
    private static readonly byte[] Patched2 = Change(Track2);
    private static readonly byte[] Patched3 = Change(Track3);

    public PatchedSetTests()
    {
        var crcCache = new CrcCacheService(_temp.GetFilePath(Path.Combine("cache", "crc_cache.json")));
        _journal = new OperationJournalService(_temp.GetFilePath("journals"), _services.ChecksumService, crcCache);
        _processor = new SortProcessorService(
            _services.ChecksumService, _services.DatService, _services.NoIntroParser, _services.FilterService,
            _services.Organizer, _services.I18n, _services.OpticalCompanionService, _services.MameParser, _services.Patches,
            crcCache, _services.PatchLinks, _services.Frontends, _journal);
        _src = _temp.CreateSubdirectory("src");
        _dst = _temp.CreateSubdirectory("dst");
        _patches = _temp.CreateSubdirectory("patches");
    }

    public void Dispose() => _temp.Dispose();

    private static byte[] Data(int seed, int size)
    {
        var data = new byte[size];
        new Random(seed).NextBytes(data);
        return data;
    }

    /// <summary>The same data with a few bytes changed.</summary>
    private static byte[] Change(byte[] source)
    {
        var changed = (byte[])source.Clone();
        for (var i = 0; i < 20; i++)
        {
            changed[2000 + i] ^= 0x5A;
        }

        return changed;
    }

    /// <summary>A patch whose result never has the CRC32 it announces: refused once written.</summary>
    private static byte[] Broken(byte[] bps)
    {
        var broken = (byte[])bps.Clone();
        broken[^8] ^= 0xFF;
        return Resign(broken);
    }

    /// <summary>A cue sheet of one file per track, the first one of data.</summary>
    private static string Cue(params string[] files) => string.Concat(files.Select((file, i) =>
        $"FILE \"{file}\" BINARY\r\n  TRACK {i + 1:00} {(i == 0 ? "MODE2/2352" : "AUDIO")}\r\n    INDEX 01 00:00:00\r\n"));

    /// <summary>A game of the DAT and its files in the source.</summary>
    private void AddGame(string game, params (string Name, byte[] Data)[] files)
    {
        foreach (var (name, data) in files)
        {
            _temp.WriteBytes($"src/{name}", data);
        }

        DescribeGame(game, files);
    }

    private void DescribeGame(string game, params (string Name, byte[] Data)[] files) =>
        _games.Add($"""<game name="{game}"><description>{game}</description>"""
            + string.Concat(files.Select(f => $"""<rom name="{f.Name}" size="{f.Data.Length}" crc="{Crc(f.Data):x8}"/>"""))
            + "</game>");

    /// <summary>The disc of most tests: a cue sheet and its three tracks, one file each.</summary>
    private static (string Name, byte[] Data)[] ThreeTracks(string game = "Game (USA)") =>
    [
        ($"{game}.cue", Ascii(Cue($"{game} (Track 1).bin", $"{game} (Track 2).bin", $"{game} (Track 3).bin"))),
        ($"{game} (Track 1).bin", Track1),
        ($"{game} (Track 2).bin", Track2),
        ($"{game} (Track 3).bin", Track3)
    ];

    private const string ThreeTracksGdi =
        "3\r\n1 0 4 2352 track01.bin 0\r\n2 600 0 2352 track02.raw 0\r\n3 45000 4 2352 track03.bin 0\r\n";

    private void AddGdi() => AddGame(
        "Game (USA)", ("Game (USA).gdi", Ascii(ThreeTracksGdi)), ("track01.bin", Track1), ("track02.raw", Track2), ("track03.bin", Track3));

    private void AddDiscs()
    {
        AddGame("Game (USA) (Disc 1)", ("Game (USA) (Disc 1).cue", Ascii(Cue("Game (USA) (Disc 1).bin"))), ("Game (USA) (Disc 1).bin", Track1));
        AddGame("Game (USA) (Disc 2)", ("Game (USA) (Disc 2).cue", Ascii(Cue("Game (USA) (Disc 2).bin"))), ("Game (USA) (Disc 2).bin", Track3));
    }

    private void WritePatch(string name, byte[] source, byte[] target) => _temp.WriteBytes($"patches/{name}", BpsLinear(source, target));

    private SortConfig Config(TransferMode mode = TransferMode.Copy) => new()
    {
        SourceDir = _src,
        DestinationDir = _dst,
        Pattern = string.Empty,
        TransferMode = mode,
        AppendToDestination = true,
        NamingConvention = NamingConvention.Redump,
        DatFile = _temp.WriteText(
            "dat/psx.dat",
            $"""<?xml version="1.0"?><datafile><header><name>Sony - PlayStation</name><homepage>redump.org</homepage></header>{string.Concat(_games)}</datafile>"""),
        PatchDir = _patches
    };

    private sealed class LogCollector : IProgress<LogMessage>
    {
        public List<LogMessage> Messages { get; } = [];
        public void Report(LogMessage value) => Messages.Add(value);
    }

    private Task<SortExecutionResult> SimulateAsync(SortConfig? config = null) => _processor.ExecuteAsync(config ?? Config(), isDryRun: true);

    private Task<SortExecutionResult> SortAsync(SortConfig? config = null, LogCollector? log = null) =>
        _processor.ExecuteAsync(config ?? Config(), isDryRun: false, logProgress: log);

    private static List<ProcessItem> PatchedVersions(SortExecutionResult result) => result.Items.Where(it => it.IsPatchedVersion).ToList();

    private static ProcessItem PatchedVersion(SortExecutionResult result) => PatchedVersions(result).Should().ContainSingle().Subject;

    private static UnappliedPatch Unapplied(SortExecutionResult result)
    {
        PatchedVersions(result).Should().BeEmpty();
        return result.UnappliedPatches.Should().ContainSingle().Subject;
    }

    /// <summary>The names a patched version is written under, the descriptor first.</summary>
    private static List<string?> Names(ProcessItem version) => version.RelatedItems.Prepend(version).Select(f => f.TargetFilename).ToList();

    private string Destination(string name) => Path.Combine(_dst, name);

    private List<string> DestinationFiles() =>
        Directory.EnumerateFiles(_dst, "*", SearchOption.AllDirectories)
            .Where(f => !DestinationGuard.IsGuardPath(f))
            .Select(f => Path.GetRelativePath(_dst, f).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToList();

    private void AssertNoTemporaryFile() =>
        Directory.EnumerateFiles(_temp.Path, "*" + DestinationGuard.ReplacementExtension, SearchOption.AllDirectories)
            .Should().BeEmpty("no temporary file is left behind");

    private async Task UndoAsync(SortExecutionResult result)
    {
        (await _journal.UndoAsync(result.JournalPath!)).Issues.Should().BeEmpty();
        DestinationFiles().Should().BeEmpty();
    }

    private static void AddEntry(ZipArchive zip, string name, byte[] data)
    {
        using var stream = zip.CreateEntry(name).Open();
        stream.Write(data);
    }

    private static byte[] Read(ZipArchive zip, string name)
    {
        using var stream = zip.GetEntry(name)!.Open();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    // =========================================================================
    // The patched version is the whole game
    // =========================================================================

    [Fact]
    public async Task APatchOfATrack_ShouldWriteTheWholeGame()
    {
        AddGame("Game (USA)", ThreeTracks());
        WritePatch("Game (USA) (Track 1) [T-Fr].bps", Track1, Patched1);

        var result = await SortAsync();

        var version = PatchedVersion(result);
        version.Status.Should().Be(FileStatus.Valid);
        version.StatusReason!.Key.Should().Be("reason.patched_from");
        version.StatusReason.Args["origin"].Should().Be("Game (USA) (Track 1).bin");
        version.Patches.Should().ContainSingle();
        DestinationFiles().Should().BeEquivalentTo(
        [
            "Game (USA).cue", "Game (USA) (Track 1).bin", "Game (USA) (Track 2).bin", "Game (USA) (Track 3).bin",
            "Game (USA) [T-Fr].cue", "Game (USA) [T-Fr] (Track 1).bin", "Game (USA) [T-Fr] (Track 2).bin", "Game (USA) [T-Fr] (Track 3).bin"
        ]);
        File.ReadAllBytes(Destination("Game (USA) [T-Fr] (Track 1).bin")).Should().Equal(Patched1);
        File.ReadAllBytes(Destination("Game (USA) [T-Fr] (Track 2).bin")).Should().Equal(Track2);
        File.ReadAllBytes(Destination("Game (USA) [T-Fr] (Track 3).bin")).Should().Equal(Track3);
        File.ReadAllText(Destination("Game (USA) [T-Fr].cue")).Should().Be(
            Cue("Game (USA) [T-Fr] (Track 1).bin", "Game (USA) [T-Fr] (Track 2).bin", "Game (USA) [T-Fr] (Track 3).bin"));
        File.ReadAllText(Destination("Game (USA).cue")).Should().Be(
            Cue("Game (USA) (Track 1).bin", "Game (USA) (Track 2).bin", "Game (USA) (Track 3).bin"), "the original game is written as ever");
        File.ReadAllBytes(Path.Combine(_src, "Game (USA) (Track 1).bin")).Should().Equal(Track1);
        result.Stats.ValidCount.Should().Be(2);
        AssertNoTemporaryFile();

        await UndoAsync(result);
    }

    [Fact]
    public async Task Simulation_ShouldAnnounceWhatTheSortWrites()
    {
        AddGame("Game (USA)", ThreeTracks());
        WritePatch("Game (USA) (Track 1) [T-Fr].bps", Track1, Patched1);

        var simulated = PatchedVersion(await SimulateAsync());
        DestinationFiles().Should().BeEmpty();
        var written = PatchedVersion(await SortAsync());

        Names(simulated).Should().Equal(Names(written));
        simulated.TargetPath.Should().Be(written.TargetPath);
    }

    [Fact]
    public async Task AGdi_ShouldHaveItsThirdTrackPatched_AndItsLinesRewritten()
    {
        AddGdi();
        _temp.WriteBytes("patches/Game (USA) [T-Fr].ups", Ups(Track3, Patched3));

        var result = await SortAsync();

        PatchedVersion(result).Status.Should().Be(FileStatus.Valid);
        File.ReadAllBytes(Destination("track03 [T-Fr].bin")).Should().Equal(Patched3);
        File.ReadAllBytes(Destination("track01 [T-Fr].bin")).Should().Equal(Track1);
        File.ReadAllText(Destination("Game (USA) [T-Fr].gdi")).Should().Be(
            "3\r\n1 0 4 2352 \"track01 [T-Fr].bin\" 0\r\n2 600 0 2352 \"track02 [T-Fr].raw\" 0\r\n3 45000 4 2352 \"track03 [T-Fr].bin\" 0\r\n",
            "a name with a space is only read between quotes");
    }

    [Fact]
    public async Task ACcd_ShouldKeepItsImageUnderItsName()
    {
        // A .ccd names no file: its .img and its .sub are found by their name
        AddGame("Game (USA)", ("Game (USA).ccd", Ascii("[CloneCD]\r\nVersion=3\r\n")), ("Game (USA).img", Track1), ("Game (USA).sub", Track2));
        WritePatch("hack.bps", Track1, Patched1);

        var result = await SortAsync();

        PatchedVersion(result).Status.Should().Be(FileStatus.Valid);
        DestinationFiles().Should().Contain(["Game (USA) [hack].ccd", "Game (USA) [hack].img", "Game (USA) [hack].sub"]);
        File.ReadAllBytes(Destination("Game (USA) [hack].img")).Should().Equal(Patched1);
    }

    [Fact]
    public async Task AGameInAnArchive_ShouldGiveItsPatchedVersion()
    {
        var files = ThreeTracks();
        DescribeGame("Game (USA)", files);
        using (var zip = ZipFile.Open(Path.Combine(_src, "Game (USA).zip"), ZipArchiveMode.Create))
        {
            foreach (var (name, data) in files)
            {
                AddEntry(zip, name, data);
            }
        }

        WritePatch("Game (USA) [T-Fr].bps", Track1, Patched1);

        var result = await SortAsync();

        PatchedVersion(result).Status.Should().Be(FileStatus.Valid);
        File.ReadAllBytes(Destination("Game (USA) [T-Fr] (Track 1).bin")).Should().Equal(Patched1);
        File.ReadAllBytes(Destination("Game (USA) [T-Fr] (Track 3).bin")).Should().Equal(Track3);
    }

    // =========================================================================
    // Several patches
    // =========================================================================

    [Fact]
    public async Task ThePatchesOfAnArchiveForSeveralTracks_ShouldMakeOneVersionNamedAfterIt()
    {
        AddGame("Game (USA)", ThreeTracks());
        using (var zip = ZipFile.Open(Path.Combine(_patches, "Game Restored Music.zip"), ZipArchiveMode.Create))
        {
            // The folder named after the format says nothing
            AddEntry(zip, "bps/Game (USA) (Track 2).bps", BpsLinear(Track2, Patched2));
            AddEntry(zip, "bps/Game (USA) (Track 3).bps", BpsLinear(Track3, Patched3));
        }

        var result = await SortAsync();

        var version = PatchedVersion(result);
        version.Status.Should().Be(FileStatus.Valid);
        version.Patches.Should().HaveCount(2);
        version.StatusReason!.Key.Should().Be("reason.patched_from_several");
        version.StatusReason.Args["count"].Should().Be(2);
        File.ReadAllBytes(Destination("Game (USA) [Restored Music] (Track 1).bin")).Should().Equal(Track1);
        File.ReadAllBytes(Destination("Game (USA) [Restored Music] (Track 2).bin")).Should().Equal(Patched2);
        File.ReadAllBytes(Destination("Game (USA) [Restored Music] (Track 3).bin")).Should().Equal(Patched3);
    }

    [Fact]
    public async Task ThePatchesOfAFolderForSeveralTracks_ShouldMakeOneVersionNamedAfterIt()
    {
        AddGame("Game (USA)", ThreeTracks());
        WritePatch("Undub/Track 1.bps", Track1, Patched1);
        WritePatch("Undub/Track 3.bps", Track3, Patched3);

        var version = PatchedVersion(await SimulateAsync());

        Names(version).Should().BeEquivalentTo(
            "Game (USA) [Undub].cue", "Game (USA) [Undub] (Track 1).bin", "Game (USA) [Undub] (Track 2).bin", "Game (USA) [Undub] (Track 3).bin");
        version.Patches.Should().HaveCount(2);
    }

    [Fact]
    public async Task TwoPatchesOfOneTrack_ShouldMakeTwoVersions()
    {
        AddGame("Game (USA)", ThreeTracks());
        WritePatch("Game (USA) [T-Fr].bps", Track1, Patched1);
        WritePatch("Game (USA) [T-It].bps", Track1, Data(7, 0xA000));

        var versions = PatchedVersions(await SimulateAsync());

        versions.Select(v => v.TargetFilename).Should().BeEquivalentTo("Game (USA) [T-Fr].cue", "Game (USA) [T-It].cue");
    }

    [Fact]
    public async Task PatchesOfDifferentFolders_ShouldMakeTwoVersions()
    {
        AddGame("Game (USA)", ThreeTracks());
        WritePatch("Translation/1.bps", Track1, Patched1);
        WritePatch("Music/2.bps", Track2, Patched2);

        PatchedVersions(await SimulateAsync()).Should().HaveCount(2).And.OnlyContain(v => v.Patches.Count() == 1);
    }

    [Fact]
    public async Task ATrackTwoGamesShare_ShouldBeTakenInTheGameTheOtherPatchesAimAt()
    {
        // The European release comes first, but only the American one holds both tracks
        AddGame("Game (Europe)",
            ("Game (Europe).cue", Ascii(Cue("Game (Europe) (Track 1).bin", "Game (Europe) (Track 2).bin"))),
            ("Game (Europe) (Track 1).bin", Data(9, 0x5000)), ("Game (Europe) (Track 2).bin", Track2));
        AddGame("Game (USA)", ThreeTracks());
        WritePatch("Hack/1.bps", Track1, Patched1);
        WritePatch("Hack/2.bps", Track2, Patched2);

        var version = PatchedVersion(await SimulateAsync());

        version.PatchOrigin!.DisplayName.Should().Be("Game (USA).cue");
        version.Patches.Should().HaveCount(2);
    }

    // =========================================================================
    // Patches that would move the next tracks
    // =========================================================================

    [Fact]
    public async Task ATrackOfAnotherSize_ShouldBeAcceptedInACueOfOneFilePerTrack()
    {
        AddGame("Game (USA)", ThreeTracks());
        WritePatch("hack.bps", Track2, Patched2[..0x2000]);

        var result = await SortAsync();

        PatchedVersion(result).Status.Should().Be(FileStatus.Valid);
        File.ReadAllBytes(Destination("Game (USA) [hack] (Track 2).bin")).Should().Equal(Patched2[..0x2000]);
    }

    [Fact]
    public async Task AFileOfSeveralTracksOfAnotherSize_ShouldBeRefused()
    {
        const string cue = "FILE \"Game (USA).bin\" BINARY\r\n  TRACK 01 MODE2/2352\r\n    INDEX 01 00:00:00\r\n  TRACK 02 AUDIO\r\n    INDEX 01 00:10:00\r\n";
        AddGame("Game (USA)", ("Game (USA).cue", Ascii(cue)), ("Game (USA).bin", Track1));
        WritePatch("hack.bps", Track1, [.. Patched1, 1, 2, 3]);

        var reason = Unapplied(await SimulateAsync()).Reason;

        reason.Key.Should().Be("reason.patch_track_resized");
        reason.Args["track"].Should().Be("Game (USA).bin");
        reason.Args["descriptor"].Should().Be("Game (USA).cue");
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(3, false)]
    public async Task ATrackOfAGdiOfAnotherSize_ShouldBeRefusedUnlessItIsTheLastOne(int track, bool refused)
    {
        AddGdi();
        var data = track == 1 ? Track1 : Track3;
        WritePatch("hack.bps", data, [.. data, 1, 2, 3]);

        var result = await SimulateAsync();

        if (refused)
        {
            Unapplied(result).Reason.Key.Should().Be("reason.patch_track_resized");
        }
        else
        {
            PatchedVersion(result).Patches.Should().ContainSingle();
        }
    }

    [Fact]
    public async Task AnImageOfACcdOfAnotherSize_ShouldBeRefused()
    {
        AddGame("Game (USA)", ("Game (USA).ccd", Ascii("[CloneCD]\r\nVersion=3\r\n")), ("Game (USA).img", Track1));
        WritePatch("hack.bps", Track1, Patched1[..0x9000]);

        Unapplied(await SimulateAsync()).Reason.Key.Should().Be("reason.patch_track_resized");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task APatchThatWritesAfterATrackOthersFollow_ShouldBeRefused(bool ips)
    {
        // Made for the image of the whole disc in one file, which starts with the first track
        AddGame("Game (USA)", ThreeTracks());
        if (ips)
        {
            _temp.WriteBytes($"patches/hack ({Crc(Track1):X8}).ips", Ips([new(100, Ascii("x")), new(Track1.Length + 500, Ascii("y"))]));
        }
        else
        {
            _temp.WriteBytes("patches/hack.ppf", Ppf3([new(100, Ascii("x")), new((ulong)Track1.Length + 500, Ascii("y"))], PpfBlock(Track1)));
        }

        var reason = Unapplied(await SimulateAsync()).Reason;

        reason.Key.Should().Be("reason.patch_outside_track");
        reason.Args["track"].Should().Be("Game (USA) (Track 1).bin");
    }

    [Fact]
    public async Task APatchMadeForADescriptor_ShouldNeverBeApplied()
    {
        var files = ThreeTracks();
        AddGame("Game (USA)", files);
        WritePatch("hack.bps", files[0].Data, Ascii("FILE \"other.bin\" BINARY"));

        Unapplied(await SimulateAsync()).Reason.Key.Should().Be("reason.patch_descriptor_source");
    }

    // =========================================================================
    // Transfer modes
    // =========================================================================

    [Fact]
    public async Task Zip_ShouldWriteTheWholeGameInOneArchive()
    {
        AddGame("Game (USA)", ThreeTracks());
        WritePatch("Game (USA) [T-Fr].bps", Track1, Patched1);

        var result = await SortAsync(Config(TransferMode.Zip));

        PatchedVersion(result).Status.Should().Be(FileStatus.Valid);
        DestinationFiles().Should().BeEquivalentTo("Game (USA).zip", "Game (USA) [T-Fr].zip");
        using (var zip = ZipFile.OpenRead(Destination("Game (USA) [T-Fr].zip")))
        {
            zip.Entries.Select(e => e.FullName).Should().BeEquivalentTo(
                "Game (USA) [T-Fr].cue", "Game (USA) [T-Fr] (Track 1).bin", "Game (USA) [T-Fr] (Track 2).bin", "Game (USA) [T-Fr] (Track 3).bin");
            Read(zip, "Game (USA) [T-Fr] (Track 1).bin").Should().Equal(Patched1);
            Read(zip, "Game (USA) [T-Fr] (Track 2).bin").Should().Equal(Track2);
            Read(zip, "Game (USA) [T-Fr].cue").Should().Equal(Ascii(
                Cue("Game (USA) [T-Fr] (Track 1).bin", "Game (USA) [T-Fr] (Track 2).bin", "Game (USA) [T-Fr] (Track 3).bin")));
        }

        AssertNoTemporaryFile();
        await UndoAsync(result);
    }

    [Fact]
    public async Task Move_ShouldWriteThePatchedGameBeforeTheOriginalLeavesTheSource()
    {
        AddGame("Game (USA)", ThreeTracks());
        WritePatch("Game (USA) [T-Fr].bps", Track1, Patched1);

        var result = await SortAsync(Config(TransferMode.Move));

        result.Items.Should().OnlyContain(it => it.Status == FileStatus.Valid);
        DestinationFiles().Should().HaveCount(8);
        File.ReadAllBytes(Destination("Game (USA) (Track 2).bin")).Should().Equal(Track2);
        File.ReadAllBytes(Destination("Game (USA) [T-Fr] (Track 2).bin")).Should().Equal(Track2);
        Directory.EnumerateFiles(_src).Should().BeEmpty("the original game is moved, once its patched version is written");

        await UndoAsync(result);
        Directory.EnumerateFiles(_src).Should().HaveCount(4);
        File.ReadAllBytes(Path.Combine(_src, "Game (USA) (Track 1).bin")).Should().Equal(Track1);
    }

    [Fact]
    public async Task HardLinks_ShouldCopyEveryFileOfThePatchedGame()
    {
        AddGame("Game (USA)", ThreeTracks());
        WritePatch("Game (USA) [T-Fr].bps", Track1, Patched1);
        var log = new LogCollector();

        var result = await SortAsync(Config(TransferMode.HardLink), log);

        PatchedVersion(result).Status.Should().Be(FileStatus.Valid);
        log.Messages.Should().ContainSingle(m => m.Message.Key == "log.patched_written_as_copies");
        File.WriteAllBytes(Destination("Game (USA) [T-Fr] (Track 2).bin"), [1]);
        File.ReadAllBytes(Path.Combine(_src, "Game (USA) (Track 2).bin")).Should().Equal(Track2, "a track taken as it is does not share its data with the source");
    }

    // =========================================================================
    // Collisions
    // =========================================================================

    [Fact]
    public async Task AFileInTheWayOfATrack_ShouldRenameTheGame()
    {
        AddGame("Game (USA)", ThreeTracks());
        WritePatch("Game (USA) [T-Fr].bps", Track1, Patched1);
        File.WriteAllText(Destination("Game (USA) [T-Fr] (Track 2).bin"), "Mine");

        var version = PatchedVersion(await SortAsync());

        version.Status.Should().Be(FileStatus.Valid);
        File.ReadAllText(Destination("Game (USA) [T-Fr] (Track 2).bin")).Should().Be("Mine");
        var track = version.RelatedItems.Single(r => r.TargetFilename == "Game (USA) [T-Fr] (Track 2).bin").FinalTargetPath!;
        Path.GetFileName(track).Should().NotBe("Game (USA) [T-Fr] (Track 2).bin");
        File.ReadAllBytes(track).Should().Equal(Track2);
        File.ReadAllText(version.FinalTargetPath!).Should().Contain($"\"{Path.GetFileName(track)}\"", "the descriptor names the files written");
    }

    [Fact]
    public async Task ASecondSortThatSkips_ShouldWriteNothingMore()
    {
        AddGame("Game (USA)", ThreeTracks());
        WritePatch("Game (USA) [T-Fr].bps", Track1, Patched1);
        await SortAsync();
        var config = Config();
        config.CollisionMode = CollisionMode.Skip;

        var result = await SortAsync(config);

        DestinationFiles().Should().HaveCount(8);
        result.Items.Should().NotContain(it => it.Status == FileStatus.Error);
    }

    // =========================================================================
    // Failures
    // =========================================================================

    [Theory]
    [InlineData(TransferMode.Copy)]
    [InlineData(TransferMode.Zip)]
    public async Task APatchRefusedAtTheWriting_ShouldLeaveNothingOfThePatchedGame(TransferMode mode)
    {
        AddGame("Game (USA)", ThreeTracks());
        _temp.WriteBytes("patches/Game (USA) [T-Fr].bps", Broken(BpsLinear(Track1, Patched1)));

        var result = await SortAsync(Config(mode));

        var version = PatchedVersion(result);
        version.Status.Should().Be(FileStatus.Error);
        version.StatusReason!.Key.Should().NotBe("reason.patched_from");
        DestinationFiles().Should().NotBeEmpty("the original game is written").And.NotContain(f => f.Contains("[T-Fr]"));
        result.Stats.ValidCount.Should().Be(1);
        AssertNoTemporaryFile();
    }

    [Fact]
    public async Task ASecondPatchRefused_ShouldLeaveTheGameIncompleteAndUndoable()
    {
        AddGame("Game (USA)", ThreeTracks());
        WritePatch("Hack/1.bps", Track1, Patched1);
        _temp.WriteBytes("patches/Hack/2.bps", Broken(BpsLinear(Track2, Patched2)));

        var result = await SortAsync();

        var version = PatchedVersion(result);
        version.Status.Should().Be(FileStatus.Error);
        version.StatusReason!.Key.Should().Be("reason.set_transfer_incomplete");
        DestinationFiles().Where(f => f.Contains("[Hack]")).Should().ContainSingle().Which.Should().Be("Game (USA) [Hack] (Track 1).bin");
        result.Stats.ValidCount.Should().Be(1);
        AssertNoTemporaryFile();

        await UndoAsync(result);
    }

    [Theory]
    [InlineData("../track.bin")]
    [InlineData("C:track.bin")]
    public async Task ATrackNameThatLeavesItsFolder_ShouldWriteNothing(string name)
    {
        // The DAT gives the track a name outside of its folder: the original and its patched version are refused alike
        var cue = Ascii(Cue("track.bin"));
        _temp.WriteBytes("src/Game (USA).cue", cue);
        _temp.WriteBytes("src/track.bin", Track1);
        DescribeGame("Game (USA)", ("Game (USA).cue", cue), (name, Track1));
        WritePatch("hack.bps", Track1, Patched1);
        var config = Config();

        var result = await SortAsync(config);

        PatchedVersion(result).Status.Should().Be(FileStatus.Error);
        result.Items.Should().OnlyContain(it => it.Status == FileStatus.Error);
        DestinationFiles().Should().BeEmpty();
        Directory.EnumerateFiles(_temp.Path).Should().BeEmpty("nothing is written next to the destination");
    }

    // =========================================================================
    // Patched versions only, games in several discs
    // =========================================================================

    [Fact]
    public async Task PatchOnly_ShouldWriteThePatchedGameInPlaceOfTheOriginal()
    {
        AddGame("Game (USA)", ThreeTracks());
        WritePatch("Game (USA) [T-Fr].bps", Track1, Patched1);
        var config = Config();
        config.PatchOnly = true;

        await SortAsync(config);

        DestinationFiles().Should().HaveCount(4).And.OnlyContain(f => f.Contains("[T-Fr]"));
    }

    [Fact]
    public async Task ADiscOfAGameInSeveralDiscs_ShouldBePatchedOnItsOwn_OutOfThePlaylist()
    {
        AddDiscs();
        WritePatch("Game (USA) (Disc 1) [T-Fr].bps", Track1, Patched1);
        var config = Config();
        config.GenerateM3u = true;

        var result = await SortAsync(config);

        var version = PatchedVersion(result);
        version.Status.Should().Be(FileStatus.Valid);
        version.TargetFilename.Should().Be("Game (USA) (Disc 1) [T-Fr].cue");
        var files = DestinationFiles();
        files.Where(f => f.Contains("[T-Fr]")).Should().HaveCount(2);
        var playlist = files.Should().ContainSingle(f => f.EndsWith(".m3u", StringComparison.Ordinal)).Subject;
        File.ReadAllLines(Destination(playlist)).Should().HaveCount(2).And.NotContain(l => l.Contains("[T-Fr]"));
    }

    // =========================================================================
    // Reports
    // =========================================================================

    [Fact]
    public async Task Reports_ShouldGiveEveryPatchOfAGame()
    {
        AddGame("Game (USA)", ThreeTracks());
        WritePatch("Hack/1.bps", Track1, Patched1);
        WritePatch("Hack/2.bps", Track2, Patched2);
        var result = await SortAsync();
        var json = _temp.GetFilePath("report.json");
        var csv = _temp.GetFilePath("report.csv");

        await _processor.ExportReportToJsonAsync(result.Items, result.Stats, json);
        await _processor.ExportReportToCsvAsync(result.Items, csv);

        using var document = JsonDocument.Parse(File.ReadAllText(json));
        document.RootElement.ToString().Should().Contain("1.bps | ").And.Contain("2.bps");
        File.ReadAllText(csv).Should().Contain("1.bps | ").And.Contain("2.bps");
    }

    [Fact]
    public async Task TheDatOfTheCollection_ShouldDescribeThePatchedGameAsTheSortWritesIt()
    {
        AddGame("Game (USA)", ThreeTracks());
        WritePatch("Game (USA) [T-Fr].bps", Track1, Patched1);
        var simulation = await SimulateAsync();
        var dat = _temp.GetFilePath("collection.dat");
        await _processor.ExportDatAsync(simulation.Items, dat, DatExportFormat.LogiqxXml, simulation.DatCatalog);
        await SortAsync();

        var roms = System.Xml.Linq.XDocument.Load(dat).Descendants("rom").ToDictionary(r => r.Attribute("name")!.Value);

        roms.Should().HaveCount(8);
        foreach (var name in DestinationFiles())
        {
            var written = File.ReadAllBytes(Destination(name));
            roms.Should().ContainKey(name);
            roms[name].Attribute("size")!.Value.Should().Be(written.Length.ToString(), name);
            roms[name].Attribute("crc")!.Value.ToUpperInvariant().Should().Be(Crc(written).ToString("X8"), name);
        }
    }

    // =========================================================================
    // Suggestions
    // =========================================================================

    [Fact]
    public async Task APatchNamedAfterTheGame_ShouldBeProposedItsTrackOfData()
    {
        // The audio track is the larger one
        AddGame("Game (USA)",
            ("Game (USA).cue", Ascii(Cue("Game (USA) (Track 1).bin", "Game (USA) (Track 2).bin"))),
            ("Game (USA) (Track 1).bin", Track3), ("Game (USA) (Track 2).bin", Track1));
        _temp.WriteBytes("patches/Game (USA).ips", Ips([new(10, Ascii("x"))]));

        var suggestions = Unapplied(await SimulateAsync()).Suggestions;

        suggestions.Should().ContainSingle().Which.Origin.DisplayName.Should().Be("Game (USA) (Track 1).bin");
    }

    [Fact]
    public async Task APatchNamedAfterATrack_ShouldBeProposedThisTrack()
    {
        AddGame("Game (USA)", ThreeTracks());
        _temp.WriteBytes("patches/Game (USA) (Track 2).ips", Ips([new(10, Ascii("x"))]));

        Unapplied(await SimulateAsync()).Suggestions[0].Origin.DisplayName.Should().Be("Game (USA) (Track 2).bin");
    }

    // =========================================================================
    // Names and layout
    // =========================================================================

    [Theory]
    [InlineData("Game (USA).cue", NamingConvention.Redump, "Game (USA) [T-Fr].cue")]
    [InlineData("Game (USA) (Track 01).bin", NamingConvention.Redump, "Game (USA) [T-Fr] (Track 01).bin")]
    [InlineData("track03.bin", NamingConvention.Redump, "track03 [T-Fr].bin")]
    [InlineData("Game (USA) (Track 1).bin", NamingConvention.Tosec, "Game (USA)[T-Fr] (Track 1).bin")]
    public void WithSetLabel_ShouldFollowTheNameOfTheGame(string name, NamingConvention convention, string expected) =>
        PatchMatcher.WithSetLabel(name, "Game (USA)", "T-Fr", convention).Should().Be(expected);

    [Fact]
    public void ReadLayout_ShouldGiveTheFilesOfADescriptorAndWhatTheyHold()
    {
        const string cue = "REM x\nFILE \"dir/a.bin\" BINARY\n  TRACK 01 MODE2/2352\n  TRACK 02 AUDIO\nFILE b.bin BINARY\n  TRACK 03 AUDIO\n";
        const string gdi = "2\n1 0 4 2352 \"a b.bin\" 0\n2 600 0 2352 c.raw 0\n";

        OpticalCompanionService.ReadLayout(cue, ".cue").Select(f => (f.Name, f.Tracks, f.HoldsData)).Should().Equal(("a.bin", 2, true), ("b.bin", 1, false));
        OpticalCompanionService.ReadLayout(gdi, ".gdi").Select(f => (f.Name, f.Tracks, f.HoldsData)).Should().Equal(("a b.bin", 1, true), ("c.raw", 1, false));
        OpticalCompanionService.ReadLayout("[CloneCD]", ".ccd").Should().BeEmpty();
    }
}
