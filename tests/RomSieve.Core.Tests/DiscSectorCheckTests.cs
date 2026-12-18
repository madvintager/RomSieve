using System.Buffers.Binary;
using CsCheck;
using RomSieve.Core.Services;
using static RomSieve.Core.Tests.Fixtures.DiscImage;
using static RomSieve.Core.Tests.Fixtures.PatchTestEncoder;
using SectorKind = RomSieve.Core.Tests.Fixtures.SectorKind;

namespace RomSieve.Core.Tests;

/// <summary>
/// The check of the sectors of a disc (<see cref="DiscSectorCheck"/>): the EDC against sectors of real discs, a PPF tried
/// on the disc it was made from, on another one and one sector too far, what is not judged, and the sectors a PPF writes
/// (<see cref="PpfPatch.ReadSectors"/>).
/// </summary>
public sealed class DiscSectorCheckTests
{
    /// <summary>The first sector that is judged: those before it are the system area.</summary>
    private const int First = DiscSectorCheck.SystemAreaSectors;

    private const int Sectors = First + 6;

    private static readonly byte[] Text = Ascii("A line of the translated game, longer than the first one");

    /// <summary>Tries a patch on an image as the matching of the patches does: the verdict of each sector, in order.</summary>
    private static List<DiscSectorVerdict> Try(byte[] patch, byte[] image, int maxSectors = 64, int shift = 0) =>
        [.. PpfPatch.ReadSectors(patch, maxSectors).Select(s => DiscSectorCheck.Check(SectorOf(image, s.Index + shift), s))];

    private static byte[] Diff(byte[] source, byte[] target) => Ppf3(PpfDiff(source, target));

    private static PatchedSector Written(int offset, byte[] data)
    {
        var sector = new PatchedSector(First);
        sector.Write(offset, data);
        return sector;
    }

    // =========================================================================
    // The EDC
    // =========================================================================

    /// <summary>
    /// Empty sectors read from real discs: sector 2 of two Saturn games (Mode 1), sectors 0 (Mode 2 Form 1)
    /// and 12 (Form 2) of PlayStation ones, whose EDC the disc itself gives.
    /// </summary>
    [Theory]
    [InlineData("00FFFFFFFFFFFFFFFFFFFF0000020201", 2064, "E7D848E0")]
    [InlineData("0000080000000800", 2056, "0B888194")]
    [InlineData("0000200000002000", 2332, "3F13B0BE")]
    public void Edc_ShouldBeTheOneOfRealDiscs(string start, int length, string expected)
    {
        var covered = new byte[length];
        Convert.FromHexString(start).CopyTo(covered, 0);
        var edc = new byte[4];

        BinaryPrimitives.WriteUInt32LittleEndian(edc, DiscSectorCheck.Edc(covered));

        Convert.ToHexString(edc).Should().Be(expected);
    }

    [Theory]
    [InlineData(SectorKind.Mode1, 2, "E7D848E0")]
    [InlineData(SectorKind.Mode2Form1, 0, "0B888194")]
    [InlineData(SectorKind.Mode2Form2, 12, "3F13B0BE")]
    public void TheSyntheticSectors_ShouldHaveTheEdcOfRealDiscs(SectorKind kind, int index, string expected)
    {
        var sector = Sector(index, kind, new byte[UserDataSize]);

        Convert.ToHexString(sector.AsSpan(EdcStart(kind), 4)).Should().Be(expected);
    }

    // =========================================================================
    // The right disc, and the others
    // =========================================================================

    [Theory]
    [InlineData(SectorKind.Mode1)]
    [InlineData(SectorKind.Mode2Form1)]
    public void APatch_ShouldBeConsistentWithItsDiscOnly(SectorKind kind)
    {
        var disc = Create(1, Sectors, kind);
        var target = WithData(WithData(disc, First, 100, Text, kind), First + 4, 2000, Ascii("END"), kind);
        var patch = Diff(disc, target);

        Try(patch, disc).Should().Equal(DiscSectorVerdict.Consistent, DiscSectorVerdict.Consistent);
        Try(patch, Create(2, Sectors, kind)).Should().Equal(DiscSectorVerdict.Contradicted, DiscSectorVerdict.Contradicted);
        Try(patch, disc, shift: 1).Should().Equal(DiscSectorVerdict.Contradicted, DiscSectorVerdict.Contradicted);
    }

