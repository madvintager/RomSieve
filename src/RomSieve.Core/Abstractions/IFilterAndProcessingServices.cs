using RomSieve.Core.Models;

namespace RomSieve.Core.Abstractions;

/// <summary>
/// Canonical titles and the keys that group files into games, editions and releases.
/// </summary>
public interface IGameKeyService
{
    string NormalizeCanonicalTitle(string title);
    (string NormalizedTitle, string NormalizedSystem) GetCanonicalGameKey(ParsedRomName parsed);
    string SerializeCanonicalGameKey(ParsedRomName parsed);
    string GetEffectiveVersion(ParsedRomName parsed);
    string? ExtractCrackGroup(ParsedRomName parsed);
    int GetMediaTotal(ParsedRomName parsed);
    IReadOnlyList<string> GetCleanedMoreInfo(ParsedRomName parsed);
    string GetReleaseKey(ParsedRomName parsed, bool smartMultidisk = false);
    string GetEditionKey(ParsedRomName parsed, bool smartMultidisk = false);
}

/// <summary>
/// Release comparison criteria: version, revision and date tuples, media category and fidelity, dump cleanliness,
/// effective languages and countries, and their ranks in the priority lists.
/// </summary>
public interface IReleaseScoringService
{
    int GetRegionLanguageAffinity(ParsedRomName parsed, IReadOnlyList<string> priorityLangs, int? rank);
    HashSet<string> GetEffectiveCountries(ParsedRomName item);
    HashSet<string> GetEffectiveLanguages(ParsedRomName item);
    int[] ParseVersionTuple(string? versionStr);
    int[] ParseRevisionTuple(ParsedRomName parsed);
    (int Year, int Month, int Day) ParseDateTuple(string? dateStr);
    string GetEffectiveVideo(ParsedRomName parsed);
    string GetMediaExtension(string? filenameOrPath);
    string GetMediaCategory(string? filenameOrPath);
    int GetMediaFormatFidelityScore(string? filenameOrPath, ParsedRomName? parsed = null);
    bool IsExtendedAdf(ParsedRomName parsed);
    bool IsReleaseClean(ParsedRomName parsed);

    /// <summary>Whether a release is the original one: no crack, trainer, hack, bootleg, fix, translation, development version or re-release.</summary>
    bool IsUnmodifiedRelease(ParsedRomName parsed);

    /// <summary>Quality of the dump of a release, the highest first: verified, then good, then a compilation one of whose titles is a bad dump, then bad (bad, over- or underdump, virus).</summary>
    int GetDumpQualityRank(ParsedRomName parsed);

    /// <summary>How close a release is to the original one, whatever its dump: the highest first.</summary>
    int GetOriginalReleaseScore(ParsedRomName parsed);

    /// <summary>Dump quality and originality of a release in one score: a bad dump always ranks last.</summary>
    int GetReleaseCleanlinessScore(ParsedRomName parsed);
    int? GetCountryPriorityRank(ParsedRomName item, IReadOnlyList<string> priorityCountries);
    int? GetLanguagePriorityRank(ParsedRomName item, IReadOnlyList<string> priorityLangs);
}

/// <summary>
/// Integrity and modification filters deciding whether a file is kept.
/// </summary>
public interface IFilterEvaluator
{
    (bool IsKept, LocalizedMessage? Reason) EvaluateFilter(ParsedRomName item, FilterConfig config);
}

/// <summary>
/// All the filtering and 1G1R functions in one service. A new component should depend on the narrower
/// <see cref="IGameKeyService"/>, <see cref="IReleaseScoringService"/> or <see cref="IFilterEvaluator"/> it needs.
/// </summary>
public interface IRomFilterService : IGameKeyService, IReleaseScoringService, IFilterEvaluator
{
}

