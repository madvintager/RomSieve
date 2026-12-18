using System.Buffers.Binary;
using System.IO;
using System.IO.Hashing;
using System.Security.Cryptography;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>The refusals of a patch, as structured messages (<c>patch.error_*</c>).</summary>
internal static class PatchErrors
{
    public static PatchException Truncated() => new(LocalizedMessage.Create("patch.error_truncated"));

    public static PatchException UnknownSignature() => new(LocalizedMessage.Create("patch.error_signature"));

    public static PatchException NumberOverflow() => new(LocalizedMessage.Create("patch.error_number_overflow"));

    public static PatchException OutOfBounds() => new(LocalizedMessage.Create("patch.error_out_of_bounds"));

    public static PatchException TrailingData() => new(LocalizedMessage.Create("patch.error_trailing_data"));

    public static PatchException Incomplete() => new(LocalizedMessage.Create("patch.error_incomplete"));

    public static PatchException PatchTooLarge() => PatchTooLarge(PatchService.MaxPatchSize);

    /// <summary>A patch larger than <paramref name="max"/> bytes, the largest its format is read up to.</summary>
    public static PatchException PatchTooLarge(long max) =>
        new(LocalizedMessage.Create("patch.error_patch_too_large", ("max", max / (1024 * 1024))));

    /// <summary>A patch whose structure is not that of its format (an indicator, a length that does not add up).</summary>
    public static PatchException Malformed() => new(LocalizedMessage.Create("patch.error_malformed"));

    /// <summary>An xdelta whose code table is not the default one of VCDIFF.</summary>
    public static PatchException CodeTable() => new(LocalizedMessage.Create("patch.error_code_table"));

    /// <summary>An xdelta compressed by a secondary compressor RomSieve does not read (DJW, FGK, another).</summary>
    public static PatchException Compression(string compression) =>
        new(LocalizedMessage.Create("patch.error_compression", ("compression", compression)));

    /// <summary>A compressed section of an xdelta that cannot be decompressed to the size it announces.</summary>
    public static PatchException CompressedSection() => new(LocalizedMessage.Create("patch.error_compressed_section"));

    /// <summary>A window of an xdelta larger than <see cref="XdeltaPatch.MaxWindowSize"/>.</summary>
    public static PatchException WindowTooLarge() =>
        new(LocalizedMessage.Create("patch.error_window_too_large", ("max", XdeltaPatch.MaxWindowSize / (1024 * 1024))));

    /// <summary>
    /// A window of the result whose Adler-32 is not the one the xdelta records: most often, the source is not the file the
    /// patch was made from.
    /// </summary>
    public static PatchException WindowChecksum(long offset, uint expected, uint actual) =>
        new(LocalizedMessage.Create(
            "patch.error_window_checksum",
            ("offset", offset),
            ("expected", FormatCrc(expected)),
            ("actual", FormatCrc(actual))));

    public static PatchException TargetTooLarge(ulong size) =>
        new(LocalizedMessage.Create("patch.error_target_too_large", ("size", size), ("max", PatchService.MaxTargetSize / (1024 * 1024 * 1024))));

    public static PatchException PatchCrc(uint expected, uint actual) =>
        new(LocalizedMessage.Create("patch.error_patch_crc", ("expected", FormatCrc(expected)), ("actual", FormatCrc(actual))));

    public static PatchException SourceSize(long expected, long actual) =>
        new(LocalizedMessage.Create("patch.error_source_size", ("expected", expected), ("actual", actual)));

    public static PatchException SourceCrc(uint expected, uint actual) =>
        new(LocalizedMessage.Create("patch.error_source_crc", ("expected", FormatCrc(expected)), ("actual", FormatCrc(actual))));

    /// <summary>The source does not hold, at <paramref name="offset"/>, the validation block of a PPF: it is another file.</summary>
    public static PatchException ValidationBlock(long offset) =>
        new(LocalizedMessage.Create("patch.error_validation_block", ("offset", offset)));

    /// <summary>The source does not hold the bytes a record of a PPF replaces (its undo data): it is another file.</summary>
    public static PatchException UndoData(long offset) =>
        new(LocalizedMessage.Create("patch.error_undo_data", ("offset", offset)));

    /// <summary>The copier header of the origin, written back in front of the result, is not the one it had when matched.</summary>
    public static PatchException HeaderChanged() => new(LocalizedMessage.Create("patch.error_header_changed"));

