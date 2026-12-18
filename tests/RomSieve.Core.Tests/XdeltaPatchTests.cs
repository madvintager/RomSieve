using System.Buffers.Binary;
using System.IO.Hashing;
using System.Text;
using CsCheck;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using static RomSieve.Core.Tests.Fixtures.PatchTestEncoder;
using static RomSieve.Core.Tests.Fixtures.VcdiffTestEncoder;

namespace RomSieve.Core.Tests;

/// <summary>
/// xdelta patches (VCDIFF as xdelta3 writes it, <see cref="XdeltaPatch"/>), encoded by <c>VcdiffTestEncoder</c>: what
/// their header tells (size of the result, smallest source, name of the source), their instructions (ADD, RUN, COPY in
/// every mode of the address cache, overlapping, from the source and from the result), their windows (of the source, of
/// the result, without segment), the Adler-32 of each window, the sections compressed in LZMA across the windows, every
/// refusal, the reading in a stream (a patch beyond the limit of the formats read in memory), and properties (CsCheck):
/// a random patch gives back its result, a patch cut short or altered is refused with a <see cref="PatchException"/> only.
/// </summary>
public sealed class XdeltaPatchTests
{
    private static readonly PatchService Service = PatchRunner.Service;

    private static readonly byte[] Source = Data(1, 3000);

    private static byte[] Data(int seed, int size)
    {
        var data = new byte[size];
        new Random(seed).NextBytes(data);
        return data;
    }

    /// <summary>A window of the source that copies it whole, changing one byte in its middle.</summary>
    private static Window Changed(byte[] source) => new([
        new CopyOp(0, source.Length / 2),
        new AddOp([(byte)~source[source.Length / 2]]),
        new CopyOp((source.Length / 2) + 1, source.Length - (source.Length / 2) - 1)])
    {
        Segment = new Segment(0, source.Length)
    };

    private static async Task<byte[]> ApplyAsync(byte[] patch, byte[] source)
    {
        var (output, result) = await PatchRunner.ApplyAsync(patch, source);
        result.Size.Should().Be(output.Length);
        result.Crc32.Should().Be(Crc(output));
        result.SourceCrc32.Should().Be(Crc(source));
        return output;
    }

    private static async Task<string> RefusalKeyAsync(byte[] patch, byte[]? source = null) =>
        (await PatchRunner.RefusalAsync(patch, source ?? Source))?.Reason.Key ?? "applied";

    // =========================================================================
    // Format and header
    // =========================================================================

    [Theory]
    [InlineData("Game (T-En).xdelta")]
    [InlineData("Game.XDELTA3")]
    [InlineData("Game.xd3")]
    [InlineData("Game.vcdiff")]
    [InlineData("Game (Track 02).delta")]
    public void DetectFormat_ShouldReadTheSignatureOfAnXdelta(string name)
    {
        Service.DetectFormat(name, [0xD6, 0xC3, 0xC4, 0x00, 0x05]).Should().Be(PatchFormat.Xdelta);
        Service.DetectFormat(name, [0xD6, 0xC3, 0xC4, (byte)'S', 0x05]).Should().BeNull("another version of VCDIFF");
        PatchFormat.Xdelta.ToDisplayName().Should().Be("xdelta");
    }

    [Fact]
    public async Task TheHeader_ShouldGiveTheSizeOfTheResult_TheSmallestSource_AndTheNameOfTheSource()
    {
        var windows = new[]
        {
            new Window([new CopyOp(0, 1000)]) { Segment = new Segment(0, 1000) },
            new Window([new AddOp(Data(2, 10)), new CopyOp(10, 500)]) { Segment = new Segment(2000, 600) },
            new Window([new RunOp(7, 40)])
        };
        var patch = Encode(Source, windows, @"C:\Work\Game [T-En].bin//C:\Work\Game (Japan).bin/");

        var header = await Service.ReadHeaderAsync(new MemoryStream(patch));

        header.Format.Should().Be(PatchFormat.Xdelta);
        header.TargetSize.Should().Be(1000 + 510 + 40);
        header.MinSourceSize.Should().Be(2600, "the end of the furthest segment of the source");
        header.SourceName.Should().Be("Game (Japan).bin");
        header.DesignatesItsRom.Should().BeFalse();
        header.SourceCrc32.Should().BeNull();
        header.TargetSizeFor(5).Should().Be(1550, "the size of an xdelta's result does not depend on its source");
        Service.ReadHeader(patch).Should().Be(header, "read in memory or in a stream, the same");
    }

