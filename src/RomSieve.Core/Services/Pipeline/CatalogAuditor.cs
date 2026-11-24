using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// Audit of the games of the catalog, DAT by DAT, once their releases are selected on the catalog alone: it reads what the
/// selection decided and never decides anything itself. For each game, its key, its ROMs, and, in a lot, the DATs that
/// know its ROMs and the DAT a sort of a complete collection would write each of its files with, by the rule of
/// <see cref="DatLotIdentifier"/>: a file goes to the first DAT of the lot that knows it (<see cref="EntryClassifier.Knows"/>),
/// the tracks of a descriptor with the descriptor. The index of the lot (<see cref="DatCatalog.LotKeysOf"/>) answers
/// without reading a DAT when the size and CRC32 match and no SHA-1 has to be compared; another DAT is read only then,
/// and forgotten once the DAT audited is done. With the 1G1R, the winners of each game are checked. A game is kept as a
/// light <see cref="CatalogAuditGame"/>: the items of a DAT are dropped once it is audited.
/// </summary>
internal sealed class CatalogAuditor
{
    private readonly SortConfig _config;
    private readonly DatCatalog _catalog;
    private readonly IRomFilterService _filterService;
    private readonly IOpticalCompanionService _opticalService;
    private readonly Func<DatCatalog, EntryClassifier> _createClassifier;
    private readonly Action<LogLevel, LocalizedMessage> _log;

    private readonly Dictionary<(long Size, string Crc), CatalogSharedRom> _shared = [];
    private readonly List<CatalogSharedRom> _sharedInOrder = [];
    private readonly List<CatalogAuditAnomalyEntry> _anomalies = [];
    private readonly Dictionary<string, int> _reasons = new(StringComparer.Ordinal);

    // The values many games share (publisher, date, country, reason without arguments...), held once per audit: the
    // games of a whole pack are kept in memory by the interface
    private readonly Dictionary<string, string> _strings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LocalizedMessage> _reasonsWithoutArguments = new(StringComparer.Ordinal);
    private int _datCount;
    private int _gameCount;
    private int _keptCount;
    private int _excludedCount;
    private int _duplicateCount;
    private int _sortedElsewhere;
    private int _split;

    public CatalogAuditor(
        SortConfig config,
        DatCatalog catalog,
        IRomFilterService filterService,
        IOpticalCompanionService opticalService,
        Func<DatCatalog, EntryClassifier> createClassifier,
        Action<LogLevel, LocalizedMessage> log)
    {
        _config = config;
        _catalog = catalog;
        _filterService = filterService;
        _opticalService = opticalService;
        _createClassifier = createClassifier;
        _log = log;
    }

    /// <summary>The ROMs several DATs of the lot know, in the order the audit met them.</summary>
    public IReadOnlyList<CatalogSharedRom> SharedRoms => _sharedInOrder;

    /// <summary>The games whose 1G1R winners break a rule of the selection, in the order of the audit.</summary>
    public IReadOnlyList<CatalogAuditAnomalyEntry> Anomalies => _anomalies;

    /// <summary>
    /// Audits the items of one DAT (<paramref name="datIndex"/> its index in the lot, or -1 for a catalog that is not a
    /// lot, where no other DAT shares its ROMs), its releases already selected.
    /// </summary>
    public CatalogAuditDat Audit(
        string datName,
        string? relativePath,
        NamingConvention convention,
        int datIndex,
        DatCatalog datCatalog,
        IReadOnlyList<ProcessItem> items,
        CancellationToken cancellationToken)
    {
        var lookups = new Dictionary<int, (EntryClassifier Classifier, bool WasLoaded)>();
        try
        {
            var gamesOfRom = items.Any(it => it.MameSet is null) ? IndexGamesOfRoms(datCatalog) : null;
            var games = new List<(ProcessItem Item, CatalogAuditGame Game)>(items.Count);
            foreach (var item in items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                games.Add((item, AuditGame(item, datName, datIndex, datCatalog, gamesOfRom, lookups, cancellationToken)));
            }

            CheckWinners(datName, games);
            var dat = new CatalogAuditDat(datName, relativePath, convention, [.. games.Select(g => g.Game)]);
            _datCount++;
            _gameCount += dat.Games.Count;
            _keptCount += dat.KeptCount;
            _excludedCount += dat.ExcludedCount;
            _duplicateCount += dat.DuplicateCount;
            _sortedElsewhere += dat.SortedElsewhereCount;
            _split += dat.SplitCount;
            foreach (var (key, count) in dat.ReasonCounts)
            {
                _reasons[key] = _reasons.GetValueOrDefault(key) + count;
            }

            return dat;
        }
        finally
        {
            // The DATs read only to compare a SHA-1 or a size are forgotten again: the lot is never held whole
            foreach (var (index, lookup) in lookups)
            {
                if (!lookup.WasLoaded)
                {
                    _catalog.Dats![index].Unload();
                }
            }
        }
    }

