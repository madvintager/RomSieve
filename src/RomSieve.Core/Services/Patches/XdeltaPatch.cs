using System.Buffers.Binary;
using System.IO;
using System.Text;
using RomSieve.Core.Models;
using SharpCompress.Compressors.Xz;

namespace RomSieve.Core.Services;

/// <summary>
/// xdelta patches: VCDIFF (RFC 3284), as xdelta3 writes it. The rules, and their sources:
/// <list type="bullet">
/// <item>Signature <c>D6 C3 C4</c> and version <c>00</c>, then a header indicator: a secondary compressor (its number
/// follows), a code table of its own (refused), and an application header (xdelta3: a length, then
/// <c>target/compression/source/compression</c>, the names of the files the patch was made between) (RFC 3284 §4.1,
/// xdelta3 <c>VCD_APPHEADER</c>).</item>
/// <item>Then windows to the end of the patch, each a part of the result decoded on its own: an indicator (a segment of
/// the source, or of the result already written, that its copies read; an Adler-32 of the part of the result, an
/// xdelta3 extension), the length of the segment and its position, the length of the rest of the window, the length of
/// the part of the result, an indicator of the sections compressed, the lengths of the three sections (data,
/// instructions, addresses), the Adler-32 (4 bytes, big-endian), then the sections (RFC 3284 §4.2,4.3; xdelta3
/// <c>VCD_ADLER32</c>).</item>
/// <item>Numbers: base 128, big-endian, the high bit of each byte but the last set (RFC 3284 §2).</item>
/// <item>Instructions read from the default code table (RFC 3284 §5.6): ADD copies bytes of the data section, RUN
/// repeats one, COPY copies from the segment, then from the part of the result already decoded, which it may overlap
/// to repeat data. Addresses through the cache of 4 near and 3 × 256 same addresses, emptied at each window (RFC 3284
/// §5.1–5.3). A COPY may run from the segment into the result (xdelta3).</item>
/// <item>A compressed section (secondary compression of xdelta3): the size of the decompressed section, then the
/// compressed data. Only LZMA is read (xdelta3 <c>xdelta3-lzma.h</c>); DJW and FGK are refused. Each kind of section
/// (data, instructions, addresses) is one xz stream over the whole patch, flushed at the end of each section: only the
/// first section of a kind starts with the header of the stream, and the decompressor of each kind lives from the first
/// window to the last (xdelta3 <c>sec_stream_d</c>, <c>sec_stream_i</c>, <c>sec_stream_a</c>).</item>
/// <item>Every read stays within its section, its segment or what is decoded; every section is read to its end, every
/// part of the result to its length; the Adler-32 of a part is checked before it is written.</item>
/// </list>
/// The patch is read as a stream, window by window, never whole in memory (an xdelta of a disc may weigh hundreds of
/// megabytes): only a window and its sections are, <see cref="MaxWindowSize"/> each at most. VCDIFF does not tell the
/// size of the result before its windows: <see cref="ReadHeaderAsync"/> reads them all, without decoding them.
/// </summary>
internal static class XdeltaPatch
{
    /// <summary>Largest part of the result, segment of the result or section a window may hold, in bytes.</summary>
    public const int MaxWindowSize = 256 * 1024 * 1024;

    /// <summary>Largest application header read for the names it gives; a longer one is skipped.</summary>
    private const int MaxApplicationHeaderRead = 64 * 1024;

    private const int InstructionsPerCancellationCheck = 4096;

    private const byte HeaderSecondaryCompression = 0x01;
    private const byte HeaderCodeTable = 0x02;
    private const byte HeaderApplication = 0x04;

    private const byte WindowSource = 0x01;
    private const byte WindowTarget = 0x02;
    private const byte WindowAdler32 = 0x04;

    private const byte DataCompressed = 0x01;
    private const byte InstructionsCompressed = 0x02;
    private const byte AddressesCompressed = 0x04;

    private const byte CompressionDjw = 1;
    private const byte CompressionLzma = 2;
    private const byte CompressionFgk = 16;

    private const byte NoOperation = 0;
    private const byte Add = 1;
    private const byte Run = 2;
    private const byte Copy = 3;

    private const int NearCacheSize = 4;
    private const int SameCacheSize = 3;

