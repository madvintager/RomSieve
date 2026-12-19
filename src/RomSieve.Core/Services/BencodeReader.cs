using System.IO;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>The kinds of values of the bencode format, and the end of a list or of a dictionary.</summary>
internal enum BencodeToken
{
    Integer,
    String,
    List,
    Dictionary,
    End
}

/// <summary>
/// Reads bencode (the format of a <c>.torrent</c>) value by value from a seekable stream, so that the values nobody
/// needs, such as the megabytes of piece hashes, are skipped without being held. The stream is untrusted: a length is
/// checked against what is left before anything is allocated, and any malformed value is a
/// <see cref="TorrentReadException"/> that gives its position.
/// </summary>
internal sealed class BencodeReader(Stream stream, int maxDepth, int maxStringLength)
{
    // Digits of the longest values accepted: long.MinValue, and the length of a string
    private const int MaxIntegerDigits = 19;
    private const int MaxLengthDigits = 10;

    private readonly byte[] _buffer = new byte[1 << 16];
    private readonly long _length = stream.Length;
    private long _bufferStart = stream.Position;
    private int _next;
    private int _count;
    private int _depth;

    public long Position => _bufferStart + _next;

    /// <summary>The kind of the next value, left to be read.</summary>
    public BencodeToken Peek() => PeekByte() switch
    {
        'i' => BencodeToken.Integer,
        'l' => BencodeToken.List,
        'd' => BencodeToken.Dictionary,
        'e' => BencodeToken.End,
        >= '0' and <= '9' => BencodeToken.String,
        _ => throw Damaged()
    };

    /// <summary>Enters a list or a dictionary, whose values follow until <see cref="TryEnd"/>.</summary>
    public void Begin(BencodeToken container)
    {
        if (container is not (BencodeToken.List or BencodeToken.Dictionary) || Peek() != container || _depth == maxDepth)
        {
            throw Damaged();
        }

        _next++;
        _depth++;
    }

    /// <summary>Leaves the list or the dictionary entered last when all its values are read.</summary>
    public bool TryEnd()
    {
        if (Peek() != BencodeToken.End)
        {
            return false;
        }

        if (_depth == 0)
        {
            throw Damaged();
        }

        _next++;
        _depth--;
        return true;
    }

    public long ReadInteger()
    {
        if (Peek() != BencodeToken.Integer)
        {
            throw Damaged();
        }

        _next++;
        var negative = PeekByte() == '-';
        if (negative)
        {
            _next++;
        }

        // Accumulated below zero, where long has one more value
        var value = ReadDigits('e', MaxIntegerDigits, out var leadingZero);
        if (leadingZero || (negative && value == 0) || (!negative && value == long.MinValue))
        {
            throw Damaged();
        }

        return negative ? value : -value;
    }

    /// <summary>The bytes of a string, refused beyond the length given to the reader.</summary>
    public byte[] ReadString()
    {
        var length = ReadStringLength();
        if (length > maxStringLength)
        {
            throw Damaged();
        }

        var value = new byte[length];
        var copied = 0;
        while (copied < value.Length)
        {
            PeekByte();
            var taken = Math.Min(value.Length - copied, _count - _next);
            _buffer.AsSpan(_next, taken).CopyTo(value.AsSpan(copied));
            _next += taken;
            copied += taken;
        }

        return value;
    }

    /// <summary>Skips the next value whole, whatever it holds.</summary>
    public void Skip()
    {
        switch (Peek())
        {
            case BencodeToken.Integer:
                ReadInteger();
                break;
            case BencodeToken.String:
                SkipBytes(ReadStringLength());
                break;
            case BencodeToken.List:
                Begin(BencodeToken.List);
                while (!TryEnd())
                {
                    Skip();
                }

                break;
            case BencodeToken.Dictionary:
                Begin(BencodeToken.Dictionary);
                while (!TryEnd())
                {
                    SkipBytes(ReadStringLength());
                    Skip();
                }

                break;
            default:
                throw Damaged();
        }
    }

    public TorrentReadException Damaged() =>
        new(LocalizedMessage.Create("torrent.damaged", ("position", Position)));

    // The length of a string, its bytes left to be read: never more than what is left of the stream
    private long ReadStringLength()
    {
        if (Peek() != BencodeToken.String)
        {
            throw Damaged();
        }

        var length = -ReadDigits(':', MaxLengthDigits, out var leadingZero);
        return leadingZero || length > _length - Position ? throw Damaged() : length;
    }

    // Digits up to a terminator, read with it, as a negative number: "0" alone starts with a zero
    private long ReadDigits(char terminator, int maxDigits, out bool leadingZero)
    {
        long value = 0;
        var digits = 0;
        leadingZero = false;
        while (PeekByte() is var next && next != terminator)
        {
            if (next is < '0' or > '9' || digits == maxDigits)
            {
                throw Damaged();
            }

            leadingZero |= digits == 1 && value == 0;
            var digit = next - '0';
            if (value < (long.MinValue + digit) / 10)
            {
                throw Damaged();
            }

            value = (value * 10) - digit;
            digits++;
            _next++;
        }

        if (digits == 0)
        {
            throw Damaged();
        }

        _next++;
        return value;
    }

    private void SkipBytes(long count)
    {
        if (count <= _count - _next)
        {
            _next += (int)count;
            return;
        }

        _bufferStart = stream.Seek(Position + count, SeekOrigin.Begin);
        _next = 0;
        _count = 0;
    }

    // The next byte, left to be read; the end of the stream is never expected inside a value
    private int PeekByte()
    {
        if (_next == _count)
        {
            _bufferStart += _count;
            _next = 0;
            _count = stream.Read(_buffer, 0, _buffer.Length);
            if (_count == 0)
            {
                throw Damaged();
            }
        }

        return _buffer[_next];
    }
}
