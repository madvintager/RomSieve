using System.IO;
using System.Security.Cryptography;
using System.Text;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// Reads the names and sizes of the files of a <c>.torrent</c> (BEP 3, with the padding files of BEP 47). A hybrid
/// torrent is read through its version 1 list; a torrent of version 2 alone (BEP 52) is refused. The file is untrusted:
/// its size, its depth, its strings and its number of files are limited, well above the largest torrents known.
/// </summary>
public sealed class TorrentReader : ITorrentReader
{
    /// <summary>Largest torrent read, in megabytes: one of 11,000 files and 3 TB takes less than 5.</summary>
    internal const int MaxSizeMegabytes = 128;

    /// <summary>Most files read, padding files included.</summary>
    internal const int MaxFiles = 1_000_000;

    /// <summary>Deepest nesting read; a torrent of version 1 has 5 levels, the folders of version 2 add theirs.</summary>
    internal const int MaxDepth = 64;

    /// <summary>Longest string kept, in bytes (a name, a key); the others are skipped whatever their length.</summary>
    internal const int MaxStringLength = 1 << 16;

    /// <summary>Most segments of a path.</summary>
    internal const int MaxPathSegments = 256;

    // Padding files of the torrents written before BEP 47, which only their name tells
    private const string OldPaddingPrefix = "_____padding_file_";

    // Files read between two looks at the cancellation
    private const int CancellationInterval = 1024;

    private const int HashBufferSize = 1 << 16;

    /// <summary>The most files read, lowered by the tests.</summary>
    internal int FileLimit { get; init; } = MaxFiles;

