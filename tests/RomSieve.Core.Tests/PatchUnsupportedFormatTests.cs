using System.IO.Compression;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using static RomSieve.Core.Tests.Fixtures.PatchTestEncoder;

namespace RomSieve.Core.Tests;

/// <summary>
/// The patches of a format RomSieve does not apply (xdelta, PPF, APS…): recognized by their signature then their
/// extension, listed by the patch folder (archives too), reported as patches not applied with the name of their format,
/// read for their key alone so that the user may set them aside, never counted among the patches of a folder by the
/// others, and never sorted as ROMs when the patch folder is the source.
/// </summary>
public sealed class PatchUnsupportedFormatTests : IDisposable
{
    private readonly CoreTestServices _services = new();
    private readonly TempDirectoryFixture _temp = new();
    private readonly string _src;
    private readonly string _dst;
    private readonly string _patches;

    private static readonly byte[] Japan = Data(1, 4096);
    private static readonly byte[] Usa = Data(2, 4096);

    /// <summary>The start of an xdelta 3 patch (VCDIFF signature, version 0), then bytes of no meaning.</summary>
    private static readonly byte[] Xdelta = [0xD6, 0xC3, 0xC4, 0x00, 0x00, .. Data(3, 300)];

    /// <summary>The start of a PPF 3.0 patch, then bytes of no meaning.</summary>
    private static readonly byte[] Ppf = [.. Ascii("PPF30"), 0x02, .. Data(4, 200)];

    public PatchUnsupportedFormatTests()
    {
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

    private static byte[] Translate(byte[] data)
    {
        var translated = data.Concat(Ascii("English")).ToArray();
        translated[10] ^= 0x55;
        return translated;
    }

    private string WriteJapanAndUsa()
    {
        _temp.WriteBytes("src/Game (Japan).sfc", Japan);
        _temp.WriteBytes("src/Game (USA).sfc", Usa);
        return _temp.WriteText(
            "dat/snes.dat",
            $"""
            <?xml version="1.0"?><datafile><header><name>Nintendo - Super Nintendo Entertainment System</name><homepage>No-Intro</homepage></header>
            <game name="Game (Japan)"><description>Game (Japan)</description><rom name="Game (Japan).sfc" size="{Japan.Length}" crc="{Crc(Japan):x8}"/></game>
            <game name="Game (USA)"><description>Game (USA)</description><rom name="Game (USA).sfc" size="{Usa.Length}" crc="{Crc(Usa):x8}"/></game></datafile>
            """);
    }

    private SortConfig Config(string dat) => new()
    {
        SourceDir = _src,
        DestinationDir = _dst,
        NamingConvention = NamingConvention.NoIntro,
        DatFile = dat,
        PatchDir = _patches
    };

    private sealed class LogCollector : IProgress<LogMessage>
    {
        public List<LogMessage> Messages { get; } = [];
        public void Report(LogMessage value) => Messages.Add(value);
    }

    private async Task<(SortExecutionResult Result, LogCollector Log)> SimulateAsync(SortConfig config)
    {
        var log = new LogCollector();
        var result = await _services.Processor.ExecuteAsync(config, isDryRun: true, logProgress: log);
        return (result, log);
    }

    private string WriteZip(string relativePath, params (string Member, byte[] Data)[] members)
    {
        var path = Path.GetFullPath(_temp.GetFilePath(relativePath));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (member, data) in members)
        {
            using var stream = zip.CreateEntry(member).Open();
            stream.Write(data);
        }

        return path;
    }

    // =========================================================================
    // Recognition
    // =========================================================================

    [Theory]
    [InlineData("Game (T-En).xdelta", "xdelta")]
    [InlineData("Game (T-En).xdelta3", "xdelta")]
    [InlineData("Game (T-En).xd3", "xdelta")]
    [InlineData("Game (T-En).vcdiff", "xdelta")]
    [InlineData("Game (T-En).delta", "xdelta")]
    [InlineData("GAME.PPF", "PPF")]
    [InlineData("Game (Hack).aps", "APS")]
    [InlineData("EarthBound (Hack).ebp", "EBP")]
    [InlineData("Game (T-En).rup", "RUP")]
    [InlineData("Game (T-En).bdf", "BSDiff")]
    [InlineData("Game (T-En).bsdiff", "BSDiff")]
    [InlineData("Paper Mario (Mod).pmsr", "PMSR")]
    [InlineData("Game (T-En).dps", "DPS")]
    public void AnExtensionOfAnUnsupportedFormat_ShouldNameItsFormat(string fileName, string format)
    {
        PatchService.IsPatchFileName(fileName).Should().BeTrue();
        PatchService.HasPatchExtension(fileName).Should().BeFalse("RomSieve does not apply it");
        PatchService.UnsupportedFormatOf(fileName, Data(9, 8)).Should().Be(format);
    }

