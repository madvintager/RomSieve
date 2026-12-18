using System.Globalization;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// Step of the pipeline that compares the files of the No-Intro DATs with the RetroAchievements data of the cache
/// (<see cref="FilterConfig.UseRetroAchievements"/>), after the identification and before the selection of the releases.
/// Each file identified with a DAT the data covers receives what RetroAchievements says of it
/// (<see cref="ParsedRomName.RetroAchievements"/>, copied on the files attached to it), which the filter and the 1G1R
/// criterion read; a release kept by the filters that RetroAchievements does not recognize is excluded at once with
/// <see cref="FilterConfig.RetroAchievementsOnly"/>, as the recalculation of a game would. A DAT is covered when it is of
/// the No-Intro convention (no TOSEC DAT is, R3), when its platform has a RetroAchievements system whose hash RomSieve
/// computes (<see cref="RetroAchievementsSystem.IsSupported"/>), and when that system is in the cache; a file is only
/// searched in the systems of the platform of its DAT (R1). The hash of a file is the MD5 of its DAT when it is that of
/// RetroAchievements, otherwise the MD5 computed from the file (<see cref="RetroAchievementsHash"/>), kept in the header
/// cache. Without files (the catalog alone), a hash that would need the file only recognizes a game whose DAT MD5 is
/// known to RetroAchievements: the others stay unknown, never "not recognized".
/// </summary>
public sealed class RetroAchievementsMatcher
{
    /// <summary>Age of the data beyond which the log warns that it should be updated (decision 13).</summary>
    public static readonly TimeSpan OldDataAge = TimeSpan.FromDays(30);

    private readonly SortConfig _config;
    private readonly RetroAchievementsData _data;
    private readonly IFrontendPlatformService _platforms;
    private readonly IChecksumService _checksums;
    private readonly IHeaderCache? _headerCache;
    private readonly IFilterEvaluator _filters;
    private readonly Action<LogLevel, LocalizedMessage> _log;
    private readonly TimeProvider _clock;

    // The systems whose data was compared with the files, for the date of the data (LogDataDate)
    private readonly HashSet<int> _usedSystems = [];

    /// <param name="headerCache">Where the hashes computed from the files are kept; <c>null</c> to compute them every time.</param>
    public RetroAchievementsMatcher(
        SortConfig config,
        RetroAchievementsData data,
        IFrontendPlatformService platforms,
        IChecksumService checksums,
        IHeaderCache? headerCache,
        IFilterEvaluator filters,
        Action<LogLevel, LocalizedMessage> log,
        TimeProvider clock)
    {
        _config = config;
        _data = data;
        _platforms = platforms;
        _checksums = checksums;
        _headerCache = headerCache;
        _filters = filters;
        _log = log;
        _clock = clock;
    }

    /// <summary>Whether the step runs: with the option, and never for MAME sets or software lists.</summary>
    public static bool Applies(SortConfig config, bool sortsMameSets) => config.Filters.UseRetroAchievements && !sortsMameSets;

    /// <summary>
    /// Compares the identified files of a run with the data, reading the files whose hash is not that of their DAT.
    /// <paramref name="singleDatName"/> is the name of the single DAT of the run, for the files the run did not name.
    /// </summary>
    public Task MatchAsync(IReadOnlyList<ProcessItem> items, string? singleDatName, CancellationToken cancellationToken) =>
        RunAsync(items, singleDatName, readsFiles: true, cancellationToken);

    /// <summary>Compares the games of the catalog alone, which has no file to read (<see cref="MatchAsync"/>).</summary>
    public void MatchCatalog(IReadOnlyList<ProcessItem> items, string? singleDatName) =>
        // Without files nothing is read: the task completes at once
        RunAsync(items, singleDatName, readsFiles: false, CancellationToken.None).GetAwaiter().GetResult();

