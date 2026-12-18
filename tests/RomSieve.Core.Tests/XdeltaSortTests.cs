using System.IO.Compression;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using static RomSieve.Core.Tests.Fixtures.PatchTestEncoder;
using static RomSieve.Core.Tests.Fixtures.VcdiffTestEncoder;

namespace RomSieve.Core.Tests;

/// <summary>
/// xdelta patches in sorts: an xdelta does not designate its ROM, so it is matched like an IPS (the ROM the user chose,
/// the CRC32 of its name or of its readme); the ROMs proposed for it (the file it was made from, those of about the size
/// of its source, never too small a ROM); a patch made from a descriptor or of a compression RomSieve does not decode,
/// refused but set aside; one in an archive; and the patched versions written by real sorts in each mode, journaled and
/// undone, the wrong ROM refused by the Adler-32 of its windows.
/// </summary>
public sealed class XdeltaSortTests : IDisposable
{
    private readonly CoreTestServices _services = new();
    private readonly TempDirectoryFixture _temp = new();
    private readonly CrcCacheService _crcCache;
    private readonly OperationJournalService _journal;
    private readonly SortProcessorService _processor;
    private readonly string _src;
    private readonly string _dst;
    private readonly string _patches;

    private static readonly byte[] Japan = Data(1, 4096);
    private static readonly byte[] Usa = Data(2, 5000);
    private static readonly byte[] Translated = [.. Japan, .. Ascii("English")];

    public XdeltaSortTests()
    {
        _crcCache = new CrcCacheService(_temp.GetFilePath(Path.Combine("cache", "crc_cache.json")));
        _journal = new OperationJournalService(_temp.GetFilePath("journals"), _services.ChecksumService, _crcCache);
        _processor = new SortProcessorService(
            _services.ChecksumService, _services.DatService, _services.NoIntroParser, _services.FilterService,
            _services.Organizer, _services.I18n, _services.OpticalCompanionService, _services.MameParser, _services.Patches,
            _crcCache, _services.PatchLinks, _services.Frontends, _journal);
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

    /// <summary>
    /// The xdelta that copies the whole of <paramref name="source"/>, then adds "English": a window whose segment is the
    /// source, so that it needs a source of that size at least, its sections compressed when it announces a compressor.
    /// </summary>
    private static byte[] Xdelta(byte[] source, string? application = null, byte? compression = null) =>
        Encode(
            source,
            [new Window([new CopyOp(0, source.Length), new AddOp(Ascii("English"))]) { Segment = new Segment(0, source.Length), Compressed = compression is not null }],
            application,
            compression);

    /// <summary>The application header of xdelta3 for a patch made from <paramref name="sourceName"/>.</summary>
    private static string MadeFrom(string sourceName) => $"Game (T-En).sfc//{sourceName}/";

    private string WriteDat(params (string Game, byte[] Data)[] roms)
    {
        var games = string.Concat(roms.Select(r =>
            $"""<game name="{r.Game}"><description>{r.Game}</description><rom name="{r.Game}.sfc" size="{r.Data.Length}" crc="{Crc(r.Data):x8}"/></game>"""));
        foreach (var (game, data) in roms)
        {
            _temp.WriteBytes($"src/{game}.sfc", data);
        }

        return _temp.WriteText(
            "dat/snes.dat",
            $"""<?xml version="1.0"?><datafile><header><name>Nintendo - Super Nintendo Entertainment System</name><homepage>No-Intro</homepage></header>{games}</datafile>""");
    }

    private string WriteJapanAndUsa() => WriteDat(("Game (Japan)", Japan), ("Game (USA)", Usa));

    private SortConfig Config(string dat, TransferMode mode = TransferMode.Copy) => new()
    {
        SourceDir = _src,
        DestinationDir = _dst,
        Pattern = string.Empty,
        TransferMode = mode,
        AppendToDestination = true,
        NamingConvention = NamingConvention.NoIntro,
        DatFile = dat,
        PatchDir = _patches
    };

    private Task<SortExecutionResult> SimulateAsync(string dat) => _processor.ExecuteAsync(Config(dat), isDryRun: true);

    private Task<SortExecutionResult> SortAsync(string dat, TransferMode mode = TransferMode.Copy) =>
        _processor.ExecuteAsync(Config(dat, mode), isDryRun: false);

    private async Task ChooseAsync(byte[] patch, PatchLink link) =>
        (await _services.PatchLinks.UpdateAsync([new(new(PatchKey.Of(patch), link.PatchName), link)], (_, _) => { })).Should().BeTrue();

    private static ProcessItem PatchedVersion(SortExecutionResult result) => result.Items.Single(it => it.Patch is not null);

    private static UnappliedPatch Unapplied(SortExecutionResult result) => result.UnappliedPatches.Should().ContainSingle().Subject;

    private List<string> DestinationFiles() =>
        Directory.EnumerateFiles(_dst, "*", SearchOption.AllDirectories)
            .Where(f => !DestinationGuard.IsGuardPath(f))
            .Select(f => Path.GetRelativePath(_dst, f))
            .Order(StringComparer.Ordinal)
            .ToList();

    // =========================================================================
    // What designates its ROM
    // =========================================================================

    [Fact]
    public async Task AnXdeltaWithoutAnyClue_ShouldBeLeftUnappliedAndCanBeGivenARom()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes("patches/Translation.xdelta", Xdelta(Japan));

        var result = await SimulateAsync(dat);

        result.Items.Should().NotContain(it => it.Patch != null);
        var unapplied = Unapplied(result);
        unapplied.Reason.Key.Should().Be("reason.patch_no_crc");
        unapplied.CanBeGivenARom.Should().BeTrue("an xdelta does not designate its ROM");
        unapplied.Key.Should().Be(PatchKey.Of(Xdelta(Japan)));
    }

