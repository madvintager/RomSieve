namespace RomSieve.Core.Models;

/// <summary>
/// A version forced by hand among the files to download of a torrent, known by its game in the DAT: the file received may
/// have another name (a former name of the DAT, an archive), but a sort identifies it as this game.
/// </summary>
/// <param name="Dat">The DAT of <paramref name="Game"/>, which another DAT of a lot may know too.</param>
/// <param name="Game">Its game in the DAT.</param>
/// <param name="GameKey">Key of the game it is a version of (<c>SerializeCanonicalGameKey</c>).</param>
public sealed record TorrentForcedVersion(string? Dat, string Game, string GameKey);

/// <summary>
/// Versions forced in the table of a torrent that a simulated source holds, with at least one that its sort would leave
/// out: the user says whether they are forced there too.
/// </summary>
/// <param name="InfoHash">Identifier of the torrent (<see cref="TorrentFileList.InfoHashV1"/>).</param>
/// <param name="Torrent">Name of the torrent.</param>
/// <param name="Winners">
/// The files of the source to force, by the key of their game, as <see cref="FilterConfig.Manual1G1RWinners"/> has them.
/// </param>
/// <param name="Games">Their games in the DAT, every disk of a set included.</param>
/// <param name="LeftOut">One game in the DAT per version that the sort would leave out; never empty.</param>
public sealed record TorrentChoiceProposal(
    string InfoHash,
    string Torrent,
    IReadOnlyDictionary<string, string> Winners,
    IReadOnlyList<string> Games,
    IReadOnlyList<string> LeftOut)
{
    /// <summary>The names of <see cref="LeftOut"/>, those of a long list being counted.</summary>
    public LocalizedMessage LeftOutNames => TorrentSelectionResult.NameForcedVersions(LeftOut);
}
