using System.IO;
using System.IO.Hashing;
using System.Security.Cryptography;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// Recognition of a disc whose files were renamed: a descriptor names its tracks, so its CRC32 changes with their names
/// (a game the DAT renamed since, <c>(v1.1)</c> now <c>(Rev 1)</c>, or files named by hand), while the tracks keep theirs.
/// </summary>
public sealed partial class EntryClassifier
{
    /// <summary>
    /// The fingerprints of a descriptor the DAT does not know and of its tracks, as files of the game all its tracks are of:
    /// the descriptor, its tracks named as this game does, has the size and the CRC32 (and the SHA-1, when verified) of the
    /// descriptor of the DAT, which is the very file a sort writes
    /// (<see cref="FileTransferExecutor.RewriteDescriptor"/>). Nothing is guessed: <paramref name="fingerprints"/> is
    /// returned unchanged when a track is unknown or no game gives this content.
    /// </summary>
    internal EntryFingerprints RecognizeRenamedDescriptor(ScanEntry entry, EntryFingerprints fingerprints)
    {
        if (_datCatalog is null
            || entry.RelatedEntries.Count == 0
            || fingerprints.Main.ArchiveDamage is not null
            || !_opticalService.IsDescriptor(entry.DisplayName)
            || Knows(entry, fingerprints.Main))
        {
            return fingerprints;
        }

        var matches = entry.RelatedEntries.Select((track, i) => FindMatches(track, fingerprints.Related[i], out _)).ToList();
        if (matches.Exists(m => m.Count == 0))
        {
            return fingerprints;
        }

        byte[]? content = null;
        foreach (var game in matches[0].Select(_datCatalog.GetGameForEntry).OfType<DatGame>().Distinct())
        {
            // Tracks of the same content (silent ones) are those of the game in the order the descriptor lists them
            var tracks = new List<DatRomEntry>(matches.Count);
            foreach (var trackMatches in matches)
            {
                if (trackMatches.FirstOrDefault(m => ReferenceEquals(_datCatalog.GetGameForEntry(m), game) && !tracks.Contains(m)) is { } track)
                {
                    tracks.Add(track);
                }
            }

            var extension = Path.GetExtension(entry.DisplayName);
            var descriptors = game.Roms.Where(r => extension.Equals(Path.GetExtension(r.Name), StringComparison.OrdinalIgnoreCase)).ToList();
            if (tracks.Count < matches.Count || descriptors.Count == 0)
            {
                continue;
            }

            content ??= ReadDescriptor(entry);
            if (content is null)
            {
                return fingerprints;
            }

            var rewritten = FileTransferExecutor.RewriteDescriptor(
                content,
                entry.DisplayName,
                FileTransferExecutor.RenamedFiles(tracks.Select((track, i) => (entry.RelatedEntries[i].DisplayName, track.Name))),
                _opticalService);
            var main = fingerprints.Main with
            {
                Crc = Crc32.HashToUInt32(rewritten).ToString("x8"),
                Sha1 = _config.VerifySha1 ? Convert.ToHexStringLower(SHA1.HashData(rewritten)) : null,
                RewrittenSize = rewritten.Length
            };
            if (FindMatches(entry, main, out _).FirstOrDefault(descriptors.Contains) is { } descriptor)
            {
                return new EntryFingerprints(
                    main with { Entry = descriptor },
                    [.. fingerprints.Related.Select((fingerprint, i) => fingerprint with { Entry = tracks[i] })]);
            }
        }

        return fingerprints;
    }

    // The content of a descriptor: kept by the scan for a member of an archive, which may be long to open again
    private static byte[]? ReadDescriptor(ScanEntry entry)
    {
        if (entry.DescriptorContent is not null || !string.IsNullOrEmpty(entry.ArchiveMember))
        {
            return entry.DescriptorContent;
        }

        try
        {
            return entry.FileSize <= OpticalCompanionService.MaxDescriptorSize ? File.ReadAllBytes(entry.SourcePath) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Locked or removed since the scan: not recognized
            return null;
        }
    }
}
