using System.IO.Compression;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using static RomSieve.Core.Tests.Fixtures.DiscImage;
using static RomSieve.Core.Tests.Fixtures.PatchTestEncoder;

namespace RomSieve.Core.Tests;

/// <summary>
/// PPF patches without extract tried on the ROMs of the source (<see cref="PatchSourceTrial"/>): the disc whose sectors they
/// are consistent with proposed first, whatever its name, never applied; one they contradict no longer proposed for its
/// name; a ROM that has the original bytes they record, or not; the files read, in archives too, and when none is.
/// </summary>
public sealed class PpfSourceTrialTests : IDisposable
{
    private const int First = DiscSectorCheck.SystemAreaSectors;
    private const int Sectors = First + 8;

    private static readonly byte[] Text = Ascii("A line of the translated game, longer than the first one");

    private static readonly byte[] Disc = Create(1, Sectors);
    private static readonly byte[] OtherDisc = Create(2, Sectors);

    /// <summary>Another revision of the disc, which differs from it in a sector the patch does not change.</summary>
    private static readonly byte[] DiscRev1 = WithData(Disc, First + 6, 0, Text);

    private readonly CoreTestServices _services = new();
    private readonly TempDirectoryFixture _temp = new();
    private readonly SortProcessorService _processor;
    private readonly string _src;
    private readonly string _patches;
    private readonly List<string> _messages = [];
    private readonly List<LogMessage> _log = [];

    public PpfSourceTrialTests()
    {
        _processor = new SortProcessorService(
            _services.ChecksumService, _services.DatService, _services.NoIntroParser, _services.FilterService,
            _services.Organizer, _services.I18n, _services.OpticalCompanionService, _services.MameParser, _services.Patches,
            new CrcCacheService(_temp.GetFilePath(Path.Combine("cache", "crc_cache.json"))), _services.PatchLinks, _services.Frontends);
        _src = _temp.CreateSubdirectory("src");
        _patches = _temp.CreateSubdirectory("patches");
    }

    public void Dispose() => _temp.Dispose();

    /// <summary>The disc with a text changed in two of its sectors.</summary>
    private static byte[] Translate(byte[] disc, bool sign = true) =>
        WithData(WithData(disc, First, 100, Text, sign: sign), First + 2, 200, Text, sign: sign);

    private static byte[] Ppf(byte[] disc, string description = "", bool undo = false, bool sign = true) =>
        Ppf3(PpfDiff(disc, Translate(disc, sign)), description: description, undo: undo);

    private static byte[] Audio(int seed)
    {
        var track = new byte[30 * SectorSize];
        new Random(seed).NextBytes(track);
        return track;
    }

    /// <summary>The files of a disc: a descriptor, the data track given, and two audio tracks of its own.</summary>
    private static List<(string Name, byte[] Data)> Tracks(string game, byte[] disc)
    {
        var seed = game.Sum(c => c);
        List<(string Name, byte[] Data)> tracks =
        [
            ($"{game} (Track 1).bin", disc), ($"{game} (Track 2).bin", Audio(seed)), ($"{game} (Track 3).bin", Audio(seed + 100))
        ];
        var cue = string.Concat(tracks.Select((t, i) =>
            $"FILE \"{t.Name}\" BINARY\r\n  TRACK 0{i + 1} {(i == 0 ? "MODE2/2352" : "AUDIO")}\r\n    INDEX 01 00:00:00\r\n"));
        return [($"{game}.cue", Ascii(cue)), .. tracks];
    }

    private void WriteFiles(string game, byte[] disc)
    {
        foreach (var (name, data) in Tracks(game, disc))
        {
            _temp.WriteBytes($"src/{name}", data);
        }
    }

    private void WriteZip(string game, byte[] disc)
    {
        using var archive = ZipFile.Open(Path.Combine(_src, game + ".zip"), ZipArchiveMode.Create);
        foreach (var (name, data) in Tracks(game, disc))
        {
            using var stream = archive.CreateEntry(name).Open();
            stream.Write(data);
        }
    }

    private string WriteDat(params (string Game, byte[] Disc)[] games)
    {
        var content = string.Concat(games.Select(g =>
            $"""<game name="{g.Game}"><description>{g.Game}</description>{string.Concat(Tracks(g.Game, g.Disc).Select(t => Rom(t.Name, t.Data)))}</game>"""));
        return _temp.WriteText(
            "dat/psx.dat",
            $"""<?xml version="1.0"?><datafile><header><name>Sony - PlayStation</name><homepage>redump.org</homepage></header>{content}</datafile>""");
    }

