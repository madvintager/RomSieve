using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// The games of a DAT that the files identified of a collection make (<see cref="OwnedGame"/>).
/// </summary>
internal static class OwnedGameFinder
{
    /// <summary>
    /// The games of <paramref name="catalog"/> whose ROMs were found by their content
    /// (<see cref="EntryClassifier.MatchedDatEntries"/>). A game is whole with all its ROMs, whatever file or name each one
    /// has. A game that lacks some is only incomplete when a file was identified as one of its own
    /// (<see cref="EntryClassifier.GameMatchedRoms"/>): the tracks several discs share would otherwise make an incomplete
    /// disc of each one the collection does not have.
    /// </summary>
    /// <param name="files">The files identified, of every DAT: the content of one may make the game of another DAT whole.</param>
    /// <param name="datName">The DAT in a lot; <c>null</c> for a DAT alone.</param>
    public static Dictionary<string, OwnedGame> Find(
        DatCatalog catalog,
        EntryClassifier classifier,
        IReadOnlyCollection<ProcessItem> files,
        string? datName)
    {
        var ownFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            if (file.DatGameName is { } name && string.Equals(file.DatName, datName, StringComparison.OrdinalIgnoreCase))
            {
                ownFiles.TryAdd(name, file.SourcePath);
            }
        }

        // Only read for a game none of whose files was identified as its own: the content of those of other games
        var byContent = new Lazy<Dictionary<(string Crc, long Size), string>>(() =>
        {
            var paths = new Dictionary<(string Crc, long Size), string>();
            foreach (var file in files.Where(f => !string.IsNullOrEmpty(f.Crc32)))
            {
                paths.TryAdd((KeyOf(file.Crc32), file.FileSize - file.CopierHeaderSize), file.SourcePath);
            }

            return paths;
        });

        var games = new Dictionary<string, OwnedGame>(StringComparer.OrdinalIgnoreCase);
        var matched = classifier.MatchedDatEntries;
        foreach (var game in matched.Select(catalog.GetGameForEntry).OfType<DatGame>().Distinct(ReferenceEqualityComparer.Instance).Cast<DatGame>())
        {
            // A ROM never dumped has no file in any collection
            var roms = game.Roms.Where(r => r.Status != DatRomStatus.NoDump).ToList();
            var found = roms.Where(matched.Contains).ToList();
            var isWhole = found.Count == roms.Count;
            if (!isWhole && !classifier.GameMatchedRoms.ContainsKey(game.Name))
            {
                continue;
            }

            var path = ownFiles.GetValueOrDefault(game.Name)
                ?? found.Select(r => byContent.Value.GetValueOrDefault((KeyOf(r.Crc), r.Size))).FirstOrDefault(p => p is not null)
                ?? string.Empty;
            games[game.Name] = new OwnedGame(
                path, isWhole ? null : found.Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase));
        }

        return games;
    }

    // A DAT may write a CRC32 without its leading zeros, or in upper case
    private static string KeyOf(string crc) => crc.TrimStart('0').ToLowerInvariant();
}
