using RomSieve.Core.Models;

namespace RomSieve.Core.Abstractions;

/// <summary>
/// The RetroAchievements data RomSieve compares its files with: the games that have achievements and the hashes they
/// recognize, downloaded system by system with the key of the user (<c>API_GetGameList</c>) only when asked, and kept in
/// <c>retroachievements_cache.json</c> next to the CRC cache. A sort only reads the cache: it never reaches the network.
/// The key of the user is kept in <c>retroachievements.json</c>, next to the configuration file in use, never in
/// <c>config.json</c> nor in a profile.
/// </summary>
/// <remarks>
/// The API is used as RetroAchievements asks, reasonably and with as much cache as possible: one request per system, one
/// at a time with a pause between two, never twice in 24 hours for a system, only the systems whose hashes RomSieve
/// computes, and a stop at the first refusal (key refused, server that asks to wait, server error, no answer). The key
/// never appears in a message, a result or a log.
/// </remarks>
public interface IRetroAchievementsService
{
    /// <summary>Path of the cache, <c>retroachievements_cache.json</c>.</summary>
    string CachePath { get; }

    /// <summary>Path of the file of the key, <c>retroachievements.json</c>.</summary>
    string KeyPath { get; }

    /// <summary>
    /// The RetroAchievements systems whose hashes RomSieve computes, in increasing order: those an update may download
    /// (« All systems »).
    /// </summary>
    IReadOnlyList<int> SupportedSystems { get; }

    /// <summary>
    /// Reads the cache. A missing file gives no data; an unreadable one, or one written by a newer version, gives no data
    /// and a warning, never an exception.
    /// </summary>
    RetroAchievementsSnapshot Load();

    /// <summary>The key of the user, or <c>null</c> without a key or for a file that cannot be read.</summary>
    string? LoadApiKey();

    /// <summary>
    /// Keeps the key of the user, written in one step and readable by the user alone where the system allows it; an empty
    /// key removes the file. Throws <see cref="IOException"/> or <see cref="UnauthorizedAccessException"/> when the file
    /// cannot be written.
    /// </summary>
    void SaveApiKey(string? apiKey);

    /// <summary>
    /// Downloads the data of <paramref name="systemIds"/> with <paramref name="apiKey"/>, one system at a time, and writes
    /// the cache after each system received. A system downloaded less than 24 hours ago, or one whose hashes RomSieve does
    /// not compute, is not asked. Never throws for an answer of the server, the network or a cancellation: the result says
    /// what happened (<see cref="RetroAchievementsUpdateResult.Stop"/>).
    /// </summary>
    Task<RetroAchievementsUpdateResult> UpdateAsync(
        string apiKey,
        IReadOnlyCollection<int> systemIds,
        IProgress<RetroAchievementsUpdateProgress>? progress = null,
        CancellationToken cancellationToken = default);
}
