using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// 1G1R deduplication and multi-criteria tiebreaker engine.
/// </summary>
public sealed partial class OneGameOneRomResolver
{
    /// <summary>Key of the reason of the files kept because the user forced their release.</summary>
    public const string ManualWinnerReason = "reason.1g1r_winner_manual";

    private readonly SortConfig _config;
    private readonly IRomFilterService _filterService;
    private readonly ILocalizationService _i18n;

    public OneGameOneRomResolver(SortConfig config, IRomFilterService filterService, ILocalizationService i18n)
    {
        _config = config;
        _filterService = filterService;
        _i18n = i18n;
        foreach (var convention in TiebreakOrder.Conventions)
        {
            var cascade = BuildCascade(config.Filters.GetTiebreakOrder(convention));
            _cascades[convention] = cascade;

            // The order of the criteria is the reference of the 1G1R: the country comes first when it precedes the language
            _isCountryFirstOrder[convention] = IsCountryFirst(cascade);
        }
    }

    // Cascade of the releases of each convention, and whether its order puts the country first
    private readonly Dictionary<NamingConvention, (TiebreakCriterion Criterion, Comparison<RankedRelease> Compare)[]> _cascades = [];
    private readonly Dictionary<NamingConvention, bool> _isCountryFirstOrder = [];

    private static bool IsCountryFirst((TiebreakCriterion Criterion, Comparison<RankedRelease> Compare)[] cascade) =>
        cascade.Select(c => c.Criterion).ToList() is var order
        && order.IndexOf(TiebreakCriterion.CountryRank) < order.IndexOf(TiebreakCriterion.LanguageRank);

    /// <summary>
    /// Cascade that compares two releases: that of their convention (<see cref="TiebreakOrder.OrderConventionOf"/>). Two
    /// releases of different conventions (a collection of mixed names sorted without a DAT) are compared by the cascade
    /// of TOSEC, so that the comparison of two releases does not depend on their order.
    /// </summary>
    private (TiebreakCriterion Criterion, Comparison<RankedRelease> Compare)[] CascadeOf(RankedRelease a, RankedRelease b)
    {
        var convention = TiebreakOrder.OrderConventionOf(a.Sample.Convention);
        return _cascades[convention == TiebreakOrder.OrderConventionOf(b.Sample.Convention) ? convention : NamingConvention.Tosec];
    }

