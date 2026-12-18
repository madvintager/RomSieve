using System.Buffers.Binary;
using System.Collections;

namespace RomSieve.Core.Services;

/// <summary>What a sector says of a ROM a patch may have been made for (<see cref="DiscSectorCheck.Check"/>).</summary>
internal enum DiscSectorVerdict
{
    /// <summary>The sector proves nothing, for or against the ROM.</summary>
    NotJudged,

    /// <summary>The bytes the patch leaves to the ROM are those of the disc it was made from.</summary>
    Consistent,

    /// <summary>They are not: the ROM is another disc, or another version.</summary>
    Contradicted
}

/// <summary>
/// Counts bytes found in a ROM that can tell it from another: <see cref="DiscSectorCheck.MinRomBytes"/> at least, other than
/// zero and not all the same. Zeros and a repeated byte are padding, found at the same place of many files.
/// </summary>
internal struct DistinctiveBytes
{
    private int _count;
    private byte _first;
    private bool _differ;

    public readonly bool AreEnough => _differ && _count >= DiscSectorCheck.MinRomBytes;

    public void Add(byte value)
    {
        if (value == 0)
        {
            return;
        }

        _first = _count++ == 0 ? value : _first;
        _differ |= value != _first;
    }
}

/// <summary>
/// What a patch tells of one sector of the raw image of a disc, the last byte given at a place prevailing: the bytes it
/// writes there, or the original ones it records. A file that is not such an image is cut in the same way.
/// </summary>
internal sealed class PatchedSector(long index)
{
    private readonly byte[] _data = new byte[DiscSectorCheck.SectorSize];
    private readonly BitArray _written = new(DiscSectorCheck.SectorSize);

    /// <summary>The number of the sector in the image, from 0.</summary>
    public long Index { get; } = index;

    /// <summary>Records bytes written from <paramref name="offset"/> in the sector, over those written before.</summary>
    public void Write(int offset, ReadOnlySpan<byte> data)
    {
        data.CopyTo(_data.AsSpan(offset));
        for (var i = 0; i < data.Length; i++)
        {
            _written[offset + i] = true;
        }
    }

    public bool IsWritten(int offset) => _written[offset];

