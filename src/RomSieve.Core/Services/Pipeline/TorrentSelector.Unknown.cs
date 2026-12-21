using System.Text.RegularExpressions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

// The files that no game of the DAT is named as, whose name may still tell what they are
internal sealed partial class TorrentSelector
{
    private readonly Dictionary<int, HashSet<string>> _romExtensions = [];
    private readonly Dictionary<int, List<UnknownRelease>> _unknown = [];

    // What the selection decided of each unknown release, and of the files of none why they are of none
    private readonly Dictionary<UnknownRelease, (bool IsKept, LocalizedMessage? Reason, string? OwnedVersion)> _unknownVerdicts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<int, LocalizedMessage> _unselectable = [];

    private readonly Dictionary<int, UnknownSelection> _unknownSelections = [];

    // The choices made by hand that the unknown releases were last selected with
    private Dictionary<string, string> _judgedChoices;

    /// <summary>
    /// A release that no DAT knows by its name, told by the files named after it: an archive, or loose files (a descriptor
    /// and its tracks), with the files that go with them (<c>.sbi</c>).
    /// </summary>
    /// <param name="Name">Name of the release, without extension nor track number.</param>
    /// <param name="Extension">Extension of its ROM; <c>null</c> for an archive, whose content is unknown.</param>
    /// <param name="Size">Size of its files, in bytes.</param>
    /// <param name="Files">Its files in the torrent, and whether each holds a ROM.</param>
    public sealed record UnknownRelease(string Name, string? Extension, long Size, IReadOnlyList<(int Index, bool IsRom)> Files);

    /// <summary>What is left of the selection of the unknown releases of a DAT with the games the torrent holds of it.</summary>
    /// <param name="Releases">The item of each unknown release, and its key without its version (<see cref="KeyWithoutVersion"/>).</param>
    /// <param name="Rivals">The games of the DAT that compete with one of them, by the key of their game.</param>
    /// <param name="Versions">
    /// The games of the DAT that only differ from one of them by their version, by the key without it, in the order of the DAT.
    /// </param>
    private sealed record UnknownSelection(
        IReadOnlyList<(ProcessItem Item, UnknownRelease Release, string VersionKey)> Releases,
        ILookup<string, ProcessItem> Rivals,
        IReadOnlyDictionary<string, List<string>> Versions);