    public static bool IsSignature(ReadOnlySpan<byte> start) => start.StartsWith((ReadOnlySpan<byte>)[0xD6, 0xC3, 0xC4, 0x00]);

    /// <summary>
    /// Reads the whole patch, its windows without their sections: the size of the result, the end of the furthest segment
    /// of the source (the smallest source the patch can apply to) and the name of the source, when the application
    /// header gives it.
    /// </summary>
    public static async Task<PatchHeader> ReadHeaderAsync(PatchStreamReader reader, CancellationToken cancellationToken)
    {
        var file = await ReadFileHeaderAsync(reader, cancellationToken).ConfigureAwait(false);
        long targetSize = 0;
        long? minSourceSize = null;
        while (await ReadWindowHeaderAsync(reader, file.Compression, targetSize, cancellationToken).ConfigureAwait(false) is { } window)
        {
            if ((window.Indicator & WindowSource) != 0)
            {
                minSourceSize = Math.Max(minSourceSize ?? 0, window.SegmentPosition + window.SegmentLength);
            }

            await reader.SkipAsync(window.SectionsLength, cancellationToken).ConfigureAwait(false);
            targetSize = AddTarget(targetSize, window.TargetLength);
        }

        return new PatchHeader(PatchFormat.Xdelta)
        {
            TargetSize = targetSize,
            MinSourceSize = minSourceSize,
            SourceName = file.SourceName
        };
    }

    public static async Task<PatchResult> ApplyAsync(
        PatchStreamReader reader,
        Stream source,
        long sourceOffset,
        long sourceLength,
        Stream target,
        CancellationToken cancellationToken)
    {
        var file = await ReadFileHeaderAsync(reader, cancellationToken).ConfigureAwait(false);

        // The copies read the source anywhere: its CRC32 is computed before, in one pass
        var sequential = new SequentialSource(source, sourceOffset, sourceLength);
        await sequential.DrainAsync(cancellationToken).ConfigureAwait(false);
        var sourceCrc = sequential.Crc32;

        var blocks = new SourceBlocks(source, sourceOffset, sourceLength);
        var output = new PatchOutput(target);
        var part = Array.Empty<byte>();
        using var dataStream = new SectionDecompressor();
        using var instructionStream = new SectionDecompressor();
        using var addressStream = new SectionDecompressor();
        while (await ReadWindowHeaderAsync(reader, file.Compression, output.Length, cancellationToken).ConfigureAwait(false) is { } window)
        {
            AddTarget(output.Length, window.TargetLength);
            var data = await ReadSectionAsync(reader, window.DataLength, (window.DeltaIndicator & DataCompressed) != 0 ? dataStream : null, cancellationToken).ConfigureAwait(false);
            var instructions = await ReadSectionAsync(reader, window.InstructionsLength, (window.DeltaIndicator & InstructionsCompressed) != 0 ? instructionStream : null, cancellationToken).ConfigureAwait(false);
            var addresses = await ReadSectionAsync(reader, window.AddressesLength, (window.DeltaIndicator & AddressesCompressed) != 0 ? addressStream : null, cancellationToken).ConfigureAwait(false);

            Segment segment;
            if ((window.Indicator & WindowSource) != 0)
            {
                if (window.SegmentPosition + window.SegmentLength > sourceLength)
                {
                    throw PatchErrors.OutOfBounds();
                }

                segment = new Segment(blocks, window.SegmentPosition, window.SegmentLength, null);
            }
            else if ((window.Indicator & WindowTarget) != 0)
            {
                // A segment of the result already written, read back once (rare: xdelta3 does not write one)
                if (window.SegmentLength > MaxWindowSize)
                {
                    throw PatchErrors.WindowTooLarge();
                }

                var written = new byte[window.SegmentLength];
                await output.ReadBackAsync(window.SegmentPosition, written, cancellationToken).ConfigureAwait(false);
                segment = new Segment(null, 0, written.Length, written);
            }
            else
            {
                segment = new Segment(null, 0, 0, null);
            }

            if (part.Length < window.TargetLength)
            {
                part = new byte[window.TargetLength];
            }

            await DecodeWindowAsync(window, data, instructions, addresses, segment, part, cancellationToken).ConfigureAwait(false);
            if (window.Adler32 is { } expected && Adler32(part.AsSpan(0, window.TargetLength)) is var actual && actual != expected)
            {
                throw PatchErrors.WindowChecksum(output.Length, expected, actual);
            }

            await output.WriteAsync(part.AsMemory(0, window.TargetLength), cancellationToken).ConfigureAwait(false);
        }

        var size = output.Length;
        var crc = await output.CompleteAsync(cancellationToken).ConfigureAwait(false);
        return new PatchResult(size, crc, sourceCrc);
    }