    private static string Rom(string name, byte[] data) => $"""<rom name="{name}" size="{data.Length}" crc="{Crc(data):x8}"/>""";

    /// <summary>Writes games on the disk, and the DAT that identifies them.</summary>
    private string WriteGames(params (string Game, byte[] Disc)[] games)
    {
        foreach (var (game, disc) in games)
        {
            WriteFiles(game, disc);
        }

        return WriteDat(games);
    }

    private SortConfig Config(string dat) => new()
    {
        SourceDir = _src,
        DestinationDir = _temp.GetFilePath("dst"),
        Pattern = string.Empty,
        NamingConvention = NamingConvention.NoIntro,
        DatFile = dat,
        PatchDir = _patches
    };

    private Task<SortExecutionResult> SimulateAsync(string dat, Action<SortConfig>? configure = null)
    {
        var config = Config(dat);
        configure?.Invoke(config);
        return _processor.ExecuteAsync(
            config,
            isDryRun: true,
            progress: new SynchronousProgress<SortProgress>(p => _messages.Add(p.Message?.Key ?? string.Empty)),
            logProgress: new SynchronousProgress<LogMessage>(_log.Add));
    }

    private static UnappliedPatch Unapplied(SortExecutionResult result)
    {
        result.Items.Should().NotContain(it => it.Patch != null || it.IsPatchedVersion, "a ROM found by trying a patch is never applied");
        return result.UnappliedPatches.Should().ContainSingle().Subject;
    }

    private static IEnumerable<string> Names(UnappliedPatch patch) => patch.Suggestions.Select(s => Path.GetFileName(OriginName(s.Origin)));

    private static string OriginName(ProcessItem item) => item.ArchiveMember ?? item.SourcePath;

    private string Why(PatchOriginSuggestion suggestion) => _services.I18n.Format(suggestion.Reason!);

    private bool TriedRoms => _messages.Contains("progress.trying_patches");

    // =========================================================================
    // The sectors of a disc
    // =========================================================================

    [Fact]
    public async Task TheDiscItWasMadeFor_ShouldBeProposed_WhateverItsName()
    {
        var dat = WriteGames(("Fighter 3 (Europe)", Disc), ("Other Game (USA)", OtherDisc));
        _temp.WriteBytes("patches/TK3Law.ppf", Ppf(Disc));

        var result = await SimulateAsync(dat);

        var unapplied = Unapplied(result);
        _services.I18n.Format(unapplied.Reason).Should().Be(
            "Le patch semble fait pour Fighter 3 (Europe) (Track 1).bin : confirmez cette ROM dans la fenêtre Patchs");
        _log.Should().ContainSingle(l => l.Message.Key == "log.patch_not_applied")
            .Which.Message.Args["reason"].Should().Be(unapplied.Reason, "the log says it too");
        unapplied.CanBeGivenARom.Should().BeTrue();
        var suggestion = unapplied.Suggestions.Should().ContainSingle().Subject;
        suggestion.Origin.SourcePath.Should().EndWith("Fighter 3 (Europe) (Track 1).bin");
        suggestion.Crc32.Should().Be(Crc(Disc));
        suggestion.Offset.Should().Be(0);
        suggestion.WithCopierHeader.Should().BeNull();
        Why(suggestion).Should().Be("Le patch s'accorde avec ce disque : 2 secteurs vérifiés");
        TriedRoms.Should().BeTrue("reading the source may take a while");
    }

    [Fact]
    public async Task TheRomProposed_ShouldBeTheOneTheUserMayChoose()
    {
        var dat = WriteGames(("Fighter 3 (Europe)", Disc));
        var patch = Ppf(Disc);
        _temp.WriteBytes("patches/TK3Law.ppf", patch);
        var suggestion = Unapplied(await SimulateAsync(dat)).Suggestions.Single();

        await _services.PatchLinks.UpdateAsync(
            [new(new(PatchKey.Of(patch), "TK3Law.ppf"), PatchLink.ToOrigin("TK3Law.ppf", suggestion.Crc32, "Fighter 3 (Europe) (Track 1).bin"))], (_, _) => { });
        _messages.Clear();
        var result = await SimulateAsync(dat);

        result.UnappliedPatches.Should().BeEmpty();
        result.Items.Should().ContainSingle(it => it.IsPatchedVersion);
        TriedRoms.Should().BeFalse("a patch that has its ROM is not tried on the others");
    }

