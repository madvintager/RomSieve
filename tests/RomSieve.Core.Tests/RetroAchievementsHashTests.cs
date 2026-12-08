using System.Security.Cryptography;
using System.Text;
using RomSieve.Core.Models;
using RomSieve.Core.Services;

namespace RomSieve.Core.Tests;

/// <summary>
/// How RetroAchievements hashes a cartridge file (<see cref="RetroAchievementsHash"/>): the header its own rule finds for
/// each system, the byte order of a Nintendo 64 ROM, and the MD5 computed in one pass, whatever the size of the reads.
/// </summary>
public sealed class RetroAchievementsHashTests
{
    private static RetroAchievementsSystem AfterHeader(int id) => new([id], RetroAchievementsHashMethod.Md5AfterHeader);

    private static readonly RetroAchievementsSystem N64 = new([2], RetroAchievementsHashMethod.Md5BigEndian);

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

    public static TheoryData<int, byte[], long, int> Headers()
    {
        var a78v1 = Header("ATARI7800", 128, offset: 1);
        a78v1[0] = 1;
        var a78v3 = Header("ATARI7800", 128, offset: 1);
        a78v3[0] = 3;
        return new()
        {
            { RetroAchievementsHash.Nes, Header("NES\x1A", 16), 16 + 4096, 16 },
            { RetroAchievementsHash.Nes, Data(16), 4096, 0 },
            { RetroAchievementsHash.FamicomDiskSystem, Header("FDS\x1A", 16), 16 + 65500, 16 },
            { RetroAchievementsHash.FamicomDiskSystem, Header("NES\x1A", 16), 16 + 65500, 0 },
            { RetroAchievementsHash.Lynx, Header("LYNX\0", 16), 64 + 4096, 64 },
            { RetroAchievementsHash.Lynx, Header("LYNX!", 16), 4096, 0 },
            { RetroAchievementsHash.Atari7800, a78v1[..16], 128 + 4096, 128 },
            { RetroAchievementsHash.Atari7800, a78v3[..16], 128 + 4096, 128 },
            { RetroAchievementsHash.Atari7800, Header("ATARI7800", 16), 4096, 0 },
            { RetroAchievementsHash.SuperNintendo, [], 512 + 8192 * 3, 512 },
            { RetroAchievementsHash.SuperNintendo, [], 8192 * 3, 0 },
            { RetroAchievementsHash.SuperNintendo, [], 1024 + 8192, 0 },
            { RetroAchievementsHash.PcEngine, [], 512 + 131072, 512 },
            { RetroAchievementsHash.PcEngine, [], 512 + 8192, 0 },
            // A file that is a header alone is hashed whole
            { RetroAchievementsHash.Nes, Header("NES\x1A", 16), 16, 0 },
            { RetroAchievementsHash.SuperNintendo, [], 512, 0 },
        };
    }

    [Theory]
    [MemberData(nameof(Headers))]
    public void HeaderSize_ShouldFollowTheRuleOfEachSystem(int system, byte[] start, long fileSize, int expected) =>
        RetroAchievementsHash.HeaderSize(AfterHeader(system), start, fileSize).Should().Be(expected);

    [Fact]
    public void HeaderSize_ShouldBeZeroForASystemHashedWhole()
    {
        RetroAchievementsHash.HeaderSize(new([1], RetroAchievementsHashMethod.Md5), Header("NES\x1A", 16), 4096).Should().Be(0);
        RetroAchievementsHash.HeaderSize(N64, Header("NES\x1A", 16), 4096).Should().Be(0);
    }

    [Fact]
    public void NeedsFileStart_ShouldOnlyBeFalseForASystemWhoseHeaderTheSizeTells()
    {
        RetroAchievementsHash.NeedsFileStart(AfterHeader(RetroAchievementsHash.Nes)).Should().BeTrue();
        RetroAchievementsHash.NeedsFileStart(AfterHeader(RetroAchievementsHash.Atari7800)).Should().BeTrue();
        RetroAchievementsHash.NeedsFileStart(N64).Should().BeTrue();
        RetroAchievementsHash.NeedsFileStart(AfterHeader(RetroAchievementsHash.SuperNintendo)).Should().BeFalse();
        RetroAchievementsHash.NeedsFileStart(AfterHeader(RetroAchievementsHash.PcEngine)).Should().BeFalse();
        RetroAchievementsHash.NeedsFileStart(new([1], RetroAchievementsHashMethod.Md5)).Should().BeFalse();
    }

