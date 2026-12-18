using System.Globalization;
using System.IO;
using System.IO.Hashing;
using System.Text.RegularExpressions;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// Step of the pipeline that matches the patches of the patch folder (<see cref="SortConfig.PatchDir"/>) with the files
/// of the source identified in the DAT, and adds a patched version for each (<see cref="ProcessItem.Patch"/>). It runs
/// after the release selection, so that a patched version stays outside the 1G1R, the multi-disk sets and the filters,
/// and before the selection of a partial sort, which it follows like any file of its game. The rules:
/// <list type="bullet">
/// <item>The choice of the user comes first (<see cref="PatchLink"/>, known by the content of the patch): a patch set
/// aside gives no patched version (<see cref="Ignored"/>), and the ROM chosen for a patch that does not designate its
/// own comes before its name and its readme. A patch that designates its ROM (<see cref="PatchHeader.DesignatesItsRom"/>:
/// UPS, BPS) keeps it, unless it designates several by their content.</item>
/// <item>The origin of a patch that designates its ROM is the file of the CRC32 and the size of the source it records;
/// that of a patch that does not (IPS, IPS32), the ROM the user chose, then the file of a CRC32 its name gives (on the
/// file name only) or, when its name gives none, the text that comes with it, its readme (<see cref="NotesOf"/>,
/// <see cref="NoteCrcs"/>). A text that gives the CRC32 of a file with and without its copier header leaves the patch
/// out: such a patch does not tell which form it expects. A ROM smaller than the source the patch needs
/// (<see cref="PatchHeader.FitsSource"/>) is never its origin, nor proposed.</item>
/// <item>The origin of a patch that records a part of its source (<see cref="PatchHeader.DesignatesItsRomByContent"/>, a
/// PPF) is the only ROM that holds it at the same place. When several do, the one the user chose, then the one its name or
/// its readme gives; otherwise they are proposed. A ROM without that part is never its origin, even chosen by the user:
/// the writing would refuse it.</item>
/// <item>Only a file identified in the DAT is an origin, whatever its status after the 1G1R (a translation often aims
/// at the Japanese release the 1G1R leaves out); never a CHD, a MAME set or a file of a game in several files.</item>
/// <item>The CRC32 of a file is looked for with and without its copier header: as identified first, then in its other
/// form, computed only when a patch is left without origin. The patch applies to the form it expects.</item>
/// <item>Several files of the same CRC32: the one the sort writes, then the first by path. Several patches of a file:
/// a patched version each.</item>
/// <item>The patched version is named after its origin, with a label of its patch in brackets
/// (<see cref="PatchedName"/>). It goes into the folder of the origin, just before it in the list (a move leaves the
/// source after the patched version is written).</item>
/// <item>A patch of a format RomSieve does not apply (APS, RUP…, <see cref="PatchService.UnsupportedFormatOf"/>) is
/// only reported, or set aside by the user: it is read for its key alone, in a stream.</item>
/// </list>
/// A patch that gives no patched version is reported (<see cref="Unapplied"/>, a line of the log each).
/// </summary>
public sealed partial class PatchMatcher
{
    private readonly SortConfig _config;
    private readonly IPatchService _patchService;
    private readonly IChecksumService _checksumService;
    private readonly ICrcCacheService _crcCache;
    private readonly IReadOnlyDictionary<PatchKey, PatchLink> _links;
    private readonly IReleaseScoringService _scoring;
    private readonly DatCatalog? _catalog;
    private readonly Action<LogLevel, LocalizedMessage> _log;
    private readonly List<UnappliedPatch> _unapplied = [];
    private readonly List<IgnoredPatch> _ignored = [];

    // The key and the header of each patch read, for the patches refused after their reading
    private readonly Dictionary<PatchFile, PatchKey> _keys = [];
    private readonly Dictionary<PatchFile, PatchHeader> _headers = [];

    /// <param name="links">
    /// The choices of the user (<see cref="IPatchLinkService"/>), read once for the run: a patch set aside gives no
    /// patched version, and the ROM chosen for a patch that does not designate its own comes before its name and its
    /// readme.
    /// </param>
    /// <param name="catalog">
    /// The DAT of the run (a lot, with its DATs), only to name the ROM a patch left without origin was made for, when the
    /// DAT knows its CRC32 (<see cref="MissingOriginReason"/>); <see langword="null"/> names none.
    /// </param>
    public PatchMatcher(
        SortConfig config,
        IPatchService patchService,
        IChecksumService checksumService,
        ICrcCacheService crcCache,
        IReadOnlyDictionary<PatchKey, PatchLink> links,
        IReleaseScoringService scoring,
        DatCatalog? catalog,
        Action<LogLevel, LocalizedMessage> log)
    {
        _config = config;
        _patchService = patchService;
        _checksumService = checksumService;
        _crcCache = crcCache;
        _links = links;
        _scoring = scoring;
        _catalog = catalog;
        _log = log;
    }

    /// <summary>The patches that gave no patched version, in the order of their paths.</summary>
    public IReadOnlyList<UnappliedPatch> Unapplied => _unapplied;

    /// <summary>The patches the user set aside, in the order of their paths.</summary>
    public IReadOnlyList<IgnoredPatch> Ignored => _ignored;

    /// <summary>
    /// A form of the data of a file the patch may expect: the bytes from an offset, their size and CRC32; or, for a NES
    /// file, the whole file under an old iNES 1.0 header (<see cref="OldInesHeader"/>).
    /// </summary>
    private sealed record Candidate(ProcessItem Item, long Offset, long Size, uint Crc32, bool IsMultiFile, bool OldInesHeader = false);

    /// <summary>
    /// A patch read, with the CRC32 its origin must have: the one it records when it designates its ROM, otherwise those of
    /// the choice of the user, of its name or of its texts, where they come from and, for those of its texts, the text of
    /// each.
    /// </summary>
    private sealed record ReadPatch(
        PatchFile File,
        PatchKey Key,
        PatchHeader Header,
        IReadOnlyList<uint> SourceCrcs,
        PatchCrcSource CrcSource,
        IReadOnlyDictionary<uint, PatchFile>? NoteOf = null)
    {
        /// <summary>For <see cref="PatchCrcSource.Link"/>: the name of the ROM the user chose, to say it is missing.</summary>
        public string? LinkedOriginName { get; init; }

        /// <summary>
        /// For a patch that designates its ROM by its content: the CRC32 of the ROMs of the source that hold it
        /// (<see cref="DesignateByContentAsync"/>).
        /// </summary>
        public IReadOnlyList<uint>? ContentCrcs { get; init; }

        /// <summary>The names of the texts that gave the CRC32, for a reason.</summary>
        public string NoteNames => NoteOf is null ? string.Empty : string.Join(", ", NoteOf.Values.Distinct().Select(n => n.DisplayName));
    }

    /// <summary>
    /// Reads the patches of <paramref name="folder"/>, matches them with the identified files of
    /// <paramref name="items"/>, and inserts each patched version just before its origin. Returns the number of patched
    /// versions.
    /// </summary>
    public async Task<int> MatchAsync(
        List<ProcessItem> items,
        PatchFolderContent folder,
        CancellationToken cancellationToken = default,
        IProgress<SortProgress>? progress = null)
    {
        progress?.Report(new SortProgress(0, 0, 0, 0, 0.0, LocalizedMessage.Create("progress.reading_patches")));
        var patches = folder.Patches;

        // A patch of a format RomSieve does not apply gives no version: the labels and the readmes of the others ignore it
        var applicable = patches.Where(p => PatchService.HasPatchExtension(p.DisplayName)).ToList();
        CountPatchesByFolder(applicable);
        IndexNotes(folder with { Patches = applicable });
        var read = new List<ReadPatch>();
        foreach (var patch in patches)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (await ReadAsync(patch, cancellationToken).ConfigureAwait(false) is { } readPatch)
            {
                read.Add(readPatch);
            }
        }

        var candidates = CollectCandidates(items);
        var index = candidates.ToLookup(c => c.Crc32).ToDictionary(g => g.Key, g => g.ToList());
        var matched = new List<(ReadPatch Patch, Candidate Origin)>();
        var left = new List<ReadPatch>();
        foreach (var patch in read)
        {
            var designated = await DesignateByContentAsync(patch, candidates, cancellationToken).ConfigureAwait(false);
            var (origin, noOrigin) = Match(designated, index, final: false);
            if (origin is not null)
            {
                matched.Add((designated, origin));
            }
            else if (noOrigin)
            {
                left.Add(patch);
            }
        }

        if (_config.Filters.DetectCopierHeaders)
        {
            await RefuseNotesOfBothFormsAsync(matched, cancellationToken).ConfigureAwait(false);
        }

        // The other form of each file (with or without its copier header) is only read for the patches left over
        IReadOnlyList<Candidate> otherForms = [];
        if (left.Count > 0 && _config.Filters.DetectCopierHeaders)
        {
            otherForms = await ReadOtherFormsAsync(candidates, left, cancellationToken).ConfigureAwait(false);
            foreach (var other in otherForms)
            {
                if (!index.TryGetValue(other.Crc32, out var list))
                {
                    list = [];
                    index[other.Crc32] = list;
                }

                list.Add(other);
            }
        }

        foreach (var patch in left)
        {
            var designated = await DesignateByContentAsync(patch, [.. candidates, .. otherForms], cancellationToken).ConfigureAwait(false);
            if (Match(designated, index, final: true).Origin is { } origin)
            {
                matched.Add((designated, origin));
            }
        }

        // Each patched version just before its origin, in the order of the patches
        var byOrigin = new Dictionary<ProcessItem, List<ProcessItem>>(ReferenceEqualityComparer.Instance);
        foreach (var (patch, origin) in matched.OrderBy(m => m.Patch.File.SourcePath, StringComparer.Ordinal)
                     .ThenBy(m => m.Patch.File.ArchiveMember, StringComparer.Ordinal))
        {
            var patched = await CreatePatchedVersionAsync(patch, origin, cancellationToken).ConfigureAwait(false);
            origin.Item.PatchedVersions.Add(patched);
            if (!byOrigin.TryGetValue(origin.Item, out var list))
            {
                list = [];
                byOrigin[origin.Item] = list;
            }

            list.Add(patched);
        }

        if (byOrigin.Count > 0)
        {
            var ordered = new List<ProcessItem>(items.Count + matched.Count);
            foreach (var item in items)
            {
                if (byOrigin.TryGetValue(item, out var patchedVersions))
                {
                    ordered.AddRange(patchedVersions);
                }

                ordered.Add(item);
            }

            items.Clear();
            items.AddRange(ordered);
        }

