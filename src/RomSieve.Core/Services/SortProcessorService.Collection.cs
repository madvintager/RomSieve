using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

// The games of the DATs that a collection already holds, to compare a torrent with it
public sealed partial class SortProcessorService
{
    public async Task<OwnedCollection> ReadCollectionAsync(
        SortConfig config,
        IReadOnlyList<string> folders,
        IProgress<SortProgress>? progress = null,
        IProgress<LogMessage>? logProgress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfZero(folders.Count);
        config.Filters.NormalizeDefaults();
        void Log(LogLevel level, LocalizedMessage msg) => logProgress?.Report(new LogMessage(level, msg));

        // Without one of its folders, games of the collection would be downloaded again without a word
        if (folders.FirstOrDefault(folder => string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) is { } missing)
        {
            throw new DirectoryNotFoundException(_i18n.Tr("log.collection_dir_not_found", ("path", missing)));
        }

        foreach (var folder in folders)
        {
            Log(LogLevel.Info, LocalizedMessage.Create("log.collection_path", ("path", folder)));
        }

        // Known before a large collection, which may take minutes, is read
        var catalog = await LoadDatCatalogAsync(config, Log, progress, 0, 0, cancellationToken).ConfigureAwait(false)
            ?? throw new InvalidOperationException(_i18n.Tr("torrent.dat_needed"));
        RefuseMameSets(config, catalog);

        try
        {
            return await Task.Run(() => ReadCollectionAsync(config, folders, catalog, progress, Log, cancellationToken), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            // What was read is kept, even by an interrupted read: the next one starts from there
            await _crcCache.SaveAsync(CancellationToken.None).ConfigureAwait(false);
        }
    }

    private async Task<OwnedCollection> ReadCollectionAsync(
        SortConfig config,
        IReadOnlyList<string> folders,
        DatCatalog catalog,
        IProgress<SortProgress>? progress,
        Action<LogLevel, LocalizedMessage> log,
        CancellationToken cancellationToken)
    {
        // Only what may hide a game of the collection is told: the rest is what a sort says of its files
        void Warnings(LogLevel level, LocalizedMessage message)
        {
            if (level is LogLevel.Warn or LogLevel.Error && message.Key != "log.no_files_found")
            {
                log(level, message);
            }
        }

        var reading = config.ForCollection(DistinctFolders(folders));
        var (entries, totalBytes) = new SourceScanner(reading, _checksumService, _i18n, _opticalService, Warnings, _crcCache.Headers)
            .Scan(cancellationToken, progress);

        List<ProcessItem> items;
        Func<string?, EntryClassifier?> classifierOf;
        if (catalog.Dats is not null)
        {
            var lot = new DatLotIdentifier(
                reading, catalog, _crcCache, _checksumService, _romParser, _filterService, _i18n, _opticalService, Warnings);
            items = await lot.IdentifyAllAsync(entries, cancellationToken, progress, totalBytes).ConfigureAwait(false);
            classifierOf = lot.ClassifierFor;
        }
        else
        {
            var classifier = new EntryClassifier(
                reading, catalog, _crcCache, _checksumService, _romParser, _filterService, _i18n, _opticalService);
            items = await classifier.ClassifyAllAsync(entries, cancellationToken, progress, totalBytes).ConfigureAwait(false);
            classifierOf = _ => classifier;
        }

        cancellationToken.ThrowIfCancellationRequested();
        ReportStep(progress, LocalizedMessage.Create("progress.collection_games"));
        var files = items.SelectMany(it => it.RelatedItems.Prepend(it)).ToList();
        var dats = OwnedCollection.Describe(catalog, config.DatFile)
            .Select((dat, index) =>
            {
                // A DAT none of the files is of has no classifier, and is not read again
                var lotDat = catalog.Dats?[index];
                var games = classifierOf(lotDat?.Name) is { } classifier
                    ? OwnedGameFinder.Find(lotDat?.Catalog ?? catalog, classifier, files, lotDat?.Name)
                    : new Dictionary<string, OwnedGame>(StringComparer.OrdinalIgnoreCase);
                return (Dat: dat, Games: games);
            })
            .ToList();

        var unknown = files.Where(f => f.DatGameName is null).ToList();
        var named = NameDiscImages(config, catalog, unknown, (dat, game, path) =>
        {
            // Its content says more than its name, unless a part of the game is missing
            if (dats[dat].Games.GetValueOrDefault(game) is not { IsWhole: true })
            {
                dats[dat].Games[game] = new OwnedGame(path, IsKnownByName: true);
            }
        }, cancellationToken);

        var collection = new OwnedCollection(
            CollectionReading.Of(config, folders),
            [.. dats.Select(d => new OwnedDat(d.Dat.Name, d.Dat.Version, d.Dat.GameCount, d.Dat.RomCount, d.Games))],
            files.Count,
            unknown.Count - named,
            totalBytes);
        LogCollection(collection, log);
        return collection;
    }

    /// <summary>
    /// The games that the CHDs and the RVZs among <paramref name="unknown"/> are named after, given to
    /// <paramref name="found"/>: the DATs do not list what is inside, so that their name alone tells them, as it tells the
    /// files of a torrent (<see cref="TorrentSelector"/>, former names included). A damaged CHD is of no game.
    /// </summary>
    /// <returns>The number of those files.</returns>
    private int NameDiscImages(
        SortConfig config, DatCatalog catalog, IEnumerable<ProcessItem> unknown, Action<int, string, string> found, CancellationToken cancellationToken)
    {
        var images = unknown
            .Where(f => f.IdentificationFailure is not (IdentificationFailure.InvalidChd or IdentificationFailure.DamagedArchive)
                && TorrentSelector.IsDiscImage(Path.GetExtension(f.DisplayName)))
            .ToList();
        if (images.Count == 0)
        {
            return 0;
        }

        // The folders of a file settle between the DATs of a lot, as those of a torrent
        var list = images.Select((f, index) => new TorrentFile(
            index + 1,
            $"{f.SourcePath}/{f.ArchiveMember}".Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries),
            f.FileSize,
            IsPadding: false,
            HasUsablePath: true)).ToList();
        var selector = new TorrentSelector(new TorrentFileList(string.Empty, false, list, 0, string.Empty), config, _opticalService, _filterService);
        for (var index = 0; index < (catalog.Dats?.Count ?? 1); index++)
        {
            var name = catalog.Dats?[index].Name ?? catalog.SingleDatName(config.DatFile) ?? string.Empty;
            WithDat(catalog, index, cancellationToken, dat => selector.Match(index, name, dat, cancellationToken));
        }

        selector.Decide();
        var named = new HashSet<int>();
        foreach (var (file, dat, game) in selector.FilesNamedAfterGames())
        {
            named.Add(file);
            found(dat, game, images[file].SourcePath);
        }

        return named.Count;
    }

