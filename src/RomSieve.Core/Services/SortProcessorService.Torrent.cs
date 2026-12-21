using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

// Choice of the files of a torrent to download, on the catalog alone
public sealed partial class SortProcessorService
{
    public async Task<TorrentSelectionResult> SelectTorrentFilesAsync(
        SortConfig config,
        TorrentFileList torrent,
        TorrentSelectionOutput? output = null,
        Func<TorrentSelectionResult, Task<IReadOnlyList<TorrentUnknownRelease>>>? chooseUnknown = null,
        IProgress<SortProgress>? progress = null,
        IProgress<LogMessage>? logProgress = null,
        CancellationToken cancellationToken = default,
        OwnedCollection? collection = null)
    {
        config.Filters.NormalizeDefaults();
        void Log(LogLevel level, LocalizedMessage msg) => logProgress?.Report(new LogMessage(level, msg));

        // Known before a lot, which may take minutes, is read
        if (output is not null)
        {
            RefuseTorrentOutputs(output);
        }

        var catalog = await LoadTorrentCatalogAsync(config, Log, progress, cancellationToken).ConfigureAwait(false);
        CheckCollection(collection, config, catalog);
        if (output is not null)
        {
            RefuseSourceOverwrite(output, catalog);
        }

        var result = await Task.Run(() => SelectTorrentFiles(config, catalog, torrent, progress, Log, cancellationToken, collection), cancellationToken).ConfigureAwait(false);
        if (chooseUnknown is not null && result.ProposedReleases.Count > 0)
        {
            var releases = await chooseUnknown(result).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            result = result.WithUnknownFiles(releases);
        }

        LogTorrentSelection(result, Log);
        if (output is not null && result.ChosenCount > 0)
        {
            ReportStep(progress, LocalizedMessage.Create("progress.writing_torrent_selection", ("name", Path.GetFileName(output.ListPath))));
            await WriteTorrentOutputAsync(result, output, Log, cancellationToken).ConfigureAwait(false);
        }

        return result;
    }

