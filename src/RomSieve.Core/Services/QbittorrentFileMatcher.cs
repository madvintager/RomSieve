using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// The files of a torrent as qBittorrent has them, matched with those of a selection by their size and their path: the
/// numbers differ, since qBittorrent leaves the padding files out. A file it renamed, for a name its system refuses,
/// matches none.
/// </summary>
internal sealed class QbittorrentFileMatcher
{
    private readonly List<(QbittorrentFile File, TorrentFileChoice? Choice)> _files = [];

    public QbittorrentFileMatcher(IReadOnlyList<QbittorrentFile> files, TorrentSelectionResult selection)
    {
        var choices = new Dictionary<(long Size, string Path), TorrentFileChoice>();
        foreach (var choice in selection.Files)
        {
            // Two files of a torrent may have the same path: they are one on the disk, chosen when one of them is
            var key = (choice.File.Size, choice.File.FullPath);
            if (!choices.TryGetValue(key, out var known) || known.Status != TorrentFileStatus.Chosen)
            {
                choices[key] = choice;
            }
        }

        // qBittorrent puts the name of the torrent before the paths, unless the torrent was added without its folder or
        // has a single file: the form that finds the most files is the right one
        TorrentFileChoice? InFolder(QbittorrentFile file) => choices.GetValueOrDefault((file.Size, file.Name[(file.Name.IndexOf('/', StringComparison.Ordinal) + 1)..]));
        TorrentFileChoice? AsIs(QbittorrentFile file) => choices.GetValueOrDefault((file.Size, file.Name));
        Func<QbittorrentFile, TorrentFileChoice?> find = files.Count(f => InFolder(f) is not null) >= files.Count(f => AsIs(f) is not null) ? InFolder : AsIs;

        var found = new HashSet<TorrentFileChoice>(ReferenceEqualityComparer.Instance);
        foreach (var file in files)
        {
            var choice = find(file);
            _files.Add((file, choice));
            if (choice is not null)
            {
                found.Add(choice);
            }
        }

        NotFound = [.. choices.Values.Where(c => c.Status == TorrentFileStatus.Chosen && !found.Contains(c)).Select(c => c.File.FullPath)];
    }

    /// <summary>The files chosen, checked in qBittorrent or not.</summary>
    public IEnumerable<QbittorrentFile> Chosen => _files.Where(f => f.Choice?.Status == TorrentFileStatus.Chosen).Select(f => f.File);

    /// <summary>The other files that qBittorrent downloads.</summary>
    public IEnumerable<QbittorrentFile> OthersChecked => _files.Where(f => f.Choice?.Status != TorrentFileStatus.Chosen && f.File.IsChecked).Select(f => f.File);

    /// <summary>Those of <see cref="OthersChecked"/> that the DAT does not know.</summary>
    public IEnumerable<QbittorrentFile> UnknownChecked => _files.Where(f => f.Choice?.Status == TorrentFileStatus.Unknown && f.File.IsChecked).Select(f => f.File);

    /// <summary>Those of <see cref="OthersChecked"/> whose game the collection already has.</summary>
    public IEnumerable<QbittorrentFile> OwnedChecked => _files.Where(f => f.Choice?.Status == TorrentFileStatus.Owned && f.File.IsChecked).Select(f => f.File);

    /// <summary>The paths of the files chosen that qBittorrent does not have.</summary>
    public IReadOnlyList<string> NotFound { get; }
}