    public static PatchException TargetCrc(uint expected, uint actual) =>
        new(LocalizedMessage.Create("patch.error_target_crc", ("expected", FormatCrc(expected)), ("actual", FormatCrc(actual))));

    /// <summary>A CRC32 as RomSieve writes it everywhere: 8 lowercase hexadecimal digits.</summary>
    public static string FormatCrc(uint crc) => crc.ToString("x8", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// Reads a patch held in memory, up to a limit (the start of the footer of a UPS or a BPS): bytes, slices and the
/// variable-length numbers of UPS and BPS. Reading past the limit refuses the patch as truncated.
/// </summary>
internal sealed class PatchCursor(ReadOnlyMemory<byte> data, int position, int limit)
{
    private int _position = position;

    public ReadOnlyMemory<byte> Data { get; } = data;

    public int Position => _position;

    public int Limit { get; } = limit;

    public bool AtLimit => _position >= Limit;

    public byte ReadByte() => _position < Limit ? Data.Span[_position++] : throw PatchErrors.Truncated();

    public ReadOnlyMemory<byte> Read(long count)
    {
        if (count < 0 || count > Limit - _position)
        {
            throw PatchErrors.Truncated();
        }

        var slice = Data.Slice(_position, (int)count);
        _position += (int)count;
        return slice;
    }

    public ulong ReadNumber() => PatchNumbers.Read(Data.Span, ref _position, Limit);

    /// <summary>
    /// A relative offset of BPS added to <paramref name="current"/>: the low bit is the sign, the others the magnitude
    /// (<c>bps_spec</c>). The result must stay within <c>[0, <paramref name="upper"/>]</c>.
    /// </summary>
    public long ReadRelativeOffset(long current, long upper)
    {
        var encoded = ReadNumber();
        var magnitude = encoded >> 1;
        if ((encoded & 1) != 0)
        {
            return magnitude <= (ulong)current ? current - (long)magnitude : throw PatchErrors.OutOfBounds();
        }

        return magnitude <= (ulong)(upper - current) ? current + (long)magnitude : throw PatchErrors.OutOfBounds();
    }
}

/// <summary>The variable-length numbers of UPS and BPS.</summary>
internal static class PatchNumbers
{
    /// <summary>
    /// A variable-length number (byuu's <c>bps_spec</c> and <c>ups-spec</c>): 7 bits per byte, the last byte marked by
    /// its high bit, and one added at each continuation so that every value has a single encoding. The specification
    /// works with 64-bit integers and sets no maximum: a number that does not fit in 64 bits refuses the patch, as Flips
    /// does (<c>try_shift</c>, <c>try_add</c>). Reading past <paramref name="limit"/> refuses it as truncated.
    /// </summary>
    public static ulong Read(ReadOnlySpan<byte> data, ref int position, int limit)
    {
        ulong value = 0;
        ulong shift = 1;
        try
        {
            while (true)
            {
                if (position >= limit)
                {
                    throw PatchErrors.Truncated();
                }

                var x = data[position++];
                checked
                {
                    value += (ulong)(x & 0x7f) * shift;
                    if ((x & 0x80) != 0)
                    {
                        return value;
                    }

                    shift *= 128;
                    value += shift;
                }
            }
        }
        catch (OverflowException)
        {
            throw PatchErrors.NumberOverflow();
        }
    }

    /// <summary>A size (of a source or of a result), refused beyond <see cref="PatchService.MaxTargetSize"/>.</summary>
    public static long ReadSize(ReadOnlySpan<byte> data, ref int position, int limit)
    {
        var size = Read(data, ref position, limit);
        return size <= (ulong)PatchService.MaxTargetSize ? (long)size : throw PatchErrors.TargetTooLarge(size);
    }
}

/// <summary>
/// The footer shared by UPS and BPS: CRC32 of the source, of the result and of the patch, little-endian (Flips;
/// the specifications do not say). The CRC32 of the patch covers every byte before it, and is checked here.
/// </summary>
internal readonly record struct PatchFooter(uint SourceCrc32, uint TargetCrc32, uint PatchCrc32)
{
    public const int Size = 12;

    public static PatchFooter ReadAndCheck(ReadOnlySpan<byte> patch)
    {
        var footer = new PatchFooter(
            BinaryPrimitives.ReadUInt32LittleEndian(patch[^12..]),
            BinaryPrimitives.ReadUInt32LittleEndian(patch[^8..]),
            BinaryPrimitives.ReadUInt32LittleEndian(patch[^4..]));
        var actual = Crc32.HashToUInt32(patch[..^4]);
        return actual == footer.PatchCrc32 ? footer : throw PatchErrors.PatchCrc(footer.PatchCrc32, actual);
    }
}

/// <summary>
/// Reads the source of a patch from start to end, in blocks, computing its CRC32: the bytes after its end read as
/// zeros where a format says so (UPS).
/// </summary>
internal sealed class SequentialSource
{
    private const int BufferSize = 64 * 1024;

    private readonly Stream _stream;
    private readonly byte[] _buffer = new byte[BufferSize];
    private readonly Crc32 _crc = new();
    private long _remaining;
    private int _start;
    private int _count;

    public SequentialSource(Stream stream, long offset, long length)
    {
        _stream = stream;
        _remaining = length;
        stream.Seek(offset, SeekOrigin.Begin);
    }

    /// <summary>CRC32 of the bytes read so far: of the whole source once <see cref="DrainAsync"/> has run.</summary>
    public uint Crc32 => _crc.GetCurrentHashAsUInt32();

    /// <summary>The next byte of the source, or -1 after its end.</summary>
    public ValueTask<int> ReadByteAsync(CancellationToken cancellationToken) =>
        _start < _count ? ValueTask.FromResult<int>(_buffer[_start++]) : RefillThenReadAsync(cancellationToken);

    private async ValueTask<int> RefillThenReadAsync(CancellationToken cancellationToken) =>
        await RefillAsync(cancellationToken).ConfigureAwait(false) ? _buffer[_start++] : -1;

    /// <summary>Fills <paramref name="destination"/> as far as the source goes; returns the number of bytes read.</summary>
    public async ValueTask<int> ReadAsync(Memory<byte> destination, CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < destination.Length)
        {
            if (_start == _count && !await RefillAsync(cancellationToken).ConfigureAwait(false))
            {
                break;
            }

            var n = Math.Min(destination.Length - total, _count - _start);
            _buffer.AsMemory(_start, n).CopyTo(destination[total..]);
            _start += n;
            total += n;
        }

        return total;
    }

    /// <summary>Reads what remains of the source, for its CRC32.</summary>
    public async ValueTask DrainAsync(CancellationToken cancellationToken)
    {
        _start = _count;
        while (await RefillAsync(cancellationToken).ConfigureAwait(false))
        {
            _start = _count;
        }
    }

    private async ValueTask<bool> RefillAsync(CancellationToken cancellationToken)
    {
        if (_remaining == 0)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var wanted = (int)Math.Min(BufferSize, _remaining);
        await _stream.ReadExactlyAsync(_buffer.AsMemory(0, wanted), cancellationToken).ConfigureAwait(false);
        _crc.Append(_buffer.AsSpan(0, wanted));
        _remaining -= wanted;
        _start = 0;
        _count = wanted;
        return true;
    }
}

/// <summary>
/// The result of a patch made of records written anywhere over a copy of its source (IPS, PPF): the copy first, and the
/// CRC32 of the result last, read back since the records follow no order.
/// </summary>
internal static class RecordPatches
{
    private const int BufferSize = 64 * 1024;

