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
    SizeDiffers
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
/// <param name="SortIssue">For a file chosen, why the next sort will not identify it.</param>
public sealed record TorrentFileChoice(
    TorrentFile File,
    TorrentFileStatus Status,
    TorrentMatchRule Rule = TorrentMatchRule.None,
    string? Game = null,
    string? Dat = null,
    IReadOnlyList<string>? OtherDats = null,
    LocalizedMessage? Reason = null,
    string? BetterVersion = null,
    TorrentSortIssue SortIssue = TorrentSortIssue.None)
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

/// <summary>The files of a torrent to download, chosen on the DAT alone by the filters and the 1G1R.</summary>
/// <param name="Torrent">The torrent read.</param>
/// <param name="Files">What is decided of each file, in the order of the torrent, without the padding files.</param>
/// <param name="MissingGames">The games kept of the DATs the torrent holds a game of, absent from it.</param>
/// <param name="UnknownTitles">
/// The unknown files named as a release (tags in parentheses) whose title has no file chosen: the games that may be lost.
/// </param>
public sealed record TorrentSelectionResult(
    TorrentFileList Torrent,
    IReadOnlyList<TorrentFileChoice> Files,
    IReadOnlyList<TorrentMissingGame> MissingGames,
    int UnknownTitles)
{
    // An unknown file out of twenty already says that the torrent follows another version of the DAT
    private const int NotableShare = 20;

    public int ChosenCount { get; } = Files.Count(f => f.Status == TorrentFileStatus.Chosen);

    /// <summary>Size of the files chosen, in bytes.</summary>
    public long ChosenSize { get; } = Files.Where(f => f.Status == TorrentFileStatus.Chosen).Sum(f => f.File.Size);

    public int ExcludedCount { get; } = Files.Count(f => f.Status == TorrentFileStatus.Excluded);

    public int SizeDiffersCount { get; } = Files.Count(f => f.Status == TorrentFileStatus.SizeDiffers);

    public int UnknownCount { get; } = Files.Count(f => f.Status == TorrentFileStatus.Unknown);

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
    public int CountSortIssues(TorrentSortIssue issue) => Files.Count(f => f.SortIssue == issue);

    /// <summary>
    /// What to tell of the selection: the files to download first, then, one message each, what is worth a look, only
    /// when there is some.
    /// </summary>
    /// <param name="is1G1RActive">Whether the 1G1R chose between the versions (a priority language or country is given).</param>
    public IReadOnlyList<LocalizedMessage> DescribeSummary(bool is1G1RActive)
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
        AddCount(ExcludedCount, LocalizedMessage.Create("torrent.summary_excluded", ("count", ExcludedCount)));
        AddCount(UnknownCount, LocalizedMessage.Create("torrent.summary_unknown", ("count", UnknownCount), ("titles", UnknownTitles)));
        AddCount(SizeDiffersCount, LocalizedMessage.Create("torrent.summary_size_differs", ("count", SizeDiffersCount)));
        AddCount(AmbiguousCount, LocalizedMessage.Create("torrent.summary_ambiguous", ("count", AmbiguousCount)));
        AddCount(BetterVersionCount, LocalizedMessage.Create("torrent.summary_better", ("count", BetterVersionCount)));
        AddCount(MissingGames.Count, LocalizedMessage.Create("torrent.summary_missing", ("count", MissingGames.Count)));
        AddCount(chdCount, LocalizedMessage.Create("torrent.summary_chd", ("count", chdCount)));
        AddCount(rvzCount, LocalizedMessage.Create("torrent.summary_rvz", ("count", rvzCount)));
        AddCount(companionCount, LocalizedMessage.Create("torrent.summary_companion", ("count", companionCount)));
        if (!is1G1RActive)
        {
            lines.Add(LocalizedMessage.Create("torrent.summary_no_1g1r"));
        }

        return lines;
    }
}

/// <summary>A catalog a selection of the files of a torrent does not cover: MAME sets or software lists. Its message is translated.</summary>
public sealed class TorrentCatalogException(string message) : InvalidOperationException(message);
