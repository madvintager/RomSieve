using RomSieve.Core.Models;

namespace RomSieve.Core.Abstractions;

/// <summary>Reads the list of files of a <c>.torrent</c>, without any network access and without its content.</summary>
public interface ITorrentReader
{
    /// <summary>
    /// The files of the torrent at <paramref name="path"/>, in their order. Throws a <see cref="TorrentReadException"/>,
    /// and nothing else but a cancellation, when it cannot be read: missing or locked file, not a torrent, damaged,
    /// version 2 alone, or beyond the limits of the reader.
    /// </summary>
    TorrentFileList Read(string path, CancellationToken cancellationToken = default);
}