    [Fact]
    public async Task TwoRevisionsWithTheSameSectors_ShouldBothBeProposed_TheOneItsNameDesignatesFirst()
    {
        var dat = WriteGames(("Fighter 3 (Europe)", Disc), ("Fighter 3 (Europe) (Rev 1)", DiscRev1));
        _temp.WriteBytes("patches/TK3Law.ppf", Ppf(Disc));
        _temp.WriteBytes("patches/Fighter 3 (Europe) (Rev 1) Law.ppf", Ppf(Disc, "Law"));

        var result = await SimulateAsync(dat);

        var patches = result.UnappliedPatches.ToDictionary(p => p.File.DisplayName);
        Names(patches["TK3Law.ppf"]).Should().Equal("Fighter 3 (Europe) (Rev 1) (Track 1).bin", "Fighter 3 (Europe) (Track 1).bin");
        Names(patches["Fighter 3 (Europe) (Rev 1) Law.ppf"]).First().Should().Be("Fighter 3 (Europe) (Rev 1) (Track 1).bin");
        patches.Values.SelectMany(p => p.Suggestions).Should().OnlyContain(s => s.Reason!.Key == "patches.why_sectors");
        patches.Values.Should().OnlyContain(p => p.Reason.Key == "reason.patch_no_crc", "only the user can tell which");
    }

    [Fact]
    public async Task TheSameDiscTwiceInTheSource_ShouldBeOneRomToConfirm()
    {
        var dat = WriteGames(("Fighter 3 (Europe)", Disc));
        WriteZip("Fighter 3 (Europe)", Disc);
        _temp.WriteBytes("patches/TK3Law.ppf", Ppf(Disc));

        var result = await SimulateAsync(dat);

        var unapplied = Unapplied(result);
        unapplied.Suggestions.Should().ContainSingle();
        unapplied.Reason.Key.Should().Be("reason.patch_confirm_origin");
    }

    [Fact]
    public async Task AChosenRomThatIsMissing_ShouldStayTheReason_WithTheDiscProposed()
    {
        var dat = WriteGames(("Fighter 3 (Europe)", Disc));
        var patch = Ppf(Disc);
        _temp.WriteBytes("patches/TK3Law.ppf", patch);
        await _services.PatchLinks.UpdateAsync([new(new(PatchKey.Of(patch), "TK3Law.ppf"), PatchLink.ToOrigin("TK3Law.ppf", 0x12345678, "Lost.bin"))], (_, _) => { });

        var result = await SimulateAsync(dat);

        var unapplied = Unapplied(result);
        unapplied.Reason.Key.Should().Be("reason.patch_link_origin_missing");
        Names(unapplied).Should().Equal("Fighter 3 (Europe) (Track 1).bin");
    }

    [Fact]
    public async Task ADiscItContradicts_ShouldNotBeProposedForItsName_NorAnyOfItsTracks()
    {
        var dat = WriteGames(("Fighter 3 (Europe)", OtherDisc));
        _temp.WriteBytes("patches/Fighter 3 hack.ppf", Ppf(Disc, "Fighter 3 modern controls"));

        var result = await SimulateAsync(dat);

        var unapplied = Unapplied(result);
        unapplied.Suggestions.Should().BeEmpty();
        unapplied.CanBeGivenARom.Should().BeTrue("the user may still choose any ROM");
    }

    [Fact]
    public async Task ADiscItContradicts_ShouldStillBeProposed_WhenItsReadmeNamesIt()
    {
        var dat = WriteGames(("Fighter 3 (Europe)", OtherDisc), ("Unrelated (USA)", Disc));
        _temp.WriteBytes("patches/law/law.ppf", Ppf(Disc));
        _temp.WriteText("patches/law/readme.txt", "Apply it to Fighter 3 (Europe) (Track 1).bin");

        var result = await SimulateAsync(dat);

        var unapplied = Unapplied(result);
        Names(unapplied).Should().Equal("Unrelated (USA) (Track 1).bin", "Fighter 3 (Europe) (Track 1).bin");
        unapplied.Reason.Args["origin"].Should().Be("Unrelated (USA) (Track 1).bin");
    }