    /// <summary>
    /// The folders without those another one holds, whose files would be read twice: the destination of a sort may be
    /// compared with the folder it is in.
    /// </summary>
    private static List<string> DistinctFolders(IReadOnlyList<string> folders)
    {
        var distinct = new List<string>();
        foreach (var folder in folders)
        {
            if (distinct.Exists(other => SortConfigValidator.GetPathOverlap(other, folder, recursive: true)
                    is PathOverlap.Identical or PathOverlap.DestinationInsideSource))
            {
                continue;
            }

            distinct.RemoveAll(other => SortConfigValidator.GetPathOverlap(other, folder, recursive: true) == PathOverlap.DestinationContainsSource);
            distinct.Add(folder);
        }

        return distinct;
    }

    private static void LogCollection(OwnedCollection collection, Action<LogLevel, LocalizedMessage> log)
    {
        if (collection.FileCount == 0)
        {
            log(LogLevel.Warn, LocalizedMessage.Create("log.collection_empty"));
            return;
        }

        log(LogLevel.Ok, LocalizedMessage.Create(
            "log.collection_read",
            ("files", collection.FileCount),
            ("size", SizeFormatting.ToMessage(collection.TotalBytes)),
            ("whole", collection.WholeCount),
            ("incomplete", collection.IncompleteCount),
            ("unknown", collection.UnknownCount)));
        if (collection.KnownByNameCount > 0)
        {
            log(LogLevel.Info, LocalizedMessage.Create("log.collection_known_by_name", ("count", collection.KnownByNameCount)));
        }
    }
}