    private async Task RunAsync(IReadOnlyList<ProcessItem> items, string? singleDatName, bool readsFiles, CancellationToken cancellationToken)
    {
        foreach (var (datName, datItems) in GroupByDat(items, singleDatName))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var candidates = datItems.Where(IsCandidate).ToList();
            var system = _platforms.FindRetroAchievements(datName);
            if (candidates.Count == 0 || system is not { IsSupported: true })
            {
                _log(LogLevel.Info, LocalizedMessage.Create("log.retroachievements_dat_not_covered", ("dat", datName)));
                continue;
            }

            if (!system.Ids.Any(_data.Systems.ContainsKey))
            {
                _log(LogLevel.Warn, LocalizedMessage.Create("log.retroachievements_dat_not_downloaded", ("dat", datName)));
                continue;
            }

            _usedSystems.UnionWith(system.Ids.Where(_data.Systems.ContainsKey));
            var (recognized, notRecognized, unknown) = (0, 0, 0);
            foreach (var item in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var recognition = await RecognizeAsync(item, system, readsFiles, cancellationToken).ConfigureAwait(false);
                Apply(item, recognition);
                if (recognition is null)
                {
                    unknown++;
                }
                else if (recognition.IsRecognized)
                {
                    recognized++;
                }
                else
                {
                    notRecognized++;
                }
            }

            _log(LogLevel.Info, LocalizedMessage.Create(
                "log.retroachievements_dat",
                ("dat", datName),
                ("recognized", LocalizedMessage.Count("retroachievements.recognized_files", recognized)),
                ("not_recognized", LocalizedMessage.Count("retroachievements.not_recognized_files", notRecognized))));
            if (unknown > 0)
            {
                _log(LogLevel.Warn, LocalizedMessage.Create(
                    "log.retroachievements_dat_unknown",
                    ("dat", datName),
                    ("files", LocalizedMessage.Count("retroachievements.unknown_files", unknown))));
            }
        }
    }

    /// <summary>
    /// Logs the date of the oldest data compared with the files so far, with a warning when it is older than
    /// <see cref="OldDataAge"/>; nothing when no data was compared. Called once the files of every DAT were compared.
    /// </summary>
    public void LogDataDate()
    {
        if (_usedSystems.Count == 0)
        {
            return;
        }

        var oldest = _usedSystems.Min(id => _data.Systems[id].DownloadedAt);
        var age = _clock.GetUtcNow() - oldest;
        var date = oldest.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (age > OldDataAge)
        {
            _log(LogLevel.Warn, LocalizedMessage.Create("log.retroachievements_data_old", ("date", date), ("days", (int)age.TotalDays)));
        }
        else
        {
            _log(LogLevel.Info, LocalizedMessage.Create("log.retroachievements_data_date", ("date", date)));
        }
    }

    // The files of each DAT, in the order of their first file; the files without a DAT are left out (unknown)
    private static List<(string DatName, List<ProcessItem> Items)> GroupByDat(IReadOnlyList<ProcessItem> items, string? singleDatName)
    {
        var groups = new List<(string, List<ProcessItem>)>();
        var byName = new Dictionary<string, List<ProcessItem>>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            if ((item.DatName ?? (item.DatGameName is null ? null : singleDatName)) is not { } name)
            {
                continue;
            }

            if (!byName.TryGetValue(name, out var group))
            {
                group = [];
                byName[name] = group;
                groups.Add((name, group));
            }

            group.Add(item);
        }

        return groups;
    }

    /// <summary>
    /// Whether RetroAchievements may say something of a file: identified by its content with a game of a No-Intro DAT
    /// (never a TOSEC or Redump name, a file the DAT does not know, a CHD named after a game, nor a patched version).
    /// </summary>
    private static bool IsCandidate(ProcessItem item) =>
        !item.IsPatchedVersion
        && item.IdentificationFailure == IdentificationFailure.None
        && !item.IsIdentifiedByName
        && item.Chd is null
        && item.DatGameName is not null
        && item.Parsed.Convention == NamingConvention.NoIntro
        && item.Status is not (FileStatus.Unmatched or FileStatus.Error);

    // The recognition of a file and of the files attached to it; a release kept so far that is not recognized is excluded
    // at once with the filter, as its recalculation would
    private void Apply(ProcessItem item, RetroAchievementsRecognition? recognition)
    {
        foreach (var file in item.RelatedItems.Prepend(item))
        {
            file.Parsed = file.Parsed with { RetroAchievements = recognition };
        }

        if (item.Status == FileStatus.Valid && _filters.EvaluateFilter(item.Parsed, _config.Filters) is (false, var reason))
        {
            item.Status = FileStatus.Excluded;
            item.StatusReason = reason;
        }
    }

    /// <summary>What RetroAchievements says of a file; <c>null</c> when it cannot be known (unreadable file, no file to read).</summary>
    private async Task<RetroAchievementsRecognition?> RecognizeAsync(
        ProcessItem item,
        RetroAchievementsSystem system,
        bool readsFiles,
        CancellationToken cancellationToken)
    {
        var datMd5 = string.IsNullOrEmpty(item.Md5) ? null : item.Md5.ToLowerInvariant();
        string? hash;
        if (!RetroAchievementsHash.NeedsFileStart(system))
        {
            // The header, if any, is told by the size: the MD5 of the DAT is the hash when the identified data starts
            // where the hash does
            var header = RetroAchievementsHash.HeaderSize(system, [], item.FileSize);
            hash = header == item.CopierHeaderSize && datMd5 is not null ? datMd5
                : readsFiles ? await HashFileAsync(item, system, cancellationToken).ConfigureAwait(false)
                : null;
        }
        else if (readsFiles)
        {
            hash = await HashFileAsync(item, system, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            // Without the file, its header or byte order is not known: only a DAT MD5 RetroAchievements knows tells
            return datMd5 is not null && _data.FindWithSystem(system.Ids, datMd5) is var (game, id) ? new RetroAchievementsRecognition(game, id) : null;
        }

        if (hash is null)
        {
            return null;
        }

        return _data.FindWithSystem(system.Ids, hash) is var (found, foundId)
            ? new RetroAchievementsRecognition(found, foundId)
            : RetroAchievementsRecognition.NotRecognized(system.Ids[0]);
    }

    // The hash of a file of the disk or of a member of an archive, through the header cache; null when it cannot be read
    private async Task<string?> HashFileAsync(ProcessItem item, RetroAchievementsSystem system, CancellationToken cancellationToken)
    {
        var path = item.ArchivePath ?? item.SourcePath;
        var member = item.ArchivePath is null ? null : item.ArchiveMember;
        var form = string.Create(CultureInfo.InvariantCulture, $"{system.Method.ToString().ToLowerInvariant()}:{system.Ids[0]}");
        try
        {
            return _headerCache is null
                ? await ComputeAsync(item, system, path, member, cancellationToken).ConfigureAwait(false)
                : await _headerCache.GetRetroAchievementsMd5Async(path, member, form, () => ComputeAsync(item, system, path, member, cancellationToken))
                    .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException
                                   or SharpCompress.Common.SharpCompressException)
        {
            _log(LogLevel.Warn, LocalizedMessage.Create(
                "log.retroachievements_unreadable",
                ("name", item.DisplayName),
                ("error", LocalizedMessage.Verbatim(ex.Message))));
            return null;
        }
    }

    private async Task<string?> ComputeAsync(ProcessItem item, RetroAchievementsSystem system, string path, string? member, CancellationToken cancellationToken)
    {
        await using Stream stream = member is null
            ? new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true)
            : _checksums.OpenArchiveMember(path, member);
        var start = await RetroAchievementsHash.ReadStartAsync(stream, cancellationToken).ConfigureAwait(false);
        var (header, order) = RetroAchievementsHash.FormOf(system, start, item.FileSize);

        // The identified data is the one RetroAchievements hashes: the MD5 of the DAT tells it without reading further
        if (header == item.CopierHeaderSize && order is (N64ByteOrder.Unknown or N64ByteOrder.BigEndian) && !string.IsNullOrEmpty(item.Md5))
        {
            return item.Md5.ToLowerInvariant();
        }

        return await RetroAchievementsHash.ComputeMd5Async(stream, start, header, order, cancellationToken).ConfigureAwait(false);
    }
}