    /// <summary>
    /// Writes the source, then zeros up to <paramref name="size"/>, written rather than left to the file system. Returns
    /// the CRC32 of the source.
    /// </summary>
    public static async Task<uint> CopySourceAsync(
        Stream source,
        long sourceOffset,
        long sourceLength,
        long size,
        Stream target,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[BufferSize];
        var reader = new SequentialSource(source, sourceOffset, sourceLength);
        int read;
        while ((read = await reader.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }

        Array.Clear(buffer);
        for (var remaining = size - sourceLength; remaining > 0;)
        {
            var n = (int)Math.Min(remaining, buffer.Length);
            await target.WriteAsync(buffer.AsMemory(0, n), cancellationToken).ConfigureAwait(false);
            remaining -= n;
        }

        return reader.Crc32;
    }

    /// <summary>The CRC32 of the <paramref name="size"/> bytes written from <paramref name="origin"/>.</summary>
    public static async Task<uint> ReadBackAsync(Stream target, long origin, long size, CancellationToken cancellationToken)
    {
        await target.FlushAsync(cancellationToken).ConfigureAwait(false);
        target.Seek(origin, SeekOrigin.Begin);
        var buffer = new byte[BufferSize];
        var crc = new Crc32();
        for (var remaining = size; remaining > 0;)
        {
            var n = (int)Math.Min(remaining, buffer.Length);
            await target.ReadExactlyAsync(buffer.AsMemory(0, n), cancellationToken).ConfigureAwait(false);
            crc.Append(buffer.AsSpan(0, n));
            remaining -= n;
        }

        return crc.GetCurrentHashAsUInt32();
    }
}

/// <summary>
/// Writes the result of a patch in order, through a buffer of 1 MiB, computing its CRC32, and reads back what it has
/// already written (a BPS <c>TargetCopy</c>): from the buffer when it is still there, otherwise from the stream.
/// </summary>
internal sealed class PatchOutput
{
    private const int BufferSize = 1024 * 1024;

