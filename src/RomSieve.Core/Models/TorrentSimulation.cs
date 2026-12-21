using RomSieve.Core.Services;

namespace RomSieve.Core.Models;

/// <summary>
/// What a torrent holds of an item (<see cref="ProcessItem.Torrent"/>): a game of the DAT its files are named as, or
/// files that are of none. Nothing is on the disk: the item is known by the names and the sizes of the torrent.
/// </summary>
/// <param name="Key">
/// Identity of the item from one simulation of the torrent to the next, in place of its path on the disk: two DATs of a
/// lot may give two games the same name.
/// </param>
/// <param name="Files">
/// Its files, in the order of the torrent, those that go with the game (<c>.sbi</c>) included. A file whose DAT nothing
/// tells is of an item of each DAT that knows its name.
/// </param>
/// <param name="Roms">
/// Names of the ROMs of the game the torrent holds; <c>null</c> when an archive or a folder stands for all of them, and
/// for the files of no game.
/// </param>
/// <param name="OutdoneBy">
/// The ROM the options would keep in its place if the torrent held it, whatever is decided of the game
/// (<see cref="BetterVersionOf"/>).
/// </param>
public sealed record TorrentRelease(string Key, IReadOnlyList<TorrentFile> Files, IReadOnlySet<string>? Roms = null, string? OutdoneBy = null)
{
    /// <summary>
    /// The ROM the options would keep in place of a kept item if the torrent held it; <c>null</c> for one left out, and for
    /// a version forced by hand, which the user prefers.
    /// </summary>
    public static string? BetterVersionOf(ProcessItem item) =>
        item.Status == FileStatus.Valid && !IsForced(item) ? item.Torrent?.OutdoneBy : null;

    /// <summary>Key of the reason of a version forced by hand that the collection already has.</summary>
    public const string ForcedOwnedReason = "reason.owned_manual";

    /// <summary>Whether an item is kept because the user forced its version, downloaded or already in the collection.</summary>
    internal static bool IsForced(ProcessItem item) => item.StatusReason?.Key is OneGameOneRomResolver.ManualWinnerReason or ForcedOwnedReason;

    /// <summary>Size of its files in the torrent, in bytes: what is downloaded, not the size of the ROMs of the DAT.</summary>
    public long Size { get; } = Files.Sum(f => f.Size);

    /// <summary>
    /// The file that names the item: the descriptor of a disc, otherwise the first one that does not only go with the game
    /// (an <c>.sbi</c>).
    /// </summary>
    public TorrentFile MainFile { get; } =
        Files.FirstOrDefault(f => !IsCompanion(f) && OpticalCompanionService.IsDescriptorFile(f.Path[^1]))
        ?? Files.FirstOrDefault(f => !IsCompanion(f))
        ?? Files[0];

    /// <summary>The files that come with <see cref="MainFile"/>, in the order of the torrent.</summary>
    public IEnumerable<TorrentFile> OtherFiles => Files.Where(f => !ReferenceEquals(f, MainFile));

    /// <summary>
    /// The files of <paramref name="items"/>, each once: several DATs may have a game that one file is named as.
    /// </summary>
    public static IEnumerable<TorrentFile> FilesOf(IEnumerable<ProcessItem> items) =>
        items.SelectMany(it => it.Torrent?.Files ?? []).DistinctBy(f => f.Number);

    private static bool IsCompanion(TorrentFile file) => file.Path[^1].EndsWith(".sbi", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The games of a torrent as the simulation of a sort shows those of a source: an item per game of the DAT, selected as
/// the choice of the files to download selects it, then the files of no game, non-conforming. In the order of the torrent.
/// </summary>
/// <param name="Items">
/// The items. Those of the torrent have a <see cref="ProcessItem.Torrent"/>; none has a target, since nothing is sorted.
/// Compared with a collection, those without are the versions it has of the games of the torrent, which the torrent does
/// not hold: they follow the first item of their game.
/// </param>
/// <param name="Selection">
/// The files to download, as <c>SelectTorrentFilesAsync</c> chooses them; <c>ChooseTorrentFiles</c> gives them again once
/// versions are forced by hand.
/// </param>
/// <param name="Stats">
/// The statistics of the items, in the sizes of the files of the torrent, each counted once. What the torrent holds of
/// the DAT is known by the names only (<see cref="ProcessStats.DatNameMatchedCount"/>).
/// </param>
/// <param name="DatCatalog">The DAT read, or the lot of DATs.</param>
public sealed record TorrentSimulation(
    IReadOnlyList<ProcessItem> Items,
    TorrentSelectionResult Selection,
    ProcessStats Stats,
    DatCatalog DatCatalog)
{
    /// <summary>The torrent read.</summary>
    public TorrentFileList Torrent => Selection.Torrent;

    /// <summary>What tells the files of the items; <c>null</c> for a simulation that RomSieve did not make.</summary>
    internal TorrentSelector? Selector { get; init; }
}