/// <summary>
/// Service for generating target paths, cross-platform path sanitization, and collision resolution.
/// </summary>
public interface IPathOrganizerService
{
    string SanitizePathSegment(string? segment, string replacement = "-");
    string FormatWindowsExtendedPath(string path);
    string BuildTargetRelativePath(
        ProcessItem item,
        string pattern,
        bool restoreArticles = true,
        bool subfolderMultidisk = true,
        bool hiddenSubfolder = false);
    string BuildTargetRelativePath(
        ParsedRomName parsed,
        string pattern,
        bool restoreArticles = true,
        bool subfolderMultidisk = true,
        bool hiddenSubfolder = false,
        bool? isMultiMediaOverride = null,
        string? datName = null);

    /// <summary>
    /// Full target path of a file kept by a sort: the destination, the folder of the DAT of a lot (<paramref name="dat"/>,
    /// <see cref="SortConfig.FolderPerDat"/>, under the folders of its path with <see cref="SortConfig.DatFolderMirror"/>),
    /// the folders produced by the pattern (with the multi-disk subfolder, hidden when the playlists are placed in the
    /// parent folder) and the file name, which is the name of its archive in ZIP mode. Used by the transfers and by the
    /// live preview of the pattern. A patched version (<paramref name="patched"/>, with the name, the parsed name and the
    /// DAT of its original ROM) goes, with a pattern of the patched versions (<see cref="SortConfig.PatchedPattern"/>),
    /// into the folders it gives from the root of the destination instead of those of its original ROM.
    /// <paramref name="gameFolderSuffix"/> follows the name of the folder of its game, when a sort gives one to two games
    /// that would share it (<see cref="GameFolderSuffix"/>).
    /// </summary>
    string BuildTargetPath(
        ParsedRomName parsed,
        string fileName,
        SortConfig config,
        bool? isMultiMediaOverride = null,
        DatPlacement? dat = null,
        bool patched = false,
        string? gameFolderSuffix = null);

    /// <summary>
    /// Name of the folder of its game a file goes into (a disc of a multi-disc set, a disc image), without any suffix;
    /// <c>null</c> when it goes into none.
    /// </summary>
    string? GameFolderOf(ParsedRomName parsed, string fileName, SortConfig config, bool isMultiMedia);

    /// <summary>
    /// What tells a game apart in the name of its folder, when two games of the same title would share one: its year
    /// and its publisher (<c> (1991)(Brainstorm)</c>), otherwise its country; empty when its name gives none.
    /// </summary>
    string GameFolderSuffix(ParsedRomName parsed);

    /// <summary>
    /// Unknown variables and unbalanced braces of a directory pattern, which the sort would drop or keep as text. The
    /// pattern of the patched versions (<paramref name="patched"/>) also knows <c>{origin_folder}</c> and <c>{dat_folder}</c>.
    /// </summary>
    PatternCheck CheckPattern(string? pattern, bool patched = false);

    string GenerateM3uFilename(string filenameOrStem);
    (string FinalPath, bool IsCollisionSkipped) ResolveCollision(
        string candidatePath,
        CollisionMode collisionMode,
        ISet<string> claimedPaths);

    /// <summary>
    /// Resolves collisions for a set of files that must stay together (an optical descriptor and its tracks).
    /// The set collides as soon as one of its paths exists on disk or is already claimed. In <see cref="CollisionMode.Rename"/>
    /// mode every file receives the same <c>_NN</c> suffix; in <see cref="CollisionMode.Skip"/> mode the whole set is skipped.
    /// Final paths are claimed in <paramref name="claimedPaths"/> using normalized keys.
    /// </summary>
    (IReadOnlyList<string> FinalPaths, bool IsCollisionSkipped) ResolveSetCollision(
        IReadOnlyList<string> candidatePaths,
        CollisionMode collisionMode,
        ISet<string> claimedPaths);
}

/// <summary>
/// Main orchestrator and exporter for sorting/simulation reports.
/// </summary>
public interface ISortProcessorService
{
    /// <summary>
    /// Runs the pipeline: a simulation, or a real sort when <paramref name="isDryRun"/> is false. With a
    /// <paramref name="selection"/>, a partial sort: the whole collection is still classified and resolved, but only
    /// the chosen games and files are transferred, and the destination cannot be purged.
    /// </summary>
    Task<SortExecutionResult> ExecuteAsync(
        SortConfig config,
        bool isDryRun = true,
        IProgress<SortProgress>? progress = null,
        IProgress<LogMessage>? logProgress = null,
        IProgress<ProcessItem>? itemProcessed = null,
        CancellationToken cancellationToken = default,
        SortSelection? selection = null);