    private readonly Stream _stream;
    private readonly long _origin;
    private readonly byte[] _buffer = new byte[BufferSize];
    private readonly Crc32 _crc = new();
    private int _count;
    private long _flushed;

    public PatchOutput(Stream stream)
    {
        _stream = stream;
        _origin = stream.Position;
    }

    /// <summary>Number of bytes written so far.</summary>
    public long Length => _flushed + _count;

    public ValueTask WriteByteAsync(byte value, CancellationToken cancellationToken)
    {
        if (_count == BufferSize)
        {
            return FlushThenWriteAsync(value, cancellationToken);
        }

        _buffer[_count++] = value;
        return ValueTask.CompletedTask;
    }

    private async ValueTask FlushThenWriteAsync(byte value, CancellationToken cancellationToken)
    {
        await FlushAsync(cancellationToken).ConfigureAwait(false);
        _buffer[_count++] = value;
    }

    public async ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        while (!data.IsEmpty)
        {
            if (_count == BufferSize)
            {
                await FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            var n = Math.Min(data.Length, BufferSize - _count);
            data[..n].CopyTo(_buffer.AsMemory(_count));
            _count += n;
            data = data[n..];
        }
    }

    /// <summary>Copies into <paramref name="destination"/> what was written from <paramref name="position"/> on.</summary>
    public async ValueTask ReadBackAsync(long position, Memory<byte> destination, CancellationToken cancellationToken)
    {
        if (position >= _flushed)
        {
            _buffer.AsMemory((int)(position - _flushed), destination.Length).CopyTo(destination);
            return;
        }

        await FlushAsync(cancellationToken).ConfigureAwait(false);
        _stream.Seek(_origin + position, SeekOrigin.Begin);
        await _stream.ReadExactlyAsync(destination, cancellationToken).ConfigureAwait(false);
        _stream.Seek(_origin + _flushed, SeekOrigin.Begin);
    }

    /// <summary>Writes what the buffer holds, and gives the CRC32 of the whole result.</summary>
    public async ValueTask<uint> CompleteAsync(CancellationToken cancellationToken)
    {
        await FlushAsync(cancellationToken).ConfigureAwait(false);
        await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        return _crc.GetCurrentHashAsUInt32();
    }

    private async ValueTask FlushAsync(CancellationToken cancellationToken)
    {
        if (_count == 0)
        {
            return;
        }

        cancellationToken.ThrowIfCancellationRequested();
        _crc.Append(_buffer.AsSpan(0, _count));
        await _stream.WriteAsync(_buffer.AsMemory(0, _count), cancellationToken).ConfigureAwait(false);
        _flushed += _count;
        _count = 0;
    }
}

/// <summary>
/// A source read with other first bytes than those of its file: an origin under the old iNES 1.0 header a patch was made
/// for (<see cref="Models.PatchedVersion.UsesOldInesHeader"/>). Read only; the rest of the file is read as it is.
/// </summary>
internal sealed class HeaderOverlayStream(Stream inner, byte[] header) : Stream
{
    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;
    public override long Length => inner.Length;

    public override long Position
    {
        get => inner.Position;
        set => inner.Position = value;
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var start = inner.Position;
        var read = inner.Read(buffer);
        Overlay(buffer[..read], start);
        return read;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var start = inner.Position;
        var read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        Overlay(buffer.Span[..read], start);
        return read;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    /// <summary>Puts the bytes of the header over those read from <paramref name="start"/> that it covers.</summary>
    private void Overlay(Span<byte> read, long start)
    {
        if (start >= header.Length || read.IsEmpty)
        {
            return;
        }

        var count = (int)Math.Min(read.Length, header.Length - start);
        header.AsSpan((int)start, count).CopyTo(read);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            inner.Dispose();
        }

        base.Dispose(disposing);
    }

