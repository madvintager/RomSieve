using RomSieve.Core.Services;

namespace RomSieve.Core.Models;

/// <summary>What a selection decides of a file of a torrent.</summary>
public enum TorrentFileStatus
{
    /// <summary>No game of the DAT is named as the file: it is not downloaded.</summary>
    Unknown,

    /// <summary>The release of the file is kept: the file is to be downloaded.</summary>
    Chosen,

    /// <summary>The release of the file is left out by the filters, the 1G1R or an incomplete set.</summary>
    Excluded,

    /// <summary>
    /// The file is named as a ROM of the DAT, but the size of one of the files of its game is not the one the DAT gives:
    /// it is another version of the game, which a sort would not identify.
    /// </summary>
    SizeDiffers,

    /// <summary>The release of the file is kept, and the collection the torrent is compared with has it: it is not downloaded.</summary>
    Owned
}

/// <summary>How the name of a file of a torrent designates a game of the DAT.</summary>
public enum TorrentMatchRule
{
    None,

    /// <summary>The file is named as a ROM of the game, or as the game with the size of one of its ROMs (another extension).</summary>
    RomName,

    /// <summary>The archive or disc container is named as the game.</summary>
    GameName,

    /// <summary>The file is in a folder named as the game.</summary>
    Folder,

    /// <summary>A file of another kind named as the game (<c>.sbi</c>): it follows its game, and is not a version of it.</summary>
    Companion
}

/// <summary>Why the next sort will not identify a file chosen, by its extension alone.</summary>
public enum TorrentSortIssue
{
    None,

    /// <summary>A CHD, without the option to identify the CHDs by their name (<see cref="SortConfig.MatchChdByName"/>).</summary>
    ChdByNameOff,

    /// <summary>An RVZ, which RomSieve does not read.</summary>
    RvzNotRead,

    /// <summary>A companion file, which the DAT does not list.</summary>
    Companion
}

/// <summary>Form of the list of the files chosen.</summary>
public enum TorrentListFormat
{
    /// <summary>A file for <c>aria2c --input-file</c>: the path of the torrent, then the numbers of the files chosen.</summary>
    Aria2,

    /// <summary>The paths of the files chosen in the torrent, one per line, in its order.</summary>
    Paths
}

/// <summary>What a selection writes.</summary>
/// <param name="TorrentPath">The <c>.torrent</c> read, which the list for aria2 names and no output may replace.</param>
/// <param name="ListPath">The list of the files chosen.</param>
/// <param name="Format">The form of the list.</param>
/// <param name="ReportPath">The CSV report, a line per file of the torrent; <c>null</c> for none.</param>
public sealed record TorrentSelectionOutput(string TorrentPath, string ListPath, TorrentListFormat Format, string? ReportPath = null);