    [GeneratedRegex(@"\((?:Intro|Game)\)|\[(?:bootable|non-bootable)\]", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NeutralizedDiskRoleTagsRegex();

    public void Resolve(
        IList<ProcessItem> itemsToProcess,
        MultiDiskEvaluationResult multiDiskResult)
    {
        var groups = new Dictionary<(string Title, string System), List<ProcessItem>>();
        foreach (var item in itemsToProcess)
        {
            if (item.Status == FileStatus.Valid)
            {
                var key = _filterService.GetCanonicalGameKey(item.Parsed);
                if (!groups.TryGetValue(key, out var list))
                {
                    list = [];
                    groups[key] = list;
                }
                list.Add(item);
            }
        }

        foreach (var groupItems in groups.Values)
        {
            ResolveForGame(groupItems, multiDiskResult);
        }
    }

    /// <summary>
    /// The game to keep among the games several DATs of a platform kept (<see cref="PlatformReleaseSelector"/>), each the
    /// files the 1G1R of its DAT kept, in the order of the lot: the best by the cascade, each game ranked as one release
    /// of all its files (a set may hold the disks of several dumps, which its DAT chose together), the first DAT on a
    /// tie; <paramref name="forced"/>, when given, the game of a winner chosen by hand.
    /// </summary>
    /// <returns>The index of the game kept, and, for each game (none for the one kept), the criterion that decided and why.</returns>
    internal (int Winner, (TiebreakCriterion Criterion, LocalizedMessage Detail)[] Losers) RankGamesOfDats(
        IReadOnlyList<IReadOnlyList<ProcessItem>> games,
        int? forced)
    {
        var releases = games.Select(game =>
        {
            var files = game.ToList();
            files.Sort((x, y) => GetDiskSortKey(x).CompareTo(GetDiskSortKey(y)));
            var release = BuildRankedRelease(string.Empty, string.Empty, files);

            // Each game is complete in its DAT: a set of more disks is told apart from it, not said to lack them
            if (release.Completeness > 1)
            {
                release.ExpectedTotal = release.Completeness;
            }

            return release;
        }).ToList();
        MarkLaterLabelRereleases(releases);

        var winner = forced ?? 0;
        if (forced is null)
        {
            for (var index = 1; index < releases.Count; index++)
            {
                if (CompareReleaseOrder(releases[index], releases[winner]) < 0)
                {
                    winner = index;
                }
            }
        }

        var losers = new (TiebreakCriterion, LocalizedMessage)[releases.Count];
        for (var index = 0; index < releases.Count; index++)
        {
            if (index == winner)
            {
                continue;
            }

            if (forced is not null)
            {
                losers[index] = (TiebreakCriterion.None, LocalizedMessage.Create("reason.1g1r_reason_manual"));
                continue;
            }

            var criterion = FindDecisiveCriterion(releases[winner], releases[index]);
            losers[index] = (criterion, criterion == TiebreakCriterion.None
                ? LocalizedMessage.Create("reason.1g1r_reason_first_dat")
                : FormatTiebreak(criterion, releases[winner], releases[index]));
        }

        return (winner, losers);
    }

    // Order of the files of a release: by disk, then by side (side A first), then the cleanest dump first
    private (int DiskNum, string Side, int NegCleanScore, int NegVerified, int NameLen, string Name) GetDiskSortKey(ProcessItem it)
    {
        var diskNum = MultiDiskEvaluator.ExtractDiskNumber(it.Parsed);
        var side = MultiDiskEvaluator.ExtractSide(it.Parsed) ?? string.Empty;
        var cScore = _filterService.GetReleaseCleanlinessScore(it.Parsed);
        var verified = it.Parsed.IsVerified ? 1 : 0;
        var name = !string.IsNullOrEmpty(it.ArchiveMember) ? it.ArchiveMember : Path.GetFileName(it.SourcePath);
        return (diskNum, side, -cScore, -verified, name.Length, name);
    }

    /// <summary>
    /// Builds the tiebreaker cascade for the current configuration. Each comparison is negative
    /// when its first release is the better one. Single source of truth for both the ranking
    /// (<see cref="CompareReleases"/>) and its explanation (<see cref="Explain1G1RTiebreak"/>).
    /// </summary>
    private (TiebreakCriterion Criterion, Comparison<RankedRelease> Compare)[] BuildCascade(IReadOnlyList<TiebreakCriterion> order)
    {
        var filters = _config.Filters;
        var prefVideo = filters.PreferredVideo;
        var prefMedia = filters.PreferredMediaType;

        int MediaMatch(RankedRelease r) =>
            r.Sample.Convention == NamingConvention.Tosec && prefMedia != MediaPreference.None && r.MediaCat == prefMedia.ToConfigString() ? 1 : 0;

        int LanguageCountScore(RankedRelease r) => filters.PreferMonolingual == r.IsMonolingual ? 1 : 0;

        // Only the AGA machines run both the AGA and the OCS versions of a game, which are then one game
        var isAgaTarget = filters.AmigaTarget == AmigaTarget.Aga;

        // A recognized release wins over one that is not, or whose recognition is unknown; never without the option
        var usesRetroAchievements = filters.UseRetroAchievements;
        int RetroAchievementsRank(RankedRelease r) => r.RetroAchievementsGame is null ? 1 : 0;

        var comparisons = new Dictionary<TiebreakCriterion, Comparison<RankedRelease>>
        {
            [TiebreakCriterion.LanguageRank] = (a, b) => (a.Rank ?? UnrankedValue).CompareTo(b.Rank ?? UnrankedValue),

            [TiebreakCriterion.CompleteMultidiskSet] = (a, b) => b.IsCompleteMultidisk.CompareTo(a.IsCompleteMultidisk),
            [TiebreakCriterion.AmigaChipset] = (a, b) => isAgaTarget ? a.AmigaRank.CompareTo(b.AmigaRank) : 0,
            [TiebreakCriterion.SpectrumMachine] = (a, b) => a.SpectrumRank.CompareTo(b.SpectrumRank),
            [TiebreakCriterion.GoodDump] = (a, b) => b.DumpRank.CompareTo(a.DumpRank),
            [TiebreakCriterion.OriginalRelease] = (a, b) =>
                b.OriginalScore.CompareTo(a.OriginalScore) is var byScore and not 0
                    ? byScore
                    : a.IsLaterLabelRerelease.CompareTo(b.IsLaterLabelRerelease),
            [TiebreakCriterion.RetroAchievements] = (a, b) =>
                usesRetroAchievements ? RetroAchievementsRank(a).CompareTo(RetroAchievementsRank(b)) : 0,
            [TiebreakCriterion.DriverStatus] = (a, b) => a.DriverRank.CompareTo(b.DriverRank),
            [TiebreakCriterion.CountryRank] = (a, b) => (a.CountryRank ?? UnrankedValue).CompareTo(b.CountryRank ?? UnrankedValue),
            [TiebreakCriterion.VideoStandard] = (a, b) => GetVideoMatchScore(b.VideoStd, prefVideo).CompareTo(GetVideoMatchScore(a.VideoStd, prefVideo)),
            [TiebreakCriterion.PreferredMediaType] = (a, b) => MediaMatch(b).CompareTo(MediaMatch(a)),
            [TiebreakCriterion.MediaFidelity] = (a, b) => b.MediaFidelity.CompareTo(a.MediaFidelity),
            [TiebreakCriterion.LanguageCount] = (a, b) => LanguageCountScore(b).CompareTo(LanguageCountScore(a)),
            [TiebreakCriterion.RegionAffinity] = (a, b) => b.RegionAffinity.CompareTo(a.RegionAffinity),
            [TiebreakCriterion.Version] = (a, b) => CompareIntArraysDescending(a.VerTuple, b.VerTuple),
            [TiebreakCriterion.Revision] = (a, b) => CompareIntArraysDescending(a.RevTuple, b.RevTuple),
            [TiebreakCriterion.Date] = (a, b) => b.DateTuple.CompareTo(a.DateTuple),
            [TiebreakCriterion.Completeness] = (a, b) => b.Completeness.CompareTo(a.Completeness),
            [TiebreakCriterion.ParentClone] = (a, b) => b.IsParent.CompareTo(a.IsParent)
        };

        // The order chosen by the user (or its default order), then the final tiebreak on the name: the shortest, then
        // the first in the ordinal order
        return
        [
            .. order.Select(criterion => (criterion, comparisons[criterion])),
            (TiebreakCriterion.Name, (a, b) =>
                a.MinNameLen.CompareTo(b.MinNameLen) is var byLength and not 0 ? byLength : string.CompareOrdinal(a.FirstName, b.FirstName))
        ];
    }

    private const int UnrankedValue = 999999;

    /// <summary>The media of a floppy, as <see cref="ReleaseScoringService.MediaCategoryOf"/> names it.</summary>
    private const string FloppyMedia = "floppy";

    /// <summary>
    /// Compares two releases along the tiebreaker cascade. <c>Result</c> is negative when <paramref name="a"/>
    /// is the better release; <c>DecidedBy</c> is the first criterion that separates them.
    /// </summary>
    private (int Result, TiebreakCriterion DecidedBy) CompareReleases(RankedRelease a, RankedRelease b)
    {
        foreach (var (criterion, compare) in CascadeOf(a, b))
        {
            var cmp = compare(a, b);
            if (cmp != 0)
            {
                return (cmp, criterion);
            }
        }
        return (0, TiebreakCriterion.None);
    }

    private int CompareReleaseOrder(RankedRelease a, RankedRelease b) => CompareReleases(a, b).Result;

    private static int GetVideoMatchScore(string? vidStd, VideoPreference prefVideo)
    {
        if (prefVideo == VideoPreference.None || string.IsNullOrEmpty(vidStd))
        {
            return 0;
        }

        return vidStd.Contains(prefVideo.ToConfigString(), StringComparison.OrdinalIgnoreCase) ? 1 : -1;
    }

    /// <summary>
    /// Rank of a MAME emulation status, the lowest first: good, unknown (any file other than a MAME machine, which
    /// therefore never wins nor loses by it), imperfect, preliminary.
    /// </summary>
    private static int GetDriverRank(MameDriverStatus status) => status switch
    {
        MameDriverStatus.Good => 0,
        MameDriverStatus.Imperfect => 2,
        MameDriverStatus.Preliminary => 3,
        _ => 1
    };

    private static LocalizedMessage DriverStatusMessage(RankedRelease release) =>
        (release.Sample.Machine?.DriverStatus ?? release.Sample.SoftwareSupport).ToMessage();

    /// <summary>
    /// Version of a release as the version criterion compared it: a release without one ranks below any number, and
    /// is said to have none (it was shown as "v1.0", which explained a defeat by "v1.0 > v1.0").
    /// </summary>
    private object DescribeVersion(RankedRelease release)
    {
        var version = _filterService.GetEffectiveVersion(release.Sample);
        if (string.IsNullOrEmpty(version))
        {
            version = release.Sample.Version;
        }

        return string.IsNullOrEmpty(version) ? LocalizedMessage.Create("desc.no_version") : version;
    }

    private static int CompareIntArraysDescending(int[] a, int[] b)
    {
        var maxLen = Math.Max(a.Length, b.Length);
        for (var i = 0; i < maxLen; i++)
        {
            var va = i < a.Length ? a[i] : 0;
            var vb = i < b.Length ? b[i] : 0;
            var cmp = vb.CompareTo(va);
            if (cmp != 0)
            {
                return cmp;
            }
        }
        return 0;
    }

    /// <summary>
    /// Whether a release is a parent: none of its files is the clone of a game outside the release. Some DATs that
    /// describe each disk as a game make the disks of a set the clones of one of them (No-Intro floppy DATs: disks 1
    /// to 7 clones of disk 8); such a set is the parent release, and not a clone because of its first disk.
    /// </summary>
    internal static bool IsParentRelease(IReadOnlyList<ProcessItem> relItems)
    {
        HashSet<string>? releaseGames = null;
        foreach (var it in relItems)
        {
            // The parent game by its name in the DAT (a MAME parent title is a description, never a game name)
            var parent = !string.IsNullOrEmpty(it.Parsed.CloneOf) ? it.Parsed.CloneOf : it.Parsed.ParentTitle;
            if (string.IsNullOrEmpty(parent))
            {
                continue;
            }

            releaseGames ??= relItems
                .Select(r => r.DatGameName)
                .OfType<string>()
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (!releaseGames.Contains(parent))
            {
                return false;
            }
        }

        return true;
    }

    private void ResolveForGame(
        List<ProcessItem> groupItems,
        MultiDiskEvaluationResult multiDiskResult)
    {
        var isNoIntroGame = groupItems.Any(it => it.Parsed.Convention.UsesNoIntroSettings());
        var smartMulti = _config.Filters.SmartMultidiskGrouping && !isNoIntroGame;

        var releaseGroups = new Dictionary<string, List<ProcessItem>>(StringComparer.Ordinal);
        var releaseEditionKeys = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var gItem in groupItems)
        {
            var relKey = _filterService.GetReleaseKey(gItem.Parsed, smartMultidisk: smartMulti);
            var edKey = _filterService.GetEditionKey(gItem.Parsed, smartMultidisk: smartMulti);
            if (!releaseGroups.TryGetValue(relKey, out var rItems))
            {
                rItems = [];
                releaseGroups[relKey] = rItems;
                releaseEditionKeys[relKey] = edKey;
            }
            rItems.Add(gItem);
        }

        // Also for No-Intro / Redump, whose releases borrow the disc they lack from another pressing of their edition; the
        // multi-disk evaluation keys them, as here, without the smart TOSEC key
        var borrowedByRelease = new Dictionary<string, HashSet<ProcessItem>>(StringComparer.Ordinal);
        if (_config.Filters.SmartMultidiskGrouping)
        {
            // Clean data disks that the multi-disk evaluation found to complete a release compete with it
            foreach (var (rkey, rItems) in releaseGroups)
            {
                if (multiDiskResult.BorrowedCleanDisks.TryGetValue(rkey, out var borrowed))
                {
                    foreach (var cleanDisk in borrowed)
                    {
                        if (!rItems.Contains(cleanDisk))
                        {
                            rItems.Add(cleanDisk);
                            if (!borrowedByRelease.TryGetValue(rkey, out var added))
                            {
                                added = new HashSet<ProcessItem>(ReferenceEqualityComparer.Instance);
                                borrowedByRelease[rkey] = added;
                            }
                            added.Add(cleanDisk);
                        }
                    }
                }
            }
        }

        var rankedReleases = new List<RankedRelease>();
        foreach (var (relKey, relItems) in releaseGroups)
        {
            relItems.Sort((x, y) => GetDiskSortKey(x).CompareTo(GetDiskSortKey(y)));
            var editionKey = releaseEditionKeys[relKey];
            rankedReleases.Add(BuildRankedRelease(
                relKey,
                editionKey,
                relItems,
                knownSides: multiDiskResult.EditionSides.Of(editionKey),
                borrowed: borrowedByRelease.GetValueOrDefault(relKey)));
        }

        ResolveRankedReleases(groupItems, rankedReleases, multiDiskResult, isNoIntroGame);
    }

    /// <summary>
    /// Rank of the country of a release in the priority countries. A TOSEC release without a country nor a language,
    /// most often the original release of a European publisher, ranks as World (<c>WO</c>) when the list holds it: it
    /// had no rank, so that any listed country beat it, even the last one (the Archipelagos of Logotron lost to the
    /// <c>(US)</c> one of Fanfare). Without <c>WO</c> in the list, it keeps no rank.
    /// </summary>
    private int? CountryRankOf(ParsedRomName sample)
    {
        var countries = _config.Filters.PriorityCountries;
        if (countries.Count == 0)
        {
            return null;
        }

        if (_filterService.GetCountryPriorityRank(sample, countries) is { } rank)
        {
            return rank;
        }

        if (!CountsAsWorld(sample))
        {
            return null;
        }

        var world = countries.FindIndex(c => string.Equals(c?.Trim(), "WO", StringComparison.OrdinalIgnoreCase));
        return world >= 0 ? world : null;
    }

    // A TOSEC release whose name gives neither a country nor a language
    private static bool CountsAsWorld(ParsedRomName sample) =>
        sample.Convention == NamingConvention.Tosec && sample.CountryCodes.Count == 0 && sample.LanguageCodes.Count == 0;

    /// <summary>
    /// A release as the cascade compares it, from its files (sorted by <see cref="GetDiskSortKey"/>, the first one giving
    /// its tags). With <paramref name="setOf"/>, a single dump of one medium of that release, compared with the other
    /// dumps of the medium: the completeness and the parent / clone status, which belong to the set, are those of the
    /// release, so that only what tells the dumps apart decides. A set holds a disk only with each side its edition
    /// names (<paramref name="knownSides"/>, <see cref="EditionSides"/>). The disks it borrows from another dump of its
    /// edition (<paramref name="borrowed"/>) complete it, but its tags and its names are those of its own files: a cracked
    /// release that borrows the clean side A it lacks, which sorts first, would otherwise rank as that clean dump.
    /// </summary>
    private RankedRelease BuildRankedRelease(
        string relKey,
        string editionKey,
        List<ProcessItem> relItems,
        RankedRelease? setOf = null,
        IReadOnlyDictionary<int, SortedSet<string>>? knownSides = null,
        IReadOnlySet<ProcessItem>? borrowed = null)
    {
        var ownItems = borrowed is null ? relItems : relItems.Where(it => !borrowed.Contains(it)).ToList();
        if (ownItems.Count == 0)
        {
            ownItems = relItems;
        }

        var sampleParsed = ownItems[0].Parsed;

        // The format of a release is that of its parsed name: with a DAT, the name the DAT gives the file, which the
        // sort writes (a file identified by its checksum may carry another extension in the source), otherwise the
        // name of the file or of the archive member. TiebreakApplicability relies on it to grey out the format
        // criteria of a DAT whose files all have one format
        var firstFileName = sampleParsed.RawFilename;

        var r = _config.Filters.PriorityLanguages.Count > 0
            ? _filterService.GetLanguagePriorityRank(sampleParsed, _config.Filters.PriorityLanguages)
            : null;
        var cRank = CountryRankOf(sampleParsed);

        var dumpRank = _filterService.GetDumpQualityRank(sampleParsed);
        var originalScore = _filterService.GetOriginalReleaseScore(sampleParsed);
        var verTuple = _filterService.ParseVersionTuple(_filterService.GetEffectiveVersion(sampleParsed));
        var revTuple = _filterService.ParseRevisionTuple(sampleParsed);
        var dateTuple = _filterService.ParseDateTuple(sampleParsed.Date);
        var videoStd = _filterService.GetEffectiveVideo(sampleParsed);
        var mediaCat = _filterService.GetMediaCategory(firstFileName);
        var mediaExt = _filterService.GetMediaExtension(firstFileName);
        var mediaFidelity = _filterService.GetMediaFormatFidelityScore(firstFileName, sampleParsed);
        var isMonolingual = !sampleParsed.IsMultilingual && sampleParsed.LanguageCodes.Count <= 1;
        var regionAffinity = _filterService.GetRegionLanguageAffinity(sampleParsed, _config.Filters.PriorityLanguages, r);
        var isParent = setOf?.IsParent ?? (IsParentRelease(relItems) ? 1 : 0);

        int completeness;
        SetMedia? media = null;
        if (setOf is not null)
        {
            completeness = setOf.Completeness;
        }
        else if (sampleParsed.IsMultiMedia && knownSides is not null)
        {
            // The disks held whole, or the sides of a single disk: a set whose boot side only exists cracked is not complete
            media = EditionSides.Count(relItems, knownSides);
            completeness = media.Value.Found;
        }
        else if (sampleParsed.IsMultiMedia)
        {
            var partsFound = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var it in relItems)
            {
                var (partNum, _) = MultiDiskEvaluator.ExtractDiskPartInfo(it.Parsed);
                if (partNum.HasValue)
                {
                    partsFound.Add(partNum.Value.ToString(CultureInfo.InvariantCulture));
                }
                else
                {
                    var label = !string.IsNullOrEmpty(it.Parsed.MediaLabel) ? it.Parsed.MediaLabel : (it.Parsed.MediaType ?? string.Empty);
                    if (!string.IsNullOrEmpty(label))
                    {
                        partsFound.Add(label.ToLowerInvariant());
                    }
                }
            }
            completeness = partsFound.Count;
        }
        else
        {
            // A MAME set that lacks ROMs or disks ranks after a complete one
            completeness = relItems.Any(it => it.MameSet is { IsComplete: false }) ? 0 : 1;
        }

        static int EffectiveNameLen(ProcessItem it)
        {
            var fileName = Path.GetFileName(it.SourcePath);
            var cleaned = NeutralizedDiskRoleTagsRegex().Replace(fileName, string.Empty);
            return cleaned.Length;
        }

        var minNameLen = ownItems.Min(EffectiveNameLen);
        var firstName = ownItems.Select(it => Path.GetFileName(it.SourcePath)).OrderBy(n => n, StringComparer.Ordinal).First();

        return new RankedRelease
        {
            RelKey = relKey,
            EditionKey = editionKey,
            Items = relItems,
            Sample = sampleParsed,
            Rank = r,
            CountryRank = cRank,
            DumpRank = dumpRank,
            OriginalScore = originalScore,
            VerTuple = verTuple,
            RevTuple = revTuple,
            DateTuple = dateTuple,
            VideoStd = videoStd,
            MediaCat = mediaCat,
            MediaExt = mediaExt,
            MediaFidelity = mediaFidelity,
            IsMonolingual = isMonolingual,
            RegionAffinity = regionAffinity,
            IsParent = isParent,
            DriverRank = GetDriverRank(sampleParsed.Machine?.DriverStatus ?? sampleParsed.SoftwareSupport),
            AmigaRank = AmigaChipsets.GetAgaRank(sampleParsed),
            SpectrumRank = SpectrumMachines.GetRank(sampleParsed, _config.Filters.SpectrumTarget),
            RetroAchievementsGame = relItems.Select(it => it.Parsed.RetroAchievements?.Game).FirstOrDefault(game => game is not null),
            Completeness = completeness,
            Media = media,
            IsCompleteMultidisk = setOf?.IsCompleteMultidisk ?? 1,
            MinNameLen = minNameLen,
            FirstName = firstName
        };
    }

