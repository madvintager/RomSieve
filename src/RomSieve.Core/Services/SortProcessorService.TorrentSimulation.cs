using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

// The games of a torrent, shown as the simulation of a sort shows those of a source
public sealed partial class SortProcessorService
{
    public async Task<TorrentSimulation> SimulateTorrentAsync(
        SortConfig config,
        TorrentFileList torrent,
        IProgress<SortProgress>? progress = null,
        IProgress<LogMessage>? logProgress = null,
        CancellationToken cancellationToken = default,
        OwnedCollection? collection = null)
    {
        config.Filters.NormalizeDefaults();
        void Log(LogLevel level, LocalizedMessage msg) => logProgress?.Report(new LogMessage(level, msg));

        var catalog = await LoadTorrentCatalogAsync(config, Log, progress, cancellationToken).ConfigureAwait(false);
        CheckCollection(collection, config, catalog);
        var simulation = await Task.Run(
            () =>
            {
                var games = new TorrentGames();
                var selection = SelectTorrentFiles(config, catalog, torrent, progress, Log, cancellationToken, collection, games);
                return DescribeTorrent(catalog, selection, games);
            },
            cancellationToken).ConfigureAwait(false);
        LogTorrentSelection(simulation.Selection, Log);
        return simulation;
    }

    public TorrentSelectionResult ChooseTorrentFiles(TorrentSimulation simulation, SortConfig config, SortSelection? selection = null)
    {
        var files = (simulation.Selector ?? throw new ArgumentException("Not the simulation of a torrent.", nameof(simulation))).Choose(
            simulation.Items,
            config.Filters.Manual1G1RWinners,
            selection,
            items => RecalculateGameItems(items, config, simulation.DatCatalog));
        var chosen = simulation.Items
            .Where(it => it is { Torrent: not null, DatGameName: not null, Status: FileStatus.Valid }
                && selection?.Contains(SelectionFilter.GetUnitKey(it, _filterService)) != false)
            .Select(it => (Item: it, GameKey: _filterService.SerializeCanonicalGameKey(it.Parsed)))
            .ToList();
        return files with
        {
            ForcedLeftOutBySort = FindForcedLeftOutBySort(chosen, config, simulation.DatCatalog),
            ForcedVersions = [.. chosen
                .Where(it => TorrentRelease.IsForced(it.Item))
                .Select(it => new TorrentForcedVersion(it.Item.DatName, it.Item.DatGameName!, it.GameKey))
                .Distinct()],
            ChosenGameKeys = chosen.Select(it => it.GameKey).ToHashSet(StringComparer.Ordinal)
        };
    }