    /// <summary>What the audit found in every DAT audited so far.</summary>
    public CatalogAuditResult Complete() => new()
    {
        DatCount = _datCount,
        GameCount = _gameCount,
        KeptCount = _keptCount,
        ExcludedCount = _excludedCount,
        DuplicateCount = _duplicateCount,
        SharedRomCount = _sharedInOrder.Count,
        GamesSortedElsewhere = _sortedElsewhere,
        GamesSplit = _split,
        AnomalyCount = _anomalies.Count,
        ReasonCounts = _reasons
            .Select(pair => (pair.Key, pair.Value))
            .OrderByDescending(pair => pair.Value)
            .ThenBy(pair => pair.Key, StringComparer.Ordinal)
            .ToList()
    };

    private CatalogAuditGame AuditGame(
        ProcessItem item,
        string datName,
        int datIndex,
        DatCatalog datCatalog,
        Dictionary<(long Size, string Crc), List<string>>? gamesOfRom,
        Dictionary<int, (EntryClassifier Classifier, bool WasLoaded)> lookups,
        CancellationToken cancellationToken)
    {
        var size = item.FileSize + item.RelatedItems.Sum(it => it.FileSize);
        var game = item.MameSet is null && item.DatGameName is { } name ? datCatalog.GameByName.GetValueOrDefault(name) : null;
        if (game is null || EntryClassifier.CatalogRomsOf(game, _opticalService) is not { } catalogRoms)
        {
            return Game(item, datName, 1 + item.RelatedItems.Count, size, [], [], CatalogDuplicateKind.None, []);
        }

        var (primary, roms) = catalogRoms;
        var sameDatGames = SameDatGames(game, roms, gamesOfRom);
        if (datIndex < 0)
        {
            return Game(item, datName, roms.Count, size, [], [], CatalogDuplicateKind.None, sameDatGames);
        }

        // The tracks of a descriptor go with it, whatever DAT knows them; any other file goes on its own
        var isSet = _opticalService.IsDescriptor(Path.GetExtension(primary.Name));
        var primaryKnownBy = KnownBy(datIndex, primary, lookups, cancellationToken);
        var alsoIn = new SortedSet<int>();
        var sortedWith = new SortedSet<int>();
        var moved = 0;
        var dats = _catalog.Dats!;
        foreach (var rom in roms)
        {
            var knownBy = ReferenceEquals(rom, primary) ? primaryKnownBy : KnownBy(datIndex, rom, lookups, cancellationToken);
            var target = isSet ? primaryKnownBy[0] : knownBy[0];
            alsoIn.UnionWith(knownBy.Where(index => index != datIndex));
            if (target != datIndex)
            {
                sortedWith.Add(target);
                moved++;
            }

            if (knownBy.Count > 1)
            {
                Share(rom, new CatalogSharedRomGame(datName, game.Name, rom.Name, dats[target].Name));
            }
        }

        var kind = moved == roms.Count ? CatalogDuplicateKind.SortedElsewhere
            : moved > 0 ? CatalogDuplicateKind.Split
            : alsoIn.Count > 0 ? CatalogDuplicateKind.Shared
            : CatalogDuplicateKind.None;
        return Game(
            item,
            datName,
            roms.Count,
            size,
            [.. sortedWith.Select(index => dats[index].Name)],
            [.. alsoIn.Select(index => dats[index].Name)],
            kind,
            sameDatGames);
    }

