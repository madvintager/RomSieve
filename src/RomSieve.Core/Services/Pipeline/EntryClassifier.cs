using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// Individual file identification against DAT catalog, parsing, and initial filtering.
/// </summary>
public sealed partial class EntryClassifier
{
    private readonly SortConfig _config;
    private readonly DatCatalog? _datCatalog;

    /// <summary>
    /// Convention of the DAT, detected once per run: a DAT whose convention stays unknown would otherwise be analysed
    /// again (all its games) for every file classified.
    /// </summary>
    private NamingConvention? _datConvention;
    private readonly ICrcCacheService _crcCache;
    private readonly IChecksumService _checksumService;
    private readonly INoIntroRedumpParser _romParser;
    private readonly IRomFilterService _filterService;
    private readonly IOpticalCompanionService _opticalService;
    private readonly ILocalizationService _i18n;

    /// <summary>
    /// DAT entries matched by at least one scanned file, compared by reference: a file matching
    /// several identical entries (the same ROM in several games) marks all of them as present.
    /// </summary>
    public HashSet<DatRomEntry> MatchedDatEntries { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Names of the ROMs of each DAT game that a file was identified as, the completeness of a game of the DAT: a file
    /// counts for the single entry it is identified through, the one it is written as, and not for the identical
    /// entries of other games (tracks shared by the disks of a set), which <see cref="MatchedDatEntries"/> holds.
    /// </summary>
    public Dictionary<string, HashSet<string>> GameMatchedRoms { get; } = new(StringComparer.OrdinalIgnoreCase);

    // The format of each game of several ROMs (FormatExtensionOf), computed once: the files are classified in parallel
    private readonly ConcurrentDictionary<DatGame, string?> _formatExtensions = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// DAT entries of the games designated by the file name of a CHD (<see cref="SortConfig.MatchChdByName"/>):
    /// not verified by a hash, so neither matched nor missing.
    /// </summary>
    public HashSet<DatRomEntry> NameMatchedDatEntries { get; } = new(ReferenceEqualityComparer.Instance);

    public EntryClassifier(
        SortConfig config,
        DatCatalog? datCatalog,
        ICrcCacheService crcCache,
        IChecksumService checksumService,
        INoIntroRedumpParser romParser,
        IRomFilterService filterService,
        ILocalizationService i18n,
        IOpticalCompanionService opticalService)
    {
        _config = config;
        _datCatalog = datCatalog;
        _crcCache = crcCache;
        _checksumService = checksumService;
        _romParser = romParser;
        _filterService = filterService;
        _i18n = i18n;
        _opticalService = opticalService;
        _archiveChecker = new ArchiveContentChecker(checksumService, crcCache.Headers);
        _datFilesItsGames = new Lazy<bool>(() => datCatalog is not null && DatCategory.FilesItsGames(datCatalog));
    }

    private readonly ArchiveContentChecker _archiveChecker;

    // Whether the DAT gives a category to one of its games at least, read once: the files are classified in parallel
    private readonly Lazy<bool> _datFilesItsGames;

    public async Task<List<ProcessItem>> ClassifyAllAsync(
        IReadOnlyList<ScanEntry> scanEntries,
        CancellationToken cancellationToken = default,
        IProgress<SortProgress>? progress = null,
        long totalBytes = 0)
    {
        var totalFiles = scanEntries.Count;
        if (totalBytes <= 0 && totalFiles > 0)
        {
            totalBytes = scanEntries.Sum(e => e.FileSize + e.RelatedEntries.Sum(r => r.FileSize));
        }

        var degree = ResolveHashingParallelism(_config.HashingParallelism);
        var items = _datCatalog is not null && degree > 1
            ? await ClassifyWithParallelHashingAsync(scanEntries, degree, totalBytes, cancellationToken, progress).ConfigureAwait(false)
            : await ClassifySequentiallyAsync(scanEntries, totalBytes, cancellationToken, progress).ConfigureAwait(false);

        if (_datCatalog is not null)
        {
            GroupUnlinkedDatCompanionItems(items);
        }

        progress?.Report(new SortProgress(0, 0, 0, 0, 0.0, LocalizedMessage.Create("progress.saving_cache")));
        await _crcCache.SaveAsync(cancellationToken).ConfigureAwait(false);
        return items;
    }

    /// <summary>Highest number of files hashed at the same time.</summary>
    public const int MaxHashingParallelism = 8;

    /// <summary>
    /// Number of files hashed at the same time: <paramref name="configured"/> between 1 and
    /// <see cref="MaxHashingParallelism"/>, or, for <see cref="SortConfig.AutoHashingParallelism"/> (0),
    /// one per processor up to 4.
    /// </summary>
    public static int ResolveHashingParallelism(int configured) =>
        configured == SortConfig.AutoHashingParallelism
            ? Math.Clamp(Environment.ProcessorCount, 1, 4)
            : Math.Clamp(configured, 1, MaxHashingParallelism);

    /// <summary>
    /// CRC32 of a scanned file (<see langword="null"/> without a DAT, empty when it was not computed)
    /// and size of its copier header, computed before its classification. A renamed descriptor has those it has once its
    /// tracks are named as in the DAT (<see cref="RecognizeRenamedDescriptor"/>), with this size
    /// (<paramref name="RewrittenSize"/>), and each file of its disc the entry it is (<paramref name="Entry"/>).
    /// </summary>
    internal readonly record struct Fingerprint(
        string? Crc, int HeaderOffset, string? Sha1 = null, ChdInfo? Chd = null, string? ChdError = null, LocalizedMessage? ArchiveDamage = null,
        long? RewrittenSize = null, DatRomEntry? Entry = null)
    {
        /// <summary>Size of the file compared with the DAT: without its copier header.</summary>
        public long EffectiveSize(ScanEntry entry) => RewrittenSize ?? (HeaderOffset > 0 ? entry.FileSize - HeaderOffset : entry.FileSize);
    }

    /// <summary>Fingerprints of a scanned entry and of its companion files.</summary>
    internal sealed record EntryFingerprints(Fingerprint Main, Fingerprint[] Related);

    private async Task<List<ProcessItem>> ClassifySequentiallyAsync(
        IReadOnlyList<ScanEntry> scanEntries,
        long totalBytes,
        CancellationToken cancellationToken,
        IProgress<SortProgress>? progress)
    {
        var totalFiles = scanEntries.Count;
        var items = new List<ProcessItem>(totalFiles);
        var sw = Stopwatch.StartNew();
        var classifiedCount = 0;
        var classifiedBytes = 0L;

        foreach (var entry in scanEntries)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (entry.FileSize > 10 * 1024 * 1024)
            {
                ReportProgress(progress, sw, classifiedCount, totalFiles, classifiedBytes, totalBytes, entry.DisplayName);
            }

            var fingerprints = await ComputeSetFingerprintsAsync(entry, cancellationToken).ConfigureAwait(false);
            items.Add(ClassifySet(entry, RecognizeRenamedDescriptor(entry, fingerprints)));

            classifiedCount++;
            classifiedBytes += entry.FileSize + entry.RelatedEntries.Sum(r => r.FileSize);
            ReportProgress(progress, sw, classifiedCount, totalFiles, classifiedBytes, totalBytes, entry.DisplayName);
        }

        return items;
    }

