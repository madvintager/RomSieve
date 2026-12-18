using System.Buffers.Binary;

namespace RomSieve.Core.Tests.Fixtures;

/// <summary>The kind of a data sector: where its user data and its EDC lie.</summary>
public enum SectorKind
{
    Mode1,
    Mode2Form1,

    /// <summary>Video or audio: 2,324 bytes of data, and an EDC a disc may leave empty.</summary>
    Mode2Form2
}

/// <summary>
/// Raw images of synthetic discs: sectors of 2,352 bytes with their synchronization, their address, random data and their
/// EDC. The EDC is computed here bit by bit, apart from the table of RomSieve, and checked against sectors of real discs
/// (<c>DiscSectorCheckTests</c>). The error correction bytes (ECC) after it are left empty: nothing reads them.
/// </summary>
public static class DiscImage
{
    public const int SectorSize = 2352;

    /// <summary>Size of the user data of a Mode 1 or a Mode 2 Form 1 sector.</summary>
    public const int UserDataSize = 2048;

    /// <summary>Where the user data of a sector start.</summary>
    public static int DataStart(SectorKind kind) => kind == SectorKind.Mode1 ? 16 : 24;

    /// <summary>Where the EDC of a sector lies.</summary>
    public static int EdcStart(SectorKind kind) => kind switch
    {
        SectorKind.Mode1 => 2064,
        SectorKind.Mode2Form1 => 2072,
        _ => 2348
    };

    /// <summary>A sector of <paramref name="data"/>, at its place in the image.</summary>
    public static byte[] Sector(int index, SectorKind kind, byte[] data)
    {
        var sector = new byte[SectorSize];
        sector.AsSpan(1, 10).Fill(0xFF);

        // The address starts at 00:02:00, in binary-coded decimal
        var frame = index + 150;
        sector[12] = Bcd(frame / 75 / 60);
        sector[13] = Bcd(frame / 75 % 60);
        sector[14] = Bcd(frame % 75);
        sector[15] = kind == SectorKind.Mode1 ? (byte)1 : (byte)2;
        if (kind != SectorKind.Mode1)
        {
            sector[18] = sector[22] = kind == SectorKind.Mode2Form1 ? (byte)0x08 : (byte)0x20;
        }

        data.CopyTo(sector, DataStart(kind));
        Sign(sector, kind);
        return sector;
    }

    /// <summary>An image of <paramref name="sectors"/> sectors of random data, its own for each <paramref name="seed"/>.</summary>
    public static byte[] Create(int seed, int sectors, SectorKind kind = SectorKind.Mode2Form1)
    {
        var random = new Random(seed);
        var image = new byte[sectors * SectorSize];
        for (var i = 0; i < sectors; i++)
        {
            var data = new byte[kind == SectorKind.Mode2Form2 ? 2324 : UserDataSize];
            random.NextBytes(data);
            Sector(i, kind, data).CopyTo(image, i * SectorSize);
        }

        return image;
    }

    /// <summary>
    /// The image with bytes of the user data of a sector replaced, from <paramref name="offset"/> in them, and its EDC
    /// updated unless the author of the patch did not (<paramref name="sign"/>).
    /// </summary>
    public static byte[] WithData(byte[] image, int sector, int offset, byte[] data, SectorKind kind = SectorKind.Mode2Form1, bool sign = true)
    {
        var changed = (byte[])image.Clone();
        data.CopyTo(changed, sector * SectorSize + DataStart(kind) + offset);
        if (sign)
        {
            Sign(changed.AsSpan(sector * SectorSize, SectorSize), kind);
        }

        return changed;
    }

    /// <summary>The bytes of a sector of an image.</summary>
    public static byte[] SectorOf(byte[] image, long index) => image[(int)(index * SectorSize)..(int)((index + 1) * SectorSize)];

    private static void Sign(Span<byte> sector, SectorKind kind)
    {
        var start = EdcStart(kind);
        BinaryPrimitives.WriteUInt32LittleEndian(sector[start..], Edc(sector[(kind == SectorKind.Mode1 ? 0 : 16)..start]));
    }

    private static uint Edc(ReadOnlySpan<byte> covered)
    {
        var edc = 0u;
        foreach (var value in covered)
        {
            edc ^= value;
            for (var bit = 0; bit < 8; bit++)
            {
                edc = (edc & 1) != 0 ? (edc >> 1) ^ 0xD8018001 : edc >> 1;
            }
        }

        return edc;
    }

    private static byte Bcd(int value) => (byte)((value / 10 << 4) | value % 10);
}
