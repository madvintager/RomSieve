using System.Buffers;
using System.IO.Hashing;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// Destination preparation, collision resolution, physical transfers
/// (Copy, Move, Hardlink, Symlink, ZIP extraction), and .m3u playlist generation.
/// </summary>
public sealed partial class FileTransferExecutor
{
    private readonly SortConfig _config;
    private readonly bool _isDryRun;
    private readonly IPathOrganizerService _organizer;
    private readonly IRomFilterService _filterService;
    private readonly IOpticalCompanionService _opticalService;
    private readonly IChecksumService _checksumService;
    private readonly IPatchService _patchService;
    private readonly ILocalizationService _i18n;

    /// <summary>
    /// Targets of the origins of patched versions, reserved before their patched versions resolve their own, so that an
    /// origin keeps its name when a patched version has the same: resolved once, used when the origin is transferred.
    /// </summary>
    private readonly Dictionary<ProcessItem, (string Candidate, TargetSet Set)> _reservedTargets = new(ReferenceEqualityComparer.Instance);

    /// <summary>
    /// Suffix of the folder of its game for the items of two games or more that would share it
    /// (<see cref="PlanGameFolders"/>); the other items keep the folder of their title.
    /// </summary>
    private readonly Dictionary<ProcessItem, string> _gameFolderSuffixes = new(ReferenceEqualityComparer.Instance);

    /// <summary>Whether the log already said that the patched versions are copies in a link mode.</summary>
    private bool _patchedCopiesNoted;
    private const int CopyBufferSize = 1024 * 1024;

    private readonly Action<LogLevel, LocalizedMessage> _log;
    private readonly OperationJournalWriter? _journal;
    private readonly ICrcCacheService? _crcCache;
    private string? _currentTargetInProgress;
    private IReadOnlyList<string>? _volumeRoots;

    /// <summary>
    /// Test hook called with the (extended) target path once the data of a copy is written, before its verification.
    /// </summary>
    internal Action<string>? AfterTargetWritten { get; set; }

    /// <summary>
    /// Test hook wrapping every stream read from a source (file or archive member), to simulate a read failure such as a
    /// network share that goes away in the middle of a file.
    /// </summary>
    internal Func<Stream, Stream>? WrapSourceStream { get; set; }

    /// <summary>
    /// Test hook wrapping every stream written to the destination (copy, extraction, archive, rewritten descriptor), to
    /// simulate a write failure such as a full disk.
    /// </summary>
    internal Func<Stream, Stream>? WrapTargetStream { get; set; }

    /// <summary>Test hook called with the path of a file once it is written to the disk (<see cref="FlushToDisk"/>).</summary>
    internal Action<string>? AfterFlushedToDisk { get; set; }

    /// <summary>
    /// Writes a file to the disk itself, beyond the caches of the system, before its source is deleted (a move across
    /// volumes, a descriptor rewritten by a move): otherwise the deletion of the source could reach its disk before the
    /// data of the copy reach theirs, and a power cut or a disk unplugged right after would lose the file.
    /// </summary>
    private void FlushToDisk(FileStream stream)
    {
        stream.Flush(flushToDisk: true);
        AfterFlushedToDisk?.Invoke(stream.Name);
    }

    /// <summary>
    /// Why the sort must stop before its next file, or <c>null</c>: set when the destination is full, since every later
    /// file would fail as well, each after writing part of itself.
    /// </summary>
    public LocalizedMessage? StopReason { get; private set; }

    /// <summary>
    /// Whether a write failed because the disk (or the quota of the user) is full: <c>ERROR_DISK_FULL</c> and
    /// <c>ERROR_HANDLE_DISK_FULL</c> under Windows, <c>ENOSPC</c> and <c>EDQUOT</c> elsewhere, as .NET reports them.
    /// </summary>
    internal static bool IsDiskFull(Exception exception) => exception is IOException { HResult: var code } && (code switch
    {
        unchecked((int)0x80070070) or unchecked((int)0x80070027) => true,
        28 or 122 => !OperatingSystem.IsWindows(),
        _ => false
    });

    private void NoteFailure(ProcessItem item, Exception exception)
    {
        if (StopReason is null && IsDiskFull(exception))
        {
            StopReason = LocalizedMessage.Create("log.sort_stopped_disk_full", ("name", item.DisplayName), ("path", _config.DestinationDir));
        }
    }

    /// <summary>
    /// After the transfer of a game: a game that is not whole in the destination is in error, as a whole. When its first
    /// file failed, the others were not written; when one of the others failed, the files written stay (journaled, so
    /// that the undo removes them) and the game is marked incomplete.
    /// </summary>
    private void CompleteSet(ProcessItem item, TargetSet set, FileStatus expected, ProcessStats stats)
    {
        if (item.Status != FileStatus.Error)
        {
            var failed = item.RelatedItems.FirstOrDefault(r => r.Status == FileStatus.Error);
            if (failed is null)
            {
                return;
            }

            item.Status = FileStatus.Error;
            item.StatusReason = LocalizedMessage.Create("reason.set_transfer_incomplete", ("name", failed.DisplayName));
            _log(LogLevel.Warn, LocalizedMessage.Create("log.set_transfer_incomplete", ("name", item.DisplayName), ("failed", failed.DisplayName)));
        }
        else
        {
            for (var i = 0; i < item.RelatedItems.Count; i++)
            {
                var relItem = item.RelatedItems[i];
                if (relItem.Status != FileStatus.Error)
                {
                    relItem.Status = FileStatus.Error;
                    relItem.StatusReason = LocalizedMessage.Create("reason.set_transfer_failed", ("name", item.DisplayName));
                    relItem.TargetPath ??= set.RelatedTargets.ElementAtOrDefault(i);
                    relItem.FinalTargetPath ??= relItem.TargetPath;
                }
            }
        }

        CountFailedSet(item, expected, stats);
    }

    private static void CountFailedSet(ProcessItem item, FileStatus expected, ProcessStats stats) =>
        CountFailedSet(expected, stats, expected == FileStatus.Valid && item.PreservesArchive && item.ArchiveFileSize > 0
            ? item.ArchiveFileSize
            : (item.FileSize + item.RelatedItems.Sum(r => r.FileSize)));

    // Counted as written before its transfer: now counted in error
    private static void CountFailedSet(FileStatus expected, ProcessStats stats, long bytes)
    {
        if (expected == FileStatus.Valid)
        {
            stats.ValidCount--;
            stats.ValidBytes -= bytes;
        }
        else
        {
            stats.UnmatchedCount--;
            stats.UnmatchedBytes -= bytes;
        }

        stats.ErrorCount++;
    }

    /// <summary>
    /// Whether the run sorts MAME sets (<see cref="MameSetIdentifier.IsMameRun"/>): only then is the CHD folder read, and
    /// protected from the purge.
    /// </summary>
    public bool IsMameRun { get; init; }

    /// <summary>
    /// Catalog of the run, which names the DAT of each file (<c>{dat}</c>) and, for a lot, its folder in the destination;
    /// <c>null</c> without a DAT.
    /// </summary>
    public DatCatalog? DatCatalog { get; init; }

    /// <summary>
    /// Folders of the platforms of a run with a frontend (<see cref="SortConfig.Frontend"/>); <c>null</c> without a
    /// frontend, the targets being those of before.
    /// </summary>
    internal FrontendFolders? FrontendFolders { get; init; }

    /// <summary>
    /// The DAT <paramref name="item"/> is sorted with: its DAT of the lot (<see cref="ProcessItem.DatName"/>), with its
    /// path; the DAT itself for a run with a single DAT; <c>null</c> without a DAT, or for a file no DAT of the lot knows.
    /// With a frontend, the folder of the platform of the DAT (<see cref="DatPlacement.PlatformFolder"/>).
    /// </summary>
    internal DatPlacement? PlacementOf(ProcessItem item)
    {
        if (DatCatalog is null)
        {
            return null;
        }

        DatPlacement? placement;
        if (DatCatalog.Dats is null)
        {
            placement = DatCatalog.SingleDatName(_config.DatFile) is { } name ? new DatPlacement(name) : null;
        }
        else
        {
            placement = DatCatalog.DatMemberFor(item.DatName) is { } member
                ? new DatPlacement(member.Name, member.RelativeFolder, IsLotMember: true)
                : null;
        }

        return placement is not null && FrontendFolders is { } frontends
            ? placement with { PlatformFolder = frontends.FolderOf(placement, item.Parsed) }
            : placement;
    }

    /// <summary>Test hook replacing the volume roots of the machine, to force a move across volumes.</summary>
    internal IReadOnlyList<string>? VolumeRoots
    {
        get => _volumeRoots;
        set => _volumeRoots = value;
    }

    /// <summary>Raised when the CRC32 of a written target differs from the CRC32 of the data read from its source.</summary>
    private sealed class CopyVerificationException(string expectedCrc, string actualCrc)
        : IOException($"CRC32 {expectedCrc} != {actualCrc}")
    {
        public string ExpectedCrc { get; } = expectedCrc;
        public string ActualCrc { get; } = actualCrc;
    }

    public FileTransferExecutor(
        SortConfig config,
        bool isDryRun,
        IPathOrganizerService organizer,
        IRomFilterService filterService,
        ILocalizationService i18n,
        IOpticalCompanionService opticalService,
        IChecksumService checksumService,
        IPatchService patchService,
        Action<LogLevel, LocalizedMessage>? logCallback = null,
        OperationJournalWriter? journal = null,
        ICrcCacheService? crcCache = null)
    {
        _checksumService = checksumService;
        _patchService = patchService;
        _config = config;
        _isDryRun = isDryRun;
        _organizer = organizer;
        _filterService = filterService;
        _opticalService = opticalService;
        _i18n = i18n;
        _log = logCallback ?? ((_, _) => { });
        _journal = journal;
        _crcCache = crcCache;
    }

    /// <summary>
    /// Records a successful operation in the journal of the sort, when journaling is enabled.
    /// </summary>
    private Stream WrapSource(Stream stream) => WrapSourceStream?.Invoke(stream) ?? stream;

    private Stream WrapTarget(Stream stream) => WrapTargetStream?.Invoke(stream) ?? stream;

    /// <summary>
    /// Path the data of a transfer is written to: never the target itself, which only ever appears complete. The data goes
    /// to a file next to it, put in its place once complete (<see cref="ReplaceTarget"/>): a sort stopped in the middle,
    /// even by the end of its process, leaves at most this file, which a scan skips and the next write of the same target
    /// removes, and a file that already holds the target (collision mode "overwrite") is kept until then. The
    /// replacements of the same target that a stopped sort left behind are removed first.
    /// </summary>
    private string GetWritePath(string targetPath)
    {
        DeleteStaleReplacements(targetPath);
        return DestinationGuard.CreateReplacementPath(targetPath);
    }

    /// <summary>
    /// Replacements found in each directory where the run writes, listed at its first write there: the next writes of
    /// the directory, a whole collection in a flat destination, never list it again.
    /// </summary>
    private readonly Dictionary<string, List<string>> _replacementsByDirectory = new(StringComparer.Ordinal);