    [Fact]
    public async Task APatchThatDoesNotUpdateTheEdc_ShouldKeepTheRomsOfItsName()
    {
        var dat = WriteGames(("Fighter 3 (Europe)", OtherDisc), ("Unrelated (USA)", Disc));
        _temp.WriteBytes("patches/Fighter 3 hack.ppf", Ppf(Disc, sign: false));

        var result = await SimulateAsync(dat);

        var suggestion = Unapplied(result).Suggestions.Should().ContainSingle().Subject;
        suggestion.Origin.SourcePath.Should().EndWith("Fighter 3 (Europe) (Track 1).bin");
        suggestion.Reason!.Key.Should().Be("patches.why_title");
        TriedRoms.Should().BeFalse("nothing in it may recognize a disc");
    }

    [Fact]
    public async Task ADiscTooSmallForWhatItWrites_ShouldNotBeProposed()
    {
        var dat = WriteGames(("Fighter 3 (Europe)", Disc[..((First + 1) * SectorSize)]));
        _temp.WriteBytes("patches/TK3Law.ppf", Ppf(Disc));

        var result = await SimulateAsync(dat);

        Unapplied(result).Suggestions.Should().BeEmpty("the first of its sectors is consistent, the other past the end");
    }

    [Fact]
    public async Task ADiscTheSortLeavesOut_ShouldStillBeProposed()
    {
        var dat = WriteGames(("Fighter 3 (Europe) (Demo)", Disc));
        _temp.WriteBytes("patches/TK3Law.ppf", Ppf(Disc));

        var result = await SimulateAsync(dat, c => c.Filters.NoIntroExcludeDemos = true);

        result.Items.Should().Contain(it => it.Status == FileStatus.Excluded);
        Names(Unapplied(result)).Should().Equal("Fighter 3 (Europe) (Demo) (Track 1).bin");
    }

    [Fact]
    public async Task AFileMissingFromTheDat_ShouldNeverBeProposed()
    {
        var dat = WriteGames(("Other Game (USA)", OtherDisc));
        _temp.WriteBytes("src/Fighter 3 (Europe).bin", Disc);
        _temp.WriteBytes("patches/TK3Law.ppf", Ppf(Disc));

        var result = await SimulateAsync(dat);

        Unapplied(result).Suggestions.Should().BeEmpty();
    }

    [Fact]
    public async Task APatchSetAside_ShouldNotBeTried()
    {
        var dat = WriteGames(("Fighter 3 (Europe)", Disc));
        var patch = Ppf(Disc);
        _temp.WriteBytes("patches/TK3Law.ppf", patch);
        await _services.PatchLinks.UpdateAsync([new(new(PatchKey.Of(patch), "TK3Law.ppf"), PatchLink.Ignore("TK3Law.ppf"))], (_, _) => { });

        var result = await SimulateAsync(dat);

        result.IgnoredPatches.Should().ContainSingle();
        TriedRoms.Should().BeFalse();
    }