    private void ResolveRankedReleases(
        List<ProcessItem> groupItems,
        List<RankedRelease> rankedReleases,
        MultiDiskEvaluationResult multiDiskResult,
        bool isNoIntroGame)
    {
        MarkLaterLabelRereleases(rankedReleases);

        // Only floppies: a tape image holds the whole tape, whose sides are another way of dumping it (TOSEC ZX Spectrum:
        // the rule kept the sides of a re-release or of a Timex version in place of 480 original tapes)
        var multidiskMediaCats = rankedReleases
            .Where(rel => rel.MediaCat == FloppyMedia &&
                          rel.Completeness > 1 && rel.Completeness >= multiDiskResult.ReleaseTotals.GetValueOrDefault(rel.RelKey, 1))
            .Select(rel => rel.MediaCat)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var rel in rankedReleases)
        {
            // A set that lacks disks loses to a complete release, even when no other set is complete (a demo on one disk
            // beats a game whose first disk is missing); a release on one floppy loses to a complete set of floppies: it
            // is most often a repack of that set by a cracker (Amiga, C64), whose name does not say so. Measured on TOSEC
            // CPC, Amiga and C64 sets, a single disk otherwise replaced 360 sets, with repacks, HD installers and
            // compilations; a CP/M version of two disks (Super Monaco GP, CPC) is the price of the rule
            var totalExp = multiDiskResult.ReleaseTotals.GetValueOrDefault(rel.RelKey, 1);
            rel.ExpectedTotal = totalExp;
            var isMultidiskRelease = rel.Completeness > 1 || totalExp > 1;
            rel.IsCompleteMultidisk = isMultidiskRelease
                ? ((rel.Completeness > 1 && rel.Completeness >= totalExp) ? 1 : 0)
                : (multidiskMediaCats.Contains(rel.MediaCat) ? 0 : 1);

            // A MAME set that lacks ROMs or disks (a split clone without its parent) does not run by itself: it loses
            // to a complete set as soon as this criterion, so that 1G1R never keeps it in place of its parent
            if (rel.Items.Any(it => it.MameSet is { IsComplete: false }))
            {
                rel.IsCompleteMultidisk = 0;
            }
        }

