using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

// The rule of a torrent compared with a collection: which of the releases kept among both are downloaded
public sealed partial class SortProcessorService
{
    /// <summary>
    /// A collection read with another version of the DAT, or with other options of identification, says nothing sure of
    /// the games of this one.
    /// </summary>
    private void CheckCollection(OwnedCollection? collection, SortConfig config, DatCatalog catalog)
    {
        if (collection is not null && !(collection.IsReadFor(config, collection.Folders) && collection.IsReadWith(catalog, config.DatFile)))
        {
            throw new InvalidOperationException(_i18n.Tr("torrent.collection_outdated"));
        }
    }

    /// <summary>
    /// The games of a DAT to select among: those of the torrent (<paramref name="present"/>) and those the collection has
    /// whole. One it only has a part of counts for nothing by itself, and is never added to what the torrent holds: nothing
    /// would put the two halves together.
    /// </summary>
    private static IReadOnlyDictionary<string, HashSet<string>?> UniteWithOwned(
        IReadOnlyDictionary<string, HashSet<string>?>? present, IReadOnlyDictionary<string, OwnedGame>? owned)
    {
        if (present is not null && owned is not { Count: > 0 })
        {
            return present;
        }

        var united = new Dictionary<string, HashSet<string>?>(present ?? new Dictionary<string, HashSet<string>?>(), StringComparer.OrdinalIgnoreCase);
        foreach (var (game, _) in (owned ?? new Dictionary<string, OwnedGame>()).Where(pair => pair.Value.IsWhole))
        {
            united[game] = null;
        }

        return united;
    }

    private static void AssignOwned(List<ProcessItem> items, IReadOnlyDictionary<string, OwnedGame>? owned)
    {
        if (owned is null)
        {
            return;
        }

        foreach (var item in items)
        {
            item.Owned = item.DatGameName is { } game ? owned.GetValueOrDefault(game) : null;
        }
    }

    /// <summary>Takes out of <paramref name="items"/>, and gives, those of the games the torrent holds no version of.</summary>
    private static List<ProcessItem> TakeGamesOutOfTorrent(List<ProcessItem> items, Func<ProcessItem, string> keyOf)
    {
        if (items.TrueForAll(it => it.Torrent is not null))
        {
            return [];
        }

        var games = items.Where(it => it.Torrent is not null).Select(keyOf).ToHashSet(StringComparer.Ordinal);
        List<ProcessItem> taken = [], left = [];
        foreach (var item in items)
        {
            (games.Contains(keyOf(item)) ? left : taken).Add(item);
        }

        items.Clear();
        items.AddRange(left);
        return taken;
    }

    /// <summary>
    /// What a sort of the collection alone would keep complete of the games of a DAT, on copies of the items the collection
    /// has whole: those selected with the torrent, since the key of a TOSEC game depends on the games beside it
    /// (<see cref="TosecWorkSplitter"/>).
    /// </summary>
    /// <param name="items">
    /// The items of the games of one DAT, selected, those of the torrent told (<see cref="ProcessItem.Torrent"/>).
    /// </param>
    /// <param name="dat">The DAT, never a lot.</param>
    private List<(ProcessItem Item, ProcessItem Alone)> SelectOwnedAlone(IList<ProcessItem> items, SortConfig config, DatCatalog? dat)
    {
        SetAsideIncompleteOwned(items, config, dat);
        var owned = items.Where(it => it.Owned is { IsWhole: true }).Select(it =>
        {
            var alone = it.CopyForSelection();
            alone.Torrent = null;
            alone.Owned = null;
            return (Item: it, Alone: alone);
        }).ToList();
        RecalculateDatGames([.. owned.Select(o => o.Alone)], config.ForOwnedVersions(), dat, null);
        return owned;
    }

    /// <summary>
    /// With the 1G1R, a set of the collection that lacks a disk, and that the torrent has no disk of, does not win over the
    /// versions of the torrent: the games it won are selected again without it, as it was not a version the user has.
    /// </summary>
    private void SetAsideIncompleteOwned(IList<ProcessItem> items, SortConfig config, DatCatalog? dat)
    {
        if (!ReleaseSelector.Is1G1RActive(config.Filters))
        {
            return;
        }

        string SetOf(ProcessItem item) => _filterService.GetReleaseKey(item.Parsed);
        var setAside = new HashSet<ProcessItem>();
        while (true)
        {
            var kept = items.Where(it => it is { Status: FileStatus.Valid, IsMultidiskComplete: false } && !setAside.Contains(it)).ToList();
            var ofTorrent = kept.Where(it => it.Torrent is not null).Select(SetOf).ToHashSet(StringComparer.Ordinal);
            var incomplete = kept
                .Where(it => it is { Torrent: null, Owned.IsWhole: true } && !TorrentRelease.IsForced(it) && !ofTorrent.Contains(SetOf(it)))
                .ToList();
            if (incomplete.Count == 0)
            {
                break;
            }

            setAside.UnionWith(incomplete);
            var games = incomplete.Select(it => _filterService.SerializeCanonicalGameKey(it.Parsed)).ToHashSet(StringComparer.Ordinal);
            RecalculateDatGames(
                [.. items.Where(it => !setAside.Contains(it) && games.Contains(_filterService.SerializeCanonicalGameKey(it.Parsed)))], config, dat, null);
        }

        foreach (var item in setAside)
        {
            SetAside(item, LocalizedMessage.Create("reason.owned_incomplete_set"));
        }
    }

