using RomSieve.Core.Models;

namespace RomSieve.Core.Abstractions;

/// <summary>
/// Keeps the versions forced in the table of a torrent until its files are received, days later perhaps and after the
/// torrent is closed, to propose them again when a simulated source holds them. A sort applies none of them by itself.
/// </summary>
public interface ITorrentChoiceService
{
    /// <summary>The file that keeps them, next to the configuration.</summary>
    string FilePath { get; }

    /// <summary>
    /// Keeps the versions forced among the files of <paramref name="sent"/>, whose list was written or that a client
    /// received, for the DAT of <paramref name="config"/>. Those kept before for the same torrent stay, but for the games
    /// that <paramref name="sent"/> chooses again. Returns <c>false</c>, the reason being logged, when they cannot be kept.
    /// </summary>
    bool Save(TorrentSelectionResult sent, SortConfig config, Action<LogLevel, LocalizedMessage> log);

    /// <summary>
    /// The versions to propose for a source just simulated with <paramref name="config"/>, whose files are
    /// <paramref name="items"/>: those of the last torrent sent first, one torrent at a time; <c>null</c> when nothing is
    /// left to propose. The same DAT is needed, and a game with a version forced in the source is left alone.
    /// </summary>
    /// <param name="answered">
    /// What the user already answered for this source in this session, by torrent and game in the DAT: never proposed again,
    /// even once a version taken up is given up in the table.
    /// </param>
    TorrentChoiceProposal? Propose(
        SortConfig config,
        IReadOnlyCollection<ProcessItem> items,
        IReadOnlySet<(string InfoHash, string Game)> answered,
        Action<LogLevel, LocalizedMessage> log);

    /// <summary>
    /// Never proposes the versions of this torrent again for the sources of <paramref name="config"/>, unless other ones are
    /// forced in it later. Returns <c>false</c>, the reason being logged, when that cannot be kept.
    /// </summary>
    bool Decline(TorrentChoiceProposal proposal, SortConfig config, Action<LogLevel, LocalizedMessage> log);
}