    // =========================================================================
    // Headers
    // =========================================================================

    /// <summary>What the header of the patch tells: its secondary compressor (0: none) and the name of its source.</summary>
    private readonly record struct FileHeader(byte Compression, string? SourceName);

    /// <summary>The header of a window, up to its sections.</summary>
    private readonly record struct WindowHeader(
        byte Indicator,
        long SegmentLength,
        long SegmentPosition,
        int TargetLength,
        byte DeltaIndicator,
        int DataLength,
        int InstructionsLength,
        int AddressesLength,
        uint? Adler32)
    {
        public long SectionsLength => (long)DataLength + InstructionsLength + AddressesLength;
    }

    private static async ValueTask<FileHeader> ReadFileHeaderAsync(PatchStreamReader reader, CancellationToken cancellationToken)
    {
        var signature = new byte[4];
        await reader.ReadExactlyAsync(signature, cancellationToken).ConfigureAwait(false);
        if (!IsSignature(signature))
        {
            throw PatchErrors.UnknownSignature();
        }

        var indicator = await reader.ReadRequiredByteAsync(cancellationToken).ConfigureAwait(false);
        if ((indicator & ~(HeaderSecondaryCompression | HeaderCodeTable | HeaderApplication)) != 0)
        {
            throw PatchErrors.Malformed();
        }

        byte compression = 0;
        if ((indicator & HeaderSecondaryCompression) != 0)
        {
            compression = await reader.ReadRequiredByteAsync(cancellationToken).ConfigureAwait(false);
        }

        if ((indicator & HeaderCodeTable) != 0)
        {
            throw PatchErrors.CodeTable();
        }

        string? sourceName = null;
        if ((indicator & HeaderApplication) != 0)
        {
            var length = await ReadNumberAsync(reader, cancellationToken).ConfigureAwait(false);
            if (length <= MaxApplicationHeaderRead)
            {
                var application = new byte[(int)length];
                await reader.ReadExactlyAsync(application, cancellationToken).ConfigureAwait(false);
                sourceName = SourceNameOf(application);
            }
            else
            {
                await reader.SkipAsync(length <= long.MaxValue ? (long)length : long.MaxValue, cancellationToken).ConfigureAwait(false);
            }
        }

        return new FileHeader(compression, sourceName);
    }