    public async Task WriteTorrentSelectionAsync(
        TorrentSelectionResult result,
        TorrentSelectionOutput output,
        DatCatalog? catalog = null,
        IProgress<LogMessage>? logProgress = null,
        CancellationToken cancellationToken = default)
    {
        void Log(LogLevel level, LocalizedMessage msg) => logProgress?.Report(new LogMessage(level, msg));

        RefuseTorrentOutputs(output);
        RefuseSourceOverwrite(output, catalog);
        LogTorrentSelection(result, Log);
        if (result.ChosenCount > 0)
        {
            await WriteTorrentOutputAsync(result, output, Log, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task WriteTorrentOutputAsync(
        TorrentSelectionResult result, TorrentSelectionOutput output, Action<LogLevel, LocalizedMessage> log, CancellationToken cancellationToken)
    {
        await TorrentSelectionWriter.WriteAsync(result, output, _i18n, cancellationToken).ConfigureAwait(false);
        log(LogLevel.Ok, LocalizedMessage.Create("log.torrent_selection_written", ("path", output.ListPath)));
        if (output.ReportPath is { } reportPath)
        {
            log(LogLevel.Ok, LocalizedMessage.Create("log.torrent_report_written", ("path", reportPath)));
        }
    }

    // The DAT read is never replaced by what is written from it
    private void RefuseSourceOverwrite(TorrentSelectionOutput output, DatCatalog? catalog)
    {
        foreach (var path in new[] { output.ListPath, output.ReportPath }.OfType<string>())
        {
            RefuseSourceOverwrite(path, catalog);
        }
    }

    /// <summary>The DAT whose games a torrent is compared with; MAME sets and software lists are refused.</summary>
    private async Task<DatCatalog> LoadTorrentCatalogAsync(
        SortConfig config,
        Action<LogLevel, LocalizedMessage> log,
        IProgress<SortProgress>? progress,
        CancellationToken cancellationToken)
    {
        var catalog = await LoadCatalogOnlyAsync(config, log, progress, cancellationToken).ConfigureAwait(false);
        RefuseMameSets(config, catalog);
        return catalog;
    }

    private void RefuseMameSets(SortConfig config, DatCatalog catalog)
    {
        if (SortsMameSets(config, catalog))
        {
            throw new TorrentCatalogException(_i18n.Tr("torrent.mame_not_supported"));
        }
    }

    private static void LogTorrentSelection(TorrentSelectionResult result, Action<LogLevel, LocalizedMessage> log)
    {
        log(LogLevel.Ok, LocalizedMessage.Create(
            "log.torrent_selection_summary",
            ("chosen", result.ChosenCount),
            ("total", result.Files.Count),
            ("chosen_size", SizeFormatting.ToMessage(result.ChosenSize)),
            ("total_size", SizeFormatting.ToMessage(result.Torrent.TotalSize))));
        if (result.ChosenCount == 0)
        {
            log(LogLevel.Warn, LocalizedMessage.Create(
                result.RecognizesNothing ? "log.torrent_nothing_recognized"
                : result.OwnedCount > 0 ? "log.torrent_nothing_lacking"
                : "log.torrent_nothing_chosen"));
        }
        else if (result.HasManyUnknownFiles)
        {
            log(LogLevel.Warn, LocalizedMessage.Create("log.torrent_many_unknown", ("unknown", result.UnknownCount), ("total", result.Files.Count)));
        }
    }

    /// <summary>
    /// Matches every DAT with the torrent, settles the names several DATs know, then selects the releases of the DATs the
    /// torrent holds a game of, DAT by DAT: among the games it holds, and among all those of the DAT, to tell the better
    /// versions it lacks. The files that no DAT knows by their name are then selected with the games it holds, to tell
    /// those the options would keep. The DATs of a lot are read and forgotten one at a time, twice when a file is theirs.
    /// The games selected are forgotten too, unless a simulation shows them (<paramref name="games"/>) or the DATs of a
    /// platform share theirs (<see cref="PlatformReleaseSelector"/>).
    /// <para>
    /// With a <paramref name="collection"/>, the releases are selected among those it has whole and those of the torrent,
    /// together: without them, the next version of a game already owned would win. Which of the releases kept are downloaded
    /// is then decided by <see cref="JudgeOwned"/>.
    /// </para>
    /// </summary>
    private TorrentSelectionResult SelectTorrentFiles(
        SortConfig config,
        DatCatalog catalog,
        TorrentFileList torrent,
        IProgress<SortProgress>? progress,
        Action<LogLevel, LocalizedMessage> log,
        CancellationToken cancellationToken,
        OwnedCollection? collection = null,
        TorrentGames? games = null)
    {
        ReportStep(progress, LocalizedMessage.Create("progress.reading_catalog_games"));
        var platforms = PlatformReleaseSelector.Applies(config, catalog)
            ? new PlatformReleaseSelector(config, _filterService, _i18n, _frontends, catalog)
            : null;
        var selections = new List<(int Dat, List<ProcessItem> Items)>();
        var selector = new TorrentSelector(torrent, config, _opticalService, _filterService, platforms, collection);

        // The versions of the collection, as a sort of it alone keeps them: judged at the end when the DATs share their games
        var ownedAlone = new List<(ProcessItem Item, ProcessItem Alone)>();
        string KeyOf(ProcessItem item) => platforms?.KeyOf(item) ?? _filterService.SerializeCanonicalGameKey(item.Parsed);
        var count = catalog.Dats?.Count ?? 1;
        string NameOf(int index) => catalog.Dats is { } dats ? dats[index].Name : catalog.SingleDatName(config.DatFile) ?? string.Empty;
        for (var index = 0; index < count; index++)
        {
            progress?.Report(new SortProgress(index, count, 0, 0, 0.0, LocalizedMessage.Create("progress.torrent_matching", ("current", index + 1), ("total", count))));
            WithDat(catalog, index, cancellationToken, dat => selector.Match(index, NameOf(index), dat, cancellationToken));
        }

        selector.Decide();

        // The selection of the whole DAT only compares: it has nothing to tell
        static void Silent(LogLevel level, LocalizedMessage message)
        {
        }

        // What the options would keep of the whole DAT: a version forced by hand says nothing of it
        var automatic = config.WithoutManualChoices();
        var retroAchievements = RetroAchievementsMatcherFor(config, sortsMameSets: false, log);
        var silentRetroAchievements = RetroAchievementsMatcherFor(config, sortsMameSets: false, Silent);
        for (var index = 0; index < count; index++)
        {
            var owned = selector.OwnedGames(index);
            if (selector.PresentGames(index) is not { } present)
            {
                // A DAT of a lot none of whose games is in the torrent is only counted, without reading it again
                if (catalog.Dats is { } dats)
                {
                    var summary = dats[index].Summary;
                    games?.Dats.Add(new DatLotStats(dats[index].Name, summary.Convention, summary.RomCount, 0, 0, summary.RomCount, 0));
                }
                else
                {
                    games?.Dats.Add(new DatLotStats(NameOf(index), NamingConvention.Auto, catalog.Entries.Count, 0, 0, catalog.Entries.Count, 0));
                }

                // A game of the torrent may be owned with another DAT of its platform
                if (platforms is not null && owned is { Count: > 0 })
                {
                    WithDat(catalog, index, cancellationToken, dat =>
                    {
                        var ownedItems = SelectDatGames(config, catalog, index, UniteWithOwned(null, owned), silentRetroAchievements, Silent, cancellationToken);
                        AssignOwned(ownedItems, owned);
                        ownedAlone.AddRange(SelectOwnedAlone(ownedItems, config, dat));
                        selections.Add((index, ownedItems));
                    });
                }

                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new SortProgress(index, count, 0, 0, 0.0, LocalizedMessage.Create("progress.torrent_selecting", ("current", index + 1), ("total", count))));
            WithDat(catalog, index, cancellationToken, dat =>
            {
                var held = UniteWithOwned(present, owned);
                var chosen = SelectDatGames(config, catalog, index, held, retroAchievements, log, cancellationToken);
                List<ProcessItem> onlyOwned = [];
                if (owned is not null)
                {
                    AssignOwned(chosen, owned);
                    selector.DescribeGames(index, chosen);
                    var alone = SelectOwnedAlone(chosen, config, dat);
                    selector.KeepOwned(index, alone.Where(o => o.Alone.Status == FileStatus.Valid).Select(o => o.Item.DatGameName!));
                    if (platforms is null)
                    {
                        onlyOwned = TakeGamesOutOfTorrent(chosen, KeyOf);
                        JudgeOwned(chosen, alone, config, KeyOf);
                    }
                    else
                    {
                        ownedAlone.AddRange(alone);
                    }
                }

                selector.Apply(
                    index,
                    chosen,
                    SelectDatGames(automatic, catalog, index, null, silentRetroAchievements, Silent, cancellationToken),
                    held);
                selector.Forget(index, onlyOwned);
                if (games is not null || platforms is not null)
                {
                    selections.Add((index, chosen));
                }

                games?.Dats.Add(DescribeTorrentDat(NameOf(index), catalog.Dats?[index].Summary.Convention ?? NamingConvention.Auto, dat, present));
                if (selector.UnknownReleases(index) is not { Count: > 0 } unknown)
                {
                    return;
                }

                // A game of the DAT is never left out for an unknown file: this selection only decides the latter
                var items = new Dictionary<ProcessItem, TorrentSelector.UnknownRelease>(ReferenceEqualityComparer.Instance);
                var withUnknown = SelectDatGames(config, catalog, index, held, silentRetroAchievements, Silent, cancellationToken, selected =>
                    AddUnknownReleases(config, catalog, dat, index, unknown, selected, items));
                if (owned is not null)
                {
                    AssignOwned(withUnknown, owned);
                    selector.DescribeGames(index, withUnknown);
                    SetAsideIncompleteOwned(withUnknown, config, dat);
                }

                selector.ApplyUnknown(index, withUnknown, items);
            });
        }

        retroAchievements?.LogDataDate();
        if (platforms is not null)
        {
            selector.ApplyPlatforms(selections, collection is null ? null : () =>
            {
                platforms.Apply(ownedAlone.Select(o => o.Alone));
                JudgeOwned([.. selections.SelectMany(s => s.Items)], ownedAlone, config, KeyOf);
            });
            if (collection is not null)
            {
                var ofTorrent = selections
                    .SelectMany(s => s.Items)
                    .Where(it => it.Torrent is not null)
                    .Select(KeyOf)
                    .ToHashSet(StringComparer.Ordinal);
                foreach (var (dat, items) in selections)
                {
                    selector.Forget(dat, items.Where(it => !ofTorrent.Contains(KeyOf(it))));
                    items.RemoveAll(it => !ofTorrent.Contains(KeyOf(it)));
                }
            }
        }

        if (games is not null)
        {
            foreach (var (_, items) in selections)
            {
                if (catalog.Dats is null)
                {
                    NameSingleDat(config, catalog, items);
                }

                games.Items.AddRange(items);
            }

            selector.DescribeGames(selections);
            games.Selector = selector;
            games.KeyOf = KeyOf;
        }

        return selector.Complete();
    }

    /// <summary>
    /// Adds to the games of a DAT (<paramref name="selected"/>) the releases it does not know, as their names tell them;
    /// <paramref name="items"/> receives the item of each. A name that follows no convention tells nothing.
    /// </summary>
    private void AddUnknownReleases(
        SortConfig config,
        DatCatalog catalog,
        DatCatalog dat,
        int index,
        IReadOnlyList<TorrentSelector.UnknownRelease> unknown,
        List<ProcessItem> selected,
        Dictionary<ProcessItem, TorrentSelector.UnknownRelease> items)
    {
        var classifier = new EntryClassifier(
            config, dat, _crcCache, _checksumService, _romParser, _filterService, _i18n, _opticalService);

        // An archive is taken for one of the ROMs of the DAT: its own extension would make another medium of it
        var romExtension = Path.GetExtension(selected.Select(it => it.TargetFilename).FirstOrDefault() ?? string.Empty);
        foreach (var release in unknown)
        {
            var item = classifier.ClassifyName(release.Name + (release.Extension ?? romExtension), release.Size);
            if (catalog.Dats is { } dats)
            {
                DatLotIdentifier.AssignDat(item, dats[index].Name, [], tagsDats: dats.Count >= 2);
            }

            items[item] = release;
            selected.Add(item);
        }
    }

    /// <summary>
    /// The releases selected of a DAT (<paramref name="index"/> in a lot), among <paramref name="present"/> or all its
    /// games, with the items that <paramref name="addItems"/> adds.
    /// </summary>
    private List<ProcessItem> SelectDatGames(
        SortConfig config,
        DatCatalog catalog,
        int index,
        IReadOnlyDictionary<string, HashSet<string>?>? present,
        RetroAchievementsMatcher? retroAchievements,
        Action<LogLevel, LocalizedMessage> log,
        CancellationToken cancellationToken,
        Action<List<ProcessItem>>? addItems = null)
    {
        if (catalog.Dats is { } dats)
        {
            return SelectLotDat(config, catalog, dats[index], present, retroAchievements, log, cancellationToken, addItems);
        }

        var classifier = new EntryClassifier(
            config, catalog, _crcCache, _checksumService, _romParser, _filterService, _i18n, _opticalService);
        var items = classifier.ClassifyCatalog(cancellationToken);
        IReadOnlyDictionary<string, HashSet<string>> matched = classifier.GameMatchedRoms;
        if (present is not null)
        {
            matched = KeepPresentGames(items, matched, present);
        }

        retroAchievements?.MatchCatalog(items, catalog.SingleDatName(config.DatFile));
        addItems?.Invoke(items);
        SelectReleases(config, items, catalog, matched, null, log);
        return items;
    }

    /// <summary>
    /// Takes the games absent from <paramref name="present"/> out of <paramref name="items"/>, after the classification,
    /// which needs the whole DAT for its parent / clone relations, and before the releases are selected.
    /// </summary>
    /// <returns>The ROMs found of each game left: those of <paramref name="present"/>, or all of them when it gives <c>null</c>.</returns>
    private static Dictionary<string, HashSet<string>> KeepPresentGames(
        List<ProcessItem> items,
        IReadOnlyDictionary<string, HashSet<string>> matched,
        IReadOnlyDictionary<string, HashSet<string>?> present)
    {
        items.RemoveAll(it => it.DatGameName is not { } game || !present.ContainsKey(game));
        return matched
            .Where(pair => present.ContainsKey(pair.Key))
            .ToDictionary(pair => pair.Key, pair => present[pair.Key] ?? pair.Value, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Uses a DAT of the catalog, forgotten afterwards when it is one of a lot that was not in memory.</summary>
    private static void WithDat(DatCatalog catalog, int index, CancellationToken cancellationToken, Action<DatCatalog> use)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (catalog.Dats is not { } dats)
        {
            use(catalog);
            return;
        }

        var wasLoaded = dats[index].IsLoaded;
        try
        {
            use(dats[index].Load(cancellationToken));
        }
        finally
        {
            if (!wasLoaded)
            {
                dats[index].Unload();
            }
        }
    }

    private void RefuseTorrentOutputs(TorrentSelectionOutput output)
    {
        RefuseTorrentOutputs(output.TorrentPath, [.. new[] { output.ListPath, output.ReportPath }.OfType<string>()]);

        // A line of the list for aria2 is a file, and the next ones its options: a file name must not add any
        if (output.Format == TorrentListFormat.Aria2 && output.TorrentPath.AsSpan().IndexOfAny("\r\n\t") >= 0)
        {
            throw new InvalidOperationException(_i18n.Tr("torrent.path_unfit_for_aria2"));
        }

        if (output.ReportPath is { } reportPath && IsSameFile(reportPath, output.ListPath))
        {
            throw new InvalidOperationException(_i18n.Tr("torrent.same_outputs", ("path", reportPath)));
        }
    }

    // The torrent read is never replaced by what is told of it
    private void RefuseTorrentOutputs(string torrentPath, params string[] outputs)
    {
        if (outputs.FirstOrDefault(path => IsSameFile(path, torrentPath)) is { } same)
        {
            throw new InvalidOperationException(_i18n.Tr("torrent.output_overwrites_torrent", ("path", same)));
        }
    }

    private static bool IsSameFile(string a, string b) => string.Equals(
        Path.GetFullPath(a),
        Path.GetFullPath(b),
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
}
