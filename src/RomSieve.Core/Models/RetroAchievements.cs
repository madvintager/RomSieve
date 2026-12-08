namespace RomSieve.Core.Models;

/// <summary>
/// How RetroAchievements computes the hash of a game of a system, as the frontend table gives it for each platform
/// (<c>retroachievements.method</c> of <c>Resources/frontends/platforms.json</c>).
/// </summary>
public enum RetroAchievementsHashMethod
{
    /// <summary><c>md5</c>: MD5 of the whole file.</summary>
    Md5,

    /// <summary><c>md5_after_header</c>: MD5 of the data after a header, when the file has one by the rule of the system.</summary>
    Md5AfterHeader,

    /// <summary><c>md5_big_endian</c>: MD5 of the big-endian form of the ROM (Nintendo 64).</summary>
    Md5BigEndian,

    /// <summary><c>md5_per_disk</c>: MD5 of each disk image; RomSieve does not compute it yet.</summary>
    Md5PerDisk,

    /// <summary><c>custom</c>: a part of the disc or of its executable, read in its file system; never computed.</summary>
    Custom
}

/// <summary>
/// The RetroAchievements systems of a platform of the frontend table and the way their hashes are computed. A platform has
/// one system, sometimes several.
/// </summary>
/// <param name="Ids">Numbers of the RetroAchievements systems (<c>API_GetConsoleIDs</c>).</param>
/// <param name="Method">How RetroAchievements hashes a game of these systems.</param>
public sealed record RetroAchievementsSystem(IReadOnlyList<int> Ids, RetroAchievementsHashMethod Method)
{
    /// <summary>Whether RomSieve computes the hashes of this method, and so downloads the data of these systems.</summary>
    public bool IsSupported => Method is RetroAchievementsHashMethod.Md5
        or RetroAchievementsHashMethod.Md5AfterHeader
        or RetroAchievementsHashMethod.Md5BigEndian;
}

/// <summary>A game of RetroAchievements that has achievements, and the hashes of the files it recognizes.</summary>
/// <param name="Id">Number of the game at RetroAchievements.</param>
/// <param name="Title">Title as RetroAchievements gives it, tags included (<c>~Hack~</c>, <c>[Subset - …]</c>).</param>
/// <param name="Achievements">Number of achievements.</param>
/// <param name="Points">Points of its achievements.</param>
/// <param name="Hashes">MD5 hashes it recognizes, in lower case.</param>
public sealed record RetroAchievementsGame(int Id, string Title, int Achievements, int Points, IReadOnlyList<string> Hashes);

/// <summary>The games of a RetroAchievements system downloaded at a given time, indexed by the MD5 of their hashes.</summary>
public sealed class RetroAchievementsSystemData
{
    private readonly Dictionary<string, RetroAchievementsGame> _byHash = new(StringComparer.OrdinalIgnoreCase);

    public RetroAchievementsSystemData(int id, DateTimeOffset downloadedAt, IReadOnlyList<RetroAchievementsGame> games)
    {
        ArgumentNullException.ThrowIfNull(games);
        Id = id;
        DownloadedAt = downloadedAt;
        Games = games;
        foreach (var game in games)
        {
            foreach (var hash in game.Hashes)
            {
                // A hash belongs to one game of a system: the first one is kept if the data ever said otherwise
                _byHash.TryAdd(hash, game);
            }
        }
    }

    /// <summary>Number of the system at RetroAchievements.</summary>
    public int Id { get; }

    /// <summary>When the data of the system was downloaded.</summary>
    public DateTimeOffset DownloadedAt { get; }

    /// <summary>Games of the system that have achievements, in the order of the answer.</summary>
    public IReadOnlyList<RetroAchievementsGame> Games { get; }

    /// <summary>The game a hash belongs to, whatever its case; <c>null</c> for a hash no game of the system has.</summary>
    public RetroAchievementsGame? FindByMd5(string md5) =>
        string.IsNullOrEmpty(md5) ? null : _byHash.GetValueOrDefault(md5);
}

/// <summary>
/// The cached RetroAchievements data: the systems downloaded, and the time before which no update may be tried after the
/// server asked to wait (<c>429 Too Many Requests</c>).
/// </summary>
public sealed class RetroAchievementsData
{
    public RetroAchievementsData(IReadOnlyDictionary<int, RetroAchievementsSystemData> systems, DateTimeOffset? retryAfter)
    {
        ArgumentNullException.ThrowIfNull(systems);
        Systems = systems;
        RetryAfter = retryAfter;
    }

    /// <summary>No system, nothing to wait for.</summary>
    public static RetroAchievementsData Empty { get; } = new(new Dictionary<int, RetroAchievementsSystemData>(), null);

    /// <summary>Data of each system downloaded, by its number.</summary>
    public IReadOnlyDictionary<int, RetroAchievementsSystemData> Systems { get; }

    /// <summary>Time before which no update is tried; <c>null</c> when the server asked nothing.</summary>
    public DateTimeOffset? RetryAfter { get; }

    /// <summary>
    /// The game of one of <paramref name="systemIds"/> a hash belongs to, searched in these systems only (a ROM can exist on
    /// two systems, its achievements working on one of them); <c>null</c> when none has it.
    /// </summary>
    public RetroAchievementsGame? Find(IEnumerable<int> systemIds, string md5) => FindWithSystem(systemIds, md5)?.Game;

