using System.Globalization;
using System.Text.RegularExpressions;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// Evaluation of multi-disk set completeness and smart matching
/// of clean data disks (<c>smart_multidisk_grouping</c>).
/// </summary>
public sealed partial class MultiDiskEvaluator
{
    private readonly SortConfig _config;
    private readonly IRomFilterService _filterService;
    private readonly ILocalizationService _i18n;

    public MultiDiskEvaluator(SortConfig config, IRomFilterService filterService, ILocalizationService i18n)
    {
        _config = config;
        _filterService = filterService;
        _i18n = i18n;
    }

    [GeneratedRegex(@"\b(\d+)\s+of\s+(\d+)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    internal static partial Regex DiskPartOfTotalRegex();

    [GeneratedRegex(@"\b(\d+)\b", RegexOptions.CultureInvariant)]
    internal static partial Regex SingleNumberRegex();

    // Side of a disk or a tape, alone ("Side B") or after its number ("Disk 1 of 3 Side B")
    [GeneratedRegex(@"\bSide\s+([A-Z0-9])\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SideRegex();

    // Mastering codes of a Redump disc, "(1M)", "(2M, 3M)", "(2MB3)": they tell the pressings of one disc apart, not the
    // editions of a game
    [GeneratedRegex(@"^\(\d+M(?:B\d+)?(?:,\s*\d+M(?:B\d+)?)*\)$", RegexOptions.CultureInvariant)]
    private static partial Regex MasteringCodeRegex();

    private static bool IsNoIntroDisc(ProcessItem item) =>
        item.Parsed.Convention is NamingConvention.NoIntro or NamingConvention.Redump &&
        !item.Parsed.TrackNumber.HasValue &&
        ExtractDiskPartInfo(item.Parsed).PartNum is > 0;

    /// <summary>
    /// The release key of a No-Intro / Redump disc without its mastering codes: the dumps of one edition share it, so
    /// that a set can borrow from another pressing the disc it lacks (<c>Phantasm (Japan) (Disc 6) (4M)</c> for the set
    /// whose other disks have no code). The marks of an edition (<c>(Premium Box)</c>), the region, the revision or a
    /// development status keep their dumps apart.
    /// </summary>
    private string DumpKeyOf(ParsedRomName parsed)
    {
        var marks = _filterService.GetCleanedMoreInfo(parsed).Where(info => !MasteringCodeRegex().IsMatch(info)).ToList();
        return _filterService.SerializeCanonicalGameKey(parsed) + "\u001E" +
               _filterService.GetReleaseKey(parsed with { MoreInfo = marks, DiscLabel = null });
    }

    /// <summary>
    /// The disks that complete a No-Intro / Redump release from the other dumps of its edition (same
    /// <see cref="DumpKeyOf"/>). Only the releases that hold the most disks of their edition borrow, the expected number of
    /// disks is the highest disc number of the edition, and a release only borrows when that makes it complete. Among
    /// several dumps of the missing disc, the one that shares the most tags with the release wins, then the one with the
    /// fewest tags, then the first name: the same collection always gives the same set.
    /// </summary>
    private static List<(TRelease Release, int Total, List<ProcessItem> Borrowed)> FindDumpsToBorrow<TRelease>(
        IReadOnlyList<(TRelease Release, IReadOnlyCollection<ProcessItem> Items)> releases,
        IReadOnlyCollection<ProcessItem> dumps)
        where TRelease : notnull
    {
        var result = new List<(TRelease, int, List<ProcessItem>)>();
        static int PartOf(ProcessItem item) => ExtractDiskPartInfo(item.Parsed).PartNum ?? 0;

        var total = dumps.Concat(releases.SelectMany(r => r.Items))
            .Select(it => Math.Max(PartOf(it), ExtractDiskPartInfo(it.Parsed).PartTotal ?? 0))
            .DefaultIfEmpty(0)
            .Max();
        if (total < 2)
        {
            return result;
        }

        var partsOf = releases.ToDictionary(r => r.Release, r => r.Items.Select(PartOf).Where(p => p > 0).ToHashSet());
        var most = partsOf.Values.Max(parts => parts.Count);
        foreach (var (release, items) in releases)
        {
            var parts = partsOf[release];
            if (parts.Count != most || parts.Count >= total)
            {
                continue;
            }

            var tags = items.SelectMany(it => it.Parsed.MoreInfo).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var borrowed = new List<ProcessItem>();
            for (var part = 1; part <= total; part++)
            {
                if (parts.Contains(part))
                {
                    continue;
                }

                var donor = dumps
                    .Where(it => PartOf(it) == part && !items.Contains(it))
                    .OrderByDescending(it => it.Parsed.MoreInfo.Count(tags.Contains))
                    .ThenBy(it => it.Parsed.MoreInfo.Count)
                    .ThenBy(it => it.Parsed.RawFilename, StringComparer.Ordinal)
                    .FirstOrDefault();
                if (donor is null)
                {
                    borrowed.Clear();
                    break;
                }
                borrowed.Add(donor);
            }

            if (borrowed.Count > 0)
            {
                result.Add((release, total, borrowed));
            }
        }
        return result;
    }

    /// <summary>
    /// Smart multi-disk grouping of No-Intro / Redump releases (<see cref="FindDumpsToBorrow"/>), before the selection:
    /// updates the parts and the expected total of each release that borrows, and records its borrowed disks.
    /// </summary>
    private void BorrowNoIntroDumps(
        IList<ProcessItem> itemsToProcess,
        IReadOnlyDictionary<ProcessItem, string> itemRelKey,
        Dictionary<string, HashSet<int>> relCounts,
        Dictionary<string, int> relTotals,
        Dictionary<string, IReadOnlyList<ProcessItem>> borrowedByRelease,
        HashSet<ProcessItem> borrowedDisks)
    {
        var dumpsByKey = itemsToProcess
            .Where(it => it.Status == FileStatus.Valid && IsNoIntroDisc(it))
            .GroupBy(it => DumpKeyOf(it.Parsed), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => (IReadOnlyCollection<ProcessItem>)g.ToList(), StringComparer.Ordinal);

        var releasesByKey = itemRelKey
            .Where(pair => IsNoIntroDisc(pair.Key))
            .GroupBy(pair => pair.Value, StringComparer.Ordinal)
            .Select(g => (Release: g.Key, Items: (IReadOnlyCollection<ProcessItem>)g.Select(pair => pair.Key).ToList()))
            .GroupBy(r => DumpKeyOf(r.Items.First().Parsed), StringComparer.Ordinal);

        foreach (var group in releasesByKey)
        {
            if (!dumpsByKey.TryGetValue(group.Key, out var dumps))
            {
                continue;
            }

            foreach (var (rkey, total, borrowed) in FindDumpsToBorrow(group.ToList(), dumps))
            {
                foreach (var disk in borrowed)
                {
                    relCounts[rkey].Add(ExtractDiskPartInfo(disk.Parsed).PartNum ?? 0);
                    borrowedDisks.Add(disk);
                }
                relTotals[rkey] = total;
                borrowedByRelease[rkey] = borrowed;

                // Each disk of the set says it is one of the whole set ("6 of 8"), its borrowed disks too
                foreach (var disk in itemRelKey.Where(pair => pair.Value == rkey).Select(pair => pair.Key).Concat(borrowed))
                {
                    if (disk.Parsed.DiscTotal is { } discTotal && discTotal < total)
                    {
                        disk.Parsed = disk.Parsed with { DiscTotal = total };
                    }
                }
            }
        }
    }

    public static (int? PartNum, int? PartTotal) ExtractDiskPartInfo(ParsedRomName parsed, string defaultLabel = "")
    {
        var label = !string.IsNullOrEmpty(parsed.MediaLabel)
            ? parsed.MediaLabel
            : (!string.IsNullOrEmpty(parsed.MediaType) ? parsed.MediaType : defaultLabel);

        var m = DiskPartOfTotalRegex().Match(label);
        if (!m.Success && !string.IsNullOrEmpty(parsed.RawOptParens))
        {
            m = DiskPartOfTotalRegex().Match(parsed.RawOptParens);
        }

        if (m.Success &&
            int.TryParse(m.Groups[1].ValueSpan, out var pNum) &&
            int.TryParse(m.Groups[2].ValueSpan, out var pTot))
        {
            return (pNum, pTot);
        }

        if (parsed.DiscNumber.HasValue && parsed.DiscTotal.HasValue)
        {
            return (parsed.DiscNumber.Value, parsed.DiscTotal.Value);
        }

        return (null, null);
    }

    public static int ExtractDiskNumber(ParsedRomName parsed, string defaultLabel = "")
    {
        var (partNum, _) = ExtractDiskPartInfo(parsed, defaultLabel);
        if (partNum.HasValue)
        {
            return partNum.Value;
        }

        if (parsed.DiscNumber.HasValue)
        {
            return parsed.DiscNumber.Value;
        }

        var label = !string.IsNullOrEmpty(parsed.MediaLabel)
            ? parsed.MediaLabel
            : (!string.IsNullOrEmpty(parsed.MediaType) ? parsed.MediaType : defaultLabel);

        var mNum = SingleNumberRegex().Match(label);
        return mNum.Success && int.TryParse(mNum.Groups[1].ValueSpan, out var num) ? num : 0;
    }

    /// <summary>
    /// Side of a disk or a tape (<c>A</c> for <c>Side A</c> and <c>Disk 1 of 3 Side A</c>), in upper case; <c>null</c>
    /// when the name gives none.
    /// </summary>
    public static string? ExtractSide(ParsedRomName parsed)
    {
        string?[] texts = [parsed.MediaLabel, parsed.MediaType, parsed.RawOptParens];
        foreach (var text in texts)
        {
            if (!string.IsNullOrEmpty(text) && SideRegex().Match(text) is { Success: true } m)
            {
                return m.Groups[1].Value.ToUpperInvariant();
            }
        }

        return null;
    }

    /// <summary>
    /// The medium a file holds within its release: its disk and the side of that disk. Two files of a release with the
    /// same key are two dumps of one medium, of which the 1G1R keeps one; the two sides of a disk are two media. A
    /// <c>[docs]</c> dump is the game disk with its documentation added, another dump of the same disk, as a
    /// <c>[savegame]</c> one: the release key leaves both marks out (<c>GameKeyService.DiskSpecificMoreInfoRegex</c>), and
    /// on the TOSEC DATs nearly every one has a twin of the same name without the mark (2,935 of the 2,993 of the C64
    /// games), most of them cracked or trained.
    /// </summary>
    public static string MediaSlotKey(ProcessItem item)
    {
        var parsed = item.Parsed;
        var side = ExtractSide(parsed) ?? string.Empty;

        var disk = string.Empty;
        if (item.IsMultiMedia)
        {
            var (partNum, _) = ExtractDiskPartInfo(parsed);
            if (partNum.HasValue)
            {
                disk = partNum.Value.ToString(CultureInfo.InvariantCulture);
            }
            else if (parsed.DiscNumber is { } discNumber)
            {
                // A disk numbered without a total: its number, not the first one of its label, which may be that of its
                // side ("Disk B Side 1" is disk 2)
                disk = discNumber.ToString(CultureInfo.InvariantCulture);
            }
            else
            {
                var label = !string.IsNullOrEmpty(parsed.MediaLabel) ? parsed.MediaLabel : (parsed.MediaType ?? string.Empty);
                var mNum = SingleNumberRegex().Match(label);
                // A label that only names a side ("Side B") is told apart by the side
                disk = mNum.Success ? mNum.Groups[1].Value : side.Length > 0 ? string.Empty : label.ToLowerInvariant();
            }
        }

        return string.Join("|", disk, side);
    }

    /// <summary>
    /// The sides of each disk of the TOSEC, No-Intro and Redump editions of <paramref name="items"/>
    /// (<see cref="EditionSides"/>): those the names of their files give, whatever their status (an unmatched or failed
    /// file excepted), and those of the files of <paramref name="datCatalog"/> of the same editions, parsed in the
    /// convention of the files, so that a set does not pass for complete because the source lacks every dump of one of
    /// its sides (<c>Disk 1 of 2 Side A</c>, a Famicom Disk System <c>Disk 1 Side B</c>).
    /// </summary>
    internal EditionSides CollectEditionSides(IEnumerable<ProcessItem> items, DatCatalog? datCatalog)
    {
        var editionSides = new EditionSides();
        var tosecTitles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var conventions = new HashSet<NamingConvention>();
        var datKeys = new HashSet<string?>();
        foreach (var item in items)
        {
            if (item.Status is FileStatus.Unmatched or FileStatus.Error)
            {
                continue;
            }

            if (AddSide(editionSides, item.Parsed, item.Parsed.DatKey, onlyKnownEditions: false))
            {
                conventions.Add(item.Parsed.Convention);
                datKeys.Add(item.Parsed.DatKey);
                if (item.Parsed.Convention == NamingConvention.Tosec)
                {
                    tosecTitles.Add(item.Parsed.Title.Trim());
                }
            }
        }

        if (datCatalog is null || conventions.Count == 0)
        {
            return editionSides;
        }

        foreach (var game in datCatalog.Games)
        {
            foreach (var rom in game.Roms)
            {
                if (!rom.Name.Contains("Side", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                foreach (var convention in conventions)
                {
                    // Only the TOSEC names of the title of an edition of the source are parsed: a TOSEC DAT names
                    // thousands of sides. A No-Intro title may move its article ("Legend of Zelda, The")
                    var titleEnd = rom.Name.IndexOf(" (", StringComparison.Ordinal);
                    if (convention == NamingConvention.Tosec && (titleEnd <= 0 || !tosecTitles.Contains(rom.Name[..titleEnd].Trim())))
                    {
                        continue;
                    }

                    var parsed = convention == NamingConvention.Tosec
                        ? TosecParser.ParseTosecFilenameStatic(rom.Name)
                        : NoIntroRedumpParser.ParseNoIntroFilenameStatic(rom.Name, isRedump: convention == NamingConvention.Redump);
                    foreach (var datKey in datKeys)
                    {
                        AddSide(editionSides, parsed, datKey, onlyKnownEditions: true);
                    }
                }
            }
        }

        return editionSides;
    }

    /// <summary>Records the side a TOSEC, No-Intro or Redump name gives, if any; <c>true</c> when it was recorded.</summary>
    private bool AddSide(EditionSides editionSides, ParsedRomName parsed, string? datKey, bool onlyKnownEditions)
    {
        if (parsed.Convention is not (NamingConvention.Tosec or NamingConvention.NoIntro or NamingConvention.Redump) ||
            ExtractSide(parsed) is not { } side)
        {
            return false;
        }

        var part = EditionSides.PartOf(parsed);
        var editionKey = _filterService.GetEditionKey(datKey == parsed.DatKey ? parsed : parsed with { DatKey = datKey });
        if (onlyKnownEditions && !editionSides.Contains(editionKey))
        {
            return false;
        }

        editionSides.Add(editionKey, part, side);
        return true;
    }

    /// <summary>
    /// Whether a TOSEC medium is a clean, unaltered original (no crack, trainer, hack, modification, bad dump, development
    /// build...).
    /// </summary>
    public static bool IsCleanUnmodifiedDisk(ParsedRomName parsed) =>
        !(parsed.IsCrack ||
          parsed.IsTrainer ||
          parsed.IsHack ||
          parsed.IsPirate ||
          parsed.IsTranslation ||
          parsed.IsFix ||
          parsed.IsModified ||
          parsed.IsBadDump ||
          parsed.IsAlternate ||
          parsed.IsOverUnder ||
          parsed.IsVirus ||
          !string.IsNullOrEmpty(parsed.DevStatus));

    /// <summary>
    /// The clean disks a multi-disk set (<paramref name="releaseItems"/>) can borrow to complete itself, from the clean
    /// disks of its edition (<paramref name="cleanDisks"/>, by disk number, then by <see cref="MediaSlotKey"/>): every
    /// disk of <paramref name="parts"/> it lacks, with all its media (both sides of a disk), and the sides it lacks of a
    /// disk it holds only some sides of (its boot side only exists cracked, its other side clean). A dump without a side
    /// stands for its whole disk.
    /// </summary>
    public static List<(int PartNum, ProcessItem Disk)> FindBorrowableCleanDisks(
        IReadOnlyCollection<ProcessItem> releaseItems,
        IEnumerable<int> parts,
        IReadOnlyDictionary<int, Dictionary<string, ProcessItem>> cleanDisks)
    {
        var borrowed = new List<(int PartNum, ProcessItem Disk)>();
        foreach (var p in parts)
        {
            if (!cleanDisks.TryGetValue(p, out var media))
            {
                continue;
            }

            var held = releaseItems.Where(it => EditionSides.PartOf(it.Parsed) == p).ToList();
            if (held.Any(it => ExtractSide(it.Parsed) is null))
            {
                continue;
            }

            var heldSides = held.Select(it => ExtractSide(it.Parsed)).ToHashSet(StringComparer.Ordinal);
            foreach (var (_, cleanDisk) in media.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                if (held.Count == 0 ||
                    (ExtractSide(cleanDisk.Parsed) is { } side && !heldSides.Contains(side)))
                {
                    borrowed.Add((p, cleanDisk));
                }
            }
        }
        return borrowed;
    }

    /// <summary>
    /// The disks a TOSEC release is a set of: its numbered disks (1 to the total its names give), or its single disk
    /// (<see cref="EditionSides.SingleDisk"/>) when the names of its edition give it several sides; and how many of them make it complete (the disks, or the
    /// sides of the single disk). <c>null</c> for a release of one medium.
    /// </summary>
    private static (IReadOnlyList<int> Parts, int Total)? SetShapeOf(
        IEnumerable<ProcessItem> items,
        IReadOnlyDictionary<int, SortedSet<string>>? knownSides)
    {
        var total = items.Select(it => ExtractDiskPartInfo(it.Parsed).PartTotal ?? 0).DefaultIfEmpty(0).Max();
        if (total > 1)
        {
            return (Enumerable.Range(1, total).ToList(), total);
        }

        var sides = EditionSides.SingleDiskSides(knownSides);
        return sides > 0 && items.All(it => EditionSides.PartOf(it.Parsed) == EditionSides.SingleDisk)
            ? ([EditionSides.SingleDisk], sides)
            : null;
    }

    /// <summary>
    /// Records a clean disk of an edition under its number and its medium. Of several clean dumps of one medium, the one
    /// the cascade would keep with equal tags is lent: a verified dump, then the shortest file name, then the first in the
    /// ordinal order (the dump without <c>[docs]</c>, rather than the last one read).
    /// </summary>
    private static void AddCleanDisk(Dictionary<int, Dictionary<string, ProcessItem>> diskMap, int partNum, ProcessItem item)
    {
        if (!diskMap.TryGetValue(partNum, out var media))
        {
            media = new Dictionary<string, ProcessItem>(StringComparer.OrdinalIgnoreCase);
            diskMap[partNum] = media;
        }

        var slot = MediaSlotKey(item);
        if (!media.TryGetValue(slot, out var recorded) || IsBetterCleanDump(item, recorded))
        {
            media[slot] = item;
        }
    }

    private static bool IsBetterCleanDump(ProcessItem candidate, ProcessItem recorded)
    {
        if (candidate.Parsed.IsVerified != recorded.Parsed.IsVerified)
        {
            return candidate.Parsed.IsVerified;
        }

        var candidateName = Path.GetFileName(candidate.SourcePath);
        var recordedName = Path.GetFileName(recorded.SourcePath);
        return candidateName.Length != recordedName.Length
            ? candidateName.Length < recordedName.Length
            : string.CompareOrdinal(candidateName, recordedName) < 0;
    }

    /// <summary>
    /// Why a TOSEC set is incomplete: the side a disk it holds lacks, when it lacks no whole disk (or the side its
    /// single disk lacks), otherwise the disks it holds.
    /// </summary>
    internal static LocalizedMessage DescribeIncompleteSet(string title, SetMedia media, int total) =>
        media.MissingSide is { } side && (media.MissingPart == EditionSides.SingleDisk || media.Held >= total)
            ? media.MissingPart == EditionSides.SingleDisk
                ? LocalizedMessage.Create("reason.incomplete_sides", ("found", media.Found), ("total", total), ("side", side))
                : LocalizedMessage.Create(
                    "reason.incomplete_multidisk_set_side",
                    ("found", media.Found),
                    ("total", total),
                    ("disk", media.MissingPart ?? 0),
                    ("side", side))
            : LocalizedMessage.Create("reason.incomplete_multidisk_set", ("game", title), ("found", media.Held), ("total", total));

    public MultiDiskEvaluationResult Evaluate(
        IList<ProcessItem> itemsToProcess,
        DatCatalog? datCatalog,
        IReadOnlyDictionary<string, HashSet<string>> gameMatchedRoms)
    {
        _config.Filters.NormalizeDefaults();

        if (datCatalog is not null)
        {
            foreach (var item in itemsToProcess)
            {
                // A CHD named after its game stands for the whole disc, whose tracks the DAT lists: it is complete. A
                // MAME set or software has its own completeness (ExcludeIncompleteMameSets)
                if (item.Status == FileStatus.Valid && !string.IsNullOrEmpty(item.TargetFilename) &&
                    !item.IsIdentifiedByName && item.MameSet is null)
                {
                    var game = datCatalog.GetGameForRom(item.TargetFilename, item.DatGameName);

                    // Every game of the DAT, of one disc or several: a disc that lacks a track is as unusable as a set
                    // that lacks a disc. A ROM never dumped has no file in any collection
                    var totalExpected = game?.Roms.Count(r => r.Status != DatRomStatus.NoDump) ?? 0;
                    if (game is not null && totalExpected > 1)
                    {
                        var foundCount = gameMatchedRoms.TryGetValue(game.Name, out var matchedSet) ? matchedSet.Count : 0;
                        if (foundCount < totalExpected)
                        {
                            item.IsMultidiskComplete = false;
                            var isNoIntro = item.Parsed.Convention.UsesNoIntroSettings();
                            var mustExclude = isNoIntro
                                ? _config.Filters.NoIntroCompleteMultimediaSetsOnly == true
                                : _config.Filters.CompleteMultidiskSetsOnly;

                            if (mustExclude)
                            {
                                // The files of a single game of the DAT are missing, not disks of the set
                                item.Status = FileStatus.Excluded;
                                item.StatusReason = LocalizedMessage.Create(
                                    game.Roms.Any(r => OpticalCompanionService.IsDescriptorFile(r.Name))
                                        ? "reason.incomplete_disc"
                                        : "reason.incomplete_game",
                                    ("found", foundCount),
                                    ("total", totalExpected));
                            }
                        }
                        else
                        {
                            item.IsMultidiskComplete = true;
                        }
                    }
                }
            }
        }

        return EvaluateReleaseMultidisk(
            itemsToProcess,
            DiscLabelResolver.ParseDatDiscs(itemsToProcess, datCatalog),
            CollectEditionSides(itemsToProcess, datCatalog));
    }

    private MultiDiskEvaluationResult EvaluateReleaseMultidisk(
        IList<ProcessItem> itemsToProcess,
        IReadOnlyList<ParsedRomName> datDiscs,
        EditionSides editionSides)
    {
        // Infer DiscTotal for releases that use (Disc 1) / (Disk 1) without explicit 'of N', from the disks of the
        // source and those of the DAT: a set that lacks its last disc is not taken for complete
        var unboundedDiscNums = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        var unboundedItems = new List<(string RelKey, ProcessItem Item)>();

        foreach (var item in itemsToProcess)
        {
            if (item.Parsed.DiscNumber.HasValue && !item.Parsed.DiscTotal.HasValue)
            {
                var rkey = _filterService.GetReleaseKey(item.Parsed, smartMultidisk: false);
                if (!unboundedDiscNums.TryGetValue(rkey, out var set))
                {
                    set = [];
                    unboundedDiscNums[rkey] = set;
                }
                set.Add(item.Parsed.DiscNumber.Value);
                unboundedItems.Add((rkey, item));
            }
        }

        // A disc of the DAT is named without extension, while the extension of a file (its media) and the DAT of a lot
        // are part of its release key: each disc is keyed as a file of each shape the source has
        var shapes = unboundedItems
            .Select(u => (u.Item.Parsed.Extension, u.Item.Parsed.DatKey))
            .Distinct()
            .ToList();
        foreach (var disc in datDiscs)
        {
            if (disc is not { DiscNumber: { } number, DiscTotal: null })
            {
                continue;
            }

            var stem = !string.IsNullOrEmpty(disc.Extension) && disc.RawFilename.EndsWith(disc.Extension, StringComparison.OrdinalIgnoreCase)
                ? disc.RawFilename[..^disc.Extension.Length]
                : disc.RawFilename;
            foreach (var (extension, datKey) in shapes)
            {
                var asFile = disc with { RawFilename = stem + extension, Extension = extension, DatKey = datKey };
                if (unboundedDiscNums.TryGetValue(_filterService.GetReleaseKey(asFile, smartMultidisk: false), out var set))
                {
                    set.Add(number);
                }
            }
        }

        foreach (var (rkey, item) in unboundedItems)
        {
            if (unboundedDiscNums.TryGetValue(rkey, out var nums) && (nums.Count > 1 || nums.Max() > 1))
            {
                item.Parsed = item.Parsed with { DiscTotal = nums.Max() };
            }
        }

        var smartMultiCfg = _config.Filters.SmartMultidiskGrouping;
        var relCounts = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        var relTotals = new Dictionary<string, int>(StringComparer.Ordinal);
        var relEdKeys = new Dictionary<string, string>(StringComparer.Ordinal);
        var relIsTosec = new Dictionary<string, bool>(StringComparer.Ordinal);
        var itemRelKey = new Dictionary<ProcessItem, string>(ReferenceEqualityComparer.Instance);
        var relItems = new Dictionary<string, List<ProcessItem>>(StringComparer.Ordinal);
        var cleanEditionDisks = new Dictionary<string, Dictionary<int, Dictionary<string, ProcessItem>>>(StringComparer.Ordinal);

        foreach (var item in itemsToProcess)
        {
            if (item.Status != FileStatus.Valid)
            {
                continue;
            }

            var isTosecItem = item.Parsed.Convention == NamingConvention.Tosec;
            var itemSmartMulti = smartMultiCfg && isTosecItem;
            var (partNum, partTot) = ExtractDiskPartInfo(item.Parsed);
            int part, total;
            string? edKey = null;
            if (partNum.HasValue && partTot is > 1)
            {
                (part, total) = (partNum.Value, partTot.Value);
            }
            else if (item.MameSet is null && ExtractSide(item.Parsed) is not null && EditionSides.PartOf(item.Parsed) == EditionSides.SingleDisk &&
                     EditionSides.SingleDiskSides(editionSides.Of(edKey = _filterService.GetEditionKey(item.Parsed))) is > 1 and var sides)
            {
                // A single disk whose names give several sides: a set of its sides
                (part, total) = (EditionSides.SingleDisk, sides);
            }
            else
            {
                continue;
            }

            var rkey = _filterService.GetReleaseKey(item.Parsed, smartMultidisk: itemSmartMulti);
            edKey ??= _filterService.GetEditionKey(item.Parsed, smartMultidisk: itemSmartMulti);

            if (!relCounts.TryGetValue(rkey, out var pSet))
            {
                pSet = [];
                relCounts[rkey] = pSet;
                relItems[rkey] = [];
            }
            pSet.Add(part);
            relItems[rkey].Add(item);
            relTotals[rkey] = total;
            relEdKeys[rkey] = edKey;
            relIsTosec[rkey] = isTosecItem;
            itemRelKey[item] = rkey;

            if (isTosecItem && IsCleanUnmodifiedDisk(item.Parsed))
            {
                if (!cleanEditionDisks.TryGetValue(edKey, out var diskMap))
                {
                    diskMap = [];
                    cleanEditionDisks[edKey] = diskMap;
                }
                AddCleanDisk(diskMap, part, item);
            }
        }

        var cleanDisksParticipatingInCompleteSets = new HashSet<ProcessItem>(ReferenceEqualityComparer.Instance);
        var borrowedByRelease = new Dictionary<string, IReadOnlyList<ProcessItem>>(StringComparer.Ordinal);

        if (smartMultiCfg)
        {
            foreach (var (rkey, total) in relTotals)
            {
                if (!relIsTosec.GetValueOrDefault(rkey, false))
                {
                    continue;
                }

                var edKey = relEdKeys[rkey];
                var knownSides = editionSides.Of(edKey);
                if (cleanEditionDisks.TryGetValue(edKey, out var cleanDisks) && SetShapeOf(relItems[rkey], knownSides) is { } shape)
                {
                    var borrowed = FindBorrowableCleanDisks(relItems[rkey], shape.Parts, cleanDisks);
                    if (borrowed.Count > 0 &&
                        EditionSides.Count(relItems[rkey].Concat(borrowed.Select(b => b.Disk)), knownSides).Found >= total)
                    {
                        foreach (var (p, cleanIt) in borrowed)
                        {
                            relCounts[rkey].Add(p);
                            cleanDisksParticipatingInCompleteSets.Add(cleanIt);
                        }
                        borrowedByRelease[rkey] = borrowed.Select(b => b.Disk).ToList();
                    }
                }
            }

            BorrowNoIntroDumps(itemsToProcess, itemRelKey, relCounts, relTotals, borrowedByRelease, cleanDisksParticipatingInCompleteSets);
        }

        // What each set holds, with the disks it borrows: a disk counts with each side its edition names. A TOSEC set
        // is always counted so (its disks without sides count whole); a No-Intro / Redump set only when its edition
        // names sides (a Famicom Disk System "Disk 1 Side A"), its other disks being counted by number
        var sideMedia = new Dictionary<string, SetMedia>(StringComparer.Ordinal);
        foreach (var (rkey, items) in relItems)
        {
            var knownSides = editionSides.Of(relEdKeys[rkey]);
            if (relIsTosec[rkey] || knownSides is not null)
            {
                var held = borrowedByRelease.TryGetValue(rkey, out var borrowed) ? items.Concat(borrowed) : items;
                sideMedia[rkey] = EditionSides.Count(held, knownSides);
            }
        }

        foreach (var item in itemsToProcess)
        {
            if (item.Status == FileStatus.Valid &&
                itemRelKey.TryGetValue(item, out var rkey) &&
                relTotals.TryGetValue(rkey, out var totalExpected))
            {
                var media = sideMedia.TryGetValue(rkey, out var setMedia) ? setMedia : (SetMedia?)null;
                var foundCount = media?.Found ?? (relCounts.TryGetValue(rkey, out var pSet) ? pSet.Count : 0);
                if (foundCount < totalExpected && !cleanDisksParticipatingInCompleteSets.Contains(item))
                {
                    item.IsMultidiskComplete = false;
                    var isNoIntro = item.Parsed.Convention.UsesNoIntroSettings();
                    var mustExclude = isNoIntro
                        ? _config.Filters.NoIntroCompleteMultimediaSetsOnly == true
                        : _config.Filters.CompleteMultidiskSetsOnly;

                    if (mustExclude)
                    {
                        item.Status = FileStatus.Excluded;
                        item.StatusReason = media is { } m
                            ? DescribeIncompleteSet(item.Parsed.Title, m, totalExpected)
                            : LocalizedMessage.Create(
                                "reason.incomplete_multidisk_set",
                                ("game", item.Parsed.Title),
                                ("found", foundCount),
                                ("total", totalExpected));
                    }
                }
                else
                {
                    item.IsMultidiskComplete = true;
                }
            }
        }

        return new MultiDiskEvaluationResult(relTotals, borrowedByRelease, editionSides);
    }

    /// <summary>
    /// Groups the transferred multi-disk items into the releases of their <c>.m3u</c> playlists. With smart
    /// grouping, a TOSEC release placed in the same folder borrows the clean data disks it lacks; a group made only
    /// of borrowed disks that remains incomplete is dropped. This runs on the final statuses and target paths.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<ProcessItem>> GroupPlaylistReleases(IReadOnlyList<ProcessItem> processedItems)
    {
        var validMediaItems = processedItems
            .Where(it => it.Status == FileStatus.Valid &&
                         it.IsMultiMedia &&

                         // Each disc is patched on its own: the playlist of the game lists its original discs
                         !it.IsPatchedVersion &&
                         !string.IsNullOrEmpty(it.FinalTargetPath) &&
                         !it.Parsed.TrackNumber.HasValue)
            .ToList();

        if (validMediaItems.Count == 0)
        {
            return [];
        }

        var smartMultiCfg = _config.Filters.SmartMultidiskGrouping;
        var releaseGroups = new Dictionary<(string GameKey, string RelKey, string TargetParent), List<ProcessItem>>();
        var groupEditionKeys = new Dictionary<(string GameKey, string RelKey, string TargetParent), (string EdKey, bool IsTosec)>();
        var cleanEditionDisks = new Dictionary<(string GameKey, string EdKey, string TargetParent), Dictionary<int, Dictionary<string, ProcessItem>>>();

        // The sides of each disk, from the names of every file of the sort: a playlist holds the sets the sort counted
        var editionSides = smartMultiCfg ? CollectEditionSides(processedItems, datCatalog: null) : new EditionSides();

        foreach (var it in validMediaItems)
        {
            var isTosec = it.Parsed.Convention == NamingConvention.Tosec;
            var itemSmartMulti = smartMultiCfg && isTosec;
            var gKey = _filterService.SerializeCanonicalGameKey(it.Parsed);
            var rKey = _filterService.GetReleaseKey(it.Parsed, smartMultidisk: itemSmartMulti);
            var edKey = _filterService.GetEditionKey(it.Parsed, smartMultidisk: itemSmartMulti);
            var targetParent = Path.GetDirectoryName(Path.GetFullPath(it.FinalTargetPath!)) ?? string.Empty;
            var groupKey = (gKey, rKey, targetParent);

            if (!releaseGroups.TryGetValue(groupKey, out var list))
            {
                list = [];
                releaseGroups[groupKey] = list;
                groupEditionKeys[groupKey] = (edKey, isTosec);
            }
            list.Add(it);

            if (itemSmartMulti && IsCleanUnmodifiedDisk(it.Parsed))
            {
                // A disk of a set, or a side of a single disk whose edition names several
                var (partNum, partTot) = ExtractDiskPartInfo(it.Parsed);
                int? part = partNum.HasValue && partTot is > 1 ? partNum.Value
                    : ExtractSide(it.Parsed) is not null && EditionSides.PartOf(it.Parsed) == EditionSides.SingleDisk &&
                      EditionSides.SingleDiskSides(editionSides.Of(edKey)) > 1 ? EditionSides.SingleDisk
                    : null;
                if (part is { } p)
                {
                    var cleanKey = (gKey, edKey, targetParent);
                    if (!cleanEditionDisks.TryGetValue(cleanKey, out var diskMap))
                    {
                        diskMap = [];
                        cleanEditionDisks[cleanKey] = diskMap;
                    }
                    AddCleanDisk(diskMap, p, it);
                }
            }
        }

        if (smartMultiCfg && cleanEditionDisks.Count > 0)
        {
            var borrowedCleanItems = new HashSet<ProcessItem>(ReferenceEqualityComparer.Instance);

            foreach (var (groupKey, rItems) in releaseGroups)
            {
                var (edKey, isTosec) = groupEditionKeys[groupKey];
                if (!isTosec)
                {
                    continue;
                }

                var cleanKey = (groupKey.GameKey, edKey, groupKey.TargetParent);
                if (!cleanEditionDisks.TryGetValue(cleanKey, out var cleanDisks))
                {
                    continue;
                }

                var knownSides = editionSides.Of(edKey);
                if (SetShapeOf(rItems, knownSides) is not { } shape || EditionSides.Count(rItems, knownSides).Found >= shape.Total)
                {
                    continue;
                }

                var borrowed = FindBorrowableCleanDisks(rItems, shape.Parts, cleanDisks);
                if (borrowed.Count > 0 &&
                    (EditionSides.Count(rItems.Concat(borrowed.Select(b => b.Disk)), knownSides).Found >= shape.Total ||
                     !_config.Filters.CompleteMultidiskSetsOnly))
                {
                    foreach (var (_, cleanDisk) in borrowed)
                    {
                        if (!rItems.Contains(cleanDisk))
                        {
                            rItems.Add(cleanDisk);
                        }
                        borrowedCleanItems.Add(cleanDisk);
                    }
                }
            }

            if (borrowedCleanItems.Count > 0)
            {
                var keysToRemove = new List<(string GameKey, string RelKey, string TargetParent)>();
                foreach (var (groupKey, rItems) in releaseGroups)
                {
                    var (edKey, isTosec) = groupEditionKeys[groupKey];
                    var knownSides = isTosec ? editionSides.Of(edKey) : null;
                    if (rItems.All(it => borrowedCleanItems.Contains(it)) &&
                        SetShapeOf(rItems, knownSides) is { } shape &&
                        EditionSides.Count(rItems, knownSides).Found < shape.Total)
                    {
                        keysToRemove.Add(groupKey);
                    }
                }

                foreach (var k in keysToRemove)
                {
                    releaseGroups.Remove(k);
                }
            }
        }

        if (smartMultiCfg)
        {
            GroupBorrowedNoIntroDumps(releaseGroups);
        }

        return releaseGroups.Values.Select(group => (IReadOnlyList<ProcessItem>)group).ToList();
    }

    /// <summary>
    /// The playlist of a No-Intro / Redump set lists the disc it borrowed from another pressing of its edition placed in
    /// the same folder (<see cref="FindDumpsToBorrow"/>), and that disc has no playlist of its own.
    /// </summary>
    private void GroupBorrowedNoIntroDumps(Dictionary<(string GameKey, string RelKey, string TargetParent), List<ProcessItem>> releaseGroups)
    {
        var borrowedDisks = new HashSet<ProcessItem>(ReferenceEqualityComparer.Instance);
        var editions = releaseGroups
            .Where(pair => pair.Value.All(IsNoIntroDisc))
            .GroupBy(pair => (pair.Key.GameKey, DumpKey: DumpKeyOf(pair.Value[0].Parsed), pair.Key.TargetParent));

        foreach (var edition in editions)
        {
            var releases = edition.Select(pair => (Release: pair.Key, Items: (IReadOnlyCollection<ProcessItem>)pair.Value)).ToList();
            var dumps = edition.SelectMany(pair => pair.Value).ToList();
            foreach (var (release, _, borrowed) in FindDumpsToBorrow(releases, dumps))
            {
                releaseGroups[release].AddRange(borrowed);
                borrowedDisks.UnionWith(borrowed);
            }
        }

        foreach (var key in releaseGroups.Where(pair => pair.Value.All(borrowedDisks.Contains)).Select(pair => pair.Key).ToList())
        {
            releaseGroups.Remove(key);
        }
    }
}
