using RomSieve.Core.Models;
using RomSieve.Core.Services;
using RomSieve.Core.Tests.Fixtures;
using static RomSieve.Core.Tests.Fixtures.PatchTestEncoder;

namespace RomSieve.Core.Tests;

/// <summary>
/// The decoder of RomSieve on patches written by xdelta3 itself (<see cref="XdeltaFixtures"/>), and not only by the
/// encoder of the tests: LZMA over many windows, no secondary compression, a bare patch, the BLAKE3 armor of xdelta3 3.3
/// in the application header, DJW refused, read in a stream and in memory alike, and the wrong source refused.
/// </summary>
public sealed class XdeltaFixtureTests
{
    private static readonly byte[] Source = XdeltaFixtures.Source();
    private static readonly byte[] Target = XdeltaFixtures.Target();

    [Fact]
    public void TheFilesOfTheFixtures_ShouldBeThoseTheyWereMadeFrom()
    {
        // The CRC32 that generate.py prints: a change of the data on either side breaks every other test
        Crc(Source).Should().Be(0x0a1af860);
        Crc(Target).Should().Be(0x8fbe16f4);
    }

    [Theory]
    [InlineData(XdeltaFixtures.Lzma, XdeltaFixtures.SourceName)]
    [InlineData(XdeltaFixtures.Uncompressed, XdeltaFixtures.SourceName)]
    [InlineData(XdeltaFixtures.Bare, null)]
    public async Task APatchOfXdelta3_ShouldGiveItsTarget(string name, string? sourceName)
    {
        var path = XdeltaFixtures.PathOf(name);
        new PatchService().DetectFormat(name, File.ReadAllBytes(path).AsSpan(0, 8)).Should().Be(PatchFormat.Xdelta);

        await using (var stream = File.OpenRead(path))
        {
            var header = await new PatchService().ReadHeaderAsync(stream);
            header.Format.Should().Be(PatchFormat.Xdelta);
            header.TargetSize.Should().Be(Target.Length);
            header.MinSourceSize.Should().Be(Source.Length);
            header.SourceName.Should().Be(sourceName, "the armor of xdelta3 3.3, #<BLAKE3>, is left out of the name");
            header.DesignatesItsRom.Should().BeFalse();
        }

        await using (var patch = File.OpenRead(path))
        {
            using var target = new MemoryStream();
            var result = await new PatchService().ApplyAsync(patch, new MemoryStream(Source), 0, Source.Length, target);
            target.ToArray().Should().Equal(Target);
            result.Crc32.Should().Be(Crc(Target));
            result.SourceCrc32.Should().Be(Crc(Source));
        }

        var (output, _) = await PatchRunner.ApplyAsync(XdeltaFixtures.Read(name), Source);
        output.Should().Equal(Target, "the patch read in memory gives the same result");
    }

    [Fact]
    public async Task ACompressionOfDjw_ShouldBeRefused()
    {
        var refusal = await PatchRunner.RefusalAsync(XdeltaFixtures.Read(XdeltaFixtures.Djw), Source);

        refusal!.Reason.Key.Should().Be("patch.error_compression");
        refusal.Reason.Args["compression"].Should().Be("DJW");
    }

    [Theory]
    [InlineData(XdeltaFixtures.Lzma)]
    [InlineData(XdeltaFixtures.Uncompressed)]
    public async Task AnotherSource_ShouldBeRefusedByTheAdler32OfAWindow(string name)
    {
        var other = (byte[])Source.Clone();
        other[155_000] ^= 0xFF; // a byte the patch copies (those at each 10,000 are replaced)

        var refusal = await PatchRunner.RefusalAsync(XdeltaFixtures.Read(name), other);

        refusal!.Reason.Key.Should().Be("patch.error_window_checksum");
    }

    [Theory]
    [InlineData(XdeltaFixtures.Lzma)]
    [InlineData(XdeltaFixtures.Uncompressed)]
    [InlineData(XdeltaFixtures.Bare)]
    public async Task APatchCutShort_ShouldBeRefused(string name)
    {
        var patch = XdeltaFixtures.Read(name);

        foreach (var length in new[] { 4, 30, patch.Length / 2, patch.Length - 1 })
        {
            (await PatchRunner.RefusalAsync(patch[..length], Source)).Should().NotBeNull($"cut at {length} bytes");
        }
    }
}