    [GeneratedRegex(@" \(Track \d+\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrackTag();

    /// <summary>
    /// The releases of the platform of a DAT that it does not know by their name. Empty unless the torrent holds games of
    /// that DAT (<see cref="PresentGames"/>).
    /// </summary>
    public IReadOnlyList<UnknownRelease> UnknownReleases(int datIndex) => _unknown.GetValueOrDefault(datIndex) ?? [];

    /// <summary>
    /// Takes the selection of the unknown releases of a DAT, as if their names were those of games of it, judged once those
    /// games are (<see cref="Complete"/>).
    /// </summary>
    /// <param name="selected">The releases selected, those of the games of the DAT and those of <paramref name="items"/>.</param>
    /// <param name="items">The item of each unknown release.</param>
    public void ApplyUnknown(int datIndex, IReadOnlyList<ProcessItem> selected, IReadOnlyDictionary<ProcessItem, UnknownRelease> items)
    {
        // Only the games an unknown release has to do with are kept in memory
        var keys = items.Keys.Select(it => _gameKeys.SerializeCanonicalGameKey(it.Parsed)).ToHashSet(StringComparer.Ordinal);
        var releases = items.Select(pair => (Item: pair.Key, Release: pair.Value, VersionKey: KeyWithoutVersion(pair.Key.Parsed))).ToList();
        var versions = releases.Select(r => r.VersionKey).Distinct(StringComparer.Ordinal).ToDictionary(key => key, _ => new List<string>(), StringComparer.Ordinal);
        foreach (var item in _keepsOneVersion ? selected : [])
        {
            if (item.DatGameName is { } game && versions.TryGetValue(KeyWithoutVersion(item.Parsed), out var games))
            {
                games.Add(game);
            }
        }

        _unknownSelections[datIndex] = new UnknownSelection(
            releases,
            selected
                .Select(it => (Item: it, Key: _gameKeys.SerializeCanonicalGameKey(it.Parsed)))
                .Where(it => keys.Contains(it.Key))
                .ToLookup(it => it.Key, it => it.Item, StringComparer.Ordinal),
            versions);
    }

    /// <summary>
    /// The items of the selection of the unknown releases that a choice made by hand since then changes, to select again.
    /// </summary>
    private List<ProcessItem> TakeUnknownToSelectAgain(IReadOnlyDictionary<string, string> choices)
    {
        var changed = _judgedChoices.Keys.Union(choices.Keys)
            .Where(key => _judgedChoices.GetValueOrDefault(key) != choices.GetValueOrDefault(key))
            .ToList();
        _judgedChoices = new Dictionary<string, string>(choices, StringComparer.Ordinal);
        return [.. _unknownSelections.Values.SelectMany(selection => changed.SelectMany(key => selection.Rivals[key]))];
    }

    /// <summary>
    /// What is decided of the unknown releases.
    /// <para>
    /// With the 1G1R, one that only differs by its version from a game already chosen is not proposed, even newer: the DAT
    /// may know it under a name without a version (<c>(v1.1)</c> now <c>(Midway Classics)</c>), and the game chosen stays
    /// anyway, so that both were downloaded. Nor is one of a game the collection has.
    /// </para>
    /// </summary>
    private void JudgeUnknown()
    {
        foreach (var (datIndex, selection) in _unknownSelections)
        {
            // The games chosen without the unknown releases, which may have outdone them here
            string? OtherVersionOf(string versionKey) => selection.Versions[versionKey]
                .Find(game => _verdicts.GetValueOrDefault((datIndex, game)) is { IsKeptOfDat: true });

            // A version left out for one of these is no more to propose than it
            var outdone = selection.Releases
                .Where(r => r.Item.Status == FileStatus.Valid && OtherVersionOf(r.VersionKey) is not null)
                .Select(r => r.Item.WrittenName)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var (item, release, versionKey) in selection.Releases)
            {
                var isKept = item.Status == FileStatus.Valid;
                var other = isKept || (item.WinnerReference is { } winner && outdone.Contains(winner)) ? OtherVersionOf(versionKey) : null;
                var owned = OwnedVersionOf(datIndex, selection.Rivals[_gameKeys.SerializeCanonicalGameKey(item.Parsed)]);
                var reason = owned is not null ? LocalizedMessage.Create("torrent.unknown_owned", ("game", owned.DatGameName!))
                    : other is not null ? LocalizedMessage.Create("torrent.unknown_other_version", ("game", other))
                    : isKept ? null
                    : item.StatusReason;
                _unknownVerdicts[release] = (isKept && owned is null && other is null, reason, owned?.WrittenName);
            }
        }
    }

    /// <summary>
    /// What a release is but for its version: two releases that share it have the same title, countries, languages, medium
    /// and other tags. Its format is left out, which nothing tells of an archive, and so is what only the DAT says.
    /// </summary>
    private string KeyWithoutVersion(ParsedRomName parsed) => string.Join(
        '\u001F',
        parsed.DiscNumber,
        parsed.MediaLabel,
        _gameKeys.GetReleaseKey(parsed with
        {
            Title = _gameKeys.NormalizeCanonicalTitle(parsed.Title),
            Version = string.Empty,
            RawFilename = string.Empty,
            RawOptParens = string.Empty,
            IsVerified = false
        }));

    private void AddRomExtensions(int datIndex, List<DatRomEntry> roms)
    {
        if (!_romExtensions.TryGetValue(datIndex, out var extensions))
        {
            _romExtensions[datIndex] = extensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        }

        extensions.UnionWith(roms.Select(r => Path.GetExtension(LeafOf(r.Name))));
    }

    /// <summary>
    /// Gathers the unknown files named as a release (tags in parentheses), each with the DAT that knows most of its
    /// folder: a torrent may hold other platforms, of which the DAT says nothing. A CHD or an RVZ is left out, which a sort
    /// would not identify by its content. The files left out are never selected, and <see cref="_unselectable"/> says why.
    /// </summary>
    private void GatherUnknownReleases(Dictionary<string, Dictionary<int, int>> knownByFolder)
    {
        var byName = new Dictionary<string, List<int>>(StringComparer.OrdinalIgnoreCase);
        var unknownByFolder = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        for (var index = 0; index < _candidates.Length; index++)
        {
            var file = _torrent.Files[index];
            if (_candidates[index] is { Count: > 0 } || file.IsPadding || !file.HasUsablePath)
            {
                continue;
            }

            var stem = Path.GetFileNameWithoutExtension(file.Path[^1]);
            if (stem.IndexOf('(', StringComparison.Ordinal) > 0)
            {
                var name = TrackTag().Replace(stem, string.Empty);
                Add(byName, name, index);
                var folder = ReleaseFolderOf(index, name);
                if (!unknownByFolder.TryGetValue(folder, out var names))
                {
                    unknownByFolder[folder] = names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                }

                names.Add(name);
            }
            else
            {
                _unselectable[index] = LocalizedMessage.Create("torrent.unknown_no_tags");
            }
        }

        foreach (var (name, files) in byName)
        {
            var selectable = new HashSet<int>();
            string ExtensionOf(int index) => Path.GetExtension(_torrent.Files[index].Path[^1]);
            int? DatOf(int index)
            {
                var folder = ReleaseFolderOf(index, name);
                if (!knownByFolder.TryGetValue(folder, out var counts))
                {
                    return null;
                }

                // A folder mostly unknown is of another platform, some of whose games have the same names
                var most = counts.OrderByDescending(pair => pair.Value).ThenBy(pair => pair.Key).First();
                return most.Value >= unknownByFolder[folder].Count && _present.ContainsKey(most.Key) ? most.Key : null;
            }

            bool IsRom(int index, int dat) =>
                ExtensionOf(index) is var extension
                && (ContainerExtensions.Contains(extension)
                    ? !IsDiscImage(extension)
                    : _romExtensions[dat].Contains(extension));

            foreach (var group in files.Select(index => (Index: index, Dat: DatOf(index))).Where(f => f.Dat is { } dat && IsRom(f.Index, dat)).GroupBy(f => f.Dat!.Value))
            {
                var roms = group.Select(f => f.Index).ToList();
                var archive = roms.Exists(index => ContainerExtensions.Contains(ExtensionOf(index)));
                var main = roms.Where(index => _opticalService.IsDescriptor(ExtensionOf(index))).Append(roms[0]).First();
                var extension = archive ? null : ExtensionOf(main);
                var isRom = roms.ToHashSet();
                if (!_unknown.TryGetValue(group.Key, out var releases))
                {
                    _unknown[group.Key] = releases = [];
                }

                // Its other files come with it, wherever they are, as those of a game of the DAT (an .sbi in its own folder)
                releases.Add(new UnknownRelease(
                    name,
                    extension,
                    roms.Sum(index => _torrent.Files[index].Size),
                    [.. roms.Select(index => (index, true)), .. files.Where(index => !isRom.Contains(index) && !IsRomOfAny(ExtensionOf(index))).Select(index => (index, false))]));
                selectable.UnionWith(releases[^1].Files.Select(f => f.Index));
            }

            foreach (var index in files.Where(index => !selectable.Contains(index)))
            {
                var extension = ExtensionOf(index);
                _unselectable[index] = !IsRomOfAny(extension) ? LocalizedMessage.Create("torrent.unknown_extension", ("extension", extension))
                    : DatOf(index) is not null && IsDiscImage(extension) ? LocalizedMessage.Create("torrent.unknown_container")
                    : LocalizedMessage.Create("torrent.unknown_folder");
            }
        }
    }

    // Whether a file holds a ROM of some DAT: it is then another copy of a release, not a file that goes with it
    private bool IsRomOfAny(string extension) =>
        ContainerExtensions.Contains(extension) || _romExtensions.Values.Any(extensions => extensions.Contains(extension));

    // Folder of the file in its set: the one above the folder of its release, which only holds that release
    private string ReleaseFolderOf(int index, string release)
    {
        var folder = SetFolderOf(index);
        var last = folder.LastIndexOf('/') + 1;
        return folder.Length > 0 && SameName(folder[last..], release) ? folder[..Math.Max(0, last - 1)] : folder;
    }

    /// <summary>The choice of each file of the unknown releases, by its index: unknown, until the user takes it.</summary>
    private Dictionary<int, TorrentFileChoice> ChooseUnknown()
    {
        var choices = new Dictionary<int, TorrentFileChoice>();
        foreach (var release in _unknown.Values.SelectMany(releases => releases))
        {
            var (isKept, _, ownedVersion) = _unknownVerdicts.GetValueOrDefault(release);
            foreach (var (index, isRom) in release.Files)
            {
                // A file that goes with two releases is proposed with the one that is
                if (isKept || !choices.ContainsKey(index))
                {
                    choices[index] = new TorrentFileChoice(
                        _torrent.Files[index],
                        TorrentFileStatus.Unknown,
                        SortIssue: isRom ? TorrentSortIssue.None : TorrentSortIssue.Companion,
                        IsKeptByName: isKept,
                        OwnedVersion: ownedVersion);
                }
            }
        }

        foreach (var index in _unselectable.Keys)
        {
            var isRvz = Path.GetExtension(_torrent.Files[index].Path[^1]).Equals(Rvz, StringComparison.OrdinalIgnoreCase);
            choices[index] = new TorrentFileChoice(
                _torrent.Files[index], TorrentFileStatus.Unknown, SortIssue: isRvz ? TorrentSortIssue.RvzNotRead : TorrentSortIssue.None);
        }

        return choices;
    }

    /// <summary>
    /// Every unknown release, those never selected included, in the order of the torrent, each with the files of
    /// <paramref name="choices"/> chosen that have its title, as their name or their game gives it.
    /// </summary>
    private List<TorrentUnknownRelease> DescribeUnknown(List<TorrentFileChoice> choices)
    {
        var chosen = new Dictionary<string, List<TorrentFile>>(StringComparer.Ordinal);
        foreach (var choice in choices.Where(c => c.Status == TorrentFileStatus.Chosen && c.Rule != TorrentMatchRule.Companion))
        {
            foreach (var title in new[] { TitleKeyOf(choice.File.Path[^1]), TitleKeyOf(choice.Game) }.OfType<string>().Distinct())
            {
                if (!chosen.TryGetValue(title, out var files))
                {
                    chosen[title] = files = [];
                }

                files.Add(choice.File);
            }
        }

        var described = new List<(int First, TorrentUnknownRelease Release)>();
        void Describe(string name, List<int> files, bool isKept, LocalizedMessage? reason)
        {
            files.Sort();
            described.Add((files[0], new TorrentUnknownRelease(
                files.Count == 1 ? _torrent.Files[files[0]].Path[^1] : name,
                [.. files.Select(index => _torrent.Files[index])],
                isKept,
                reason,
                TitleKeyOf(_torrent.Files[files[0]].Path[^1]) is { } title ? chosen.GetValueOrDefault(title) : null)));
        }

        foreach (var release in _unknown.Values.SelectMany(releases => releases))
        {
            var (isKept, reason, _) = _unknownVerdicts.GetValueOrDefault(release);
            Describe(release.Name, [.. release.Files.Select(f => f.Index)], isKept, reason);
        }

        // The files of a disc still make one line
        foreach (var group in _unselectable.Keys.GroupBy(index =>
            string.Join('/', _torrent.Files[index].Path.SkipLast(1).Append(TrackTag().Replace(Path.GetFileNameWithoutExtension(_torrent.Files[index].Path[^1]), string.Empty))),
            StringComparer.OrdinalIgnoreCase))
        {
            Describe(group.Key[(group.Key.LastIndexOf('/') + 1)..], [.. group], false, _unselectable[group.First()]);
        }

        return [.. described.OrderBy(d => d.First).Select(d => d.Release)];
    }

    // Title of a name with tags, in any of its spellings
    private static string? TitleKeyOf(string? name) =>
        name is not null && TorrentSelectionResult.TitleOf(name) is { Length: > 0 } title ? FormerNames.SpellingKeyOf(title + " (").ToLowerInvariant() : null;
}
