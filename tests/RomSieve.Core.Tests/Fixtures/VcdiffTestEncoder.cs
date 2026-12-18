using System.Buffers.Binary;
using System.IO.Hashing;
using System.Text;

namespace RomSieve.Core.Tests.Fixtures;

/// <summary>
/// xdelta patches (VCDIFF, RFC 3284, with the extensions of xdelta3) written for the tests from the RFC alone,
/// independently of the decoder of RomSieve: windows of instructions given one by one (ADD, RUN, COPY at an address of
/// the segment followed by the part of the result), encoded with the default code table and the address cache, and
/// their result computed by a plain reading of the instructions (<see cref="Expected"/>). Sections may be compressed the
/// way xdelta3 compresses them, one xz stream per kind of section over the whole patch; the LZMA2 data of these streams
/// is made of stored chunks (no compression), which is valid LZMA2 and needs no encoder. xdelta3 itself was not at hand:
/// the decoder was checked against real patches of the sample of the plan, by hand.
/// </summary>
internal static class VcdiffTestEncoder
{
    public abstract record Op;

    /// <summary>Bytes of the data section.</summary>
    public sealed record AddOp(byte[] Data) : Op;

    /// <summary>One byte repeated.</summary>
    public sealed record RunOp(byte Value, int Count) : Op;

    /// <summary>
    /// A copy from <paramref name="Address"/> in the segment followed by the part of the result already decoded. The mode
    /// asked is used when it can encode the address (0 SELF, 1 HERE, 2–5 near, 6–8 same), otherwise the shortest one.
    /// </summary>
    public sealed record CopyOp(long Address, int Size, int? Mode = null) : Op;

    /// <summary>The segment of a window: of the source, or of the result already written (<c>VCD_TARGET</c>).</summary>
    public sealed record Segment(long Position, long Length, bool OfTarget = false);

    public sealed record Window(IReadOnlyList<Op> Ops)
    {
        public Segment? Segment { get; init; }

        /// <summary>Writes the Adler-32 of the part of the result (xdelta3 <c>VCD_ADLER32</c>).</summary>
        public bool Adler32 { get; init; } = true;

        /// <summary>Uses the codes of two instructions (ADD then COPY, COPY then ADD) when they fit.</summary>
        public bool Combine { get; init; } = true;

        /// <summary>Compresses the three sections (LZMA, stored chunks); the patch must announce LZMA.</summary>
        public bool Compressed { get; init; }
    }

    /// <summary>The result of <paramref name="windows"/> on <paramref name="source"/>, read plainly.</summary>
    public static byte[] Expected(byte[] source, IReadOnlyList<Window> windows)
    {
        var target = new List<byte>();
        foreach (var window in windows)
        {
            target.AddRange(Decode(source, target, window));
        }

        return [.. target];
    }

    private static byte[] Decode(byte[] source, List<byte> written, Window window)
    {
        var segment = window.Segment is { } s
            ? (s.OfTarget ? written.Skip((int)s.Position).Take((int)s.Length) : source.Skip((int)s.Position).Take((int)s.Length)).ToArray()
            : [];
        var space = new List<byte>(segment);
        foreach (var op in window.Ops)
        {
            switch (op)
            {
                case AddOp add:
                    space.AddRange(add.Data);
                    break;
                case RunOp run:
                    space.AddRange(Enumerable.Repeat(run.Value, run.Count));
                    break;
                case CopyOp copy:
                    for (var i = 0; i < copy.Size; i++)
                    {
                        space.Add(space[(int)copy.Address + i]);
                    }

                    break;
            }
        }

        return [.. space.Skip(segment.Length)];
    }

    /// <summary>
    /// The patch of <paramref name="windows"/>, whose Adler-32 are those of their parts of the result on
    /// <paramref name="source"/>. <paramref name="compression"/> is the number of the secondary compressor announced
    /// (2: LZMA), <paramref name="application"/> the application header.
    /// </summary>
    public static byte[] Encode(
        byte[] source,
        IReadOnlyList<Window> windows,
        string? application = null,
        byte? compression = null,
        bool codeTable = false)
    {
        var patch = new List<byte> { 0xD6, 0xC3, 0xC4, 0x00 };
        var indicator = (byte)((compression is null ? 0 : 1) | (codeTable ? 2 : 0) | (application is null ? 0 : 4));
        patch.Add(indicator);
        if (compression is { } id)
        {
            patch.Add(id);
        }

        if (codeTable)
        {
            // A code table of its own: never read further
            patch.AddRange(VcdiffNumber(0));
        }

        if (application is not null)
        {
            var bytes = Encoding.UTF8.GetBytes(application);
            patch.AddRange(VcdiffNumber((ulong)bytes.Length));
            patch.AddRange(bytes);
        }

        var written = new List<byte>();
        var streams = new[] { new StoredXzStream(), new StoredXzStream(), new StoredXzStream() };
        foreach (var window in windows)
        {
            var part = Decode(source, written, window);
            patch.AddRange(EncodeWindow(window, part, streams));
            written.AddRange(part);
        }

        return [.. patch];
    }

