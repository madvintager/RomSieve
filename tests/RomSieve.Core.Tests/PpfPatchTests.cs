using CsCheck;
using RomSieve.Core.Models;
using RomSieve.Core.Services;
using static RomSieve.Core.Tests.Fixtures.PatchTestEncoder;

namespace RomSieve.Core.Tests;

/// <summary>
/// The decoder of the PPF patches, 1.0 to 3.0: what their header tells (description, size and validation block of the
/// source), their records in the order of the file, beyond the end of the source too, their optional undo data and
/// <c>FILE_ID.DIZ</c>, and the refusal of a source that is not theirs or of a patch cut short or hostile.
/// </summary>
public sealed class PpfPatchTests
{
    /// <summary>A source with a validation block: 1 KiB at 0x9320, as in a raw image of a disc.</summary>
    private static readonly byte[] Source = Data(1, 0xA000);

    private static readonly byte[] Small = Ascii("ABCDEFGHIJ");

    private static byte[] Data(int seed, int size)
    {
        var data = new byte[size];
        new Random(seed).NextBytes(data);
        return data;
    }

    private static byte[] Modified(byte[] source, params (int Offset, string Text)[] changes)
    {
        var target = (byte[])source.Clone();
        foreach (var (offset, text) in changes)
        {
            Ascii(text).CopyTo(target, offset);
        }

        return target;
    }

    private static async Task<string?> RefusalKeyAsync(byte[] patch, byte[] source) =>
        (await PatchRunner.RefusalAsync(patch, source))?.Reason.Key;

    // =========================================================================
    // The header
    // =========================================================================

    [Fact]
    public void Ppf1_ShouldTellItsDescriptionAndItsFurthestRecord()
    {
        var header = PatchRunner.Service.ReadHeader(Ppf1([new(100, Ascii("xyz")), new(5, Ascii("a"))], "Game (T-En) v1.0"));

        header.Format.Should().Be(PatchFormat.Ppf);
        header.Description.Should().Be("Game (T-En) v1.0");
        header.RecordsEnd.Should().Be(103);
        header.SourceSize.Should().BeNull();
        header.ValidationBlock.Should().BeNull();
        header.DesignatesItsRom.Should().BeFalse("it records nothing of its source");
        header.TargetSizeFor(50).Should().Be(103);
        header.TargetSizeFor(500).Should().Be(500);
    }

    [Fact]
    public void Ppf2_ShouldTellTheSizeAndTheBlockOfItsSource()
    {
        var header = PatchRunner.Service.ReadHeader(Ppf2((uint)Source.Length, PpfBlock(Source), []));

        header.SourceSize.Should().Be(Source.Length);
        header.ValidationBlock!.Offset.Should().Be(0x9320);
        header.ValidationBlock.Data.ToArray().Should().Equal(PpfBlock(Source));
        header.DesignatesItsRom.Should().BeTrue();
        header.HasChecksums.Should().BeFalse();
        header.FitsSource(Source.Length).Should().BeTrue();
        header.FitsSource(Source.Length + 1).Should().BeFalse();
    }

    [Fact]
    public void Ppf2_OfASourceTooSmallForItsBlock_ShouldTellItsSizeOnly()
    {
        // Its tool had nothing to read at 0x9320: the block holds nothing of the source
        var header = PatchRunner.Service.ReadHeader(Ppf2((uint)Small.Length, Data(3, 1024), [new(0, Ascii("x"))]));

        header.SourceSize.Should().Be(Small.Length);
        header.ValidationBlock.Should().BeNull();
    }

    [Fact]
    public void Ppf3_ShouldTellItsBlock_ReadElsewhereInAGiImage()
    {
        var bin = PatchRunner.Service.ReadHeader(Ppf3([], PpfBlock(Source)));
        var gi = PatchRunner.Service.ReadHeader(Ppf3([], PpfBlock(Source), imageType: 1));
        var none = PatchRunner.Service.ReadHeader(Ppf3([]));

        bin.ValidationBlock!.Offset.Should().Be(0x9320);
        bin.SourceSize.Should().BeNull("a PPF 3.0 does not record it");
        bin.FitsSource(0x9320 + 1023).Should().BeFalse("such a file has no block");
        bin.FitsSource(0x9320 + 1024).Should().BeTrue();
        gi.ValidationBlock!.Offset.Should().Be(0x80A0);
        none.ValidationBlock.Should().BeNull();
        none.DesignatesItsRom.Should().BeFalse();
    }

    [Fact]
    public void ABlockOfASingleRepeatedByte_ShouldDesignateNothing()
    {
        var header = PatchRunner.Service.ReadHeader(Ppf3([], Enumerable.Repeat((byte)0xFF, 1024).ToArray()));

        header.ValidationBlock.Should().NotBeNull();
        header.DesignatesItsRom.Should().BeFalse("padding is found in any file");
    }