    [Theory]
    [InlineData("Game.ips")]
    [InlineData("Game.IPS32")]
    [InlineData("Game.ups")]
    [InlineData("Game.bps")]
    public void TheExtensionOfAnAppliedFormat_ShouldStillBeAPatch(string fileName)
    {
        PatchService.IsPatchFileName(fileName).Should().BeTrue();
        PatchService.UnsupportedFormatOf(fileName, Ascii("PATCH")).Should().BeNull();
    }

    [Theory]
    [InlineData("readme.txt")]
    [InlineData("Game (Japan).bin")]
    [InlineData("Game (Japan).iso")]
    [InlineData("music.mod")]
    public void AnotherFile_ShouldBeNoPatch(string fileName)
    {
        PatchService.IsPatchFileName(fileName).Should().BeFalse();
        PatchService.UnsupportedFormatOf(fileName, Data(9, 8)).Should().BeNull();
    }

    [Theory]
    [InlineData(new byte[] { 0xD6, 0xC3, 0xC4, 0x00, 0x05 }, "xdelta")]
    [InlineData(new byte[] { (byte)'%', (byte)'X', (byte)'D', (byte)'Z', (byte)'0', (byte)'0', (byte)'4' }, "xdelta 1")]
    [InlineData(new byte[] { (byte)'P', (byte)'P', (byte)'F', (byte)'2', (byte)'0' }, "PPF")]
    [InlineData(new byte[] { (byte)'A', (byte)'P', (byte)'S', (byte)'1', (byte)'0' }, "APS")]
    [InlineData(new byte[] { (byte)'N', (byte)'I', (byte)'N', (byte)'J', (byte)'A', (byte)'2' }, "RUP")]
    [InlineData(new byte[] { (byte)'B', (byte)'S', (byte)'D', (byte)'I', (byte)'F', (byte)'F', (byte)'4', (byte)'0' }, "BSDiff")]
    [InlineData(new byte[] { (byte)'P', (byte)'M', (byte)'S', (byte)'R' }, "PMSR")]
    public void ASignature_ShouldNameTheFormat_WhateverTheExtension(byte[] start, string format)
    {
        PatchService.UnsupportedFormatOf("Game.ips", start).Should().Be(format);
        PatchService.UnsupportedFormatOf("Game.xdelta", start).Should().Be(format);
    }

    [Fact]
    public async Task TheKeyOfAPatchReadInAStream_ShouldBeTheKeyOfItsBytes()
    {
        foreach (var size in new[] { 0, 3, 8, 81920, 81921, 300_000 })
        {
            var bytes = Data(size + 1, size);
            var start = new byte[PatchService.UnsupportedSignatureLength];

            var (key, startLength) = await PatchKey.OfAsync(new MemoryStream(bytes), start);

            key.Should().Be(PatchKey.Of(bytes));
            startLength.Should().Be(Math.Min(size, start.Length));
            start.AsSpan(0, startLength).ToArray().Should().Equal(bytes.Take(startLength));
        }
    }

    // =========================================================================
    // In a run
    // =========================================================================

    [Fact]
    public async Task AnUnsupportedPatch_ShouldBeReportedWithItsFormat_OnTheDiskAndInAnArchive()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes("patches/Game (Japan) (T-En).xdelta", Xdelta);
        WriteZip("patches/Game (USA) (Hack).zip", ("Game (USA) (Hack).ppf", Ppf), ("readme.txt", Ascii("A hack")));

        var (result, log) = await SimulateAsync(Config(dat));

        result.Items.Should().NotContain(it => it.Patch != null);
        result.UnappliedPatches.Should().HaveCount(2);
        var xdelta = result.UnappliedPatches.Single(u => u.File.DisplayName == "Game (Japan) (T-En).xdelta");
        xdelta.Reason.Key.Should().Be("reason.patch_unsupported_format");
        xdelta.Reason.Args["format"].Should().Be("xdelta");
        xdelta.Key.Should().Be(PatchKey.Of(Xdelta), "the key lets the user set the patch aside");
        xdelta.Format.Should().BeNull("RomSieve reads no format of its own in it");
        xdelta.Suggestions.Should().BeEmpty();

        var ppf = result.UnappliedPatches.Single(u => u.File.ArchiveMember == "Game (USA) (Hack).ppf");
        ppf.Reason.Args["format"].Should().Be("PPF");
        ppf.Key.Should().Be(PatchKey.Of(Ppf));

