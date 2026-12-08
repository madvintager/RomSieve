using System.Security.Cryptography;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>Byte order of a Nintendo 64 ROM, told by its first four bytes.</summary>
public enum N64ByteOrder
{
    /// <summary>Not a known order (not a Nintendo 64 ROM, or too short): the file is hashed as it is.</summary>
    Unknown = 0,

    /// <summary><c>.z64</c>: the order RetroAchievements hashes.</summary>
    BigEndian,

    /// <summary><c>.v64</c>: each pair of bytes swapped.</summary>
    ByteSwapped,

    /// <summary><c>.n64</c>: each group of four bytes reversed.</summary>
    LittleEndian
}

/// <summary>
/// How RetroAchievements hashes a cartridge file (decision 8 and R5 of <c>Futur/PlanRetroAchievements.md</c>): the MD5 of
/// the data after the header its own rule finds (<see cref="HeaderSize"/>), or of a Nintendo 64 ROM in its big-endian
/// form. These rules are those of RetroAchievements, read from the file, and differ from those of the copier headers
/// RomSieve takes away to identify a file (<see cref="ChecksumService.DetectCopierHeader"/>).
/// </summary>
public static class RetroAchievementsHash
{
    /// <summary>RetroAchievements systems whose header rule this class knows.</summary>
    public const int Nes = 7, FamicomDiskSystem = 81, Lynx = 13, Atari7800 = 51, SuperNintendo = 3, PcEngine = 8;

    /// <summary>Bytes read at the start of a file to tell its header and its byte order (the A78 signature ends at the 10th).</summary>
    public const int DetectionLength = 16;

    private static ReadOnlySpan<byte> NesMagic => "NES\x1A"u8;
    private static ReadOnlySpan<byte> FdsMagic => "FDS\x1A"u8;
    private static ReadOnlySpan<byte> LynxMagic => "LYNX\0"u8;
    private static ReadOnlySpan<byte> Atari7800Magic => "ATARI7800"u8;

    /// <summary>
    /// Whether the hash of a file of <paramref name="system"/> depends on its first bytes: a header told by a signature,
    /// or the byte order of a Nintendo 64 ROM. The header of the Super Nintendo and of the PC Engine is told by the size alone.
    /// </summary>
    public static bool NeedsFileStart(RetroAchievementsSystem system) =>
        system.Method == RetroAchievementsHashMethod.Md5BigEndian
        || (system.Method == RetroAchievementsHashMethod.Md5AfterHeader && system.Ids[0] is not (SuperNintendo or PcEngine));

    /// <summary>
    /// Size of the header RetroAchievements leaves out of the hash of a file of <paramref name="system"/>, whose first
    /// bytes are <paramref name="start"/> (at least <see cref="DetectionLength"/> of them, unless the file is shorter) and
    /// whose size is <paramref name="fileSize"/>; zero for a system hashed whole, or a file without header. Rules:
    /// NES <c>NES\x1A</c> at byte 0, 16 bytes; Famicom Disk System <c>FDS\x1A</c> at byte 0, 16 bytes; Lynx <c>LYNX\0</c>
    /// at byte 0, 64 bytes; Atari 7800 <c>ATARI7800</c> at byte 1, whatever byte 0 (the version of the header), 128 bytes;
    /// Super Nintendo a size of a multiple of 8 KB plus 512, 512 bytes; PC Engine a multiple of 128 KB plus 512, 512 bytes.
    /// </summary>
    public static int HeaderSize(RetroAchievementsSystem system, ReadOnlySpan<byte> start, long fileSize)
    {
        if (system.Method != RetroAchievementsHashMethod.Md5AfterHeader)
        {
            return 0;
        }

        var header = system.Ids[0] switch
        {
            Nes when start.StartsWith(NesMagic) => 16,
            FamicomDiskSystem when start.StartsWith(FdsMagic) => 16,
            Lynx when start.StartsWith(LynxMagic) => 64,
            Atari7800 when start.Length > 1 && start[1..].StartsWith(Atari7800Magic) => 128,
            SuperNintendo when fileSize % 8192 == 512 => 512,
            PcEngine when fileSize % 131072 == 512 => 512,
            _ => 0
        };

        // Nothing would be left to hash: the file is hashed whole
        return fileSize > header ? header : 0;
    }