    [Fact]
    public void ADiscThatDiffersByAByte_ShouldBeContradicted_OnlyWhereThePatchWrites()
    {
        var disc = Create(1, Sectors);
        var patch = Diff(disc, WithData(disc, First, 100, Text));

        Try(patch, WithData(disc, First, 2047, [(byte)~disc[First * SectorSize + DataStart(SectorKind.Mode2Form1) + 2047]]))
            .Should().Equal(DiscSectorVerdict.Contradicted);
        Try(patch, WithData(disc, First + 1, 100, Text))
            .Should().Equal([DiscSectorVerdict.Consistent], "two revisions may share the sectors a patch changes");
    }

    /// <summary>A PPF skips a byte that does not change, one of the EDC too: the three others tell it is updated.</summary>
    [Fact]
    public void AnEdcWrittenInPart_ShouldBeJudged()
    {
        var disc = Create(1, First + 1);
        var edc = First * SectorSize + EdcStart(SectorKind.Mode2Form1);
        var target = Enumerable.Range(0, 5000)
            .Select(i => WithData(disc, First, 100, Ascii($"Text {i}")))
            .First(t => t[edc + 1] == disc[edc + 1]);
        var patch = Diff(disc, target);

        PpfPatch.ReadSectors(patch, 64).Single().IsWritten(EdcStart(SectorKind.Mode2Form1) + 1).Should().BeFalse();
        Try(patch, disc).Should().Equal(DiscSectorVerdict.Consistent);
        Try(patch, Create(2, First + 1)).Should().Equal(DiscSectorVerdict.Contradicted);
    }

    // =========================================================================
    // What is not judged
    // =========================================================================

    [Fact]
    public void AnEdcNotUpdated_ShouldNotBeJudged()
    {
        var disc = Create(1, Sectors);
        var target = WithData(disc, First, 100, Text, sign: false);

        PpfPatch.ReadSectors(Diff(disc, target), 64).Should().BeEmpty("it writes no EDC");

        // A tool that writes whole runs writes the old EDC back: wrong on the right disc too
        var run = First * SectorSize + 2000;
        var patch = Ppf3([.. PpfDiff(disc, target), new((ulong)run, target[run..(run + 100)])]);
        Try(patch, disc).Should().Equal(DiscSectorVerdict.NotJudged);
    }

    [Fact]
    public void AForm2Sector_ShouldNotBeJudged()
    {
        var movie = Create(1, 1, SectorKind.Mode2Form2);

        DiscSectorCheck.Check(movie, Written(100, [.. new byte[2300 - 100]])).Should().Be(DiscSectorVerdict.NotJudged);
    }

    /// <summary>
    /// The header of a sector, which its EDC covers, is the same at the same place of every disc: without data left to the
    /// ROM, the sector would be consistent with any.
    /// </summary>
    [Theory]
    [InlineData(SectorKind.Mode1)]
    [InlineData(SectorKind.Mode2Form1)]
    public void ASectorWrittenWhole_ShouldNotBeJudged(SectorKind kind)
    {
        var target = Create(3, 1, kind);
        var start = DataStart(kind);
        var patched = Written(start, target[start..(EdcStart(kind) + 4)]);

        DiscSectorCheck.Check(Create(1, 1, kind), patched).Should().Be(DiscSectorVerdict.NotJudged);
    }