    /// <summary>
    /// Computes the fingerprints of up to <paramref name="degree"/> entries at the same time, then classifies
    /// the entries one by one in the scan order: only the reads run in parallel, so the items, their order and
    /// the matched DAT entries are the same as with a sequential classification.
    /// </summary>
    private async Task<List<ProcessItem>> ClassifyWithParallelHashingAsync(
        IReadOnlyList<ScanEntry> scanEntries,
        int degree,
        long totalBytes,
        CancellationToken cancellationToken,
        IProgress<SortProgress>? progress)
    {
        var fingerprints = await ComputeFingerprintsAsync(scanEntries, degree, totalBytes, cancellationToken, progress).ConfigureAwait(false);
        var items = new List<ProcessItem>(scanEntries.Count);
        for (var index = 0; index < scanEntries.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            items.Add(ClassifySet(scanEntries[index], RecognizeRenamedDescriptor(scanEntries[index], fingerprints[index])));
        }

        return items;
    }

    /// <summary>Item of an entry with those of its companion files, from their fingerprints.</summary>
    internal ProcessItem ClassifySet(ScanEntry entry, EntryFingerprints fingerprints)
    {
        var item = Classify(entry, fingerprints.Main);
        for (var i = 0; i < entry.RelatedEntries.Count; i++)
        {
            AddRelatedItem(item, Classify(entry.RelatedEntries[i], fingerprints.Related[i]));
        }

        return item;
    }