    /// <summary>The game a hash belongs to and its system, as <see cref="Find"/> searches it; <c>null</c> when none has it.</summary>
    public (RetroAchievementsGame Game, int SystemId)? FindWithSystem(IEnumerable<int> systemIds, string md5)
    {
        ArgumentNullException.ThrowIfNull(systemIds);
        foreach (var id in systemIds)
        {
            if (Systems.TryGetValue(id, out var system) && system.FindByMd5(md5) is { } game)
            {
                return (game, id);
            }
        }

        return null;
    }
}

/// <summary>
/// What RetroAchievements says of a file of a DAT its data covers (<see cref="ParsedRomName.RetroAchievements"/>): the
/// game whose hashes hold the hash of the file, or <c>null</c> when none does (not recognized). A file whose recognition
/// is unknown (a DAT the data does not cover, a file that could not be read) has no recognition at all.
/// </summary>
/// <param name="Game">The game recognized; <c>null</c> for a file RetroAchievements does not recognize.</param>
/// <param name="SystemId">The RetroAchievements system the hash was searched in, or found in.</param>
public sealed record RetroAchievementsRecognition(RetroAchievementsGame? Game, int SystemId)
{
    /// <summary>Not recognized in <paramref name="systemId"/>.</summary>
    public static RetroAchievementsRecognition NotRecognized(int systemId) => new(null, systemId);

    public bool IsRecognized => Game is not null;
}

/// <summary>The cached data as read from the disk, with the warning of a file that could not be read.</summary>
public sealed record RetroAchievementsSnapshot(RetroAchievementsData Data, LocalizedMessage? Warning);

/// <summary>What an update did with a system it was asked for.</summary>
public enum RetroAchievementsSystemStatus
{
    /// <summary>Downloaded and written to the cache.</summary>
    Downloaded,

    /// <summary>Not asked again: its data was downloaded less than 24 hours ago.</summary>
    UpToDate,

    /// <summary>Asked, but the answer could not be used: the system keeps its previous data.</summary>
    Failed,

    /// <summary>Not asked: the update stopped before it (refused key, server that asked to wait, cancellation…).</summary>
    NotRequested,

    /// <summary>Never asked: RomSieve does not compute the hashes of the system.</summary>
    Unsupported
}

/// <summary>What an update did with a system: <paramref name="HttpStatus"/> gives the answer of a system that failed by it.</summary>
/// <param name="SystemId">Number of the system.</param>
/// <param name="Status">What was done.</param>
/// <param name="GameCount">Games of the system in the cache after the update.</param>
/// <param name="HttpStatus">HTTP status of a system that failed by its answer; <c>null</c> for an unreadable answer.</param>
public sealed record RetroAchievementsSystemOutcome(int SystemId, RetroAchievementsSystemStatus Status, int GameCount, int? HttpStatus = null);

/// <summary>Why an update stopped before the end of its systems.</summary>
public enum RetroAchievementsUpdateStop
{
    /// <summary>Every system was handled.</summary>
    None,

    /// <summary>The server refused the key (401 or 403): no system can be downloaded with it.</summary>
    KeyRefused,

    /// <summary>The server asked to wait (429): no update before <see cref="RetroAchievementsData.RetryAfter"/>.</summary>
    TooManyRequests,

    /// <summary>Not tried: the server had asked to wait until <see cref="RetroAchievementsData.RetryAfter"/>.</summary>
    RetryLater,

    /// <summary>The server failed (5xx): the next systems are not asked.</summary>
    ServerError,

    /// <summary>No answer (network, name resolution, time out): the next systems are not asked.</summary>
    NetworkError,

    /// <summary>The cache could not be written: the next systems are not asked, their download would be lost.</summary>
    CacheNotWritten,

    /// <summary>The update was cancelled; the systems already downloaded stay in the cache.</summary>
    Cancelled
}

/// <summary>
/// Result of an update of the RetroAchievements data: the data after it, what was done with each system asked for, and
/// why it stopped early. Never holds the key of the user.
/// </summary>
/// <param name="Data">The cached data after the update.</param>
/// <param name="Systems">What was done with each system asked for, in their order.</param>
/// <param name="Stop">Why the update stopped before the end of its systems.</param>
/// <param name="HttpStatus">HTTP status of the answer that stopped it, when an answer did.</param>
public sealed record RetroAchievementsUpdateResult(
    RetroAchievementsData Data,
    IReadOnlyList<RetroAchievementsSystemOutcome> Systems,
    RetroAchievementsUpdateStop Stop,
    int? HttpStatus = null)
{
    /// <summary>Whether every system asked for is now in the cache, up to date or just downloaded.</summary>
    public bool Succeeded => Stop == RetroAchievementsUpdateStop.None
        && Systems.All(s => s.Status is RetroAchievementsSystemStatus.Downloaded or RetroAchievementsSystemStatus.UpToDate or RetroAchievementsSystemStatus.Unsupported);
}

/// <summary>Progress of an update: <paramref name="Done"/> systems of <paramref name="Total"/> to download, the next one being <paramref name="SystemId"/>.</summary>
public sealed record RetroAchievementsUpdateProgress(int Done, int Total, int SystemId);