    [Theory]
    [InlineData(0x00, 0x00, 0x00, 0x00, false)]
    [InlineData(0xFF, 0xFF, 0xFF, 0xFF, false)]
    [InlineData(0x00, 0x12, 0x34, 0x56, false)]
    [InlineData(0x12, 0x34, 0x56, 0x78, true)]
    public void PaddingOrTooFewBytesLeftToTheRom_ShouldNotBeJudged(byte a, byte b, byte c, byte d, bool judged)
    {
        var data = new byte[UserDataSize];
        new Random(1).NextBytes(data);
        data.AsSpan(1000).Clear();
        byte[] left = [a, b, c, d];
        left.CopyTo(data, 1500);
        var disc = Sector(0, SectorKind.Mode2Form1, data);

        // The patch writes the first half of the data again, and leaves the padding and the four bytes
        var other = new byte[1000];
        new Random(2).NextBytes(other);
        var target = WithData(disc, 0, 0, other);
        var patched = Written(DataStart(SectorKind.Mode2Form1), other);
        patched.Write(EdcStart(SectorKind.Mode2Form1), target.AsSpan(EdcStart(SectorKind.Mode2Form1), 4));

        DiscSectorCheck.Check(disc, patched).Should().Be(judged ? DiscSectorVerdict.Consistent : DiscSectorVerdict.NotJudged);
    }

    /// <summary>
    /// The boot code of the Saturn is the same on every disc: a patch that frees a game from its region was consistent with
    /// another game (seen on real ones).
    /// </summary>
    [Fact]
    public void TheSystemArea_ShouldNotBeJudged()
    {
        var disc = Create(1, Sectors);
        var target = WithData(WithData(WithData(disc, 0, 64, Ascii("JTUE")), First - 1, 100, Text), First, 100, Text);

        PpfPatch.ReadSectors(Diff(disc, target), 64).Select(s => s.Index).Should().Equal(First);

        var inSystemArea = new PatchedSector(First - 1);
        inSystemArea.Write(0, SectorOf(target, First - 1).AsSpan(0, 1000));
        inSystemArea.Write(2000, SectorOf(target, First - 1).AsSpan(2000));
        DiscSectorCheck.Check(SectorOf(disc, First - 1), inSystemArea).Should().Be(DiscSectorVerdict.NotJudged);
    }

    [Fact]
    public void ASectorThePatchDoesNotChange_ShouldNotBeJudged()
    {
        var disc = Create(1, 1);

        DiscSectorCheck.Check(disc, Written(2000, disc[2000..2100])).Should().Be(DiscSectorVerdict.NotJudged);
    }

    [Fact]
    public void AFileThatIsNoRawImage_ShouldNotBeJudged()
    {
        var image = Create(1, First + 1);
        var disc = SectorOf(image, First);
        var patched = PpfPatch.ReadSectors(Diff(image, WithData(image, First, 100, Text)), 64).Single();
        DiscSectorCheck.Check(disc, patched).Should().Be(DiscSectorVerdict.Consistent);
        var other = new byte[SectorSize];
        new Random(5).NextBytes(other);

        DiscSectorCheck.Check(other, patched).Should().Be(DiscSectorVerdict.NotJudged);
        DiscSectorCheck.Check(new byte[SectorSize], patched).Should().Be(DiscSectorVerdict.NotJudged);
        DiscSectorCheck.Check(disc.AsSpan(0, SectorSize - 1), patched).Should().Be(DiscSectorVerdict.NotJudged, "the end of a file");
    }

    // =========================================================================
    // The sectors a PPF writes
    // =========================================================================