    /// <summary>
    /// Removes the replacements of a target older than <see cref="DestinationGuard.StaleTemporaryFileAge"/>: only files
    /// named as RomSieve names them, which no sort writes any more. Best effort: a file that cannot be removed stays.
    /// </summary>
    private void DeleteStaleReplacements(string targetPath)
    {
        var directory = Path.GetDirectoryName(targetPath);
        var targetName = Path.GetFileName(targetPath);
        if (string.IsNullOrEmpty(directory))
        {
            return;
        }

        if (!_replacementsByDirectory.TryGetValue(directory, out var replacements))
        {
            replacements = ListReplacements(directory);
            _replacementsByDirectory[directory] = replacements;
        }

        for (var i = replacements.Count - 1; i >= 0; i--)
        {
            var file = replacements[i];
            try
            {
                if (DestinationGuard.IsReplacementOf(Path.GetFileName(file), targetName)
                    && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) >= DestinationGuard.StaleTemporaryFileAge)
                {
                    File.Delete(file);
                    replacements.RemoveAt(i);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Left in place: a scan never takes it for a file of the collection
            }
        }
    }

    /// <summary>Replacements of a directory of the destination; none when it does not exist yet or cannot be read.</summary>
    private List<string> ListReplacements(string directory)
    {
        try
        {
            return Directory.EnumerateFiles(_organizer.FormatWindowsExtendedPath(directory), "*" + DestinationGuard.ReplacementExtension)
                .Where(DestinationGuard.IsReplacementFile)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Puts a complete file written by <see cref="GetWritePath"/> in place of the target.</summary>
    private void ReplaceTarget(string writePath, string targetPath) =>
        File.Move(_organizer.FormatWindowsExtendedPath(writePath), _organizer.FormatWindowsExtendedPath(targetPath), overwrite: true);

    private Task RecordAsync(JournalOperation operation) =>
        _journal?.RecordAsync(operation with { TimestampUtc = DateTime.UtcNow }) ?? Task.CompletedTask;

    private static string FormatCrc(uint crc) => crc.ToString("x8", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Logs a file written to the destination: under <paramref name="level"/> by a real sort, as
    /// <see cref="LogLevel.Planned"/> by a simulation, which writes nothing.
    /// </summary>
    private void LogWritten(LogLevel level, LocalizedMessage message) =>
        _log(_isDryRun ? LogLevel.Planned : level, message);

    /// <summary>
    /// Prepares the destination of a real sort. A purge deletes nothing: each entry of the destination is moved to a
    /// dated quarantine directory (<see cref="DestinationGuard.QuarantineDirectoryName"/>) and journaled, so that undoing
    /// the sort restores it. The destination then receives the RomSieve marker.
    /// </summary>
    public async Task<(bool Success, string? ErrorMessage)> PrepareDestinationAsync()
    {
        var destDir = _config.DestinationDir;
        if (_isDryRun)
        {
            return (true, null);
        }

        if (_config.PurgeDestination && !_config.AppendToDestination && Directory.Exists(destDir))
        {
            // Defense in depth: never purge a destination that is or contains one of the sources
            if (SortConfigValidator.GetSourceDestinationError(_config.SourceDirs, destDir, recursive: false) is { } sourceOverlap)
            {
                return (false, _i18n.Format(sourceOverlap));
            }

            // Nor the CHD folder of a MAME collection
            if (IsMameRun && SortConfigValidator.GetChdDirErrorKey(_config.ChdDir, destDir) is { } chdOverlapKey)
            {
                return (false, _i18n.Tr(chdOverlapKey));
            }

            // Nor the patch folder
            if (SortConfigValidator.GetPatchDirErrorKey(_config.PatchDir, destDir) is { } patchOverlapKey)
            {
                return (false, _i18n.Tr(patchOverlapKey));
            }

            _log(LogLevel.Info, LocalizedMessage.Create("log.purging_destination", ("path", destDir)));
            try
            {
                var entries = DestinationGuard.GetPurgeableEntries(destDir);
                if (entries.Count > 0)
                {
                    var quarantine = DestinationGuard.CreateQuarantineDirectory(destDir, DateTime.UtcNow);
                    foreach (var entry in entries)
                    {
                        var target = Path.Combine(quarantine, Path.GetFileName(entry));
                        if (Directory.Exists(entry) && new FileInfo(entry).LinkTarget is null)
                        {
                            Directory.Move(entry, target);
                        }
                        else
                        {
                            File.Move(entry, target);
                        }

                        await RecordAsync(new JournalOperation(JournalOperationKind.Quarantine, target, entry)).ConfigureAwait(false);
                    }

                    _log(LogLevel.Ok, LocalizedMessage.Create("log.destination_quarantined", ("count", entries.Count), ("path", quarantine)));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The entries already moved stay in the quarantine and in the journal: undoing the sort restores them
                return (false, _i18n.Tr("log.cannot_purge_destination", ("error", ex.Message)));
            }
        }
        else if (_config.AppendToDestination && Directory.Exists(destDir))
        {
            _log(LogLevel.Info, LocalizedMessage.Create("log.destination_append_mode"));
        }

        // A marker created by this sort is journaled, so that undoing the sort leaves the destination as it was
        if (DestinationGuard.WriteMarker(destDir) is { } marker)
        {
            await RecordAsync(new JournalOperation(JournalOperationKind.Marker, marker, Size: new FileInfo(marker).Length)).ConfigureAwait(false);
        }

        return (true, null);
    }

    public async Task ProcessItemAsync(
        ProcessItem item,
        ISet<string> claimedPaths,
        ProcessStats stats,
        CancellationToken cancellationToken = default)
    {
        var destDir = _config.DestinationDir;
        if (item.Status == FileStatus.Unmatched && item.IsNotIsolated)
        {
            HandleNotIsolatedItem(item, stats);
        }
        else if (item.Status == FileStatus.Unmatched)
        {
            await HandleUnmatchedItemAsync(item, claimedPaths, stats, destDir, cancellationToken).ConfigureAwait(false);
        }
        else if (item.Status is FileStatus.Excluded or FileStatus.Duplicate)
        {
            HandleExcludedOrDuplicateItem(item, stats, destDir);
        }
        else
        {
            await HandleValidItemAsync(item, claimedPaths, stats, destDir, cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task HandleUnmatchedItemAsync(
        ProcessItem item,
        ISet<string> claimedPaths,
        ProcessStats stats,
        string destDir,
        CancellationToken cancellationToken)
    {
        if (RejectsUnsafeNames(item, stats))
        {
            return;
        }

        var displayName = item.DisplayName;
        stats.UnmatchedCount++;
        stats.UnmatchedBytes += item.FileSize + item.RelatedItems.Sum(r => r.FileSize);

        var unmatchedDir = Path.Combine(destDir, PathOrganizerService.UnmatchedFolderName);
        var candidateTarget = ToTargetPath(item, Path.Combine(unmatchedDir, displayName));
        var set = ResolveItemSet(item, candidateTarget, claimedPaths);

        item.TargetPath = candidateTarget;
        item.FinalTargetPath = set.PrimaryTarget;

        if (set.Skipped)
        {
            item.Status = FileStatus.Duplicate;
            stats.DuplicateCount++;
            if (MarkAlreadyInDestination(item, set, claimedPaths, stats))
            {
                _log(LogLevel.Skip, LocalizedMessage.Create("log.already_in_destination", ("name", displayName)));
            }
            else
            {
                item.StatusReason = LocalizedMessage.Create("reason.duplicate_in_unmatched");
                _log(LogLevel.Skip, LocalizedMessage.Create("log.duplicate_ignored_unmatched", ("name", displayName)));
            }

            MarkRelatedItemsSkipped(item, set);
        }
        else if (UsesZip(item))
        {
            await TransferAsZipAsync(item, set, FileStatus.Unmatched, cancellationToken).ConfigureAwait(false);
            if (item.Status == FileStatus.Unmatched)
            {
                LogWritten(LogLevel.Unmatched, LocalizedMessage.Create("log.item_target", ("name", displayName), ("target", Path.GetRelativePath(destDir, set.PrimaryTarget))));
            }

            CompleteSet(item, set, FileStatus.Unmatched, stats);
        }
        else
        {
            await TransferPrimaryAsync(item, set, cancellationToken).ConfigureAwait(false);
            if (item.Status == FileStatus.Unmatched)
            {
                LogWritten(LogLevel.Unmatched, LocalizedMessage.Create("log.item_target", ("name", displayName), ("target", Path.GetRelativePath(destDir, set.PrimaryTarget))));
                await TransferRelatedItemsAsync(item, set, FileStatus.Unmatched, cancellationToken).ConfigureAwait(false);
            }

            CompleteSet(item, set, FileStatus.Unmatched, stats);
        }
    }

    /// <summary>
    /// A non-conforming file that the sort leaves in the source (<see cref="SortConfig.IsolateUnmatched"/> off): it keeps
    /// its status and gets no target. It is counted with the non-conforming files and apart, and logged only in the
    /// summary of the run, like the files left out of a partial sort.
    /// </summary>
    private static void HandleNotIsolatedItem(ProcessItem item, ProcessStats stats)
    {
        var bytes = item.FileSize + item.RelatedItems.Sum(r => r.FileSize);
        stats.UnmatchedCount++;
        stats.UnmatchedBytes += bytes;
        stats.NotIsolatedCount++;
        stats.NotIsolatedBytes += bytes;

        item.StatusReason = item.StatusReason is { } reason
            ? LocalizedMessage.Create("reason.unmatched_not_isolated_after", ("reason", reason))
            : LocalizedMessage.Create("reason.unmatched_not_isolated");
        item.TargetPath = null;
        item.FinalTargetPath = null;
        foreach (var relItem in item.RelatedItems)
        {
            relItem.Status = item.Status;
            relItem.StatusReason = item.StatusReason;
            relItem.IsNotIsolated = true;
            relItem.TargetPath = null;
            relItem.FinalTargetPath = null;
        }
    }

    private void HandleExcludedOrDuplicateItem(
        ProcessItem item,
        ProcessStats stats,
        string destDir)
    {
        var displayName = item.DisplayName;
        if (item.Status == FileStatus.Duplicate)
        {
            stats.DuplicateCount++;
        }
        else if (item.IsOutsideSelection)
        {
            stats.NotSelectedCount++;
            stats.NotSelectedBytes += item.FileSize + item.RelatedItems.Sum(r => r.FileSize);
        }
        else
        {
            stats.ExcludedCount++;
            stats.ExcludedBytes += item.FileSize + item.RelatedItems.Sum(r => r.FileSize);
        }

        // A file left out of a partial sort shows the target the full sort would have given it
        var targetFilename = !string.IsNullOrEmpty(item.TargetFilename) ? item.TargetFilename : displayName;
        if (item.PreservesSourceArchive(_config))
        {
            item.PreservesArchive = true;
            targetFilename = Path.ChangeExtension(targetFilename, Path.GetExtension(item.ArchivePath));
            foreach (var rel in item.RelatedItems)
            {
                rel.PreservesArchive = true;
            }
        }
        var targetPath = item.IsOutsideSelection && item.ReleaseStatus == FileStatus.Unmatched
            ? ToTargetPath(item, Path.Combine(destDir, PathOrganizerService.UnmatchedFolderName, displayName))
            : _organizer.BuildTargetPath(item.Parsed, targetFilename, _config, item.IsMultiMedia, PlacementOf(item), patched: item.IsPatchedVersion);

        item.TargetPath = targetPath;
        item.FinalTargetPath = targetPath;

        // The files left out of a partial sort are only counted in the summary, which keeps the log readable
        if (!item.IsOutsideSelection || item.StatusReason?.Key != "reason.not_in_selection")
        {
            _log(LogLevel.Skip, LocalizedMessage.Create("log.labeled", ("label", item.StatusReason), ("detail", displayName)));
        }

        var finalParent = Path.GetDirectoryName(targetPath) ?? destDir;
        foreach (var relItem in item.RelatedItems)
        {
            relItem.Status = item.Status;
            relItem.StatusReason = item.StatusReason;
            relItem.Is1G1RWinner = item.Is1G1RWinner;
            relItem.WinnerReference = item.WinnerReference;
            relItem.EliminationDetail = item.EliminationDetail;
            relItem.EliminatedBy = item.EliminatedBy;
            relItem.IsOutsideSelection = item.IsOutsideSelection;

            var relTarget = UsesZip(item) || item.PreservesSourceArchive(_config) ? targetPath : Path.Combine(finalParent, GetRelatedTargetName(relItem));
            relItem.TargetPath = relTarget;
            relItem.FinalTargetPath = relTarget;
        }
    }

    private async Task HandleValidItemAsync(
        ProcessItem item,
        ISet<string> claimedPaths,
        ProcessStats stats,
        string destDir,
        CancellationToken cancellationToken)
    {
        if (RejectsUnsafeNames(item, stats))
        {
            return;
        }

        var displayName = item.DisplayName;
        string candidateTarget;
        TargetSet set;
        if (_reservedTargets.Remove(item, out var reserved))
        {
            // An origin whose patched version, written before it, reserved its target
            (candidateTarget, set) = reserved;
        }
        else
        {
            candidateTarget = TargetOf(item);
            CollisionMode? collisionMode = null;
            if (item.PatchOrigin is { } origin)
            {
                // A patched version named as a file the sort writes (its origin, which keeps its name, or another patched
                // version): renamed whatever the mode, the modes being about what the destination already holds, not
                // about losing one of two files the sort writes
                ReserveOriginTarget(origin, claimedPaths);
                if (CandidateTargets(item, candidateTarget).Any(target => claimedPaths.Contains(PathOrganizerService.NormalizeCollisionKey(target))))
                {
                    collisionMode = CollisionMode.Rename;
                }
            }

            set = ResolveItemSet(item, candidateTarget, claimedPaths, collisionMode);
        }

        item.TargetPath = candidateTarget;
        item.FinalTargetPath = set.PrimaryTarget;
        if (FrontendFolders is { } frontends && PlacementOf(item) is { } dat)
        {
            frontends.NoteWritten(dat, item.Parsed, candidateTarget);
        }

        if (set.Skipped)
        {
            stats.DuplicateCount++;
            item.Status = FileStatus.Duplicate;
            if (MarkAlreadyInDestination(item, set, claimedPaths, stats))
            {
                _log(LogLevel.Skip, LocalizedMessage.Create("log.already_in_destination", ("name", displayName)));
            }
            else
            {
                item.StatusReason = LocalizedMessage.Create("reason.target_already_exists_skip");
                _log(LogLevel.Skip, LocalizedMessage.Create("log.duplicate_ignored", ("name", displayName)));
            }

            MarkRelatedItemsSkipped(item, set);
        }
        else
        {
            stats.ValidCount++;
            stats.ValidBytes += item.PreservesArchive && item.ArchiveFileSize > 0
                ? item.ArchiveFileSize
                : (item.FileSize + item.RelatedItems.Sum(r => r.FileSize));
            item.Status = FileStatus.Valid;

            if (UsesZip(item))
            {
                await TransferAsZipAsync(item, set, FileStatus.Valid, cancellationToken).ConfigureAwait(false);
                if (item.Status == FileStatus.Valid)
                {
                    LogWritten(LogLevel.Ok, LocalizedMessage.Create("log.item_target", ("name", displayName), ("target", Path.GetRelativePath(destDir, set.PrimaryTarget))));
                }

                CompleteSet(item, set, FileStatus.Valid, stats);
                return;
            }

            if (item.PreservesSourceArchive(_config))
            {
                await TransferPreservedArchiveAsync(item, set, cancellationToken).ConfigureAwait(false);
                if (item.Status == FileStatus.Valid)
                {
                    var relDisp = Path.GetRelativePath(destDir, set.PrimaryTarget);
                    LogWritten(LogLevel.Ok, LocalizedMessage.Create("log.item_target", ("name", displayName), ("target", relDisp)));
                }

                CompleteSet(item, set, FileStatus.Valid, stats);
                return;
            }

            if (item.IsPatchedVersion && item.RelatedItems.Count > 0)
            {
                await TransferPatchedSetAsync(item, set, stats, cancellationToken).ConfigureAwait(false);
                if (item.Status == FileStatus.Valid)
                {
                    LogWritten(LogLevel.Ok, LocalizedMessage.Create("log.item_target", ("name", displayName), ("target", Path.GetRelativePath(destDir, set.PrimaryTarget))));
                }

                return;
            }

            await (item.IsPatchedVersion
                ? TransferPatchedAsync(item, set.PrimaryTarget, cancellationToken)
                : TransferPrimaryAsync(item, set, cancellationToken)).ConfigureAwait(false);
            if (item.Status == FileStatus.Valid)
            {
                var relDisp = Path.GetRelativePath(destDir, set.PrimaryTarget);
                LogWritten(LogLevel.Ok, LocalizedMessage.Create("log.item_target", ("name", displayName), ("target", relDisp)));
                await TransferRelatedItemsAsync(item, set, FileStatus.Valid, cancellationToken).ConfigureAwait(false);
            }

            CompleteSet(item, set, FileStatus.Valid, stats);
        }
    }

    /// <summary>
    /// Refuses an item whose names, read from an archive or a DAT, would write out of their folder, even out of the
    /// destination (<see cref="PathOrganizerService.IsSafeRelativeName"/>): its member or file name, its DAT name, and
    /// those of its companions. Checked before any target is computed or claimed, by a simulation as well: the item and
    /// its companions are in error, without target, and nothing is written for them.
    /// </summary>
    private bool RejectsUnsafeNames(ProcessItem item, ProcessStats stats)
    {
        var unsafeName = FindUnsafeName(item);
        if (unsafeName is null)
        {
            return false;
        }

        var reason = LocalizedMessage.Create("reason.unsafe_name", ("name", unsafeName));
        foreach (var file in item.RelatedItems.Prepend(item))
        {
            file.Status = FileStatus.Error;
            file.StatusReason = reason;
            file.TargetPath = null;
            file.FinalTargetPath = null;
        }

        stats.ErrorCount++;
        _log(LogLevel.Error, LocalizedMessage.Create("log.unsafe_name", ("source", item.ArchivePath ?? item.SourcePath), ("name", unsafeName)));
        return true;
    }

    /// <summary>The first name of an item or of its companions that would write out of its folder, or <see langword="null"/>.</summary>
    private static string? FindUnsafeName(ProcessItem item) =>
        item.RelatedItems.Prepend(item)
            .SelectMany(it => new[] { it.DisplayName, it.TargetFilename })
            .FirstOrDefault(name => !string.IsNullOrEmpty(name) && !PathOrganizerService.IsSafeRelativeName(name));

    /// <summary>
    /// Target of a kept item, before any collision: the folders of the pattern (of the pattern of the patched versions for
    /// a patched version, from its original ROM), then its DAT name or its own. A preserved single-game archive is marked
    /// as such, with its companions, and keeps the extension of the archive.
    /// </summary>
    private string TargetOf(ProcessItem item)
    {
        var targetFilename = !string.IsNullOrEmpty(item.TargetFilename) ? item.TargetFilename : item.DisplayName;
        if (item.PreservesSourceArchive(_config))
        {
            item.PreservesArchive = true;
            targetFilename = Path.ChangeExtension(targetFilename, Path.GetExtension(item.ArchivePath));
            foreach (var rel in item.RelatedItems)
            {
                rel.PreservesArchive = true;
            }
        }

        return _organizer.BuildTargetPath(
            item.Parsed,
            targetFilename,
            _config,
            item.IsMultiMedia,
            PlacementOf(item),
            patched: item.IsPatchedVersion,
            gameFolderSuffix: _gameFolderSuffixes.GetValueOrDefault(item));
    }

    /// <summary>
    /// Gives a folder of its own to each game the sort writes into the folder of its title (a multi-disc set, a disc
    /// image), before any target is computed: two games of the same title would otherwise share it, as two DATs of a lot
    /// that a frontend gathers in the folder of their platform do (the C64 genre DATs of TOSEC: two different "Boom",
    /// one per DAT, in <c>C64/Boom</c>), and a frontend that takes a folder for a game would show one game, made of the
    /// disks of both. Two games are two game keys (<see cref="IRomFilterService.SerializeCanonicalGameKey"/>, the DAT of
    /// a lot included): the versions of one game, kept without 1G1R, still share its folder. Each game of a shared folder
    /// takes its year and its publisher (or its country) after its title, then a number when they do not tell it apart.
    /// </summary>
    /// <returns>The folders given to several games, by their first name.</returns>
    public IReadOnlyList<string> PlanGameFolders(IEnumerable<ProcessItem> items)
    {
        _gameFolderSuffixes.Clear();

        // The items of each folder of a game, by its full path, then by game in the order of the items
        var folders = new Dictionary<string, (string Name, List<(string Key, List<ProcessItem> Items)> Games)>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        foreach (var item in items)
        {
            if (item.Status != FileStatus.Valid || FindUnsafeName(item) is not null)
            {
                continue;
            }

            var targetFilename = !string.IsNullOrEmpty(item.TargetFilename) ? item.TargetFilename : item.DisplayName;
            if (_organizer.GameFolderOf(item.Parsed, targetFilename, _config, item.IsMultiMedia) is not { } folderName)
            {
                continue;
            }

            var folder = Path.GetDirectoryName(_organizer.BuildTargetPath(
                item.Parsed, targetFilename, _config, item.IsMultiMedia, PlacementOf(item), patched: item.IsPatchedVersion));
            if (folder is null)
            {
                continue;
            }

            if (!folders.TryGetValue(folder, out var entry))
            {
                entry = (folderName, []);
                folders[folder] = entry;
                order.Add(folder);
            }

            var key = _filterService.SerializeCanonicalGameKey(item.Parsed);
            var game = entry.Games.FindIndex(g => string.Equals(g.Key, key, StringComparison.Ordinal));
            if (game < 0)
            {
                entry.Games.Add((key, [item]));
            }
            else
            {
                entry.Games[game].Items.Add(item);
            }
        }

        var shared = new List<string>();
        foreach (var folder in order)
        {
            var (name, games) = folders[folder];
            if (games.Count < 2)
            {
                continue;
            }

            shared.Add(name);
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (_, gameItems) in games)
            {
                var suffix = _organizer.GameFolderSuffix(gameItems[0].Parsed);
                var numbered = suffix;
                for (var number = 2; !taken.Add(numbered); number++)
                {
                    numbered = $"{suffix} ({number})";
                }

                foreach (var item in gameItems)
                {
                    _gameFolderSuffixes[item] = numbered;
                }
            }
        }

        if (shared.Count > 0)
        {
            _log(LogLevel.Info, LocalizedMessage.Create(
                "log.game_folders_separated",
                ("count", shared.Count),
                ("folders", string.Join(", ", shared.Take(5)) + (shared.Count > 5 ? ", …" : string.Empty))));
        }

        return shared;
    }

    /// <summary>
    /// Resolves the target of the origin of a patched version before the patched version resolves its own: written
    /// before its origin (a move leaves the source after it), the patched version would otherwise take the name of an
    /// origin that has the same. Only for an origin the sort writes, whose names are safe (an unsafe one is refused when
    /// its turn comes, without target).
    /// </summary>
    private void ReserveOriginTarget(ProcessItem origin, ISet<string> claimedPaths)
    {
        if (origin.Status != FileStatus.Valid || _reservedTargets.ContainsKey(origin) || FindUnsafeName(origin) is not null)
        {
            return;
        }

        var candidate = TargetOf(origin);
        _reservedTargets[origin] = (candidate, ResolveItemSet(origin, candidate, claimedPaths));
    }

    /// <summary>
    /// Last check before anything is written, by a simulation as well: a target outside the destination puts its item in
    /// error, with nothing written. The names that would lead there are refused before (<see cref="RejectsUnsafeNames"/>),
    /// but every write is guarded anyway.
    /// </summary>
    private bool IsOutsideDestination(ProcessItem item, string targetPath)
    {
        if (PathOrganizerService.IsInsideDirectory(targetPath, _config.DestinationDir))
        {
            return false;
        }

        item.Status = FileStatus.Error;
        item.StatusReason = LocalizedMessage.Create("reason.target_outside_destination", ("target", targetPath));
        _log(LogLevel.Error, LocalizedMessage.Create("log.target_outside_destination", ("name", item.DisplayName), ("target", targetPath)));
        return true;
    }

    /// <summary>
    /// Target paths of an item and of its companion files, resolved together against collisions.
    /// </summary>
    private sealed record TargetSet(string PrimaryTarget, IReadOnlyList<string> RelatedTargets, bool Skipped);

    /// <summary>
    /// Target file name of a companion item: its DAT name when identified, otherwise its own file name
    /// (the archive member name for files read from a ZIP archive, not the archive name).
    /// </summary>
    private static string GetRelatedTargetName(ProcessItem relItem) =>
        !string.IsNullOrEmpty(relItem.TargetFilename)
            ? relItem.TargetFilename
            : Path.GetFileName(relItem.DisplayName);

    /// <param name="collisionMode">Mode of a collision, when the item does not follow the one of the run.</param>
    private TargetSet ResolveItemSet(ProcessItem item, string candidateTarget, ISet<string> claimedPaths, CollisionMode? collisionMode = null)
    {
        var mode = collisionMode ?? GetCollisionMode(item);
        var (finalPaths, skipped) = _organizer.ResolveSetCollision(CandidateTargets(item, candidateTarget), mode, claimedPaths);
        return finalPaths.Count == 1 + item.RelatedItems.Count
            ? new TargetSet(finalPaths[0], finalPaths.Skip(1).ToList(), skipped)
            : new TargetSet(finalPaths[0], item.RelatedItems.Select(_ => finalPaths[0]).ToList(), skipped);
    }

    /// <summary>
    /// The targets of an item before any collision: its own, then those of its companions in the same folder; only its
    /// own when they go into one archive, which alone may collide.
    /// </summary>
    private List<string> CandidateTargets(ProcessItem item, string candidateTarget)
    {
        var candidates = new List<string>(item.RelatedItems.Count + 1) { candidateTarget };
        if (!UsesZip(item) && !item.PreservesSourceArchive(_config))
        {
            var parent = Path.GetDirectoryName(candidateTarget) ?? _config.DestinationDir;
            candidates.AddRange(item.RelatedItems.Select(rel => Path.Combine(parent, GetRelatedTargetName(rel))));
        }

        return candidates;
    }

    private bool IsZipMode => _config.TransferMode == TransferMode.Zip;

    /// <summary>
    /// Whether an item and its companions go into an archive of their own (ZIP mode). A MAME set already is an archive
    /// and its CHD disks must stay files: they are transferred as they are.
    /// </summary>
    private bool UsesZip(ProcessItem item) => IsZipMode && !IsKeptAsIs(item);

    private static bool IsKeptAsIs(ProcessItem item) => item.IsWholeArchive || item.Parsed.Convention.IsMameSets();

    /// <summary>
    /// Collision mode of an item. MAME finds a set and its disks by their names only: a renamed copy would be of no use,
    /// so the renaming mode skips them like a duplicate.
    /// </summary>
    private CollisionMode GetCollisionMode(ProcessItem item) =>
        _config.CollisionMode == CollisionMode.Rename && IsKeptAsIs(item) ? CollisionMode.Skip : _config.CollisionMode;

    /// <summary>Target of an item: in ZIP mode, the archive named after the file (its extension replaced by <c>.zip</c>).</summary>
    private string ToTargetPath(ProcessItem item, string fileTarget) => UsesZip(item) ? Path.ChangeExtension(fileTarget, ".zip") : fileTarget;

    /// <summary>
    /// ZIP mode: writes the item and its companions into one TorrentZip archive (<see cref="TorrentZipWriter"/>), the
    /// archive that RomVault writes from the same files. Cancellable, removed on failure, optionally verified,
    /// then journaled.
    /// </summary>
    private async Task TransferAsZipAsync(ProcessItem item, TargetSet set, FileStatus status, CancellationToken cancellationToken)
    {
        foreach (var relItem in item.RelatedItems)
        {
            relItem.TargetPath = set.PrimaryTarget;
            relItem.FinalTargetPath = set.PrimaryTarget;
            relItem.Status = status;
        }

        if (IsOutsideDestination(item, set.PrimaryTarget) || _isDryRun)
        {
            return;
        }

        var zipPath = set.PrimaryTarget;
        var members = new List<(string EntryName, ProcessItem Source)>
        {
            (!string.IsNullOrEmpty(item.TargetFilename) ? item.TargetFilename : Path.GetFileName(item.DisplayName), item)
        };
        members.AddRange(item.RelatedItems.Select(rel => (GetRelatedTargetName(rel), rel)));
        var ordered = members
            .Select(m => (EntryName: TorrentZipWriter.NormalizeName(m.EntryName), m.Source))
            .DistinctBy(m => m.EntryName, StringComparer.OrdinalIgnoreCase)
            .OrderBy(m => m.EntryName, TorrentZipWriter.NameComparer)
            .ToList();

        // A patched file is written next to the archive just before its entry, then deleted: one at a time, whatever their
        // number
        string? patchedData = null;
        var current = item;
        try
        {
            var parentDir = Path.GetDirectoryName(zipPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            var replacedExistingFile = File.Exists(zipPath);
            var writePath = GetWritePath(zipPath);
            var extendedWrite = _organizer.FormatWindowsExtendedPath(writePath);
            var extendedZip = _organizer.FormatWindowsExtendedPath(zipPath);
            _currentTargetInProgress = writePath;

            // CRC32 of each entry, in the order of the archive. The writer reads the stream back only to move the data of
            // an entry whose expected size missed the ZIP64 decision
            var crcs = new List<string>(ordered.Count);
            var patchedFiles = new List<(ProcessItem File, string Crc, long Size)>();
            await using (var zipStream = WrapTarget(new FileStream(extendedWrite, FileMode.Create, FileAccess.ReadWrite, FileShare.None, CopyBufferSize, useAsync: true)))
            {
                var writer = new TorrentZipWriter(zipStream);
                foreach (var (entryName, source) in ordered)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    current = source;
                    Stream data;
                    if (source.Patch is not null)
                    {
                        patchedData = DestinationGuard.CreateReplacementPath(zipPath);
                        await WritePatchedAsync(source, zipPath, patchedData, cancellationToken).ConfigureAwait(false);
                        data = new FileStream(_organizer.FormatWindowsExtendedPath(patchedData), FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    }
                    else if (IsPatchedDescriptor(source))
                    {
                        var (_, rewritten) = await RewriteDescriptorAsync(source.PatchedFrom!, RenamedFromOrigins(item, GetRelatedTargetName), _checksumService, _opticalService, cancellationToken).ConfigureAwait(false);
                        data = new MemoryStream(rewritten);
                    }
                    else if (ReferenceEquals(source, item) && RenamedTracks(item) is { Count: > 0 } renamedTracks)
                    {
                        // The tracks take the names of the DAT in the archive: the descriptor of a renamed disc follows
                        var (_, rewritten) = await RewriteDescriptorAsync(source, renamedTracks, _checksumService, _opticalService, cancellationToken).ConfigureAwait(false);
                        data = new MemoryStream(rewritten);
                    }
                    else
                    {
                        data = WrapSource(OpenSource(source.PatchedFrom ?? source));
                    }

                    await using (data.ConfigureAwait(false))
                    {
                        var expectedSize = data.CanSeek ? data.Length : source.FileSize;
                        var crc = FormatCrc(await writer.AddEntryAsync(entryName, data, expectedSize, cancellationToken).ConfigureAwait(false));
                        crcs.Add(crc);
                        if (source.IsPatchedVersion)
                        {
                            patchedFiles.Add((source, crc, expectedSize));
                        }
                    }

                    DeleteTemporary(patchedData);
                    patchedData = null;
                }

                current = item;

                await writer.FinishAsync(cancellationToken).ConfigureAwait(false);
            }

            await VerifyZipAsync(extendedWrite, crcs, cancellationToken).ConfigureAwait(false);
            ReplaceTarget(writePath, zipPath);
            foreach (var (file, crc, size) in patchedFiles)
            {
                file.Crc32 = crc;
                file.FileSize = size;
            }

            _currentTargetInProgress = null;

            string zipCrc;
            await using (var written = new FileStream(extendedZip, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                zipCrc = await CopyStreamAsync(written, Stream.Null, cancellationToken).ConfigureAwait(false);
            }

            var origin = item.PatchOrigin;
            await RecordAsync(new JournalOperation(
                JournalOperationKind.ZipArchive,
                zipPath,
                origin?.SourcePath ?? item.ArchivePath ?? item.SourcePath,
                origin is null ? item.ArchiveMember : origin.ArchiveMember,
                new FileInfo(zipPath).Length,
                zipCrc,
                ReplacedExistingFile: replacedExistingFile,
                PatchPath: PatchPathOf(item))).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            CleanupPartial();
            throw;
        }
        catch (PatchException ex)
        {
            CleanupPartial();
            FailPatched(item, ex, current);
        }
        catch (Exception ex)
        {
            CleanupPartial();
            item.Status = FileStatus.Error;
            item.ErrorMessage = ex.Message;
            foreach (var relItem in item.RelatedItems)
            {
                relItem.Status = FileStatus.Error;
            }

            if (ex is CopyVerificationException verification)
            {
                item.StatusReason = LocalizedMessage.Create("reason.copy_verification_failed", ("expected", verification.ExpectedCrc), ("actual", verification.ActualCrc));
                _log(LogLevel.Error, LocalizedMessage.Create(
                    "log.copy_verification_failed", ("name", item.DisplayName), ("expected", verification.ExpectedCrc), ("actual", verification.ActualCrc)));
            }
            else
            {
                _log(LogLevel.Error, LocalizedMessage.Create("log.transfer_error", ("name", item.DisplayName), ("error", ex.Message)));
                NoteFailure(item, ex);
            }
        }
        finally
        {
            DeleteTemporary(patchedData);
        }
    }

    // =========================================================================
    // Patched versions
    // =========================================================================

    /// <summary>
    /// Writes a patched version (<see cref="ProcessItem.Patch"/>) to <paramref name="targetPath"/>: a copy whatever the
    /// transfer mode, since a link cannot hold modified data, and a move never takes its origin, transferred on its own
    /// after it. The result is written under a temporary name, checked (the CRC32 of the source and, for UPS and BPS,
    /// of the result, by <see cref="IPatchService.ApplyAsync"/>; the copy re-read with <see cref="SortConfig.VerifyCopies"/>),
    /// put in place, then journaled as a copy, whose undo deletes the file if it did not change since.
    /// </summary>
    private async Task TransferPatchedAsync(ProcessItem item, string targetPath, CancellationToken cancellationToken)
    {
        NotePatchedCopies();
        if (IsOutsideDestination(item, targetPath) || _isDryRun)
        {
            return;
        }

        try
        {
            var parentDir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            var replacedExistingFile = File.Exists(targetPath);
            var writePath = GetWritePath(targetPath);
            _currentTargetInProgress = writePath;
            var result = await WritePatchedAsync(item, targetPath, writePath, cancellationToken).ConfigureAwait(false);
            var crc = FormatCrc(result.Crc32);
            await VerifyTargetAsync(_organizer.FormatWindowsExtendedPath(writePath), crc, cancellationToken).ConfigureAwait(false);
            ReplaceTarget(writePath, targetPath);

            // Complete but not journaled yet: removed if what follows fails, the origin being untouched
            _currentTargetInProgress = targetPath;
            item.Crc32 = crc;
            var origin = item.Patch!.Origin;
            var operation = new JournalOperation(
                JournalOperationKind.Copy,
                targetPath,
                origin.SourcePath,
                origin.ArchiveMember,
                result.Size,
                crc,
                ReplacedExistingFile: replacedExistingFile,
                PatchPath: PatchPathOf(item));
            _currentTargetInProgress = null;
            await RecordAsync(operation).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            CleanupPartial();
            throw;
        }
        catch (PatchException ex)
        {
            CleanupPartial();
            FailPatched(item, ex);
        }
        catch (CopyVerificationException ex)
        {
            CleanupPartial();
            item.Status = FileStatus.Error;
            item.StatusReason = LocalizedMessage.Create("reason.copy_verification_failed", ("expected", ex.ExpectedCrc), ("actual", ex.ActualCrc));
            item.ErrorMessage = ex.Message;
            _log(LogLevel.Error, LocalizedMessage.Create(
                "log.copy_verification_failed", ("name", item.DisplayName), ("expected", ex.ExpectedCrc), ("actual", ex.ActualCrc)));
        }
        catch (Exception ex)
        {
            CleanupPartial();
            item.Status = FileStatus.Error;
            item.ErrorMessage = ex.Message;
            _log(LogLevel.Error, LocalizedMessage.Create("log.transfer_error", ("name", item.DisplayName), ("error", ex.Message)));
            NoteFailure(item, ex);
        }
    }

    private void NotePatchedCopies()
    {
        if (_config.TransferMode is TransferMode.HardLink or TransferMode.SymbolicLink && !_patchedCopiesNoted)
        {
            _patchedCopiesNoted = true;
            _log(LogLevel.Info, LocalizedMessage.Create("log.patched_written_as_copies"));
        }
    }

    /// <summary>
    /// Writes the patched version of a game in several files: its patched tracks first, so that a patch refused leaves
    /// nothing else behind, then its descriptor with the new names, then the other tracks, copied whatever the transfer
    /// mode (their originals stay with the original game, which a move transfers after it). The first failure stops it: the
    /// files already written stay, journaled, and the whole game is in error.
    /// </summary>
    private async Task TransferPatchedSetAsync(ProcessItem item, TargetSet set, ProcessStats stats, CancellationToken cancellationToken)
    {
        NotePatchedCopies();

        // The size of the descriptor changes with the names it holds
        var countedBytes = item.FileSize + item.RelatedItems.Sum(r => r.FileSize);
        for (var i = 0; i < item.RelatedItems.Count; i++)
        {
            item.RelatedItems[i].TargetPath = set.RelatedTargets[i];
            item.RelatedItems[i].FinalTargetPath = set.RelatedTargets[i];
            item.RelatedItems[i].Status = FileStatus.Valid;
        }

        var files = item.RelatedItems.Prepend(item)
            .OrderBy(file => file.Patch is not null ? 0 : IsPatchedDescriptor(file) ? 1 : 2)
            .ToList();
        for (var i = 0; i < files.Count; i++)
        {
            var file = files[i];
            if (file.Patch is not null)
            {
                await TransferPatchedAsync(file, file.FinalTargetPath!, cancellationToken).ConfigureAwait(false);
            }
            else if (IsPatchedDescriptor(file))
            {
                await PerformDescriptorRewriteAsync(
                    file, RenamedFromOrigins(item, it => it.FinalTargetPath!), cancellationToken, copyOf: file.PatchedFrom).ConfigureAwait(false);
            }
            else
            {
                await PerformTransferAsync(file, cancellationToken, copyOf: file.PatchedFrom).ConfigureAwait(false);
            }

            if (file.Status != FileStatus.Error)
            {
                continue;
            }

            // The files after it are not written
            foreach (var missing in files.Skip(i + 1).Where(f => !ReferenceEquals(f, item)))
            {
                missing.Status = FileStatus.Error;
                missing.StatusReason = LocalizedMessage.Create(
                    i == 0 ? "reason.set_transfer_failed" : "reason.set_transfer_incomplete", ("name", file.DisplayName));
            }

            item.Status = FileStatus.Error;
            item.ErrorMessage ??= file.ErrorMessage;
            if (i == 0)
            {
                // Nothing was written: the reason of the failure is that of the game
                if (!ReferenceEquals(file, item))
                {
                    item.StatusReason = file.StatusReason ?? LocalizedMessage.Create("reason.set_transfer_failed", ("name", file.DisplayName));
                }
            }
            else
            {
                item.StatusReason = LocalizedMessage.Create("reason.set_transfer_incomplete", ("name", file.DisplayName));
                _log(LogLevel.Warn, LocalizedMessage.Create("log.set_transfer_incomplete", ("name", item.DisplayName), ("failed", file.DisplayName)));
            }

            CountFailedSet(FileStatus.Valid, stats, countedBytes);
            return;
        }
    }

    /// <summary>
    /// The tracks of a descriptor that an archive written by the sort names otherwise than the source; none for any other
    /// item.
    /// </summary>
    private Dictionary<string, string> RenamedTracks(ProcessItem item) =>
        RenamedFiles(item.IsPatchedVersion || !_opticalService.IsDescriptor(item.DisplayName)
            ? []
            : item.RelatedItems.Select(track => (track.DisplayName, GetRelatedTargetName(track))));

    /// <summary>The files written under another name than theirs, by this name, from the names or paths of each.</summary>
    internal static Dictionary<string, string> RenamedFiles(IEnumerable<(string Source, string Target)> files)
    {
        var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (source, target) in files)
        {
            var (oldName, newName) = (Path.GetFileName(source), Path.GetFileName(target));
            if (!string.Equals(oldName, newName, StringComparison.Ordinal))
            {
                renamed[oldName] = newName;
            }
        }

        return renamed;
    }

    /// <summary>Whether a file of a patched version is the descriptor of its game, written again with the new names.</summary>
    internal static bool IsPatchedDescriptor(ProcessItem file) =>
        file is { Patch: null, PatchedFrom: { } origin } && OpticalCompanionService.IsDescriptorFile(origin.DisplayName);

    /// <summary>
    /// The names of the tracks of the original game, in the source and in the DAT, with those of its patched version
    /// (<paramref name="nameOf"/>, a name or a path): what the descriptor of the patched version names instead.
    /// </summary>
    internal static Dictionary<string, string> RenamedFromOrigins(ProcessItem patchedSet, Func<ProcessItem, string> nameOf)
    {
        var renamed = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in patchedSet.RelatedItems.Prepend(patchedSet))
        {
            var newName = Path.GetFileName(nameOf(file));
            renamed.TryAdd(Path.GetFileName(file.PatchedFrom!.DisplayName), newName);
            renamed.TryAdd(Path.GetFileName(GetRelatedTargetName(file.PatchedFrom)), newName);
        }

        return renamed;
    }

    /// <summary>
    /// Preserved archive mode: transfers the source archive itself (<see cref="ProcessItem.ArchivePath"/>) to
    /// <see cref="TargetSet.PrimaryTarget"/> instead of extracting its member.
    /// </summary>
    private async Task TransferPreservedArchiveAsync(ProcessItem item, TargetSet set, CancellationToken cancellationToken)
    {
        var targetPath = set.PrimaryTarget;
        if (string.IsNullOrEmpty(targetPath) || IsOutsideDestination(item, targetPath) || _isDryRun)
        {
            foreach (var relItem in item.RelatedItems)
            {
                relItem.Status = item.Status;
                relItem.StatusReason = item.StatusReason;
                relItem.TargetPath = targetPath;
                relItem.FinalTargetPath = targetPath;
            }
            return;
        }

        await PerformTransferAsync(item, cancellationToken, sourcePathOverride: item.ArchivePath).ConfigureAwait(false);

        foreach (var relItem in item.RelatedItems)
        {
            relItem.Status = item.Status;
            relItem.StatusReason = item.StatusReason;
            relItem.ErrorMessage = item.ErrorMessage;
            relItem.TargetPath = targetPath;
            relItem.FinalTargetPath = targetPath;
        }
    }

    /// <summary>
    /// Applies the patch of <paramref name="item"/> to its origin, read only, and writes the result to
    /// <paramref name="writePath"/> (<see cref="PatchApplier.ApplyAsync"/>). An origin in an archive is first extracted
    /// next to <paramref name="targetPath"/>, named as a replacement of it: a file a stopped sort leaves is cleaned like
    /// any replacement of the target, and no scan takes it for a file of the collection.
    /// </summary>
    private Task<PatchResult> WritePatchedAsync(ProcessItem item, string targetPath, string writePath, CancellationToken cancellationToken) =>
        PatchApplier.ApplyAsync(
            _patchService,
            _checksumService,
            item.Patch!,
            writePath,
            DestinationGuard.CreateReplacementPath(targetPath),
            _organizer.FormatWindowsExtendedPath,
            WrapSource,
            WrapTarget,
            cancellationToken);

    /// <summary>A patched version in error: its patch refused it, and why (<c>patch.error_*</c>).</summary>
    /// <param name="file">The file whose patch it is, for a game in several files.</param>
    private void FailPatched(ProcessItem item, PatchException exception, ProcessItem? file = null)
    {
        item.Status = FileStatus.Error;
        item.StatusReason = LocalizedMessage.Create("reason.patch_failed", ("error", exception.Reason));
        item.ErrorMessage = exception.Message;
        _log(LogLevel.Error, LocalizedMessage.Create("log.patch_failed", ("name", (file ?? item).DisplayName), ("error", exception.Reason)));
    }

    /// <summary>
    /// The patches of a written file, for the journal: each its file, or the member of its archive after the archive; those
    /// of every track for the archive of a game in several files.
    /// </summary>
    private static string? PatchPathOf(ProcessItem item) =>
        string.Join("; ", item.Patches.Select(p => p.File.ArchiveMember is { } member ? Path.Combine(p.File.SourcePath, member) : p.File.SourcePath))
            is { Length: > 0 } paths ? paths : null;

    /// <summary>Deletes a temporary file of a transfer, best effort: one left behind is removed by a later sort.</summary>
    private void DeleteTemporary(string? path)
    {
        if (path is not null)
        {
            PatchApplier.TryDelete(_organizer.FormatWindowsExtendedPath(path));
        }
    }

    /// <summary>Data of an item to copy: the member of its archive, or its file.</summary>
    private Stream OpenSource(ProcessItem item) => OpenSource(item, _checksumService);

    private static Stream OpenSource(ProcessItem item, IChecksumService checksumService) =>
        !string.IsNullOrEmpty(item.ArchivePath) && !string.IsNullOrEmpty(item.ArchiveMember)
            ? checksumService.OpenArchiveMember(item.ArchivePath, item.ArchiveMember)
            : new FileStream(item.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan);

    /// <summary>
    /// When <see cref="SortConfig.VerifyCopies"/> is enabled, checks the TorrentZip signature of a written archive (its
    /// comment and the CRC32 of its central directory), then decompresses every entry and compares its CRC32 with the
    /// data read from its source (and with the CRC32 recorded by the archive). The entries are taken in the order of the
    /// archive, not by name: a name written in code page 437 does not read back as written.
    /// </summary>
    private async Task VerifyZipAsync(string extendedZip, IReadOnlyList<string> expectedCrcs, CancellationToken cancellationToken)
    {
        AfterTargetWritten?.Invoke(extendedZip);
        if (!_config.VerifyCopies)
        {
            return;
        }

        await using (var archive = new FileStream(extendedZip, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferSize, FileOptions.Asynchronous))
        {
            var (declared, actual) = await TorrentZipWriter.ReadSignatureAsync(archive, cancellationToken).ConfigureAwait(false);
            if (declared is null || !string.Equals(declared, actual, StringComparison.Ordinal))
            {
                throw new CopyVerificationException(declared?.ToLowerInvariant() ?? "--------", actual?.ToLowerInvariant() ?? "--------");
            }
        }

        using var zip = ZipFile.OpenRead(extendedZip);
        if (zip.Entries.Count != expectedCrcs.Count)
        {
            throw new CopyVerificationException(expectedCrcs.Count > 0 ? expectedCrcs[0] : "--------", "--------");
        }

        foreach (var (entry, expected) in zip.Entries.Zip(expectedCrcs))
        {
            string actual;
            try
            {
                await using var stream = entry.Open();
                actual = await CopyStreamAsync(stream, Stream.Null, cancellationToken).ConfigureAwait(false);
            }
            catch (InvalidDataException)
            {
                // A damaged entry fails its own CRC check while being read
                actual = FormatCrc(entry.Crc32);
                if (string.Equals(actual, expected, StringComparison.Ordinal))
                {
                    actual = "--------";
                }
            }

            if (!string.Equals(actual, expected, StringComparison.Ordinal) || !string.Equals(FormatCrc(entry.Crc32), expected, StringComparison.Ordinal))
            {
                throw new CopyVerificationException(expected, actual);
            }
        }
    }

    /// <summary>
    /// Marks a skipped item whose targets were already in the destination before the sort, none being claimed by
    /// another file of the run, and counts it; <see langword="false"/> for a target taken by the run itself.
    /// </summary>
    private static bool MarkAlreadyInDestination(ProcessItem item, TargetSet set, ISet<string> claimedPaths, ProcessStats stats)
    {
        var claimedByTheRun = set.RelatedTargets.Prepend(set.PrimaryTarget)
            .Any(path => claimedPaths.Contains(PathOrganizerService.NormalizeCollisionKey(path)));
        item.IsAlreadyInDestination = !claimedByTheRun;
        if (claimedByTheRun)
        {
            return false;
        }

        item.StatusReason = LocalizedMessage.Create("reason.already_in_destination");
        stats.AlreadyInDestinationCount++;
        return true;
    }

    private static void MarkRelatedItemsSkipped(ProcessItem item, TargetSet set)
    {
        for (var i = 0; i < item.RelatedItems.Count; i++)
        {
            var relItem = item.RelatedItems[i];
            relItem.Status = item.Status;
            relItem.StatusReason = item.StatusReason;
            relItem.IsAlreadyInDestination = item.IsAlreadyInDestination;
            relItem.TargetPath = set.RelatedTargets[i];
            relItem.FinalTargetPath = set.RelatedTargets[i];
        }
    }

    private async Task TransferRelatedItemsAsync(
        ProcessItem item,
        TargetSet set,
        FileStatus status,
        CancellationToken cancellationToken)
    {
        for (var i = 0; i < item.RelatedItems.Count; i++)
        {
            var relItem = item.RelatedItems[i];
            relItem.TargetPath = set.RelatedTargets[i];
            relItem.FinalTargetPath = set.RelatedTargets[i];
            relItem.Status = status;

            // A full disk: the next files of the game would fail as well
            if (StopReason is not null)
            {
                relItem.Status = FileStatus.Error;
                relItem.StatusReason = LocalizedMessage.Create("reason.sort_stopped");
                continue;
            }

            await PerformTransferAsync(relItem, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Transfers the primary item of a set. When its companion files were renamed to avoid a collision
    /// and the item is an optical descriptor, a rewritten descriptor referencing the new names is written instead.
    /// </summary>
    private Task TransferPrimaryAsync(ProcessItem item, TargetSet set, CancellationToken cancellationToken)
    {
        var renamedFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < item.RelatedItems.Count; i++)
        {
            var relItem = item.RelatedItems[i];
            var newName = Path.GetFileName(set.RelatedTargets[i]);
            foreach (var oldName in new[] { GetRelatedTargetName(relItem), Path.GetFileName(relItem.DisplayName) })
            {
                if (!string.Equals(oldName, newName, StringComparison.Ordinal))
                {
                    renamedFiles[oldName] = newName;
                }
            }
        }

        return renamedFiles.Count > 0 && _opticalService.IsDescriptor(item.DisplayName)
            ? PerformDescriptorRewriteAsync(item, renamedFiles, cancellationToken)
            : PerformTransferAsync(item, cancellationToken);
    }

    /// <param name="copyOf">
    /// The original descriptor a patched version is written from, which no transfer mode removes; <see langword="null"/>
    /// for the descriptor of the item itself.
    /// </param>
    private async Task PerformDescriptorRewriteAsync(
        ProcessItem item,
        IReadOnlyDictionary<string, string> renamedFiles,
        CancellationToken cancellationToken,
        ProcessItem? copyOf = null)
    {
        var targetPath = item.FinalTargetPath;
        if (string.IsNullOrEmpty(targetPath) || IsOutsideDestination(item, targetPath))
        {
            return;
        }

        var isLinkMode = _config.TransferMode is TransferMode.HardLink or TransferMode.SymbolicLink;
        var logLevel = isLinkMode ? LogLevel.Warn : LogLevel.Info;
        var logKey = isLinkMode ? "log.descriptor_rewritten_copy" : "log.descriptor_rewritten";
        if (_isDryRun)
        {
            if (copyOf is null)
            {
                _log(logLevel, LocalizedMessage.Create(logKey, ("name", item.DisplayName)));
            }

            return;
        }

        try
        {
            var parentDir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            var source = copyOf ?? item;
            var isArchiveMember = !string.IsNullOrEmpty(source.ArchivePath) && !string.IsNullOrEmpty(source.ArchiveMember);
            var (original, bytes) = await RewriteDescriptorAsync(source, renamedFiles, _checksumService, _opticalService, cancellationToken).ConfigureAwait(false);

            // A move must still remove the source descriptor once its rewritten copy is safely written, on the disk;
            // its original content is journaled so that an undo can restore it
            var removesSource = copyOf is null && !isArchiveMember && _config.TransferMode == TransferMode.Move;
            var replacedExistingFile = File.Exists(targetPath);
            var writePath = GetWritePath(targetPath);
            _currentTargetInProgress = writePath;
            await using (var file = new FileStream(_organizer.FormatWindowsExtendedPath(writePath), FileMode.Create, FileAccess.Write, FileShare.None, CopyBufferSize, useAsync: true))
            await using (var stream = WrapTarget(file))
            {
                await stream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
                if (removesSource)
                {
                    await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
                    FlushToDisk(file);
                }
            }

            ReplaceTarget(writePath, targetPath);
            _currentTargetInProgress = null;

            if (removesSource)
            {
                File.Delete(item.SourcePath);
            }

            await RecordAsync(new JournalOperation(
                JournalOperationKind.DescriptorRewrite,
                targetPath,
                isArchiveMember ? source.ArchivePath : source.SourcePath,
                isArchiveMember ? source.ArchiveMember : null,
                bytes.Length,
                FormatCrc(Crc32.HashToUInt32(bytes)),
                ReplacedExistingFile: replacedExistingFile,
                OriginalContentBase64: removesSource ? Convert.ToBase64String(original) : null)).ConfigureAwait(false);

            if (copyOf is not null)
            {
                item.Crc32 = FormatCrc(Crc32.HashToUInt32(bytes));
                item.FileSize = bytes.Length;
                return;
            }

            _log(logLevel, LocalizedMessage.Create(logKey, ("name", item.DisplayName)));
        }
        catch (OperationCanceledException)
        {
            CleanupPartial();
            throw;
        }
        catch (Exception ex)
        {
            CleanupPartial();
            item.Status = FileStatus.Error;
            item.ErrorMessage = ex.Message;
            _log(LogLevel.Error, LocalizedMessage.Create("log.transfer_error", ("name", item.DisplayName), ("error", ex.Message)));
            NoteFailure(item, ex);
        }
    }

    /// <summary>
    /// The content of a descriptor, and the one that names the files as <paramref name="renamedFiles"/> does
    /// (<see cref="IOpticalCompanionService.RewriteReferencedFiles"/>), in the same encoding.
    /// </summary>
    internal static async Task<(byte[] Original, byte[] Rewritten)> RewriteDescriptorAsync(
        ProcessItem descriptor,
        IReadOnlyDictionary<string, string> renamedFiles,
        IChecksumService checksumService,
        IOpticalCompanionService opticalService,
        CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await using (var source = OpenSource(descriptor, checksumService))
        {
            await source.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        }

        var original = buffer.ToArray();
        return (original, RewriteDescriptor(original, descriptor.DisplayName, renamedFiles, opticalService));
    }

    /// <summary>The content of the descriptor <paramref name="name"/>, once its files are named as in <paramref name="renamedFiles"/>.</summary>
    internal static byte[] RewriteDescriptor(
        byte[] original,
        string name,
        IReadOnlyDictionary<string, string> renamedFiles,
        IOpticalCompanionService opticalService)
    {
        var (text, encoding) = OpticalCompanionService.Decode(original);
        var rewritten = opticalService.RewriteReferencedFiles(text, Path.GetExtension(name), renamedFiles);
        return [.. encoding.GetPreamble(), .. encoding.GetBytes(rewritten)];
    }

    /// <param name="sourcePathOverride">The archive of a preserved one, transferred whole instead of its member.</param>
    /// <param name="copyOf">
    /// The original file a patched version of a game in several files takes as it is: always copied, the original following
    /// the transfer mode with its own game.
    /// </param>
    public async Task PerformTransferAsync(
        ProcessItem item,
        CancellationToken cancellationToken = default,
        string? sourcePathOverride = null,
        ProcessItem? copyOf = null)
    {
        var targetPath = item.FinalTargetPath;
        if (string.IsNullOrEmpty(targetPath) || IsOutsideDestination(item, targetPath) || _isDryRun)
        {
            return;
        }

        try
        {
            var parentDir = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                Directory.CreateDirectory(parentDir);
            }

            var extendedTarget = _organizer.FormatWindowsExtendedPath(targetPath);
            var replacedExistingFile = File.Exists(targetPath);

            // The data goes to a file next to the target, put in its place once complete: the one deleted on failure
            var writePath = GetWritePath(targetPath);
            var extendedWrite = _organizer.FormatWindowsExtendedPath(writePath);
            _currentTargetInProgress = writePath;
            JournalOperation operation;

            var source = copyOf ?? item;
            if (sourcePathOverride is null && !string.IsNullOrEmpty(source.ArchivePath) && !string.IsNullOrEmpty(source.ArchiveMember))
            {
                // Extraction of a ZIP, 7z or RAR member (the archive stays in place, even for a move)
                string crc;
                string archiveCrc;
                long length;
                await using (var src = _checksumService.OpenArchiveMember(source.ArchivePath, source.ArchiveMember))
                await using (var dst = WrapTarget(new FileStream(extendedWrite, FileMode.Create, FileAccess.Write, FileShare.None, CopyBufferSize, useAsync: true)))
                {
                    crc = await CopyStreamAsync(WrapSource(src), dst, cancellationToken).ConfigureAwait(false);
                    archiveCrc = src.ExpectedCrc32;
                    length = dst.Length;
                }

                // The extracted data must also match the CRC recorded in the archive, when it records one
                if (_config.VerifyCopies && archiveCrc.Length > 0 && !string.Equals(crc, archiveCrc, StringComparison.Ordinal))
                {
                    throw new CopyVerificationException(archiveCrc, crc);
                }
                await VerifyTargetAsync(extendedWrite, crc, cancellationToken).ConfigureAwait(false);
                ReplaceTarget(writePath, targetPath);
                _currentTargetInProgress = targetPath;
                operation = new JournalOperation(JournalOperationKind.Extract, targetPath, source.ArchivePath, source.ArchiveMember, length, crc);
            }
            else
            {
                var sourcePath = sourcePathOverride ?? source.SourcePath;
                switch (copyOf is null ? _config.TransferMode : TransferMode.Copy)
                {
                    case TransferMode.Move:
                        _volumeRoots ??= VolumeLocator.GetVolumeRoots();
                        if (VolumeLocator.AreOnSameVolume(
                                Path.GetFullPath(sourcePath),
                                Path.GetFullPath(targetPath),
                                _volumeRoots,
                                ignoreCase: OperatingSystem.IsWindows()))
                        {
                            // Same volume: atomic rename, which never leaves a partial file and keeps the target on
                            // failure. Once done, the target is the only copy of the file: never deleted by a cleanup.
                            var length = new FileInfo(sourcePath).Length;
                            _currentTargetInProgress = null;
                            File.Move(sourcePath, extendedTarget, overwrite: true);
                            operation = new JournalOperation(JournalOperationKind.Move, targetPath, sourcePath, Size: length);
                        }
                        else
                        {
                            // Different volumes: cancellable copy, then deletion of the source once the copy is complete,
                            // on the disk (a power cut or a disk unplugged right after would otherwise lose the file) and
                            // verified, when enabled
                            var crc = await CopyFileAsync(sourcePath, extendedWrite, WrapSourceStream, WrapTargetStream, FlushToDisk, cancellationToken).ConfigureAwait(false);
                            await VerifyTargetAsync(extendedWrite, crc, cancellationToken).ConfigureAwait(false);
                            ReplaceTarget(writePath, targetPath);
                            _currentTargetInProgress = targetPath;
                            var length = new FileInfo(extendedTarget).Length;
                            File.Delete(sourcePath);

                            // The source is gone: the target is now the only copy of the file
                            _currentTargetInProgress = null;
                            operation = new JournalOperation(JournalOperationKind.Move, targetPath, sourcePath, Size: length, Crc: crc);
                        }
                        _crcCache?.Rename(sourcePath, targetPath);
                        break;

                    case TransferMode.HardLink:
                        CreateHardLinkCrossPlatform(sourcePath, extendedWrite);
                        ReplaceTarget(writePath, targetPath);
                        _currentTargetInProgress = targetPath;
                        operation = new JournalOperation(JournalOperationKind.HardLink, targetPath, sourcePath, Size: new FileInfo(extendedTarget).Length);
                        break;

                    case TransferMode.SymbolicLink:
                        File.CreateSymbolicLink(extendedWrite, sourcePath);
                        ReplaceTarget(writePath, targetPath);
                        _currentTargetInProgress = targetPath;
                        operation = new JournalOperation(JournalOperationKind.SymbolicLink, targetPath, sourcePath);
                        break;

                    default:
                        {
                            var crc = await CopyFileAsync(sourcePath, extendedWrite, WrapSourceStream, WrapTargetStream, flushToDisk: null, cancellationToken).ConfigureAwait(false);
                            await VerifyTargetAsync(extendedWrite, crc, cancellationToken).ConfigureAwait(false);
                            ReplaceTarget(writePath, targetPath);

                            // Complete but not journaled yet: removed if what follows fails, the source being untouched
                            _currentTargetInProgress = targetPath;
                            operation = new JournalOperation(JournalOperationKind.Copy, targetPath, sourcePath, Size: new FileInfo(extendedTarget).Length, Crc: crc);
                            break;
                        }
                }
            }

            _currentTargetInProgress = null;
            await RecordAsync(operation with { ReplacedExistingFile = replacedExistingFile }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            CleanupPartial();
            throw;
        }
        catch (CopyVerificationException ex)
        {
            // The corrupted target is deleted; the source is untouched since it is only removed after a verified copy
            CleanupPartial();
            item.Status = FileStatus.Error;
            item.StatusReason = LocalizedMessage.Create("reason.copy_verification_failed", ("expected", ex.ExpectedCrc), ("actual", ex.ActualCrc));
            item.ErrorMessage = ex.Message;
            _log(LogLevel.Error, LocalizedMessage.Create(
                "log.copy_verification_failed", ("name", item.DisplayName), ("expected", ex.ExpectedCrc), ("actual", ex.ActualCrc)));
        }
        catch (Exception ex)
        {
            CleanupPartial();
            item.Status = FileStatus.Error;
            item.ErrorMessage = ex.Message;
            _log(LogLevel.Error, LocalizedMessage.Create("log.transfer_error", ("name", item.DisplayName), ("error", ex.Message)));
            NoteFailure(item, ex);
        }
    }

    /// <summary>
    /// When <see cref="SortConfig.VerifyCopies"/> is enabled, re-reads a written target and compares its CRC32 with
    /// <paramref name="expectedCrc"/>, the CRC32 of the data read from the source during the copy.
    /// </summary>
    private async Task VerifyTargetAsync(string extendedTarget, string expectedCrc, CancellationToken cancellationToken)
    {
        AfterTargetWritten?.Invoke(extendedTarget);
        if (!_config.VerifyCopies)
        {
            return;
        }

        string actualCrc;
        await using (var stream = new FileStream(extendedTarget, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferSize, FileOptions.Asynchronous | FileOptions.SequentialScan))
        {
            actualCrc = await CopyStreamAsync(stream, Stream.Null, cancellationToken).ConfigureAwait(false);
        }

        if (!string.Equals(actualCrc, expectedCrc, StringComparison.Ordinal))
        {
            throw new CopyVerificationException(expectedCrc, actualCrc);
        }
    }

    private void CreateHardLinkCrossPlatform(string sourcePath, string targetPath)
    {
        if (File.Exists(targetPath))
        {
            File.Delete(targetPath);
        }

        if (OperatingSystem.IsWindows())
        {
            // The native call bypasses the long path support of .NET: both paths need the \\?\ form beyond MAX_PATH
            if (!CreateHardLinkWin32(targetPath, _organizer.FormatWindowsExtendedPath(sourcePath), IntPtr.Zero))
            {
                var err = Marshal.GetLastPInvokeError();
                throw new IOException(err switch
                {
                    17 => _i18n.Tr("log.hardlink_cross_device"), // ERROR_NOT_SAME_DEVICE
                    1 or 50 => _i18n.Tr("log.hardlink_unsupported_filesystem"), // ERROR_INVALID_FUNCTION, ERROR_NOT_SUPPORTED (FAT32, exFAT)
                    1142 => _i18n.Tr("log.hardlink_too_many_links"), // ERROR_TOO_MANY_LINKS
                    _ => Marshal.GetPInvokeErrorMessage(err)
                });
            }
        }
        else
        {
            if (LinkPosix(sourcePath, targetPath) != 0)
            {
                var errno = Marshal.GetLastPInvokeError();
                throw new IOException(errno switch
                {
                    18 => _i18n.Tr("log.hardlink_cross_device"), // EXDEV
                    31 => _i18n.Tr("log.hardlink_too_many_links"), // EMLINK
                    _ => Marshal.GetPInvokeErrorMessage(errno)
                });
            }
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLinkWin32(string lpFileName, string lpExistingFileName, IntPtr lpSecurityAttributes);

    [LibraryImport("libc", EntryPoint = "link", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int LinkPosix(string oldpath, string newpath);

    /// <summary>
    /// Copies a file with a large asynchronous buffer, checking <paramref name="cancellationToken"/> between chunks,
    /// and preserves the last write time of the source. Returns the CRC32 of the copied data, computed on the fly.
    /// The caller is responsible for deleting a partial target on failure.
    /// </summary>
    public static Task<string> CopyFileAsync(string sourcePath, string targetPath, CancellationToken cancellationToken) =>
        CopyFileAsync(sourcePath, targetPath, wrapSource: null, wrapTarget: null, flushToDisk: null, cancellationToken);

    /// <inheritdoc cref="CopyFileAsync(string, string, CancellationToken)"/>
    /// <param name="wrapSource">Wraps the stream read (<see cref="WrapSourceStream"/>).</param>
    /// <param name="wrapTarget">Wraps the stream written (<see cref="WrapTargetStream"/>).</param>
    /// <param name="flushToDisk">
    /// Called with the target, still open, once its data is written: for a move, puts it on the disk before the source is
    /// deleted (<see cref="FlushToDisk"/>).
    /// </param>
    internal static async Task<string> CopyFileAsync(
        string sourcePath,
        string targetPath,
        Func<Stream, Stream>? wrapSource,
        Func<Stream, Stream>? wrapTarget,
        Action<FileStream>? flushToDisk,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string crc;
        var sourceOptions = FileOptions.Asynchronous | FileOptions.SequentialScan;
        await using (var src = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, CopyBufferSize, sourceOptions))
        await using (var dst = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None, CopyBufferSize, FileOptions.Asynchronous))
        {
            var source = wrapSource?.Invoke(src) ?? src;
            var target = wrapTarget?.Invoke(dst) ?? dst;
            crc = await CopyStreamAsync(source, target, cancellationToken).ConfigureAwait(false);
            await target.FlushAsync(cancellationToken).ConfigureAwait(false);
            flushToDisk?.Invoke(dst);
        }

        File.SetLastWriteTimeUtc(targetPath, File.GetLastWriteTimeUtc(sourcePath));
        return crc;
    }

    /// <summary>
    /// Copies a stream chunk by chunk with an explicit cancellation check, since some streams
    /// (such as ZIP entry streams) ignore the token passed to their read methods.
    /// Returns the CRC32 of the copied data.
    /// </summary>
    private static async Task<string> CopyStreamAsync(Stream source, Stream destination, CancellationToken cancellationToken)
    {
        var crc32 = new Crc32();
        var buffer = ArrayPool<byte>.Shared.Rent(CopyBufferSize);
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = await source.ReadAsync(buffer.AsMemory(0, CopyBufferSize), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                crc32.Append(buffer.AsSpan(0, read));
                await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }

        return FormatCrc(crc32.GetCurrentHashAsUInt32());
    }

    public void CleanupPartial()
    {
        var target = _currentTargetInProgress;

        // Cleared in any case: a target left over from an earlier failure must never be deleted by a later one
        _currentTargetInProgress = null;
        if (string.IsNullOrEmpty(target))
        {
            return;
        }

        try
        {
            var extended = _organizer.FormatWindowsExtendedPath(target);
            if (File.Exists(extended) || new FileInfo(extended).LinkTarget is not null)
            {
                File.Delete(extended);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The destination may be gone (network share): nothing more to do
        }
    }

    /// <summary>
    /// Writes one <c>.m3u</c> playlist per release grouped by <see cref="MultiDiskEvaluator.GroupPlaylistReleases"/>. An
    /// existing playlist, or a path that a file of the sort took (<paramref name="claimedPaths"/>), follows the collision
    /// mode. A cancellation removes the playlist being written and is thrown again.
    /// </summary>
    public async Task GenerateM3uPlaylistsAsync(
        IReadOnlyList<IReadOnlyList<ProcessItem>> playlistReleases,
        ISet<string> claimedPaths,
        CancellationToken cancellationToken = default)
    {
        if (!_config.GenerateM3u)
        {
            return;
        }

        string[] descriptorExts = [".cue", ".gdi", ".chd", ".iso", ".zip", ".7z", ".rar"];
        var generatedM3uPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var groupItems in playlistReleases)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var hasDescriptor = groupItems.Any(it =>
                descriptorExts.Contains(Path.GetExtension(it.FinalTargetPath!).ToLowerInvariant()));

            IEnumerable<ProcessItem> candidateDiscs = hasDescriptor
                ? groupItems.Where(it => descriptorExts.Contains(Path.GetExtension(it.FinalTargetPath!).ToLowerInvariant())).ToList()
                : groupItems;

            // One line per medium, by disk then by side: each side of a disk is an image of its own ("Disk 1 of 2 Side A"
            // and "Side B"), which the playlist lists; a group of several dumps of one medium (a sort without 1G1R) lists
            // the first one. A medium with neither a number nor a side is always listed
            var seenMedia = new HashSet<(int Disk, string Side)>();
            var uniqueDiscs = new List<ProcessItem>();
            foreach (var it in candidateDiscs
                         .OrderBy(it => MultiDiskEvaluator.ExtractDiskNumber(it.Parsed))
                         .ThenBy(it => MultiDiskEvaluator.ExtractSide(it.Parsed) ?? string.Empty, StringComparer.Ordinal))
            {
                var dNum = MultiDiskEvaluator.ExtractDiskNumber(it.Parsed);
                var side = MultiDiskEvaluator.ExtractSide(it.Parsed);
                if ((dNum == 0 && side is null) || seenMedia.Add((dNum, side ?? string.Empty)))
                {
                    uniqueDiscs.Add(it);
                }
            }

            if (uniqueDiscs.Count < 2)
            {
                continue;
            }

            var firstPath = uniqueDiscs[0].FinalTargetPath!;
            var discParent = Path.GetDirectoryName(firstPath) ?? _config.DestinationDir;
            var m3uFilename = _organizer.GenerateM3uFilename(PathOrganizerService.WithoutDiscLabel(Path.GetFileName(firstPath), uniqueDiscs[0].Parsed));
            var destDir = _config.DestinationDir;
            var placement = _config.M3uPlacement;

            // A playlist read as a game takes the name of its folder, which BuildTargetPath named after it: ES-DE only
            // reads the folder as one game when both names are the same
            var asGame = _config.SubfolderMultidisk
                         && placement == M3uPlacementMode.GameFolder
                         && Path.GetFileName(discParent).EndsWith(".m3u", StringComparison.OrdinalIgnoreCase);
            if (asGame)
            {
                m3uFilename = Path.GetFileName(discParent);
            }

            string m3uDir;
            string m3uPath;
            List<string> lines;

            if (_config.SubfolderMultidisk && placement is M3uPlacementMode.Parent or M3uPlacementMode.ParentHidden)
            {
                m3uDir = Path.GetDirectoryName(discParent) ?? discParent;
                m3uPath = Path.Combine(m3uDir, m3uFilename);
                var subfolderName = Path.GetFileName(discParent);
                lines = uniqueDiscs.Select(it => $"{subfolderName}/{Path.GetFileName(it.FinalTargetPath!)}").ToList();
            }
            else
            {
                m3uDir = discParent;
                m3uPath = Path.Combine(m3uDir, m3uFilename);
                lines = uniqueDiscs.Select(it => Path.GetFileName(it.FinalTargetPath!)).ToList();
            }

            if (!PathOrganizerService.IsInsideDirectory(m3uPath, destDir))
            {
                _log(LogLevel.Error, LocalizedMessage.Create("log.target_outside_destination", ("name", m3uFilename), ("target", m3uPath)));
                continue;
            }

            if (!generatedM3uPaths.Add(Path.GetFullPath(m3uPath)))
            {
                continue;
            }

            // A playlist follows the collision mode as any other target: an existing one is skipped, renamed or replaced.
            // A playlist read as a game is never renamed, its folder could not follow: an existing one is kept instead
            var collisionMode = asGame && _config.CollisionMode == CollisionMode.Rename ? CollisionMode.Skip : _config.CollisionMode;
            var (resolvedPath, isSkipped) = _organizer.ResolveCollision(m3uPath, collisionMode, claimedPaths);
            if (isSkipped)
            {
                _log(LogLevel.Skip, LocalizedMessage.Create("log.m3u_skipped_existing", ("path", Path.GetRelativePath(destDir, m3uPath))));
                continue;
            }

            m3uPath = resolvedPath;
            var m3uContent = string.Join("\n", lines) + "\n";
            var relDisp = Path.GetRelativePath(destDir, m3uPath);

            if (!_isDryRun)
            {
                try
                {
                    Directory.CreateDirectory(m3uDir);
                    var m3uBytes = new UTF8Encoding(false).GetBytes(m3uContent);
                    var replacedExistingFile = File.Exists(m3uPath);
                    var writePath = GetWritePath(m3uPath);
                    _currentTargetInProgress = writePath;
                    await File.WriteAllBytesAsync(_organizer.FormatWindowsExtendedPath(writePath), m3uBytes, cancellationToken).ConfigureAwait(false);
                    ReplaceTarget(writePath, m3uPath);
                    _currentTargetInProgress = null;
                    await RecordAsync(new JournalOperation(
                        JournalOperationKind.Playlist,
                        m3uPath,
                        Size: m3uBytes.Length,
                        Crc: FormatCrc(Crc32.HashToUInt32(m3uBytes)),
                        ReplacedExistingFile: replacedExistingFile)).ConfigureAwait(false);
                    _log(LogLevel.Ok, LocalizedMessage.Create("log.m3u_created", ("path", relDisp)));
                }
                catch (OperationCanceledException)
                {
                    // A cancellation stops the playlists as it stops the transfers, without an error
                    CleanupPartial();
                    throw;
                }
                catch (Exception ex)
                {
                    CleanupPartial();
                    _log(LogLevel.Error, LocalizedMessage.Create("log.m3u_error", ("path", relDisp), ("error", ex.Message)));
                }
            }
            else
            {
                _log(LogLevel.Planned, LocalizedMessage.Create("log.m3u_created", ("path", relDisp)));
            }
        }
    }
}
