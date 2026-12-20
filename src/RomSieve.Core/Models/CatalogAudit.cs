namespace RomSieve.Core.Models;

/// <summary>
/// What an audit of the catalog found (<c>ISortProcessorService.AuditCatalogAsync</c>): the games of every DAT, chosen on
/// the catalog alone as the filtered DAT of the catalog chooses them, how many the options keep or leave out and why, the
/// ROMs several DATs of a lot share, and the anomalies of the 1G1R choices. The report written holds the detail.
/// </summary>
public sealed record CatalogAuditResult
{
    /// <summary>DATs audited: those of a lot, the software lists of a folder, or the DAT alone.</summary>
    public int DatCount { get; init; }

    /// <summary>Games audited, in every DAT: one per game with a ROM to dump (a set per MAME machine).</summary>
    public int GameCount { get; init; }

    /// <summary>Games the options keep: those of the filtered DAT of the catalog.</summary>
    public int KeptCount { get; init; }

    /// <summary>Games left out by a filter or by the 1G1R.</summary>
    public int ExcludedCount { get; init; }

    /// <summary>Games left out as another dump of a medium the 1G1R keeps.</summary>
    public int DuplicateCount { get; init; }

    /// <summary>ROMs (by size and CRC32) that several DATs of a lot know.</summary>
    public int SharedRomCount { get; init; }

    /// <summary>Games of a lot whose files a sort would all write with an earlier DAT.</summary>
    public int GamesSortedElsewhere { get; init; }

    /// <summary>Games of a lot whose files a sort would write partly with an earlier DAT, partly with their own.</summary>
    public int GamesSplit { get; init; }

    /// <summary>Games of a DAT whose 1G1R winners break a rule of the selection (<see cref="CatalogAuditAnomaly"/>).</summary>
    public int AnomalyCount { get; init; }

    /// <summary>Number of games per key of their status reason (<see cref="LocalizedMessage.Key"/>), most frequent first.</summary>
    public IReadOnlyList<(string Key, int Count)> ReasonCounts { get; init; } = [];
}

/// <summary>How the ROMs of a game of a lot are shared with other DATs of the lot.</summary>
public enum CatalogDuplicateKind
{
    /// <summary>No other DAT knows a ROM of the game.</summary>
    None,

    /// <summary>Other DATs know ROMs of the game, but a sort writes all its files with its own DAT.</summary>
    Shared,

    /// <summary>A sort writes some files of the game with an earlier DAT, the others with its own.</summary>
    Split,

    /// <summary>A sort writes every file of the game with an earlier DAT: the game never reaches its own DAT.</summary>
    SortedElsewhere
}

/// <summary>Rules of the 1G1R choices an audit of the catalog checks on the winners of each game of a DAT.</summary>
public enum CatalogAuditAnomaly
{
    None,

    /// <summary>The winners of a game belong to several editions: 1G1R keeps the media of a single release.</summary>
    SeveralEditions,

    /// <summary>Two winners of a game hold the same medium (disk, side): 1G1R keeps one dump of each.</summary>
    TwoWinnersForOneMedium
}

/// <summary>
/// A game of a DAT as an audit of the catalog reports it: what the selection decided, without the item it decided on,
/// so that the games of a whole pack fit in memory. The reason is a structured message, translated when it is shown.
/// </summary>
public sealed record CatalogAuditGame(
    string Dat,
    string Game,
    string Title,
    string GameKey,
    int RomCount,
    long SizeBytes,
    string Version,
    string Publisher,
    string Date,
    string System,
    string Country,
    string Language,
    string DumpStatus,
    FileStatus Status,
    LocalizedMessage? StatusReason,
    bool Is1G1RWinner,
    string Winner,
    TiebreakCriterion EliminatedBy,
    IReadOnlyList<string> SortedWith,
    IReadOnlyList<string> AlsoIn,
    CatalogDuplicateKind Duplicate,
    IReadOnlyList<string> SameDatGames)
{
    /// <summary>The key of the game as a report or the interface shows it (<see cref="ReadableKey"/>).</summary>
    public string GameKeyText => ReadableKey(GameKey);

    /// <summary>
    /// A game key without the DAT that a lot adds after a control character (<c>GameKeyService</c>): the title and the
    /// system, as <c>title::system</c>, or the title alone. Two games of a DAT with the same key are releases of one game.
    /// </summary>
    public static string ReadableKey(string key)
    {
        var dat = key.IndexOf('\u001F');
        var withoutDat = dat < 0 ? key : key[..dat];
        return withoutDat.EndsWith("::", StringComparison.Ordinal) ? withoutDat[..^2] : withoutDat;
    }

    /// <summary>The rule of the 1G1R choices its winners break, if any (set by the audit once the DAT is read).</summary>
    public CatalogAuditAnomaly Anomaly { get; internal set; }
}