        result.Stats.UnappliedPatches.Should().HaveCount(2);
        log.Messages.Where(m => m.Message.Key == "log.patch_not_applied").Should().HaveCount(2);
        log.Messages.Should().Contain(m => m.Message.Key == "log.patch_dir_scanned"
            && ((LocalizedMessage)m.Message.Args["count"]!).Args["count"]!.Equals(2));
    }

    [Fact]
    public async Task AnUnsupportedPatchOfAnyExtension_ShouldBeNamedByItsSignature()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes("patches/old.xdelta", [.. Ascii("%XDZ004%"), .. Data(5, 50)]);
        _temp.WriteBytes("patches/wrong extension.ips", Ppf);
        _temp.WriteBytes("patches/damaged.ips", Data(6, 50));

        var (result, _) = await SimulateAsync(Config(dat));

        string Reason(string name)
        {
            var unapplied = result.UnappliedPatches.Single(u => u.File.DisplayName == name);
            return unapplied.Reason.Key == "reason.patch_unsupported_format"
                ? (string)unapplied.Reason.Args["format"]!
                : unapplied.Reason.Key;
        }

        Reason("old.xdelta").Should().Be("xdelta 1");
        Reason("wrong extension.ips").Should().Be("PPF", "its signature tells its format");
        Reason("damaged.ips").Should().Be("reason.patch_unreadable");
    }

    [Fact]
    public async Task AnUnsupportedPatchTheUserSetAside_ShouldBeIgnored_AndNotReported()
    {
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes("patches/Game (Japan) (T-En).xdelta", Xdelta);
        (await _services.PatchLinks.UpdateAsync(
                [new(PatchKey.Of(Xdelta), PatchLink.Ignore("Game (Japan) (T-En).xdelta"))],
                (_, message) => throw new InvalidOperationException(message.Key)))
            .Should().BeTrue();

        var (result, log) = await SimulateAsync(Config(dat));

        result.UnappliedPatches.Should().BeEmpty();
        var ignored = result.IgnoredPatches.Should().ContainSingle().Subject;
        ignored.File.DisplayName.Should().Be("Game (Japan) (T-En).xdelta");
        ignored.Key.Should().Be(PatchKey.Of(Xdelta));
        ignored.Format.Should().BeNull();
        log.Messages.Should().Contain(m => m.Message.Key == "log.patch_ignored");
    }

    [Fact]
    public async Task AnUnsupportedPatchInTheFolderOfAnIps_ShouldNotTakeItsReadmeNorItsLabel()
    {
        // As before: the IPS alone in its folder takes the readme of the folder, and the name of the folder as its label
        var dat = WriteJapanAndUsa();
        _temp.WriteBytes("patches/Game Redux/patch.ips", IpsDiff(Usa, Translate(Usa)));
        _temp.WriteText("patches/Game Redux/readme.TXT", $"File/ROM CRC32: {Crc(Usa):X8}");
        _temp.WriteBytes("patches/Game Redux/patch for the CD release.xdelta", Xdelta);

        var (result, _) = await SimulateAsync(Config(dat));

        var patched = result.Items.Single(it => it.Patch is not null);
        patched.Patch!.Origin.DisplayName.Should().Be("Game (USA).sfc");
        patched.Patch.CrcSource.Should().Be(PatchCrcSource.Notes);
        patched.TargetFilename.Should().Be("Game (USA) [Redux].sfc");
        result.UnappliedPatches.Should().ContainSingle().Which.Reason.Key.Should().Be("reason.patch_unsupported_format");
    }

    [Fact]
    public async Task UnsupportedPatchesOfAPatchFolderThatIsTheSource_ShouldNeverBeSortedAsRoms()
    {
        // Before, an xdelta of a patch folder that is the source was a file of the collection: moved into _unmatched
        var dat = WriteJapanAndUsa();
        var xdelta = _temp.WriteBytes("src/Game (Japan) (T-En).xdelta", Xdelta);
        var ppf = _temp.WriteBytes("src/hacks/Game (USA) (Hack).PPF", Ppf);
        var config = Config(dat);
        config.PatchDir = _src;
        config.TransferMode = TransferMode.Move;
        config.IsolateUnmatched = true;

        var simulation = await _services.Processor.ExecuteAsync(config, isDryRun: true);
        simulation.Items.Select(it => it.DisplayName).Should().BeEquivalentTo("Game (Japan).sfc", "Game (USA).sfc");
        simulation.UnappliedPatches.Should().HaveCount(2);

        var sort = await _services.Processor.ExecuteAsync(config, isDryRun: false);

        sort.Stats.ErrorCount.Should().Be(0);
        File.Exists(xdelta).Should().BeTrue("a patch is never sorted as a ROM");
        File.Exists(ppf).Should().BeTrue();
        Directory.EnumerateFiles(_dst, "*", SearchOption.AllDirectories)
            .Where(path => !DestinationGuard.IsGuardPath(path))
            .Select(Path.GetFileName)
            .Should().BeEquivalentTo("Game (Japan).sfc", "Game (USA).sfc");
    }
}