    [Theory]
    [InlineData("Game\0\0\0", "Game")]
    [InlineData("  Game   by \t Someone ", "Game by Someone")]
    [InlineData("", null)]
    [InlineData("\0\0\0", null)]
    public void ADescription_ShouldBeReadWithoutItsPadding(string written, string? expected)
    {
        PatchRunner.Service.ReadHeader(Ppf3([], description: written)).Description.Should().Be(expected);
    }

    // =========================================================================
    // Application
    // =========================================================================

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task EachVersion_ShouldGiveTheResult(int version)
    {
        var expected = Modified(Source, (10, "Hello"), (0x9330, "block too"), (Source.Length - 3, "end"));
        var records = PpfDiff(Source, expected);
        var patch = version switch
        {
            1 => Ppf1(records),
            2 => Ppf2((uint)Source.Length, PpfBlock(Source), records),
            _ => Ppf3(records, PpfBlock(Source), undo: true)
        };

        var (output, result) = await PatchRunner.ApplyAsync(patch, Source);

        output.Should().Equal(expected);
        result.Should().Be(new PatchResult(expected.Length, Crc(expected), Crc(Source)));
    }

    [Fact]
    public async Task ARecordPastTheEndOfTheSource_ShouldGrowTheResult_FilledWithZeros()
    {
        var (output, _) = await PatchRunner.ApplyAsync(Ppf3([new((ulong)Small.Length + 2, Ascii("xy"))]), Small);

        output.Should().Equal([.. Small, 0, 0, .. Ascii("xy")]);
    }

    [Fact]
    public async Task Records_ShouldApplyInTheOrderOfTheFile()
    {
        var (output, _) = await PatchRunner.ApplyAsync(Ppf1([new(5, Ascii("xyz")), new(0, Ascii("12")), new(6, Ascii("!")), new(1, [])]), Small);

        output.Should().Equal(Ascii("12CDEx!zIJ"));
    }

    [Fact]
    public async Task AnEmptyRecordFarAway_ShouldNotGrowTheResult()
    {
        var (output, _) = await PatchRunner.ApplyAsync(Ppf3([new(1_000_000, [])]), Small);

        output.Should().Equal(Small);
    }

    [Fact]
    public async Task ASourceAfterACopierHeader_ShouldBeReadAndCheckedFromItsOffset()
    {
        var expected = Modified(Source, (10, "Hello"));
        var patch = Ppf3(PpfDiff(Source, expected), PpfBlock(Source), undo: true);

        var (output, result) = await PatchRunner.ApplyAsync(patch, [.. new byte[512], .. Source], offset: 512);

        output.Should().Equal(expected);
        result.SourceCrc32.Should().Be(Crc(Source));
    }

    [Fact]
    public async Task AFileIdThatQuotesItsOwnMarkers_ShouldBeIgnoredWhole()
    {
        // Seen on a real patch: the end of the records is the first marker met in place of a record, not the last one
        var fileId = PpfFileId("My patch @BEGIN_FILE_ID.DIZ by me @END_FILE_ID.DIZ");
        foreach (var patch in new[] { Ppf1([new(0, Ascii("x"))]), Ppf3([new(0, Ascii("x"))]) })
        {
            var (output, _) = await PatchRunner.ApplyAsync([.. patch, .. fileId], Small);

            output.Should().Equal([(byte)'x', .. Small[1..]]);
        }
    }

    [Fact]
    public async Task TheMarkerInsideTheDataOfARecord_ShouldBeWrittenLikeAnyData()
    {
        var marker = Ascii("@BEGIN_FILE_ID.DIZ");

        var (output, _) = await PatchRunner.ApplyAsync(Ppf3([new(0, marker), new(30, Ascii("z"))]), Small);

        output.Should().HaveCount(31).And.StartWith(marker).And.EndWith((byte)'z');
    }

    [Fact]
    public void AnyChange_ShouldBeAppliedByEachVersion()
    {
        Gen.Select(Gen.Byte.Array[0, 600], Gen.Byte.Array[0, 600], Gen.Int[1, 3], Gen.Bool)
            .Sample((source, end, version, undo) =>
            {
                // A target at least as long as its source: a PPF never shortens it
                byte[] target = [.. end, .. source.Skip(end.Length)];
                var records = PpfDiff(source, target);
                var patch = version switch
                {
                    1 => Ppf1(records),
                    2 => Ppf2((uint)source.Length, new byte[1024], records),
                    _ => Ppf3(records, undo: undo)
                };

                var (output, result) = PatchRunner.ApplyAsync(patch, source).GetAwaiter().GetResult();

                return output.AsSpan().SequenceEqual(target) && result.Crc32 == Crc(target) && result.SourceCrc32 == Crc(source);
            });
    }

