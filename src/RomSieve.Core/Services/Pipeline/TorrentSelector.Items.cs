using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

// What the items of a simulation of the torrent hold of it
internal sealed partial class TorrentSelector
{
    /// <summary>
    /// Gives each game selected the files the torrent holds of it (<see cref="ProcessItem.Torrent"/>), once every DAT is
    /// selected (<see cref="Apply"/>, <see cref="ApplyPlatforms"/>); those compared with the unknown releases too, which a
    /// choice made by hand selects again.
    /// </summary>
    public void DescribeGames(IReadOnlyList<(int Dat, List<ProcessItem> Items)> selected)
    {
        foreach (var (dat, items) in selected)
        {
            DescribeGames(dat, items);
        }

        foreach (var (dat, selection) in _unknownSelections)
        {
            DescribeGames(dat, selection.Rivals.SelectMany(items => items));
        }
    }

    /// <summary>The same for the games of one DAT, which may not be judged yet: a comparison with a collection asks for them.</summary>
    public void DescribeGames(int datIndex, IEnumerable<ProcessItem> selected)
    {
        if (!_present.TryGetValue(datIndex, out var present))
        {
            return;
        }

        foreach (var item in selected)
        {
            if (item.DatGameName is not { } game || !FilesByGame.TryGetValue((datIndex, game), out var files))
            {
                continue;
            }

            item.Torrent = new TorrentRelease(
                $"game|{_datNames[datIndex]}|{game}",
                [.. files.Select(index => _torrent.Files[index])],
                present.GetValueOrDefault(game),
                _outdone.GetValueOrDefault((datIndex, game)).Winner);

            // The other DATs that know one of its files, when nothing tells which one the file is of
            item.OtherDats = [.. files
                .SelectMany(index => _candidates[index]!)
                .Where(c => c.Dat != datIndex)
                .Select(c => c.Dat)
                .Distinct()
                .Order()
                .Select(dat => _datNames[dat])];
        }
    }

    /// <summary>
    /// The files to download, from the items of the simulation as the choices made by hand left them:
    /// <paramref name="selectAgain"/> gives the unknown releases that those choices change.
    /// </summary>
    /// <param name="items">Every item of the simulation.</param>
    /// <param name="choices">The versions forced by hand, by the key of their game.</param>
    /// <param name="selection">The games wanted among those kept; <c>null</c> for all.</param>
    public TorrentSelectionResult Choose(
        IReadOnlyCollection<ProcessItem> items,
        IReadOnlyDictionary<string, string> choices,
        SortSelection? selection,
        Action<IList<ProcessItem>> selectAgain)
    {
        selectAgain(TakeUnknownToSelectAgain(choices));
        _verdicts.Clear();
        _replaced.Clear();
        _keptOnPlatform.Clear();
        _replaced.UnionWith(_ownedOnly);
        _keptOnPlatform.UnionWith(_ownedOnlyOnPlatform);
        var datIndexes = _datNames.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if ((item.Torrent is not null || item.Owned is not null) && item.DatGameName is not null)
            {
                Judge(_datNames.Count == 1 ? 0 : datIndexes[item.DatName!], item, selection);
            }
        }

        return Complete();
    }

    private Dictionary<(int Dat, string Game), List<int>> GatherFilesByGame()
    {
        var byGame = new Dictionary<(int Dat, string Game), List<int>>(GameComparer.Instance);
        for (var index = 0; index < _candidates.Length; index++)
        {
            foreach (var candidate in _candidates[index] ?? [])
            {
                if (!candidate.SizeMatches)
                {
                    continue;
                }

                if (!byGame.TryGetValue((candidate.Dat, candidate.Game), out var files))
                {
                    byGame[(candidate.Dat, candidate.Game)] = files = [];
                }

                files.Add(index);
            }
        }

        return byGame;
    }

    /// <summary>
    /// The files that are of no game chosen or left out, gathered as a user sees them: a game whose files have another
    /// size than the DAT's, a release unknown to the DAT, or a file alone. Every other file is of a game
    /// (<see cref="DescribeGames"/>).
    /// </summary>
    public static IEnumerable<(string Name, TorrentRelease Release, bool SizeDiffers)> FilesOfNoGame(TorrentSelectionResult result)
    {
        static TorrentRelease ReleaseOf(IReadOnlyList<TorrentFile> files) => new($"file|{files[0].Number}|{files[0].FullPath}", files);

        foreach (var game in result.Files
            .Where(f => f.Status == TorrentFileStatus.SizeDiffers)
            .GroupBy(f => (f.Dat, f.Game)))
        {
            var files = game.Select(f => f.File).ToList();
            yield return (files[0].Path[^1], ReleaseOf(files), true);
        }

        var unknown = result.Files.Where(f => f.Status == TorrentFileStatus.Unknown).Select(f => f.File.Number).ToHashSet();
        foreach (var release in result.UnknownReleases)
        {
            // A file that goes with two releases is shown with the first one
            var files = release.Files.Where(f => unknown.Remove(f.Number)).ToList();
            if (files.Count > 0)
            {
                yield return (release.Name, ReleaseOf(files), false);
            }
        }

        // Those whose path is not used at all
        foreach (var choice in result.Files.Where(f => unknown.Contains(f.File.Number)))
        {
            yield return (choice.File.Path[^1], ReleaseOf([choice.File]), false);
        }
    }
}