    [Fact]
    public void AnXdeltaThatReadsNoSource_ShouldNeedNone()
    {
        var header = Service.ReadHeader(Encode(Source, [new Window([new AddOp(Data(3, 20))])]));

        header.MinSourceSize.Should().BeNull();
        header.FitsSource(0).Should().BeTrue();
        header.SourceName.Should().BeNull();
    }

    [Theory]
    [InlineData("Eternal Eyes (Español).bin//Eternal Eyes (USA).bin/", "Eternal Eyes (USA).bin")]
    [InlineData(@"D:\Emulators\games\track03.bin//D:\Emulators\games\track03-OG.bin/", "track03-OG.bin")]
    [InlineData(@"builds\Game (ES).bin//..\japones\Game (Japan).bin/", "Game (Japan).bin")]
    [InlineData("/home/me/out.iso///home/me/Game (USA).iso/", "Game (USA).iso")]
    [InlineData("out.iso//in.iso.gz/G", "in.iso.gz")]
    [InlineData("Mod.bin#7ebbbcaa241ebc23a7f0d50b30609734c394a27e0a14d333c1d502bbbce72ae6//Mega Man X4 (U).bin#8614582fc336e7d33cfb3c78d896d5e8148c2dba086d8df81a037223544e77cc/", "Mega Man X4 (U).bin")]
    [InlineData("out.bin//Track #1.bin/", "Track #1.bin")]
    [InlineData("Created with Delta Patcher.", null)]
    [InlineData("^*KiBVbmxvY2sgU2Vj/cmV0IHBh/c3NhZ2Ug/aW4=", null)]
    [InlineData("out.bin/in.bin", null)]
    [InlineData("out.bin///", null)]
    public void TheApplicationHeader_ShouldGiveTheNameOfTheSource_FileNameAlone(string application, string? expected)
    {
        XdeltaPatch.SourceNameOf(Encoding.UTF8.GetBytes(application)).Should().Be(expected);
    }

    [Fact]
    public void AnApplicationHeaderNotInUtf8_ShouldBeReadAsLatin1()
    {
        byte[] application = [.. "Game (Espa"u8, 0xF1, .. "ol).bin//Game (Espa"u8, 0xF1, .. "a).bin/"u8];

        XdeltaPatch.SourceNameOf(application).Should().Be("Game (España).bin");
    }

    // =========================================================================
    // Instructions and windows
    // =========================================================================

    [Fact]
    public async Task AddRunAndCopies_ShouldGiveTheResult()
    {
        var windows = new[]
        {
            new Window([
                new AddOp(Data(4, 30)),
                new RunOp(0xAA, 100),
                new CopyOp(500, 300),
                new CopyOp(3000 + 10, 50),
                new CopyOp(3000 + 128, 400),
                new AddOp([1, 2]),
                new CopyOp(2990, 25)])
            {
                Segment = new Segment(0, 3000)
            }
        };

        var output = await ApplyAsync(Encode(Source, windows), Source);

        output.Should().Equal(Expected(Source, windows));
        output.Skip(130).Take(300).Should().Equal(Source.Skip(500).Take(300));
        output[882..907].Should().Equal([.. Source[2990..3000], .. output[0..15]], "a copy may run from the source into the result");
    }