    /// <summary>Whether a sector has all these bytes, those past the end of a shorter one left out.</summary>
    public bool IsFoundIn(ReadOnlySpan<byte> sector)
    {
        for (var i = 0; i < sector.Length; i++)
        {
            if (_written[i] && sector[i] != _data[i])
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Counts these bytes, up to <paramref name="length"/> in the sector.</summary>
    public void CountIn(ref DistinctiveBytes bytes, int length = DiscSectorCheck.SectorSize)
    {
        for (var i = 0; i < length; i++)
        {
            if (_written[i])
            {
                bytes.Add(_data[i]);
            }
        }
    }

    /// <summary>Puts the bytes of the patch over those of a sector.</summary>
    public void ApplyTo(Span<byte> sector)
    {
        for (var i = 0; i < _data.Length; i++)
        {
            if (_written[i])
            {
                sector[i] = _data[i];
            }
        }
    }
}

/// <summary>
/// Tells from a sector of a raw image of a disc (2,352 bytes) whether a patch was made for it. A data sector holds a
/// checksum of its content, the EDC. A patch that writes only what changes, the EDC included, leaves the other bytes to the
/// ROM: the EDC of the result is right only when they are those of the disc the patch was made from. Two revisions may
/// share the sectors a patch changes: a consistent ROM is proposed, never chosen.
/// <para>
/// A sector is judged only when all of this holds, so that a ROM is never proposed nor left out for a bad reason:
/// </para>
/// <list type="bullet">
/// <item>It lies after the system area (<see cref="SystemAreaSectors"/>), which discs of different games share.</item>
/// <item>It is a Mode 1 or a Mode 2 Form 1 sector: the EDC of a Form 2 sector (video, audio) is optional.</item>
/// <item>The patch changes it and writes its EDC. One that does not update it, or that writes back the one of the ROM,
/// leaves a wrong EDC on its own disc too.</item>
/// <item>The patch leaves enough of its user data to the ROM (<see cref="MinRomBytes"/>). The rest of what the EDC covers
/// does not count: the address of a sector and its subheader are the same at the same place of any disc, so that a sector
/// whose data are all written again would be consistent with every one.</item>
/// </list>
/// </summary>
internal static class DiscSectorCheck
{
    /// <summary>Size of a sector of a raw image.</summary>
    public const int SectorSize = 2352;

    /// <summary>
    /// The first sectors of a disc, its system area: the license and the boot code of the console, the same on many discs
    /// (sector 1 of every Saturn game seen). A patch that only frees a game from its region would be consistent with them all.
    /// </summary>
    public const int SystemAreaSectors = 16;

    /// <summary>
    /// The fewest bytes of user data left to the ROM that judge a sector (<see cref="DistinctiveBytes"/>): as many as the EDC
    /// has.
    /// </summary>
    public const int MinRomBytes = EdcSize;

    private const int EdcSize = 4;
    private const int UserDataSize = 2048;
    private const int ModeOffset = 15;
    private const int SubmodeOffset = 18;
    private const byte Form2Flag = 0x20;

    /// <summary>The generator polynomial of the EDC, x^32 + x^31 + x^16 + x^15 + x^4 + x^3 + x + 1, its bits reversed.</summary>
    private const uint EdcPolynomial = 0xD8018001;

    private static readonly uint[] EdcTable = BuildEdcTable();

    private static readonly SectorLayout Mode1 = new(CoveredStart: 0, UserDataStart: 16, EdcOffset: 2064);
    private static readonly SectorLayout Mode2Form1 = new(CoveredStart: 16, UserDataStart: 24, EdcOffset: 2072);

    /// <summary>The first bytes of every data sector.</summary>
    private static ReadOnlySpan<byte> Sync => [0x00, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0x00];

    /// <summary>Where the parts of a data sector lie: its EDC covers what comes before it, from <paramref name="CoveredStart"/>.</summary>
    private sealed record SectorLayout(int CoveredStart, int UserDataStart, int EdcOffset);

    /// <summary>
    /// Whether bytes written in the sector <paramref name="index"/>, from <paramref name="start"/> to <paramref name="end"/>
    /// excluded, may let it be judged: they may change its EDC, whatever its mode, which only the ROM tells. Without any, the
    /// sector never is.
    /// </summary>
    public static bool MayJudge(long index, int start, int end) =>
        index >= SystemAreaSectors
        && ((start < Mode1.EdcOffset + EdcSize && end > Mode1.EdcOffset)
            || (start < Mode2Form1.EdcOffset + EdcSize && end > Mode2Form1.EdcOffset));

    /// <summary>Whether a sector is one of data, by its synchronization: those of an audio track have none.</summary>
    public static bool IsDataSector(ReadOnlySpan<byte> sector) => sector.StartsWith(Sync);

    /// <summary>What <paramref name="patched"/> says of the ROM whose sector of the same number is <paramref name="romSector"/>.</summary>
    public static DiscSectorVerdict Check(ReadOnlySpan<byte> romSector, PatchedSector patched)
    {
        if (patched.Index < SystemAreaSectors || romSector.Length != SectorSize || !IsDataSector(romSector))
        {
            return DiscSectorVerdict.NotJudged;
        }

        Span<byte> result = stackalloc byte[SectorSize];
        romSector.CopyTo(result);
        patched.ApplyTo(result);
        if (LayoutOf(result) is not { } layout || !LeavesEnoughToTheRom(romSector, patched, layout))
        {
            return DiscSectorVerdict.NotJudged;
        }

        var covered = layout.CoveredStart..layout.EdcOffset;
        var edc = layout.EdcOffset..(layout.EdcOffset + EdcSize);
        if (!WritesAny(patched, edc) || result[covered].SequenceEqual(romSector[covered]))
        {
            return DiscSectorVerdict.NotJudged;
        }

        if (Edc(result[covered]) == BinaryPrimitives.ReadUInt32LittleEndian(result[edc]))
        {
            return DiscSectorVerdict.Consistent;
        }

        // The EDC written is the one the ROM already has, though the data change: the patch does not update it
        return result[edc].SequenceEqual(romSector[edc]) ? DiscSectorVerdict.NotJudged : DiscSectorVerdict.Contradicted;
    }

    /// <summary>The EDC of the bytes of a sector it covers; a sector stores it in little-endian.</summary>
    public static uint Edc(ReadOnlySpan<byte> covered)
    {
        var edc = 0u;
        foreach (var value in covered)
        {
            edc = (edc >> 8) ^ EdcTable[(byte)(edc ^ value)];
        }

        return edc;
    }

    /// <summary>The layout of a Mode 1 or a Mode 2 Form 1 sector; <see langword="null"/> for any other.</summary>
    private static SectorLayout? LayoutOf(ReadOnlySpan<byte> sector) =>
        !IsDataSector(sector) ? null : sector[ModeOffset] switch
        {
            1 => Mode1,
            2 when (sector[SubmodeOffset] & Form2Flag) == 0 => Mode2Form1,
            _ => null
        };

    private static bool LeavesEnoughToTheRom(ReadOnlySpan<byte> romSector, PatchedSector patched, SectorLayout layout)
    {
        var left = new DistinctiveBytes();
        for (var i = layout.UserDataStart; i < layout.UserDataStart + UserDataSize && !left.AreEnough; i++)
        {
            if (!patched.IsWritten(i))
            {
                left.Add(romSector[i]);
            }
        }

        return left.AreEnough;
    }

    private static bool WritesAny(PatchedSector patched, Range range)
    {
        for (var i = range.Start.Value; i < range.End.Value; i++)
        {
            if (patched.IsWritten(i))
            {
                return true;
            }
        }

        return false;
    }

    private static uint[] BuildEdcTable()
    {
        var table = new uint[256];
        for (var i = 0u; i < table.Length; i++)
        {
            var value = i;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value & 1) != 0 ? (value >> 1) ^ EdcPolynomial : value >> 1;
            }

            table[i] = value;
        }

        return table;
    }
}