    /// <summary>The byte order of a Nintendo 64 ROM whose first bytes are <paramref name="start"/>.</summary>
    public static N64ByteOrder N64OrderOf(ReadOnlySpan<byte> start) => start.Length < 4
        ? N64ByteOrder.Unknown
        : (start[0], start[1], start[2], start[3]) switch
        {
            (0x80, 0x37, 0x12, 0x40) => N64ByteOrder.BigEndian,
            (0x37, 0x80, 0x40, 0x12) => N64ByteOrder.ByteSwapped,
            (0x40, 0x12, 0x37, 0x80) => N64ByteOrder.LittleEndian,
            _ => N64ByteOrder.Unknown
        };

    /// <summary>
    /// What a file of <paramref name="system"/> is hashed as: the header left out, and the byte order to put the data
    /// back in (<see cref="N64ByteOrder.Unknown"/> for none).
    /// </summary>
    public static (int Header, N64ByteOrder Order) FormOf(RetroAchievementsSystem system, ReadOnlySpan<byte> start, long fileSize) =>
        system.Method == RetroAchievementsHashMethod.Md5BigEndian
            ? (0, N64OrderOf(start))
            : (HeaderSize(system, start, fileSize), N64ByteOrder.Unknown);

    /// <summary>
    /// MD5 (lowercase hexadecimal) of the data of <paramref name="stream"/> after <paramref name="skip"/> bytes, put back
    /// in the big-endian order from <paramref name="order"/>; <paramref name="prefix"/> holds the bytes already read
    /// from the start of the stream, which are hashed first.
    /// </summary>
    public static async Task<string> ComputeMd5Async(
        Stream stream,
        ReadOnlyMemory<byte> prefix,
        long skip,
        N64ByteOrder order,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        using var md5 = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        var feeder = new Feeder(md5, skip, order);
        feeder.Feed(prefix.Span);

        var buffer = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            feeder.Feed(buffer.AsSpan(0, read));
        }

        feeder.Flush();
        return Convert.ToHexStringLower(md5.GetHashAndReset());
    }

    /// <summary>
    /// Reads the first bytes of <paramref name="stream"/>, up to <see cref="DetectionLength"/> (fewer for a shorter stream).
    /// </summary>
    public static async Task<byte[]> ReadStartAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var start = new byte[DetectionLength];
        var total = 0;
        int read;
        while (total < start.Length && (read = await stream.ReadAsync(start.AsMemory(total), cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
        }

        return total == start.Length ? start : start[..total];
    }

    // Feeds the hash with the bytes after the header, each group of the byte order put back in the big-endian order; a
    // group cut by the end of a buffer waits for the next one
    private sealed class Feeder(IncrementalHash hash, long skip, N64ByteOrder order)
    {
        private readonly int _group = order switch
        {
            N64ByteOrder.ByteSwapped => 2,
            N64ByteOrder.LittleEndian => 4,
            _ => 1
        };

        private readonly byte[] _pending = new byte[4];
        private int _pendingCount;
        private long _toSkip = skip;

        public void Feed(ReadOnlySpan<byte> data)
        {
            if (_toSkip > 0)
            {
                var skipped = (int)Math.Min(_toSkip, data.Length);
                _toSkip -= skipped;
                data = data[skipped..];
            }

            if (_group == 1)
            {
                hash.AppendData(data);
                return;
            }

            while (data.Length > 0)
            {
                if (_pendingCount > 0 || data.Length < _group)
                {
                    var taken = Math.Min(_group - _pendingCount, data.Length);
                    data[..taken].CopyTo(_pending.AsSpan(_pendingCount));
                    _pendingCount += taken;
                    data = data[taken..];
                    if (_pendingCount == _group)
                    {
                        AppendGroups(_pending.AsSpan(0, _group));
                        _pendingCount = 0;
                    }

                    continue;
                }

                var whole = data.Length - (data.Length % _group);
                AppendGroups(data[..whole]);
                data = data[whole..];
            }
        }

        // A last group cut short (a file whose size is not a multiple of it) is hashed as it is
        public void Flush()
        {
            if (_pendingCount > 0)
            {
                hash.AppendData(_pending.AsSpan(0, _pendingCount));
                _pendingCount = 0;
            }
        }

        private void AppendGroups(ReadOnlySpan<byte> groups)
        {
            var swapped = groups.ToArray();
            for (var i = 0; i < swapped.Length; i += _group)
            {
                swapped.AsSpan(i, _group).Reverse();
            }

            hash.AppendData(swapped);
        }
    }
}