    // =========================================================================
    // Refusals
    // =========================================================================

    [Fact]
    public async Task ASourceOfAnotherSize_ShouldBeRefusedByAPpf2()
    {
        var refusal = await PatchRunner.RefusalAsync(Ppf2((uint)Source.Length, PpfBlock(Source), []), [.. Source, 0]);

        refusal!.Reason.Key.Should().Be("patch.error_source_size");
    }

    [Fact]
    public async Task ASourceWithoutTheBlock_ShouldBeRefused()
    {
        var patch = Ppf3([new(0, Ascii("x"))], PpfBlock(Source));

        var refusal = await PatchRunner.RefusalAsync(patch, Data(2, Source.Length));

        refusal!.Reason.Key.Should().Be("patch.error_validation_block");
        refusal.Reason.Args["offset"].Should().Be(0x9320L);
        (await RefusalKeyAsync(patch, Small)).Should().Be("patch.error_validation_block", "it is too small to have one");
    }

    [Fact]
    public async Task ASourceWithoutTheBytesTheUndoDataRecords_ShouldBeRefusedBeforeAnythingIsWritten()
    {
        var patch = Ppf3([new(0, Ascii("x"), Ascii("A")), new(4, Ascii("yz"), Ascii("E?"))], undo: true);
        using var target = new MemoryStream();

        var act = () => PatchRunner.Service.ApplyAsync(patch, new MemoryStream(Small), 0, Small.Length, target);

        var reason = (await act.Should().ThrowAsync<PatchException>()).Which.Reason;
        reason.Key.Should().Be("patch.error_undo_data");
        reason.Args["offset"].Should().Be(4L);
        target.Length.Should().Be(0);
    }

    [Fact]
    public async Task UndoDataPastTheEndOfTheSource_ShouldNotBeCompared()
    {
        var patch = Ppf3([new((ulong)Small.Length - 1, Ascii("xyz"), Ascii("J??"))], undo: true);

        var (output, _) = await PatchRunner.ApplyAsync(patch, Small);

        output.Should().Equal([.. Small[..^1], .. Ascii("xyz")]);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void APatchCutAnywhere_ShouldBeRefusedAsTruncated_UnlessBetweenTwoRecords(int version)
    {
        List<PpfRecord> records = [new(1, Ascii("abc"), Ascii("ABC")), new(9, Ascii("de"), Ascii("DE"))];
        byte[] Patch(int count) => version switch
        {
            1 => Ppf1(records.Take(count)),
            2 => Ppf2(0x10000, PpfBlock(Source), records.Take(count)),
            _ => Ppf3(records.Take(count), PpfBlock(Source), undo: true)
        };
        var whole = Patch(2);
        int[] complete = [Patch(0).Length, Patch(1).Length, whole.Length];

        // Cut inside its signature, it is no patch at all
        for (var length = 5; length < whole.Length; length++)
        {
            var act = () => PatchRunner.Service.ReadHeader(whole.AsSpan(0, length));
            if (complete.Contains(length))
            {
                act.Should().NotThrow();
            }
            else
            {
                act.Should().Throw<PatchException>().Which.Reason.Key.Should().Be("patch.error_truncated", $"cut at {length}");
            }
        }
    }

    [Theory]
    [InlineData(ulong.MaxValue)]
    [InlineData(1UL << 63)]
    [InlineData(1UL << 40)]
    public void ARecordBeyondAnyDisc_ShouldBeRefusedWithoutAllocatingIt(ulong offset)
    {
        var act = () => PatchRunner.Service.ReadHeader(Ppf3([new(offset, Ascii("x"))]));

        act.Should().Throw<PatchException>().Which.Reason.Key.Should().Be("patch.error_target_too_large");
    }

    [Fact]
    public void AnyBytesAfterTheSignature_ShouldOnlyEverBeRefusedAsAPatch()
    {
        Gen.Select(Gen.Int[1, 3], Gen.Byte.Array[0, 3000]).Sample((version, bytes) =>
        {
            byte[] patch = [.. Ascii($"PPF{version}0"), .. bytes];
            try
            {
                PatchRunner.Service.ReadHeader(patch);
            }
            catch (PatchException)
            {
                // The only exception a hostile patch may cause
            }
        });
    }

    [Fact]
    public async Task ACancelledApplication_ShouldStop()
    {
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        var act = () => PatchRunner.ApplyAsync(Ppf3([new(0, Ascii("x"))]), Source, cancellationToken: cancellation.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }
}