    [Fact]
    public async Task ADiscInAnArchive_ShouldBeProposed()
    {
        WriteZip("Fighter 3 (Europe)", Disc);
        WriteZip("Other Game (USA)", OtherDisc);
        var dat = WriteDat(("Fighter 3 (Europe)", Disc), ("Other Game (USA)", OtherDisc));
        _temp.WriteBytes("patches/TK3Law.ppf", Ppf(Disc));

        var result = await SimulateAsync(dat);

        Unapplied(result).Suggestions.Should().ContainSingle()
            .Which.Origin.ArchiveMember.Should().Be("Fighter 3 (Europe) (Track 1).bin");
        _log.Should().NotContain(l => l.Message.Key.StartsWith("log.patch_trial_limited", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ACancellation_ShouldStopTheTrials()
    {
        var dat = WriteGames(("Fighter 3 (Europe)", Disc), ("Other Game (USA)", OtherDisc));
        _temp.WriteBytes("patches/TK3Law.ppf", Ppf(Disc));
        using var cancellation = new CancellationTokenSource();
        var progress = new SynchronousProgress<SortProgress>(p =>
        {
            if (p.Message?.Key == "progress.trying_patches")
            {
                cancellation.Cancel();
            }
        });

        var simulate = () => _processor.ExecuteAsync(Config(dat), isDryRun: true, progress: progress, cancellationToken: cancellation.Token);

        await simulate.Should().ThrowAsync<OperationCanceledException>();
    }

    // =========================================================================
    // The same patch for each disc of a game
    // =========================================================================

    private static byte[] NumberedDisc(int number) => WithData(Disc, First + 6, 0, Ascii($"DISC NUMBER {number}"));

    private static string DiscTrack(int number) => $"Story (USA) (Disc {number}) (Track 1).bin";

    /// <summary>A game in three discs, and the same patch three times, named after each of them.</summary>
    private (string Dat, byte[] Patch) WriteThreeDiscs()
    {
        var dat = WriteGames([.. Enumerable.Range(1, 3).Select(i => ($"Story (USA) (Disc {i})", NumberedDisc(i)))]);
        var patch = Ppf(Disc);
        foreach (var i in Enumerable.Range(1, 3))
        {
            _temp.WriteBytes($"patches/Story Platinum - Disc {i}.ppf", patch);
        }

        return (dat, patch);
    }

    private static PatchIdentity PatchOfDisc(byte[] patch, int number) => PatchIdentity.Among(
        Enumerable.Range(1, 3).Select(i => ((PatchKey?)PatchKey.Of(patch), $"Story Platinum - Disc {i}.ppf")),
        PatchKey.Of(patch),
        $"Story Platinum - Disc {number}.ppf");

    [Fact]
    public async Task ThePatchOfEachDisc_ShouldBeProposedItsOwnDiscFirst()
    {
        var (dat, _) = WriteThreeDiscs();

        var result = await SimulateAsync(dat);

        result.UnappliedPatches.Select(p => Names(p).ToList()).Should().BeEquivalentTo(
            new[] { new[] { DiscTrack(1), DiscTrack(2), DiscTrack(3) }, [DiscTrack(2), DiscTrack(1), DiscTrack(3)], [DiscTrack(3), DiscTrack(1), DiscTrack(2)] },
            o => o.WithStrictOrdering());
        result.UnappliedPatches.Should().OnlyContain(p => p.Reason.Key == "reason.patch_no_crc", "its name is a clue, not a proof");
    }

    [Fact]
    public async Task ADiscNamedInAReadmeOfAllOfThem_ShouldComeAfterTheOneOfThePatch()
    {
        var (dat, _) = WriteThreeDiscs();
        _temp.WriteText("patches/readme.txt", string.Join("\r\n", Enumerable.Range(1, 3).Select(DiscTrack)));

        var result = await SimulateAsync(dat);

        result.UnappliedPatches.Select(p => Names(p).First()).Should().Equal(DiscTrack(1), DiscTrack(2), DiscTrack(3));
    }

    [Fact]
    public async Task ThePatchOfEachDisc_ShouldApplyToTheDiscChosenForIt()
    {
        var (dat, patch) = WriteThreeDiscs();
        await _services.PatchLinks.UpdateAsync(
            [.. Enumerable.Range(1, 3).Select(i => KeyValuePair.Create(
                PatchOfDisc(patch, i), (PatchLink?)PatchLink.ToOrigin(string.Empty, Crc(NumberedDisc(i)), DiscTrack(i))))],
            (_, _) => { });

        var result = await _processor.ExecuteAsync(Config(dat), isDryRun: false);

        result.UnappliedPatches.Should().BeEmpty();
        result.Items.Where(it => it.IsPatchedVersion).Should().HaveCount(3).And.OnlyContain(it => it.Status == FileStatus.Valid);
        var tracks = Directory.GetFiles(_temp.GetFilePath("dst"), "*(Track 1).bin", SearchOption.AllDirectories)
            .Where(f => f.Contains("Platinum", StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
        tracks.Should().HaveCount(3, "each disc has its patched version, with a name of its own");
        tracks.Select(f => Crc(File.ReadAllBytes(f))).Should().Equal(Enumerable.Range(1, 3).Select(i => Crc(Translate(NumberedDisc(i)))));
    }

    [Fact]
    public async Task SettingAsideThePatchOfADisc_ShouldLeaveTheOthers()
    {
        var (dat, patch) = WriteThreeDiscs();
        await _services.PatchLinks.UpdateAsync([new(PatchOfDisc(patch, 2), PatchLink.Ignore(string.Empty))], (_, _) => { });

        var result = await SimulateAsync(dat);

        result.IgnoredPatches.Should().ContainSingle().Which.File.DisplayName.Should().Be("Story Platinum - Disc 2.ppf");
        result.UnappliedPatches.Should().HaveCount(2);
    }

    // =========================================================================
    // The original bytes it records
    // =========================================================================

    [Fact]
    public async Task TheRomWithItsOriginalBytes_ShouldBeProposed_AndNotOneWithout()
    {
        var rom = Random(1, 0x8000);
        var target = (byte[])rom.Clone();
        Text.CopyTo(target, 0x5000);
        var dat = WriteCartridges("Nintendo - Game Boy Advance", "gba", ("Quest (Japan)", rom), ("Hack Land (USA)", Random(2, 0x8000)));
        _temp.WriteBytes("patches/Hack Land.ppf", Ppf3(PpfDiff(rom, target), undo: true));

        var result = await SimulateAsync(dat);

        var suggestion = Unapplied(result).Suggestions.Should().ContainSingle("the patch would refuse the one its name designates").Subject;
        suggestion.Origin.SourcePath.Should().EndWith("Quest (Japan).gba");
        Why(suggestion).Should().Be("Cette ROM contient les octets d'origine que le patch enregistre");
    }

    [Fact]
    public async Task ARomWithoutItsOriginalBytes_ShouldNotBeProposed_EvenNamedByItsReadme()
    {
        var dat = WriteGames(("Fighter 3 (Europe)", OtherDisc));
        _temp.WriteBytes("patches/law/law.ppf", Ppf(Disc, undo: true));
        _temp.WriteText("patches/law/readme.txt", "Apply it to Fighter 3 (Europe) (Track 1).bin");

        var result = await SimulateAsync(dat);

        var unapplied = Unapplied(result);
        unapplied.Suggestions.Should().BeEmpty("the patch would refuse it");
        unapplied.Reason.Key.Should().Be("reason.patch_no_crc", "the ROM its readme names is not missing");
    }

    [Fact]
    public async Task ItsOriginalBytes_ShouldRecognizeADisc_EvenWithoutTheEdcUpdated()
    {
        var dat = WriteGames(("Fighter 3 (Europe)", Disc), ("Other Game (USA)", OtherDisc));
        _temp.WriteBytes("patches/Other Game.ppf", Ppf(Disc, undo: true, sign: false));

        var result = await SimulateAsync(dat);

        var suggestion = Unapplied(result).Suggestions.Should().ContainSingle().Subject;
        suggestion.Origin.SourcePath.Should().EndWith("Fighter 3 (Europe) (Track 1).bin");
        suggestion.Reason!.Key.Should().Be("patches.why_original_bytes");
    }

    [Fact]
    public async Task ARomOfASystemWithCopierHeaders_ShouldStillBeProposedForItsName()
    {
        // The patch may have been made from the same ROM with its header, which moves every byte
        var rom = Random(1, 0x8000);
        byte[] withHeader = [.. new byte[512], .. rom];
        var target = (byte[])withHeader.Clone();
        Text.CopyTo(target, 0x5000);
        var dat = WriteCartridges("Nintendo - Super Nintendo Entertainment System", "sfc", ("Quest (Japan)", rom));
        _temp.WriteBytes("patches/Quest hack.ppf", Ppf3(PpfDiff(withHeader, target), undo: true));

        var result = await SimulateAsync(dat);

        Names(Unapplied(result)).Should().Contain("Quest (Japan).sfc");
    }

    [Fact]
    public async Task ItsOriginalBytes_ShouldRecognizeTheDataAfterACopierHeader()
    {
        var rom = Random(1, 0x8000);
        var target = (byte[])rom.Clone();
        Text.CopyTo(target, 0x5000);
        var dat = WriteCartridges("Nintendo - Super Nintendo Entertainment System", "sfc", ("Quest (Japan)", rom));
        _temp.WriteBytes("src/Quest (Japan).sfc", [.. new byte[512], .. rom]);
        _temp.WriteBytes("patches/hack.ppf", Ppf3(PpfDiff(rom, target), undo: true));

        var result = await SimulateAsync(dat);

        var suggestion = Unapplied(result).Suggestions.First();
        suggestion.Offset.Should().Be(512);
        suggestion.Crc32.Should().Be(Crc(rom));
        suggestion.WithCopierHeader.Should().BeFalse();
        suggestion.Reason!.Key.Should().Be("patches.why_original_bytes");
    }

    private string WriteCartridges(string system, string extension, params (string Game, byte[] Data)[] roms)
    {
        foreach (var (game, data) in roms)
        {
            _temp.WriteBytes($"src/{game}.{extension}", data);
        }

        var games = string.Concat(roms.Select(r =>
            $"""<game name="{r.Game}"><description>{r.Game}</description>{Rom($"{r.Game}.{extension}", r.Data)}</game>"""));
        return _temp.WriteText(
            "dat/cartridges.dat",
            $"""<?xml version="1.0"?><datafile><header><name>{system}</name><homepage>No-Intro</homepage></header>{games}</datafile>""");
    }

    private static byte[] Random(int seed, int size)
    {
        var data = new byte[size];
        new Random(seed).NextBytes(data);
        return data;
    }

    [Fact]
    public void ReadOriginalSectors_ShouldGiveTheBytesThePatchReplaces()
    {
        var sectors = PpfPatch.ReadOriginalSectors(Ppf(Disc, undo: true), 64);

        sectors.Select(s => s.Index).Should().Equal(First, First + 2);
        sectors.Should().OnlyContain(s => s.IsFoundIn(SectorOf(Disc, s.Index)));
        sectors.Should().NotContain(s => s.IsFoundIn(SectorOf(OtherDisc, s.Index)));
        sectors.Should().NotContain(s => s.IsFoundIn(SectorOf(Translate(Disc), s.Index)));
        PpfPatch.ReadOriginalSectors(Ppf(Disc, undo: true), 1).Should().ContainSingle();
        PpfPatch.ReadOriginalSectors(Ppf(Disc), 64).Should().BeEmpty("it records none");
    }

    // =========================================================================
    // The files read
    // =========================================================================

    private async Task<PatchEvidence> EvidenceAsync(byte[] patch) =>
        new(PatchKey.Of(patch), await _services.Patches.ReadHeaderAsync(new MemoryStream(patch)), patch);

    private static ProcessItem Item(string path, byte[] data, string? member = null) => new()
    {
        SourcePath = path,
        FileSize = data.Length,
        Parsed = new ParsedRomName { RawFilename = member ?? Path.GetFileName(path) },
        ArchivePath = member is null ? null : path,
        ArchiveMember = member
    };

    private static PatchSourceTrial.Rom OnDisk(string path, byte[] data) =>
        new(Item(path, data), 0, data.Length, Crc(data), IsInSet: false);

    private static PatchSourceTrial.Rom InArchive(string path, string member, byte[] data) =>
        new(Item(path, data, member), 0, data.Length, Crc(data), IsInSet: false);

    private string Zip(string name, byte[] data)
    {
        var path = Path.Combine(_src, name + ".zip");
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        using var stream = archive.CreateEntry(name + ".bin").Open();
        stream.Write(data);
        return path;
    }

    [Fact]
    public async Task TheRomsInArchives_ShouldBeTriedInTheirOrder_UnderTheLimit()
    {
        var evidence = await EvidenceAsync(Ppf(Disc));
        var first = InArchive(Zip("a", DiscRev1), "a.bin", DiscRev1);
        var second = InArchive(Zip("b", Disc), "b.bin", Disc);

        // Enough for what the first needs, up to the last sector the patch changes
        const long Needed = (First + 3) * SectorSize;
        var trial = new PatchSourceTrial(_services.ChecksumService, Needed);
        await trial.RunAsync([evidence], [first, second], null, CancellationToken.None);

        trial.OutcomeOf(evidence.Key, Crc(DiscRev1)).Should().Be(new PatchTrial(PatchTrialOutcome.Consistent, 2));
        trial.OutcomeOf(evidence.Key, Crc(Disc)).Should().BeNull();
        trial.SkippedRoms.Should().Be(1);
        trial.DecompressedBytes.Should().Be(Needed, "nothing is read past the last sector needed");
    }

    [Fact]
    public async Task ADiscOnTheDisk_ShouldBeReadRatherThanItsCopyInAnArchive_OutsideTheLimit()
    {
        var evidence = await EvidenceAsync(Ppf(Disc));
        var archived = InArchive(Zip("a", Disc), "a.bin", Disc);
        var onDisk = OnDisk(_temp.WriteBytes("src/b.bin", Disc), Disc);

        var trial = new PatchSourceTrial(_services.ChecksumService, maxArchiveBytes: 0);
        await trial.RunAsync([evidence], [archived, onDisk], null, CancellationToken.None);

        trial.OutcomeOf(evidence.Key, Crc(Disc))!.Value.Outcome.Should().Be(PatchTrialOutcome.Consistent);
        trial.SkippedRoms.Should().Be(0);
        trial.DecompressedBytes.Should().Be(0);
    }

    [Fact]
    public async Task AWrongDisc_ShouldCostItsFirstSectorJudged()
    {
        var evidence = await EvidenceAsync(Ppf(Disc));

        var trial = new PatchSourceTrial(_services.ChecksumService);
        await trial.RunAsync([evidence], [InArchive(Zip("a", OtherDisc), "a.bin", OtherDisc)], null, CancellationToken.None);

        trial.OutcomeOf(evidence.Key, Crc(OtherDisc))!.Value.Outcome.Should().Be(PatchTrialOutcome.Contradicted);
        trial.DecompressedBytes.Should().Be((First + 1) * SectorSize);
    }

    [Fact]
    public async Task AFileThatCannotBeRead_ShouldSayNothing_AndLeaveItsCopyToBeTried()
    {
        var evidence = await EvidenceAsync(Ppf(Disc));
        var missing = OnDisk(Path.Combine(_src, "missing.bin"), Disc);
        var truncated = OnDisk(_temp.WriteBytes("src/truncated.bin", OtherDisc[..5000]), OtherDisc);
        var notAnArchive = InArchive(_temp.WriteBytes("src/broken.zip", Text), "a.bin", DiscRev1);
        var copy = InArchive(Zip("copy", Disc), "copy.bin", Disc);

        var trial = new PatchSourceTrial(_services.ChecksumService);
        await trial.RunAsync([evidence], [missing, truncated, notAnArchive, copy], null, CancellationToken.None);

        trial.OutcomeOf(evidence.Key, Crc(Disc))!.Value.Outcome.Should().Be(PatchTrialOutcome.Consistent);
        trial.OutcomeOf(evidence.Key, Crc(OtherDisc)).Should().BeNull();
        trial.OutcomeOf(evidence.Key, Crc(DiscRev1)).Should().BeNull();
        trial.SkippedRoms.Should().Be(0);
    }

    [Fact]
    public async Task SeveralPatches_ShouldBeTriedInOneReadingOfEachRom()
    {
        var ofDisc = await EvidenceAsync(Ppf(Disc));
        var ofOther = await EvidenceAsync(Ppf(OtherDisc));
        var ranks = new List<(int, int)>();

        var trial = new PatchSourceTrial(_services.ChecksumService);
        await trial.RunAsync([ofDisc, ofOther], [InArchive(Zip("a", Disc), "a.bin", Disc)], (i, n) => ranks.Add((i, n)), CancellationToken.None);

        trial.OutcomeOf(ofDisc.Key, Crc(Disc))!.Value.Outcome.Should().Be(PatchTrialOutcome.Consistent);
        trial.OutcomeOf(ofOther.Key, Crc(Disc))!.Value.Outcome.Should().Be(PatchTrialOutcome.Contradicted);
        trial.DecompressedBytes.Should().Be((First + 3) * SectorSize);
        ranks.Should().Equal((1, 1));
    }

    [Theory]
    [InlineData("roms_solid.7z")]
    [InlineData("roms_nonsolid.7z")]
    public async Task ARomInA7z_ShouldBeTried(string fixture)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Archives", fixture);
        var member = _services.ChecksumService.GetArchiveMembers(path).First(m => m.Size == 8192);
        byte[] rom;
        using (var stream = _services.ChecksumService.OpenArchiveMember(path, member.MemberName))
        using (var content = new MemoryStream())
        {
            stream.CopyTo(content);
            rom = content.ToArray();
        }

        var target = (byte[])rom.Clone();
        Text.CopyTo(target, 5000);
        var evidence = await EvidenceAsync(Ppf3(PpfDiff(rom, target), undo: true));

        var trial = new PatchSourceTrial(_services.ChecksumService);
        await trial.RunAsync([evidence], [InArchive(path, member.MemberName, rom)], null, CancellationToken.None);

        trial.OutcomeOf(evidence.Key, Crc(rom)).Should().Be(new PatchTrial(PatchTrialOutcome.Consistent));
    }

    private sealed class SynchronousProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