    /// <summary>
    /// What becomes of the releases kept among those of the torrent and those of the collection, the single rule of both the
    /// choice of the files and the recalculation of a game.
    /// <list type="number">
    /// <item>A release the collection has is not downloaded (<see cref="FileStatus.Duplicate"/>).</item>
    /// <item>One the options prefer to a complete version of the collection, which it leaves out, is only downloaded with
    /// <see cref="SortConfig.DownloadBetterVersions"/> or when it was forced by hand: otherwise the game stays as the
    /// collection has it. Without the 1G1R, a version beside another one leaves nothing out.</item>
    /// <item>Any other is downloaded.</item>
    /// </list>
    /// </summary>
    /// <param name="items">The items of whole games, of every DAT of their platform when they share them.</param>
    /// <param name="ownedAlone">Those of the collection, with what it keeps alone (<see cref="SelectOwnedAlone"/>).</param>
    /// <param name="keyOf">Key of the game of an item.</param>
    private void JudgeOwned(
        IReadOnlyCollection<ProcessItem> items,
        IReadOnlyCollection<(ProcessItem Item, ProcessItem Alone)> ownedAlone,
        SortConfig config,
        Func<ProcessItem, string> keyOf)
    {
        // The version of the collection left out of each game, named by its first disk whatever the order of the items
        var leftOut = ownedAlone
            .Where(o => o.Alone.Status == FileStatus.Valid && o.Item.Status != FileStatus.Valid)
            .Select(o => o.Item)
            .OrderBy(it => MultiDiskEvaluator.ExtractDiskNumber(it.Parsed))
            .ThenBy(it => MultiDiskEvaluator.ExtractSide(it.Parsed) ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(it => it.WrittenName, StringComparer.Ordinal)
            .GroupBy(keyOf, StringComparer.Ordinal)
            .ToDictionary(game => game.Key, game => game.First(), StringComparer.Ordinal);

        var kept = items
            .Where(it => it.Status == FileStatus.Valid && it.DatGameName is not null)
            .Select(it => (Item: it, Key: keyOf(it)))
            .ToList();
        var forced = kept.Where(it => TorrentRelease.IsForced(it.Item)).Select(it => it.Key).ToHashSet(StringComparer.Ordinal);
        var notReplaced = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (item, key) in kept)
        {
            if (item.Owned is { IsEnough: true } || !leftOut.TryGetValue(key, out var version))
            {
                continue;
            }

            item.BetterThanOwned = version.WrittenName;
            if (forced.Contains(key))
            {
                continue;
            }

            var reason = version.EliminationDetail;
            if (config.DownloadBetterVersions)
            {
                item.StatusReason = Describe("reason.owned_replaced", version.WrittenName, reason);
                continue;
            }

            notReplaced.Add(key);
            SetAside(item, Describe("reason.owned_better", version.WrittenName, reason));
            item.WinnerReference = version.WrittenName;
        }

        // The version of the collection is the one the user keeps
        foreach (var (item, alone) in ownedAlone)
        {
            if (alone.Status == FileStatus.Valid && item.Status != FileStatus.Valid && notReplaced.Contains(keyOf(item)))
            {
                item.Is1G1RWinner = alone.Is1G1RWinner;
                MarkOwned(item);
            }
        }

        MarkCompletingDisks(kept, config);
        foreach (var (item, _) in kept)
        {
            if (item is { Status: FileStatus.Valid, Owned.IsEnough: true })
            {
                MarkOwned(item);
            }
        }
    }

    /// <summary>
    /// The files downloaded that belong to a set the collection has other disks of: of the same release, or, with the 1G1R,
    /// of the only one kept, whose disks may come from several.
    /// </summary>
    private void MarkCompletingDisks(List<(ProcessItem Item, string Key)> kept, SortConfig config)
    {
        var is1G1RActive = ReleaseSelector.Is1G1RActive(config.Filters);
        string SetOf((ProcessItem Item, string Key) it) =>
            is1G1RActive ? it.Key : $"{it.Key}\u001F{_filterService.GetReleaseKey(it.Item.Parsed, smartMultidisk: false)}";
        var disks = kept.Where(it => it.Item.Status == FileStatus.Valid && it.Item.IsMultiMedia).ToList();
        var ownedSets = disks.Where(it => it.Item.Owned is { IsEnough: true }).Select(SetOf).ToHashSet(StringComparer.Ordinal);
        foreach (var disk in disks.Where(it => it.Item.Owned is not { IsEnough: true } && ownedSets.Contains(SetOf(it))))
        {
            disk.Item.CompletesOwned = true;
        }
    }

    private static LocalizedMessage Describe(string key, string version, LocalizedMessage? reason) => reason is null
        ? LocalizedMessage.Create(key, ("owned", version))
        : LocalizedMessage.Create(key + "_why", ("owned", version), ("reason", reason));

    private static void MarkOwned(ProcessItem item)
    {
        item.Status = FileStatus.Duplicate;
        item.ReleaseStatus = FileStatus.Duplicate;
        item.WinnerReference = null;
        item.EliminationDetail = null;
        item.EliminatedBy = TiebreakCriterion.None;
        item.StatusReason = TorrentRelease.IsForced(item) ? LocalizedMessage.Create(TorrentRelease.ForcedOwnedReason)
            : !item.Owned!.IsWhole ? LocalizedMessage.Create("reason.owned_as_incomplete")
            : item.Torrent is null ? LocalizedMessage.Create("reason.owned_only")
            : item.Owned.IsKnownByName ? LocalizedMessage.Create("reason.owned_by_name")
            : LocalizedMessage.Create("reason.owned");
    }

    private static void SetAside(ProcessItem item, LocalizedMessage reason)
    {
        item.Status = FileStatus.Excluded;
        item.ReleaseStatus = FileStatus.Excluded;
        item.Is1G1RWinner = false;
        item.WinnerReference = null;
        item.EliminationDetail = null;
        item.EliminatedBy = TiebreakCriterion.None;
        item.StatusReason = reason;
    }
}