    /// <summary>
    /// Fingerprints of every entry and of its companion files, computed for up to <paramref name="degree"/> entries at
    /// the same time (one after the other for 1), in the order of <paramref name="scanEntries"/>. Only reads: nothing of
    /// the classification depends on the order in which they end.
    /// </summary>
    internal async Task<EntryFingerprints[]> ComputeFingerprintsAsync(
        IReadOnlyList<ScanEntry> scanEntries,
        int degree,
        long totalBytes,
        CancellationToken cancellationToken,
        IProgress<SortProgress>? progress)
    {
        var totalFiles = scanEntries.Count;
        var fingerprints = new EntryFingerprints[totalFiles];
        var sw = Stopwatch.StartNew();
        var progressLock = new Lock();
        var hashedCount = 0;
        var hashedBytes = 0L;

        var options = new ParallelOptions { MaxDegreeOfParallelism = degree, CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(Enumerable.Range(0, totalFiles), options, async (index, token) =>
        {
            var entry = scanEntries[index];
            if (entry.FileSize > 10 * 1024 * 1024)
            {
                lock (progressLock)
                {
                    ReportProgress(progress, sw, hashedCount, totalFiles, hashedBytes, totalBytes, entry.DisplayName);
                }
            }

            fingerprints[index] = await ComputeSetFingerprintsAsync(entry, token).ConfigureAwait(false);

            // Counters and reports are serialized so that the reported progress never goes backwards
            lock (progressLock)
            {
                hashedCount++;
                hashedBytes += entry.FileSize + entry.RelatedEntries.Sum(r => r.FileSize);
                ReportProgress(progress, sw, hashedCount, totalFiles, hashedBytes, totalBytes, entry.DisplayName);
            }
        }).ConfigureAwait(false);

        return fingerprints;
    }

    /// <summary>Fingerprints of an entry and of its companion files, one after the other.</summary>
    private async Task<EntryFingerprints> ComputeSetFingerprintsAsync(ScanEntry entry, CancellationToken cancellationToken)
    {
        var main = await ComputeFingerprintAsync(entry, cancellationToken).ConfigureAwait(false);
        var related = new Fingerprint[entry.RelatedEntries.Count];
        for (var i = 0; i < related.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            related[i] = await ComputeFingerprintAsync(entry.RelatedEntries[i], cancellationToken).ConfigureAwait(false);
        }

        return new EntryFingerprints(main, related);
    }

    /// <summary>Adds a companion file to the item of its set: a damaged track damages the set, a kept set keeps its tracks.</summary>
    internal static void AddRelatedItem(ProcessItem item, ProcessItem relItem)
    {
        // A track damaged in its archive makes its whole set damaged
        if (ArchiveContentChecker.IsDamage(relItem.StatusReason) && !ArchiveContentChecker.IsDamage(item.StatusReason))
        {
            item.Status = FileStatus.Unmatched;
            item.StatusReason = relItem.StatusReason;
            item.IdentificationFailure = IdentificationFailure.DamagedArchive;
        }
        else if (item.Status == FileStatus.Valid)
        {
            relItem.Status = FileStatus.Valid;
            relItem.StatusReason = null;
        }
        item.RelatedItems.Add(relItem);
    }

    private void ReportProgress(
        IProgress<SortProgress>? progress,
        Stopwatch sw,
        int processedCount,
        int totalFiles,
        long processedBytes,
        long totalBytes,
        string displayName)
    {
        if (progress is null)
        {
            return;
        }

        var etaSeconds = EtaEstimator.EstimateSeconds(sw.Elapsed.TotalSeconds, processedCount, totalFiles, processedBytes, totalBytes);
        progress.Report(new SortProgress(
            ProcessedCount: processedCount,
            TotalCount: totalFiles,
            ProcessedBytes: processedBytes,
            TotalBytes: totalBytes,
            EtaSeconds: etaSeconds,
            Message: LocalizedMessage.Create("progress.analyzing_file", ("name", displayName))));
    }

    /// <summary>
    /// Gathers the files of a game of several ROMs that the scan did not link (no descriptor naming them) under one item:
    /// the descriptor when the game has one, otherwise its first file. The files gathered leave <paramref name="items"/>.
    /// </summary>
    internal void GroupUnlinkedDatCompanionItems(List<ProcessItem> items)
    {
        if (_datCatalog is null)
        {
            return;
        }

        var gameGroups = new Dictionary<string, List<ProcessItem>>(StringComparer.OrdinalIgnoreCase);
        foreach (var it in items)
        {
            if (string.IsNullOrEmpty(it.TargetFilename))
            {
                continue;
            }

            var game = _datCatalog.GetGameForRom(it.TargetFilename, it.DatGameName);
            if (game is not null && game.Roms.Count > 1)
            {
                if (!gameGroups.TryGetValue(game.Name, out var gList))
                {
                    gList = [];
                    gameGroups[game.Name] = gList;
                }
                gList.Add(it);
            }
        }

        var itemsToRemove = new HashSet<ProcessItem>(ReferenceEqualityComparer.Instance);
        foreach (var (_, gItems) in gameGroups)
        {
            if (gItems.Count <= 1)
            {
                continue;
            }

            var primaryItem = gItems.FirstOrDefault(it =>
            {
                var ext = Path.GetExtension(it.DisplayName);
                return _opticalService.IsDescriptor(ext);
            }) ?? gItems.FirstOrDefault(it => it is { DatGameName: { } game, TargetFilename: { } target } && IsNamedAfter(target, game)) ?? gItems[0];

            foreach (var other in gItems)
            {
                if (ReferenceEquals(other, primaryItem))
                {
                    continue;
                }

                if (!primaryItem.RelatedItems.Any(r => string.Equals(r.SourcePath, other.SourcePath, StringComparison.OrdinalIgnoreCase)))
                {
                    if (primaryItem.Status == FileStatus.Valid)
                    {
                        other.Status = FileStatus.Valid;
                        other.StatusReason = null;
                    }
                    primaryItem.RelatedItems.Add(other);
                }
                itemsToRemove.Add(other);
            }
        }

        if (itemsToRemove.Count > 0)
        {
            items.RemoveAll(it => itemsToRemove.Contains(it));
        }
    }

    /// <summary>
    /// Reads what the classification of an entry needs from the disk: its CRC32 when a DAT is loaded and its size
    /// (or its size without copier header) exists in the DAT, from the CRC cache when possible. Safe to call
    /// for several entries in parallel.
    /// </summary>
    private async Task<Fingerprint> ComputeFingerprintAsync(ScanEntry entry, CancellationToken cancellationToken)
    {
        // A damaged member is never identified: its CRC32 is not taken from the archive
        if (_config.VerifyArchiveContents &&
            !string.IsNullOrEmpty(entry.ArchivePath) &&
            !string.IsNullOrEmpty(entry.ArchiveMember) &&
            _archiveChecker.FindMemberDamage(entry.ArchivePath, entry.ArchiveMember, cancellationToken) is { } damage)
        {
            return new Fingerprint(_datCatalog is null ? null : string.Empty, 0, ArchiveDamage: damage);
        }

        var (chd, chdError) = ReadChdIfAny(entry);
        if (_datCatalog is null)
        {
            return new Fingerprint(null, 0, Chd: chd, ChdError: chdError);
        }

        var sourcePath = entry.SourcePath;
        var fileSize = entry.FileSize;
        var fileCrc = entry.PrecomputedCrc;
        var headerOffset = 0;

        if (fileCrc is null)
        {
            var isCandidate = _datCatalog.KnownSizes.Contains(fileSize);
            if (!isCandidate && _config.Filters.DetectCopierHeaders && fileSize > 16)
            {
                try
                {
                    var hBytes = new byte[64];
                    await using var fs = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                    var read = await fs.ReadAsync(hBytes.AsMemory(0, 64), cancellationToken).ConfigureAwait(false);
                    headerOffset = _checksumService.DetectCopierHeader(hBytes.AsSpan(0, read), fileSize);
                    if (headerOffset > 0 && _datCatalog.KnownSizes.Contains(fileSize - headerOffset))
                    {
                        isCandidate = true;
                    }
                }
                catch (IOException)
                {
                }
            }

            if (isCandidate)
            {
                if (headerOffset == 0)
                {
                    fileCrc = _crcCache.Get(sourcePath);
                    if (fileCrc is null)
                    {
                        try
                        {
                            fileCrc = await _checksumService.ComputeFileCrc32Async(sourcePath, cancellationToken: cancellationToken).ConfigureAwait(false);
                            _crcCache.Set(sourcePath, fileCrc);
                        }
                        catch (IOException)
                        {
                            fileCrc = string.Empty;
                        }
                    }
                }
                else
                {
                    try
                    {
                        fileCrc = await _checksumService.ComputeFileCrc32Async(sourcePath, offset: headerOffset, cancellationToken: cancellationToken).ConfigureAwait(false);
                    }
                    catch (IOException)
                    {
                        fileCrc = string.Empty;
                    }
                }
            }
            else
            {
                fileCrc = string.Empty;
            }
        }

        var sha1 = await ComputeSha1IfVerifiedAsync(entry, fileCrc, headerOffset, cancellationToken).ConfigureAwait(false);
        return new Fingerprint(fileCrc, headerOffset, sha1, chd, chdError);
    }

    /// <summary>
    /// Header and tracks of a CHD file outside an archive (124 bytes and the metadata, never the data),
    /// or the reason why it is not a readable CHD.
    /// </summary>
    private (ChdInfo? Chd, string? Error) ReadChdIfAny(ScanEntry entry)
    {
        if (!string.IsNullOrEmpty(entry.ArchiveMember)
            || !string.Equals(Path.GetExtension(entry.SourcePath), ".chd", StringComparison.OrdinalIgnoreCase))
        {
            return (null, null);
        }

        try
        {
            return (_crcCache.Headers.ReadChdInfo(entry.SourcePath, _checksumService), null);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>
    /// SHA-1 of an entry, only when <see cref="SortConfig.VerifySha1"/> is enabled and the entry matches by CRC32
    /// a DAT entry that provides a SHA-1. <see langword="null"/> when it is not needed or cannot be read
    /// (the CRC32 match then stands).
    /// </summary>
    private async Task<string?> ComputeSha1IfVerifiedAsync(ScanEntry entry, string? fileCrc, int headerOffset, CancellationToken cancellationToken)
    {
        if (!_config.VerifySha1 || _datCatalog is null || string.IsNullOrEmpty(fileCrc))
        {
            return null;
        }

        // A lot answers from its index, without reading a DAT
        var effectiveSize = headerOffset > 0 ? entry.FileSize - headerOffset : entry.FileSize;
        if (!_datCatalog.MayHaveSha1(effectiveSize, fileCrc))
        {
            return null;
        }

        try
        {
            if (!string.IsNullOrEmpty(entry.ArchivePath) && !string.IsNullOrEmpty(entry.ArchiveMember))
            {
                return await _checksumService.ComputeArchiveMemberSha1Async(entry.ArchivePath, entry.ArchiveMember, cancellationToken).ConfigureAwait(false);
            }

            if (headerOffset > 0)
            {
                return await _checksumService.ComputeFileSha1Async(entry.SourcePath, headerOffset, cancellationToken).ConfigureAwait(false);
            }

            var sha1 = _crcCache.GetSha1(entry.SourcePath);
            if (sha1 is null)
            {
                sha1 = await _checksumService.ComputeFileSha1Async(entry.SourcePath, cancellationToken: cancellationToken).ConfigureAwait(false);
                _crcCache.SetSha1(entry.SourcePath, fileCrc, sha1);
            }

            return sha1;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Identifies an entry against the DAT from its <paramref name="fingerprint"/>, parses its name and applies
    /// the initial filters. Runs in the scan order: it updates <see cref="MatchedDatEntries"/> and
    /// <see cref="GameMatchedRoms"/>.
    /// </summary>
    internal ProcessItem Classify(ScanEntry entry, Fingerprint fingerprint)
    {
        var item = ClassifyCore(entry, fingerprint);
        item.Chd = fingerprint.Chd;

        // A file damaged in its archive is isolated, whatever its name
        if (fingerprint.ArchiveDamage is { } damage)
        {
            item.Status = FileStatus.Unmatched;
            item.StatusReason = damage;
            item.IdentificationFailure = IdentificationFailure.DamagedArchive;
        }

        return item;
    }

    private ProcessItem ClassifyCore(ScanEntry entry, Fingerprint fingerprint)
    {
        var sourcePath = entry.SourcePath;
        var fileSize = entry.FileSize;
        var archPath = entry.ArchivePath;
        var archMember = entry.ArchiveMember;
        var displayName = entry.DisplayName;

        var convention = ResolveConvention();

        // A damaged or incomplete CHD is isolated, whatever its name
        if (fingerprint.ChdError is { } chdError)
        {
            return new ProcessItem
            {
                SourcePath = sourcePath,
                FileSize = fileSize,
                Parsed = _romParser.ParseRomFilename(displayName, sourcePath, fileSize, convention),
                Status = FileStatus.Unmatched,
                StatusReason = LocalizedMessage.Create("reason.chd_invalid", ("error", LocalizedMessage.Verbatim(chdError))),
                IdentificationFailure = IdentificationFailure.InvalidChd
            };
        }

        if (_datCatalog is not null)
        {
            var fileCrc = fingerprint.Crc;
            var effectiveSize = fingerprint.EffectiveSize(entry);
            var matches = FindMatches(entry, fingerprint, out var sha1Mismatch);
            var match = fingerprint.Entry is { } entryOfSet && matches.Contains(entryOfSet)
                ? entryOfSet
                : _datCatalog.SelectMatch(matches, Path.GetFileName(displayName));

            if (match is not null)
            {
                // Every matching entry is present, but the file is identified through a single deterministic entry,
                // the only one it makes its game complete with
                MatchedDatEntries.UnionWith(matches);
                if (_datCatalog.GetGameForEntry(match) is { } matchedGame)
                {
                    if (!GameMatchedRoms.TryGetValue(matchedGame.Name, out var romSet))
                    {
                        romSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        GameMatchedRoms[matchedGame.Name] = romSet;
                    }
                    romSet.Add(match.Name);
                }

                // A disk is named without extension in the DAT; a MAME short name is not a parsable title,
                // so the file name is parsed instead
                var targetName = match.IsDisk && !Path.HasExtension(match.Name) ? match.Name + ".chd" : match.Name;
                var game = _datCatalog.GetGameForEntry(match);
                var parsed = _romParser.ParseRomFilename(targetName, sourcePath, effectiveSize, convention);
                if (match.IsDisk && !parsed.IsConform)
                {
                    parsed = _romParser.ParseRomFilename(displayName, sourcePath, fileSize, convention);
                }

                parsed = WithGameName(parsed, game, targetName, sourcePath, effectiveSize, convention);
                var item = BuildIdentifiedItem(entry, parsed, game, targetName);
                item.Crc32 = !string.IsNullOrEmpty(match.Crc) ? match.Crc : fileCrc ?? string.Empty;
                item.Md5 = match.Md5;
                item.Sha1 = match.Sha1;

                // The CRC32 is that of the data after the header: the patches look for both forms
                item.CopierHeaderSize = fingerprint.HeaderOffset;
                return item;
            }

            // A CHD cannot be compared with the tracks of a Redump DAT: optionally, its file name designates the game,
            // and the match is reported as not verified (its entries are counted apart from the matched ones)
            if (_config.MatchChdByName
                && fingerprint.Chd is not null
                && _datCatalog.GameByName.TryGetValue(Path.GetFileNameWithoutExtension(displayName), out var namedGame))
            {
                NameMatchedDatEntries.UnionWith(namedGame.Roms);
                var parsed = _romParser.ParseRomFilename(namedGame.Name + ".chd", sourcePath, fileSize, convention);
                var item = BuildIdentifiedItem(entry, parsed, namedGame, displayName);
                item.IsIdentifiedByName = true;
                return item;
            }

            var parsedUnmatched = _romParser.ParseRomFilename(displayName, sourcePath, fileSize, convention);
            var unmatched = new ProcessItem
            {
                SourcePath = sourcePath,
                FileSize = fileSize,
                Parsed = parsedUnmatched,
                Crc32 = fileCrc ?? string.Empty,
                Sha1 = fingerprint.Sha1,
                ArchivePath = archPath,
                ArchiveMember = archMember,
                ArchiveTotalMemberCount = entry.ArchiveTotalMemberCount,
                ArchiveFileSize = entry.ArchiveFileSize,
                Status = FileStatus.Unmatched,
                StatusReason = sha1Mismatch ?? LocalizedMessage.Create("reason.unmatched_not_in_dat"),
                IdentificationFailure = sha1Mismatch is null ? IdentificationFailure.NotInDat : IdentificationFailure.Sha1Mismatch
            };

            if (unmatched.IdentificationFailure == IdentificationFailure.NotInDat
                && EvaluateNotInDat(parsedUnmatched, _config.Filters, _filterService) is { IsExcluded: true } notInDat)
            {
                unmatched.Status = FileStatus.Excluded;
                unmatched.StatusReason = notInDat.Reason;
            }

            return unmatched;
        }

        // DAT-less mode: direct filename analysis
        var directParsed = _romParser.ParseRomFilename(displayName, sourcePath, fileSize, convention);
        var directItem = new ProcessItem
        {
            SourcePath = sourcePath,
            FileSize = fileSize,
            Parsed = directParsed,
            ArchivePath = archPath,
            ArchiveMember = archMember,
            ArchiveTotalMemberCount = entry.ArchiveTotalMemberCount,
            ArchiveFileSize = entry.ArchiveFileSize
        };

        ApplyInitialFilters(directItem);
        return directItem;
    }

    /// <summary>
    /// Entries of the DAT the file matches: by size and CRC32, or, for a CHD, the disks of the SHA-1 of its header; with a
    /// verified SHA-1, only those without SHA-1 or with the same one, <paramref name="sha1Mismatch"/> telling why none is
    /// left when every entry had another SHA-1. Empty without a DAT.
    /// </summary>
    private IReadOnlyList<DatRomEntry> FindMatches(ScanEntry entry, Fingerprint fingerprint, out LocalizedMessage? sha1Mismatch)
    {
        sha1Mismatch = null;
        if (_datCatalog is null)
        {
            return [];
        }

        var matches = !string.IsNullOrEmpty(fingerprint.Crc)
            ? _datCatalog.FindAllMatches(fileSize: fingerprint.EffectiveSize(entry), crc: fingerprint.Crc)
            : [];

        // A CHD matches the disks of a MAME-style DAT by the SHA-1 of its header (data and metadata)
        if (matches.Count == 0 && fingerprint.Chd is { } chd)
        {
            matches = _datCatalog.FindAllMatches(0, sha1: chd.Sha1).Where(m => m.IsDisk).ToList();
        }

        // With a verified SHA-1, only the entries without SHA-1 or with the same SHA-1 still match
        if (fingerprint.Sha1 is { } fileSha1 && matches.Count > 0)
        {
            var verified = matches
                .Where(m => string.IsNullOrEmpty(m.Sha1) || string.Equals(m.Sha1, fileSha1, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (verified.Count == 0)
            {
                // Every entry left out has a SHA-1, otherwise it would have been kept
                sha1Mismatch = LocalizedMessage.Create("reason.sha1_mismatch",
                    ("expected", matches[0].Sha1!.ToLowerInvariant()),
                    ("actual", fileSha1));
            }

            matches = verified;
        }

        return matches;
    }

    /// <summary>
    /// Whether the file matches an entry of the DAT (<see cref="FindMatches"/>), as its classification would find it.
    /// </summary>
    internal bool Knows(ScanEntry entry, Fingerprint fingerprint) => FindMatches(entry, fingerprint, out _).Count > 0;

    /// <summary>
    /// Marks the entries of the DAT that a file sorted with another DAT of a lot matches as present
    /// (<see cref="MatchedDatEntries"/>): the ROM is in the source, whatever DAT the file is written with. The games of
    /// the DAT do not count it among their files (<see cref="GameMatchedRoms"/>): a set of the DAT is only complete with
    /// the files written with it.
    /// </summary>
    internal void MarkPresent(ScanEntry entry, Fingerprint fingerprint)
    {
        if (fingerprint.ArchiveDamage is null && fingerprint.ChdError is null)
        {
            MatchedDatEntries.UnionWith(FindMatches(entry, fingerprint, out _));
        }
    }

    /// <summary>Convention of the DAT, detected once per run; <see cref="NamingConvention.Auto"/> without a DAT.</summary>
    internal NamingConvention DatConvention => _datCatalog is null
        ? NamingConvention.Auto
        : _datConvention ??= _datCatalog.DetectConvention();

    /// <summary>Strict boundary: when a DAT is loaded, its detected convention governs ROM convention.</summary>
    private NamingConvention ResolveConvention()
    {
        var datConv = DatConvention;
        return datConv != NamingConvention.Auto ? datConv : _config.NamingConvention;
    }

    /// <summary>
    /// Items of the games of the DAT alone, without any file: those a complete collection named after the DAT would
    /// give, every ROM present. One item per game, its descriptor first when it has one, carrying its other ROMs as
    /// <see cref="ProcessItem.RelatedItems"/>, as the classification of a collection groups them. Each item is named,
    /// identified and filtered like the file it stands for (<see cref="ProcessItem.SourcePath"/> is the name of the ROM):
    /// the release selection then decides on the catalog what it would decide on that collection.
    /// <see cref="MatchedDatEntries"/> and <see cref="GameMatchedRoms"/> hold every entry, so every set is complete.
    /// </summary>
    public List<ProcessItem> ClassifyCatalog(CancellationToken cancellationToken = default)
    {
        if (_datCatalog is null)
        {
            return [];
        }

        var convention = ResolveConvention();
        var items = new List<ProcessItem>(_datCatalog.Games.Count);
        foreach (var game in _datCatalog.Games)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (CatalogRomsOf(game, _opticalService) is not { } catalogRoms)
            {
                continue;
            }

            var (primary, roms) = catalogRoms;
            var item = CreateCatalogItem(game, primary, convention);
            foreach (var rom in roms.Where(r => !ReferenceEquals(r, primary)))
            {
                AddRelatedItem(item, CreateCatalogItem(game, rom, convention));
            }

            if (!GameMatchedRoms.TryGetValue(game.Name, out var romSet))
            {
                romSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                GameMatchedRoms[game.Name] = romSet;
            }

            foreach (var rom in roms)
            {
                MatchedDatEntries.Add(rom);
                romSet.Add(rom.Name);
            }

            items.Add(item);
        }

        return items;
    }

    /// <summary>
    /// The ROMs of a game of the DAT that a collection has files for (a ROM never dumped has none), and the one its item
    /// stands for (<see cref="ClassifyCatalog"/>): its descriptor when it has one, which takes its tracks with it, its first
    /// ROM otherwise; <c>null</c> for a game without any.
    /// </summary>
    internal static (DatRomEntry Primary, List<DatRomEntry> Roms)? CatalogRomsOf(DatGame game, IOpticalCompanionService opticalService)
    {
        var roms = game.Roms.Where(r => r.Status != DatRomStatus.NoDump).ToList();
        if (roms.Count == 0)
        {
            return null;
        }

        return (roms.FirstOrDefault(r => opticalService.IsDescriptor(Path.GetExtension(r.Name)))
            ?? roms.FirstOrDefault(r => IsNamedAfter(r.Name, game.Name))
            ?? roms[0], roms);
    }

    /// <summary>
    /// Whether a ROM is named after its game, whatever folder the DAT gives it (both separators, on every system): the
    /// file that stands for a game of several ROMs, after its descriptor (<see cref="CatalogRomsOf"/>,
    /// <see cref="GroupUnlinkedDatCompanionItems"/>), and whose extension is its format (<see cref="FormatExtensionOf"/>).
    /// The first file stood for it: the uncompressed and <c>[EP-Compression]</c> releases of an Enterprise game, whose
    /// files <c>GALAXIAN.PRG</c> and <c>GALAXIAN.BIN</c> come before the one named after each, were told apart by the
    /// names of those files, in alphabetical order, rather than by theirs, the shorter first.
    /// </summary>
    internal static bool IsNamedAfter(string romName, string gameName) =>
        romName[(romName.LastIndexOfAny(['/', '\\']) + 1)..].StartsWith(gameName, StringComparison.Ordinal);

    // Item of a ROM of the DAT, as the file named after it would be identified with its game
    private ProcessItem CreateCatalogItem(DatGame game, DatRomEntry rom, NamingConvention convention)
    {
        var targetName = rom.IsDisk && !Path.HasExtension(rom.Name) ? rom.Name + ".chd" : rom.Name;
        var parsed = WithGameName(
            _romParser.ParseRomFilename(targetName, targetName, rom.Size, convention), game, targetName, targetName, rom.Size, convention);
        var item = BuildIdentifiedItem(new ScanEntry(targetName, rom.Size), parsed, game, targetName);
        item.Crc32 = rom.Crc;
        item.Md5 = rom.Md5;
        item.Sha1 = rom.Sha1;
        return item;
    }

    /// <summary>
    /// Item of a file told by its name alone, of a game the DAT does not name so: named and filtered by the convention of
    /// the DAT, as the files of a collection sorted without DAT. Nothing says that it is a game of the DAT.
    /// </summary>
    internal ProcessItem ClassifyName(string filename, long size) => BuildIdentifiedItem(
        new ScanEntry(filename, size),
        _romParser.ParseRomFilename(filename, filename, size, ResolveConvention()),
        null,
        filename);

    // Extension given to the name of a game whose ROM has none, for the parsers, which read a file name; taken away from
    // the result
    private const string NoExtensionPlaceholder = ".bin";

    /// <summary>
    /// The release of an identified file whose ROM name follows no convention: the name of its DAT game, with the extension
    /// of the ROM. A TOSEC DAT names each game by the convention, but not always its ROMs (<c>lunland</c> in
    /// <c>Lunar Lander (1978)(George Graef)[BAS]</c>, <c>RACE.83P</c>, the IPF of an SPS dump): the file was non-conforming,
    /// neither filtered nor kept, in a sort as in the audit (26,465 games of the TOSEC pack). Every ROM of such a game gets
    /// the release of the game, and the classification gathers them under one item
    /// (<see cref="GroupUnlinkedDatCompanionItems"/>). A ROM name that follows a convention keeps its own release, and
    /// the file keeps the name of its ROM. <paramref name="parsed"/> is returned when the game name follows none either.
    /// <para>
    /// So does a TOSEC ROM that numbers a medium its game does not (<see cref="NumbersAPartOfItsGame"/>): the game is the
    /// whole set, as the ZX Spectrum <c>[Multipart]</c> DATs give a program of several files, <c>1996 (1996)(Enigma)</c>
    /// holding <c>(File 1 of 2).$b</c> and <c>(File 2 of 2).$c</c>. Its files are gathered under one item, which stood for
    /// its first medium only: the set was incomplete, "1/2 disks found" (450 games of the TOSEC pack, the TI-99/4A
    /// command modules of two files among them). With the release of the game, the item is the whole game, complete when
    /// every file of the game is there (<see cref="MultiDiskEvaluator"/>, <c>reason.incomplete_game</c>), as a game of
    /// several ROMs that its ROM names do not number.
    /// </para>
    /// </summary>
    private ParsedRomName WithGameName(
        ParsedRomName parsed,
        DatGame? game,
        string romName,
        string? filePath,
        long fileSize,
        NamingConvention convention)
    {
        if (game is null || string.IsNullOrWhiteSpace(game.Name) || (parsed.IsConform && !NumbersAPartOfItsGame(parsed, game)))
        {
            return parsed;
        }

        var extension = FormatExtensionOf(game) ?? Path.GetExtension(romName);
        var fromGame = _romParser.ParseRomFilename(
            game.Name + (extension.Length > 0 ? extension : NoExtensionPlaceholder), filePath, fileSize, convention);
        if (!fromGame.IsConform || (parsed.IsConform && NumbersAMedium(fromGame)))
        {
            return parsed;
        }

        return extension.Length > 0 ? fromGame : fromGame with { RawFilename = game.Name, Extension = string.Empty };
    }

    /// <summary>
    /// The format of a game of several ROMs, which each of its files that takes the release of the game gets
    /// (<see cref="WithGameName"/>), so that the item that gathers them has one format whatever its first file: the
    /// extension of its file named after it (<c>Navy Moves (1988)(Dinamic Software)(Part 1 of 2)…COM</c> beside
    /// <c>NAV.PRG</c>), otherwise the one most of its files share, the first in the order of the DAT when several do;
    /// only an extension that ends a TOSEC name counts (<see cref="TosecParser.IsNameExtension"/>: not <c>.NO_</c>), and
    /// <c>null</c> when none does, each file keeping its own. The extension of the first file decided: the two disks of
    /// <c>Interlace Demo 2</c> (13 <c>.16</c> files, a <c>.COM</c>, a <c>.EXT</c>, a <c>.INI</c>), whose first files are
    /// <c>ALMA.16</c> and <c>IVIEW.COM</c>, were two editions, each an incomplete set, and the format of 1,786 games of the
    /// TOSEC pack was that of any of their files (<c>8080 Assembler v1.3</c> of the TRS-80 starting with <c>as.h</c>).
    /// <c>null</c> for a game of one ROM, which keeps the extension of that ROM.
    /// </summary>
    private string? FormatExtensionOf(DatGame game)
    {
        var roms = game.Roms.Where(r => r.Status != DatRomStatus.NoDump).ToList();
        if (roms.Count < 2)
        {
            return null;
        }

        return _formatExtensions.GetOrAdd(game, static (g, dumped) =>
        {
            if (dumped.FirstOrDefault(r => IsNamedAfter(r.Name, g.Name)) is { } named
                && TosecParser.IsNameExtension(Path.GetExtension(named.Name)))
            {
                return Path.GetExtension(named.Name);
            }

            // The most shared, the first met in the DAT among equals (a stable sort keeps the order of the groups)
            return dumped
                .Select(r => Path.GetExtension(r.Name))
                .Where(TosecParser.IsNameExtension)
                .GroupBy(e => e, StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(group => group.Count())
                .Select(group => group.Key)
                .FirstOrDefault();
        }, roms);
    }

    // A TOSEC ROM of a game of several ROMs that numbers a medium (File 1 of 2, Disk 1 of 2, Side A): one part of the game,
    // when the name of the game numbers none (WithGameName)
    private static bool NumbersAPartOfItsGame(ParsedRomName parsed, DatGame game) =>
        parsed.Convention == NamingConvention.Tosec
        && NumbersAMedium(parsed)
        && game.Roms.Count(r => r.Status != DatRomStatus.NoDump) > 1;

    private static bool NumbersAMedium(ParsedRomName parsed) => parsed.DiscNumber.HasValue || parsed.MediaType is not null;

    /// <summary>
    /// Item of a file identified with the DAT game <paramref name="game"/>: the parse result is enriched with the
    /// parent / clone relation, the categories and the multi-disk status of the game (as a modified copy), then filtered.
    /// </summary>
    private ProcessItem BuildIdentifiedItem(ScanEntry entry, ParsedRomName parsed, DatGame? game, string targetFilename)
    {
        if (game is not null && _datCatalog is not null)
        {
            if (!string.IsNullOrEmpty(game.CloneOf))
            {
                parsed = parsed with { CloneOf = game.CloneOf };
            }

            var canonicalParent = _datCatalog.GetCanonicalGameName(game.Name);
            if (!string.IsNullOrEmpty(canonicalParent) &&
                !string.Equals(canonicalParent, game.Name, StringComparison.OrdinalIgnoreCase))
            {
                parsed = parsed with { ParentTitle = canonicalParent, CloneOf = canonicalParent };
            }

            // What the game is (a game, an add-on, an application...), for the filter of the DAT categories; a game a DAT
            // that files its games leaves without category is uncategorized (its name may still file it)
            if (game.Categories.Count > 0)
            {
                parsed = parsed with { DatCategories = game.Categories };
            }
            else if (_datFilesItsGames.Value)
            {
                parsed = parsed with { IsUncategorizedInDat = true };
            }
        }

        // The disks a title of a compilation names are not those of the image (ParsedRomName.IsCompilation); a TOSEC game
        // of several ROMs whose release, read from its name, numbers no medium is the whole game (WithGameName), whose ROM
        // names number its files, not disks of a set: neither takes the multi-disk status of its DAT game, read from those
        // names. A game of one ROM keeps it: "(disc 1 of 4) (alt)" alone is one disk of a set, whatever its name gives
        var isWholeGame = game is not null && parsed.Convention == NamingConvention.Tosec && !NumbersAMedium(parsed)
            && game.Roms.Count(r => r.Status != DatRomStatus.NoDump) > 1
            && parsed.RawFilename.StartsWith(game.Name, StringComparison.Ordinal);
        var isMulti = (game?.IsMultidisk == true && !parsed.IsCompilation && !isWholeGame) || parsed.IsMultiMedia;
        if (isMulti || (game is not null && game.Roms.Count > 1))
        {
            parsed = parsed with { IsMultidiskOverride = isMulti };
        }

        var item = new ProcessItem
        {
            SourcePath = entry.SourcePath,
            FileSize = entry.FileSize,
            Parsed = parsed,
            TargetFilename = targetFilename,
            DatGameName = game?.Name,
            ArchivePath = entry.ArchivePath,
            ArchiveMember = entry.ArchiveMember,
            ArchiveTotalMemberCount = entry.ArchiveTotalMemberCount,
            ArchiveFileSize = entry.ArchiveFileSize,
            IsMultidisk = isMulti
        };

        ApplyInitialFilters(item);
        return item;
    }

    /// <summary>
    /// Whether a file whose CRC32 the DAT does not know (<see cref="IdentificationFailure.NotInDat"/>) is excluded rather
    /// than non-conforming: only with <see cref="FilterConfig.FilterNotInDat"/>, a name that follows the convention and
    /// content filters (<see cref="IFilterEvaluator.EvaluateFilter"/>) that exclude it. Its name is not the one of a DAT
    /// game: a missing tag keeps the file non-conforming, only a tag it carries excludes it. Shared by the classification
    /// and the recalculation of a game.
    /// </summary>
    internal static (bool IsExcluded, LocalizedMessage? Reason) EvaluateNotInDat(
        ParsedRomName parsed,
        FilterConfig filters,
        IFilterEvaluator filterService)
    {
        if (!filters.FilterNotInDat || !parsed.IsConform)
        {
            return (false, null);
        }

        var (isKept, reason) = filterService.EvaluateFilter(parsed, filters);
        return isKept
            ? (false, null)
            : (true, LocalizedMessage.Create("reason.not_in_dat_excluded", ("reason", reason)));
    }

    /// <summary>Non-conforming name: unmatched; otherwise kept or excluded by the filters.</summary>
    private void ApplyInitialFilters(ProcessItem item)
    {
        if (!item.Parsed.IsConform)
        {
            item.Status = FileStatus.Unmatched;
            item.StatusReason = LocalizedMessage.Create("reason.unmatched_non_tosec");
            return;
        }

        // For the AGA Amigas, the AGA and OCS versions of a TOSEC game are one game for the 1G1R
        if (_config.Filters.AmigaTarget == AmigaTarget.Aga && item.Parsed.Convention == NamingConvention.Tosec)
        {
            item.Parsed = item.Parsed with { MergesAmigaChipsets = true };
        }

        // For a chosen ZX Spectrum model, the machine versions of a TOSEC game are one game for the 1G1R
        if (_config.Filters.SpectrumTarget != SpectrumTarget.Any && item.Parsed.Convention == NamingConvention.Tosec)
        {
            item.Parsed = item.Parsed with { MergesSpectrumMachines = true };
        }

        var (isKept, reason) = _filterService.EvaluateFilter(item.Parsed, _config.Filters);
        if (!isKept)
        {
            item.Status = FileStatus.Excluded;
            item.StatusReason = reason;
        }
        else
        {
            item.Status = FileStatus.Valid;
        }
    }
}
