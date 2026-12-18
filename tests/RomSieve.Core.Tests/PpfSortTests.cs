using System.IO.Compression;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using static RomSieve.Core.Tests.Fixtures.PatchTestEncoder;

namespace RomSieve.Core.Tests;

/// <summary>
/// PPF patches in sorts: one that holds an extract of its ROM (its validation block) applied to the only ROM that has it,
/// on the disk or in an archive, with or without a copier header; proposed the ROMs that have it when they are several,
/// unless the user, its name or its readme tells which; never applied to a ROM without it. One without extract matched
/// like an IPS, with the ROMs its description designates proposed. And the patched versions written by real sorts.
/// </summary>
public sealed class PpfSortTests : IDisposable
{
    private readonly CoreTestServices _services = new();
    private readonly TempDirectoryFixture _temp = new();
    private readonly CrcCacheService _crcCache;
    private readonly OperationJournalService _journal;
    private readonly SortProcessorService _processor;
    private readonly string _src;
    private readonly string _dst;
    private readonly string _patches;

    private static readonly byte[] Japan = Data(1, 0xA000);
    private static readonly byte[] Usa = Data(2, 0xA400);

    /// <summary>Another revision of the Japanese release: same volume descriptor, some of its data changed.</summary>
    private static readonly byte[] JapanRev1 = Change(Japan, 100);

    private static readonly byte[] Translated = Change(Japan, 2000);

    public PpfSortTests()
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

    private static byte[] Change(byte[] source, int offset)
    {
        var changed = (byte[])source.Clone();
        for (var i = 0; i < 20; i++)
        {
            changed[offset + i] ^= 0x5A;
        }

        return changed;
    }

    /// <summary>A PPF 3.0 of the translation of the Japanese release, with its validation block unless asked otherwise.</summary>
    private static byte[] Ppf(bool block = true, string description = "", bool undo = false) =>
        Ppf3(PpfDiff(Japan, Translated), block ? PpfBlock(Japan) : null, description, undo: undo);

    private string WriteDat(params (string Game, byte[] Data)[] roms)
    {
        foreach (var (game, data) in roms)
        {
            _temp.WriteBytes($"src/{game}.sfc", data);
        }

        return WriteDatOnly(roms);
    }

    private string WriteDatOnly(params (string Game, byte[] Data)[] roms)
    {
        var games = string.Concat(roms.Select(r =>
            $"""<game name="{r.Game}"><description>{r.Game}</description><rom name="{r.Game}.sfc" size="{r.Data.Length}" crc="{Crc(r.Data):x8}"/></game>"""));
        return _temp.WriteText(
            "dat/snes.dat",
            $"""<?xml version="1.0"?><datafile><header><name>Nintendo - Super Nintendo Entertainment System</name><homepage>No-Intro</homepage></header>{games}</datafile>""");
    }

    private string WriteJapanAndUsa() => WriteDat(("Game (Japan)", Japan), ("Game (USA)", Usa));

    private string WriteTwoRevisions() => WriteDat(("Game (Japan)", Japan), ("Game (Japan) (Rev 1)", JapanRev1), ("Game (USA)", Usa));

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

    private static UnappliedPatch Unapplied(SortExecutionResult result)
    {
        result.Items.Should().NotContain(it => it.Patch != null);
        return result.UnappliedPatches.Should().ContainSingle().Subject;
    }

    private List<string> DestinationFiles() =>
        Directory.EnumerateFiles(_dst, "*", SearchOption.AllDirectories)
            .Where(f => !DestinationGuard.IsGuardPath(f))
            .Select(f => Path.GetRelativePath(_dst, f))
            .Order(StringComparer.Ordinal)
            .ToList();

    // =========================================================================
    // The extract of its ROM
    // =========================================================================

    [Fact]
    public async Task TheOnlyRomWithItsExtract_ShouldBeItsOrigin_WhateverItsName()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes($"patches/Some hack [{Crc(Usa):x8}].ppf", Ppf(description: "A translation"));

        var result = await SimulateAsync(dat);

