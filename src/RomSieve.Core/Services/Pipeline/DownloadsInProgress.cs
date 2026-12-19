using System.IO;
using RomSieve.Core.Abstractions;

namespace RomSieve.Core.Services;

/// <summary>
/// Files of the sources that a download still writes. They may already have their final name, and would be read as bad
/// files: the scan leaves them out, with the other files of their game when a descriptor (<c>.cue</c>, <c>.gdi</c>,
/// <c>.ccd</c>) names them, so that a game on disc is never sorted with a truncated track or split in two.
/// </summary>
internal sealed class DownloadsInProgress
{
    /// <summary>Control file aria2 keeps next to what it downloads, a file or the folder of a torrent.</summary>
    private const string ControlExtension = ".aria2";

    /// <summary>Pieces a BitTorrent client keeps of the files it was told not to download: nothing to wait for.</summary>
    private const string PiecesExtension = ".parts";

    /// <summary>Extensions added to the name of a file while it is downloaded.</summary>
    private static readonly string[] TemporaryExtensions = [".!qB", ".part", ".crdownload"];

    /// <summary>The files to scan, in their order.</summary>
    public required List<string> Files { get; init; }

    /// <summary>The files left out, in their order, without those that only serve the download.</summary>
    public required IReadOnlyList<string> Waiting { get; init; }

    /// <summary>
    /// Folders read although aria2 keeps a control file for them. It does not say which of their files are complete, and
    /// stays after a torrent downloaded in part, even finished: nothing is left out of them.
    /// </summary>
    public required IReadOnlyList<string> Folders { get; init; }

    public static DownloadsInProgress Find(IReadOnlyList<string> sourceDirs, bool recursive, List<string> files, IOpticalCompanionService opticalService)
    {
        var folders = new List<string>();
        foreach (var source in sourceDirs)
        {
            // A drive has no file next to it
            var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(source));
            if (Path.GetDirectoryName(path) is not null && File.Exists(path + ControlExtension))
            {
                folders.Add(path);
            }
        }

        // What serves the download alone, and the final path of what it still writes
        var serving = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unfinished = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var waiting = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            if (HasExtension(file, ControlExtension))
            {
                serving.Add(file);
                var target = file[..^ControlExtension.Length];
                if (!Directory.Exists(target))
                {
                    unfinished.Add(target);
                }
                else if (recursive && !folders.Contains(target, StringComparer.OrdinalIgnoreCase))
                {
                    folders.Add(target);
                }
            }
            else if (HasExtension(file, PiecesExtension))
            {
                serving.Add(file);
            }
            else if (Array.Find(TemporaryExtensions, e => HasExtension(file, e)) is { } extension)
            {
                waiting.Add(file);
                unfinished.Add(file[..^extension.Length]);
            }
        }

        if (serving.Count == 0 && waiting.Count == 0)
        {
            return new DownloadsInProgress { Files = files, Waiting = [], Folders = folders };
        }

        if (unfinished.Count > 0)
        {
            waiting.UnionWith(files.Where(unfinished.Contains));
            AddGamesOnDisc(files, unfinished, waiting, opticalService);
        }

        return new DownloadsInProgress
        {
            Files = files.Where(f => !serving.Contains(f) && !waiting.Contains(f)).ToList(),
            Waiting = files.Where(waiting.Contains).ToList(),
            Folders = folders
        };
    }

    /// <summary>
    /// A descriptor waits for the files it names, and its other files with it. Two descriptors may name the same files
    /// (a <c>.cue</c> and a <c>.ccd</c>): repeated until nothing more waits.
    /// </summary>
    private static void AddGamesOnDisc(List<string> files, HashSet<string> unfinished, HashSet<string> waiting, IOpticalCompanionService opticalService)
    {
        // Only those of a folder with a download are read
        var directories = unfinished.Select(Path.GetDirectoryName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var games = files
            .Where(f => opticalService.IsDescriptor(f) && directories.Contains(Path.GetDirectoryName(f)))
            .Select(descriptor =>
            {
                var directory = Path.GetDirectoryName(descriptor) ?? string.Empty;
                var names = opticalService.ParseReferencedFiles(descriptor)
                    .Select(name => Path.GetFileName(name.Replace('\\', '/')))
                    .Where(name => name.Length > 0);
                return names.Select(name => Path.Combine(directory, name)).Append(descriptor).ToList();
            })
            .ToList();
        if (games.Count == 0)
        {
            return;
        }

        var listed = files.ToHashSet(StringComparer.OrdinalIgnoreCase);
        while (games.FindIndex(game => game.Exists(f => unfinished.Contains(f) || waiting.Contains(f))) is var index and >= 0)
        {
            waiting.UnionWith(games[index].Where(listed.Contains));
            games.RemoveAt(index);
        }
    }

    private static bool HasExtension(string path, string extension) => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase);
}