    // The light line of a game: what the selection decided of its item, and what the audit found
    private CatalogAuditGame Game(
        ProcessItem item,
        string datName,
        int romCount,
        long size,
        IReadOnlyList<string> sortedWith,
        IReadOnlyList<string> alsoIn,
        CatalogDuplicateKind duplicate,
        IReadOnlyList<string> sameDatGames) => new(
        datName,
        item.DatGameName ?? item.DisplayName,
        item.Parsed.Title,
        item.Parsed.IsConform ? _filterService.SerializeCanonicalGameKey(item.Parsed) : string.Empty,
        romCount,
        size,
        Shared(item.Parsed.Version),
        Shared(item.Parsed.Publisher),
        Shared(item.Parsed.Date),
        Shared(item.Parsed.System),
        Shared(item.Parsed.Country),
        Shared(item.Parsed.Language),
        Shared(item.Parsed.DumpStatusSummary),
        item.Status,
        Shared(item.StatusReason),
        item.Is1G1RWinner,
        item.WinnerReference ?? string.Empty,
        item.EliminatedBy,
        sortedWith,
        alsoIn,
        duplicate,
        sameDatGames);

    // A value many games share, held once
    private string Shared(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        if (!_strings.TryGetValue(value, out var shared))
        {
            _strings[value] = shared = value;
        }

        return shared;
    }

    // A reason without arguments, held once per key; a reason with arguments is the game's own
    private LocalizedMessage? Shared(LocalizedMessage? reason)
    {
        if (reason is null || reason.Args.Count > 0)
        {
            return reason;
        }

        if (!_reasonsWithoutArguments.TryGetValue(reason.Key, out var shared))
        {
            _reasonsWithoutArguments[reason.Key] = shared = reason;
        }

        return shared;
    }

    /// <summary>
    /// The DATs of the lot, by index and in its order, that know the file of a ROM of the DAT <paramref name="own"/>, as
    /// a sort compares a file with each DAT: by its size and CRC32, the SHA-1 compared when it is verified (a DAT with
    /// the CRC32 alone, of another size, never counts, the DAT of the ROM knowing its file by its size); a disk by its
    /// SHA-1. The DAT of the ROM is always one of them.
    /// </summary>
    private List<int> KnownBy(
        int own,
        DatRomEntry rom,
        Dictionary<int, (EntryClassifier Classifier, bool WasLoaded)> lookups,
        CancellationToken cancellationToken)
    {
        if (rom.IsDisk)
        {
            var withDisk = _catalog.DatsWithDisk(rom.Sha1);
            return withDisk.Contains(own) ? [.. withDisk] : [own];
        }

        var keys = _catalog.LotKeysOf(rom.Crc);
        if (keys.All(key => key.Dat == own))
        {
            return [own];
        }

        var sha1 = _config.VerifySha1 && !string.IsNullOrEmpty(rom.Sha1) ? rom.Sha1.ToLowerInvariant() : null;
        var knownBy = new List<int>();
        foreach (var dat in keys.Select(key => key.Dat).Distinct())
        {
            if (dat == own)
            {
                knownBy.Add(dat);
                continue;
            }

            // The DAT of the ROM knows its file by its size: a DAT with the CRC32 alone, of another size, does not count
            // (DatCatalog.FindMatchesByDat). Same size and CRC32 without a SHA-1 to compare: the DAT knows the file;
            // otherwise its entries decide
            var exact = keys.Where(key => key.Dat == dat && key.Size == rom.Size).ToList();
            if (exact.Count == 0)
            {
                continue;
            }

            var knows = sha1 is null || !exact[0].HasSha1
                || Lookup(dat, lookups, cancellationToken).Knows(new ScanEntry(rom.Name, rom.Size), new EntryClassifier.Fingerprint(rom.Crc, 0, sha1));
            if (knows)
            {
                knownBy.Add(dat);
            }
        }

        return knownBy;
    }

    // The classifier of another DAT of the lot, read for the DAT audited when it is read on demand
    private EntryClassifier Lookup(int dat, Dictionary<int, (EntryClassifier Classifier, bool WasLoaded)> lookups, CancellationToken cancellationToken)
    {
        if (!lookups.TryGetValue(dat, out var lookup))
        {
            var member = _catalog.Dats![dat];
            var wasLoaded = member.IsLoaded;
            lookup = (_createClassifier(member.Load(cancellationToken)), wasLoaded);
            lookups[dat] = lookup;
        }

        return lookup.Classifier;
    }

