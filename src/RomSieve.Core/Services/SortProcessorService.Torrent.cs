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
        IProgress<SortProgress>? progress = null,
        IProgress<LogMessage>? logProgress = null,
        CancellationToken cancellationToken = default)
    {
        config.Filters.NormalizeDefaults();
        void Log(LogLevel level, LocalizedMessage msg) => logProgress?.Report(new LogMessage(level, msg));

        // Known before a lot, which may take minutes, is read
        if (output is not null)
        {
            RefuseTorrentOutputs(output);
        }

        var catalog = await LoadCatalogOnlyAsync(config, Log, progress, cancellationToken).ConfigureAwait(false);
        if (SortsMameSets(config, catalog))
        {
            throw new TorrentCatalogException(_i18n.Tr("torrent.mame_not_supported"));
        }

        if (output is not null)
        {
            foreach (var path in new[] { output.ListPath, output.ReportPath }.OfType<string>())
            {
                RefuseSourceOverwrite(path, catalog);
            }
        }

        var result = await Task.Run(() => SelectTorrentFiles(config, catalog, torrent, progress, Log, cancellationToken), cancellationToken).ConfigureAwait(false);
        Log(LogLevel.Ok, LocalizedMessage.Create(
            "log.torrent_selection_summary",
            ("chosen", result.ChosenCount),
            ("total", result.Files.Count),
            ("chosen_size", SizeFormatting.ToMessage(result.ChosenSize)),
            ("total_size", SizeFormatting.ToMessage(torrent.TotalSize))));
        if (result.ChosenCount == 0)
        {
            Log(LogLevel.Warn, LocalizedMessage.Create(result.RecognizesNothing ? "log.torrent_nothing_recognized" : "log.torrent_nothing_chosen"));
            return result;
        }

        if (result.HasManyUnknownFiles)
        {
            Log(LogLevel.Warn, LocalizedMessage.Create("log.torrent_many_unknown", ("unknown", result.UnknownCount), ("total", result.Files.Count)));
        }

        if (output is not null)
        {
            ReportStep(progress, LocalizedMessage.Create("progress.writing_torrent_selection", ("name", Path.GetFileName(output.ListPath))));
            await TorrentSelectionWriter.WriteAsync(result, output, _i18n, cancellationToken).ConfigureAwait(false);
            Log(LogLevel.Ok, LocalizedMessage.Create("log.torrent_selection_written", ("path", output.ListPath)));
            if (output.ReportPath is { } reportPath)
            {
                Log(LogLevel.Ok, LocalizedMessage.Create("log.torrent_report_written", ("path", reportPath)));
            }
        }

        return result;
    }

    /// <summary>
    /// Matches every DAT with the torrent, settles the names several DATs know, then selects the releases of the DATs the
    /// torrent holds a game of, DAT by DAT: among the games it holds, and among all those of the DAT, to tell the better
    /// versions it lacks. The DATs of a lot are read and forgotten one at a time, twice when a file is theirs.
    /// </summary>
    private TorrentSelectionResult SelectTorrentFiles(
        SortConfig config,
        DatCatalog catalog,
        TorrentFileList torrent,
        IProgress<SortProgress>? progress,
        Action<LogLevel, LocalizedMessage> log,
        CancellationToken cancellationToken)
    {
        ReportStep(progress, LocalizedMessage.Create("progress.reading_catalog_games"));
        var selector = new TorrentSelector(torrent, config, _opticalService, _filterService);
        var count = catalog.Dats?.Count ?? 1;
        for (var index = 0; index < count; index++)
        {
            var name = catalog.Dats is { } dats ? dats[index].Name : catalog.SingleDatName(config.DatFile) ?? string.Empty;
            progress?.Report(new SortProgress(index, count, 0, 0, 0.0, LocalizedMessage.Create("progress.torrent_matching", ("current", index + 1), ("total", count))));
            WithDat(catalog, index, cancellationToken, dat => selector.Match(index, name, dat, cancellationToken));
        }

        selector.Decide();

        // The selection of the whole DAT only compares: it has nothing to tell
        static void Silent(LogLevel level, LocalizedMessage message)
        {
        }

        var retroAchievements = RetroAchievementsMatcherFor(config, sortsMameSets: false, log);
        var silentRetroAchievements = RetroAchievementsMatcherFor(config, sortsMameSets: false, Silent);
        for (var index = 0; index < count; index++)
        {
            if (selector.PresentGames(index) is not { } present)
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(new SortProgress(index, count, 0, 0, 0.0, LocalizedMessage.Create("progress.torrent_selecting", ("current", index + 1), ("total", count))));
            WithDat(catalog, index, cancellationToken, _ => selector.Apply(
                index,
                SelectDatGames(config, catalog, index, present, retroAchievements, log, cancellationToken),
                SelectDatGames(config, catalog, index, null, silentRetroAchievements, Silent, cancellationToken)));
        }

        retroAchievements?.LogDataDate();
        return selector.Complete();
    }

    /// <summary>The releases selected of a DAT (<paramref name="index"/> in a lot), among <paramref name="present"/> or all its games.</summary>
    private List<ProcessItem> SelectDatGames(
        SortConfig config,
        DatCatalog catalog,
        int index,
        IReadOnlyDictionary<string, HashSet<string>?>? present,
        RetroAchievementsMatcher? retroAchievements,
        Action<LogLevel, LocalizedMessage> log,
        CancellationToken cancellationToken)
    {
        if (catalog.Dats is { } dats)
        {
            return SelectLotDat(config, catalog, dats[index], present, retroAchievements, log, cancellationToken);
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
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        bool IsSame(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), comparison);
        foreach (var path in new[] { output.ListPath, output.ReportPath }.OfType<string>())
        {
            if (IsSame(path, output.TorrentPath))
            {
                throw new InvalidOperationException(_i18n.Tr("torrent.output_overwrites_torrent", ("path", path)));
            }
        }

        // A line of the list for aria2 is a file, and the next ones its options: a file name must not add any
        if (output.Format == TorrentListFormat.Aria2 && output.TorrentPath.AsSpan().IndexOfAny("\r\n\t") >= 0)
        {
            throw new InvalidOperationException(_i18n.Tr("torrent.path_unfit_for_aria2"));
        }

        if (output.ReportPath is { } reportPath && IsSame(reportPath, output.ListPath))
        {
            throw new InvalidOperationException(_i18n.Tr("torrent.same_outputs", ("path", reportPath)));
        }
    }
}