    public TorrentFileList Read(string path, CancellationToken cancellationToken = default)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 1);
            return Read(stream, cancellationToken);
        }
        catch (Exception ex) when (ex is (IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) and not TorrentReadException)
        {
            throw new TorrentReadException(LocalizedMessage.Create("torrent.unreadable", ("error", ex.Message)), ex);
        }
    }

    /// <summary>The files of the torrent that <paramref name="stream"/> holds, which must be seekable.</summary>
    internal TorrentFileList Read(Stream stream, CancellationToken cancellationToken = default)
    {
        if (stream.Length > MaxSizeMegabytes * 1024L * 1024)
        {
            throw new TorrentReadException(LocalizedMessage.Create("torrent.too_large", ("max", MaxSizeMegabytes)));
        }

        // A web page saved under the name of a torrent is the usual mistake: said as such, not as a damaged torrent
        var first = stream.ReadByte();
        stream.Position = 0;
        if (first != 'd')
        {
            throw NotATorrent();
        }

        var reader = new BencodeReader(stream, MaxDepth, MaxStringLength);
        TorrentFileList? list = null;
        var (infoStart, infoEnd) = (0L, 0L);
        reader.Begin(BencodeToken.Dictionary);
        while (!reader.TryEnd())
        {
            if (!IsKey(reader.ReadString(), "info"u8))
            {
                reader.Skip();
                continue;
            }

            infoStart = reader.Position;

            // Two descriptions of the content: a client may follow the other one
            list = list is null ? ReadInfo(reader, cancellationToken) : throw reader.Damaged();
            infoEnd = reader.Position;
        }

        // Read again only once the torrent is known to be whole: the reader skips most of these bytes
        return list is null
            ? throw NotATorrent()
            : list with { InfoHashV1 = HashOf(stream, infoStart, infoEnd - infoStart, cancellationToken) };
    }

    /// <summary>
    /// The SHA-1 of a part of the stream, as it is written: an <c>info</c> dictionary encoded again could differ from it,
    /// and the torrent would not be found.
    /// </summary>
    private static string HashOf(Stream stream, long start, long length, CancellationToken cancellationToken)
    {
        using var sha1 = IncrementalHash.CreateHash(HashAlgorithmName.SHA1);
        var buffer = new byte[HashBufferSize];
        stream.Position = start;
        while (length > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var read = stream.Read(buffer, 0, (int)Math.Min(length, buffer.Length));
            if (read == 0)
            {
                // Cut short since it was read
                throw new TorrentReadException(LocalizedMessage.Create("torrent.damaged", ("position", stream.Position)));
            }

            sha1.AppendData(buffer, 0, read);
            length -= read;
        }

        return Convert.ToHexStringLower(sha1.GetHashAndReset());
    }

    // Without the identifier, which is that of the bytes read here
    private TorrentFileList ReadInfo(BencodeReader reader, CancellationToken cancellationToken)
    {
        string? name = null;
        string? utf8Name = null;
        long? length = null;
        List<TorrentFile>? files = null;
        var hasFileTree = false;

        reader.Begin(BencodeToken.Dictionary);
        while (!reader.TryEnd())
        {
            var key = reader.ReadString();
            if (IsKey(key, "name"u8))
            {
                name = Text(reader.ReadString());
            }
            else if (IsKey(key, "name.utf-8"u8))
            {
                utf8Name = Text(reader.ReadString());
            }
            else if (IsKey(key, "length"u8))
            {
                length = ReadSize(reader);
            }
            else if (IsKey(key, "files"u8))
            {
                files = files is null ? ReadFiles(reader, cancellationToken) : throw reader.Damaged();
            }
            else
            {
                hasFileTree |= IsKey(key, "file tree"u8);
                reader.Skip();
            }
        }

        name = utf8Name ?? name;
        if (files is null && length is null)
        {
            throw hasFileTree ? new TorrentReadException(LocalizedMessage.Create("torrent.version_2_only")) : reader.Damaged();
        }

        if (string.IsNullOrEmpty(name) || files is { Count: 0 })
        {
            throw reader.Damaged();
        }

        if (files is null)
        {
            string[] path = [name];
            return new TorrentFileList(name, true, [new TorrentFile(1, path, length!.Value, false, IsUsable(path))], length.Value, string.Empty);
        }

        long total = 0;
        foreach (var file in files.Where(f => !f.IsPadding))
        {
            total = file.Size <= long.MaxValue - total ? total + file.Size : throw reader.Damaged();
        }

        return new TorrentFileList(name, false, files, total, string.Empty);
    }

    private List<TorrentFile> ReadFiles(BencodeReader reader, CancellationToken cancellationToken)
    {
        var files = new List<TorrentFile>();
        reader.Begin(BencodeToken.List);
        while (!reader.TryEnd())
        {
            if (files.Count % CancellationInterval == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
            }

            if (files.Count == FileLimit)
            {
                throw new TorrentReadException(LocalizedMessage.Create("torrent.too_many_files", ("max", FileLimit)));
            }

            files.Add(ReadFile(reader, files.Count + 1));
        }

        return files;
    }

    private static TorrentFile ReadFile(BencodeReader reader, int number)
    {
        long? size = null;
        string[]? path = null;
        string[]? utf8Path = null;
        var isPadding = false;

        reader.Begin(BencodeToken.Dictionary);
        while (!reader.TryEnd())
        {
            var key = reader.ReadString();
            if (IsKey(key, "length"u8))
            {
                size = ReadSize(reader);
            }
            else if (IsKey(key, "path"u8))
            {
                path = ReadPath(reader);
            }
            else if (IsKey(key, "path.utf-8"u8))
            {
                utf8Path = ReadPath(reader);
            }
            else if (IsKey(key, "attr"u8))
            {
                isPadding = reader.ReadString().Contains((byte)'p');
            }
            else
            {
                reader.Skip();
            }
        }

        // An old torrent writes "path" in the code page of its author, and gives the same in UTF-8 beside it
        path = utf8Path ?? path;
        return size is { } bytes && path is { Length: > 0 }
            ? new TorrentFile(number, path, bytes, isPadding || path[^1].StartsWith(OldPaddingPrefix, StringComparison.Ordinal), IsUsable(path))
            : throw reader.Damaged();
    }

    private static string[] ReadPath(BencodeReader reader)
    {
        var segments = new List<string>();
        reader.Begin(BencodeToken.List);
        while (!reader.TryEnd())
        {
            if (segments.Count == MaxPathSegments)
            {
                throw reader.Damaged();
            }

            segments.Add(Text(reader.ReadString()));
        }

        return [.. segments];
    }

    private static long ReadSize(BencodeReader reader) => reader.ReadInteger() is >= 0 and var size ? size : throw reader.Damaged();

    private static bool IsUsable(string[] path) =>
        path.All(segment => segment.Length > 0 && segment != "." && !segment.Any(c => c is '/' or '\\' || char.IsControl(c)))
        && PathOrganizerService.IsSafeRelativeName(string.Join('/', path));

    private static bool IsKey(byte[] key, ReadOnlySpan<byte> name) => name.SequenceEqual(key);

    // A byte that is not UTF-8 gives a replacement character: the name then matches no game
    private static string Text(byte[] value) => Encoding.UTF8.GetString(value);

    private static TorrentReadException NotATorrent() => new(LocalizedMessage.Create("torrent.not_a_torrent"));
}