    [Fact]
    public async Task TheCrcOfItsName_ShouldDesignateItsRom()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes($"patches/Game (Japan) (T-En) [{Crc(Japan):x8}].xdelta", Xdelta(Japan));

        var result = await SimulateAsync(dat);

        var version = PatchedVersion(result).Patch!;
        version.Format.Should().Be(PatchFormat.Xdelta);
        version.Origin.DisplayName.Should().Be("Game (Japan).sfc");
        version.CrcSource.Should().Be(PatchCrcSource.FileName);
    }

    [Fact]
    public async Task TheCrcOfItsReadme_ShouldDesignateItsRom()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes("patches/Game ES/parche.xdelta", Xdelta(Japan));
        _temp.WriteText("patches/Game ES/Leeme.txt", $"CRC32 de la ISO original:\n\nJapón : {Crc(Japan):X8}\n");

        var result = await SimulateAsync(dat);

        var version = PatchedVersion(result).Patch!;
        version.Origin.DisplayName.Should().Be("Game (Japan).sfc");
        version.CrcSource.Should().Be(PatchCrcSource.Notes);
    }

    [Fact]
    public async Task TheRomTheUserChose_ShouldBeItsOrigin()
    {
        var dat = WriteJapanAndUsa();
        var patch = Xdelta(Japan);
        _temp.WriteBytes("patches/Translation.xdelta", patch);
        await ChooseAsync(patch, PatchLink.ToOrigin("Translation.xdelta", Crc(Japan), "Game (Japan).sfc"));

        var result = await SimulateAsync(dat);

        var version = PatchedVersion(result).Patch!;
        version.Origin.DisplayName.Should().Be("Game (Japan).sfc");
        version.CrcSource.Should().Be(PatchCrcSource.Link);
    }

    [Fact]
    public async Task ARomSmallerThanTheSegmentsOfThePatch_ShouldNeverBeItsOrigin()
    {
        var dat = WriteJapanAndUsa();
        var patch = Xdelta(Usa);
        _temp.WriteBytes("patches/Hack.xdelta", patch);
        await ChooseAsync(patch, PatchLink.ToOrigin("Hack.xdelta", Crc(Japan), "Game (Japan).sfc"));

        var result = await SimulateAsync(dat);

        result.Items.Should().NotContain(it => it.Patch != null);
        var reason = Unapplied(result).Reason;
        reason.Key.Should().Be("reason.patch_source_too_small");
        reason.Args["size"].Should().Be((long)Usa.Length);
    }

    [Fact]
    public async Task APatchSetAside_ShouldBeListedAsSuchAndCanBeTakenBack()
    {
        var dat = WriteJapanAndUsa();
        var patch = Xdelta(Japan);
        _temp.WriteBytes($"patches/Game (Japan) (T-En) [{Crc(Japan):x8}].xdelta", patch);
        await ChooseAsync(patch, PatchLink.Ignore("Game (Japan) (T-En).xdelta"));

        var result = await SimulateAsync(dat);

        result.Items.Should().NotContain(it => it.Patch != null);
        var ignored = result.IgnoredPatches.Should().ContainSingle().Subject;
        ignored.Format.Should().Be(PatchFormat.Xdelta);
        ignored.CanBeGivenARom.Should().BeTrue();
    }

    [Fact]
    public async Task AnXdeltaInAnArchive_ShouldBeRead()
    {
        var dat = WriteJapanAndUsa();
        var zip = Path.GetFullPath(_temp.GetFilePath("patches/translations.zip"));
        var member = $"Game (Japan) (T-En) [{Crc(Japan):x8}].xd3";
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            using var stream = archive.CreateEntry(member).Open();
            stream.Write(Xdelta(Japan));
        }

        var result = await SimulateAsync(dat);

        PatchedVersion(result).Patch!.File.Should().Be(new PatchFile(zip, member));
    }

    // =========================================================================
    // Refusals
    // =========================================================================

    [Fact]
    public async Task APatchMadeFromADescriptor_ShouldBeRefusedAndNeverGivenARom()
    {
        var dat = WriteJapanAndUsa();
        var patch = Xdelta(Japan, MadeFrom(@"C:\Isos\Game (Japan).cue"));
        _temp.WriteBytes($"patches/Game (Japan) (T-En) [{Crc(Japan):x8}].xdelta", patch);

        var result = await SimulateAsync(dat);

        result.Items.Should().NotContain(it => it.Patch != null, "the CRC32 of its name does not make it a patch of the ROM");
        var unapplied = Unapplied(result);
        unapplied.Reason.Key.Should().Be("reason.patch_descriptor_source");
        unapplied.Reason.Args["name"].Should().Be("Game (Japan).cue");
        unapplied.CanBeGivenARom.Should().BeFalse("no ROM is the origin of a patch of a whole disc image");
        unapplied.Suggestions.Should().BeEmpty();
    }

    [Fact]
    public async Task ACompressionRomSieveDoesNotDecode_ShouldBeRefusedButCanBeSetAside()
    {
        var dat = WriteJapanAndUsa();
        var patch = Xdelta(Japan, compression: 1);
        _temp.WriteBytes($"patches/Game (Japan) (T-En) [{Crc(Japan):x8}].xdelta", patch);

        var refused = await SimulateAsync(dat);

        var unapplied = Unapplied(refused);
        unapplied.Reason.Key.Should().Be("reason.patch_unreadable");
        var error = unapplied.Reason.Args["error"].Should().BeOfType<LocalizedMessage>().Subject;
        error.Key.Should().Be("patch.error_compression");
        error.Args["compression"].Should().Be("DJW");
        unapplied.Key.Should().Be(PatchKey.Of(patch), "a patch refused may still be set aside");

        await ChooseAsync(patch, PatchLink.Ignore("Game (Japan) (T-En).xdelta"));
        var setAside = await SimulateAsync(dat);
        setAside.UnappliedPatches.Should().BeEmpty();
        setAside.IgnoredPatches.Should().ContainSingle().Which.CanBeGivenARom.Should().BeFalse();
    }

    // =========================================================================
    // Suggestions
    // =========================================================================

    [Fact]
    public async Task TheFileThePatchWasMadeFrom_ShouldBeProposedFirst_ThenTheRomsOfAboutItsSize()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes("patches/Translation.xdelta", Xdelta(Japan, MadeFrom("Game (Japan).sfc#" + new string('7', 64))));

        var result = await SimulateAsync(dat);

        result.Items.Should().NotContain(it => it.Patch != null, "a suggestion is never applied");
        var suggestions = Unapplied(result).Suggestions;
        suggestions.Select(s => s.Origin.DisplayName).Should().Equal("Game (Japan).sfc", "Game (USA).sfc");
        suggestions.Select(s => s.Reason!.Key).Should().Equal("patches.why_source_name", "patches.why_size_close");
    }

    [Fact]
    public async Task TheRomsOfAboutTheSizeOfItsSource_ShouldBeProposedTheClosestFirst()
    {
        var bigger = Data(3, Japan.Length + 1000);
        var tooFar = Data(4, Japan.Length + (int)PatchMatcher.SizeMargin(Japan.Length) + 1);
        var dat = WriteDat(("Other (USA)", bigger), ("Game (Japan)", Japan), ("Far (Europe)", tooFar));
        _temp.WriteBytes("patches/Translation.xdelta", Xdelta(Japan));

        var result = await SimulateAsync(dat);

        var suggestions = Unapplied(result).Suggestions;
        suggestions.Select(s => s.Origin.DisplayName).Should().Equal("Game (Japan).sfc", "Other (USA).sfc");
        suggestions.Select(s => s.Reason!.Key).Should().Equal("patches.why_size_exact", "patches.why_size_close");
    }

    [Fact]
    public async Task TooManyRomsOfTheSizeOfItsSource_ShouldNotBeProposed()
    {
        var roms = Enumerable.Range(0, PatchMatcher.MaxSuggestions + 1).Select(i => ($"Game {i} (World)", Data(10 + i, Japan.Length))).ToArray();
        var dat = WriteDat(roms);
        _temp.WriteBytes("patches/Translation.xdelta", Xdelta(roms[0].Item2));

        var result = await SimulateAsync(dat);

        Unapplied(result).Suggestions.Should().BeEmpty("a size that many ROMs share designates none of them");
    }

    [Theory]
    [InlineData(4096L, 65536L)]
    [InlineData(100_000_000L, 1_000_000L)]
    public void SizeMargin_ShouldBeOnePercentOfTheSource_AtLeast64KiB(long minimum, long margin)
    {
        PatchMatcher.SizeMargin(minimum).Should().Be(margin);
    }

    // =========================================================================
    // Real sorts
    // =========================================================================

    [Fact]
    public async Task Copy_ShouldWriteThePatchedVersionAndJournalIt()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes($"patches/Game (Japan) (T-En) [{Crc(Japan):x8}].xdelta", Xdelta(Japan, compression: 2));

        var result = await SortAsync(dat);

        var patched = PatchedVersion(result);
        patched.Status.Should().Be(FileStatus.Valid);
        patched.Crc32.Should().Be(Crc(Translated).ToString("x8"));
        File.ReadAllBytes(patched.FinalTargetPath ?? patched.TargetPath!).Should().Equal(Translated);
        File.ReadAllBytes(Path.Combine(_src, "Game (Japan).sfc")).Should().Equal(Japan, "the origin is never modified");
        File.ReadAllText(result.JournalPath!).Should().Contain("\"kind\":\"Copy\"").And.Contain("\"patch\":");

        (await _journal.UndoAsync(result.JournalPath!)).Issues.Should().BeEmpty();
        DestinationFiles().Should().BeEmpty();
    }

    [Fact]
    public async Task Move_ShouldWriteThePatchedVersionBeforeItsOriginLeavesTheSource()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes($"patches/Game (Japan) (T-En) [{Crc(Japan):x8}].xdelta", Xdelta(Japan));

        var result = await SortAsync(dat, TransferMode.Move);

        var patched = PatchedVersion(result);
        File.ReadAllBytes(patched.FinalTargetPath ?? patched.TargetPath!).Should().Equal(Translated);
        File.Exists(Path.Combine(_src, "Game (Japan).sfc")).Should().BeFalse();

        (await _journal.UndoAsync(result.JournalPath!)).Issues.Should().BeEmpty();
        File.ReadAllBytes(Path.Combine(_src, "Game (Japan).sfc")).Should().Equal(Japan);
        DestinationFiles().Should().BeEmpty();
    }

    [Fact]
    public async Task Zip_ShouldWriteThePatchedVersionInAnArchiveOfItsOwn()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes($"patches/Game (Japan) (T-En) [{Crc(Japan):x8}].vcdiff", Xdelta(Japan));

        var result = await SortAsync(dat, TransferMode.Zip);

        var patched = PatchedVersion(result);
        patched.Status.Should().Be(FileStatus.Valid);
        using (var zip = ZipFile.OpenRead(patched.FinalTargetPath ?? patched.TargetPath!))
        {
            using var stream = zip.Entries.Should().ContainSingle().Subject.Open();
            using var content = new MemoryStream();
            stream.CopyTo(content);
            content.ToArray().Should().Equal(Translated);
        }

        File.ReadAllText(result.JournalPath!).Should().Contain("\"kind\":\"ZipArchive\"").And.Contain("\"patch\":");
        (await _journal.UndoAsync(result.JournalPath!)).Issues.Should().BeEmpty();
    }

    [Fact]
    public async Task APatchOfXdelta3_ShouldBeProposedForTheFileItWasMadeFrom_ThenWrittenOnceChosen()
    {
        var source = XdeltaFixtures.Source();
        var other = Data(5, source.Length);
        var dat = WriteDat(("Game (Japan)", source), ("Game (USA)", other));
        File.Copy(XdeltaFixtures.PathOf(XdeltaFixtures.Lzma), Path.Combine(_patches, "Traduction.xdelta"));

        var simulated = await SimulateAsync(dat);

        var suggestions = Unapplied(simulated).Suggestions;
        suggestions.Select(s => s.Origin.DisplayName).Should().Equal("Game (Japan).sfc", "Game (USA).sfc");
        suggestions.Select(s => s.Reason!.Key).Should().Equal(
            ["patches.why_size_exact", "patches.why_size_exact"], "the patch names Game (Japan).bin, a name no ROM has here");

        await ChooseAsync(XdeltaFixtures.Read(XdeltaFixtures.Lzma), PatchLink.ToOrigin("Traduction.xdelta", Crc(source), "Game (Japan).sfc"));
        var result = await SortAsync(dat);

        var patched = PatchedVersion(result);
        patched.Status.Should().Be(FileStatus.Valid);
        File.ReadAllBytes(patched.FinalTargetPath ?? patched.TargetPath!).Should().Equal(XdeltaFixtures.Target());
    }

    [Fact]
    public async Task TheWrongRom_ShouldBeRefusedByTheChecksumOfAWindowWithNothingWritten()
    {
        var dat = WriteJapanAndUsa();
        var patch = Xdelta(Japan);
        _temp.WriteBytes("patches/Translation.xdelta", patch);
        await ChooseAsync(patch, PatchLink.ToOrigin("Translation.xdelta", Crc(Usa), "Game (USA).sfc"));

        var result = await SortAsync(dat);

        var patched = PatchedVersion(result);
        patched.Status.Should().Be(FileStatus.Error);
        patched.StatusReason!.Key.Should().Be("reason.patch_failed");
        patched.StatusReason.Args["error"].Should().BeOfType<LocalizedMessage>().Which.Key.Should().Be("patch.error_window_checksum");
        DestinationFiles().Should().OnlyContain(f => f.StartsWith("Game (", StringComparison.Ordinal) && !f.Contains("T-En", StringComparison.Ordinal));
        Directory.EnumerateFiles(_temp.Path, "*" + DestinationGuard.ReplacementExtension, SearchOption.AllDirectories)
            .Should().BeEmpty("no temporary file is left behind");
    }
}