/// <summary>What a selection decides of a file of a torrent, and why.</summary>
/// <param name="Game">The game of the DAT the file was matched with; <c>null</c> for an unknown file.</param>
/// <param name="Dat">The DAT of <paramref name="Game"/>.</param>
/// <param name="OtherDats">
/// The other DATs of the lot that know the name, when nothing tells which one the file is of: the file is chosen when
/// one of them at least keeps its game.
/// </param>
/// <param name="Reason">Why the release is kept or left out, as a sort says it.</param>
/// <param name="BetterVersion">
/// For a file chosen, the ROM the same selection would keep in its place if the torrent held every game of the DAT.
/// </param>
/// <param name="SortIssue">Why the next sort will not identify the file, when it is chosen.</param>
/// <param name="IsFormerName">
/// Whether the file has a name that the DAT has renamed since, such as <c>(v1.1)</c> for <c>(Rev 1)</c>, or another
/// spelling of its title.
/// </param>
/// <param name="IsKeptByName">
/// Whether the options would keep the file from its name alone, though no game of the DAT is named as it: it is unknown,
/// unless the user wants it too (<see cref="TorrentSelectionResult.WithUnknownFiles"/>).
/// </param>
/// <param name="OwnedVersion">
/// The version of the collection that decides of the file: the same one (<see cref="TorrentFileStatus.Owned"/>), one the
/// options prefer less, which the file replaces when it is chosen, or one of the same game for an unknown file.
/// </param>
/// <param name="CompletesOwned">Whether the file is of a disk that completes a set of the collection.</param>
public sealed record TorrentFileChoice(
    TorrentFile File,
    TorrentFileStatus Status,
    TorrentMatchRule Rule = TorrentMatchRule.None,
    string? Game = null,
    string? Dat = null,
    IReadOnlyList<string>? OtherDats = null,
    LocalizedMessage? Reason = null,
    string? BetterVersion = null,
    TorrentSortIssue SortIssue = TorrentSortIssue.None,
    bool IsFormerName = false,
    bool IsKeptByName = false,
    string? OwnedVersion = null,
    bool CompletesOwned = false)
{
    public IReadOnlyList<string> OtherDats { get; init; } = OtherDats ?? [];

    /// <summary>Whether several DATs of the lot know the name of the file, and nothing tells which one it is of.</summary>
    public bool IsAmbiguous => OtherDats.Count > 0;
}

/// <summary>
/// A game the selection would keep on the DAT alone, of which the torrent holds neither this version nor one chosen in
/// its place.
/// </summary>
public sealed record TorrentMissingGame(string Dat, string Game, long Size);

/// <summary>
/// A release of the torrent that no game of the DAT is named as: an archive, or the files of a disc with those that go
/// with them (<c>.sbi</c>). The user takes it or leaves it whole.
/// </summary>
/// <param name="Name">Its name: without extension nor track number, unless it is a single file.</param>
/// <param name="Files">Its files, in the order of the torrent.</param>
/// <param name="IsProposed">Whether the options would keep it from its name alone.</param>
/// <param name="Reason">Why it is not proposed, as a sort says it when the options leave it out.</param>
/// <param name="ChosenOfTitle">
/// The files already chosen whose title is the same, the companion files excepted: the release may be too many.
/// </param>
public sealed record TorrentUnknownRelease(
    string Name,
    IReadOnlyList<TorrentFile> Files,
    bool IsProposed,
    LocalizedMessage? Reason = null,
    IReadOnlyList<TorrentFile>? ChosenOfTitle = null)
{
    public IReadOnlyList<TorrentFile> ChosenOfTitle { get; init; } = ChosenOfTitle ?? [];

    /// <summary>Size of its files, in bytes.</summary>
    public long Size { get; } = Files.Sum(f => f.Size);
}