    [Theory]
    [InlineData(new byte[] { 0x80, 0x37, 0x12, 0x40 }, N64ByteOrder.BigEndian)]
    [InlineData(new byte[] { 0x37, 0x80, 0x40, 0x12 }, N64ByteOrder.ByteSwapped)]
    [InlineData(new byte[] { 0x40, 0x12, 0x37, 0x80 }, N64ByteOrder.LittleEndian)]
    [InlineData(new byte[] { 0x12, 0x34, 0x56, 0x78 }, N64ByteOrder.Unknown)]
    [InlineData(new byte[] { 0x80, 0x37, 0x12 }, N64ByteOrder.Unknown)]
    public void N64OrderOf_ShouldTellTheOrderByTheFirstFourBytes(byte[] start, N64ByteOrder expected) =>
        RetroAchievementsHash.N64OrderOf(start).Should().Be(expected);

    /// <summary>A Nintendo 64 ROM in its big-endian form, and the same bytes in the two other orders.</summary>
    private static (byte[] BigEndian, byte[] ByteSwapped, byte[] LittleEndian) N64Rom(int size)
    {
        var bigEndian = Data(size, seed: 64);
        new byte[] { 0x80, 0x37, 0x12, 0x40 }.CopyTo(bigEndian, 0);
        var byteSwapped = (byte[])bigEndian.Clone();
        for (var i = 0; i + 1 < size; i += 2)
        {
            (byteSwapped[i], byteSwapped[i + 1]) = (byteSwapped[i + 1], byteSwapped[i]);
        }

        var littleEndian = (byte[])bigEndian.Clone();
        for (var i = 0; i + 3 < size; i += 4)
        {
            littleEndian.AsSpan(i, 4).Reverse();
        }

        return (bigEndian, byteSwapped, littleEndian);
    }

    /// <summary>A stream that gives its bytes a few at a time, so that the groups of a byte order are cut by the reads.</summary>
    private sealed class TrickleStream(byte[] data, int chunk) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, chunk)], cancellationToken);
    }

    private static async Task<string> HashAsync(byte[] file, RetroAchievementsSystem system, int chunk)
    {
        await using var stream = new TrickleStream(file, chunk);
        var start = await RetroAchievementsHash.ReadStartAsync(stream);
        var (header, order) = RetroAchievementsHash.FormOf(system, start, file.Length);
        return await RetroAchievementsHash.ComputeMd5Async(stream, start, header, order);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(81920)]
    public async Task N64Rom_ShouldHaveTheHashOfItsBigEndianFormInEachOrder(int chunk)
    {
        var (bigEndian, byteSwapped, littleEndian) = N64Rom(4096);
        var expected = Md5(bigEndian);

        (await HashAsync(bigEndian, N64, chunk)).Should().Be(expected);
        (await HashAsync(byteSwapped, N64, chunk)).Should().Be(expected);
        (await HashAsync(littleEndian, N64, chunk)).Should().Be(expected);
    }

    [Fact]
    public async Task N64Rom_OfASizeNotAMultipleOfItsGroup_ShouldHashItsLastBytesAsTheyAre()
    {
        var (_, byteSwapped, _) = N64Rom(4096);
        byte[] file = [.. byteSwapped, 0xAA];
        var (bigEndian, _, _) = N64Rom(4096);

        (await HashAsync(file, N64, 7)).Should().Be(Md5([.. bigEndian, 0xAA]));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(81920)]
    public async Task HeaderedFile_ShouldHaveTheHashOfItsDataAfterTheHeader(int chunk)
    {
        var data = Data(4096);

        (await HashAsync([.. Header("NES\x1A", 16), .. data], AfterHeader(RetroAchievementsHash.Nes), chunk)).Should().Be(Md5(data));
        (await HashAsync([.. Header("LYNX\0", 64), .. data], AfterHeader(RetroAchievementsHash.Lynx), chunk)).Should().Be(Md5(data));
        (await HashAsync([.. new byte[512], .. Data(8192)], AfterHeader(RetroAchievementsHash.SuperNintendo), chunk))
            .Should().Be(Md5(Data(8192)));
        (await HashAsync(data, AfterHeader(RetroAchievementsHash.Nes), chunk)).Should().Be(Md5(data), "a file without header is hashed whole");
    }

    [Fact]
    public async Task ReadStart_ShouldReadTheFirstBytesEvenFromAStreamThatGivesThemFewAtATime()
    {
        var data = Data(100);

        (await RetroAchievementsHash.ReadStartAsync(new TrickleStream(data, 3))).Should().Equal(data[..RetroAchievementsHash.DetectionLength]);
        (await RetroAchievementsHash.ReadStartAsync(new TrickleStream(data[..5], 2))).Should().Equal(data[..5]);
    }
}
