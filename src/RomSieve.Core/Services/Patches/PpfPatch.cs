using System.Buffers.Binary;
using System.IO;
using System.Text;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// PPF patches (PlayStation Patch File) 1.0, 2.0 and 3.0. The rules, from the description of the format by its author
/// (Icarus of Paradox) and the real patches examined:
/// <list type="bullet">
/// <item>Signature <c>PPF10</c>, <c>PPF20</c> or <c>PPF30</c>, a byte for the version, then a description of 50
/// characters.</item>
/// <item>PPF 2.0: the size of the source (4 bytes), then its validation block: 1 KiB of the source read at
/// <see cref="ValidationOffset"/>, where a raw image of a disc has its volume descriptor.</item>
/// <item>PPF 3.0: four bytes, the type of the image (0 for BIN, otherwise GI, whose block is read at
/// <see cref="GiValidationOffset"/>), whether a validation block follows, whether each record holds its undo data, and a
/// byte left unused.</item>
/// <item>Records up to the end of the file: an offset (4 bytes, 8 for PPF 3.0), a 1-byte size, the data, then as many
/// bytes of undo data, those of the source the record replaces. Every number is little-endian.</item>
/// <item>After the records, an optional <c>FILE_ID.DIZ</c>, ignored: the records end at the first marker met in place of
/// a record. Its text may hold the marker again (seen), so that its last occurrence says nothing.</item>
/// <item>The records apply in the order of the file; one past the end of the source grows the result, as for an IPS (seen
/// on a patch of a GBA cartridge).</item>
/// </list>
/// No checksum: the validation block and the undo data, when there are any, must be those of the source.
/// </summary>
internal static class PpfPatch
{
    private const int SignatureLength = 5;
    private const int DescriptionOffset = 6;
    private const int DescriptionLength = 50;
    private const int FieldsOffset = DescriptionOffset + DescriptionLength;
    private const int RecordsPerCancellationCheck = 4096;

    /// <summary>Size of the validation block.</summary>
    public const int ValidationSize = 1024;

    /// <summary>Where the validation block of a raw image is read in the source: the 16th sector of 2,352 bytes.</summary>
    public const long ValidationOffset = 0x9320;

    /// <summary>Where the validation block of a GI image (PrimoDVD) is read in the source.</summary>
    public const long GiValidationOffset = 0x80A0;

    private static ReadOnlySpan<byte> FileIdMarker => "@BEGIN_FILE_ID.DIZ"u8;

    public static bool IsSignature(ReadOnlySpan<byte> start) =>
        start.StartsWith("PPF10"u8) || start.StartsWith("PPF20"u8) || start.StartsWith("PPF30"u8);

    public static PatchHeader ReadHeader(ReadOnlySpan<byte> patch)
    {
        var layout = ReadLayout(patch);
        var position = layout.RecordsStart;
        long recordsEnd = 0;
        while (TryReadRecord(patch, layout, ref position, out var record))
        {
            if (record.Length > 0)
            {
                recordsEnd = Math.Max(recordsEnd, record.Offset + record.Length);
            }
        }

        return new PatchHeader(PatchFormat.Ppf)
        {
            Description = ReadDescription(patch.Slice(DescriptionOffset, DescriptionLength)),
            SourceSize = layout.SourceSize,
            ValidationBlock = layout.BlockStart is { } start
                ? new PatchValidationBlock(layout.BlockOffset, patch.Slice(start, ValidationSize).ToArray())
                : null,
            MinSourceSize = layout.BlockStart is null ? null : layout.BlockOffset + ValidationSize,
            RecordsEnd = recordsEnd
        };
    }