/// <summary>The files of a torrent to download, chosen on the DAT alone by the filters and the 1G1R.</summary>
/// <param name="Torrent">The torrent read.</param>
/// <param name="Files">What is decided of each file, in the order of the torrent, without the padding files.</param>
/// <param name="MissingGames">The games kept of the DATs the torrent holds a game of, absent from it.</param>
/// <param name="UnknownReleases">The releases of the files that no game of the DAT is named as, chosen since or not.</param>
public sealed record TorrentSelectionResult(
    TorrentFileList Torrent,
    IReadOnlyList<TorrentFileChoice> Files,
    IReadOnlyList<TorrentMissingGame> MissingGames,
    IReadOnlyList<TorrentUnknownRelease> UnknownReleases)
{
    // Versions forced by hand that the summary names, the others being counted
    private const int NamedForcedVersions = 5;

    /// <summary>
    /// Versions forced by hand (their game in the DAT) that a sort of the files downloaded would leave out with the same
    /// options, unless they are forced there too (<see cref="Abstractions.ITorrentChoiceService"/> proposes it).
    /// </summary>
    public IReadOnlyList<string> ForcedLeftOutBySort { get; init; } = [];

    /// <summary>Versions forced by hand among those of the files chosen, to propose them again to the sort of these files.</summary>
    public IReadOnlyList<TorrentForcedVersion> ForcedVersions { get; init; } = [];

    /// <summary>Keys of the games of the DATs that a version is chosen of, forced or not.</summary>
    public IReadOnlySet<string> ChosenGameKeys { get; init; } = new HashSet<string>();

    /// <summary>The collection the torrent was compared with; <c>null</c> for none.</summary>
    public OwnedCollection? Collection { get; init; }

    // An unknown file out of twenty already says that the torrent follows another version of the DAT
    private const int NotableShare = 20;

    public int ChosenCount { get; } = Files.Count(f => f.Status == TorrentFileStatus.Chosen);

    /// <summary>Size of the files chosen, in bytes.</summary>
    public long ChosenSize { get; } = Files.Where(f => f.Status == TorrentFileStatus.Chosen).Sum(f => f.File.Size);

    /// <summary>Files not downloaded because the collection has their game.</summary>
    public int OwnedCount { get; } = Files.Count(f => f.Status == TorrentFileStatus.Owned);

    /// <summary>Size of the files not downloaded because the collection has their game, in bytes.</summary>
    public long OwnedSize { get; } = Files.Where(f => f.Status == TorrentFileStatus.Owned).Sum(f => f.File.Size);

    /// <summary>Games not downloaded though the options prefer them to the version of the collection.</summary>
    public IReadOnlyList<string> BetterThanOwned { get; } = GamesOf(Files, f => f is { Status: TorrentFileStatus.Excluded, OwnedVersion: not null });

    /// <summary>Games downloaded to take the place of a version of the collection.</summary>
    public IReadOnlyList<string> ReplacingOwned { get; } = GamesOf(Files, f => f is { Status: TorrentFileStatus.Chosen, OwnedVersion: not null });

    /// <summary>Games downloaded that complete a set of the collection.</summary>
    public IReadOnlyList<string> CompletingOwned { get; } = GamesOf(Files, f => f is { Status: TorrentFileStatus.Chosen, CompletesOwned: true });

    /// <summary>
    /// Whether the files chosen only give the expected result when they are sorted with the collection: a disk alone is not
    /// a set, and a version added to the one it replaces leaves both.
    /// </summary>
    public bool NeedsASortWithTheCollection => ReplacingOwned.Count + CompletingOwned.Count > 0;

    private static IReadOnlyList<string> GamesOf(IReadOnlyList<TorrentFileChoice> files, Func<TorrentFileChoice, bool> isOne) =>
        [.. files.Where(isOne).Select(f => f.Game).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)];

    public int ExcludedCount { get; } = Files.Count(f => f.Status == TorrentFileStatus.Excluded);

    public int SizeDiffersCount { get; } = Files.Count(f => f.Status == TorrentFileStatus.SizeDiffers);

    public int UnknownCount { get; } = Files.Count(f => f.Status == TorrentFileStatus.Unknown);

    /// <summary>
    /// The unknown files named as a release (tags in parentheses) whose title has no file chosen, nor owned: the games that
    /// may be lost.
    /// </summary>
    public int UnknownTitles { get; } = CountUnknownTitles(Files);

    /// <summary>
    /// Unknown files that the options would keep from their name alone (<see cref="TorrentFileChoice.IsKeptByName"/>),
    /// chosen or not.
    /// </summary>
    public IReadOnlyList<TorrentFileChoice> KeptByName { get; } = [.. Files.Where(f => f.IsKeptByName)];

    /// <summary>Size of <see cref="KeptByName"/>, in bytes.</summary>
    public long KeptByNameSize => KeptByName.Sum(f => f.File.Size);

    /// <summary>Files chosen though no game of the DAT is named as them.</summary>
    public int UnknownChosenCount { get; } = Files.Count(f => f is { Game: null, Status: TorrentFileStatus.Chosen });

    /// <summary>The releases of <see cref="UnknownReleases"/> that the options would keep, whose files are <see cref="KeptByName"/>.</summary>
    public IReadOnlyList<TorrentUnknownRelease> ProposedReleases { get; } = [.. UnknownReleases.Where(r => r.IsProposed)];

    /// <summary>
    /// The same selection with the files of <paramref name="releases"/> chosen too, which only the sort that follows the
    /// download identifies, by their content.
    /// </summary>
    public TorrentSelectionResult WithUnknownFiles(IEnumerable<TorrentUnknownRelease> releases)
    {
        var numbers = releases.SelectMany(r => r.Files).Select(f => f.Number).ToHashSet();
        return new TorrentSelectionResult(
            Torrent,
            [.. Files.Select(f => f.Status == TorrentFileStatus.Unknown && numbers.Contains(f.File.Number) ? f with { Status = TorrentFileStatus.Chosen } : f)],
            MissingGames,
            UnknownReleases)
        {
            ForcedLeftOutBySort = ForcedLeftOutBySort,
            ForcedVersions = ForcedVersions,
            ChosenGameKeys = ChosenGameKeys,
            Collection = Collection
        };
    }

    /// <summary>Files chosen under a former name of their game, their companion files excepted.</summary>
    public int FormerNameCount { get; } = Files.Count(f => f is { IsFormerName: true, Status: TorrentFileStatus.Chosen } && f.Rule != TorrentMatchRule.Companion);

    public int AmbiguousCount { get; } = Files.Count(f => f.IsAmbiguous);

    /// <summary>Files chosen of which the DAT has a better version, absent from the torrent.</summary>
    public int BetterVersionCount { get; } = Files.Count(f => f.BetterVersion is not null);

    /// <summary>
    /// Whether no file is of a game of the DAT: another platform, or archives that each hold a whole set, whose games
    /// cannot be chosen.
    /// </summary>
    public bool RecognizesNothing => UnknownCount == Files.Count;

    /// <summary>Whether the share of unknown files suggests a DAT of the date of the torrent.</summary>
    public bool HasManyUnknownFiles => !RecognizesNothing && (long)UnknownCount * NotableShare >= Files.Count;

    /// <summary>Files chosen that the next sort will not identify, for the reason given.</summary>
    public int CountSortIssues(TorrentSortIssue issue) => Files.Count(f => f.Status == TorrentFileStatus.Chosen && f.SortIssue == issue);

    /// <summary>
    /// What to tell of the selection: the files to download first, then, one message each, what is worth a look, only
    /// when there is some.
    /// </summary>
    /// <param name="oneGameOneRom">Whether the 1G1R chose between the versions, or why it did not.</param>
    public IReadOnlyList<LocalizedMessage> DescribeSummary(OneGameOneRomState oneGameOneRom)
    {
        List<LocalizedMessage> lines =
        [
            LocalizedMessage.Create(
                "torrent.summary",
                ("chosen", ChosenCount),
                ("total", Files.Count),
                ("chosen_size", SizeFormatting.ToMessage(ChosenSize)),
                ("total_size", SizeFormatting.ToMessage(Torrent.TotalSize)))
        ];
        void AddCount(int count, LocalizedMessage line)
        {
            if (count > 0)
            {
                lines.Add(line);
            }
        }

        var chdCount = CountSortIssues(TorrentSortIssue.ChdByNameOff);
        var rvzCount = CountSortIssues(TorrentSortIssue.RvzNotRead);
        var companionCount = CountSortIssues(TorrentSortIssue.Companion);
        AddCount(OwnedCount, LocalizedMessage.Create("torrent.summary_owned", ("count", OwnedCount), ("size", SizeFormatting.ToMessage(OwnedSize))));
        AddCount(BetterThanOwned.Count, NameGames("torrent.summary_better_than_owned", BetterThanOwned));
        AddCount(ReplacingOwned.Count, NameGames("torrent.summary_replacing_owned", ReplacingOwned));
        AddCount(CompletingOwned.Count, NameGames("torrent.summary_completing_owned", CompletingOwned));
        if (NeedsASortWithTheCollection)
        {
            lines.Add(LocalizedMessage.Create("torrent.summary_sort_with_collection"));
        }

        AddCount(ExcludedCount, LocalizedMessage.Create("torrent.summary_excluded", ("count", ExcludedCount)));
        AddCount(UnknownCount, UnknownTitles > 0
            ? LocalizedMessage.Create("torrent.summary_unknown", ("count", UnknownCount), ("titles", UnknownTitles))
            : LocalizedMessage.Create("torrent.summary_unknown_same_titles", ("count", UnknownCount)));
        AddCount(UnknownChosenCount, LocalizedMessage.Create("torrent.summary_unknown_chosen", ("count", UnknownChosenCount)));
        AddCount(SizeDiffersCount, LocalizedMessage.Create("torrent.summary_size_differs", ("count", SizeDiffersCount)));
        AddCount(FormerNameCount, LocalizedMessage.Create("torrent.summary_former_names", ("count", FormerNameCount)));
        AddCount(AmbiguousCount, LocalizedMessage.Create("torrent.summary_ambiguous", ("count", AmbiguousCount)));
        AddCount(BetterVersionCount, LocalizedMessage.Create("torrent.summary_better", ("count", BetterVersionCount)));
        AddCount(MissingGames.Count, LocalizedMessage.Create(
            Collection is null ? "torrent.summary_missing" : "torrent.summary_missing_from_both", ("count", MissingGames.Count)));
        AddCount(chdCount, LocalizedMessage.Create("torrent.summary_chd", ("count", chdCount)));
        AddCount(rvzCount, LocalizedMessage.Create("torrent.summary_rvz", ("count", rvzCount)));
        AddCount(companionCount, LocalizedMessage.Create("torrent.summary_companion", ("count", companionCount)));
        AddCount(ForcedLeftOutBySort.Count, NameGames("torrent.summary_forced_left_out", ForcedLeftOutBySort));
        if (oneGameOneRom != OneGameOneRomState.Active)
        {
            lines.Add(LocalizedMessage.Create(oneGameOneRom == OneGameOneRomState.Off ? "torrent.summary_1g1r_off" : "torrent.summary_no_1g1r"));
        }

        return lines;
    }

    private static LocalizedMessage NameGames(string key, IReadOnlyList<string> games) =>
        LocalizedMessage.Create(key, ("count", games.Count), ("names", NameForcedVersions(games)));

    /// <summary>The names of <paramref name="versions"/>, those of a long list being counted.</summary>
    internal static LocalizedMessage NameForcedVersions(IReadOnlyList<string> versions)
    {
        var names = string.Join(", ", versions.Take(NamedForcedVersions));
        return versions.Count <= NamedForcedVersions
            ? LocalizedMessage.Verbatim(names)
            : LocalizedMessage.Create("torrent_unknown.and_others", ("names", names), ("count", versions.Count - NamedForcedVersions));
    }

    private static int CountUnknownTitles(IReadOnlyList<TorrentFileChoice> files)
    {
        var chosenTitles = files
            .Where(f => f.Status is TorrentFileStatus.Chosen or TorrentFileStatus.Owned)
            .Select(f => TitleOf(f.Game ?? f.File.Path[^1]))
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return files.Count(f => f is { Status: TorrentFileStatus.Unknown, OwnedVersion: null }
            && f.File.HasUsablePath
            && TitleOf(f.File.Path[^1]) is { } title
            && !chosenTitles.Contains(title));
    }

    /// <summary>The title of a name that carries tags: what comes before its first parenthesis.</summary>
    internal static string? TitleOf(string name)
    {
        var tags = name.IndexOf('(', StringComparison.Ordinal);
        return tags <= 0 ? null : name[..tags].Trim();
    }
}

/// <summary>A catalog a selection of the files of a torrent does not cover: MAME sets or software lists. Its message is translated.</summary>
public sealed class TorrentCatalogException(string message) : InvalidOperationException(message);
