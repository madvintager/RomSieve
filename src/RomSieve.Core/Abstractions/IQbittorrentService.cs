using RomSieve.Core.Models;

namespace RomSieve.Core.Abstractions;

/// <summary>
/// Gives qBittorrent (5.0 and later) the files of a torrent chosen by RomSieve, through its Web UI: the torrent is added
/// stopped when it does not have it, the files chosen are checked and the others are not. Reached only when the user asks:
/// never by a sort nor a simulation.
/// </summary>
/// <remarks>
/// RomSieve never starts a torrent, never removes one, deletes no file, and changes neither the folder of a torrent
/// qBittorrent already has nor its options. Files are recognized by their path and size, never by their number, which
/// qBittorrent counts without the padding files. Every method that reaches qBittorrent throws a
/// <see cref="QbittorrentException"/>, and nothing else but a cancellation. The API key never appears in a message, a
/// result or a log, and no user name nor password is ever asked or kept.
/// </remarks>
public interface IQbittorrentService
{
    /// <summary>Path of the file of the connection, <c>qbittorrent.json</c>, next to the configuration file in use.</summary>
    string SettingsPath { get; }

    /// <summary>
    /// The connection kept; <c>null</c> without one, or when its file cannot be read. One is only kept once it has
    /// succeeded, so it may be tried without being asked again.
    /// </summary>
    QbittorrentConnection? LoadConnection();

    /// <summary>
    /// Keeps a connection that has succeeded, written in one step and readable by the user alone where the system allows
    /// it: never in <c>config.json</c> nor in a profile. Throws <see cref="IOException"/> or
    /// <see cref="UnauthorizedAccessException"/> when the file cannot be written.
    /// </summary>
    void SaveConnection(QbittorrentConnection connection);

    /// <summary>Says which qBittorrent answers, without changing anything.</summary>
    Task<QbittorrentServer> TestAsync(QbittorrentConnection connection, CancellationToken cancellationToken = default);

    /// <summary>
    /// Says what sending <paramref name="selection"/> would change, without changing anything. The files to download are
    /// all those it chose (<see cref="TorrentFileStatus.Chosen"/>), the ones unknown to the DAT included.
    /// </summary>
    Task<QbittorrentPreview> PrepareAsync(QbittorrentConnection connection, TorrentSelectionResult selection, CancellationToken cancellationToken = default);

    /// <summary>
    /// Why the torrent of <paramref name="preview"/> cannot be downloaded to <paramref name="savePath"/> (the folder of
    /// qBittorrent when <c>null</c>), or <c>null</c>: a path that is not whole or, on this computer, one that overlaps
    /// <paramref name="destinationDir"/>, whose purge would move files qBittorrent writes. Always <c>null</c> for a torrent
    /// it already has.
    /// </summary>
    LocalizedMessage? CheckSavePath(QbittorrentPreview preview, string? savePath, string? destinationDir);

    /// <summary>
    /// Where qBittorrent would put the files of the torrent of <paramref name="preview"/> added to <paramref name="savePath"/>,
    /// a whole path (<see cref="CheckSavePath"/>), and whether it sees that folder. Nothing is changed.
    /// </summary>
    Task<QbittorrentFolder> FindFolderAsync(QbittorrentPreview preview, string savePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// The folders qBittorrent sees in <paramref name="path"/>, a whole path for the computer it runs on, or its container;
    /// in the nearest folder above when it does not see this one, and in its own folder when it sees none of them, or
    /// without a whole path. <c>null</c> when it lists nothing (<see cref="QbittorrentPreview.CanListFolders"/>). Nothing is
    /// changed.
    /// </summary>
    Task<QbittorrentSubfolders?> ListFoldersAsync(QbittorrentPreview preview, string? path, CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends the choice of <paramref name="preview"/> and checks it was taken. Nothing is done when qBittorrent changed
    /// since the preview (<see cref="QbittorrentProblem.ChangedSincePreview"/>), nor when the selection is already the one
    /// asked. Otherwise the torrent is left stopped, whatever happens; a cancellation once something was done is a
    /// <see cref="QbittorrentException"/>, whose <see cref="QbittorrentException.Outcome"/> says what is left.
    /// </summary>
    Task<QbittorrentResult> ApplyAsync(QbittorrentPreview preview, QbittorrentSendOptions options, CancellationToken cancellationToken = default);
}