    /// <summary>
    /// The header of the next window, or <see langword="null"/> at the end of the patch. <paramref name="written"/> is the
    /// size of the result before it, which a segment of the result must stay within.
    /// </summary>
    private static async ValueTask<WindowHeader?> ReadWindowHeaderAsync(
        PatchStreamReader reader,
        byte compression,
        long written,
        CancellationToken cancellationToken)
    {
        var first = await reader.ReadByteAsync(cancellationToken).ConfigureAwait(false);
        if (first < 0)
        {
            return null;
        }

        var indicator = (byte)first;
        if ((indicator & ~(WindowSource | WindowTarget | WindowAdler32)) != 0
            || (indicator & (WindowSource | WindowTarget)) == (WindowSource | WindowTarget))
        {
            throw PatchErrors.Malformed();
        }

        long segmentLength = 0;
        long segmentPosition = 0;
        if ((indicator & (WindowSource | WindowTarget)) != 0)
        {
            segmentLength = await ReadSizeAsync(reader, cancellationToken).ConfigureAwait(false);
            segmentPosition = await ReadSizeAsync(reader, cancellationToken).ConfigureAwait(false);
            if ((indicator & WindowTarget) != 0 && segmentPosition + segmentLength > written)
            {
                throw PatchErrors.OutOfBounds();
            }
        }

        var deltaLength = await ReadNumberAsync(reader, cancellationToken).ConfigureAwait(false);
        var deltaStart = reader.Position;
        var targetLength = await ReadWindowNumberAsync(reader, cancellationToken).ConfigureAwait(false);
        var deltaIndicator = await reader.ReadRequiredByteAsync(cancellationToken).ConfigureAwait(false);
        if ((deltaIndicator & ~(DataCompressed | InstructionsCompressed | AddressesCompressed)) != 0)
        {
            throw PatchErrors.Malformed();
        }

        if (deltaIndicator != 0 && compression != CompressionLzma)
        {
            throw compression switch
            {
                0 => PatchErrors.Malformed(),
                CompressionDjw => PatchErrors.Compression("DJW"),
                CompressionFgk => PatchErrors.Compression("FGK"),
                _ => PatchErrors.Compression(compression.ToString(System.Globalization.CultureInfo.InvariantCulture))
            };
        }

        var dataLength = await ReadWindowNumberAsync(reader, cancellationToken).ConfigureAwait(false);
        var instructionsLength = await ReadWindowNumberAsync(reader, cancellationToken).ConfigureAwait(false);
        var addressesLength = await ReadWindowNumberAsync(reader, cancellationToken).ConfigureAwait(false);
        uint? adler32 = null;
        if ((indicator & WindowAdler32) != 0)
        {
            var checksum = new byte[4];
            await reader.ReadExactlyAsync(checksum, cancellationToken).ConfigureAwait(false);
            adler32 = BinaryPrimitives.ReadUInt32BigEndian(checksum);
        }

        var window = new WindowHeader(
            indicator,
            segmentLength,
            segmentPosition,
            targetLength,
            deltaIndicator,
            dataLength,
            instructionsLength,
            addressesLength,
            adler32);

        // The length of the window covers what follows it, to the end of its sections
        if ((ulong)(reader.Position - deltaStart) + (ulong)window.SectionsLength != deltaLength)
        {
            throw PatchErrors.Malformed();
        }

        return window;
    }

    /// <summary>
    /// The name of the source an application header of xdelta3 gives (<c>target/compression/source/compression</c>), the
    /// file name alone: without its folders, Windows or not, nor the hash some tools write after a <c>#</c>. Nothing for
    /// any other text (a description, <c>^*</c> and base 64, or a sentence).
    /// </summary>
    internal static string? SourceNameOf(ReadOnlySpan<byte> application)
    {
        string text;
        try
        {
            text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(application);
        }
        catch (DecoderFallbackException)
        {
            text = Encoding.Latin1.GetString(application);
        }

        if (text.StartsWith("^*", StringComparison.Ordinal) || text.Count(c => c == '/') < 3)
        {
            return null;
        }

        // Without the compression of the source, then its folders
        var source = text[..text.LastIndexOf('/')];
        var name = source[(source.LastIndexOfAny(['/', '\\']) + 1)..];
        var hash = name.LastIndexOf('#');
        if (hash > 0 && name.Length - hash - 1 >= 32 && !name.AsSpan(hash + 1).ContainsAnyExcept("0123456789abcdefABCDEF"))
        {
            name = name[..hash];
        }

        name = name.Trim();
        return name.Length > 0 && !name.Any(char.IsControl) ? name : null;
    }

    // =========================================================================
    // Sections and windows
    // =========================================================================

    /// <summary>
    /// A section of a window, decompressed by <paramref name="decompressor"/> when it is compressed: its size, then the
    /// next part of the xz stream of its kind (LZMA).
    /// </summary>
    private static async ValueTask<byte[]> ReadSectionAsync(
        PatchStreamReader reader,
        int length,
        SectionDecompressor? decompressor,
        CancellationToken cancellationToken)
    {
        var raw = new byte[length];
        await reader.ReadExactlyAsync(raw, cancellationToken).ConfigureAwait(false);
        if (decompressor is null)
        {
            return raw;
        }

        var position = 0;
        var size = ReadNumber(raw, ref position);
        if (size > MaxWindowSize)
        {
            throw PatchErrors.WindowTooLarge();
        }

        return decompressor.Decompress(raw.AsMemory(position), (int)size);
    }

    /// <summary>
    /// The xz stream of one kind of section, fed a section at a time: a section must give the bytes it announces from what
    /// was fed so far, never more (the stream is flushed at the end of each section).
    /// </summary>
    private sealed class SectionDecompressor : IDisposable
    {
        private readonly SectionInput _input = new();
        private XZStream? _stream;

