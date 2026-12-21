using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// The 1G1R across the DATs of a lot that a frontend gathers in the folder of a platform
/// (<see cref="SortConfig.OneGameOneRomPerPlatform"/>), once each DAT has selected its releases: the CAS, DSK and ROM
/// DATs of the MSX all go to <c>MSX</c>, the twelve genre DATs of the C64 to <c>C64</c>, and each kept its own copy of a
/// game. A game is the same game in two DATs of one convention when its key, without the DAT
/// (<see cref="ParsedRomName.DatKey"/>), is the same; the game a DAT kept, all its files, is then compared with the
/// games the others kept (<see cref="OneGameOneRomResolver.RankGamesOfDats"/>), and only the best one is written. A game
/// with a winner chosen by hand wins. DATs of different conventions sharing a folder (a No-Intro and a TOSEC DAT of a
/// system) keep their games: their names and criteria do not compare well. Only for a sort, its simulation, the
/// recalculation of a game and the choice of the files of a torrent, which a sort follows: the filtered DAT of the
/// catalog and its audit describe each DAT for itself.
/// </summary>
internal sealed class PlatformReleaseSelector
{
    /// <summary>Key of the reason of a game its DAT kept, and that another DAT of its platform gives.</summary>
    public const string OtherDatReason = "reason.1g1r_other_dat";

    private const char Separator = '\u001F';

    private readonly SortConfig _config;
    private readonly IRomFilterService _filterService;
    private readonly IFrontendPlatformService _frontends;
    private readonly DatCatalog _lot;
    private readonly OneGameOneRomResolver _resolver;
    private readonly Dictionary<string, int> _datOrder;

    public PlatformReleaseSelector(
        SortConfig config,
        IRomFilterService filterService,
        ILocalizationService i18n,
        IFrontendPlatformService frontends,
        DatCatalog lot)
    {
        _config = config;
        _filterService = filterService;
        _frontends = frontends;
        _lot = lot;
        _resolver = new OneGameOneRomResolver(config, filterService, i18n);
        _datOrder = lot.Dats!
            .Select((dat, index) => (dat.Name, index))
            .ToDictionary(pair => pair.Name, pair => pair.index, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Whether a run decides between the DATs of a platform: the option, a frontend, a lot and the 1G1R.</summary>
    public static bool Applies(SortConfig config, DatCatalog? catalog) =>
        config.OneGameOneRomPerPlatform
        && config.Frontend != FrontendTarget.None
        && catalog?.Dats is { Count: > 1 }
        && ReleaseSelector.Is1G1RActive(config.Filters);

    /// <summary>
    /// Key of the game of an item across the DATs of its platform: the folder of the platform, the convention of its DAT
    /// and its game key without the DAT; <c>null</c> for an item no DAT of the lot knows, a MAME set, a patched version,
    /// or a DAT the frontend gives no folder.
    /// </summary>
    public string? KeyOf(ProcessItem item)
    {
        if (item.DatName is null || item.IsPatchedVersion || item.MameSet is not null || !item.Parsed.IsConform
            || _lot.DatMemberFor(item.DatName) is not { } dat)
        {
            return null;
        }

        var convention = dat.Summary.Convention != NamingConvention.Auto ? dat.Summary.Convention : item.Parsed.Convention;
        if (_frontends.Destination(dat.Name, convention, _config.Frontend, item.Parsed).Folder is not { } folder)
        {
            return null;
        }

        var gameKey = _filterService.SerializeCanonicalGameKey(item.Parsed with { DatKey = null });
        return string.Concat(folder.ToLowerInvariant(), Separator, convention.ToString(), Separator, gameKey);
    }

    /// <summary>
    /// Keeps, of each game several DATs of a platform kept, the game of one DAT: the others are excluded, each file
    /// naming the game kept, its DAT and what decided.
    /// </summary>
    public void Apply(IEnumerable<ProcessItem> items)
    {
        // The kept files of each game of the platform, by DAT in the order of the lot
        var games = new Dictionary<string, SortedDictionary<int, List<ProcessItem>>>(StringComparer.Ordinal);
        foreach (var item in items)
        {
            if (item.Status != FileStatus.Valid || KeyOf(item) is not { } key)
            {
                continue;
            }

            if (!games.TryGetValue(key, out var byDat))
            {
                games[key] = byDat = [];
            }

            var order = _datOrder[item.DatName!];
            if (!byDat.TryGetValue(order, out var files))
            {
                byDat[order] = files = [];
            }

            files.Add(item);
        }

        foreach (var byDat in games.Values)
        {
            if (byDat.Count < 2)
            {
                continue;
            }

            var datGames = byDat.Values.ToList();
            var forced = datGames.FindIndex(game => game.Any(IsForcedWinner));
            var (winner, losers) = _resolver.RankGamesOfDats(datGames, forced < 0 ? null : forced);

            var kept = datGames[winner];
            var winnerName = kept
                .OrderBy(it => MultiDiskEvaluator.ExtractDiskNumber(it.Parsed))
                .ThenBy(it => MultiDiskEvaluator.ExtractSide(it.Parsed) ?? string.Empty, StringComparer.Ordinal)
                .First().WrittenName;
            for (var index = 0; index < datGames.Count; index++)
            {
                if (index == winner)
                {
                    continue;
                }

                var (criterion, detail) = losers[index];
                foreach (var item in datGames[index])
                {
                    item.Status = FileStatus.Excluded;
                    item.ReleaseStatus = FileStatus.Excluded;
                    item.Is1G1RWinner = false;
                    item.WinnerReference = winnerName;
                    item.EliminationDetail = detail;
                    item.EliminatedBy = criterion;
                    item.StatusReason = LocalizedMessage.Create(
                        OtherDatReason,
                        ("winner", winnerName),
                        ("dat", kept[0].DatName ?? string.Empty),
                        ("reason", detail));
                }
            }
        }
    }

    // A file chosen by hand as the winner of its game (of its DAT), as the 1G1R of its DAT found it
    private bool IsForcedWinner(ProcessItem item)
    {
        if (_config.Filters.Manual1G1RWinners.Count == 0
            || !_config.Filters.Manual1G1RWinners.TryGetValue(_filterService.SerializeCanonicalGameKey(item.Parsed), out var forcedName)
            || string.IsNullOrEmpty(forcedName))
        {
            return false;
        }

        var displayed = !string.IsNullOrEmpty(item.ArchiveMember) ? item.ArchiveMember : Path.GetFileName(item.SourcePath);
        return displayed == forcedName || item.TargetFilename == forcedName || Path.GetFileName(item.SourcePath) == forcedName;
    }
}