    private static List<byte> EncodeWindow(Window window, byte[] part, StoredXzStream[] streams)
    {
        var segmentLength = window.Segment?.Length ?? 0;
        var data = new List<byte>();
        var instructions = new List<byte>();
        var addresses = new List<byte>();
        var cache = new AddressCache();
        long here = segmentLength;

        // Each instruction: its code, its size when the code has none, its data, its address
        var ops = window.Ops;
        for (var i = 0; i < ops.Count; i++)
        {
            var op = ops[i];
            var next = i + 1 < ops.Count ? ops[i + 1] : null;
            if (window.Combine && op is AddOp { Data.Length: >= 1 and <= 4 } add && next is CopyOp copy)
            {
                var mode = cache.Mode(copy.Address, here + add.Data.Length, copy.Mode);
                if (mode <= 5 && copy.Size is >= 4 and <= 6)
                {
                    instructions.Add((byte)(163 + (mode * 12) + ((add.Data.Length - 1) * 3) + (copy.Size - 4)));
                }
                else if (mode >= 6 && copy.Size == 4)
                {
                    instructions.Add((byte)(235 + ((mode - 6) * 4) + (add.Data.Length - 1)));
                }
                else
                {
                    mode = -1;
                }

                if (mode >= 0)
                {
                    data.AddRange(add.Data);
                    here += add.Data.Length;
                    addresses.AddRange(cache.Encode(copy.Address, here, mode));
                    here += copy.Size;
                    i++;
                    continue;
                }
            }

            if (window.Combine && op is CopyOp { Size: 4 } shortCopy && next is AddOp { Data.Length: 1 } single)
            {
                var mode = cache.Mode(shortCopy.Address, here, shortCopy.Mode);
                instructions.Add((byte)(247 + mode));
                addresses.AddRange(cache.Encode(shortCopy.Address, here, mode));
                here += 4;
                data.AddRange(single.Data);
                here += 1;
                i++;
                continue;
            }

            switch (op)
            {
                case AddOp add1:
                    if (add1.Data.Length <= 17)
                    {
                        instructions.Add((byte)(1 + add1.Data.Length));
                    }
                    else
                    {
                        instructions.Add(1);
                        instructions.AddRange(VcdiffNumber((ulong)add1.Data.Length));
                    }

                    data.AddRange(add1.Data);
                    here += add1.Data.Length;
                    break;

                case RunOp run:
                    instructions.Add(0);
                    instructions.AddRange(VcdiffNumber((ulong)run.Count));
                    data.Add(run.Value);
                    here += run.Count;
                    break;

                case CopyOp copy1:
                    var mode = cache.Mode(copy1.Address, here, copy1.Mode);
                    if (copy1.Size is >= 4 and <= 18)
                    {
                        instructions.Add((byte)(19 + (16 * mode) + (copy1.Size - 3)));
                    }
                    else
                    {
                        instructions.Add((byte)(19 + (16 * mode)));
                        instructions.AddRange(VcdiffNumber((ulong)copy1.Size));
                    }

                    addresses.AddRange(cache.Encode(copy1.Address, here, mode));
                    here += copy1.Size;
                    break;
            }
        }

        byte[] dataSection = [.. data];
        byte[] instructionSection = [.. instructions];
        byte[] addressSection = [.. addresses];
        byte deltaIndicator = 0;
        if (window.Compressed)
        {
            dataSection = streams[0].Section(dataSection);
            instructionSection = streams[1].Section(instructionSection);
            addressSection = streams[2].Section(addressSection);
            deltaIndicator = 7;
        }

        var delta = new List<byte>();
        delta.AddRange(VcdiffNumber((ulong)part.Length));
        delta.Add(deltaIndicator);
        delta.AddRange(VcdiffNumber((ulong)dataSection.Length));
        delta.AddRange(VcdiffNumber((ulong)instructionSection.Length));
        delta.AddRange(VcdiffNumber((ulong)addressSection.Length));
        if (window.Adler32)
        {
            var checksum = new byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(checksum, Adler32(part));
            delta.AddRange(checksum);
        }

        delta.AddRange(dataSection);
        delta.AddRange(instructionSection);
        delta.AddRange(addressSection);

        var bytes = new List<byte>();
        var segment = window.Segment;
        bytes.Add((byte)((segment is null ? 0 : segment.OfTarget ? 2 : 1) | (window.Adler32 ? 4 : 0)));
        if (segment is not null)
        {
            bytes.AddRange(VcdiffNumber((ulong)segment.Length));
            bytes.AddRange(VcdiffNumber((ulong)segment.Position));
        }

        bytes.AddRange(VcdiffNumber((ulong)delta.Count));
        bytes.AddRange(delta);
        return bytes;
    }