    public static async Task<PatchResult> ApplyAsync(
        ReadOnlyMemory<byte> patch,
        Stream source,
        long sourceOffset,
        long sourceLength,
        Stream target,
        CancellationToken cancellationToken)
    {
        var header = ReadHeader(patch.Span);
        var size = header.TargetSizeFor(sourceLength);
        if (size > PatchService.MaxTargetSize)
        {
            throw PatchErrors.TargetTooLarge((ulong)size);
        }

        // What the patch tells of its source is checked before anything is written
        if (header.SourceSize is { } expectedSize && expectedSize != sourceLength)
        {
            throw PatchErrors.SourceSize(expectedSize, sourceLength);
        }

        var layout = ReadLayout(patch.Span);
        await CheckSourceAsync(patch, header, layout, new SourceBlocks(source, sourceOffset, sourceLength), sourceLength, cancellationToken).ConfigureAwait(false);

        var origin = target.Position;
        var sourceCrc = await RecordPatches.CopySourceAsync(source, sourceOffset, sourceLength, size, target, cancellationToken).ConfigureAwait(false);

        // The records, in the order of the file. Each holds 255 bytes at most: those that follow one another are written
        // without moving in the target, which would empty its buffer each time
        var position = layout.RecordsStart;
        var written = -1L;
        var count = 0;
        while (TryReadRecord(patch.Span, layout, ref position, out var record))
        {
            if (++count % RecordsPerCancellationCheck == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (record.Length == 0)
            {
                continue;
            }

            if (record.Offset != written)
            {
                target.Seek(origin + record.Offset, SeekOrigin.Begin);
            }

            await target.WriteAsync(patch.Slice(record.DataStart, record.Length), cancellationToken).ConfigureAwait(false);
            written = record.Offset + record.Length;
        }

        var crc = await RecordPatches.ReadBackAsync(target, origin, size, cancellationToken).ConfigureAwait(false);
        return new PatchResult(size, crc, sourceCrc);
    }

    /// <summary>
    /// Compares the validation block and the undo data of the patch with the source: a source that differs is not the
    /// file the patch was made from. The undo data of a record past the end of the source is not compared.
    /// </summary>
    private static async Task CheckSourceAsync(
        ReadOnlyMemory<byte> patch,
        PatchHeader header,
        Layout layout,
        SourceBlocks source,
        long sourceLength,
        CancellationToken cancellationToken)
    {
        if (header.ValidationBlock is { } block)
        {
            var actual = new byte[block.Data.Length];
            if (sourceLength < block.Offset + actual.Length)
            {
                throw PatchErrors.ValidationBlock(block.Offset);
            }

            await source.CopyAsync(block.Offset, actual, 0, actual.Length, cancellationToken).ConfigureAwait(false);
            if (!block.Data.Span.SequenceEqual(actual))
            {
                throw PatchErrors.ValidationBlock(block.Offset);
            }
        }

        if (!layout.HasUndoData)
        {
            return;
        }

        var original = new byte[byte.MaxValue];
        var position = layout.RecordsStart;
        var count = 0;
        while (TryReadRecord(patch.Span, layout, ref position, out var record))
        {
            if (++count % RecordsPerCancellationCheck == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            var length = (int)Math.Min(record.Length, sourceLength - record.Offset);
            if (length <= 0)
            {
                continue;
            }

            await source.CopyAsync(record.Offset, original, 0, length, cancellationToken).ConfigureAwait(false);
            if (!patch.Span.Slice(record.DataStart + record.Length, length).SequenceEqual(original.AsSpan(0, length)))
            {
                throw PatchErrors.UndoData(record.Offset);
            }
        }
    }

    /// <summary>Where the parts of a patch lie, after its version and its flags.</summary>
    private readonly record struct Layout(
        int OffsetSize,
        bool HasUndoData,
        long? SourceSize,
        int? BlockStart,
        long BlockOffset,
        int RecordsStart);

    private static Layout ReadLayout(ReadOnlySpan<byte> patch)
    {
        if (!IsSignature(patch))
        {
            throw patch.Length < SignatureLength ? PatchErrors.Truncated() : PatchErrors.UnknownSignature();
        }

        if (patch.Length < FieldsOffset)
        {
            throw PatchErrors.Truncated();
        }

        var layout = patch[3] switch
        {
            (byte)'1' => new Layout(4, false, null, null, 0, FieldsOffset),
            (byte)'2' => ReadLayout2(patch),
            _ => ReadLayout3(patch)
        };
        return layout.RecordsStart <= patch.Length ? layout : throw PatchErrors.Truncated();
    }

    private static Layout ReadLayout2(ReadOnlySpan<byte> patch)
    {
        var blockStart = FieldsOffset + sizeof(uint);
        if (patch.Length < blockStart)
        {
            throw PatchErrors.Truncated();
        }

        // A source too small for its validation block to exist: the block holds nothing of it
        long size = BinaryPrimitives.ReadUInt32LittleEndian(patch[FieldsOffset..]);
        var hasBlock = size >= ValidationOffset + ValidationSize;
        return new Layout(4, false, size, hasBlock ? blockStart : null, ValidationOffset, blockStart + ValidationSize);
    }

    private static Layout ReadLayout3(ReadOnlySpan<byte> patch)
    {
        var fieldsEnd = FieldsOffset + 4;
        if (patch.Length < fieldsEnd)
        {
            throw PatchErrors.Truncated();
        }

        var isGi = patch[FieldsOffset] != 0;
        var hasBlock = patch[FieldsOffset + 1] != 0;
        var hasUndoData = patch[FieldsOffset + 2] != 0;
        return new Layout(
            8,
            hasUndoData,
            null,
            hasBlock ? fieldsEnd : null,
            isGi ? GiValidationOffset : ValidationOffset,
            fieldsEnd + (hasBlock ? ValidationSize : 0));
    }

    /// <summary>A record: the bytes of the patch from <paramref name="DataStart"/>, followed by its undo data if the patch holds any.</summary>
    private readonly record struct Record(long Offset, int Length, int DataStart);

    /// <summary>
    /// Reads the record at <paramref name="position"/>; <see langword="false"/> at the end of the patch, or at the marker
    /// of its <c>FILE_ID.DIZ</c>.
    /// </summary>
    private static bool TryReadRecord(ReadOnlySpan<byte> patch, in Layout layout, ref int position, out Record record)
    {
        record = default;
        var left = patch[position..];
        if (left.IsEmpty || left.StartsWith(FileIdMarker))
        {
            return false;
        }

        if (left.Length < layout.OffsetSize + 1)
        {
            throw PatchErrors.Truncated();
        }

        var offset = layout.OffsetSize == 8
            ? BinaryPrimitives.ReadUInt64LittleEndian(left)
            : BinaryPrimitives.ReadUInt32LittleEndian(left);
        var length = left[layout.OffsetSize];
        var stored = layout.HasUndoData ? 2 * length : length;
        var dataStart = position + layout.OffsetSize + 1;
        if (patch.Length - dataStart < stored)
        {
            throw PatchErrors.Truncated();
        }

        if (offset > (ulong)(PatchService.MaxTargetSize - length))
        {
            throw PatchErrors.TargetTooLarge(offset);
        }

        record = new Record((long)offset, length, dataStart);
        position = dataStart + stored;
        return true;
    }

    /// <summary>
    /// The description of the patch, without the spaces, zeros and control characters it is padded with;
    /// <see langword="null"/> when nothing is left. Latin-1: the format names no encoding, and its tools write ASCII.
    /// </summary>
    private static string? ReadDescription(ReadOnlySpan<byte> bytes)
    {
        var characters = Encoding.Latin1.GetString(bytes).Select(c => char.IsControl(c) ? ' ' : c);
        var text = string.Join(' ', string.Concat(characters).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return text.Length > 0 ? text : null;
    }
}
