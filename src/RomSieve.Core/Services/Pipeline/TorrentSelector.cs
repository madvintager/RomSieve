using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// Matches the files of a torrent with the games of the DATs by their names, then says which files to download once the
/// releases of those games are selected. Only names and sizes are known, so a name is compared whole, case ignored,
/// never approximately; a file no game is named as is then looked for under the tags the DATs have renamed and the other
/// spellings of its title (<see cref="FormerNames"/>). In order: <see cref="Match"/> for each DAT, <see cref="Decide"/> once every DAT is seen (a name
/// several DATs of a lot know is settled before anything is selected, so that no DAT chooses between releases that are
/// another's), <see cref="PresentGames"/> to select among the games the torrent holds, <see cref="Apply"/> for each DAT,
/// with <see cref="UnknownReleases"/> to select again among the files that no game is named as, and <see cref="Complete"/>.
/// Kept with the simulation of a torrent, it says again which files to download once versions are chosen by hand there
/// (<see cref="Choose(IReadOnlyCollection{ProcessItem}, IReadOnlyDictionary{string, string}, SortSelection, Action{IList{ProcessItem}})"/>).
/// <para>It decides nothing a sort decides: the status and the reason of a file are those of the release of its game.</para>
/// </summary>
internal sealed partial class TorrentSelector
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
    private readonly bool _keepsOneVersion;
    private readonly IOpticalCompanionService _opticalService;
    private readonly IGameKeyService _gameKeys;

    // Files by index in the torrent: by name, by name without extension (containers apart), by the folders of their path
    private readonly Dictionary<string, List<int>> _byName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<int>> _containersByStem = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<int>> _othersByStem = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<int>> _byFolder = new(StringComparer.OrdinalIgnoreCase);

    // The same by the form that the former names of a game share with its name of today, folders excepted
    private readonly Dictionary<string, List<int>> _byFormerName = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<int>> _byFormerStem = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<int, string> _datNames = [];
    private readonly List<Candidate>?[] _candidates;
    private readonly HashSet<string> _gameFolders = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, Dictionary<string, HashSet<string>?>> _present = [];
    private readonly Dictionary<(int Dat, string Game), Verdict> _verdicts = new(GameComparer.Instance);

    // Games of the whole DATs that the selection would keep and the torrent lacks, with the key of each in its DAT and
    // across those of its platform; and, by game of the torrent, the one of them that outdoes it
    private readonly List<(TorrentMissingGame Game, string GameKey, string? PlatformKey)> _absent = [];
    private readonly Dictionary<(int Dat, string Game), (string Winner, string GameKey)> _outdone = new(GameComparer.Instance);

    // Keys of the games of the torrent that take the place of one it lacks
    private readonly HashSet<string> _replaced = new(StringComparer.Ordinal);
    private readonly HashSet<string> _keptOnPlatform = new(StringComparer.Ordinal);

    // Only when a game is kept with one DAT of its platform
    private readonly PlatformReleaseSelector? _platforms;

    public TorrentSelector(
        TorrentFileList torrent,
        SortConfig config,
        IOpticalCompanionService opticalService,
        IGameKeyService gameKeys,
        PlatformReleaseSelector? platforms = null,
        OwnedCollection? collection = null)
    {
        _platforms = platforms;
        _collection = collection;
        _judgedChoices = new Dictionary<string, string>(config.Filters.Manual1G1RWinners, StringComparer.Ordinal);
        _torrent = torrent;
        _matchesChdByName = config.MatchChdByName;
        _keepsOneVersion = ReleaseSelector.Is1G1RActive(config.Filters);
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
            var stem = Path.GetFileNameWithoutExtension(name);
            Add(isContainer ? _containersByStem : _othersByStem, stem, index);
            Add(_byFormerName, FormerNames.SpellingKeyOf(name), index);
            Add(_byFormerStem, FormerNames.SpellingKeyOf(stem), index);
            foreach (var folder in file.Path.SkipLast(1).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                Add(_byFolder, folder, index);
            }
        }
    }

    /// <summary>
    /// A game of a DAT a file may be of. <paramref name="SizeMatches"/> is always true but for a file named as a ROM;
    /// <paramref name="IsFormerName"/> tells a name the DAT has renamed since.
    /// </summary>
    private sealed record Candidate(int Dat, string Game, TorrentMatchRule Rule, bool SizeMatches = true, string? Rom = null, bool IsFormerName = false);

    /// <summary>
    /// What the selection decided of a game. <paramref name="IsKeptOfDat"/> stays true for one the selection of its DAT
    /// keeps, though another DAT of its platform gives it or the user does not want it.
    /// </summary>
    private sealed record Verdict(bool IsKept, bool IsKeptOfDat, LocalizedMessage? Reason, string? BetterVersion)
    {
        /// <summary>Whether the collection has it, so that it is not downloaded.</summary>
        public bool IsOwned { get; init; }

        /// <inheritdoc cref="TorrentFileChoice.OwnedVersion"/>
        public string? OwnedVersion { get; init; }

        /// <inheritdoc cref="TorrentFileChoice.CompletesOwned"/>
        public bool CompletesOwned { get; init; }
    }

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

            AddRomExtensions(datIndex, roms);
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

        // Games named by a file as the DAT names them today: a file under a former name is not another copy of them
        var named = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (index, games) in hits)
        {
            if (Resolve(index, games) is { } candidate)
            {
                (_candidates[index] ??= []).Add(candidate);
                if (candidate.Rule != TorrentMatchRule.Companion)
                {
                    named.Add(candidate.Game);
                }
            }
        }

        // A name of today that designates no single game does not become a former name
        MatchFormerNames(datIndex, catalog, [.. hits.Keys], named, cancellationToken);
    }

    /// <summary>
    /// Finds the games of a DAT that the files with no name of today (all but <paramref name="known"/>) had the name of:
    /// an archive named as the game, a loose file named as a ROM and of its size, then a companion file. The name must
    /// designate a single game, those of <paramref name="named"/> set aside: nothing is chosen between two.
    /// </summary>
    private void MatchFormerNames(int datIndex, DatCatalog catalog, HashSet<int> known, HashSet<string> named, CancellationToken cancellationToken)
    {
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
                foreach (var index in FilesOf(_byFormerName, FormerNames.SpellingKeyOf(LeafOf(rom.Name))).Where(i => !known.Contains(i) && HasSizeOf(i, rom)))
                {
                    Hit(hits, index, new Candidate(datIndex, game.Name, TorrentMatchRule.RomName, true, rom.Name, IsFormerName: true));
                }
            }

            foreach (var index in FilesOf(_byFormerStem, FormerNames.SpellingKeyOf(game.Name)).Where(i => !known.Contains(i)))
            {
                var extension = Path.GetExtension(_torrent.Files[index].Path[^1]);
                if (ContainerExtensions.Contains(extension))
                {
                    Hit(hits, index, new Candidate(datIndex, game.Name, TorrentMatchRule.GameName, IsFormerName: true));
                }
                else if (_opticalService.IsDescriptor(extension) || !roms.Exists(r => extension.Equals(Path.GetExtension(r.Name), StringComparison.OrdinalIgnoreCase)))
                {
                    // A ROM of another size is another version, not a file that goes with the game
                    Hit(hits, index, new Candidate(datIndex, game.Name, TorrentMatchRule.Companion, IsFormerName: true));
                }
            }
        }

        foreach (var (index, candidates) in hits)
        {
            var games = candidates.Where(c => c.Rule != TorrentMatchRule.Companion && !named.Contains(c.Game)).ToList();
            if (games.Count == 0)
            {
                games = candidates.Where(c => c.Rule == TorrentMatchRule.Companion).ToList();
            }

            // A game whose title is spelled as that of the file comes before another spelling
            if (games.Exists(c => HasSpellingOf(index, c)))
            {
                games.RemoveAll(c => !HasSpellingOf(index, c));
            }

            if (games.Select(c => c.Game).Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1)
            {
                (_candidates[index] ??= []).Add(games[0]);
            }
        }
    }

    // Whether only the tags of a file and of its game may differ, once renamed
    private bool HasSpellingOf(int index, Candidate candidate)
    {
        var name = _torrent.Files[index].Path[^1];
        return candidate.Rom is { } rom
            ? SameName(FormerNames.KeyOf(name), FormerNames.KeyOf(LeafOf(rom)))
            : SameName(FormerNames.KeyOf(Path.GetFileNameWithoutExtension(name)), FormerNames.KeyOf(candidate.Game));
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
            if (candidates is not null && candidates.Exists(c => !c.IsFormerName && c.Rule != TorrentMatchRule.Companion))
            {
                // Nor one that had a game of this name
                candidates.RemoveAll(c => c.IsFormerName);
            }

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

        GatherUnknownReleases(knownByFolder);

        // Of no use any more, and the selector may be kept with the simulation
        foreach (var names in new[] { _byName, _containersByStem, _othersByStem, _byFolder, _byFormerName, _byFormerStem })
        {
            names.Clear();
            names.TrimExcess();
        }
    }

    /// <summary>
    /// The DATs a file several of them know may be of: those that give its size, those with a ROM of its very name, then the
    /// one named as a folder of its path or as the torrent, then the one that knows the most files of its folder; several
    /// when nothing settles it.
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

        // The very name of a ROM says more than the name of a game with another extension: "Game.dsk" is of the DAT of the
        // disks, though the tape of the other DAT has the same size
        var exact = candidates.Where(c => c.Rom is { } rom && SameName(LeafOf(rom), _torrent.Files[index].Path[^1])).ToList();
        if (exact.Count > 0)
        {
            candidates = exact;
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
    /// The files that hold a game whole under its name, by index in the torrent, each with the game and its DAT; a file
    /// that nothing settles between several DATs is given for each of them.
    /// </summary>
    public IEnumerable<(int File, int Dat, string Game)> FilesNamedAfterGames() => _candidates.SelectMany((candidates, index) =>
        (candidates ?? []).Where(c => c.Rule == TorrentMatchRule.GameName).Select(c => (index, c.Dat, c.Game)));

    /// <summary>Whether a file of this extension is a disc whose content no DAT lists: a CHD or an RVZ.</summary>
    public static bool IsDiscImage(string extension) =>
        extension.Equals(Chd, StringComparison.OrdinalIgnoreCase) || extension.Equals(Rvz, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Takes what the selection decided of the games of a DAT: <paramref name="selected"/> among the games the torrent
    /// holds, which decides the files, and <paramref name="whole"/> among all those of the DAT, without the choices made by
    /// hand, which tells the better versions and the games the torrent lacks. <paramref name="present"/> gives the games
    /// it holds and, compared with a collection, those the latter has whole, which are not lacking.
    /// </summary>
    public void Apply(
        int datIndex, IReadOnlyList<ProcessItem> selected, IReadOnlyList<ProcessItem> whole, IReadOnlyDictionary<string, HashSet<string>?> present)
    {
        var absentWinners = whole
            .Where(it => it.Status == FileStatus.Valid && it.DatGameName is { } game && !present.ContainsKey(game))
            .ToList();
        _absent.AddRange(absentWinners.Select(it => (
            new TorrentMissingGame(_datNames[datIndex], it.DatGameName!, it.FileSize + it.RelatedItems.Sum(r => r.FileSize)),
            _gameKeys.SerializeCanonicalGameKey(it.Parsed),
            _platforms?.KeyOf(it))));

        var absentNames = absentWinners.Select(it => it.WrittenName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var item in whole)
        {
            if (item.Status != FileStatus.Valid && item.WinnerReference is { } winner && absentNames.Contains(winner)
                && item.DatGameName is { } game && present.ContainsKey(game))
            {
                _outdone.TryAdd((datIndex, game), (winner, _gameKeys.SerializeCanonicalGameKey(item.Parsed)));
            }
        }

        foreach (var item in selected)
        {
            Judge(datIndex, item, selection: null);
        }
    }

    /// <summary>
    /// What becomes of the files of a game, from its item as the selection or a choice made by hand left it. A version
    /// forced by hand has no better one, and every disk of a better version is told by the file chosen in its place: it is
    /// not a game the torrent lacks.
    /// </summary>
    private void Judge(int datIndex, ProcessItem item, SortSelection? selection)
    {
        if (item.DatGameName is not { } game)
        {
            return;
        }

        var isKept = item.Status == FileStatus.Valid;
        var isOwned = item is { Status: FileStatus.Duplicate, Owned: not null };
        var isKeptOfDat = isKept || isOwned || item.StatusReason?.Key == PlatformReleaseSelector.OtherDatReason;
        var isWanted = isKept && selection?.Contains(SelectionFilter.GetUnitKey(item, _gameKeys)) != false;
        var better = TorrentRelease.IsForced(item) ? null : _outdone.GetValueOrDefault((datIndex, game)).Winner;
        _verdicts[(datIndex, game)] = new Verdict(
            isWanted,
            isKeptOfDat,
            isKept && !isWanted ? LocalizedMessage.Create("reason.torrent_not_wanted") : item.StatusReason,
            isWanted ? better : null)
        {
            IsOwned = isOwned,
            OwnedVersion = isOwned ? item.WrittenName : item.BetterThanOwned,
            CompletesOwned = isWanted && item.CompletesOwned
        };
        if (!isKeptOfDat)
        {
            return;
        }

        if (_outdone.TryGetValue((datIndex, game), out var outdone))
        {
            _replaced.Add(outdone.GameKey);
        }
        else if (TorrentRelease.IsForced(item))
        {
            _replaced.Add(_gameKeys.SerializeCanonicalGameKey(item.Parsed));
        }

        if (_platforms?.KeyOf(item) is { } key)
        {
            _keptOnPlatform.Add(key);
        }
    }

    /// <summary>
    /// The 1G1R across the DATs of a platform, once each DAT has selected its releases (<see cref="Apply"/>), as a sort
    /// applies it (<see cref="PlatformReleaseSelector"/>): a game several DATs kept is only downloaded with one of them, and
    /// one that another DAT gives is not a game the torrent lacks. <paramref name="compareWithOwned"/> then tells the games
    /// of the collection.
    /// </summary>
    public void ApplyPlatforms(IReadOnlyList<(int Dat, List<ProcessItem> Items)> selected, Action? compareWithOwned = null)
    {
        _platforms!.Apply(selected.SelectMany(dat => dat.Items));
        compareWithOwned?.Invoke();
        foreach (var (dat, items) in selected)
        {
            foreach (var item in items)
            {
                Judge(dat, item, selection: null);
            }
        }
    }

    /// <summary>What is decided of each file, from what was decided of the games.</summary>
    public TorrentSelectionResult Complete()
    {
        JudgeUnknown();
        var unknown = ChooseUnknown();
        var files = new List<TorrentFileChoice>(_torrent.Files.Count);
        for (var index = 0; index < _torrent.Files.Count; index++)
        {
            if (!_torrent.Files[index].IsPadding)
            {
                files.Add(_candidates[index] is { Count: > 0 } candidates
                    ? Choose(index, candidates)
                    : unknown.GetValueOrDefault(index) ?? new TorrentFileChoice(_torrent.Files[index], TorrentFileStatus.Unknown));
            }
        }

        var missing = _absent
            .Where(m => !_replaced.Contains(m.GameKey) && !(m.PlatformKey is { } key && _keptOnPlatform.Contains(key)))
            .Select(m => m.Game);
        return new TorrentSelectionResult(_torrent, files, [.. missing], DescribeUnknown(files)) { Collection = _collection };
    }

    private TorrentFileChoice Choose(int index, List<Candidate> candidates)
    {
        var file = _torrent.Files[index];
        if (!candidates[0].SizeMatches)
        {
            return Choice(file, TorrentFileStatus.SizeDiffers, candidates[0], candidates, null);
        }

        // A file too many rather than a game lost: one DAT that keeps the game is enough
        var kept = candidates.Find(c => _verdicts.GetValueOrDefault((c.Dat, c.Game)) is { IsKept: true });
        var owned = kept is null ? candidates.Find(c => _verdicts.GetValueOrDefault((c.Dat, c.Game)) is { IsOwned: true }) : null;
        var candidate = kept ?? owned ?? candidates[0];
        var status = kept is not null ? TorrentFileStatus.Chosen : owned is not null ? TorrentFileStatus.Owned : TorrentFileStatus.Excluded;
        return Choice(file, status, candidate, candidates, _verdicts.GetValueOrDefault((candidate.Dat, candidate.Game)));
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
        status == TorrentFileStatus.Chosen ? SortIssueOf(file, candidate.Rule) : TorrentSortIssue.None,
        candidate.IsFormerName,
        OwnedVersion: verdict?.OwnedVersion,
        CompletesOwned: status == TorrentFileStatus.Chosen && verdict?.CompletesOwned == true);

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
