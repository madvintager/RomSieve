namespace RomSieve.Core.Models;

/// <summary>
/// A game of a DAT that a collection holds.
/// </summary>
/// <param name="Path">Where it is on the disk: its file, its descriptor, or the archive that holds it.</param>
/// <param name="Roms">The ROMs of the game the collection has, by name, when it lacks some; <c>null</c> for a whole game.</param>
/// <param name="IsKnownByName">Whether only the name of a CHD or of an RVZ tells it, not its content.</param>
public sealed record OwnedGame(string Path, IReadOnlySet<string>? Roms = null, bool IsKnownByName = false)
{
    /// <summary>Whether the collection has every ROM of the game that was ever dumped.</summary>
    public bool IsWhole => Roms is null;

    /// <summary>
    /// Whether the torrent has nothing to add to it: a whole game, or one of which the torrent holds no more files
    /// (the two are never added up: nothing would put their halves together).
    /// </summary>
    public bool IsEnough { get; init; } = Roms is null;
}

/// <summary>
/// The games of a DAT that a collection holds, by name (case ignored). The numbers and the version of the DAT tell that it
/// is still the one the collection was compared with (<see cref="OwnedCollection.IsReadWith"/>).
/// </summary>
public sealed record OwnedDat(string Name, string Version, int GameCount, int RomCount, IReadOnlyDictionary<string, OwnedGame> Games);

/// <summary>
/// The games of the DATs that the folders of a collection hold, found by the content of the files as a sort finds them
/// (<see cref="Abstractions.ISortProcessorService.ReadCollectionAsync"/>), whatever the filters and the 1G1R say of them:
/// changing those does not ask to read it again. No file is remembered but the one of each game.
/// </summary>
public sealed class OwnedCollection
{
    private readonly CollectionReading _reading;

    internal OwnedCollection(CollectionReading reading, IReadOnlyList<OwnedDat> dats, int fileCount, int unknownCount, long totalBytes)
    {
        _reading = reading;
        Dats = dats;
        FileCount = fileCount;
        UnknownCount = unknownCount;
        TotalBytes = totalBytes;
    }

    /// <summary>The folders read, each with its subfolders.</summary>
    public IReadOnlyList<string> Folders => _reading.Folders;

    /// <summary>What the collection holds of each DAT, in the order of the lot; a single one for a DAT alone.</summary>
    public IReadOnlyList<OwnedDat> Dats { get; }

    /// <summary>Files read, those inside the archives counted one by one.</summary>
    public int FileCount { get; }

    /// <summary>Files that are of no game of the DATs, neither by their content nor by the name of a CHD or of an RVZ.</summary>
    public int UnknownCount { get; }

    /// <summary>Size of the files read, in bytes.</summary>
    public long TotalBytes { get; }

    /// <summary>Games the collection has whole, those known by name included.</summary>
    public int WholeCount => Dats.Sum(d => d.Games.Values.Count(g => g.IsWhole));

    /// <summary>Games the collection has files of, but not all of them.</summary>
    public int IncompleteCount => Dats.Sum(d => d.Games.Values.Count(g => !g.IsWhole));

    /// <summary>Games only the name of a CHD or of an RVZ tells.</summary>
    public int KnownByNameCount => Dats.Sum(d => d.Games.Values.Count(g => g.IsKnownByName));

    /// <summary>
    /// Whether reading <paramref name="folders"/> with the options of <paramref name="config"/> would read the same files
    /// the same way: same folders, same DATs, same options of identification. The content of the folders may have changed.
    /// </summary>
    public bool IsReadFor(SortConfig config, IReadOnlyList<string> folders) => _reading.IsSameAs(CollectionReading.Of(config, folders));

    /// <summary>
    /// Whether <paramref name="catalog"/> is the one the collection was compared with, though read again: a DAT replaced
    /// on the disk since may name its games otherwise.
    /// </summary>
    internal bool IsReadWith(DatCatalog catalog, string? datFile)
    {
        var dats = Describe(catalog, datFile);
        return dats.Count == Dats.Count && dats.Zip(Dats).All(pair =>
            pair.First == (pair.Second.Name, pair.Second.Version, pair.Second.GameCount, pair.Second.RomCount));
    }

    /// <summary>What tells the DATs of a catalog apart from another reading of them, without the games of a lot.</summary>
    internal static List<(string Name, string Version, int GameCount, int RomCount)> Describe(DatCatalog catalog, string? datFile) =>
        catalog.Dats is { } dats
            ? [.. dats.Select(d => (d.Name, d.Header.Version, d.Summary.GameCount, d.Summary.RomCount))]
            : [(catalog.SingleDatName(datFile) ?? string.Empty, catalog.Header.Version, catalog.Games.Count, catalog.Entries.Count)];
}

/// <summary>What the games found in a collection depend on, beside the content of its folders.</summary>
internal sealed record CollectionReading(
    IReadOnlyList<string> Folders,
    string DatFile,
    bool DatRecursive,
    IReadOnlyList<string> ExcludedDats,
    string PatchDir,
    bool ScanArchives,
    bool DetectCopierHeaders,
    bool VerifySha1,
    bool VerifyArchiveContents)
{
    public static CollectionReading Of(SortConfig config, IReadOnlyList<string> folders) => new(
        [.. folders],
        config.DatFile ?? string.Empty,
        config.DatRecursive,
        [.. new DatFolderOptions(ExcludedDats: config.ExcludedDats).ExcludedNames().Order(StringComparer.OrdinalIgnoreCase)],
        config.PatchDir ?? string.Empty,
        config.Filters.ScanArchives,
        config.Filters.DetectCopierHeaders,
        config.VerifySha1,
        config.VerifyArchiveContents);

    public bool IsSameAs(CollectionReading other) =>
        this with { Folders = other.Folders, ExcludedDats = other.ExcludedDats } == other
        && ExcludedDats.SequenceEqual(other.ExcludedDats, StringComparer.OrdinalIgnoreCase)
        && Services.SortConfigValidator.AreSameSources(Folders, other.Folders);
}