        SuggestOriginsByName(candidates);
        if (_config.Filters.DetectCopierHeaders)
        {
            await ProposeWholeNesFilesAsync(cancellationToken).ConfigureAwait(false);
        }
        _unapplied.Sort((a, b) =>
        {
            var byPath = string.CompareOrdinal(a.File.SourcePath, b.File.SourcePath);
            return byPath != 0 ? byPath : string.CompareOrdinal(a.File.ArchiveMember, b.File.ArchiveMember);
        });
        foreach (var unapplied in _unapplied)
        {
            _log(LogLevel.Warn, LocalizedMessage.Create("log.patch_not_applied", ("name", unapplied.File.DisplayName), ("reason", unapplied.Reason)));
        }

        var patchedCount = LocalizedMessage.Count("patches.count_patched", matched.Count);
        var unappliedCount = LocalizedMessage.Count("patches.count_unapplied", _unapplied.Count);
        _log(LogLevel.Info, _ignored.Count == 0
            ? LocalizedMessage.Create("log.patches_summary", ("patched", patchedCount), ("unapplied", unappliedCount))
            : LocalizedMessage.Create(
                "log.patches_summary_ignored",
                ("patched", patchedCount),
                ("unapplied", unappliedCount),
                ("ignored", LocalizedMessage.Count("patches.count_ignored", _ignored.Count))));
        return matched.Count;
    }

    /// <summary>
    /// The option to write the patched versions only (<see cref="SortConfig.PatchOnly"/>): a file the release selection
    /// kept, and that a patched version replaces, is left out (<see cref="ProcessItem.IsReplacedByPatch"/>). A patched
    /// version replaces its origin and, with the 1G1R (<paramref name="oneGameOneRom"/>), the release kept for its game
    /// (same canonical game key, <see cref="IGameKeyService.SerializeCanonicalGameKey"/>): a patch made for a release the
    /// 1G1R left out still replaces the one it kept. Without the 1G1R, every release kept is a choice of the user, and only
    /// the origin is replaced. A file the selection already left out keeps its reason. Called after every selection, the
    /// recalculation of a game too, with the original files (the patched versions are reached by
    /// <see cref="ProcessItem.PatchedVersions"/>).
    /// </summary>
    public static void ApplyPatchOnly(IEnumerable<ProcessItem> items, bool patchOnly, bool oneGameOneRom, IGameKeyService gameKeys)
    {
        var originals = items.Where(it => it.Patch is null).ToList();
        foreach (var item in originals)
        {
            item.IsReplacedByPatch = false;
        }

        if (!patchOnly)
        {
            return;
        }

        // Each file kept and the patched versions that replace it: those of its own, then those of its game
        var replacedBy = new Dictionary<ProcessItem, List<ProcessItem>>(ReferenceEqualityComparer.Instance);
        foreach (var origin in originals.Where(o => o.PatchedVersions.Count > 0))
        {
            replacedBy[origin] = [.. origin.PatchedVersions];
        }

        if (oneGameOneRom)
        {
            foreach (var game in originals.Where(it => it.Parsed.IsConform).GroupBy(it => gameKeys.SerializeCanonicalGameKey(it.Parsed)))
            {
                var patched = game.SelectMany(it => it.PatchedVersions).ToList();
                if (patched.Count == 0)
                {
                    continue;
                }

                foreach (var item in game)
                {
                    var list = replacedBy.TryGetValue(item, out var existing) ? existing : replacedBy[item] = [];
                    list.AddRange(patched.Where(p => !list.Contains(p)));
                }
            }
        }

        foreach (var (item, patched) in replacedBy)
        {
            if (item.Status != FileStatus.Valid)
            {
                continue;
            }

            item.Status = FileStatus.Excluded;
            item.ReleaseStatus = FileStatus.Excluded;
            item.StatusReason = LocalizedMessage.Create(
                "reason.replaced_by_patch",
                ("patches", string.Join(", ", patched.Select(p => p.DisplayName))));
            item.IsReplacedByPatch = true;
        }
    }

    // =========================================================================
    // Reading the patches
    // =========================================================================

    private async Task<ReadPatch?> ReadAsync(PatchFile patch, CancellationToken cancellationToken)
    {
        if (!PatchService.HasPatchExtension(patch.DisplayName))
        {
            await ReadUnsupportedAsync(patch, cancellationToken).ConfigureAwait(false);
            return null;
        }

        // One pass: the header (an xdelta in a stream, whatever its size; any other format in memory), then the rest of
        // the patch for its key, so that even a patch refused may be set aside
        PatchKey key;
        byte[] start;
        PatchHeader? header = null;
        PatchException? refusal = null;
        try
        {
            await using Stream stream = patch.ArchiveMember is { } member
                ? _checksumService.OpenArchiveMember(patch.SourcePath, member)
                : new FileStream(patch.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            await using var keyed = new KeyingStream(stream, PatchService.UnsupportedSignatureLength);
            try
            {
                header = await _patchService.ReadHeaderAsync(keyed, cancellationToken).ConfigureAwait(false);
            }
            catch (PatchException ex)
            {
                refusal = ex;
            }

            await keyed.DrainAsync(cancellationToken).ConfigureAwait(false);
            key = keyed.Key;
            start = keyed.Start.ToArray();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Refuse(patch, LocalizedMessage.Create("reason.patch_unreadable", ("error", LocalizedMessage.Verbatim(ex.Message))));
            return null;
        }

        _keys[patch] = key;
        var link = _links.GetValueOrDefault(key);

        var format = _patchService.DetectFormat(patch.DisplayName, start.AsSpan(0, Math.Min(start.Length, PatchService.SignatureLength)));

        // Set aside by the user: nothing more is said of it, even of a patch that cannot be applied
        if (link?.Kind == PatchLinkKind.Ignored)
        {
            _ignored.Add(new IgnoredPatch(patch, key, format)
            {
                CanBeGivenARom = format is not null && CanBeGivenARom(header),
                Description = header?.Description
            });
            _log(LogLevel.Info, LocalizedMessage.Create("log.patch_ignored", ("name", patch.DisplayName)));
            return null;
        }

        if (format is null)
        {
            // The signature of a format RomSieve does not apply, under the extension of one it applies, is named
            var unsupported = PatchService.UnsupportedFormatOf(string.Empty, start);
            Refuse(patch, unsupported is not null
                ? LocalizedMessage.Create("reason.patch_unsupported_format", ("format", unsupported))
                : LocalizedMessage.Create("reason.patch_unreadable", ("error", LocalizedMessage.Create("patch.error_signature"))));
            return null;
        }

        if (header is null)
        {
            Refuse(patch, LocalizedMessage.Create("reason.patch_unreadable", ("error", refusal?.Reason ?? LocalizedMessage.Create("patch.error_truncated"))));
            return null;
        }

        // Only a patch that can be applied says its format: a ROM may be chosen for one that does not designate its own
        _headers[patch] = header;

        // Made from a descriptor (its source a .cue): the patch holds the whole image, and no ROM is its origin
        if (IsMadeFromDescriptor(header))
        {
            Refuse(patch, LocalizedMessage.Create("reason.patch_descriptor_source", ("name", header.SourceName!)));
            return null;
        }

        if (header.SourceCrc32 is { } recordedCrc)
        {
            // It checks its own ROM: a ROM chosen for it is never written, but a file may say otherwise
            if (link is not null)
            {
                _log(LogLevel.Warn, LocalizedMessage.Create("log.patch_link_recorded", ("name", patch.DisplayName)));
            }

            return new ReadPatch(patch, key, header, [recordedCrc], PatchCrcSource.Recorded);
        }

        // A patch that does not designate its ROM: the ROM the user chose, then the CRC32 its name gives
        if (link is { OriginCrc32: { } linkedCrc })
        {
            return new ReadPatch(patch, key, header, [linkedCrc], PatchCrcSource.Link) { LinkedOriginName = link.OriginName };
        }

        var crcs = CrcTokens(BaseName(patch.DisplayName)).Select(t => t.Crc).Distinct().ToList();
        if (crcs.Count > 0)
        {
            return new ReadPatch(patch, key, header, crcs, PatchCrcSource.FileName);
        }

        // A name without CRC32: the texts that come with the patch may give it
        var fromNotes = await ReadNoteCrcsAsync(patch, cancellationToken).ConfigureAwait(false);
        if (fromNotes.Count > 0)
        {
            return new ReadPatch(
                patch,
                key,
                header,
                [.. fromNotes.Select(f => f.Crc)],
                PatchCrcSource.Notes,
                fromNotes.ToDictionary(f => f.Crc, f => f.Note));
        }

        // Nothing says which ROM, but the patch holds a part of it: looked for once the files of the source are known
        if (header.DesignatesItsRomByContent)
        {
            return new ReadPatch(patch, key, header, [], PatchCrcSource.Content);
        }

        Refuse(patch, LocalizedMessage.Create("reason.patch_no_crc"));
        return null;
    }

    /// <summary>
    /// A patch of a format RomSieve does not apply (<see cref="PatchService.UnsupportedFormatOf"/>): read in a stream for
    /// its key alone, whatever its size (an xdelta of a disc may weigh hundreds of megabytes), so that the user may set it
    /// aside; otherwise reported with its format.
    /// </summary>
    private async Task ReadUnsupportedAsync(PatchFile patch, CancellationToken cancellationToken)
    {
        PatchKey key;
        var start = new byte[PatchService.UnsupportedSignatureLength];
        int startLength;
        try
        {
            await using Stream stream = patch.ArchiveMember is { } member
                ? _checksumService.OpenArchiveMember(patch.SourcePath, member)
                : new FileStream(patch.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            (key, startLength) = await PatchKey.OfAsync(stream, start, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Refuse(patch, LocalizedMessage.Create("reason.patch_unreadable", ("error", LocalizedMessage.Verbatim(ex.Message))));
            return;
        }

        _keys[patch] = key;
        if (_links.GetValueOrDefault(key)?.Kind == PatchLinkKind.Ignored)
        {
            _ignored.Add(new IgnoredPatch(patch, key, null));
            _log(LogLevel.Info, LocalizedMessage.Create("log.patch_ignored", ("name", patch.DisplayName)));
            return;
        }

        var format = PatchService.UnsupportedFormatOf(patch.DisplayName, start.AsSpan(0, startLength)) ?? Path.GetExtension(patch.DisplayName);
        Refuse(patch, LocalizedMessage.Create("reason.patch_unsupported_format", ("format", format)));
    }

    /// <summary>
    /// Whether a ROM may be chosen for a patch of this header: one that does not designate its own, unless it was made
    /// from a descriptor.
    /// </summary>
    private static bool CanBeGivenARom(PatchHeader? header) => header is { DesignatesItsRom: false } && !IsMadeFromDescriptor(header);

    /// <summary>Whether the file the patch was made from, as it names it, is an optical descriptor (<c>.cue</c>, <c>.gdi</c>).</summary>
    private static bool IsMadeFromDescriptor(PatchHeader header) =>
        header.SourceName is { } name && OpticalCompanionService.IsDescriptorFile(name);

    private void Refuse(PatchFile patch, LocalizedMessage reason, IReadOnlyList<PatchOriginSuggestion>? suggestions = null)
    {
        var header = _headers.GetValueOrDefault(patch);
        _unapplied.Add(new UnappliedPatch(patch, reason)
        {
            Suggestions = suggestions ?? [],
            Key = _keys.TryGetValue(patch, out var key) ? key : null,
            Format = header?.Format,
            Description = header?.Description,

            // Several ROMs hold the content the patch designates: the user chooses among them
            CanBeGivenARom = CanBeGivenARom(header) || (header is { DesignatesItsRomByContent: true } && suggestions is { Count: > 0 })
        });
    }

    /// <summary>
    /// The CRC32 in the name of a patch that records none: 8 hexadecimal digits, after an
    /// optional <c>0x</c>, neither preceded nor followed by a letter or a digit (<c>[47e70e08]</c>, <c>(0x47E70E08)</c>,
    /// <c>_47e70e08_</c>). The folders of the path are not read.
    /// </summary>
    [GeneratedRegex(@"(?<![a-z0-9])(?:0x)?([a-f0-9]{8})(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CrcTokenRegex();

    private static IEnumerable<(uint Crc, Match Match)> CrcTokens(string baseName) =>
        CrcTokenRegex().Matches(baseName)
            .Select(m => (uint.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture), m));

    /// <summary>The name of a patch without its folders nor its extension.</summary>
    private static string BaseName(string patchName) => Path.GetFileNameWithoutExtension(Path.GetFileName(patchName));

    /// <summary>
    /// Whether the name of a patch gives a CRC32, as a patch that does not designate its ROM is matched by
    /// (<see cref="CrcTokenRegex"/>).
    /// </summary>
    public static bool NameGivesCrc(string patchName) => CrcTokens(BaseName(patchName)).Any();

    /// <summary>
    /// A CRC32 of a name as <see cref="CrcTokenRegex"/> reads it, with the word <c>CRC</c> or <c>CRC32</c> that may come
    /// before it (<c>(CRC32: 47e70e08)</c>), to take it out of the name.
    /// </summary>
    [GeneratedRegex(@"(?<![a-z0-9])(?:crc(?:32)?\s*[:=#]?\s*)?(?:0x)?[a-f0-9]{8}(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CrcWithWordRegex();

    /// <summary>Separators left at the end of a name once its CRC32 is removed.</summary>
    private static readonly char[] NameEndTrim = [' ', '-', '_', '.', ',', '+', '~', ';', ':'];

    /// <summary>
    /// A name of a patch (without folders nor extension) without the CRC32 it gives: each of them removed with the word
    /// <c>CRC</c> before it, then the brackets left empty, the doubled spaces and the separators left at its end
    /// (<c>Game (T-Fr) [47e70e08]</c> becomes <c>Game (T-Fr)</c>). A name that gives none is returned as it is; an empty
    /// string when nothing but a CRC32 made it.
    /// </summary>
    public static string BaseNameWithoutCrc(string baseName)
    {
        if (!CrcTokens(baseName).Any())
        {
            return baseName;
        }

        var text = CollapseSpaces(EmptyPairRegex().Replace(CrcWithWordRegex().Replace(baseName, " "), " "));
        text = text.Trim().TrimEnd(NameEndTrim);
        return text.Any(char.IsLetterOrDigit) ? text : string.Empty;
    }

    // =========================================================================
    // The texts that come with a patch
    // =========================================================================

    /// <summary>The texts of the patch folder by place (<see cref="PlaceOf"/>).</summary>
    private readonly Dictionary<string, List<PatchFile>> _notesByPlace = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The patches of each place (<see cref="PlaceOf"/>), every member of an archive counted.</summary>
    private readonly Dictionary<string, int> _patchesByPlace = new(StringComparer.OrdinalIgnoreCase);

    private void IndexNotes(PatchFolderContent folder)
    {
        _notesByPlace.Clear();
        _patchesByPlace.Clear();
        foreach (var patch in folder.Patches)
        {
            var place = PlaceOf(patch);
            _patchesByPlace[place] = _patchesByPlace.GetValueOrDefault(place) + 1;
        }

        foreach (var note in folder.Notes)
        {
            var place = PlaceOf(note);
            if (!_notesByPlace.TryGetValue(place, out var list))
            {
                list = [];
                _notesByPlace[place] = list;
            }

            list.Add(note);
        }
    }

    /// <summary>
    /// Where a patch or a text lies, for the texts of a patch: its folder on the disk, or its archive and its folder in
    /// that archive. A text on the disk never comes with a patch in an archive, nor the reverse.
    /// </summary>
    private static string PlaceOf(PatchFile file)
    {
        if (file.ArchiveMember is not { } member)
        {
            return "disk\0" + (Path.GetDirectoryName(file.SourcePath) ?? string.Empty);
        }

        var segments = member.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        return "archive\0" + file.SourcePath + "\0" + string.Join('/', segments.Take(segments.Length - 1));
    }

    /// <summary>
    /// The texts that come with a patch: in its place (<see cref="PlaceOf"/>), those of its name without extension
    /// (<c>Game (T-Fr).txt</c> for <c>Game (T-Fr).ips</c>, case ignored); without any, every text of a place that holds
    /// no other patch; otherwise none, as a text among several patches cannot tell which one it describes.
    /// </summary>
    private IReadOnlyList<PatchFile> NotesOf(PatchFile patch)
    {
        var place = PlaceOf(patch);
        if (!_notesByPlace.TryGetValue(place, out var notes))
        {
            return [];
        }

        var baseName = BaseName(patch.DisplayName);
        var own = notes.Where(n => string.Equals(BaseName(n.DisplayName), baseName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (own.Count > 0)
        {
            return own;
        }

        return _patchesByPlace.GetValueOrDefault(place) == 1 ? notes : [];
    }

    /// <summary>
    /// The texts read for each patch that does not designate its ROM and whose name gives no CRC32
    /// (<see cref="ReadNoteCrcsAsync"/>), in their order.
    /// </summary>
    private readonly Dictionary<PatchFile, List<(PatchFile Note, string Text)>> _noteTexts = [];

    /// <summary>The CRC32 the texts of a patch give, each with the first text that gives it, in the order of the texts.</summary>
    private async Task<List<(uint Crc, PatchFile Note)>> ReadNoteCrcsAsync(PatchFile patch, CancellationToken cancellationToken)
    {
        var found = new List<(uint Crc, PatchFile Note)>();
        foreach (var note in NotesOf(patch))
        {
            string? text;
            try
            {
                text = await ReadNoteAsync(note, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                // A text that cannot be read gives nothing: the patch is not refused for it
                continue;
            }

            // Kept for the ROMs it names, should no CRC32 designate one (SuggestFromNotes)
            if (text is not null)
            {
                if (!_noteTexts.TryGetValue(patch, out var texts))
                {
                    texts = [];
                    _noteTexts[patch] = texts;
                }

                texts.Add((note, text));
            }

            foreach (var crc in NoteCrcs(text ?? string.Empty))
            {
                if (!found.Exists(f => f.Crc == crc))
                {
                    found.Add((crc, note));
                }
            }
        }

        return found;
    }

    /// <summary>
    /// A text read whole, or <see langword="null"/> beyond <see cref="PatchService.MaxNoteSize"/> (the size an archive
    /// gives may be false). Latin-1 unless it starts with a byte order mark: only the ASCII of the CRC32 matters.
    /// </summary>
    private async Task<string?> ReadNoteAsync(PatchFile note, CancellationToken cancellationToken)
    {
        await using Stream stream = note.ArchiveMember is { } member
            ? _checksumService.OpenArchiveMember(note.SourcePath, member)
            : new FileStream(note.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
        var buffer = new byte[PatchService.MaxNoteSize + 1];
        var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken).ConfigureAwait(false);
        if (length > PatchService.MaxNoteSize)
        {
            return null;
        }

        using var reader = new StreamReader(new MemoryStream(buffer, 0, length), System.Text.Encoding.Latin1, detectEncodingFromByteOrderMarks: true);
        return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// The CRC32 a text gives: on each line where the word <c>CRC</c> appears (case ignored), the tokens of 8 hexadecimal
    /// digits after it, as <see cref="CrcTokenRegex"/> reads them (<c>File/ROM CRC32: 65D0A825</c>,
    /// <c>CRC32 (no header) : 0x65d0a825</c>); and under a line of the word that gives none and ends with a colon
    /// (<c>CRC32 de l'ISO :</c>), the tokens of the lines that follow it, after at most <see cref="MaxBlankLinesUnderCrcHeading"/>
    /// empty ones, up to the first line that gives none (<c>Version US : B01D3440</c>), at most
    /// <see cref="MaxLinesUnderCrcHeading"/>. A date or a SHA-1 elsewhere is never taken for a CRC32. A CRC32 of no file of
    /// the source, like that of the patched result, is ignored when matching.
    /// </summary>
    internal static IEnumerable<uint> NoteCrcs(string text)
    {
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r');
            var at = line.IndexOf("CRC", StringComparison.OrdinalIgnoreCase);
            if (at < 0)
            {
                continue;
            }

            var onLine = CrcTokens(line[(at + 3)..]).Select(t => t.Crc).ToList();
            foreach (var crc in onLine)
            {
                yield return crc;
            }

            if (onLine.Count > 0 || !line.TrimEnd().EndsWith(':'))
            {
                continue;
            }

            // A heading: the CRC32 are on the lines under it, one line each
            var next = i + 1;
            while (next < lines.Length && next - i <= MaxBlankLinesUnderCrcHeading && string.IsNullOrWhiteSpace(lines[next]))
            {
                next++;
            }

            var end = Math.Min(lines.Length, next + MaxLinesUnderCrcHeading);
            for (; next < end; next++)
            {
                var tokens = CrcTokens(lines[next]).Select(t => t.Crc).ToList();
                if (tokens.Count == 0)
                {
                    break;
                }

                foreach (var crc in tokens)
                {
                    yield return crc;
                }
            }

            i = next - 1;
        }
    }

    /// <summary>Empty lines allowed between a heading of CRC32 and its first line (<see cref="NoteCrcs"/>).</summary>
    private const int MaxBlankLinesUnderCrcHeading = 2;

    /// <summary>Lines read under a heading of CRC32 (<see cref="NoteCrcs"/>).</summary>
    private const int MaxLinesUnderCrcHeading = 16;

    /// <summary>A file extension at the end of a word: a dot, then 2 to 4 letters or digits.</summary>
    [GeneratedRegex(@"\.[a-z0-9]{2,4}(?![a-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ExtensionRegex();

    /// <summary>The line of the former block of romhacking.net that names the entry of the DAT: <c>Database match: Game (Japan)</c>.</summary>
    [GeneratedRegex(@"database\s+match\s*:\s*(.+)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex DatabaseMatchRegex();

    /// <summary>
    /// The names of ROMs (or games) a text cites, that <paramref name="isKnown"/> accepts, in the order of the text and
    /// once each: a name followed by its extension, wherever it is (<c>use the "Super Mario Bros. 2 (USA).nes" ROM</c>,
    /// <c>Mega Man 2 (USA).nes - NOINTRO</c>), the longest first, as a file name or, without its extension, as the name of
    /// a game (a readme cites <c>.nes</c> where a DAT of the data without header has <c>.unh</c>); and the name after
    /// <c>Database match:</c>. A name starts at the start of a line or after a space, a quote, a colon or an opening
    /// bracket.
    /// </summary>
    internal static List<string> CitedNames(string text, Func<string, bool> isKnown)
    {
        var found = new List<string>();
        void Add(string name)
        {
            if (!found.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                found.Add(name);
            }
        }

        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (DatabaseMatchRegex().Match(line) is { Success: true } database && database.Groups[1].Value.Trim() is { Length: > 0 } matched && isKnown(matched))
            {
                Add(matched);
            }

            // A file name, or the name of its game when the DAT gives another extension (.nes cited, .unh in the DAT)
            foreach (Match extension in ExtensionRegex().Matches(line))
            {
                var end = extension.Index + extension.Length;
                for (var start = 0; start < extension.Index; start++)
                {
                    if (!StartsAName(line, start))
                    {
                        continue;
                    }

                    if (isKnown(line[start..end]))
                    {
                        Add(line[start..end]);
                        break;
                    }

                    if (isKnown(line[start..extension.Index]))
                    {
                        Add(line[start..extension.Index]);
                        break;
                    }
                }
            }
        }

        return found;
    }

    private static bool StartsAName(string line, int at) =>
        !char.IsWhiteSpace(line[at])
        && (at == 0 || char.IsWhiteSpace(line[at - 1]) || line[at - 1] is '"' or '\'' or '`' or ':' or '(' or '[' or '«' or '“');

    // =========================================================================
    // Matching
    // =========================================================================

    /// <summary>
    /// The forms of the files the patches may apply to, as identified: every file identified in the DAT, whatever its
    /// status, but the CHDs and the MAME sets; the files of a game in several files are kept, to say why their patches
    /// are not applied.
    /// </summary>
    private static List<Candidate> CollectCandidates(IEnumerable<ProcessItem> items)
    {
        var candidates = new List<Candidate>();
        foreach (var item in items)
        {
            if (!IsPatchOrigin(item))
            {
                continue;
            }

            var isMultiFile = item.RelatedItems.Count > 0 || item.IsMultiMedia;
            AddIdentifiedForm(candidates, item, isMultiFile);
            foreach (var related in item.RelatedItems.Where(IsPatchOrigin))
            {
                AddIdentifiedForm(candidates, related, isMultiFile: true);
            }
        }

        return candidates;
    }

    /// <summary>
    /// Whether a file may be the origin of a patch: identified in the DAT, whatever its status but <c>Unmatched</c> and
    /// <c>Error</c>, and neither a patched version, a CHD, a whole archive (a MAME set) nor a CHD matched by its name.
    /// </summary>
    public static bool IsPatchOrigin(ProcessItem item) =>
        item.Patch is null
        && !string.IsNullOrEmpty(item.DatGameName)
        && item.Status is not (FileStatus.Unmatched or FileStatus.Error)
        && item.Chd is null
        && !item.IsWholeArchive
        && !item.IsIdentifiedByName;

    private static void AddIdentifiedForm(List<Candidate> candidates, ProcessItem item, bool isMultiFile)
    {
        if (uint.TryParse(item.Crc32, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var crc))
        {
            candidates.Add(new Candidate(item, item.CopierHeaderSize, item.FileSize - item.CopierHeaderSize, crc, isMultiFile));
        }
    }

    /// <summary>
    /// The content of each form at the place a patch records it (<see cref="ReadContentAsync"/>), read once for all the
    /// patches: two places at most, that of the raw images and that of the GI ones.
    /// </summary>
    private readonly Dictionary<(ProcessItem Item, long FormOffset, long Offset), string?> _contents = [];

    /// <summary>
    /// For a patch that records a part of its source, the CRC32 of the candidates that hold it at the same place, whatever
    /// the size the patch expects, so that a file of another size is told. A single one is its origin, whatever its name
    /// and its readme say; among several, theirs if they give one. The choice of the user stays, checked by
    /// <see cref="Match"/>. Any other patch is returned as it is.
    /// </summary>
    private async Task<ReadPatch> DesignateByContentAsync(ReadPatch patch, IReadOnlyList<Candidate> candidates, CancellationToken cancellationToken)
    {
        if (!patch.Header.DesignatesItsRomByContent || patch.Header.ValidationBlock is not { } block)
        {
            return patch;
        }

        var expected = ContentKey(block.Data.Span);
        var holding = new List<uint>();
        foreach (var candidate in candidates)
        {
            if (candidate.Size >= block.Offset + block.Data.Length
                && !holding.Contains(candidate.Crc32)
                && await ReadContentAsync(candidate, block, cancellationToken).ConfigureAwait(false) == expected)
            {
                holding.Add(candidate.Crc32);
            }
        }

        if (patch.CrcSource == PatchCrcSource.Link)
        {
            return patch with { ContentCrcs = holding };
        }

        var given = patch.SourceCrcs.Where(holding.Contains).ToList();
        return holding.Count > 1 && given.Count > 0
            ? patch with { SourceCrcs = given, ContentCrcs = holding }
            : patch with { SourceCrcs = holding, ContentCrcs = holding, CrcSource = PatchCrcSource.Content, NoteOf = null };
    }

    /// <summary>
    /// What identifies the bytes of a form at the place of <paramref name="block"/>: only those are read, after the bytes
    /// before them for a member of an archive, in a stream. <see langword="null"/> for a file that cannot be read again,
    /// which is then no origin of the patch.
    /// </summary>
    private async Task<string?> ReadContentAsync(Candidate candidate, PatchValidationBlock block, CancellationToken cancellationToken)
    {
        var place = (candidate.Item, candidate.Offset, block.Offset);
        if (_contents.TryGetValue(place, out var known))
        {
            return known;
        }

        cancellationToken.ThrowIfCancellationRequested();
        string? content = null;
        try
        {
            var item = candidate.Item;
            var inArchive = !string.IsNullOrEmpty(item.ArchivePath) && !string.IsNullOrEmpty(item.ArchiveMember);
            await using Stream stream = inArchive
                ? _checksumService.OpenArchiveMember(item.ArchivePath!, item.ArchiveMember!)
                : new FileStream(item.SourcePath, FileMode.Open, FileAccess.Read, FileShare.Read, 4096, useAsync: true);
            var buffer = new byte[block.Data.Length];
            var position = candidate.Offset + block.Offset;
            if (inArchive)
            {
                // A compressed member is read from its start: what comes before is passed
                var skipped = new byte[4096];
                for (var left = position; left > 0;)
                {
                    var wanted = (int)Math.Min(left, skipped.Length);
                    await stream.ReadExactlyAsync(skipped.AsMemory(0, wanted), cancellationToken).ConfigureAwait(false);
                    left -= wanted;
                }
            }
            else
            {
                stream.Seek(position, SeekOrigin.Begin);
            }

            await stream.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
            content = ContentKey(buffer);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            // Changed, removed or locked since it was identified
        }

        _contents[place] = content;
        return content;
    }

    private static string ContentKey(ReadOnlySpan<byte> content) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(content));

    /// <summary>
    /// The ROMs that hold the content a patch records, to propose: those its names designate first
    /// (<see cref="SuggestOrigins"/>), then the one the sort writes, then the first by path. Never a file of a game in
    /// several files.
    /// </summary>
    private List<PatchOriginSuggestion> SuggestByContent(ReadPatch patch, Dictionary<uint, List<Candidate>> index)
    {
        var holding = (patch.ContentCrcs ?? [])
            .Select(crc => index.GetValueOrDefault(crc)?.Where(c => patch.Header.FitsSource(c.Size)).ToList())
            .Where(list => list is { Count: > 0 })
            .Select(list => ChooseOrigin(list!))
            .Where(c => !c.IsMultiFile)
            .DistinctBy(c => c.Item, ReferenceEqualityComparer.Instance)
            .ToList();
        var named = SuggestOrigins(patch.File, Named(holding)).Select(s => s.Origin).ToList();
        return [.. holding
            .OrderBy(c => named.IndexOf(c.Item) is >= 0 and var rank ? rank : int.MaxValue)
            .ThenByDescending(c => SelectionFilter.IsReleaseWritten(c.Item))
            .ThenBy(c => c.Item.SourcePath, StringComparer.Ordinal)
            .ThenBy(c => c.Item.ArchiveMember, StringComparer.Ordinal)
            .Take(MaxSuggestions)
            .Select(c => new PatchOriginSuggestion(c.Item, c.Crc32, c.Offset) { Reason = LocalizedMessage.Create("patches.why_content") })];
    }

    /// <summary>
    /// The origin of a patch among the candidates of its CRC32. A patch refused (ambiguous, its origin in a game of
    /// several files) is reported at once; a patch without origin (<c>NoOrigin</c>) only when <paramref name="final"/>,
    /// otherwise it is left for a second try with the other forms of the files.
    /// </summary>
    private (Candidate? Origin, bool NoOrigin) Match(ReadPatch patch, Dictionary<uint, List<Candidate>> index, bool final)
    {
        var sizeMismatch = false;
        var byCrc = new List<(uint Crc, Candidate Best)>();
        foreach (var crc in patch.SourceCrcs)
        {
            if (!index.TryGetValue(crc, out var list))
            {
                continue;
            }

            var fitting = list.Where(c => patch.Header.FitsSource(c.Size)).ToList();
            if (fitting.Count == 0)
            {
                sizeMismatch = true;
                continue;
            }

            byCrc.Add((crc, ChooseOrigin(fitting)));
        }

        if (byCrc.Count == 0)
        {
            if (final)
            {
                var crcs = string.Join(", ", patch.SourceCrcs.Select(FormatCrc));
                Refuse(patch.File, sizeMismatch && patch.Header.SourceSize is { } expected
                    ? LocalizedMessage.Create("reason.patch_source_size_mismatch", ("crc", crcs), ("size", expected))
                    : sizeMismatch && patch.Header.MinSourceSize is { } minimum
                    ? LocalizedMessage.Create("reason.patch_source_too_small", ("crc", crcs), ("size", minimum))
                    : patch.CrcSource == PatchCrcSource.Link
                        ? LocalizedMessage.Create(
                            "reason.patch_link_origin_missing",
                            ("origin", string.IsNullOrEmpty(patch.LinkedOriginName) ? crcs : patch.LinkedOriginName))
                        : patch.CrcSource == PatchCrcSource.Content
                        ? LocalizedMessage.Create("reason.patch_content_not_found", ("offset", patch.Header.ValidationBlock!.Offset))
                        : MissingOriginReason(patch, crcs),
                    SuggestByContent(patch, index));
            }

            return (null, true);
        }

        // The ROM the user chose does not hold what the patch records of its own: the writing would refuse it
        if (patch.CrcSource == PatchCrcSource.Link && patch.ContentCrcs is { } holding && !holding.Contains(byCrc[0].Crc))
        {
            Refuse(
                patch.File,
                LocalizedMessage.Create("reason.patch_content_differs", ("origin", byCrc[0].Best.Item.DisplayName)),
                SuggestByContent(patch, index));
            return (null, false);
        }

        // Several ROMs hold what the patch records of its own (two revisions of a disc): only the user can tell
        if (patch.CrcSource == PatchCrcSource.Content && byCrc.Select(b => b.Best.Item).Distinct(ReferenceEqualityComparer.Instance).Count() > 1)
        {
            Refuse(
                patch.File,
                byCrc.TrueForAll(b => b.Best.IsMultiFile)
                    ? LocalizedMessage.Create("reason.patch_multi_file", ("origin", string.Join(", ", byCrc.Select(b => b.Best.Item.DisplayName))))
                    : LocalizedMessage.Create("reason.patch_content_ambiguous"),
                SuggestByContent(patch, index));
            return (null, false);
        }

        // A patch whose name or texts give the CRC32 of two different files cannot tell which one it patches
        if (byCrc.Select(b => b.Best.Item).Distinct(ReferenceEqualityComparer.Instance).Count() > 1)
        {
            var crcs = string.Join(", ", byCrc.Select(b => FormatCrc(b.Crc)));
            var suggestions = byCrc
                .Where(b => !b.Best.IsMultiFile)
                .DistinctBy(b => b.Best.Item, ReferenceEqualityComparer.Instance)
                .Take(MaxSuggestions)
                .Select(b => new PatchOriginSuggestion(b.Best.Item, b.Best.Crc32, b.Best.Offset)
                {
                    Reason = patch.CrcSource == PatchCrcSource.Notes && patch.NoteOf?.GetValueOrDefault(b.Crc) is { } note
                        ? LocalizedMessage.Create("patches.why_designated_note", ("note", note.DisplayName))
                        : LocalizedMessage.Create("patches.why_designated_name")
                })
                .ToList();
            Refuse(
                patch.File,
                patch.CrcSource == PatchCrcSource.Notes
                    ? LocalizedMessage.Create("reason.patch_ambiguous_note", ("note", patch.NoteNames), ("crc", crcs))
                    : LocalizedMessage.Create("reason.patch_ambiguous", ("crc", crcs)),
                suggestions);
            return (null, false);
        }

        // Nor one whose texts give a file with and without its copier header (the name of a patch is the choice of the user)
        if (patch.CrcSource == PatchCrcSource.Notes && byCrc.Select(b => b.Best.Offset).Distinct().Count() > 1)
        {
            RefuseBothForms(patch, byCrc.Select(b => b.Best));
            return (null, false);
        }

        var origin = byCrc[0].Best;
        if (origin.IsMultiFile)
        {
            Refuse(patch.File, LocalizedMessage.Create("reason.patch_multi_file", ("origin", origin.Item.DisplayName)));
            return (null, false);
        }

        return (origin, false);
    }

    /// <summary>
    /// Why a patch has no origin in the source, after the DAT: the ROM of the DAT it was made for is missing from the
    /// source (named, with its DAT in a lot), or no ROM of the DAT has its CRC32. The DAT may describe its ROMs in another
    /// form than the one the patch was made for (with or without a copier header, or another one): for a DAT of a system
    /// with a copier header, the reason says so rather than that the patch is for another dump.
    /// </summary>
    private LocalizedMessage MissingOriginReason(ReadPatch patch, string crcs)
    {
        var origins = DatOrigins(patch);
        var fromNotes = patch.CrcSource == PatchCrcSource.Notes;
        if (origins.Count > 0)
        {
            var origin = string.Join(", ", origins);
            return fromNotes
                ? LocalizedMessage.Create("reason.patch_origin_missing_note", ("note", patch.NoteNames), ("origin", origin))
                : LocalizedMessage.Create("reason.patch_origin_missing", ("origin", origin));
        }

        var why = LocalizedMessage.Create(DatHasCopierHeaderPlatform() ? "patches.not_in_dat_why_header" : "patches.not_in_dat_why");
        return fromNotes
            ? LocalizedMessage.Create("reason.patch_not_in_dat_note", ("note", patch.NoteNames), ("crc", crcs), ("why", why))
            : LocalizedMessage.Create("reason.patch_not_in_dat", ("crc", crcs), ("why", why));
    }

    /// <summary>
    /// The ROMs of the DAT a patch may have been made for: those of one of its CRC32, and of the size it records (UPS,
    /// BPS). In a lot, the DATs that know the CRC32 are found by the index of the lot, read only then, and each ROM is
    /// followed by the name of its DAT.
    /// </summary>
    private List<string> DatOrigins(ReadPatch patch)
    {
        var origins = new List<string>();
        if (_catalog is null)
        {
            return origins;
        }

        foreach (var crc in patch.SourceCrcs)
        {
            var hex = FormatCrc(crc);
            if (_catalog.Dats is { } dats)
            {
                foreach (var index in _catalog.DatsWithCrc(hex))
                {
                    var dat = dats[index];
                    origins.AddRange(RomsOf(dat.Catalog, hex, patch.Header.SourceSize).Select(rom => $"{rom} ({dat.Name})"));
                }
            }
            else
            {
                origins.AddRange(RomsOf(_catalog, hex, patch.Header.SourceSize));
            }
        }

        return [.. origins.Distinct(StringComparer.Ordinal)];
    }

    private static IEnumerable<string> RomsOf(DatCatalog catalog, string crc, long? size) =>
        catalog.ByCrc.TryGetValue(crc, out var entries)
            ? entries.Where(e => size is not { } expected || e.Size == expected).Select(e => e.Name)
            : [];

    private bool? _datHasCopierHeaderPlatform;

    /// <summary>
    /// Whether the DAT is one of a system with a copier header (<see cref="PatchOriginForms.IsCopierHeaderPlatformRom"/>).
    /// In a lot, only the DATs already read count: those that recognised a file of the source. A DAT read on demand is
    /// not read for this alone.
    /// </summary>
    private bool DatHasCopierHeaderPlatform() =>
        _datHasCopierHeaderPlatform ??= _catalog is not null
            && (_catalog.Dats is { } dats ? dats.Where(d => d.IsLoaded).Select(d => d.Catalog) : [_catalog])
                .Any(catalog => catalog.Entries.Any(e => PatchOriginForms.IsCopierHeaderPlatformRom(e.Name)));

    /// <summary>Among the files of the same CRC32: a file of a single file, the one the sort writes, then the first by path.</summary>
    private static Candidate ChooseOrigin(List<Candidate> candidates) =>
        candidates
            .OrderBy(c => c.IsMultiFile)
            .ThenByDescending(c => SelectionFilter.IsReleaseWritten(c.Item))
            .ThenBy(c => c.Item.SourcePath, StringComparer.Ordinal)
            .ThenBy(c => c.Item.ArchiveMember, StringComparer.Ordinal)
            .ThenBy(c => c.Offset)
            .First();

    /// <summary>
    /// Refuses a patch whose texts give two forms of the same file, and proposes both: the larger one holds the copier
    /// header.
    /// </summary>
    private void RefuseBothForms(ReadPatch patch, IEnumerable<Candidate> forms)
    {
        var distinct = forms.DistinctBy(f => (f.Offset, f.OldInesHeader)).OrderBy(f => f.Offset).ThenBy(f => f.OldInesHeader).ToList();
        var largest = distinct.Max(f => f.Size);
        Refuse(
            patch.File,
            LocalizedMessage.Create(
                "reason.patch_header_form_ambiguous",
                ("note", patch.NoteNames),
                ("origin", distinct[0].Item.DisplayName)),
            [.. distinct.Select(f => new PatchOriginSuggestion(f.Item, f.Crc32, f.Offset, WithCopierHeader: f.Size == largest)
            {
                IsOldInesHeader = f.OldInesHeader,
                Reason = LocalizedMessage.Create("patches.why_both_forms", ("note", patch.NoteNames))
            })]);
    }

    /// <summary>
    /// The patches matched by the CRC32 of their texts whose other CRC32 is that of the other form of their origin (with or
    /// without its copier header): the block of a readme often gives both, and such a patch does not tell which one it expects.
    /// They are refused, and taken out of <paramref name="matched"/>. Only the other form of these origins is read.
    /// </summary>
    private async Task RefuseNotesOfBothFormsAsync(List<(ReadPatch Patch, Candidate Origin)> matched, CancellationToken cancellationToken)
    {
        for (var i = matched.Count - 1; i >= 0; i--)
        {
            var (patch, origin) = matched[i];
            if (patch.CrcSource != PatchCrcSource.Notes || patch.SourceCrcs.All(crc => crc == origin.Crc32))
            {
                continue;
            }

            cancellationToken.ThrowIfCancellationRequested();
            var other = await OtherFormAsync(origin, _ => true, cancellationToken).ConfigureAwait(false);

            // The whole NES file of a former readme often has an old iNES 1.0 header: that form counts as the other one
            var forms = new List<Candidate?> { other, await OldInesFormAsync(origin, other, cancellationToken).ConfigureAwait(false) };
            if (forms.OfType<Candidate>().FirstOrDefault(f => patch.SourceCrcs.Contains(f.Crc32)) is { } given)
            {
                RefuseBothForms(patch, [origin, given]);
                matched.RemoveAt(i);
            }
        }
    }

    /// <summary>
    /// The other form of the data of the files the patches left over may expect: the whole file of a file identified
    /// without its copier header; the data after the copier header of a file identified whole. Read only for a size one of
    /// these patches can fit (<see cref="PatchHeader.FitsSource"/>: any size for an IPS).
    /// </summary>
    private async Task<List<Candidate>> ReadOtherFormsAsync(List<Candidate> candidates, List<ReadPatch> left, CancellationToken cancellationToken)
    {
        bool MayFit(long size) => left.Exists(p => p.Header.FitsSource(size));

        var others = new List<Candidate>();
        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // The whole NES file under an old iNES 1.0 header (that of the checksums of older patches and readmes) has
            // the size of the file: the data of a file identified whole are then read for their CRC32 whatever their size
            var oldMayFit = MayFit(candidate.Item.FileSize);
            var other = await OtherFormAsync(candidate, size => MayFit(size) || oldMayFit, cancellationToken).ConfigureAwait(false);
            if (other is not null && MayFit(other.Size))
            {
                others.Add(other);
            }

            if (oldMayFit && await OldInesFormAsync(candidate, other, cancellationToken).ConfigureAwait(false) is { } old)
            {
                others.Add(old);
            }
        }

        return others;
    }

    /// <summary>
    /// The form under an old iNES 1.0 header of the file of an identified form (<see cref="PatchOriginForms.OldInesFormAsync"/>),
    /// its data read again (<paramref name="other"/>) for a file identified whole; <see langword="null"/> without one.
    /// </summary>
    private async Task<Candidate?> OldInesFormAsync(Candidate candidate, Candidate? other, CancellationToken cancellationToken) =>
        await PatchOriginForms.OldInesFormAsync(
            candidate.Item,
            other is null ? null : (other.Offset, other.Size, other.Crc32),
            _checksumService,
            cancellationToken).ConfigureAwait(false) is { } old
            ? candidate with { Offset = 0, Size = old.Size, Crc32 = old.Crc32, OldInesHeader = true }
            : null;

    /// <summary>
    /// The other form of the data of a file (<see cref="ReadOtherFormsAsync"/>), when <paramref name="mayFit"/> accepts its
    /// size; <see langword="null"/> without one, or for a file that cannot be read again.
    /// </summary>
    private async Task<Candidate?> OtherFormAsync(Candidate candidate, Func<long, bool> mayFit, CancellationToken cancellationToken) =>
        await PatchOriginForms.OtherFormAsync(candidate.Item, mayFit, _checksumService, _crcCache, cancellationToken).ConfigureAwait(false) is { } other
            ? candidate with { Offset = other.Offset, Size = other.Size, Crc32 = other.Crc32 }
            : null;

    // =========================================================================
    // The patched version
    // =========================================================================

    private async Task<ProcessItem> CreatePatchedVersionAsync(ReadPatch patch, Candidate origin, CancellationToken cancellationToken)
    {
        var item = origin.Item;

        // The iNES or Lynx header the patch skips is written back in front of its result
        var restoredSize = PatchOriginForms.RestoredHeaderSize(origin.Offset);
        var headerCrc = restoredSize > 0
            ? await PatchOriginForms.ReadRestoredHeaderCrcAsync(item, restoredSize, _checksumService, cancellationToken).ConfigureAwait(false)
            : null;
        var version = new PatchedVersion(patch.File, patch.Header, item, origin.Offset, origin.Size, origin.Crc32)
        {
            CrcSource = patch.CrcSource,
            Note = patch.NoteOf?.GetValueOrDefault(origin.Crc32),
            Key = patch.Key,
            RestoredHeaderSize = restoredSize,
            RestoredHeaderCrc32 = headerCrc,
            UsesOldInesHeader = origin.OldInesHeader
        };
        var originName = OriginName(item);
        var patchedName = PatchedName(patch.File, originName, origin.Crc32, FolderLabel(patch.File), item.Parsed.Convention);

        // A header kept in front of data of another size may no longer describe them (the PRG and CHR sizes of iNES)
        if (restoredSize > 0 && version.PatchedDataSize != origin.Size)
        {
            _log(LogLevel.Warn, LocalizedMessage.Create(
                "log.patched_header_size_changed",
                ("name", patchedName),
                ("before", origin.Size),
                ("after", version.PatchedDataSize)));
        }

        return new ProcessItem
        {
            SourcePath = patch.File.SourcePath,
            ArchivePath = patch.File.ArchiveMember is null ? null : patch.File.SourcePath,
            ArchiveMember = patch.File.ArchiveMember,
            FileSize = version.TargetSize,
            Parsed = item.Parsed,
            Status = FileStatus.Valid,
            ReleaseStatus = FileStatus.Valid,
            StatusReason = LocalizedMessage.Create(
                "reason.patched_from",
                ("origin", originName),
                ("patch", patch.File.DisplayName),
                ("format", patch.Header.Format.ToDisplayName())),
            TargetFilename = patchedName,
            DatName = item.DatName,
            IsMultidisk = false,
            Crc32 = WrittenCrc(version) is { } writtenCrc ? FormatCrc(writtenCrc) : string.Empty,
            Patch = version
        };
    }

    /// <summary>
    /// The CRC32 of the file a patched version is written to, known before it is for a UPS or a BPS (the CRC32 of its
    /// result, combined with that of the header written back in front of it); <see langword="null"/> for an IPS, or a
    /// header that could not be read.
    /// </summary>
    private static uint? WrittenCrc(PatchedVersion version) =>
        version.Header.TargetCrc32 is not { } dataCrc ? null
        : version.RestoredHeaderSize == 0 ? dataCrc
        : version.RestoredHeaderCrc32 is { } headerCrc ? Crc32Math.Combine(headerCrc, dataCrc, version.PatchedDataSize)
        : null;

    /// <summary>The name a file is written under (its name in the DAT), with the folders it may hold.</summary>
    private static string OriginName(ProcessItem item) =>
        !string.IsNullOrEmpty(item.TargetFilename) ? item.TargetFilename : item.DisplayName;

    /// <summary>Label of a patched version that no name of its patch gives one.</summary>
    internal const string DefaultPatchLabel = "patched";

    /// <summary>
    /// Names that tell nothing of a patch once its origin is removed: a label made of one of them gives way to a later
    /// source, and is kept only when none gives a better one.
    /// </summary>
    private static readonly HashSet<string> GenericLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        "patch", "patched", "hack", "fix", "translation", "rom", "game", "english", "eng", "update"
    };

    /// <summary>A version alone, as a label: <c>1.0</c>, <c>v2</c>, <c>v1.2.3</c>.</summary>
    [GeneratedRegex(@"^v?\d+(?:\.\d+)*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex VersionOnlyRegex();

    /// <summary>Brackets, parentheses or braces left empty once a CRC32 is removed.</summary>
    [GeneratedRegex(@"\(\s*\)|\[\s*\]|\{\s*\}", RegexOptions.CultureInvariant)]
    private static partial Regex EmptyPairRegex();

    /// <summary>Characters trimmed from both ends of a label: spaces and the separators that joined it to the title.</summary>
    private static readonly char[] LabelTrim = [' ', '-', '_', '.', ',', '+', '~', ';', ':'];

    /// <summary>Patches of each folder of the patch folder: a file, or an archive whatever its members.</summary>
    private readonly Dictionary<string, int> _patchesByFolder = new(StringComparer.OrdinalIgnoreCase);

    private void CountPatchesByFolder(IReadOnlyList<PatchFile> patches)
    {
        _patchesByFolder.Clear();
        foreach (var path in patches.Select(p => p.SourcePath).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var folder = Path.GetDirectoryName(path) ?? string.Empty;
            _patchesByFolder[folder] = _patchesByFolder.GetValueOrDefault(folder) + 1;
        }
    }

    /// <summary>
    /// The folder of a patch as a label: the name of its folder in the patch folder, only when that folder holds no other
    /// patch (a folder of several patches sorts them, by system or by kind, and tells nothing of each one).
    /// <see langword="null"/> for a patch at the root of the patch folder.
    /// </summary>
    private string? FolderLabel(PatchFile patch)
    {
        var folder = Path.GetDirectoryName(patch.SourcePath);
        if (string.IsNullOrEmpty(folder) || string.IsNullOrEmpty(_config.PatchDir) || _patchesByFolder.GetValueOrDefault(folder) != 1)
        {
            return null;
        }

        var relative = Path.GetRelativePath(Path.GetFullPath(_config.PatchDir), Path.GetFullPath(folder));
        return relative == "." || relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)
            ? null
            : Path.GetFileName(relative.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
    }

    /// <summary>
    /// Name of a patched version: the name of its origin, then a label of its patch in brackets, then the extension of
    /// the origin (<c>Game (Japan) [T-En].sfc</c>), in the folder the name of the origin may hold. The label comes from
    /// the first of these names: the patch, its folder in its archive, its archive, its folder in the patch folder
    /// (<paramref name="folderLabel"/>). From each, the CRC32 of the origin is removed, then the name of the origin or
    /// its title the name starts with, then the brackets and parentheses. A generic label (<see cref="GenericLabels"/>,
    /// a version alone) gives way to the next name, and is kept when none gives a better one; without any label,
    /// <see cref="DefaultPatchLabel"/>. The name never is that of its origin. TOSEC writes its flags without a space
    /// before them (<c>Game (1990)(Ocean)[h Hack].adf</c>), the other conventions with one.
    /// </summary>
    internal static string PatchedName(PatchFile patch, string originName, uint originCrc, string? folderLabel, NamingConvention convention)
    {
        var originFile = Path.GetFileName(originName);
        var originBase = Path.GetFileNameWithoutExtension(originFile);
        var originTitle = TitleOf(originBase);
        string? chosen = null;
        foreach (var (source, _) in LabelSources(patch, folderLabel))
        {
            var label = Label(source, originBase, originTitle, originCrc);
            if (label.Length == 0)
            {
                continue;
            }

            if (!IsGeneric(label))
            {
                chosen = label;
                break;
            }

            // A generic label is kept only when no later name gives a better one
            chosen ??= label;
        }

        return WithLabel(originName, chosen ?? DefaultPatchLabel, convention);
    }

    /// <summary>Label of the patched version an example of the interface shows (<see cref="ExamplePatchedName"/>).</summary>
    public const string ExamplePatchLabel = "T-En";

    /// <summary>
    /// Name of the patched version of <paramref name="originName"/> made by a translation patch: the rule of
    /// <see cref="PatchedName"/>, with the label <see cref="ExamplePatchLabel"/>. For the preview of the interface,
    /// which shows where such a version would be written.
    /// </summary>
    public static string ExamplePatchedName(string originName, NamingConvention convention)
    {
        ArgumentException.ThrowIfNullOrEmpty(originName);
        return WithLabel(originName, ExamplePatchLabel, convention);
    }

    /// <summary>
    /// The name of an origin with a label in brackets before its extension, in the folder the name may hold. TOSEC
    /// writes its flags without a space before them, the other conventions with one.
    /// </summary>
    private static string WithLabel(string originName, string label, NamingConvention convention)
    {
        var originFile = Path.GetFileName(originName);
        var separator = convention == NamingConvention.Tosec ? string.Empty : " ";
        return $"{originName[..^originFile.Length]}{Path.GetFileNameWithoutExtension(originFile)}{separator}[{label}]{Path.GetExtension(originFile)}";
    }

    /// <summary>Where a name of a patch comes from, to say why a ROM is proposed (<c>patches.why_source_*</c>).</summary>
    private enum LabelSource
    {
        Patch,
        Archive,
        Folder,
        Description
    }

    /// <summary>The names a label is looked for in, in order, with where each comes from.</summary>
    private static IEnumerable<(string Name, LabelSource Source)> LabelSources(PatchFile patch, string? folderLabel)
    {
        yield return (BaseName(patch.DisplayName), LabelSource.Patch);
        if (patch.ArchiveMember is { } member)
        {
            var segments = member.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
            if (segments.Length > 1)
            {
                yield return (segments[^2], LabelSource.Archive);
            }

            yield return (Path.GetFileNameWithoutExtension(patch.SourcePath), LabelSource.Archive);
        }

        if (!string.IsNullOrEmpty(folderLabel))
        {
            yield return (folderLabel, LabelSource.Folder);
        }
    }

    /// <summary>The title of a name: what comes before its first parenthesis or bracket.</summary>
    private static string TitleOf(string name)
    {
        var end = name.IndexOfAny(['(', '[']);
        return (end < 0 ? name : name[..end]).Trim();
    }

    /// <summary>The label a name gives, or an empty string (see <see cref="PatchedName"/>).</summary>
    private static string Label(string name, string originBase, string originTitle, uint originCrc)
    {
        var text = CrcTokenRegex().Replace(name, m =>
            uint.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture) == originCrc ? " " : m.Value);
        text = CollapseSpaces(EmptyPairRegex().Replace(text, " "));
        text = WithoutPrefix(text, originBase) ?? WithoutPrefix(text, originTitle) ?? text;
        text = Tidy(text.Replace('(', ' ').Replace(')', ' ').Replace('[', ' ').Replace(']', ' ').Replace('{', ' ').Replace('}', ' '));
        return text.Any(char.IsLetterOrDigit) ? text : string.Empty;
    }

    /// <summary>
    /// What follows <paramref name="prefix"/> at the start of <paramref name="text"/>, case and underscores ignored, when
    /// it ends there a word; otherwise <see langword="null"/>.
    /// </summary>
    private static string? WithoutPrefix(string text, string prefix)
    {
        if (prefix.Length == 0
            || !text.Replace('_', ' ').StartsWith(prefix.Replace('_', ' '), StringComparison.OrdinalIgnoreCase)
            || (text.Length > prefix.Length && char.IsLetterOrDigit(text[prefix.Length])))
        {
            return null;
        }

        return text[prefix.Length..];
    }

    private static string CollapseSpaces(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Tidy(string text) => CollapseSpaces(text).Trim(LabelTrim);

    private static bool IsGeneric(string label) => GenericLabels.Contains(label) || VersionOnlyRegex().IsMatch(label);

    // =========================================================================
    // Origins proposed for a patch that does not designate its ROM
    // =========================================================================

    /// <summary>Most origins proposed for a patch left without one (<see cref="UnappliedPatch.Suggestions"/>).</summary>
    public const int MaxSuggestions = 5;

    /// <summary>
    /// Proposes origins to each patch left out for want of a CRC32 (<c>reason.patch_no_crc</c>), never applied: first the
    /// file of the name the patch records for its source (<see cref="PatchHeader.SourceName"/>), then the ROMs its readme
    /// names, then those of its names, then the few files of about the size of its source (<see cref="SuggestFromSize"/>),
    /// never a ROM smaller than the source it needs (<see cref="PatchHeader.FitsSource"/>).
    /// The names compared are those <see cref="PatchedName"/> takes its label from, in the same order (<see cref="LabelSources"/>),
    /// then what the patch says of itself (<see cref="PatchHeader.Description"/>), a generic one skipped; the first that gives a file wins. A file fits when the name starts with its name, or with
    /// its title, as <see cref="Label"/> removes them (<see cref="WithoutPrefix"/>: case and underscores ignored, the end
    /// of a word required): <c>chrono_trigger_fr.ips</c> designates the files of title <c>Chrono Trigger</c>. Its whole
    /// name before its title alone, the longest first (<c>Super Mario Bros 3</c> before <c>Super Mario Bros</c>), then
    /// the one the sort writes, then the first by path. Never a file of a game in several files.
    /// </summary>
    private void SuggestOriginsByName(List<Candidate> candidates)
    {
        List<(Candidate Form, string Name, string Title)>? origins = null;
        for (var i = 0; i < _unapplied.Count; i++)
        {
            var unapplied = _unapplied[i];
            var key = unapplied.Reason.Key;

            // A patch without CRC32, or whose ROM chosen by the user is missing: its names may propose another one
            var byName = key is "reason.patch_no_crc" or "reason.patch_link_origin_missing";

            // A patch whose readme gives no CRC32 of the source: the ROMs it names may be proposed
            var byNotes = _noteTexts.ContainsKey(unapplied.File)
                && key is "reason.patch_no_crc" or "reason.patch_not_in_dat_note" or "reason.patch_origin_missing_note";
            if (!byName && !byNotes)
            {
                continue;
            }

            // A patch that records a part of its ROM: those that hold it are proposed already, any other would be refused
            var header = _headers.GetValueOrDefault(unapplied.File);
            if (header is { DesignatesItsRomByContent: true })
            {
                continue;
            }

            origins ??= Named(candidates.Where(c => !c.IsMultiFile));

            // The size the patch needs leaves out the ROMs too small for it
            var fitting = header is null ? origins : origins.FindAll(o => header.FitsSource(o.Form.Size));

            var suggestions = new List<PatchOriginSuggestion>();
            if (byName && header?.SourceName is { Length: > 0 } sourceName)
            {
                suggestions.AddRange(SuggestFromSourceName(sourceName, fitting));
            }

            var reason = unapplied.Reason;
            if (byNotes)
            {
                var (named, missing) = SuggestFromNotes(unapplied.File, fitting);
                suggestions.AddRange(named.Where(s => !suggestions.Exists(n => ReferenceEquals(n.Origin, s.Origin))));

                // Without CRC32 of the DAT, the ROM the readme names is the best clue left
                if (named.Count == 0 && missing is not null && key is "reason.patch_no_crc" or "reason.patch_not_in_dat_note")
                {
                    reason = missing;
                }
            }

            if (byName)
            {
                suggestions.AddRange(SuggestOrigins(unapplied.File, fitting)
                    .Where(s => !suggestions.Exists(n => ReferenceEquals(n.Origin, s.Origin))));
            }

            // The size the patch records, or that of the furthest data it reads: the place of the validation block of a PPF,
            // the same for every patch, tells nothing of the size of its ROM
            if (byName && (header?.SourceSize ?? (header?.ValidationBlock is null ? header?.MinSourceSize : null)) is { } minimum)
            {
                suggestions.AddRange(SuggestFromSize(minimum, fitting)
                    .Where(s => !suggestions.Exists(n => ReferenceEquals(n.Origin, s.Origin))));
            }

            _unapplied[i] = unapplied with { Reason = reason, Suggestions = [.. suggestions.Take(MaxSuggestions)] };
        }
    }

    /// <summary>Forms with the name of their ROM and its title, for the suggestions by name.</summary>
    private static List<(Candidate Form, string Name, string Title)> Named(IEnumerable<Candidate> candidates) =>
        [.. candidates.Select(c =>
        {
            var name = Path.GetFileNameWithoutExtension(Path.GetFileName(OriginName(c.Item)));
            return (c, name, TitleOf(name));
        })];

    /// <summary>
    /// The files of the source named as the file the patch records it was made from (<see cref="PatchHeader.SourceName"/>,
    /// case ignored), under their name in the source or the one the sort gives them: the one the sort writes, then the
    /// first by path.
    /// </summary>
    private static IEnumerable<PatchOriginSuggestion> SuggestFromSourceName(
        string sourceName,
        List<(Candidate Form, string Name, string Title)> origins) =>
        origins
            .Where(o => string.Equals(Path.GetFileName(o.Form.Item.DisplayName), sourceName, StringComparison.OrdinalIgnoreCase)
                || string.Equals(Path.GetFileName(OriginName(o.Form.Item)), sourceName, StringComparison.OrdinalIgnoreCase))
            .DistinctBy(o => o.Form.Item, ReferenceEqualityComparer.Instance)
            .OrderByDescending(o => SelectionFilter.IsReleaseWritten(o.Form.Item))
            .ThenBy(o => o.Form.Item.SourcePath, StringComparer.Ordinal)
            .ThenBy(o => o.Form.Item.ArchiveMember, StringComparer.Ordinal)
            .Select(o => new PatchOriginSuggestion(o.Form.Item, o.Form.Crc32, o.Form.Offset)
            {
                Reason = LocalizedMessage.Create("patches.why_source_name")
            });

    /// <summary>
    /// The files whose size is that of the smallest source the patch reads (<see cref="PatchHeader.MinSourceSize"/>), or
    /// a little above (<see cref="SizeMargin"/>: the end of a disc image a patch does not read is not counted in it), the
    /// closest first: only when they are few (<see cref="MaxSuggestions"/> at most), so that a size all the images of a
    /// console share (GameCube) proposes none.
    /// </summary>
    private static IEnumerable<PatchOriginSuggestion> SuggestFromSize(
        long minimum,
        List<(Candidate Form, string Name, string Title)> origins)
    {
        var margin = SizeMargin(minimum);
        var close = origins
            .Where(o => o.Form.Size >= minimum && o.Form.Size - minimum <= margin)
            .DistinctBy(o => o.Form.Item, ReferenceEqualityComparer.Instance)
            .ToList();
        if (close.Count is 0 or > MaxSuggestions)
        {
            return [];
        }

        return close
            .OrderBy(o => o.Form.Size - minimum)
            .ThenByDescending(o => SelectionFilter.IsReleaseWritten(o.Form.Item))
            .ThenBy(o => o.Form.Item.SourcePath, StringComparer.Ordinal)
            .ThenBy(o => o.Form.Item.ArchiveMember, StringComparer.Ordinal)
            .Select(o => new PatchOriginSuggestion(o.Form.Item, o.Form.Crc32, o.Form.Offset)
            {
                Reason = LocalizedMessage.Create(o.Form.Size == minimum ? "patches.why_size_exact" : "patches.why_size_close")
            });
    }

    /// <summary>
    /// How much larger than the smallest source a patch reads a file of about its size may be: 1 %, at least 64 KiB (the
    /// patches of disc images seen leave up to 108 KB of a track unread).
    /// </summary>
    internal static long SizeMargin(long minimum) => Math.Max(minimum / 100, 64 * 1024);

    /// <summary>
    /// A NES ROM identified without its iNES header is proposed in its whole form, header included: the patches of the NES
    /// are made for the whole file almost always (all the real ones examined), and its CRC32 is the one to choose with
    /// <c>--rom</c>. The window lists both forms, the whole one first. Only a single form proposed: the two forms a readme
    /// gives keep theirs.
    /// </summary>
    private async Task ProposeWholeNesFilesAsync(CancellationToken cancellationToken)
    {
        var whole = new Dictionary<ProcessItem, (long Offset, long Size, uint Crc32)?>(ReferenceEqualityComparer.Instance);
        for (var i = 0; i < _unapplied.Count; i++)
        {
            var unapplied = _unapplied[i];
            if (!unapplied.Suggestions.Any(IsHeaderlessNes))
            {
                continue;
            }

            var suggestions = new List<PatchOriginSuggestion>(unapplied.Suggestions.Count);
            foreach (var suggestion in unapplied.Suggestions)
            {
                if (!IsHeaderlessNes(suggestion))
                {
                    suggestions.Add(suggestion);
                    continue;
                }

                if (!whole.TryGetValue(suggestion.Origin, out var form))
                {
                    form = await PatchOriginForms.OtherFormAsync(suggestion.Origin, _ => true, _checksumService, _crcCache, cancellationToken).ConfigureAwait(false);
                    whole[suggestion.Origin] = form;
                }

                suggestions.Add(form is { } file ? suggestion with { Crc32 = file.Crc32, Offset = file.Offset } : suggestion);
            }

            _unapplied[i] = unapplied with { Suggestions = suggestions };
        }

        static bool IsHeaderlessNes(PatchOriginSuggestion suggestion) =>
            suggestion.WithCopierHeader is null && suggestion.Offset == 16 && suggestion.Origin.CopierHeaderSize == 16;
    }

    /// <summary>
    /// The ROMs the readme of a patch names (<see cref="CitedNames"/>, its file name in the DAT or its game): those of the
    /// source, proposed in the order of the text with <c>patches.why_readme_names</c>; and when none is in the source, the
    /// reason that names the first one of the DAT missing from it (<c>reason.patch_named_origin_missing</c>, with its DAT
    /// in a lot). Names only: a readme can name another revision, or a ROM a translation must be applied to first.
    /// </summary>
    private (List<PatchOriginSuggestion> Named, LocalizedMessage? Missing) SuggestFromNotes(
        PatchFile patch,
        List<(Candidate Form, string Name, string Title)> origins)
    {
        var names = CitableNames(origins);
        var named = new List<PatchOriginSuggestion>();
        LocalizedMessage? missing = null;
        foreach (var (note, text) in _noteTexts[patch])
        {
            foreach (var cited in CitedNames(text, names.Known.Contains))
            {
                var fitting = origins
                    .Where(o => string.Equals(Path.GetFileName(OriginName(o.Form.Item)), cited, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(o.Form.Item.DatGameName, cited, StringComparison.OrdinalIgnoreCase))
                    .Where(o => !named.Exists(n => ReferenceEquals(n.Origin, o.Form.Item)))
                    .OrderByDescending(o => SelectionFilter.IsReleaseWritten(o.Form.Item))
                    .ThenBy(o => o.Form.Item.SourcePath, StringComparer.Ordinal)
                    .ThenBy(o => o.Form.Item.ArchiveMember, StringComparer.Ordinal)
                    .ToList();
                named.AddRange(fitting.Select(o => new PatchOriginSuggestion(o.Form.Item, o.Form.Crc32, o.Form.Offset)
                {
                    Reason = LocalizedMessage.Create("patches.why_readme_names", ("note", note.DisplayName))
                }));
                if (fitting.Count == 0 && missing is null && names.InDat.TryGetValue(cited, out var display))
                {
                    missing = LocalizedMessage.Create("reason.patch_named_origin_missing", ("note", note.DisplayName), ("origin", display));
                }
            }
        }

        return (named, missing);
    }

    private (HashSet<string> Known, Dictionary<string, string> InDat)? _citableNames;

    /// <summary>
    /// The names a readme may cite: the file names and games of the source, and those of the DAT (only the DATs of a lot
    /// already read, as <see cref="DatHasCopierHeaderPlatform"/>), each of the DAT with what names it in a reason (its
    /// DAT after it in a lot).
    /// </summary>
    private (HashSet<string> Known, Dictionary<string, string> InDat) CitableNames(List<(Candidate Form, string Name, string Title)> origins)
    {
        if (_citableNames is { } built)
        {
            return built;
        }

        var inDat = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var catalogs = _catalog is null ? []
            : _catalog.Dats is { } dats ? dats.Where(d => d.IsLoaded).Select(d => (d.Catalog, (string?)d.Name)).ToList()
            : [(_catalog, (string?)null)];
        foreach (var (catalog, dat) in catalogs)
        {
            string Display(string name) => dat is null ? name : $"{name} ({dat})";
            foreach (var name in catalog.ByName.Keys)
            {
                inDat.TryAdd(name, Display(name));
            }

            // A game is named by its file, as the ROMs a CRC32 designates, when it has only one
            foreach (var (name, game) in catalog.GameByName)
            {
                inDat.TryAdd(name, Display(game.Roms is [var single] ? single.Name : name));
            }
        }

        var known = new HashSet<string>(inDat.Keys, StringComparer.OrdinalIgnoreCase);
        foreach (var (form, _, _) in origins)
        {
            known.Add(Path.GetFileName(OriginName(form.Item)));
            if (!string.IsNullOrEmpty(form.Item.DatGameName))
            {
                known.Add(form.Item.DatGameName);
            }
        }

        _citableNames = (known, inDat);
        return (known, inDat);
    }

    private List<PatchOriginSuggestion> SuggestOrigins(PatchFile patch, List<(Candidate Form, string Name, string Title)> origins)
    {
        var sources = LabelSources(patch, FolderLabel(patch)).ToList();

        // What the patch says of itself comes after its names: it often starts with the title of the game
        if (_headers.GetValueOrDefault(patch)?.Description is { } description)
        {
            sources.Add((description, LabelSource.Description));
        }

        // A translation is not made for a ROM already in its language: such a ROM comes after the others
        var target = sources.Select(s => TranslationLanguage(s.Name)).FirstOrDefault(l => l is not null);
        foreach (var (name, source) in sources)
        {
            if (IsGeneric(Tidy(name)))
            {
                continue;
            }

            var fitting = new List<(Candidate Form, bool WholeName, int Length, bool InTarget)>();
            foreach (var (form, originName, title) in origins)
            {
                var inTarget = target is not null && _scoring.GetEffectiveLanguages(form.Item.Parsed).Contains(target);
                if (WithoutPrefix(name, originName) is not null)
                {
                    fitting.Add((form, true, originName.Length, inTarget));
                }
                else if (WithoutPrefix(name, title) is not null)
                {
                    fitting.Add((form, false, title.Length, inTarget));
                }
            }

            if (fitting.Count > 0)
            {
                var sourceText = LocalizedMessage.Create(source switch
                {
                    LabelSource.Archive => "patches.why_source_archive",
                    LabelSource.Folder => "patches.why_source_folder",
                    LabelSource.Description => "patches.why_source_description",
                    _ => "patches.why_source_patch"
                });
                return [.. fitting
                    .OrderBy(f => f.InTarget)
                    .ThenByDescending(f => f.WholeName)
                    .ThenByDescending(f => f.Length)
                    .ThenByDescending(f => SelectionFilter.IsReleaseWritten(f.Form.Item))
                    .ThenBy(f => f.Form.Item.SourcePath, StringComparer.Ordinal)
                    .ThenBy(f => f.Form.Item.ArchiveMember, StringComparer.Ordinal)
                    .Take(MaxSuggestions)
                    .Select(f =>
                    {
                        var why = LocalizedMessage.Create(f.WholeName ? "patches.why_name" : "patches.why_title", ("source", sourceText));
                        return new PatchOriginSuggestion(f.Form.Item, f.Form.Crc32, f.Form.Offset)
                        {
                            Reason = f.InTarget
                                ? LocalizedMessage.Create("patches.why_in_target_language", ("why", why), ("language", target!.ToUpperInvariant()))
                                : why
                        };
                    })];
            }
        }

        return [];
    }

    /// <summary>
    /// A translation tag of a name of a patch, in brackets or parentheses, as TOSEC and the translators write it:
    /// <c>[tr es]</c>, <c>[tr fr-partial]</c>, <c>(T-En)</c>, <c>[T+Eng]</c>, <c>(T-Fr by Someone)</c>.
    /// </summary>
    [GeneratedRegex(@"[\[(]\s*tr?[\s\-+_]?([a-z]{2,3})(?![a-z])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TranslationTagRegex();

    /// <summary>The languages of three letters translators write, as the two letters of the names of the DATs.</summary>
    private static readonly Dictionary<string, string> ThreeLetterLanguages = new(StringComparer.OrdinalIgnoreCase)
    {
        ["eng"] = "en",
        ["fre"] = "fr",
        ["fra"] = "fr",
        ["ger"] = "de",
        ["deu"] = "de",
        ["spa"] = "es",
        ["esp"] = "es",
        ["ita"] = "it",
        ["por"] = "pt",
        ["bra"] = "pt",
        ["rus"] = "ru",
        ["jap"] = "ja",
        ["jpn"] = "ja",
        ["chi"] = "zh",
        ["zho"] = "zh",
        ["kor"] = "ko",
        ["dut"] = "nl",
        ["nld"] = "nl",
        ["swe"] = "sv",
        ["pol"] = "pl",
        ["gre"] = "el",
        ["fin"] = "fi",
        ["dan"] = "da",
        ["nor"] = "no",
        ["cat"] = "ca",
        ["hun"] = "hu",
        ["cze"] = "cs",
        ["tur"] = "tr"
    };

    /// <summary>
    /// The languages of two letters a translation tag may give: a word in parentheses that starts with a T, such as
    /// <c>(Tec Toy)</c>, gives none of them.
    /// </summary>
    private static readonly HashSet<string> TwoLetterLanguages = new(ThreeLetterLanguages.Values, StringComparer.Ordinal)
    {
        "ro", "sk", "sl", "uk", "bg", "hr", "sr", "lt", "lv", "et", "is", "id", "vi", "th", "ms"
    };

    /// <summary>
    /// The language a patch translates into, from a translation tag of its name (<see cref="TranslationTagRegex"/>), as the
    /// two lowercase letters of the names of the DATs; <see langword="null"/> without a tag, or for an unknown language.
    /// </summary>
    internal static string? TranslationLanguage(string name)
    {
        foreach (Match match in TranslationTagRegex().Matches(name))
        {
            var code = match.Groups[1].Value.ToLowerInvariant();
            if (code.Length == 2 && TwoLetterLanguages.Contains(code))
            {
                return code;
            }

            if (ThreeLetterLanguages.TryGetValue(code, out var language))
            {
                return language;
            }
        }

        return null;
    }

    private static string FormatCrc(uint crc) => crc.ToString("x8", CultureInfo.InvariantCulture);
}