        // Check for manual 1G1R override on this canonical game
        if (groupItems.Count > 0 && _config.Filters.Manual1G1RWinners.Count > 0)
        {
            var gameKeyStr = _filterService.SerializeCanonicalGameKey(groupItems[0].Parsed);
            if (_config.Filters.Manual1G1RWinners.TryGetValue(gameKeyStr, out var forcedName) && !string.IsNullOrEmpty(forcedName))
            {
                RankedRelease? forcedRel = null;
                ProcessItem? forcedItem = null;
                foreach (var rel in rankedReleases)
                {
                    foreach (var it in rel.Items)
                    {
                        var disp = !string.IsNullOrEmpty(it.ArchiveMember) ? it.ArchiveMember : Path.GetFileName(it.SourcePath);
                        if (disp == forcedName || it.TargetFilename == forcedName || Path.GetFileName(it.SourcePath) == forcedName)
                        {
                            forcedRel = rel;
                            forcedItem = it;
                            break;
                        }
                    }
                    if (forcedRel is not null) break;
                }

                if (forcedRel is not null && forcedItem is not null)
                {
                    forcedRel.Items.Sort((x, y) =>
                    {
                        var kx = GetDiskSortKey(x);
                        var ky = GetDiskSortKey(y);
                        var cmp = kx.DiskNum.CompareTo(ky.DiskNum);
                        if (cmp != 0) return cmp;
                        if ((cmp = string.CompareOrdinal(kx.Side, ky.Side)) != 0) return cmp;
                        var fx = ReferenceEquals(x, forcedItem) ? 0 : 1;
                        var fy = ReferenceEquals(y, forcedItem) ? 0 : 1;
                        if ((cmp = fx.CompareTo(fy)) != 0) return cmp;
                        if ((cmp = kx.NegCleanScore.CompareTo(ky.NegCleanScore)) != 0) return cmp;
                        if ((cmp = kx.NegVerified.CompareTo(ky.NegVerified)) != 0) return cmp;
                        if ((cmp = kx.NameLen.CompareTo(ky.NameLen)) != 0) return cmp;
                        return string.CompareOrdinal(kx.Name, ky.Name);
                    });

                    if (!forcedItem.IsMultiMedia || MultiDiskEvaluator.ExtractDiskNumber(forcedItem.Parsed) is 0 or 1)
                    {
                        forcedRel.FirstName = !string.IsNullOrEmpty(forcedItem.ArchiveMember)
                            ? forcedItem.ArchiveMember
                            : Path.GetFileName(forcedItem.SourcePath);
                    }

                    ApplyWinner(forcedRel, rankedReleases, groupItems, isManualOverride: true, forcedItem);
                    return;
                }
            }
        }