/// <summary>A DAT audited: its games, and their numbers by status, by status reason and by 1G1R criterion.</summary>
public sealed class CatalogAuditDat
{
    public CatalogAuditDat(string name, string? relativePath, NamingConvention convention, IReadOnlyList<CatalogAuditGame> games)
    {
        Name = name;
        RelativePath = relativePath;
        Convention = convention;
        Games = games;
        foreach (var game in games)
        {
            switch (game.Status)
            {
                case FileStatus.Valid:
                    KeptCount++;
                    break;
                case FileStatus.Excluded:
                    ExcludedCount++;
                    break;
                case FileStatus.Duplicate:
                    DuplicateCount++;
                    break;
            }

            if (game.Duplicate == CatalogDuplicateKind.SortedElsewhere)
            {
                SortedElsewhereCount++;
            }
            else if (game.Duplicate == CatalogDuplicateKind.Split)
            {
                SplitCount++;
            }

            if (game.Duplicate != CatalogDuplicateKind.None)
            {
                SharingCount++;
            }
        }

        ReasonCounts = CountReasons(games);
        CriterionCounts = games
            .Where(g => g.EliminatedBy != TiebreakCriterion.None)
            .GroupBy(g => g.EliminatedBy)
            .Select(group => (group.Key, group.Count()))
            .OrderByDescending(pair => pair.Item2)
            .ThenBy(pair => pair.Key.ToConfigString(), StringComparer.Ordinal)
            .ToList();
    }

    public string Name { get; }

    /// <summary>Path of the DAT relative to the folder of a lot; <c>null</c> for a catalog that is not a lot.</summary>
    public string? RelativePath { get; }

    public NamingConvention Convention { get; }

    public IReadOnlyList<CatalogAuditGame> Games { get; }

    public int KeptCount { get; }

    public int ExcludedCount { get; }

    public int DuplicateCount { get; }

    /// <summary>Games whose files a sort would all write with an earlier DAT of the lot.</summary>
    public int SortedElsewhereCount { get; }

    /// <summary>Games whose files a sort would write partly with an earlier DAT of the lot.</summary>
    public int SplitCount { get; }

    /// <summary>Games that share a ROM with another DAT of the lot, whatever a sort does with their files.</summary>
    public int SharingCount { get; }

    /// <summary>Games whose 1G1R winners break a rule, counted once per game key (set by the audit).</summary>
    public int AnomalyCount => Games.Where(g => g.Anomaly != CatalogAuditAnomaly.None).Select(g => g.GameKey).Distinct(StringComparer.Ordinal).Count();

    /// <summary>Games per key of their status reason, most frequent first, then by key.</summary>
    public IReadOnlyList<(string Key, int Count)> ReasonCounts { get; }

    /// <summary>Games per 1G1R criterion that left them out, most frequent first, then by criterion.</summary>
    public IReadOnlyList<(TiebreakCriterion Criterion, int Count)> CriterionCounts { get; }

    /// <summary>Games per key of their status reason, most frequent first, then by key; a game without reason is not counted.</summary>
    internal static IReadOnlyList<(string Key, int Count)> CountReasons(IEnumerable<CatalogAuditGame> games) => games
        .Where(g => g.StatusReason is not null)
        .GroupBy(g => g.StatusReason!.Key, StringComparer.Ordinal)
        .Select(group => (group.Key, group.Count()))
        .OrderByDescending(pair => pair.Item2)
        .ThenBy(pair => pair.Key, StringComparer.Ordinal)
        .ToList();
}

/// <summary>A ROM that several DATs of a lot know, and each game of the lot that holds it.</summary>
public sealed class CatalogSharedRom(long size, string crc)
{
    private readonly List<CatalogSharedRomGame> _games = [];

    public long Size { get; } = size;

    /// <summary>The CRC32 of the ROM, or the SHA-1 of a disk.</summary>
    public string Crc { get; } = crc;

    public IReadOnlyList<CatalogSharedRomGame> Games => _games;

    internal void Add(CatalogSharedRomGame game) => _games.Add(game);
}

/// <summary>A ROM of a game of a DAT that other DATs know too, and the DAT a sort writes its file with.</summary>
public sealed record CatalogSharedRomGame(string Dat, string Game, string Rom, string SortedWith);

/// <summary>A game of a DAT whose 1G1R winners break a rule of the selection.</summary>
public sealed record CatalogAuditAnomalyEntry(string Dat, string GameKey, CatalogAuditAnomaly Kind, IReadOnlyList<string> Winners);

/// <summary>
/// An audit of the catalog held in memory (<c>ISortProcessorService.AuditCatalogAsync</c> without a file), for the
/// interface: the catalog and the options that matter, every DAT with its games, the ROMs several DATs share, the
/// anomalies and the totals. <c>ISortProcessorService.ExportCatalogAuditAsync</c> writes it as the command writes a report.
/// </summary>
/// <param name="OneGameOneRom">Whether 1G1R decided between the releases (<c>ReleaseSelector.Get1G1RState</c>).</param>
/// <param name="IsLot">Whether the catalog is a lot of DATs, whose DATs may share ROMs.</param>
public sealed record CatalogAuditReport(
    string CatalogName,
    OneGameOneRomState OneGameOneRom,
    bool VerifySha1,
    bool IsLot,
    IReadOnlyList<CatalogAuditDat> Dats,
    IReadOnlyList<CatalogSharedRom> SharedRoms,
    IReadOnlyList<CatalogAuditAnomalyEntry> Anomalies,
    CatalogAuditResult Result);