    public override async ValueTask DisposeAsync()
    {
        await inner.DisposeAsync().ConfigureAwait(false);
        await base.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>
/// Reads a patch from a stream, from its start to its end, through a buffer: the formats read in a stream (xdelta,
/// which may weigh hundreds of megabytes) and the first bytes of any patch, to choose how it is read. Never seeks: the
/// stream may be the member of an archive. Reading past the end refuses the patch as truncated, and reading more than
/// its limit as too large.
/// </summary>
internal sealed class PatchStreamReader(Stream stream, long maxLength)
{
    private const int BufferSize = 64 * 1024;

    private readonly byte[] _buffer = new byte[BufferSize];
    private int _start;
    private int _count;
    private long _read;
    private bool _ended;

    /// <summary>Number of bytes of the patch consumed so far.</summary>
    public long Position => _read - (_count - _start);

    /// <summary>
    /// Copies the next bytes of the patch into <paramref name="destination"/> (at most <see cref="BufferSize"/>) without
    /// consuming them; returns the number copied, fewer at the end of the patch.
    /// </summary>
    public async ValueTask<int> PeekAsync(Memory<byte> destination, CancellationToken cancellationToken)
    {
        var wanted = Math.Min(destination.Length, BufferSize);
        while (_count - _start < wanted && await FillAsync(cancellationToken).ConfigureAwait(false))
        {
        }

        var available = Math.Min(wanted, _count - _start);
        _buffer.AsMemory(_start, available).CopyTo(destination);
        return available;
    }

    /// <summary>The next byte of the patch, or -1 at its end.</summary>
    public ValueTask<int> ReadByteAsync(CancellationToken cancellationToken) =>
        _start < _count ? ValueTask.FromResult<int>(_buffer[_start++]) : FillThenReadByteAsync(cancellationToken);

    private async ValueTask<int> FillThenReadByteAsync(CancellationToken cancellationToken) =>
        await FillAsync(cancellationToken).ConfigureAwait(false) ? _buffer[_start++] : -1;

    /// <summary>The next byte of the patch, which must have one.</summary>
    public async ValueTask<byte> ReadRequiredByteAsync(CancellationToken cancellationToken)
    {
        var value = await ReadByteAsync(cancellationToken).ConfigureAwait(false);
        return value >= 0 ? (byte)value : throw PatchErrors.Truncated();
    }

    /// <summary>Fills <paramref name="destination"/> with the next bytes of the patch, which must have them.</summary>
    public async ValueTask ReadExactlyAsync(Memory<byte> destination, CancellationToken cancellationToken)
    {
        while (!destination.IsEmpty)
        {
            if (_start == _count && !await FillAsync(cancellationToken).ConfigureAwait(false))
            {
                throw PatchErrors.Truncated();
            }

            var n = Math.Min(destination.Length, _count - _start);
            _buffer.AsMemory(_start, n).CopyTo(destination);
            _start += n;
            destination = destination[n..];
        }
    }

    /// <summary>Passes the next <paramref name="count"/> bytes of the patch, which must have them.</summary>
    public async ValueTask SkipAsync(long count, CancellationToken cancellationToken)
    {
        while (count > 0)
        {
            if (_start == _count && !await FillAsync(cancellationToken).ConfigureAwait(false))
            {
                throw PatchErrors.Truncated();
            }

            var n = (int)Math.Min(count, _count - _start);
            _start += n;
            count -= n;
        }
    }

    /// <summary>What remains of the patch, refused beyond <paramref name="max"/> bytes before reading past them.</summary>
    public async Task<byte[]> ReadToEndAsync(int max, CancellationToken cancellationToken)
    {
        using var memory = new MemoryStream();
        while (_start < _count || await FillAsync(cancellationToken).ConfigureAwait(false))
        {
            if (memory.Length + (_count - _start) > max)
            {
                throw PatchErrors.PatchTooLarge(max);
            }

            memory.Write(_buffer, _start, _count - _start);
            _start = _count;
        }

        return memory.ToArray();
    }

    /// <summary>Reads more of the stream after what the buffer still holds; <see langword="false"/> at its end.</summary>
    private async ValueTask<bool> FillAsync(CancellationToken cancellationToken)
    {
        if (_ended)
        {
            return false;
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (_start > 0)
        {
            _buffer.AsSpan(_start, _count - _start).CopyTo(_buffer);
            _count -= _start;
            _start = 0;
        }

        var read = await stream.ReadAsync(_buffer.AsMemory(_count), cancellationToken).ConfigureAwait(false);
        if (read == 0)
        {
            _ended = true;
            return false;
        }

        // The size announced for an archive member may be false: the limit holds while reading
        _read += read;
        if (_read > maxLength)
        {
            throw PatchErrors.PatchTooLarge(maxLength);
        }

        _count += read;
        return true;
    }
}

/// <summary>
/// A patch read through, in one pass, by whatever reads it (its header), while its key is computed
/// (<see cref="PatchKey.OfAsync"/> gives the same) and its first bytes kept. Read only, forward only;
/// <see cref="DrainAsync"/> reads what the reader left, so that the key covers the whole patch.
/// </summary>
internal sealed class KeyingStream(Stream inner, int startLength) : Stream
{
    private readonly IncrementalHash _sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
    private readonly byte[] _start = new byte[startLength];
    private int _startCount;
    private long _length;

    /// <summary>The first bytes of the patch, as many as it has up to the length asked.</summary>
    public ReadOnlySpan<byte> Start => _start.AsSpan(0, _startCount);

    /// <summary>The key of the patch, once <see cref="DrainAsync"/> has read it to its end.</summary>
    public PatchKey Key => new(Convert.ToHexStringLower(_sha1.GetCurrentHash()), _length);

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => _length;
        set => throw new NotSupportedException();
    }

    /// <summary>Reads what remains of the patch, for its key.</summary>
    public async Task DrainAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        while (await ReadAsync(buffer, cancellationToken).ConfigureAwait(false) > 0)
        {
        }
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        var read = inner.Read(buffer);
        Take(buffer[..read]);
        return read;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        Take(buffer.Span[..read]);
        return read;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    private void Take(ReadOnlySpan<byte> read)
    {
        if (_startCount < _start.Length)
        {
            var taken = Math.Min(read.Length, _start.Length - _startCount);
            read[..taken].CopyTo(_start.AsSpan(_startCount));
            _startCount += taken;
        }

        _sha1.AppendData(read);
        _length += read.Length;
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _sha1.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>
/// Reads the source of a patch anywhere, through a cache of blocks of 1 MiB: the copies of an xdelta read its source in
/// a segment that may span a gigabyte, mostly forward, sometimes back. Positions are relative to the start of the data
/// the patch applies to; the caller keeps them within its length.
/// </summary>
internal sealed class SourceBlocks(Stream source, long offset, long length)
{
    private const int BlockSize = 1024 * 1024;
    private const int BlockCount = 16;

    private readonly byte[]?[] _blocks = new byte[BlockCount][];
    private readonly long[] _indexes = [.. Enumerable.Repeat(-1L, BlockCount)];
    private readonly int[] _lengths = new int[BlockCount];
    private readonly long[] _used = new long[BlockCount];
    private long _clock;

    /// <summary>Copies <paramref name="count"/> bytes of the source from <paramref name="position"/>.</summary>
    public async ValueTask CopyAsync(long position, byte[] destination, int destinationOffset, int count, CancellationToken cancellationToken)
    {
        while (count > 0)
        {
            var index = position / BlockSize;
            var slot = Array.IndexOf(_indexes, index);
            if (slot < 0)
            {
                slot = await LoadAsync(index, cancellationToken).ConfigureAwait(false);
            }

            _used[slot] = ++_clock;
            var within = (int)(position - index * BlockSize);
            var n = Math.Min(count, _lengths[slot] - within);
            if (n <= 0)
            {
                throw PatchErrors.OutOfBounds();
            }

            Buffer.BlockCopy(_blocks[slot]!, within, destination, destinationOffset, n);
            position += n;
            destinationOffset += n;
            count -= n;
        }
    }

    /// <summary>Reads a block into the slot least recently used.</summary>
    private async ValueTask<int> LoadAsync(long index, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var slot = 0;
        for (var i = 1; i < BlockCount; i++)
        {
            if (_used[i] < _used[slot])
            {
                slot = i;
            }
        }

        var start = index * BlockSize;
        var blockLength = (int)Math.Min(BlockSize, length - start);
        if (blockLength <= 0)
        {
            throw PatchErrors.OutOfBounds();
        }

        var block = _blocks[slot] ??= new byte[BlockSize];
        source.Seek(offset + start, SeekOrigin.Begin);
        await source.ReadExactlyAsync(block.AsMemory(0, blockLength), cancellationToken).ConfigureAwait(false);
        _indexes[slot] = index;
        _lengths[slot] = blockLength;
        return slot;
    }
}