    [Fact]
    public async Task ACopyThatOverlapsWhatItWrites_ShouldRepeatTheBytes()
    {
        var window = new Window([new AddOp([1, 2, 3]), new CopyOp(0, 20)]);

        var output = await ApplyAsync(Encode([], [window]), []);

        output.Should().Equal([1, 2, 3, 1, 2, 3, 1, 2, 3, 1, 2, 3, 1, 2, 3, 1, 2, 3, 1, 2, 3, 1, 2]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryModeOfTheAddressCache_ShouldGiveTheSameResult(bool combine)
    {
        // Each address asked in each mode: SELF, HERE, the 4 near addresses, the 3 same ones (after a first copy there)
        var ops = new List<Op>();
        var random = new Random(5);
        for (var i = 0; i < 300; i++)
        {
            ops.Add(new AddOp(Data(i, 1 + (i % 4))));
            ops.Add(new CopyOp(random.Next(0, 2900), 4 + (i % 3), i % 9));
            if (i % 5 == 0)
            {
                ops.Add(new CopyOp(256 * (i % 3), 4, 6 + (i % 3)));
            }
        }

        var windows = new[] { new Window(ops) { Segment = new Segment(0, 3000), Combine = combine } };

        var output = await ApplyAsync(Encode(Source, windows), Source);

        output.Should().Equal(Expected(Source, windows));
    }

    [Fact]
    public async Task WindowsOfTheSource_OfTheResult_AndWithoutSegment_ShouldFollowEachOther()
    {
        var windows = new[]
        {
            new Window([new CopyOp(100, 800), new AddOp(Data(6, 50))]) { Segment = new Segment(1000, 1000) },
            new Window([new CopyOp(0, 400), new RunOp(9, 10)]) { Segment = new Segment(200, 600, OfTarget: true) },
            new Window([new AddOp(Data(7, 70)), new CopyOp(0, 70)]),
            new Window([new CopyOp(0, 3000)]) { Segment = new Segment(0, 3000), Adler32 = false }
        };

        var output = await ApplyAsync(Encode(Source, windows), Source);

        output.Should().Equal(Expected(Source, windows));
        output.Length.Should().Be(850 + 410 + 140 + 3000);
    }

    [Fact]
    public async Task AWindowOfASegmentOfTheResultNotYetWritten_ShouldBeRefused()
    {
        var windows = new[]
        {
            new Window([new AddOp(Data(6, 50))]),
            new Window([new CopyOp(0, 10)]) { Segment = new Segment(40, 20, OfTarget: true) }
        };

        // The second window reads the result from 40 to 60, of which 50 bytes are written
        (await RefusalKeyAsync(Encode(Source, windows))).Should().Be("patch.error_out_of_bounds");
        (await RefusalKeyAsync(Encode(Source, [windows[0], windows[1] with { Segment = new Segment(30, 20, OfTarget: true) }])))
            .Should().Be("applied");
    }

    // =========================================================================
    // Checks
    // =========================================================================

    [Fact]
    public async Task AnotherSource_ShouldBeRefusedByTheAdler32_WithTheOffsetOfItsWindow()
    {
        var other = (byte[])Source.Clone();
        other[2500] ^= 1;
        var windows = new[]
        {
            new Window([new CopyOp(0, 1000)]) { Segment = new Segment(0, 1000) },
            new Window([new CopyOp(0, 2000)]) { Segment = new Segment(1000, 2000) }
        };
        var patch = Encode(Source, windows);

        var refusal = await PatchRunner.RefusalAsync(patch, other);

        refusal!.Reason.Key.Should().Be("patch.error_window_checksum");
        refusal.Reason.Args["offset"].Should().Be(1000L);
        refusal.Reason.Args.Should().ContainKeys("expected", "actual");
    }

    [Fact]
    public async Task AnotherSource_WithoutAdler32_ShouldGiveAnotherResult_ThatTheCrcOfTheSourceTells()
    {
        var other = (byte[])Source.Clone();
        other[10] ^= 1;
        var patch = Encode(Source, [Changed(Source) with { Adler32 = false }]);

        var (output, result) = await PatchRunner.ApplyAsync(patch, other);

        output.Should().NotEqual(Expected(Source, [Changed(Source)]));
        result.SourceCrc32.Should().Be(Crc(other), "the caller compares it with the ROM matched");
    }

    [Fact]
    public async Task ASourceShorterThanASegment_ShouldBeRefused()
    {
        var patch = Encode(Source, [Changed(Source)]);

        (await RefusalKeyAsync(patch, Source[..2999])).Should().Be("patch.error_out_of_bounds");
    }

    [Fact]
    public async Task ASourceAfterACopierHeader_ShouldBeReadFromItsOffset()
    {
        var withHeader = new byte[512].Concat(Source).ToArray();
        var patch = Encode(Source, [Changed(Source)]);

        var (output, result) = await PatchRunner.ApplyAsync(patch, withHeader, offset: 512);

        output.Should().Equal(Expected(Source, [Changed(Source)]));
        result.SourceCrc32.Should().Be(Crc(Source));
    }

    // =========================================================================
    // Refusals
    // =========================================================================

    /// <summary>A patch of one window written by hand: header, then the window with its sections.</summary>
    private static byte[] Raw(byte headerIndicator, byte[] headerRest, byte windowIndicator, byte[] segment, int targetLength, byte deltaIndicator, byte[] data, byte[] instructions, byte[] addresses, int? deltaLengthChange = null)
    {
        var delta = new List<byte>();
        delta.AddRange(VcdiffNumber((ulong)targetLength));
        delta.Add(deltaIndicator);
        delta.AddRange(VcdiffNumber((ulong)data.Length));
        delta.AddRange(VcdiffNumber((ulong)instructions.Length));
        delta.AddRange(VcdiffNumber((ulong)addresses.Length));
        delta.AddRange(data);
        delta.AddRange(instructions);
        delta.AddRange(addresses);
        return [0xD6, 0xC3, 0xC4, 0x00, headerIndicator, .. headerRest, windowIndicator, .. segment, .. VcdiffNumber((ulong)(delta.Count + (deltaLengthChange ?? 0))), .. delta];
    }

    /// <summary>ADD of 3 bytes (code 4), in a window of 3 bytes without segment.</summary>
    private static byte[] Add3(int? deltaLengthChange = null, byte[]? trailingData = null) =>
        Raw(0, [], 0, [], 3, 0, [1, 2, 3, .. trailingData ?? []], [4], [], deltaLengthChange);

    [Fact]
    public async Task AWindowWrittenByHand_ShouldApply()
    {
        (await ApplyAsync(Add3(), [])).Should().Equal([1, 2, 3]);
    }

    [Fact]
    public async Task APatchCutShort_ShouldBeRefusedAsTruncated()
    {
        var patch = Encode(Source, [Changed(Source)]);

        (await RefusalKeyAsync(patch[..^1])).Should().Be("patch.error_truncated");
        (await RefusalKeyAsync(patch[..3])).Should().Be("patch.error_truncated");
        (await RefusalKeyAsync(patch[..4])).Should().Be("patch.error_truncated");
    }

    [Fact]
    public async Task APatchWithoutWindow_ShouldGiveAnEmptyResult()
    {
        var output = await ApplyAsync([0xD6, 0xC3, 0xC4, 0x00, 0x00], Source);

        output.Should().BeEmpty();
    }

    [Theory]
    [InlineData(new byte[] { 0x08 })]
    [InlineData(new byte[] { 0x03, 0x00, 0x00 })]
    public async Task BytesAfterTheLastWindow_ShouldBeRefused(byte[] after)
    {
        (await RefusalKeyAsync([.. Add3(), .. after])).Should().Be("patch.error_malformed");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public async Task ALengthOfWindowThatDoesNotAddUp_ShouldBeRefused(int change)
    {
        (await RefusalKeyAsync(Add3(change), [])).Should().Be("patch.error_malformed");
    }

    [Fact]
    public async Task ADataSectionNotReadToItsEnd_ShouldBeRefused()
    {
        (await RefusalKeyAsync(Add3(trailingData: [9]))).Should().Be("patch.error_trailing_data");
    }

    [Fact]
    public async Task AWindowThatProducesLessThanItsLength_ShouldBeRefused()
    {
        (await RefusalKeyAsync(Raw(0, [], 0, [], 4, 0, [1, 2, 3], [4], []))).Should().Be("patch.error_incomplete");
    }

    [Fact]
    public async Task AnInstructionBeyondTheWindow_ShouldBeRefused()
    {
        (await RefusalKeyAsync(Raw(0, [], 0, [], 2, 0, [1, 2, 3], [4], []))).Should().Be("patch.error_out_of_bounds");
    }

    [Fact]
    public async Task ACopyOfWhatIsNotYetWritten_ShouldBeRefused()
    {
        // COPY of 4 bytes in mode SELF (code 20) at address 0, in a window without segment: nothing is written yet
        (await RefusalKeyAsync(Raw(0, [], 0, [], 4, 0, [], [20], [0]))).Should().Be("patch.error_out_of_bounds");

        // Mode HERE (code 36) going back further than the start
        (await RefusalKeyAsync(Raw(0, [], 0, [], 5, 0, [7], [2, 36], [2]))).Should().Be("patch.error_out_of_bounds");
    }

    [Fact]
    public async Task ADataSectionTooShortForItsInstructions_ShouldBeRefused()
    {
        (await RefusalKeyAsync(Raw(0, [], 0, [], 3, 0, [1, 2], [4], []))).Should().Be("patch.error_truncated");
        (await RefusalKeyAsync(Raw(0, [], 0, [], 3, 0, [], [0, 3], []))).Should().Be("patch.error_truncated", "a RUN needs its byte");
    }

    [Fact]
    public async Task AnAddressSectionTooShort_ShouldBeRefused()
    {
        (await RefusalKeyAsync(Raw(0, [], 0, [], 5, 0, [7], [2, 20], []))).Should().Be("patch.error_truncated");
    }

    [Fact]
    public async Task ANumberOfMoreThan64Bits_ShouldBeRefused()
    {
        byte[] huge = [.. Enumerable.Repeat((byte)0xFF, 10), 0x7F];
        var patch = (byte[])[0xD6, 0xC3, 0xC4, 0x00, 0x04, .. huge];

        (await RefusalKeyAsync(patch)).Should().Be("patch.error_number_overflow");
    }

    [Theory]
    [InlineData(0x08)]
    [InlineData(0x80)]
    public async Task AnUnknownIndicatorOfTheHeader_ShouldBeRefused(byte indicator)
    {
        (await RefusalKeyAsync([0xD6, 0xC3, 0xC4, 0x00, indicator])).Should().Be("patch.error_malformed");
    }

    [Fact]
    public async Task AWindowOfTheSourceAndOfTheResultAtOnce_ShouldBeRefused()
    {
        (await RefusalKeyAsync(Raw(0, [], 3, [1, 0], 3, 0, [1, 2, 3], [4], []))).Should().Be("patch.error_malformed");
    }

    [Fact]
    public async Task ACodeTableOfItsOwn_ShouldBeRefused()
    {
        (await RefusalKeyAsync(Encode(Source, [Changed(Source)], codeTable: true))).Should().Be("patch.error_code_table");
    }

    [Theory]
    [InlineData(1, "DJW")]
    [InlineData(16, "FGK")]
    [InlineData(7, "7")]
    public async Task ACompressionOtherThanLzma_ShouldBeRefusedWithItsName(byte compression, string name)
    {
        var patch = Encode(Source, [Changed(Source) with { Compressed = true }], compression: compression);

        var refusal = await PatchRunner.RefusalAsync(patch, Source);

        refusal!.Reason.Key.Should().Be("patch.error_compression");
        refusal.Reason.Args["compression"].Should().Be(name);
    }

    [Fact]
    public async Task ACompressorAnnouncedButNotUsed_ShouldNotMatter()
    {
        var patch = Encode(Source, [Changed(Source)], compression: 1);

        (await ApplyAsync(patch, Source)).Should().Equal(Expected(Source, [Changed(Source)]));
    }

    [Fact]
    public async Task ACompressedSectionWithoutCompressor_ShouldBeRefused()
    {
        (await RefusalKeyAsync(Raw(0, [], 0, [], 3, 1, [1, 2, 3], [4], []))).Should().Be("patch.error_malformed");
    }

    [Fact]
    public async Task AWindowLargerThanTheLimit_ShouldBeRefused()
    {
        (await RefusalKeyAsync(Raw(0, [], 0, [], XdeltaPatch.MaxWindowSize + 1, 0, [1], [0, .. VcdiffNumber((ulong)XdeltaPatch.MaxWindowSize + 1)], [])))
            .Should().Be("patch.error_window_too_large");
    }

    [Fact]
    public void AResultLargerThanTheLimit_ShouldBeRefusedByItsHeader()
    {
        // Windows of 256 MiB of one byte repeated: 65 of them pass 16 GiB, without anything decoded
        var window = Raw(0, [], 0, [], XdeltaPatch.MaxWindowSize, 0, [1], [0, .. VcdiffNumber(XdeltaPatch.MaxWindowSize)], [])[5..];
        var patch = new List<byte> { 0xD6, 0xC3, 0xC4, 0x00, 0x00 };
        for (var i = 0; i < 65; i++)
        {
            patch.AddRange(window);
        }

        var act = () => Service.ReadHeader([.. patch]);

        act.Should().Throw<PatchException>().Which.Reason.Key.Should().Be("patch.error_target_too_large");
        Service.ReadHeader([.. patch.Take(5 + (64 * window.Length))]).TargetSize.Should().Be(PatchService.MaxTargetSize);
    }

    // =========================================================================
    // LZMA
    // =========================================================================

    [Fact]
    public async Task SectionsCompressedInLzma_ShouldBeReadAsOneStreamByKind_AcrossTheWindows()
    {
        var windows = new[]
        {
            new Window([new AddOp(Data(8, 70_000)), new CopyOp(5, 900)]) { Segment = new Segment(0, 1000), Compressed = true },
            new Window([new RunOp(3, 50)]) { Compressed = false },
            new Window([new AddOp(Data(9, 10)), new CopyOp(0, 3000)]) { Segment = new Segment(0, 3000), Compressed = true },
            new Window([new CopyOp(0, 7), new AddOp([5])]) { Segment = new Segment(10, 10), Compressed = true }
        };
        var patch = Encode(Source, windows, compression: 2);

        var output = await ApplyAsync(patch, Source);

        output.Should().Equal(Expected(Source, windows));
    }

    [Fact]
    public async Task ADamagedLzmaSection_ShouldBeRefused()
    {
        var patch = Encode(Source, [Changed(Source) with { Compressed = true }], compression: 2);
        var magic = patch.AsSpan().IndexOf((byte[])[0xFD, 0x37, 0x7A, 0x58, 0x5A]);
        patch[magic + 1] ^= 0xFF;

        (await RefusalKeyAsync(patch)).Should().Be("patch.error_compressed_section");
    }

    [Fact]
    public async Task AnLzmaSectionShorterThanItAnnounces_ShouldBeRefused()
    {
        // The decompressed size of the data section, one more than its chunks hold
        var patch = Encode(Source, [new Window([new AddOp(Data(10, 100))]) { Compressed = true, Adler32 = false }], compression: 2);
        var size = patch.AsSpan().IndexOf((byte[])[0x64, 0xFD, 0x37, 0x7A]);
        patch[size] = 0x65;

        (await RefusalKeyAsync(patch, [])).Should().Be("patch.error_compressed_section");
    }

    // =========================================================================
    // Streams
    // =========================================================================

    [Fact]
    public async Task APatchReadInAStream_ShouldApplyAsInMemory_WhateverItsFormat()
    {
        var xdelta = Encode(Source, [Changed(Source)]);
        var ips = IpsDiff(Source, Expected(Source, [Changed(Source)]));
        foreach (var patch in new[] { xdelta, ips })
        {
            using var source = new MemoryStream(Source, writable: false);
            using var target = new MemoryStream();

            var result = await Service.ApplyAsync(new OneByteAtATimeStream(patch), source, 0, Source.Length, target);

            target.ToArray().Should().Equal(Expected(Source, [Changed(Source)]));
            result.SourceCrc32.Should().Be(Crc(Source));
            (await Service.ReadHeaderAsync(new OneByteAtATimeStream(patch))).Should().Be(Service.ReadHeader(patch));
        }
    }

    [Fact]
    public async Task TheReaderOfAPatch_ShouldRefuseOneLongerThanItsLimit()
    {
        var reader = new PatchStreamReader(new MemoryStream(new byte[100]), maxLength: 64);

        var act = async () => await reader.SkipAsync(100, CancellationToken.None);

        (await act.Should().ThrowAsync<PatchException>()).Which.Reason.Key.Should().Be("patch.error_patch_too_large");
    }

    [Fact]
    public async Task APatchReadInMemoryFromAStream_ShouldBeRefusedBeyondItsLimit()
    {
        // The formats read in memory (IPS, UPS, BPS) keep their limit when they come in a stream
        var reader = new PatchStreamReader(new MemoryStream(Ascii("PATCH and more")), PatchService.MaxStreamedPatchSize);
        await reader.PeekAsync(new byte[5], CancellationToken.None);

        var act = () => reader.ReadToEndAsync(10, CancellationToken.None);

        (await act.Should().ThrowAsync<PatchException>()).Which.Reason.Key.Should().Be("patch.error_patch_too_large");
        (await new PatchStreamReader(new MemoryStream(Ascii("PATCH")), 100).ReadToEndAsync(10, CancellationToken.None))
            .Should().Equal(Ascii("PATCH"));
    }

    [Fact]
    public async Task TheKeyOfAPatchReadThrough_ShouldBeTheKeyOfItsBytes()
    {
        var patch = Data(11, 200_000);
        using var keyed = new KeyingStream(new OneByteAtATimeStream(patch, chunk: 777), 8);

        await keyed.ReadExactlyAsync(new byte[1000]);
        await keyed.DrainAsync(CancellationToken.None);

        keyed.Key.Should().Be(PatchKey.Of(patch));
        keyed.Start.ToArray().Should().Equal(patch[..8]);
    }

    [Fact]
    public async Task TheBlocksOfTheSource_ShouldGiveAnyRange_AcrossBlocksAndAfterEvictions()
    {
        var source = Data(12, (3 * 1024 * 1024) + 12345);
        var blocks = new SourceBlocks(new MemoryStream(source, writable: false), 100, source.Length - 100);
        var random = new Random(13);
        for (var i = 0; i < 200; i++)
        {
            var position = random.NextInt64(0, source.Length - 100);
            var count = (int)Math.Min(random.Next(1, 2 * 1024 * 1024), source.Length - 100 - position);
            var copy = new byte[count];

            await blocks.CopyAsync(position, copy, 0, count, CancellationToken.None);

            copy.AsSpan().SequenceEqual(source.AsSpan((int)(100 + position), count)).Should().BeTrue();
        }
    }

    /// <summary>
    /// An xdelta of more than 256 MiB, the limit of the formats read in memory, generated as it is read: 40 windows of
    /// 8 MiB added. Read in a stream, its header is read and it applies.
    /// </summary>
    [Fact]
    public async Task AnXdeltaLargerThanThePatchesReadInMemory_ShouldBeReadInAStream()
    {
        const int windowSize = 8 * 1024 * 1024;
        const int windows = 40;

        var header = await Service.ReadHeaderAsync(new GeneratedXdelta(windowSize, windows));
        header.TargetSize.Should().Be((long)windowSize * windows);

        using var target = new CountingStream();
        var result = await Service.ApplyAsync(new GeneratedXdelta(windowSize, windows), new MemoryStream(), 0, 0, target);

        result.Size.Should().Be((long)windowSize * windows);
        target.Length.Should().Be(result.Size);
    }

    // =========================================================================
    // Properties
    // =========================================================================

    /// <summary>Random windows over a random source: segments of the source and of the result, every instruction and mode.</summary>
    private static readonly Gen<(byte[] Source, Window[] Windows)> RandomPatch =
        Gen.Byte.Array[0, 400].Select(Gen.UInt.Array[1, 300], Gen.Bool, (source, choices, compressed) => (source, RandomWindows(source, choices, compressed)));

    private static Window[] RandomWindows(byte[] source, uint[] choices, bool compressed)
    {
        var next = 0;
        uint Take() => choices[next++ % choices.Length] * 2654435761u >> 3;
        var windows = new List<Window>();
        long written = 0;
        var count = 1 + (int)(Take() % 4);
        for (var w = 0; w < count; w++)
        {
            Segment? segment = (Take() % 3) switch
            {
                0 when source.Length > 0 => RandomSegment(source.Length, false),
                1 when written > 0 => RandomSegment(written, true),
                _ => null
            };

            Segment RandomSegment(long length, bool ofTarget)
            {
                var position = Take() % length;
                return new Segment(position, 1 + (Take() % (length - position)), ofTarget);
            }

            var ops = new List<Op>();
            long here = segment?.Length ?? 0;
            var length = (int)(Take() % 300);
            var produced = 0;
            while (produced < length)
            {
                var size = 1 + (int)(Take() % 40);
                Op op = (Take() % 3) switch
                {
                    0 when here > 0 => new CopyOp(Take() % here, size, (int)(Take() % 9)),
                    1 => new RunOp((byte)Take(), size),
                    _ => new AddOp([.. Enumerable.Range(0, size).Select(_ => (byte)Take())])
                };
                ops.Add(op);
                produced += size;
                here += size;
            }

            windows.Add(new Window(ops) { Segment = segment, Adler32 = Take() % 4 != 0, Combine = Take() % 2 == 0, Compressed = compressed });
            written += produced;
        }

        return [.. windows];
    }

    private static byte[] RunPatch(byte[] patch, byte[] source) =>
        PatchRunner.ApplyAsync(patch, source).GetAwaiter().GetResult().Output;

    [Fact]
    public void ARandomXdelta_ShouldGiveBackItsResult()
    {
        RandomPatch.Sample((source, windows) =>
        {
            var patch = Encode(source, windows, compression: windows.Any(w => w.Compressed) ? (byte)2 : null);
            var expected = Expected(source, windows);
            return RunPatch(patch, source).SequenceEqual(expected)
                && Service.ReadHeader(patch).TargetSize == expected.Length;
        }, iter: 300);
    }

    [Fact]
    public void AnXdeltaCutShort_ShouldApplyAsAShorterPatchOrBeRefusedCleanly()
    {
        RandomPatch.Sample((source, windows) =>
        {
            var patch = Encode(source, windows, compression: windows.Any(w => w.Compressed) ? (byte)2 : null);
            var expected = Expected(source, windows);
            for (var length = 0; length < patch.Length; length++)
            {
                // Cut between two windows, it is a shorter patch: its result starts the whole one
                byte[] output;
                try
                {
                    output = RunPatch(patch[..length], source);
                }
                catch (PatchException)
                {
                    continue;
                }

                if (!expected.AsSpan().StartsWith(output))
                {
                    return false;
                }
            }

            return true;
        }, iter: 40);
    }

    [Fact]
    public void AnAlteredXdelta_ShouldApplyOrBeRefusedCleanly()
    {
        RandomPatch.Select(Gen.Int[0, int.MaxValue], Gen.Byte).Sample((pair, where, value) =>
        {
            var (source, windows) = pair;
            var patch = Encode(source, windows, compression: windows.Any(w => w.Compressed) ? (byte)2 : null);
            patch[where % patch.Length] = value;
            try
            {
                RunPatch(patch, source);
            }
            catch (PatchException)
            {
            }

            return true;
        }, iter: 500);
    }

    [Fact]
    public void AnAlteredByteOfTheResult_ShouldBeCaughtByTheAdler32()
    {
        // Any single byte of a window changed changes its Adler-32
        Gen.Byte.Array[1, 2000].Select(Gen.Int[0, int.MaxValue], Gen.Byte[1, 255]).Sample((data, where, delta) =>
        {
            var altered = (byte[])data.Clone();
            altered[where % data.Length] += delta;
            return XdeltaPatch.Adler32(altered) != XdeltaPatch.Adler32(data)
                && XdeltaPatch.Adler32(data) == VcdiffAdler(data);
        }, iter: 300);
    }

    private static uint VcdiffAdler(byte[] data) => Adler32(data);

    // =========================================================================
    // Streams of the tests
    // =========================================================================

    /// <summary>A patch read a few bytes at a time, without seeking, as a member of an archive may give it.</summary>
    private sealed class OneByteAtATimeStream(byte[] data, int chunk = 1) : Stream
    {
        private int _position;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = Math.Min(Math.Min(count, chunk), data.Length - _position);
            Array.Copy(data, _position, buffer, offset, n);
            _position += n;
            return n;
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>
    /// An xdelta generated as it is read: its header, then windows without segment of one ADD each, of bytes that
    /// depend on their position, with their Adler-32.
    /// </summary>
    private sealed class GeneratedXdelta : Stream
    {
        private readonly int _windowSize;
        private readonly int _windows;
        private byte[] _current = [0xD6, 0xC3, 0xC4, 0x00, 0x00];
        private int _offset;
        private int _produced;

        public GeneratedXdelta(int windowSize, int windows)
        {
            _windowSize = windowSize;
            _windows = windows;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }

        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_offset == _current.Length)
            {
                if (_produced == _windows)
                {
                    return 0;
                }

                _current = NextWindow(_produced++);
                _offset = 0;
            }

            var n = Math.Min(count, _current.Length - _offset);
            Array.Copy(_current, _offset, buffer, offset, n);
            _offset += n;
            return n;
        }

        private byte[] NextWindow(int index)
        {
            var data = new byte[_windowSize];
            data.AsSpan().Fill((byte)index);
            data[index] = 0xFF;
            var delta = new List<byte>();
            delta.AddRange(VcdiffNumber((ulong)_windowSize));
            delta.Add(0);
            delta.AddRange(VcdiffNumber((ulong)_windowSize));
            byte[] instructions = [1, .. VcdiffNumber((ulong)_windowSize)];
            delta.AddRange(VcdiffNumber((ulong)instructions.Length));
            delta.AddRange(VcdiffNumber(0));
            var adler = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(adler, XdeltaPatch.Adler32(data));
            delta.AddRange(adler);
            var window = new List<byte>(_windowSize + 64) { 0x04 };
            window.AddRange(VcdiffNumber((ulong)(delta.Count + data.Length + instructions.Length)));
            window.AddRange(delta);
            window.AddRange(data);
            window.AddRange(instructions);
            return [.. window];
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>A target that keeps nothing: it counts what is written, and computes its CRC32.</summary>
    private sealed class CountingStream : Stream
    {
        private readonly Crc32 _crc = new();
        private long _length;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => true;
        public override long Length => _length;
        public override long Position { get => _length; set => throw new NotSupportedException(); }
        public uint Crc => _crc.GetCurrentHashAsUInt32();
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count)
        {
            _crc.Append(buffer.AsSpan(offset, count));
            _length += count;
        }
    }
}