    /// <summary>
    /// The versions forced that a sort of the files downloaded would leave out: the downloaded versions of their games are
    /// selected again, on copies, without what was forced. A version the 1G1R alone had left out is kept then, since the
    /// one that beat it is not downloaded.
    /// </summary>
    private IReadOnlyList<string> FindForcedLeftOutBySort(List<(ProcessItem Item, string GameKey)> chosen, SortConfig config, DatCatalog catalog)
    {
        if (config.Filters.Manual1G1RWinners.Count == 0)
        {
            return [];
        }

        var games = config.Filters.Manual1G1RWinners;
        var received = chosen
            .Where(it => games.ContainsKey(it.GameKey))
            .Select(it => (IsForced: TorrentRelease.IsForced(it.Item), Copy: it.Item.CopyForSelection()))
            .ToList();
        var copies = received.Select(it => it.Copy).ToList();

        // Only the files downloaded are sorted, whatever the collection has
        copies.ForEach(copy => copy.Owned = null);
        RecalculateGameItems(copies, config.WithoutManualChoices(), catalog, copies);
        return [.. received
            .Where(it => it.IsForced && it.Copy.Status != FileStatus.Valid)
            .Select(it => it.Copy.DatGameName!)
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    public async Task ExportTorrentReportAsync(
        TorrentSelectionResult result,
        string torrentPath,
        string reportPath,
        DatCatalog? catalog = null,
        CancellationToken cancellationToken = default)
    {
        RefuseTorrentOutputs(torrentPath, reportPath);
        RefuseSourceOverwrite(reportPath, catalog);
        await TorrentSelectionWriter.WriteReportAsync(result, reportPath, _i18n, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>What the selection of the files of a torrent forgets, unless a simulation shows it.</summary>
    private sealed class TorrentGames
    {
        /// <summary>The games selected, of every DAT the torrent holds a game of.</summary>
        public List<ProcessItem> Items { get; } = [];

        /// <summary>What the torrent holds of each DAT, in the order of the lot; a single one for a DAT alone.</summary>
        public List<DatLotStats> Dats { get; } = [];

        /// <summary>Key of the game of an item, across the DATs of its platform when they share their games.</summary>
        public Func<ProcessItem, string>? KeyOf { get; set; }

        /// <summary>What selected them.</summary>
        public TorrentSelector? Selector { get; set; }
    }

    /// <summary>
    /// What a torrent holds of a DAT, whose ROMs <paramref name="present"/> gives by game
    /// (<see cref="TorrentSelector.PresentGames"/>): known by the names only, as the games a CHD is named after.
    /// </summary>
    private static DatLotStats DescribeTorrentDat(string name, NamingConvention convention, DatCatalog dat, IReadOnlyDictionary<string, HashSet<string>?> present)
    {
        var found = dat.Entries.Count(entry =>
            entry.GameName is { } game && present.TryGetValue(game, out var roms) && roms?.Contains(entry.Name) != false);
        return new DatLotStats(name, convention, dat.Entries.Count, 0, found, dat.Entries.Count - found, present.Count);
    }

    private TorrentSimulation DescribeTorrent(DatCatalog catalog, TorrentSelectionResult selection, TorrentGames games)
    {
        var items = games.Items.Where(it => it.Torrent is not null || it.Owned is not null).ToList();
        var firstFiles = items
            .Where(it => selection.Collection is not null && it.Torrent is not null)
            .GroupBy(it => games.KeyOf!(it), it => it.Torrent!.Files[0].Number, StringComparer.Ordinal)
            .ToDictionary(game => game.Key, game => game.Min(), StringComparer.Ordinal);
        foreach (var (name, release, sizeDiffers) in TorrentSelector.FilesOfNoGame(selection))
        {
            items.Add(new ProcessItem
            {
                SourcePath = name,
                FileSize = release.Size,
                Parsed = _romParser.ParseRomFilename(name, name, release.Size),
                Status = FileStatus.Unmatched,
                StatusReason = LocalizedMessage.Create(sizeDiffers ? "reason.torrent_size_differs" : "reason.unmatched_not_in_dat"),

                // Its name may be the one of a release: it is never one of a game for all that
                IdentificationFailure = IdentificationFailure.NotInDat,
                Torrent = release
            });
        }

        // The versions of the collection follow the first file of the torrent of their game
        items = [.. items.OrderBy(it => it.Torrent?.Files[0].Number ?? firstFiles[games.KeyOf!(it)]).ThenBy(it => it.Torrent is null)];

        var total = games.Dats.Sum(d => d.TotalRoms);
        var found = games.Dats.Sum(d => d.NameMatchedCount);
        var stats = RecomputeStats(items, new ProcessStats
        {
            DatTotalRoms = total,
            DatNameMatchedCount = found,
            DatMissingCount = total - found,
            DatCompletionPct = total > 0 ? found / (double)total * 100.0 : 0.0,
            PerDat = catalog.Dats is null ? null : games.Dats
        });
        return new TorrentSimulation(items, selection, stats, catalog) { Selector = games.Selector };
    }

    /// <summary>
    /// Size of each item of a run: its file and those attached to it. For those of a torrent, the files to download, each
    /// counted once: with the item kept when several DATs have a game of its name.
    /// </summary>
    private static Func<ProcessItem, long> SizesOf(IReadOnlyCollection<ProcessItem> items)
    {
        static long OnDisk(ProcessItem item) => item.FileSize + item.RelatedItems.Sum(r => r.FileSize);
        if (!items.Any(it => it.Torrent is not null))
        {
            return OnDisk;
        }

        var counted = new HashSet<int>();
        var sizes = new Dictionary<ProcessItem, long>(ReferenceEqualityComparer.Instance);
        foreach (var item in items.OrderBy(it => it.Status == FileStatus.Valid ? 0 : 1))
        {
            sizes[item] = item.Torrent is { } release
                ? release.Files.Where(f => counted.Add(f.Number)).Sum(f => f.Size)
                : OnDisk(item);
        }

        return item => sizes[item];
    }
}