    [Fact]
    public void ARecordOverTwoSectors_ShouldBeSplitBetweenThem()
    {
        var disc = Create(1, First + 3);
        var target = WithData(WithData(disc, First, 2047, [0x55]), First + 1, 0, Text);

        // One record from the last byte of data of a sector to the data of the next, and the EDC of the second
        var end = EdcStart(SectorKind.Mode2Form1) - 1;
        var start = First * SectorSize;
        var records = new List<PpfRecord>();
        for (var at = start + end; at < start + SectorSize + 200; at += 255)
        {
            records.Add(new((ulong)at, target[at..(at + 255)]));
        }

        var edc = start + SectorSize + EdcStart(SectorKind.Mode2Form1);
        records.Add(new((ulong)edc, target[edc..(edc + 4)]));

        var sectors = PpfPatch.ReadSectors(Ppf3(records), 64);

        sectors.Select(s => s.Index).Should().Equal(First, First + 1);
        sectors[0].IsWritten(end - 1).Should().BeFalse();
        sectors[0].IsWritten(end).Should().BeTrue();
        sectors[1].IsWritten(0).Should().BeTrue();
        Try(Ppf3(records), disc).Should().Equal(DiscSectorVerdict.Consistent, DiscSectorVerdict.Consistent);
    }

    [Fact]
    public void RecordsThatOverlap_ShouldKeepTheLastOneOfTheFile()
    {
        var disc = Create(1, First + 1);
        var patch = PpfDiff(disc, WithData(disc, First, 100, Text));
        var at = patch[0].Offset;

        Try(Ppf3([new(at, Ascii("overwritten")), .. patch]), disc).Should().Equal(DiscSectorVerdict.Consistent);
        Try(Ppf3([.. patch, new(at, Ascii("overwrites"))]), disc).Should().Equal(DiscSectorVerdict.Contradicted);
    }

    [Theory]
    [InlineData(1, new long[] { 0 })]
    [InlineData(2, new long[] { 0, 18 })]
    [InlineData(4, new long[] { 0, 6, 12, 18 })]
    [InlineData(64, new long[] { 0, 2, 4, 6, 8, 10, 12, 14, 16, 18 })]
    public void TooManySectors_ShouldBeSpreadOverThePatch(int max, long[] expected)
    {
        var disc = Create(1, First + 20);
        var target = disc;
        for (var sector = 0; sector < 20; sector += 2)
        {
            target = WithData(target, First + sector, 10, Text);
        }

        // The last sectors first: the order is that of the image, whatever that of the file
        var patch = Ppf3(Enumerable.Reverse(PpfDiff(disc, target)));

        PpfPatch.ReadSectors(patch, max).Select(s => s.Index - First).Should().Equal(expected);
        Try(patch, disc, max).Should().OnlyContain(v => v == DiscSectorVerdict.Consistent);
    }

    [Fact]
    public void EveryVersionOfAPpf_ShouldGiveItsSectors()
    {
        var disc = Create(1, Sectors);
        var records = PpfDiff(disc, WithData(disc, First + 3, 100, Text));

        foreach (var patch in new[]
        {
            Ppf1(records),
            Ppf2((uint)disc.Length, PpfBlock(disc), records),
            Ppf3(records, PpfBlock(disc), undo: true),
            [.. Ppf3(records), .. PpfFileId("A text")]
        })
        {
            Try(patch, disc).Should().Equal(DiscSectorVerdict.Consistent);
        }

        PpfPatch.ReadSectors(Ppf3([]), 64).Should().BeEmpty();
    }

    /// <summary>The sectors read are those of the patch applied, whatever its records: overlaps, two sectors, any order.</summary>
    [Fact]
    public void TheSectorsRead_ShouldBeThoseOfThePatchApplied()
    {
        var source = Create(1, First + 4);
        Gen.Select(Gen.Int[(First - 1) * SectorSize, source.Length - 256], Gen.Byte.Array[0, 255])
            .Array[0, 60]
            .Sample(records =>
            {
                var patch = Ppf3(records.Select(r => new PpfRecord((ulong)r.Item1, r.Item2)));
                var applied = PatchRunner.ApplyAsync(patch, source).GetAwaiter().GetResult().Output;
                var sectors = PpfPatch.ReadSectors(patch, 64);
                return sectors.All(s =>
                {
                    var sector = SectorOf(source, s.Index);
                    s.ApplyTo(sector);
                    return sector.SequenceEqual(SectorOf(applied, s.Index));
                });
            }, iter: 300);
    }
}
