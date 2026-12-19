using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// Matches the files of a torrent with the games of the DATs by their names, then says which files to download once the
/// releases of those games are selected. Only names and sizes are known, so a name is compared whole, case ignored,
/// never approximately. In order: <see cref="Match"/> for each DAT, <see cref="Decide"/> once every DAT is seen (a name
/// several DATs of a lot know is settled before anything is selected, so that no DAT chooses between releases that are
/// another's), <see cref="PresentGames"/> to select among the games the torrent holds, <see cref="Apply"/> for each DAT,
/// and <see cref="Complete"/>.
/// <para>It decides nothing a sort decides: the status and the reason of a file are those of the release of its game.</para>
/// </summary>
internal sealed class TorrentSelector
{
    private const string Rvz = ".rvz";
    private const string Chd = ".chd";

    // The files that hold a game whole, under its name: their size says nothing of the ROMs
    private static readonly HashSet<string> ContainerExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".zip", ".7z", ".rar", Chd, Rvz
    };

    private readonly TorrentFileList _torrent;
    private readonly bool _matchesChdByName;
    private readonly IOpticalCompanionService _opticalService;
    private readonly IGameKeyService _gameKeys;

    // Files by index in the torrent: by name, by name without extension (containers apart), by the folders of their path
    private readonly Dictionary<string, List<int>> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<int>> _containersByStem = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<int>> _othersByStem = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<int>> _byFolder = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<int, string> _datNames = [];
    private readonly List<Candidate>?[] _candidates;
    private readonly HashSet<string> _gameFolders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, Dictionary<string, HashSet<string>?>> _present = [];
    private readonly Dictionary<(int Dat, string Game), Verdict> _verdicts = new(GameComparer.Instance);
    private readonly List<TorrentMissingGame> _missing = [];

    public TorrentSelector(TorrentFileList torrent, SortConfig config, IOpticalCompanionService opticalService, IGameKeyService gameKeys)
    {
        _torrent = torrent;
        _matchesChdByName = config.MatchChdByName;
        _opticalService = opticalService;
        _gameKeys = gameKeys;
        _candidates = new List<Candidate>?[torrent.Files.Count];
        for (var index = 0; index < torrent.Files.Count; index++)
        {
            var file = torrent.Files[index];
            if (file.IsPadding || !file.HasUsablePath)
            {
                continue;
            }

            var name = file.Path[^1];
            Add(_byName, name, index);
            var isContainer = ContainerExtensions.Contains(Path.GetExtension(name));
            Add(isContainer ? _containersByStem : _othersByStem, Path.GetFileNameWithoutExtension(name), index);
            foreach (var folder in file.Path.SkipLast(1).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Add(_byFolder, folder, index);
            }
        }
    }

    /// <summary>A game of a DAT a file may be of. <paramref name="SizeMatches"/> is always true but for a file named as a ROM.</summary>
    private sealed record Candidate(int Dat, string Game, TorrentMatchRule Rule, bool SizeMatches = true, string? Rom = null);

    /// <summary>What the selection decided of a game.</summary>
    private sealed record Verdict(bool IsKept, LocalizedMessage? Reason, string? BetterVersion);

    /// <summary>Finds the files named after the games of a DAT (<paramref name="datIndex"/> its index in a lot, otherwise 0).</summary>
    public void Match(int datIndex, string datName, DatCatalog catalog, CancellationToken cancellationToken)
    {
        _datNames[datIndex] = datName;
        var hits = new Dictionary<int, List<Candidate>>();
        foreach (var game in catalog.Games)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var roms = game.Roms.Where(r => r.Status != DatRomStatus.NoDump && !r.IsDisk).ToList();
            if (roms.Count == 0)
            {
                continue;
            }

            foreach (var rom in roms)
            {
                foreach (var index in FilesOf(_byName, LeafOf(rom.Name)))
                {
                    Hit(hits, index, new Candidate(datIndex, game.Name, TorrentMatchRule.RomName, HasSizeOf(index, rom), rom.Name));
                }
            }

            foreach (var index in FilesOf(_containersByStem, game.Name))
            {
                Hit(hits, index, new Candidate(datIndex, game.Name, TorrentMatchRule.GameName));
            }

            // The name of the game with another extension than the DAT's (.smc for .sfc): its ROM when the size is the
            // same, since a sort reads the content alone; otherwise a file that goes with the game (.sbi)
            foreach (var index in FilesOf(_othersByStem, game.Name))
            {
                var rom = roms.Find(r => !_opticalService.IsDescriptor(Path.GetExtension(r.Name)) && HasSizeOf(index, r));
                Hit(hits, index, rom is not null
                    ? new Candidate(datIndex, game.Name, TorrentMatchRule.RomName, true, rom.Name)
                    : new Candidate(datIndex, game.Name, TorrentMatchRule.Companion));
            }

            foreach (var index in FilesOf(_byFolder, game.Name))
            {
                _gameFolders.Add(game.Name);
                Hit(hits, index, new Candidate(datIndex, game.Name, TorrentMatchRule.Folder));
            }
        }

        foreach (var (index, games) in hits)
        {
            if (Resolve(index, games) is { } candidate)
            {
                (_candidates[index] ??= []).Add(candidate);
            }
        }
    }

    /// <summary>
    /// The game of one DAT a file is of, by the first rule that designates one: a ROM name, the name of an archive, the
    /// deepest folder named as a game, then the name of a companion file. A ROM name several games share is settled by
    /// the folder only.
    /// </summary>
    private Candidate? Resolve(int index, List<Candidate> games)
    {
        var folders = games.Where(c => c.Rule == TorrentMatchRule.Folder).ToList();
        var folder = folders.Count == 0 ? null : folders.MaxBy(c => DepthOf(index, c.Game));

        var byRom = games.Where(c => c.Rule == TorrentMatchRule.RomName).ToList();
        var sharedByGames = byRom.Select(c => c.Game).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1;
        if (sharedByGames || (folder is not null && byRom.TrueForAll(c => !c.SizeMatches)))
        {
            byRom = folder is null ? [] : [.. byRom.Where(c => SameName(c.Game, folder.Game))];
        }

        return byRom.Find(c => c.SizeMatches)
            ?? byRom.FirstOrDefault()
            ?? games.Find(c => c.Rule == TorrentMatchRule.GameName)
            ?? folder
            ?? games.Find(c => c.Rule == TorrentMatchRule.Companion);
    }

    /// <summary>
    /// Settles the files that several DATs of a lot know, sets aside the games whose files have another size than the
    /// DAT's, and gathers the games the torrent holds.
    /// </summary>
    public void Decide()
    {
        foreach (var candidates in _candidates)
        {
            candidates?.Sort((a, b) => a.Dat.CompareTo(b.Dat));
            if (candidates is not null && candidates.Exists(c => c.Rule != TorrentMatchRule.Companion))
            {
                // Another DAT that only knows a game of this name does not claim the file
                candidates.RemoveAll(c => c.Rule == TorrentMatchRule.Companion);
            }
        }

        // Files of each folder that each DAT knows, counted before any file is settled
        var knownByFolder = new Dictionary<string, Dictionary<int, int>>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < _candidates.Length; index++)
        {
            foreach (var candidate in _candidates[index] ?? [])
            {
                if (candidate.Rule != TorrentMatchRule.Companion && candidate.SizeMatches)
                {
                    var folder = SetFolderOf(index);
                    if (!knownByFolder.TryGetValue(folder, out var counts))
                    {
                        knownByFolder[folder] = counts = [];
                    }

                    counts[candidate.Dat] = counts.GetValueOrDefault(candidate.Dat) + 1;
                }
            }
        }

        for (var index = 0; index < _candidates.Length; index++)
        {
            if (_candidates[index] is { Count: > 1 } candidates && candidates[0].Rule != TorrentMatchRule.Companion)
            {
                _candidates[index] = Settle(index, candidates, knownByFolder.GetValueOrDefault(SetFolderOf(index)));
            }
        }

        SetAsideOtherSizes();
        for (var index = 0; index < _candidates.Length; index++)
        {
            foreach (var candidate in _candidates[index] ?? [])
            {
                if (candidate.SizeMatches && candidate.Rule != TorrentMatchRule.Companion)
                {
                    AddPresent(candidate);
                }
            }
        }

        // A companion file never makes its game present: it only follows a game the torrent holds
        foreach (var candidates in _candidates)
        {
            candidates?.RemoveAll(c => c.Rule == TorrentMatchRule.Companion
                && _present.GetValueOrDefault(c.Dat)?.ContainsKey(c.Game) != true);
        }
    }

    /// <summary>
    /// The DATs a file several of them know may be of: those that give its size, then the one named as a folder of its
    /// path or as the torrent, then the one that knows the most files of its folder; several when nothing settles it.
    /// </summary>
    private List<Candidate> Settle(int index, List<Candidate> candidates, Dictionary<int, int>? knownInFolder)
    {
        var sized = candidates.Where(c => c is { Rule: TorrentMatchRule.RomName, SizeMatches: true }).ToList();
        if (sized.Count == 0)
        {
            // An archive known by name says more than a ROM of another size
            sized = candidates.Where(c => c.SizeMatches).ToList();
        }

        if (sized.Count > 0)
        {
            candidates = sized;
        }

        if (candidates.Count > 1)
        {
            foreach (var folder in _torrent.Files[index].Path.SkipLast(1).Reverse().Append(_torrent.Name))
            {
                // The whole name first: "(Headered)" and "(Headerless)" are two DATs of one platform
                var platform = FrontendPlatformService.NormalizeDatName(folder);
                var named = candidates.Where(c => SameName(_datNames[c.Dat], folder)).ToList();
                if (named.Count == 0)
                {
                    named = candidates.Where(c => SameName(FrontendPlatformService.NormalizeDatName(_datNames[c.Dat]), platform)).ToList();
                }

                if (named.Count > 0)
                {
                    candidates = named;
                    break;
                }
            }
        }

        if (candidates.Count > 1 && knownInFolder is not null)
        {
            var most = candidates.Max(c => knownInFolder.GetValueOrDefault(c.Dat));
            var first = candidates.Where(c => knownInFolder.GetValueOrDefault(c.Dat) == most).ToList();
            if (first.Count == 1)
            {
                candidates = first;
            }
        }

        return candidates;
    }

    /// <summary>
    /// A ROM that the torrent only holds with another size says that its game is another version than the DAT's: none of
    /// the loose files of that game is of the DAT (tracks without a valid descriptor, or the opposite, are of no use).
    /// An archive named as the game, whose content is unknown, stays.
    /// </summary>
    private void SetAsideOtherSizes()
    {
        var found = new HashSet<(int Dat, string Name)>(GameComparer.Instance);
        var differing = new List<Candidate>();
        foreach (var candidate in _candidates.Where(c => c is not null).SelectMany(c => c!).Where(c => c.Rom is not null))
        {
            if (candidate.SizeMatches)
            {
                found.Add((candidate.Dat, candidate.Game + "\n" + candidate.Rom));
            }
            else
            {
                differing.Add(candidate);
            }
        }

        var others = differing
            .Where(c => !found.Contains((c.Dat, c.Game + "\n" + c.Rom)))
            .Select(c => (c.Dat, c.Game))
            .ToHashSet(GameComparer.Instance);
        for (var index = 0; index < _candidates.Length; index++)
        {
            if (_candidates[index] is not { } candidates)
            {
                continue;
            }

            for (var i = 0; i < candidates.Count; i++)
            {
                if (candidates[i].Rule is TorrentMatchRule.RomName or TorrentMatchRule.Folder && others.Contains((candidates[i].Dat, candidates[i].Game)))
                {
                    candidates[i] = candidates[i] with { SizeMatches = false };
                }
            }

            if (candidates.Exists(c => c.SizeMatches))
            {
                candidates.RemoveAll(c => !c.SizeMatches);
            }
        }
    }

    private void AddPresent(Candidate candidate)
    {
        if (!_present.TryGetValue(candidate.Dat, out var games))
        {
            _present[candidate.Dat] = games = new Dictionary<string, HashSet<string>?>(StringComparer.OrdinalIgnoreCase);
        }

        // An archive, or the files of a folder under other names, stand for the whole game
        if (candidate.Rom is null)
        {
            games[candidate.Game] = null;
        }
        else if (!games.TryGetValue(candidate.Game, out var roms))
        {
            games[candidate.Game] = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { candidate.Rom };
        }
        else
        {
            roms?.Add(candidate.Rom);
        }
    }

    /// <summary>
    /// The games of a DAT the torrent holds, each with the ROMs found, or <c>null</c> when an archive stands for all of
    /// them; <c>null</c> for a DAT none of whose games is in the torrent, which has nothing to select.
    /// </summary>
    public IReadOnlyDictionary<string, HashSet<string>?>? PresentGames(int datIndex) => _present.GetValueOrDefault(datIndex);

    /// <summary>
    /// Takes what the selection decided of the games of a DAT: <paramref name="selected"/> among the games the torrent
    /// holds, which decides the files, and <paramref name="whole"/> among all those of the DAT, which tells the better
    /// versions and the games the torrent lacks.
    /// </summary>
    public void Apply(int datIndex, IReadOnlyList<ProcessItem> selected, IReadOnlyList<ProcessItem> whole)
    {
        var present = _present[datIndex];
        var wholeByGame = whole.Where(it => it.DatGameName is not null).ToLookup(it => it.DatGameName!, StringComparer.OrdinalIgnoreCase);
        var absentWinners = whole
            .Where(it => it.Status == FileStatus.Valid && it.DatGameName is { } game && !present.ContainsKey(game))
            .ToList();
        var absentNames = absentWinners.Select(it => it.WrittenName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var replaced = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in selected)
        {
            if (item.DatGameName is not { } game)
            {
                continue;
            }

            var isKept = item.Status == FileStatus.Valid;
            var outdone = isKept
                ? wholeByGame[game].FirstOrDefault(it => it.Status != FileStatus.Valid && it.WinnerReference is { } winner && absentNames.Contains(winner))
                : null;
            if (outdone is not null)
            {
                replaced.Add(_gameKeys.SerializeCanonicalGameKey(outdone.Parsed));
            }

            _verdicts[(datIndex, game)] = new Verdict(isKept, item.StatusReason, outdone?.WinnerReference);
        }

        // Every disk of a better version is told by the file chosen in its place, and is not a game the torrent lacks
        _missing.AddRange(absentWinners
            .Where(it => !replaced.Contains(_gameKeys.SerializeCanonicalGameKey(it.Parsed)))
            .Select(it => new TorrentMissingGame(_datNames[datIndex], it.DatGameName!, it.FileSize + it.RelatedItems.Sum(r => r.FileSize))));
    }

    public TorrentSelectionResult Complete()
    {
        var files = new List<TorrentFileChoice>(_torrent.Files.Count);
        for (var index = 0; index < _torrent.Files.Count; index++)
        {
            if (!_torrent.Files[index].IsPadding)
            {
                files.Add(Choose(_torrent.Files[index], _candidates[index] ?? []));
            }
        }

        var chosenTitles = files
            .Where(f => f.Status == TorrentFileStatus.Chosen)
            .Select(f => TitleOf(f.Game!))
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unknownTitles = files.Count(f => f.Status == TorrentFileStatus.Unknown
            && f.File.HasUsablePath
            && TitleOf(f.File.Path[^1]) is { } title
            && !chosenTitles.Contains(title));
        return new TorrentSelectionResult(_torrent, files, _missing, unknownTitles);
    }

    private TorrentFileChoice Choose(TorrentFile file, List<Candidate> candidates)
    {
        if (candidates.Count == 0)
        {
            return new TorrentFileChoice(file, TorrentFileStatus.Unknown);
        }

        if (!candidates[0].SizeMatches)
        {
            return Choice(file, TorrentFileStatus.SizeDiffers, candidates[0], candidates, null);
        }

        // A file too many rather than a game lost: one DAT that keeps the game is enough
        var kept = candidates.Find(c => _verdicts.GetValueOrDefault((c.Dat, c.Game)) is { IsKept: true });
        var candidate = kept ?? candidates[0];
        return Choice(file, kept is null ? TorrentFileStatus.Excluded : TorrentFileStatus.Chosen, candidate, candidates, _verdicts.GetValueOrDefault((candidate.Dat, candidate.Game)));
    }

    private TorrentFileChoice Choice(TorrentFile file, TorrentFileStatus status, Candidate candidate, List<Candidate> candidates, Verdict? verdict) => new(
        file,
        status,
        candidate.Rule,
        candidate.Game,
        _datNames[candidate.Dat],
        [.. candidates.Where(c => c.Dat != candidate.Dat).Select(c => _datNames[c.Dat])],
        verdict?.Reason,
        verdict?.BetterVersion,
        status == TorrentFileStatus.Chosen ? SortIssueOf(file, candidate.Rule) : TorrentSortIssue.None);

    private TorrentSortIssue SortIssueOf(TorrentFile file, TorrentMatchRule rule)
    {
        var extension = Path.GetExtension(file.Path[^1]);
        return rule == TorrentMatchRule.Companion ? TorrentSortIssue.Companion
            : extension.Equals(Rvz, StringComparison.OrdinalIgnoreCase) ? TorrentSortIssue.RvzNotRead
            : !_matchesChdByName && extension.Equals(Chd, StringComparison.OrdinalIgnoreCase) ? TorrentSortIssue.ChdByNameOff
            : TorrentSortIssue.None;
    }

    /// <summary>
    /// Whether a file has the size of a ROM, or that size and one of the copier headers a sort looks past
    /// (<see cref="IChecksumService.DetectCopierHeader"/>). A descriptor, whose size is a few hundred bytes, has none.
    /// </summary>
    private bool HasSizeOf(int index, DatRomEntry rom)
    {
        var size = _torrent.Files[index].Size;
        return size == rom.Size
            || (!_opticalService.IsDescriptor(Path.GetExtension(rom.Name))
                && (size - rom.Size is 16 or 64 || (size - rom.Size == 512 && size % 1024 == 512)));
    }

    // Folder of the file in its set: the one above the folder of its game, which only holds that game
    private string SetFolderOf(int index)
    {
        var folders = _torrent.Files[index].Path.SkipLast(1).ToList();
        while (folders.Count > 0 && _gameFolders.Contains(folders[^1]))
        {
            folders.RemoveAt(folders.Count - 1);
        }

        return string.Join('/', folders);
    }

    private int DepthOf(int index, string folder)
    {
        var path = _torrent.Files[index].Path;
        for (var depth = path.Count - 2; depth >= 0; depth--)
        {
            if (SameName(path[depth], folder))
            {
                return depth;
            }
        }

        return -1;
    }

    // The title of a name that carries tags: what comes before its first parenthesis
    private static string? TitleOf(string name)
    {
        var tags = name.IndexOf('(', StringComparison.Ordinal);
        return tags <= 0 ? null : name[..tags].Trim();
    }

    private static string LeafOf(string romName) => romName[(romName.LastIndexOfAny(['/', '\\']) + 1)..];

    private static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static void Add(Dictionary<string, List<int>> index, string key, int file)
    {
        if (!index.TryGetValue(key, out var files))
        {
            index[key] = files = [];
        }

        files.Add(file);
    }

    private static List<int> FilesOf(Dictionary<string, List<int>> index, string key) => index.GetValueOrDefault(key) ?? [];

    private static void Hit(Dictionary<int, List<Candidate>> hits, int index, Candidate candidate)
    {
        if (!hits.TryGetValue(index, out var candidates))
        {
            hits[index] = candidates = [];
        }

        candidates.Add(candidate);
    }

    // A name in a DAT, case ignored as everywhere a game is looked up
    private sealed class GameComparer : IEqualityComparer<(int Dat, string Name)>
    {
        public static GameComparer Instance { get; } = new();

        public bool Equals((int Dat, string Name) x, (int Dat, string Name) y) => x.Dat == y.Dat && SameName(x.Name, y.Name);

        public int GetHashCode((int Dat, string Name) key) => HashCode.Combine(key.Dat, StringComparer.OrdinalIgnoreCase.GetHashCode(key.Name));
    }
}