        var version = PatchedVersion(result).Patch!;
        version.Format.Should().Be(PatchFormat.Ppf);
        version.Origin.DisplayName.Should().Be("Game (Japan).sfc", "the patch would refuse the ROM its name gives");
        version.CrcSource.Should().Be(PatchCrcSource.Content);
        version.CanBeGivenARom.Should().BeFalse("it designates its ROM itself");
        version.Header.Description.Should().Be("A translation");
        result.UnappliedPatches.Should().BeEmpty();
    }

    [Fact]
    public async Task APpf2_ShouldBeAppliedToTheRomOfItsExtractAndSize()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes("patches/hack.ppf", Ppf2((uint)Japan.Length, PpfBlock(Japan), PpfDiff(Japan, Translated)));

        var result = await SimulateAsync(dat);

        PatchedVersion(result).Patch!.Origin.DisplayName.Should().Be("Game (Japan).sfc");
    }

    [Fact]
    public async Task APpf2_OfAFileOfAnotherSize_ShouldSayIt()
    {
        // Made from an image of the whole disc, whose track 1 alone is in the source
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes("patches/hack.ppf", Ppf2((uint)Japan.Length + 2352, PpfBlock(Japan), PpfDiff(Japan, Translated)));

        var result = await SimulateAsync(dat);

        var unapplied = Unapplied(result);
        unapplied.Reason.Key.Should().Be("reason.patch_source_size_mismatch");
        unapplied.Reason.Args["size"].Should().Be((long)Japan.Length + 2352);
        unapplied.CanBeGivenARom.Should().BeFalse("no ROM has both its extract and its size");
    }

    [Fact]
    public async Task ARomInAnArchive_ShouldBeRecognizedByTheExtract()
    {
        var dat = WriteDatOnly(("Game (Japan)", Japan));
        using (var archive = ZipFile.Open(Path.Combine(_src, "Game (Japan).zip"), ZipArchiveMode.Create))
        {
            using var stream = archive.CreateEntry("Game (Japan).sfc").Open();
            stream.Write(Japan);
        }

        _temp.WriteBytes("patches/hack.PPF", Ppf());

        var result = await SortAsync(dat);

        var patched = PatchedVersion(result);
        patched.Patch!.Origin.ArchiveMember.Should().Be("Game (Japan).sfc");
        File.ReadAllBytes(patched.FinalTargetPath ?? patched.TargetPath!).Should().Equal(Translated);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARomWithACopierHeader_ShouldBeRecognizedInTheFormThePatchWasMadeFor(bool patchForTheWholeFile)
    {
        byte[] withHeader = [.. new byte[512], .. Japan];
        var dat = WriteDatOnly(("Game (Japan)", Japan));
        _temp.WriteBytes("src/Game (Japan).sfc", withHeader);
        var source = patchForTheWholeFile ? withHeader : Japan;
        _temp.WriteBytes("patches/hack.ppf", Ppf3(PpfDiff(source, Change(source, 2000)), PpfBlock(source)));

        var result = await SortAsync(dat);

        var patched = PatchedVersion(result);
        patched.Patch!.SourceOffset.Should().Be(patchForTheWholeFile ? 0 : 512);
        patched.Patch.CrcSource.Should().Be(PatchCrcSource.Content);
        File.ReadAllBytes(patched.FinalTargetPath ?? patched.TargetPath!).Should().Equal(Change(source, 2000));
    }

    [Fact]
    public async Task NoRomWithItsExtract_ShouldLeaveItUnapplied_WithNoRomToChoose()
    {
        var dat = WriteDat(("Game (USA)", Usa));
        var patch = Ppf(description: "Game translation");
        _temp.WriteBytes("patches/Game (USA) (T-En).ppf", patch);

        var result = await SimulateAsync(dat);

        var unapplied = Unapplied(result);
        unapplied.Reason.Key.Should().Be("reason.patch_content_not_found");
        unapplied.Reason.Args["offset"].Should().Be(0x9320L);
        unapplied.Suggestions.Should().BeEmpty("the patch would refuse the ROM its name designates");
        unapplied.CanBeGivenARom.Should().BeFalse();
        unapplied.Key.Should().Be(PatchKey.Of(patch), "it may still be set aside");
        unapplied.Description.Should().Be("Game translation");
    }

    [Fact]
    public async Task SeveralRomsWithItsExtract_ShouldBeProposed_ThoseItsNameDesignatesFirst()
    {
        var dat = WriteTwoRevisions();
        _temp.WriteBytes("patches/Game (Japan) (Rev 1) hack.ppf", Ppf());

        var result = await SimulateAsync(dat);

        var unapplied = Unapplied(result);
        unapplied.Reason.Key.Should().Be("reason.patch_content_ambiguous");
        unapplied.CanBeGivenARom.Should().BeTrue("only the user can tell which");
        unapplied.Suggestions.Select(s => s.Origin.DisplayName).Should().Equal("Game (Japan) (Rev 1).sfc", "Game (Japan).sfc");
        unapplied.Suggestions.Should().OnlyContain(s => s.Reason!.Key == "patches.why_content");
    }

    [Fact]
    public async Task SeveralRomsWithItsExtract_ShouldBeToldApartByTheCrcOfItsName()
    {
        var dat = WriteTwoRevisions();
        _temp.WriteBytes($"patches/hack [{Crc(JapanRev1):x8}].ppf", Ppf());

        var result = await SimulateAsync(dat);

        var version = PatchedVersion(result).Patch!;
        version.Origin.DisplayName.Should().Be("Game (Japan) (Rev 1).sfc");
        version.CrcSource.Should().Be(PatchCrcSource.FileName);
        version.CanBeGivenARom.Should().BeTrue("another ROM has its extract too");
    }

    [Fact]
    public async Task SeveralRomsWithItsExtract_ShouldBeToldApartByItsReadme()
    {
        var dat = WriteTwoRevisions();
        _temp.WriteBytes("patches/hack/hack.ppf", Ppf());
        _temp.WriteText("patches/hack/readme.txt", $"CRC32: {Crc(Japan):X8}");

        var result = await SimulateAsync(dat);

        var version = PatchedVersion(result).Patch!;
        version.Origin.DisplayName.Should().Be("Game (Japan).sfc");
        version.CrcSource.Should().Be(PatchCrcSource.Notes);
        version.Note!.DisplayName.Should().Be("readme.txt");
    }

    [Fact]
    public async Task TheRomTheUserChoseAmongThoseWithItsExtract_ShouldBeItsOrigin()
    {
        var dat = WriteTwoRevisions();
        var patch = Ppf();
        _temp.WriteBytes("patches/hack.ppf", patch);
        await ChooseAsync(patch, PatchLink.ToOrigin("hack.ppf", Crc(JapanRev1), "Game (Japan) (Rev 1).sfc"));

        var result = await SimulateAsync(dat);

        var version = PatchedVersion(result).Patch!;
        version.Origin.DisplayName.Should().Be("Game (Japan) (Rev 1).sfc");
        version.CrcSource.Should().Be(PatchCrcSource.Link);
        version.CanBeGivenARom.Should().BeTrue();
    }

    [Fact]
    public async Task ARomTheUserChoseWithoutItsExtract_ShouldBeRefusedInTheSimulation_WithThoseThatHaveIt()
    {
        var dat = WriteTwoRevisions();
        var patch = Ppf();
        _temp.WriteBytes("patches/hack.ppf", patch);
        await ChooseAsync(patch, PatchLink.ToOrigin("hack.ppf", Crc(Usa), "Game (USA).sfc"));

        var result = await SimulateAsync(dat);

        var unapplied = Unapplied(result);
        unapplied.Reason.Key.Should().Be("reason.patch_content_differs");
        unapplied.Reason.Args["origin"].Should().Be("Game (USA).sfc");
        unapplied.Suggestions.Should().HaveCount(2);
        unapplied.CanBeGivenARom.Should().BeTrue();
    }

    [Fact]
    public async Task APaddingExtract_ShouldDesignateNoRom()
    {
        var padded = (byte[])Usa.Clone();
        Array.Clear(padded, PpfBlockOffset, PpfBlockSize);
        var dat = WriteDat(("Other (USA)", padded));
        _temp.WriteBytes("patches/hack.ppf", Ppf3([new(0, Ascii("x"))], new byte[PpfBlockSize]));

        var result = await SimulateAsync(dat);

        var unapplied = Unapplied(result);
        unapplied.Reason.Key.Should().Be("reason.patch_no_crc", "zeros are found in any file");
        unapplied.CanBeGivenARom.Should().BeTrue();
        unapplied.Suggestions.Should().BeEmpty();
    }

    [Fact]
    public async Task ATrackOfAGameInSeveralFiles_ShouldBeRecognizedByTheExtract()
    {
        _temp.WriteBytes("src/Disc (Japan).bin", Japan);
        var cue = Ascii("FILE \"Disc (Japan).bin\" BINARY\r\n  TRACK 01 MODE2/2352\r\n    INDEX 01 00:00:00\r\n");
        _temp.WriteBytes("src/Disc (Japan).cue", cue);
        var dat = _temp.WriteText(
            "dat/psx.dat",
            $"""<?xml version="1.0"?><datafile><header><name>Sony - PlayStation</name><homepage>redump.org</homepage></header><game name="Disc (Japan)"><description>Disc (Japan)</description><rom name="Disc (Japan).cue" size="{cue.Length}" crc="{Crc(cue):x8}"/><rom name="Disc (Japan).bin" size="{Japan.Length}" crc="{Crc(Japan):x8}"/></game></datafile>""");
        _temp.WriteBytes("patches/hack.ppf", Ppf());

        var result = await SimulateAsync(dat);

        result.UnappliedPatches.Should().BeEmpty();
        var track = result.Items.Single(it => it.IsPatchedVersion).RelatedItems.Should().ContainSingle().Subject;
        track.Patch!.Origin.DisplayName.Should().Be("Disc (Japan).bin");
        track.TargetFilename.Should().Be("Disc (Japan) [hack].bin");
    }

    // =========================================================================
    // Without extract
    // =========================================================================

    [Fact]
    public async Task APpfWithoutExtract_ShouldFollowTheRulesOfAnIps()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes($"patches/hack [{Crc(Japan):x8}].ppf", Ppf(block: false));
        _temp.WriteBytes("patches/no clue.ppf", Ppf1(PpfDiff(Japan, Translated)));

        var result = await SimulateAsync(dat);

        PatchedVersion(result).Patch!.CrcSource.Should().Be(PatchCrcSource.FileName);
        var unapplied = result.UnappliedPatches.Should().ContainSingle().Subject;
        unapplied.Reason.Key.Should().Be("reason.patch_no_crc");
        unapplied.CanBeGivenARom.Should().BeTrue();
        unapplied.Suggestions.Should().BeEmpty();
    }

    [Fact]
    public async Task TheRomsItsDescriptionStartsWith_ShouldBeProposed()
    {
        var dat = WriteDat(("Some Game (Japan)", Japan), ("Other Game (USA)", Usa));
        _temp.WriteBytes("patches/v3_full.ppf", Ppf(block: false, description: "Some Game modern controls v3"));

        var result = await SimulateAsync(dat);

        var suggestion = Unapplied(result).Suggestions.Should().ContainSingle().Subject;
        suggestion.Origin.DisplayName.Should().Be("Some Game (Japan).sfc");
        suggestion.Reason!.Key.Should().Be("patches.why_title");
        ((LocalizedMessage)suggestion.Reason.Args["source"]!).Key.Should().Be("patches.why_source_description");
    }

    [Fact]
    public async Task APatchSetAside_ShouldKeepItsDescription()
    {
        var dat = WriteJapanAndUsa();
        var patch = Ppf(description: "Game hack");
        _temp.WriteBytes("patches/hack.ppf", patch);
        await ChooseAsync(patch, PatchLink.Ignore("hack.ppf"));

        var result = await SimulateAsync(dat);

        var ignored = result.IgnoredPatches.Should().ContainSingle().Subject;
        ignored.Format.Should().Be(PatchFormat.Ppf);
        ignored.Description.Should().Be("Game hack");
        ignored.CanBeGivenARom.Should().BeFalse();
    }

    // =========================================================================
    // Real sorts
    // =========================================================================

    [Theory]
    [InlineData(TransferMode.Copy)]
    [InlineData(TransferMode.Move)]
    public async Task ASort_ShouldWriteThePatchedVersion_AndItsUndoShouldRemoveIt(TransferMode mode)
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes("patches/Game (Japan) (T-En).ppf", Ppf(undo: true));

        var result = await SortAsync(dat, mode);

        var patched = PatchedVersion(result);
        patched.Status.Should().Be(FileStatus.Valid);
        patched.TargetFilename.Should().Be("Game (Japan) [T-En].sfc");
        patched.Crc32.Should().Be(Crc(Translated).ToString("x8"));
        File.ReadAllBytes(patched.FinalTargetPath ?? patched.TargetPath!).Should().Equal(Translated);

        (await _journal.UndoAsync(result.JournalPath!)).Issues.Should().BeEmpty();
        DestinationFiles().Should().BeEmpty();
        File.ReadAllBytes(Path.Combine(_src, "Game (Japan).sfc")).Should().Equal(Japan);
    }

    [Fact]
    public async Task Zip_ShouldWriteThePatchedVersionInAnArchiveOfItsOwn()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes("patches/hack.ppf", Ppf());

        var result = await SortAsync(dat, TransferMode.Zip);

        var patched = PatchedVersion(result);
        using var zip = ZipFile.OpenRead(patched.FinalTargetPath ?? patched.TargetPath!);
        using var stream = zip.Entries.Should().ContainSingle().Subject.Open();
        using var content = new MemoryStream();
        stream.CopyTo(content);
        content.ToArray().Should().Equal(Translated);
    }

    [Fact]
    public async Task TheWrongRevision_ShouldBeRefusedByTheUndoData_WithNothingWritten()
    {
        // The two revisions have the extract of the patch; only its undo data tells them apart, when it is written
        var dat = WriteTwoRevisions();
        var patch = Ppf3([new(100, Ascii("xyz"), Japan[100..103])], PpfBlock(Japan), undo: true);
        _temp.WriteBytes("patches/hack.ppf", patch);
        await ChooseAsync(patch, PatchLink.ToOrigin("hack.ppf", Crc(JapanRev1), "Game (Japan) (Rev 1).sfc"));

        var result = await SortAsync(dat);

        var patched = PatchedVersion(result);
        patched.Status.Should().Be(FileStatus.Error);
        patched.StatusReason!.Args["error"].Should().BeOfType<LocalizedMessage>().Which.Key.Should().Be("patch.error_undo_data");
        DestinationFiles().Should().NotContain(f => f.Contains("hack", StringComparison.Ordinal));
        Directory.EnumerateFiles(_temp.Path, "*" + DestinationGuard.ReplacementExtension, SearchOption.AllDirectories).Should().BeEmpty();
    }
}