        public byte[] Decompress(ReadOnlyMemory<byte> compressed, int size)
        {
            _input.Append(compressed);
            var section = new byte[size];
            try
            {
                _stream ??= new XZStream(_input);
                _stream.ReadExactly(section);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The decompressor refuses damaged data with exceptions of its own: the section cannot be read
                throw PatchErrors.CompressedSection();
            }

            return section;
        }

        public void Dispose() => _stream?.Dispose();
    }

    /// <summary>
    /// The compressed bytes of the sections of one kind, read by its decompressor as they come. Reading past what was fed
    /// is an error, never an end: the section did not hold what it announced.
    /// </summary>
    private sealed class SectionInput : Stream
    {
        private readonly Queue<ReadOnlyMemory<byte>> _parts = new();
        private ReadOnlyMemory<byte> _current;
        private long _position;

        public void Append(ReadOnlyMemory<byte> part)
        {
            if (!part.IsEmpty)
            {
                _parts.Enqueue(part);
            }
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => _position;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (buffer.IsEmpty)
            {
                return 0;
            }

            if (_current.IsEmpty && !_parts.TryDequeue(out _current))
            {
                throw PatchErrors.CompressedSection();
            }

            var n = Math.Min(buffer.Length, _current.Length);
            _current.Span[..n].CopyTo(buffer);
            _current = _current[n..];
            _position += n;
            return n;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>
    /// What the copies of a window read before the result: a segment of the source (<see cref="Blocks"/> from
    /// <see cref="Position"/>), of the result already written (<see cref="Bytes"/>), or nothing.
    /// </summary>
    private sealed record Segment(SourceBlocks? Blocks, long Position, long Length, byte[]? Bytes);

    /// <summary>One instruction of the code table: its type, its size (0: read after the code), the mode of a COPY.</summary>
    private readonly record struct Instruction(byte Type, byte Size, byte Mode);

    /// <summary>The default code table (RFC 3284 §5.6): the two instructions of each code.</summary>
    private static readonly (Instruction First, Instruction Second)[] CodeTable = BuildCodeTable();

    private static (Instruction, Instruction)[] BuildCodeTable()
    {
        var table = new (Instruction, Instruction)[256];
        var none = new Instruction(NoOperation, 0, 0);
        var code = 0;
        table[code++] = (new Instruction(Run, 0, 0), none);
        for (var size = 0; size <= 17; size++)
        {
            table[code++] = (new Instruction(Add, (byte)size, 0), none);
        }

        for (byte mode = 0; mode <= 8; mode++)
        {
            table[code++] = (new Instruction(Copy, 0, mode), none);
            for (var size = 4; size <= 18; size++)
            {
                table[code++] = (new Instruction(Copy, (byte)size, mode), none);
            }
        }

        for (byte mode = 0; mode <= 5; mode++)
        {
            for (var addSize = 1; addSize <= 4; addSize++)
            {
                for (var copySize = 4; copySize <= 6; copySize++)
                {
                    table[code++] = (new Instruction(Add, (byte)addSize, 0), new Instruction(Copy, (byte)copySize, mode));
                }
            }
        }

        for (byte mode = 6; mode <= 8; mode++)
        {
            for (var addSize = 1; addSize <= 4; addSize++)
            {
                table[code++] = (new Instruction(Add, (byte)addSize, 0), new Instruction(Copy, 4, mode));
            }
        }

        for (byte mode = 0; mode <= 8; mode++)
        {
            table[code++] = (new Instruction(Copy, 4, mode), new Instruction(Add, 1, 0));
        }

        return table;
    }

    /// <summary>The state of the decoding of one window: where each section and the part of the result stand.</summary>
    private sealed class WindowState(byte[] data, byte[] instructions, byte[] addresses, Segment segment, byte[] part, int targetLength)
    {
        public readonly byte[] Data = data;
        public readonly byte[] Instructions = instructions;
        public readonly byte[] Addresses = addresses;
        public readonly Segment Segment = segment;
        public readonly byte[] Part = part;
        public readonly int TargetLength = targetLength;
        public readonly long[] Near = new long[NearCacheSize];
        public readonly long[] Same = new long[SameCacheSize * 256];
        public int NextNear;
        public int DataPosition;
        public int InstructionPosition;
        public int AddressPosition;
        public int Here;
    }

    private static async ValueTask DecodeWindowAsync(
        WindowHeader window,
        byte[] data,
        byte[] instructions,
        byte[] addresses,
        Segment segment,
        byte[] part,
        CancellationToken cancellationToken)
    {
        var state = new WindowState(data, instructions, addresses, segment, part, window.TargetLength);
        var count = 0;
        while (state.InstructionPosition < instructions.Length)
        {
            if (++count % InstructionsPerCancellationCheck == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            var (first, second) = CodeTable[instructions[state.InstructionPosition++]];
            await ExecuteAsync(state, first, cancellationToken).ConfigureAwait(false);
            if (second.Type != NoOperation)
            {
                await ExecuteAsync(state, second, cancellationToken).ConfigureAwait(false);
            }
        }

        if (state.Here != window.TargetLength)
        {
            throw PatchErrors.Incomplete();
        }

        if (state.DataPosition != data.Length || state.AddressPosition != addresses.Length)
        {
            throw PatchErrors.TrailingData();
        }
    }

    private static async ValueTask ExecuteAsync(WindowState state, Instruction instruction, CancellationToken cancellationToken)
    {
        if (instruction.Type == NoOperation)
        {
            return;
        }

        var size = instruction.Size != 0 ? instruction.Size : ReadNumber(state.Instructions, ref state.InstructionPosition);
        if (size > (ulong)(state.TargetLength - state.Here))
        {
            throw PatchErrors.OutOfBounds();
        }

        var count = (int)size;
        switch (instruction.Type)
        {
            case Add:
                if (count > state.Data.Length - state.DataPosition)
                {
                    throw PatchErrors.Truncated();
                }

                Buffer.BlockCopy(state.Data, state.DataPosition, state.Part, state.Here, count);
                state.DataPosition += count;
                state.Here += count;
                break;

            case Run:
                if (state.DataPosition >= state.Data.Length)
                {
                    throw PatchErrors.Truncated();
                }

                state.Part.AsSpan(state.Here, count).Fill(state.Data[state.DataPosition++]);
                state.Here += count;
                break;

            default:
                var address = DecodeAddress(state, instruction.Mode);
                await CopyAsync(state, address, count, cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>
    /// The address of a COPY in the space of the segment followed by the part of the result (RFC 3284 §5.3), before the
    /// current position; the cache is updated with it.
    /// </summary>
    private static long DecodeAddress(WindowState state, byte mode)
    {
        var here = state.Segment.Length + state.Here;
        long address;
        switch (mode)
        {
            case 0:
                address = ToAddress(ReadNumber(state.Addresses, ref state.AddressPosition));
                break;

            case 1:
                var back = ReadNumber(state.Addresses, ref state.AddressPosition);
                address = back <= (ulong)here ? here - (long)back : throw PatchErrors.OutOfBounds();
                break;

            case < 2 + NearCacheSize:
                address = state.Near[mode - 2] + ToAddress(ReadNumber(state.Addresses, ref state.AddressPosition));
                break;

            default:
                if (state.AddressPosition >= state.Addresses.Length)
                {
                    throw PatchErrors.Truncated();
                }

                address = state.Same[((mode - 2 - NearCacheSize) * 256) + state.Addresses[state.AddressPosition++]];
                break;
        }

        if (address < 0 || address >= here)
        {
            throw PatchErrors.OutOfBounds();
        }

        state.Near[state.NextNear] = address;
        state.NextNear = (state.NextNear + 1) % NearCacheSize;
        state.Same[address % (SameCacheSize * 256)] = address;
        return address;
    }

    private static long ToAddress(ulong value) => value <= (ulong)long.MaxValue / 2 ? (long)value : throw PatchErrors.OutOfBounds();

    /// <summary>
    /// Copies <paramref name="count"/> bytes from <paramref name="address"/>: from the segment while it lasts, then from the
    /// part of the result, byte after byte where the copy overlaps what it writes (the bytes repeat).
    /// </summary>
    private static async ValueTask CopyAsync(WindowState state, long address, int count, CancellationToken cancellationToken)
    {
        var segment = state.Segment;
        if (address < segment.Length)
        {
            var fromSegment = (int)Math.Min(count, segment.Length - address);
            if (segment.Bytes is { } bytes)
            {
                Buffer.BlockCopy(bytes, (int)address, state.Part, state.Here, fromSegment);
            }
            else
            {
                await segment.Blocks!.CopyAsync(segment.Position + address, state.Part, state.Here, fromSegment, cancellationToken).ConfigureAwait(false);
            }

            state.Here += fromSegment;
            address += fromSegment;
            count -= fromSegment;
        }

        if (count == 0)
        {
            return;
        }

        var from = (int)(address - segment.Length);
        if (from + count <= state.Here)
        {
            Buffer.BlockCopy(state.Part, from, state.Part, state.Here, count);
        }
        else
        {
            for (var i = 0; i < count; i++)
            {
                state.Part[state.Here + i] = state.Part[from + i];
            }
        }

        state.Here += count;
    }

    // =========================================================================
    // Numbers and checksums
    // =========================================================================

    /// <summary>Most bytes a number may take: 64 bits, 7 by byte.</summary>
    private const int MaxNumberLength = 10;

    /// <summary>A number of a section (RFC 3284 §2); reading past its end refuses the patch as truncated.</summary>
    private static ulong ReadNumber(ReadOnlySpan<byte> data, ref int position)
    {
        ulong value = 0;
        for (var length = 0; length < MaxNumberLength; length++)
        {
            if (position >= data.Length)
            {
                throw PatchErrors.Truncated();
            }

            var x = data[position++];
            if (value > ulong.MaxValue >> 7)
            {
                throw PatchErrors.NumberOverflow();
            }

            value = (value << 7) | (uint)(x & 0x7f);
            if ((x & 0x80) == 0)
            {
                return value;
            }
        }

        throw PatchErrors.NumberOverflow();
    }

    private static async ValueTask<ulong> ReadNumberAsync(PatchStreamReader reader, CancellationToken cancellationToken)
    {
        ulong value = 0;
        for (var length = 0; length < MaxNumberLength; length++)
        {
            var x = await reader.ReadRequiredByteAsync(cancellationToken).ConfigureAwait(false);
            if (value > ulong.MaxValue >> 7)
            {
                throw PatchErrors.NumberOverflow();
            }

            value = (value << 7) | (uint)(x & 0x7f);
            if ((x & 0x80) == 0)
            {
                return value;
            }
        }

        throw PatchErrors.NumberOverflow();
    }

    /// <summary>A size of a segment, refused beyond <see cref="PatchService.MaxTargetSize"/>.</summary>
    private static async ValueTask<long> ReadSizeAsync(PatchStreamReader reader, CancellationToken cancellationToken)
    {
        var size = await ReadNumberAsync(reader, cancellationToken).ConfigureAwait(false);
        return size <= (ulong)PatchService.MaxTargetSize ? (long)size : throw PatchErrors.TargetTooLarge(size);
    }

    /// <summary>A length of a window or of a section, refused beyond <see cref="MaxWindowSize"/>.</summary>
    private static async ValueTask<int> ReadWindowNumberAsync(PatchStreamReader reader, CancellationToken cancellationToken)
    {
        var size = await ReadNumberAsync(reader, cancellationToken).ConfigureAwait(false);
        return size <= MaxWindowSize ? (int)size : throw PatchErrors.WindowTooLarge();
    }

    /// <summary>The size of the result once a window is added, refused beyond <see cref="PatchService.MaxTargetSize"/>.</summary>
    private static long AddTarget(long written, int windowLength)
    {
        var size = written + windowLength;
        return size <= PatchService.MaxTargetSize ? size : throw PatchErrors.TargetTooLarge((ulong)size);
    }

    /// <summary>Adler-32 (RFC 1950), as xdelta3 records it for each window.</summary>
    internal static uint Adler32(ReadOnlySpan<byte> data)
    {
        const uint Modulus = 65521;
        const int Chunk = 5552;
        uint a = 1;
        uint b = 0;
        while (!data.IsEmpty)
        {
            var n = Math.Min(data.Length, Chunk);
            foreach (var x in data[..n])
            {
                a += x;
                b += a;
            }

            a %= Modulus;
            b %= Modulus;
            data = data[n..];
        }

        return (b << 16) | a;
    }
}