        var requireCompleteMulti = isNoIntroGame
            ? _config.Filters.NoIntroCompleteMultimediaSetsOnly == true
            : _config.Filters.CompleteMultidiskSetsOnly;

        var candidateReleases = requireCompleteMulti
            ? rankedReleases.Where(rel => rel.Completeness >= multiDiskResult.ReleaseTotals.GetValueOrDefault(rel.RelKey, 1)).ToList()
            : rankedReleases.ToList();

        // With complete sets only, a game none of whose releases is complete is excluded for that, before the languages,
        // the countries and their fallbacks. A file its DAT game calls a disk of a set, whose name gives no disk number
        // ("(disc 1 of 4) (alt)", "Wingding Mix (19xx)(Disk 1 of 2)", read as its publisher), escapes the multi-disk
        // evaluation, which only counts numbered disks: it was excluded as having "no release in the priority languages",
        // which found none left, or kept by their fallback (3 games of the TOSEC DATs of a user, about 50 of the pack)
        if (requireCompleteMulti && candidateReleases.Count == 0 && rankedReleases.Count > 0)
        {
            ExcludeIncompleteReleases(rankedReleases);
            return;
        }

        var hasPrioLangs = _config.Filters.PriorityLanguages.Count > 0;
        var hasPrioCountries = _config.Filters.PriorityCountries.Count > 0;
        var prioCountriesUpper = _config.Filters.PriorityCountries
            .Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => c.Trim().ToUpperInvariant())
            .ToHashSet(StringComparer.Ordinal);
        var allowUntaggedTosecCountry = prioCountriesUpper.Overlaps(["WO", "EU", "US", "GB", "UK"]);

        bool IsCountryAdmissible(RankedRelease rel)
        {
            if (rel.CountryRank.HasValue) return true;
            var sample = rel.Sample;
            return allowUntaggedTosecCountry &&
                   sample.Convention == NamingConvention.Tosec &&
                   sample.CountryCodes.Count == 0 &&
                   sample.LanguageCodes.Count == 0;
        }

        var isCountryFirstOrder = _isCountryFirstOrder[TiebreakOrder.OrderConventionOf(
            rankedReleases.Count > 0 ? rankedReleases[0].Sample.Convention : NamingConvention.Tosec)];
        var countryFirst = (isCountryFirstOrder && hasPrioCountries) ||
                           (hasPrioCountries && !hasPrioLangs);

        if (countryFirst)
        {
            if (hasPrioLangs && !_config.Filters.FallbackUnmatchedLanguages)
            {
                var langMatching = candidateReleases.Where(rel => rel.Rank.HasValue).ToList();
                if (langMatching.Count == 0)
                {
                    ExcludeAllReleases(rankedReleases, LocalizedMessage.Create("reason.no_version_in_priority_languages"));
                    return;
                }
                candidateReleases = langMatching;
            }

            var validReleases = candidateReleases.Where(IsCountryAdmissible).ToList();
            if (validReleases.Count > 0)
            {
                validReleases.Sort(CompareReleaseOrder);
                ApplyWinner(validReleases[0], rankedReleases, groupItems);
            }
            else if (!_config.Filters.FallbackUnmatchedCountries)
            {
                ExcludeAllReleases(rankedReleases, LocalizedMessage.Create("reason.no_version_in_priority_countries"));
            }
            else
            {
                var fallbackPool = candidateReleases.Count > 0 ? candidateReleases : rankedReleases;
                if (fallbackPool.Count > 0)
                {
                    fallbackPool.Sort(CompareReleaseOrder);
                    ApplyWinner(fallbackPool[0], rankedReleases, groupItems);
                }
            }
        }
        else
        {
            if (_config.Filters.FilterCountries && hasPrioCountries && !_config.Filters.FallbackUnmatchedCountries)
            {
                var countryMatching = candidateReleases.Where(IsCountryAdmissible).ToList();
                if (countryMatching.Count == 0)
                {
                    ExcludeAllReleases(rankedReleases, LocalizedMessage.Create("reason.no_version_in_priority_countries"));
                    return;
                }
                candidateReleases = countryMatching;
            }

            var validReleases = candidateReleases.Where(rel => rel.Rank.HasValue).ToList();
            if (validReleases.Count > 0)
            {
                // The cascade ranks every release in a priority language: with the language first (the default order),
                // the best language wins; a criterion placed above the language by the user decides first
                validReleases.Sort(CompareReleaseOrder);
                ApplyWinner(validReleases[0], rankedReleases, groupItems);
            }
            else if (!_config.Filters.FallbackUnmatchedLanguages)
            {
                ExcludeAllReleases(rankedReleases, LocalizedMessage.Create("reason.no_version_in_priority_languages"));
            }
            else
            {
                var fallbackPool = candidateReleases.Count > 0 ? candidateReleases : rankedReleases;
                if (_config.Filters.FilterCountries && hasPrioCountries)
                {
                    var countryMatching = fallbackPool.Where(rel => rel.CountryRank.HasValue).ToList();
                    if (countryMatching.Count > 0)
                    {
                        fallbackPool = countryMatching;
                    }
                }

                if (fallbackPool.Count > 0)
                {
                    fallbackPool.Sort(CompareReleaseOrder);
                    ApplyWinner(fallbackPool[0], rankedReleases, groupItems);
                }
            }
        }
    }

    // Every release of a game left out by the complete sets option, each with what it lacks (ResolveRankedReleases)
    private static void ExcludeIncompleteReleases(IEnumerable<RankedRelease> rankedReleases)
    {
        foreach (var rel in rankedReleases)
        {
            ExcludeAllReleases([rel], DescribeIncompleteSetOf(rel));
        }
    }

    /// <summary>
    /// What an incomplete release lacks, without a winner to compare it with: the ROMs of a MAME set, the sides or the
    /// disks of a set, or, when its name gives no disk number its DAT game says it has, that number
    /// (<c>reason.multidisk_without_number</c>) rather than "0/1 disks found".
    /// </summary>
    private static LocalizedMessage DescribeIncompleteSetOf(RankedRelease release) =>
        release.Items.Select(it => it.MameSet).FirstOrDefault(set => set is { IsComplete: false }) is { } mameSet
            ? ReleaseSelector.DescribeIncompleteSet(mameSet)
            : release.Media is { } media
                ? MultiDiskEvaluator.DescribeIncompleteSet(release.Sample.Title, media, Math.Max(release.ExpectedTotal, 1))
                : release.Completeness > 0 || release.ExpectedTotal > 1
                    ? LocalizedMessage.Create(
                        "reason.incomplete_multidisk_set",
                        ("game", release.Sample.Title),
                        ("found", release.Completeness),
                        ("total", release.ExpectedTotal))
                    : LocalizedMessage.Create("reason.multidisk_without_number");

    private static void ExcludeAllReleases(IEnumerable<RankedRelease> rankedReleases, LocalizedMessage reason)
    {
        foreach (var rel in rankedReleases)
        {
            foreach (var it in rel.Items)
            {
                if (it.Is1G1RWinner) continue;
                it.Status = FileStatus.Excluded;
                it.StatusReason = reason;
            }
        }
    }

    private void ApplyWinner(
        RankedRelease winningRelease,
        IReadOnlyList<RankedRelease> rankedReleases,
        IReadOnlyList<ProcessItem> groupItems,
        bool isManualOverride = false,
        ProcessItem? forcedItem = null)
    {
        // One file per medium of the winning release (a disk, a side of a disk): the smart
        // multi-disk key gathers the cracked and the hacked dumps of a disk, of which the cascade keeps the best
        var keptItems = new List<ProcessItem>();
        foreach (var slot in winningRelease.Items.GroupBy(MultiDiskEvaluator.MediaSlotKey, StringComparer.OrdinalIgnoreCase))
        {
            var dumps = slot.ToList();
            var kept = dumps.Count == 1 ? dumps[0] : ApplySlotWinner(winningRelease, dumps, isManualOverride, forcedItem);
            kept.Is1G1RWinner = true;
            kept.Status = FileStatus.Valid;
            kept.StatusReason = isManualOverride
                ? LocalizedMessage.Create(ManualWinnerReason)
                : LocalizedMessage.Create("reason.1g1r_winner");
            keptItems.Add(kept);
        }

        var winningName = WinningNameOf(winningRelease, keptItems);

        foreach (var rel in rankedReleases)
        {
            if (ReferenceEquals(rel, winningRelease))
            {
                continue;
            }

            var decisive = isManualOverride ? TiebreakCriterion.None : FindDecisiveCriterion(winningRelease, rel);
            var reasonDetail = isManualOverride
                ? LocalizedMessage.Create("reason.1g1r_reason_manual")
                : FormatTiebreak(decisive, winningRelease, rel);

            foreach (var it in rel.Items)
            {
                if (it.Is1G1RWinner)
                {
                    continue;
                }

                it.Status = FileStatus.Excluded;
                it.Is1G1RWinner = false;
                it.WinnerReference = winningName;
                it.EliminationDetail = reasonDetail;
                it.EliminatedBy = decisive;
                it.StatusReason = LocalizedMessage.Create("reason.1g1r_discarded", ("winner", winningName), ("reason", reasonDetail));
            }
        }

        foreach (var it in groupItems)
        {
            if (!it.Is1G1RWinner && it.Status == FileStatus.Valid)
            {
                it.Status = FileStatus.Excluded;
                it.Is1G1RWinner = false;
                it.WinnerReference = winningName;
                if (it.StatusReason is null)
                {
                    it.StatusReason = LocalizedMessage.Create("reason.1g1r_discarded", ("winner", winningName), ("reason", string.Empty));
                }
            }
        }
    }

    /// <summary>
    /// The name the discarded releases give as the winner, as the sort writes it (<see cref="ProcessItem.WrittenName"/>):
    /// that of the file of the first name of the winning release when it is written, otherwise (another dump of its
    /// medium kept in its place) the first of the files kept.
    /// </summary>
    private static string WinningNameOf(RankedRelease winningRelease, List<ProcessItem> keptItems)
    {
        var firstName = winningRelease.FirstName;
        var first = keptItems.FirstOrDefault(it => Path.GetFileName(it.SourcePath) == firstName || it.ArchiveMember == firstName);
        return first?.WrittenName ?? keptItems.Select(it => it.WrittenName).Order(StringComparer.Ordinal).First();
    }

    /// <summary>
    /// Keeps one of several dumps of one medium of <paramref name="release"/>, the forced file when it is one of them,
    /// otherwise the best by the cascade, each dump ranked as a release of its own file
    /// (<see cref="BuildRankedRelease"/> with <c>setOf</c>). The others become duplicates that name the dump kept and
    /// the criterion that decided, as a discarded release does.
    /// </summary>
    /// <returns>The dump kept.</returns>
    private ProcessItem ApplySlotWinner(RankedRelease release, List<ProcessItem> dumps, bool isManualOverride, ProcessItem? forcedItem)
    {
        var ranked = dumps
            .Select((it, index) => (Item: it, Index: index, Release: BuildRankedRelease(release.RelKey, release.EditionKey, [it], setOf: release)))
            .ToList();

        // The file order breaks the last ties (two members of one archive have the same file name)
        ranked.Sort((a, b) => CompareReleaseOrder(a.Release, b.Release) is var cmp and not 0 ? cmp : a.Index.CompareTo(b.Index));

        var keptIndex = forcedItem is null ? 0 : Math.Max(0, ranked.FindIndex(r => ReferenceEquals(r.Item, forcedItem)));
        var kept = ranked[keptIndex];
        var forced = isManualOverride && ReferenceEquals(kept.Item, forcedItem);

        foreach (var (it, _, rel) in ranked)
        {
            if (ReferenceEquals(it, kept.Item))
            {
                continue;
            }

            var decisive = forced ? TiebreakCriterion.None : FindDecisiveCriterion(kept.Release, rel);

            // When nothing in the names tells the dumps apart and they are the same file, the duplicate says so rather
            // than how the name decided (a TOSEC DAT that dropped a disk identical to another one identifies it as that disk)
            var sameContent = (decisive is TiebreakCriterion.Name or TiebreakCriterion.None) && HaveSameContent(kept.Item, it);
            var detail = forced ? LocalizedMessage.Create("reason.1g1r_reason_manual")
                : sameContent ? LocalizedMessage.Create("reason.1g1r_reason_identical_content")
                : FormatTiebreak(decisive, kept.Release, rel);

            it.Status = FileStatus.Duplicate;
            it.Is1G1RWinner = false;
            it.WinnerReference = kept.Item.WrittenName;
            it.EliminationDetail = detail;
            it.EliminatedBy = decisive;
            it.StatusReason = LocalizedMessage.Create("reason.duplicate_1g1r", ("winner", kept.Item.WrittenName), ("reason", detail));
        }

        return kept.Item;
    }

    private static bool HaveSameContent(ProcessItem a, ProcessItem b) =>
        !string.IsNullOrEmpty(a.Crc32) &&
        string.Equals(a.Crc32, b.Crc32, StringComparison.OrdinalIgnoreCase) &&
        a.FileSize == b.FileSize;

    /// <summary>
    /// Explains why <paramref name="winner"/> was kept over <paramref name="loser"/>. The decisive criterion is the
    /// first one of the cascade on which the winner is strictly better: the loser can be better on an earlier one
    /// when the country or language filters left it out of the candidates.
    /// </summary>
    public LocalizedMessage Explain1G1RTiebreak(RankedRelease winner, RankedRelease loser) =>
        FormatTiebreak(FindDecisiveCriterion(winner, loser), winner, loser);

    /// <summary>First criterion of the cascade on which <paramref name="winner"/> is strictly better than <paramref name="loser"/>.</summary>
    private TiebreakCriterion FindDecisiveCriterion(RankedRelease winner, RankedRelease loser)
    {
        foreach (var (criterion, compare) in CascadeOf(winner, loser))
        {
            if (compare(winner, loser) < 0)
            {
                return criterion;
            }
        }

        return TiebreakCriterion.None;
    }

    private LocalizedMessage FormatTiebreak(TiebreakCriterion criterion, RankedRelease winner, RankedRelease loser)
    {
        var filters = _config.Filters;
        switch (criterion)
        {
            case TiebreakCriterion.LanguageRank:
                return FormatLanguageTiebreak(winner, loser, filters);

            case TiebreakCriterion.CountryRank:
                return FormatCountryTiebreak(winner, loser, filters);

            case TiebreakCriterion.CompleteMultidiskSet:
                // A complete set that is also a better dump or the original release is explained by it
                if (winner.DumpRank > loser.DumpRank)
                {
                    return FormatGoodDumpTiebreak(loser);
                }

                if (winner.OriginalScore > loser.OriginalScore)
                {
                    return FormatOriginalReleaseTiebreak(winner, loser);
                }

                return loser.Items.Select(it => it.MameSet).FirstOrDefault(set => set is { IsComplete: false }) is { } incompleteMameSet
                    ? ReleaseSelector.DescribeIncompleteSet(incompleteMameSet)
                    : DescribeIncompleteRelease(winner, loser);

            case TiebreakCriterion.AmigaChipset:
                return LocalizedMessage.Create(
                    "reason.1g1r_reason_amiga_chipset",
                    ("w_chipset", AmigaChipsets.DescribeForAga(winner.Sample)),
                    ("l_chipset", AmigaChipsets.DescribeForAga(loser.Sample)));

            case TiebreakCriterion.SpectrumMachine:
                return LocalizedMessage.Create(
                    "reason.1g1r_reason_spectrum_machine",
                    ("w_machine", SpectrumMachines.Describe(winner.Sample)),
                    ("l_machine", SpectrumMachines.Describe(loser.Sample)),
                    ("target", filters.SpectrumTarget.ToMessage()));

            case TiebreakCriterion.GoodDump:
                return FormatGoodDumpTiebreak(loser);

            case TiebreakCriterion.OriginalRelease:
                return FormatOriginalReleaseTiebreak(winner, loser);

            case TiebreakCriterion.RetroAchievements:
                return LocalizedMessage.Create(
                    "reason.1g1r_reason_retroachievements",
                    ("game", winner.RetroAchievementsGame?.Title ?? string.Empty),
                    ("id", winner.RetroAchievementsGame?.Id ?? 0));

            case TiebreakCriterion.DriverStatus:
                return LocalizedMessage.Create(
                    "reason.1g1r_reason_driver",
                    ("w_status", DriverStatusMessage(winner)),
                    ("l_status", DriverStatusMessage(loser)));

            case TiebreakCriterion.VideoStandard:
                return LocalizedMessage.Create("reason.1g1r_reason_video", ("video", filters.PreferredVideo.ToConfigString().ToUpperInvariant()));

            case TiebreakCriterion.PreferredMediaType:
                object mediaLabel = filters.PreferredMediaType switch
                {
                    MediaPreference.Floppy => (object)LocalizedMessage.Create("media.floppy"),
                    MediaPreference.Tape => LocalizedMessage.Create("media.tape"),
                    MediaPreference.Cartridge => LocalizedMessage.Create("media.cartridge"),
                    MediaPreference.Cd => LocalizedMessage.Create("media.cd"),
                    MediaPreference.Hd => LocalizedMessage.Create("media.hd"),
                    _ => filters.PreferredMediaType.ToConfigString()
                };
                return LocalizedMessage.Create("reason.1g1r_reason_media", ("media", mediaLabel));

            case TiebreakCriterion.MediaFidelity:
                object wExt = !string.IsNullOrEmpty(winner.MediaExt) ? winner.MediaExt : LocalizedMessage.Create("desc.main_version");
                object lExt = !string.IsNullOrEmpty(loser.MediaExt) ? loser.MediaExt : LocalizedMessage.Create("desc.secondary_version");
                return LocalizedMessage.Create("reason.1g1r_reason_media_fidelity", ("w_ext", wExt), ("l_ext", lExt));

            case TiebreakCriterion.LanguageCount:
                return filters.PreferMonolingual
                    ? LocalizedMessage.Create("reason.1g1r_reason_monolingual")
                    : LocalizedMessage.Create("reason.1g1r_reason_multilingual");

            case TiebreakCriterion.RegionAffinity:
                object wRegion = !string.IsNullOrEmpty(winner.Sample.Country) ? winner.Sample.Country : LocalizedMessage.Create("desc.main_region");
                return LocalizedMessage.Create("reason.1g1r_reason_region", ("region", wRegion));

            case TiebreakCriterion.Version:
                return LocalizedMessage.Create("reason.1g1r_reason_version", ("w_ver", DescribeVersion(winner)), ("l_ver", DescribeVersion(loser)));

            case TiebreakCriterion.Revision:
                return LocalizedMessage.Create("reason.1g1r_reason_rev");

            case TiebreakCriterion.Date:
                var wDate = !string.IsNullOrEmpty(winner.Sample.Date) ? winner.Sample.Date : "?";
                return LocalizedMessage.Create("reason.1g1r_reason_date", ("w_date", wDate));

            case TiebreakCriterion.Completeness:
                return loser.Items.Select(it => it.MameSet).FirstOrDefault(set => set is { IsComplete: false }) is { } incompleteSet
                    ? ReleaseSelector.DescribeIncompleteSet(incompleteSet)
                    : DescribeIncompleteRelease(winner, loser);

            case TiebreakCriterion.ParentClone:
                return LocalizedMessage.Create("reason.1g1r_reason_parent");

            case TiebreakCriterion.Name:
                // The last tiebreak of the cascade: the shortest name, then the first in the ordinal order
                return winner.MinNameLen < loser.MinNameLen
                    ? LocalizedMessage.Create("reason.1g1r_reason_shorter_name")
                    : LocalizedMessage.Create("reason.1g1r_reason_first_name");

            default:
                // No difference at all, the name included (the same file name in two archives or two sources): the
                // first file found
                return LocalizedMessage.Create("reason.1g1r_reason_no_difference");
        }
    }

    /// <summary>
    /// Why a set lost to a more complete one: the side a disk of a TOSEC set lacks, or the disks it holds.
    /// </summary>
    private static LocalizedMessage DescribeIncompleteRelease(RankedRelease winner, RankedRelease loser)
    {
        // A release on one disk is a whole game: it lost to a complete set of its media, it is not a set that lacks a
        // disk (it was said "Incomplete multi-disk set (1/2 disks found)")
        if (loser.ExpectedTotal <= 1 && loser.Completeness <= 1 && loser.Media is null && winner.Completeness > 1)
        {
            return LocalizedMessage.Create("reason.1g1r_reason_complete_set_over_single", ("total", winner.Completeness));
        }

        // A complete set that lost to a complete set of more disks (the completeness criterion): it lacks nothing (it
        // was said "Incomplete multi-disk set (2/2 disks found)", a 2-disk version of The Kristal against the 4 disks)
        if (loser.ExpectedTotal > 1 && loser.Completeness >= loser.ExpectedTotal)
        {
            return LocalizedMessage.Create(
                "reason.1g1r_reason_more_disks",
                ("w_total", winner.Completeness),
                ("l_total", loser.Completeness));
        }

        // The disks the loser lacks out of its own set: the winner may hold another number of disks, or one only (an
        // incomplete set that loses to a single disk was said to hold "1/1" disks). A set whose total is unknown is
        // measured against the winner
        var total = loser.ExpectedTotal > 1 ? loser.ExpectedTotal : Math.Max(winner.Completeness, loser.Completeness);
        return loser.Media is { } media
            ? MultiDiskEvaluator.DescribeIncompleteSet(loser.Sample.Title, media, total)
            : LocalizedMessage.Create("reason.incomplete_multidisk_set", ("found", loser.Completeness), ("total", total));
    }

    private static LocalizedMessage FormatGoodDumpTiebreak(RankedRelease loser) =>
        loser.DumpRank < 2
            ? LocalizedMessage.Create("reason.1g1r_reason_good_dump")
            : LocalizedMessage.Create("reason.1g1r_reason_verified_dump");

    /// <summary>
    /// Marks the TOSEC releases of a label that only re-released the games of others
    /// (<see cref="TosecWorkSplitter.ReissueOnlyLabels"/>) later than the first dated release of another known publisher
    /// (<see cref="RankedRelease.IsLaterLabelRerelease"/>), among the releases ranked together: a value of each release,
    /// so that the cascade compares the same way whatever the order of the releases. A release of the same year as the
    /// original keeps its rank, as every release of the labels that also published games of their own.
    /// </summary>
    private static void MarkLaterLabelRereleases(IReadOnlyList<RankedRelease> releases)
    {
        static bool IsTosec(RankedRelease release) => release.Sample.Convention == NamingConvention.Tosec;
        static bool IsKnown(RankedRelease release) => release.Sample.Publisher.Trim() is { Length: > 0 } publisher && publisher != "-";

        var originalYears = releases
            .Where(release => IsTosec(release) && IsKnown(release) && release.DateTuple.Year > 0
                              && !TosecWorkSplitter.IsReissueOnlyLabel(release.Sample.Publisher))
            .Select(release => release.DateTuple.Year)
            .ToList();
        var firstOriginal = originalYears.Count > 0 ? originalYears.Min() : (int?)null;

        foreach (var release in releases)
        {
            release.IsLaterLabelRerelease = firstOriginal is { } year
                && IsTosec(release)
                && release.DateTuple.Year > year
                && TosecWorkSplitter.IsReissueOnlyLabel(release.Sample.Publisher);
        }
    }

    private LocalizedMessage FormatOriginalReleaseTiebreak(RankedRelease winner, RankedRelease loser)
    {
        // The original of a game over a label's later re-release: the label is named
        if (winner.OriginalScore == loser.OriginalScore && loser.IsLaterLabelRerelease && !winner.IsLaterLabelRerelease)
        {
            return LocalizedMessage.Create("reason.1g1r_reason_original_over_rerelease", ("tag", loser.Sample.Publisher.Trim()));
        }

        var isOriginal = _filterService.IsUnmodifiedRelease(winner.Sample);
        if (!winner.Sample.IsRerelease && loser.Sample.IsRerelease && isOriginal)
        {
            return LocalizedMessage.Create("reason.1g1r_reason_original_over_rerelease", ("tag", loser.Sample.RereleaseTag ?? "Re-release"));
        }

        return isOriginal
            ? LocalizedMessage.Create("reason.1g1r_reason_clean")
            : LocalizedMessage.Create("reason.1g1r_reason_less_modified");
    }

    private LocalizedMessage FormatCountryTiebreak(RankedRelease winner, RankedRelease loser, FilterConfig config)
    {
        // A release without a country ranks as World: said so, rather than a WO its name does not give
        if (winner.CountryRank.HasValue && CountsAsWorld(winner.Sample))
        {
            // A loser outside the list may give no country at all (a language only, "(de-en)"): it is named as such,
            // rather than by an empty country
            var loserCountry = CountryOf(loser, config);
            return string.IsNullOrEmpty(loserCountry)
                ? LocalizedMessage.Create("reason.1g1r_reason_world_over_unranked")
                : LocalizedMessage.Create("reason.1g1r_reason_world_over_country", ("l_country", loserCountry));
        }

        // The winner of this criterion always holds a rank, hence a priority country: w_country is never empty
        if (loser.CountryRank.HasValue && CountsAsWorld(loser.Sample))
        {
            return LocalizedMessage.Create("reason.1g1r_reason_country_over_world", ("w_country", CountryOf(winner, config)));
        }

        object wCountry = winner.CountryRank.HasValue && winner.CountryRank.Value >= 0 && winner.CountryRank.Value < config.PriorityCountries.Count
            ? config.PriorityCountries[winner.CountryRank.Value].ToUpperInvariant()
            : (!string.IsNullOrEmpty(winner.Sample.Country) ? winner.Sample.Country : LocalizedMessage.Create("desc.main_region"));
        var lCountry = loser.CountryRank.HasValue && loser.CountryRank.Value >= 0 && loser.CountryRank.Value < config.PriorityCountries.Count
            ? config.PriorityCountries[loser.CountryRank.Value].ToUpperInvariant()
            : (loser.Sample.Country ?? string.Empty);

        return !string.IsNullOrEmpty(lCountry)
            ? LocalizedMessage.Create("reason.1g1r_reason_country_priority", ("w_country", wCountry), ("l_country", lCountry))
            : LocalizedMessage.Create("reason.1g1r_reason_region", ("region", wCountry));
    }

    // The priority country a release matched, otherwise its own
    private static string CountryOf(RankedRelease release, FilterConfig config) =>
        release.CountryRank is { } rank && rank >= 0 && rank < config.PriorityCountries.Count
            ? config.PriorityCountries[rank].ToUpperInvariant()
            : release.Sample.Country ?? string.Empty;

    private LocalizedMessage FormatLanguageTiebreak(RankedRelease winner, RankedRelease loser, FilterConfig config)
    {
        var wLang = winner.Rank.HasValue && winner.Rank.Value >= 0 && winner.Rank.Value < config.PriorityLanguages.Count
            ? config.PriorityLanguages[winner.Rank.Value].ToUpperInvariant()
            : (!string.IsNullOrEmpty(winner.Sample.Language) ? winner.Sample.Language.ToUpperInvariant() : "?");
        object lLang = loser.Rank.HasValue && loser.Rank.Value >= 0 && loser.Rank.Value < config.PriorityLanguages.Count
            ? config.PriorityLanguages[loser.Rank.Value].ToUpperInvariant()
            : (!string.IsNullOrEmpty(loser.Sample.Language) ? loser.Sample.Language.ToUpperInvariant() : LocalizedMessage.Create("desc.other_language"));

        return LocalizedMessage.Create("reason.1g1r_reason_lang", ("w_lang", wLang), ("l_lang", lLang));
    }
}