    /// <summary>
    /// Selects the releases on the DAT of <paramref name="config"/> alone, without source nor destination: one item per
    /// game of the DAT (a set per machine for MAME), named, identified and filtered as the file of a complete collection
    /// named after the DAT would be, then the same release selection as a run (filters, 1G1R, MAME sets required).
    /// The filtered DAT holds the games kept. Nothing is read but the DAT and the MAME category and rating files.
    /// </summary>
    Task<CatalogSelectionResult> SelectFromCatalogAsync(
        SortConfig config,
        IProgress<SortProgress>? progress = null,
        IProgress<LogMessage>? logProgress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// <see cref="SelectFromCatalogAsync"/>, then writes the filtered DAT to <paramref name="outputPath"/> (Logiqx XML or
    /// CLRMAMEPRO, <see cref="DatExportFormat.Auto"/> following the extension), or the names of its games, one per line
    /// (<see cref="DatExportFormat.NameList"/>). Nothing is written when no game is kept.
    /// </summary>
    Task<CatalogSelectionResult> ExportCatalogDatAsync(
        SortConfig config,
        string outputPath,
        DatExportFormat format = DatExportFormat.LogiqxXml,
        IProgress<SortProgress>? progress = null,
        IProgress<LogMessage>? logProgress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Audits the catalog of <paramref name="config"/> without source nor destination: the games of every DAT, chosen as
    /// the filtered DAT of the catalog chooses them, written to a JSON or CSV report (by the extension of
    /// <paramref name="outputPath"/>, any other refused by an <see cref="ArgumentException"/>) with, for each game, its
    /// status and why, its 1G1R winner and the criterion that decided, and, in a lot, the other DATs that know its ROMs and
    /// the DAT a sort of a complete collection would write its files with. The 1G1R winners of each game are checked; an
    /// anomaly is logged as a warning. The report is written as it goes; a report stopped or in error leaves no file.
    /// </summary>
    Task<CatalogAuditResult> AuditCatalogAsync(
        SortConfig config,
        string outputPath,
        IProgress<SortProgress>? progress = null,
        IProgress<LogMessage>? logProgress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The same audit of the catalog, kept in memory for the interface (<see cref="CatalogAuditReport"/>): each game as a
    /// light line, without the item the selection decided on. A lot reports each DAT to <paramref name="progress"/>
    /// (<c>progress.auditing_dats</c>).
    /// </summary>
    Task<CatalogAuditReport> AuditCatalogAsync(
        SortConfig config,
        IProgress<SortProgress>? progress = null,
        IProgress<LogMessage>? logProgress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes an audit already made (<paramref name="report"/>) as <see cref="AuditCatalogAsync(SortConfig, string, IProgress{SortProgress}?, IProgress{LogMessage}?, CancellationToken)"/>
    /// writes it: JSON or CSV by the extension (any other refused by an <see cref="ArgumentException"/>), no file left
    /// when it fails or is stopped.
    /// </summary>
    Task ExportCatalogAuditAsync(
        CatalogAuditReport report,
        string outputPath,
        IProgress<LogMessage>? logProgress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Says which files of a torrent to download, on the DAT of <paramref name="config"/> alone: each file is matched by
    /// its name with a game of the DAT, then the releases the torrent holds are selected as a sort of the whole torrent
    /// would select them (filters, 1G1R, complete sets). The content of no file is read, nothing is downloaded, and
    /// nothing is written at a path of the torrent. When the options would keep files that no game is named as, from their
    /// name alone (<see cref="TorrentSelectionResult.ProposedReleases"/>), <paramref name="chooseUnknown"/> gives, on the
    /// thread of the selection, the ones to choose too among all the unknown releases
    /// (<see cref="TorrentSelectionResult.UnknownReleases"/>); none is without it. With <paramref name="output"/>, the list
    /// of the files chosen and the report are written, whole or not at all; nothing is written when no file is chosen. MAME
    /// sets and software lists are refused by a <see cref="TorrentCatalogException"/>, an output that would replace the
    /// torrent, the DAT or the other output by an <see cref="InvalidOperationException"/>.
    /// <para>
    /// Compared with a <paramref name="collection"/> (<see cref="ReadCollectionAsync"/>), the releases are selected among
    /// those it has and those of the torrent, and only what it lacks is downloaded; a better version than one it has
    /// complete is too with <see cref="SortConfig.DownloadBetterVersions"/>, or when it is forced by hand. A collection read
    /// with another version of the DAT or other options of identification is refused by an
    /// <see cref="InvalidOperationException"/>.
    /// </para>
    /// </summary>
    Task<TorrentSelectionResult> SelectTorrentFilesAsync(
        SortConfig config,
        TorrentFileList torrent,
        TorrentSelectionOutput? output = null,
        Func<TorrentSelectionResult, Task<IReadOnlyList<TorrentUnknownRelease>>>? chooseUnknown = null,
        IProgress<SortProgress>? progress = null,
        IProgress<LogMessage>? logProgress = null,
        CancellationToken cancellationToken = default,
        OwnedCollection? collection = null);

    /// <summary>
    /// Reads the games of the DAT that <paramref name="folders"/> hold, each with its subfolders, to compare a torrent with
    /// them: the files are identified by their content as those of a source, with the options of identification of
    /// <paramref name="config"/>, whose own source and destination are not read. A CHD or an RVZ that the DAT does not
    /// know is told by its name, whatever <see cref="SortConfig.MatchChdByName"/> says. Nothing is written but the caches,
    /// kept even when the read is interrupted. A missing folder is a <see cref="DirectoryNotFoundException"/>; MAME sets and
    /// software lists are refused by a <see cref="TorrentCatalogException"/>.
    /// </summary>
    Task<OwnedCollection> ReadCollectionAsync(
        SortConfig config,
        IReadOnlyList<string> folders,
        IProgress<SortProgress>? progress = null,
        IProgress<LogMessage>? logProgress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The games of a torrent as the simulation of a sort shows those of a source: selected as
    /// <see cref="SelectTorrentFilesAsync"/> selects them, manual 1G1R choices of <paramref name="config"/> included, each
    /// with the files the torrent holds of it (<see cref="ProcessItem.Torrent"/>). Neither the source nor the destination
    /// is read, and nothing is written. MAME sets and software lists are refused by a <see cref="TorrentCatalogException"/>.
    /// Compared with a <paramref name="collection"/>, a game it has is a <see cref="FileStatus.Duplicate"/>, and the versions
    /// it has of the games of the torrent, which the torrent does not hold, are items without
    /// <see cref="ProcessItem.Torrent"/> (<see cref="ProcessItem.Owned"/>).
    /// </summary>
    Task<TorrentSimulation> SimulateTorrentAsync(
        SortConfig config,
        TorrentFileList torrent,
        IProgress<SortProgress>? progress = null,
        IProgress<LogMessage>? logProgress = null,
        CancellationToken cancellationToken = default,
        OwnedCollection? collection = null);

    /// <summary>
    /// The files of a torrent to download, from the items of its simulation as they are now: the ones kept, once versions are
    /// forced there (<see cref="RecalculateGameItems"/>, with the same <paramref name="config"/>), as
    /// <see cref="SelectTorrentFilesAsync"/> would choose them with those choices. <paramref name="selection"/> gives the
    /// games the user wants among those kept, all of them when <c>null</c>. A file several items hold is downloaded as soon as
    /// one of them is wanted. The items are read, not changed. The result also tells the versions forced that a sort of
    /// those files would leave out (<see cref="TorrentSelectionResult.ForcedLeftOutBySort"/>).
    /// </summary>
    TorrentSelectionResult ChooseTorrentFiles(TorrentSimulation simulation, SortConfig config, SortSelection? selection = null);

    /// <summary>
    /// Writes the files chosen of a torrent (<paramref name="result"/>): the list and the report of <paramref name="output"/>,
    /// as <see cref="SelectTorrentFilesAsync"/> writes them, with the same refusals; nothing when no file is chosen.
    /// </summary>
    Task WriteTorrentSelectionAsync(
        TorrentSelectionResult result,
        TorrentSelectionOutput output,
        DatCatalog? catalog = null,
        IProgress<LogMessage>? logProgress = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes the CSV report of the files of a torrent (<paramref name="result"/>), the one <see cref="SelectTorrentFilesAsync"/>
    /// writes, whole or not at all. A report that would replace the torrent (<paramref name="torrentPath"/>) or the DAT is
    /// refused by an <see cref="InvalidOperationException"/>.
    /// </summary>
    Task ExportTorrentReportAsync(
        TorrentSelectionResult result,
        string torrentPath,
        string reportPath,
        DatCatalog? catalog = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Selects again the releases of one game (<paramref name="gameItems"/>), after a manual 1G1R choice.
    /// <paramref name="allItems"/>, every item of the run, lets the MAME sets the game needs (BIOS, devices) be kept.
    /// </summary>
    void RecalculateGameItems(
        IList<ProcessItem> gameItems,
        SortConfig config,
        DatCatalog? datCatalog = null,
        IReadOnlyCollection<ProcessItem>? allItems = null);

    ProcessStats RecomputeStats(
        IReadOnlyCollection<ProcessItem> items,
        ProcessStats? baseStats = null);

    /// <summary>
    /// Content of a destination besides the RomSieve marker and quarantine, and presence of the marker: a real sort
    /// asks to complete or purge a destination with content, and warns more strongly when RomSieve did not mark it.
    /// </summary>
    DestinationState InspectDestination(string path);

    Task ExportReportToJsonAsync(IEnumerable<ProcessItem> items, ProcessStats stats, string outputPath, CancellationToken cancellationToken = default);
    Task ExportReportToCsvAsync(IEnumerable<ProcessItem> items, string outputPath, CancellationToken cancellationToken = default);
    Task ExportMissListToCsvAsync(IEnumerable<DatRomEntry> missingRoms, DatCatalog datCatalog, string outputPath, CancellationToken cancellationToken = default);
    Task ExportMissListToTxtAsync(IEnumerable<DatRomEntry> missingRoms, DatCatalog datCatalog, string outputPath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Writes the fixdat of <paramref name="datCatalog"/> (Logiqx XML): the games of the DAT reduced to their missing ROMs.
    /// </summary>
    Task<DatCatalog> ExportFixDatAsync(IEnumerable<DatRomEntry> missingRoms, DatCatalog datCatalog, string outputPath, CancellationToken cancellationToken = default);
    Task<DatCatalog> ExportDatAsync(
        IEnumerable<ProcessItem> items,
        string outputPath,
        DatExportFormat format = DatExportFormat.LogiqxXml,
        DatCatalog? datCatalog = null,
        DatHeader? headerOverride = null,
        bool validOnly = true,
        bool computeMissingHashes = true,
        IProgress<(int Current, int Total, string Filename)>? progress = null,
        CancellationToken cancellationToken = default);
    Task<DatCatalog> ExportDatToXmlAsync(
        IEnumerable<ProcessItem> items,
        string outputPath,
        DatCatalog? datCatalog = null,
        DatHeader? headerOverride = null,
        bool validOnly = true,
        bool computeMissingHashes = true,
        IProgress<(int Current, int Total, string Filename)>? progress = null,
        CancellationToken cancellationToken = default);
    Task<DatCatalog> ExportDatToClrMameProAsync(
        IEnumerable<ProcessItem> items,
        string outputPath,
        DatCatalog? datCatalog = null,
        DatHeader? headerOverride = null,
        bool validOnly = true,
        bool computeMissingHashes = true,
        IProgress<(int Current, int Total, string Filename)>? progress = null,
        CancellationToken cancellationToken = default);
}