    /// <summary>The address cache of RFC 3284 §5.1: 4 near addresses, 3 × 256 same ones.</summary>
    private sealed class AddressCache
    {
        private readonly long[] _near = new long[4];
        private readonly long[] _same = new long[3 * 256];
        private int _next;

        /// <summary>The mode asked when it can encode the address, otherwise the one of the shortest encoding.</summary>
        public int Mode(long address, long here, int? asked)
        {
            if (asked is { } mode && CanEncode(address, here, mode))
            {
                return mode;
            }

            var best = 0;
            var bestLength = VcdiffNumber((ulong)address).Length;
            for (var m = 1; m <= 8; m++)
            {
                if (CanEncode(address, here, m) && EncodedLength(address, here, m) < bestLength)
                {
                    best = m;
                    bestLength = EncodedLength(address, here, m);
                }
            }

            return best;
        }

        private bool CanEncode(long address, long here, int mode) => mode switch
        {
            0 => true,
            1 => address <= here,
            <= 5 => address >= _near[mode - 2],
            _ => _same[((mode - 6) * 256) + (address % 256)] == address && (address % (3 * 256)) / 256 == mode - 6
        };

        private int EncodedLength(long address, long here, int mode) => mode switch
        {
            0 => VcdiffNumber((ulong)address).Length,
            1 => VcdiffNumber((ulong)(here - address)).Length,
            <= 5 => VcdiffNumber((ulong)(address - _near[mode - 2])).Length,
            _ => 1
        };

        /// <summary>The bytes of the address section for <paramref name="address"/> in <paramref name="mode"/>, cache updated.</summary>
        public byte[] Encode(long address, long here, int mode)
        {
            byte[] encoded = mode switch
            {
                0 => VcdiffNumber((ulong)address),
                1 => VcdiffNumber((ulong)(here - address)),
                <= 5 => VcdiffNumber((ulong)(address - _near[mode - 2])),
                _ => [(byte)(address % 256)]
            };
            _near[_next] = address;
            _next = (_next + 1) % 4;
            _same[address % (3 * 256)] = address;
            return encoded;
        }
    }

    /// <summary>
    /// One xz stream of a kind of section, as xdelta3 writes it across the windows: its header before the first section,
    /// then for each section its decompressed size and the next LZMA2 chunks, here stored ones, never finished.
    /// </summary>
    private sealed class StoredXzStream
    {
        private bool _headerWritten;
        private bool _started;

        public byte[] Section(byte[] data)
        {
            var section = new List<byte>(VcdiffNumber((ulong)data.Length));
            if (!_headerWritten)
            {
                section.AddRange(XzHeaders());
                _headerWritten = true;
            }

            for (var offset = 0; offset < data.Length; offset += 0x10000)
            {
                var length = Math.Min(0x10000, data.Length - offset);

                // 0x01: stored chunk that resets the dictionary, first of the stream; 0x02: stored chunk
                section.Add(_started ? (byte)0x02 : (byte)0x01);
                section.Add((byte)((length - 1) >> 8));
                section.Add((byte)((length - 1) & 0xFF));
                section.AddRange(data.AsSpan(offset, length).ToArray());
                _started = true;
            }

            return [.. section];
        }

        /// <summary>The header of an xz stream without check, then of a block of one LZMA2 filter.</summary>
        private static byte[] XzHeaders()
        {
            var header = new List<byte> { 0xFD, 0x37, 0x7A, 0x58, 0x5A, 0x00, 0x00, 0x00 };
            header.AddRange(LittleEndian(Crc32.HashToUInt32([0x00, 0x00])));
            byte[] block = [0x02, 0x00, 0x21, 0x01, 0x0C, 0x00, 0x00, 0x00];
            header.AddRange(block);
            header.AddRange(LittleEndian(Crc32.HashToUInt32(block)));
            return [.. header];
        }

        private static byte[] LittleEndian(uint value)
        {
            var bytes = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
            return bytes;
        }
    }

    /// <summary>A number of VCDIFF: base 128, big-endian, the high bit set on every byte but the last (RFC 3284 §2).</summary>
    public static byte[] VcdiffNumber(ulong value)
    {
        var bytes = new List<byte> { (byte)(value & 0x7F) };
        value >>= 7;
        while (value != 0)
        {
            bytes.Insert(0, (byte)((value & 0x7F) | 0x80));
            value >>= 7;
        }

        return [.. bytes];
    }

    /// <summary>Adler-32 (RFC 1950), written plainly.</summary>
    public static uint Adler32(byte[] data)
    {
        uint a = 1;
        uint b = 0;
        foreach (var x in data)
        {
            a = (a + x) % 65521;
            b = (b + a) % 65521;
        }

        return (b << 16) | a;
    }
}
