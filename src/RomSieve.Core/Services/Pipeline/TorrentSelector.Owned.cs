using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

// The collection the torrent is compared with
internal sealed partial class TorrentSelector
{
    private readonly OwnedCollection? _collection;
    private Dictionary<(int Dat, string Game), List<int>>? _filesByGame;

    // The files of each game, once they are settled
    private Dictionary<(int Dat, string Game), List<int>> FilesByGame => _filesByGame ??= GatherFilesByGame();

    // The games that a sort of the collection alone would keep complete, by DAT
    private readonly HashSet<(int Dat, string Game)> _ownedVersions = new(GameComparer.Instance);

    // Keys of the games of which the collection has a version and the torrent nothing: they are of no item afterwards
    private readonly HashSet<string> _ownedOnly = new(StringComparer.Ordinal);
    private readonly HashSet<string> _ownedOnlyOnPlatform = new(StringComparer.Ordinal);

    /// <summary>
    /// The games of a DAT that the collection has, once the files are settled (<see cref="Decide"/>); <c>null</c> without
    /// a collection. When nothing tells which DAT the files of a game are of, the game of one that the collection has
    /// stands for that of the other: they would be downloaded each time otherwise.
    /// </summary>
    public IReadOnlyDictionary<string, OwnedGame>? OwnedGames(int datIndex)
    {
        if (_collection is null)
        {
            return null;
        }

        var games = new Dictionary<string, OwnedGame>(StringComparer.OrdinalIgnoreCase);
        foreach (var (game, owned) in _collection.Dats[datIndex].Games)
        {
            games[game] = _present.GetValueOrDefault(datIndex)?.GetValueOrDefault(game) is { } roms && owned.Roms?.Count >= roms.Count
                ? owned with { IsEnough = true }
                : owned;
        }

        foreach (var game in _datNames.Count > 1 ? PresentGames(datIndex)?.Keys ?? [] : [])
        {
            if (games.GetValueOrDefault(game) is not { IsWhole: true } && OwnedInAnotherDat(datIndex, game) is { } other)
            {
                games[game] = other;
            }
        }

        return games;
    }

    private OwnedGame? OwnedInAnotherDat(int datIndex, string game)
    {
        OwnedGame? found = null;
        foreach (var file in FilesByGame.GetValueOrDefault((datIndex, game)) ?? [])
        {
            found = _candidates[file]!
                .Where(c => c.Dat != datIndex)
                .Select(c => _collection!.Dats[c.Dat].Games.GetValueOrDefault(c.Game))
                .FirstOrDefault(owned => owned is { IsWhole: true });
            if (found is null)
            {
                return null;
            }
        }

        return found;
    }

    /// <summary>Takes the games of a DAT that a sort of the collection alone would keep, complete.</summary>
    public void KeepOwned(int datIndex, IEnumerable<string> games) => _ownedVersions.UnionWith(games.Select(game => (datIndex, game)));

    /// <summary>
    /// Takes the items of the games of which the torrent holds nothing, selected, before they are forgotten: those the
    /// collection has are not games the torrent lacks.
    /// </summary>
    public void Forget(int datIndex, IEnumerable<ProcessItem> items)
    {
        foreach (var item in items.Where(it => it.Owned is not null && it.Status is FileStatus.Valid or FileStatus.Duplicate))
        {
            if (_outdone.TryGetValue((datIndex, item.DatGameName!), out var outdone))
            {
                _ownedOnly.Add(outdone.GameKey);
            }

            if (_platforms?.KeyOf(item) is { } key)
            {
                _ownedOnlyOnPlatform.Add(key);
            }
        }

        _replaced.UnionWith(_ownedOnly);
        _keptOnPlatform.UnionWith(_ownedOnlyOnPlatform);
    }

    /// <summary>
    /// The version the collection has of the game of an unknown release (<paramref name="rivals"/>); <c>null</c> when it has
    /// none, or when every version is wanted.
    /// </summary>
    private ProcessItem? OwnedVersionOf(int datIndex, IEnumerable<ProcessItem> rivals) =>
        !_keepsOneVersion ? null : rivals.FirstOrDefault(it => it.DatGameName is { } game && _ownedVersions.Contains((datIndex, game)));
}