    private void Share(DatRomEntry rom, CatalogSharedRomGame occurrence)
    {
        var key = rom.IsDisk ? (0L, rom.Sha1 ?? string.Empty) : (rom.Size, rom.Crc.ToLowerInvariant());
        if (!_shared.TryGetValue(key, out var shared))
        {
            shared = new CatalogSharedRom(key.Item1, key.Item2);
            _shared[key] = shared;
            _sharedInOrder.Add(shared);
        }

        shared.Add(occurrence);
    }

    /// <summary>The games of a DAT that hold each ROM (by size and CRC32), a game once per ROM.</summary>
    private static Dictionary<(long Size, string Crc), List<string>> IndexGamesOfRoms(DatCatalog datCatalog)
    {
        var index = new Dictionary<(long Size, string Crc), List<string>>();
        foreach (var game in datCatalog.Games)
        {
            foreach (var rom in game.Roms)
            {
                if (rom.Status == DatRomStatus.NoDump || rom.IsDisk || string.IsNullOrEmpty(rom.Crc))
                {
                    continue;
                }

                var key = (rom.Size, rom.Crc.ToLowerInvariant());
                if (!index.TryGetValue(key, out var games))
                {
                    games = [];
                    index[key] = games;
                }

                if (games.Count == 0 || !ReferenceEquals(games[^1], game.Name))
                {
                    games.Add(game.Name);
                }
            }
        }

        return index;
    }

    // The other games of the DAT that hold a ROM of this game
    private static IReadOnlyList<string> SameDatGames(DatGame game, List<DatRomEntry> roms, Dictionary<(long Size, string Crc), List<string>>? gamesOfRom)
    {
        if (gamesOfRom is null)
        {
            return [];
        }

        var others = new List<string>();
        foreach (var rom in roms)
        {
            if (!rom.IsDisk && gamesOfRom.TryGetValue((rom.Size, rom.Crc.ToLowerInvariant()), out var games))
            {
                others.AddRange(games.Where(name => !string.Equals(name, game.Name, StringComparison.Ordinal) && !others.Contains(name, StringComparer.Ordinal)));
            }
        }

        return others.Count == 0 ? [] : others;
    }

    /// <summary>
    /// With the 1G1R (<see cref="ReleaseSelector.Is1G1RActive"/>), the winners of each game of the DAT: one release, one
    /// dump of each of its media. A release completed by a disk of another dump of its edition keeps that disk, so the
    /// releases are compared by edition.
    /// </summary>
    private void CheckWinners(string datName, List<(ProcessItem Item, CatalogAuditGame Game)> games)
    {
        if (!ReleaseSelector.Is1G1RActive(_config.Filters))
        {
            return;
        }

        var winnersByGame = games
            .Where(g => g.Item.Status == FileStatus.Valid && g.Item.Is1G1RWinner && g.Game.GameKey.Length > 0)
            .GroupBy(g => g.Game.GameKey, StringComparer.Ordinal)
            .Where(group => group.Count() > 1);
        foreach (var winners in winnersByGame)
        {
            var isNoIntroGame = winners.Any(g => g.Item.Parsed.Convention.UsesNoIntroSettings());
            var smartMultidisk = _config.Filters.SmartMultidiskGrouping && !isNoIntroGame;
            var anomaly = winners.Select(g => _filterService.GetEditionKey(g.Item.Parsed, smartMultidisk)).Distinct(StringComparer.Ordinal).Count() > 1
                ? CatalogAuditAnomaly.SeveralEditions
                : winners.GroupBy(g => MultiDiskEvaluator.MediaSlotKey(g.Item), StringComparer.OrdinalIgnoreCase).Any(slot => slot.Count() > 1)
                    ? CatalogAuditAnomaly.TwoWinnersForOneMedium
                    : CatalogAuditAnomaly.None;
            if (anomaly == CatalogAuditAnomaly.None)
            {
                continue;
            }

            var names = winners.Select(g => g.Game.Game).ToList();
            foreach (var (_, game) in winners)
            {
                game.Anomaly = anomaly;
            }

            _anomalies.Add(new CatalogAuditAnomalyEntry(datName, winners.Key, anomaly, names));
            _log(LogLevel.Warn, LocalizedMessage.Create(
                anomaly == CatalogAuditAnomaly.SeveralEditions ? "log.audit_several_editions" : "log.audit_two_winners_same_medium",
                ("dat", datName),
                ("game", CatalogAuditGame.ReadableKey(winners.Key)),
                ("names", string.Join(", ", names))));
        }
    }
}
