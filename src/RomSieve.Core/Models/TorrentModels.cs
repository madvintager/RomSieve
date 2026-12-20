using System.IO;

namespace RomSieve.Core.Models;

/// <summary>
/// The files a <c>.torrent</c> lists. The content is never read: only names and sizes are known.
/// </summary>
/// <param name="Name">Name of the torrent: its root folder, or its file when it holds a single one.</param>
/// <param name="IsSingleFile">Whether the torrent is one file without a root folder, whose path is <paramref name="Name"/>.</param>
/// <param name="Files">Every file in the order of the torrent, padding files included, since they count in the numbers.</param>
/// <param name="TotalSize">Size of the files in bytes, without the padding files.</param>
/// <param name="InfoHashV1">
/// The version 1 identifier of the torrent, by which a torrent client finds it: the SHA-1 of its <c>info</c> dictionary,
/// in 40 lowercase hexadecimal digits. A hybrid torrent has another one, of version 2, which is not read.
/// </param>
public sealed record TorrentFileList(string Name, bool IsSingleFile, IReadOnlyList<TorrentFile> Files, long TotalSize, string InfoHashV1);

/// <summary>A file of a torrent.</summary>
/// <param name="Number">
/// Its number, from 1, as aria2 counts for <c>--select-file</c>: the padding files have one too (libtorrent counts the
/// same files from 0).
/// </param>
/// <param name="Path">The segments of its path, without the root folder of the torrent; at least one.</param>
/// <param name="Size">Its size in bytes.</param>
/// <param name="IsPadding">Whether it only aligns the next file on a piece (BEP 47): never a file of the set.</param>
/// <param name="HasUsablePath">
/// Whether its path may designate a game and be listed. A path with an empty, <c>.</c> or <c>..</c> segment, a separator
/// inside a segment, a drive or a control character (a list of paths has one per line) is never used. RomSieve writes
/// nothing at these paths, whatever they are.
/// </param>
public sealed record TorrentFile(int Number, IReadOnlyList<string> Path, long Size, bool IsPadding, bool HasUsablePath)
{
    /// <summary>The path as a torrent client shows it, with <c>/</c> on every system.</summary>
    public string FullPath => string.Join('/', Path);
}

/// <summary>A <c>.torrent</c> that cannot be read. <see cref="Reason"/> says why, translated where it is shown.</summary>
public sealed class TorrentReadException(LocalizedMessage reason, Exception? innerException = null)
    : IOException(reason.Key, innerException)
{
    public LocalizedMessage Reason { get; } = reason;
}
