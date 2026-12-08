using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// The RetroAchievements data and the key of the user (<see cref="IRetroAchievementsService"/>). The cache is read again at
/// each use: an update made meanwhile by the command line is seen by the interface.
/// </summary>
/// <remarks>
/// Cache format (<see cref="CacheFormatVersion"/>), compact, only what RomSieve uses:
/// <code>
/// { "version": 1, "retry_after": "2026-12-08T19:00:00+00:00",
///   "systems": [ { "id": 7, "downloaded_at": "2026-12-08T18:38:17+00:00",
///                  "games": [ { "id": 1, "title": "…", "achievements": 40, "points": 400, "hashes": ["…"] } ] } ] }
/// </code>
/// Key format (<see cref="KeyFormatVersion"/>): <c>{ "version": 1, "api_key": "…" }</c>.
/// </remarks>
public sealed class RetroAchievementsService : IRetroAchievementsService
{
    public const string CacheFileName = "retroachievements_cache.json";
    public const string KeyFileName = "retroachievements.json";

    /// <summary>Written in the cache; a file of a newer version is not read.</summary>
    internal const int CacheFormatVersion = 1;

    /// <summary>Written in the file of the key.</summary>
    internal const int KeyFormatVersion = 1;

    /// <summary>A system downloaded less than this long ago is not asked again.</summary>
    public static readonly TimeSpan MinimumInterval = TimeSpan.FromHours(24);

    /// <summary>Pause between two requests.</summary>
    public static readonly TimeSpan PauseBetweenRequests = TimeSpan.FromSeconds(2);

    /// <summary>Wait after a <c>429</c> whose answer says nothing of it.</summary>
    public static readonly TimeSpan DefaultRetryAfter = TimeSpan.FromHours(1);

    /// <summary>Time out of a request (the largest answer measured arrives in less than half a second).</summary>
    public static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(60);

    internal const string ApiBase = "https://retroachievements.org/API/";

    private static readonly JsonSerializerOptions AnswerOptions = new()
    {
        // The documentation shows both "Hashes" and "hashes"
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    private readonly HttpClient _httpClient;
    private readonly TimeProvider _clock;
    private readonly HashSet<int> _supported;
    private readonly SemaphoreSlim _updateLock = new(1, 1);
    private readonly object _keyLock = new();

    public RetroAchievementsService(
        string cachePath,
        string keyPath,
        HttpClient httpClient,
        IFrontendPlatformService platforms,
        TimeProvider clock)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cachePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(keyPath);
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(platforms);
        ArgumentNullException.ThrowIfNull(clock);
        CachePath = cachePath;
        KeyPath = keyPath;
        _httpClient = httpClient;
        _clock = clock;
        _supported = [.. platforms.Platforms
            .Select(p => p.RetroAchievements)
            .Where(r => r is { IsSupported: true })
            .SelectMany(r => r!.Ids)];
        SupportedSystems = [.. _supported.Order()];
    }

    public string CachePath { get; }

    public string KeyPath { get; }

    public IReadOnlyList<int> SupportedSystems { get; }

    /// <summary>The pause between two requests (tests: none, or a counted one).</summary>
    internal Func<TimeSpan, CancellationToken, Task> Pause { get; set; } = (delay, ct) => Task.Delay(delay, ct);

    /// <summary>The cache next to a CRC cache (<see cref="ICrcCacheService.CachePath"/>), as the caches are placed.</summary>
    public static string CachePathNextTo(string crcCachePath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(crcCachePath)) ?? string.Empty, CacheFileName);

    /// <summary>The file of the key next to a configuration file, as the journals and the profiles are placed.</summary>
    public static string KeyPathNextTo(string configFilePath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(configFilePath)) ?? string.Empty, KeyFileName);

    /// <summary>The HTTP client of the service: compressed answers, and a time out suited to the largest ones.</summary>
    public static HttpClient CreateHttpClient() => new(CreateHandler()) { Timeout = RequestTimeout };

    /// <summary>The handler of <see cref="CreateHttpClient"/>, which asks for compressed answers (the server sends Brotli).</summary>
    internal static SocketsHttpHandler CreateHandler() => new()
    {
        AutomaticDecompression = DecompressionMethods.All,
        PooledConnectionLifetime = TimeSpan.FromMinutes(15)
    };

    // =========================================================================
    // Cache
    // =========================================================================

    public RetroAchievementsSnapshot Load()
    {
        if (!File.Exists(CachePath))
        {
            return new RetroAchievementsSnapshot(RetroAchievementsData.Empty, null);
        }

        try
        {
            using var stream = File.OpenRead(CachePath);
            using var document = JsonDocument.Parse(stream);
            var root = document.RootElement;
            var version = root.TryGetProperty("version", out var v) && v.TryGetInt32(out var number) ? number : CacheFormatVersion;
            if (version > CacheFormatVersion)
            {
                return new RetroAchievementsSnapshot(
                    RetroAchievementsData.Empty,
                    LocalizedMessage.Create("log.retroachievements_cache_newer", ("path", CachePath)));
            }

            return new RetroAchievementsSnapshot(ReadCache(root), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or FormatException or KeyNotFoundException)
        {
            return new RetroAchievementsSnapshot(
                RetroAchievementsData.Empty,
                LocalizedMessage.Create("log.retroachievements_cache_unreadable", ("path", CachePath)));
        }
    }

    private static RetroAchievementsData ReadCache(JsonElement root)
    {
        var systems = new Dictionary<int, RetroAchievementsSystemData>();
        if (root.TryGetProperty("systems", out var entries))
        {
            foreach (var entry in entries.EnumerateArray())
            {
                var id = entry.GetProperty("id").GetInt32();
                var downloadedAt = DateTimeOffset.Parse(entry.GetProperty("downloaded_at").GetString() ?? string.Empty, CultureInfo.InvariantCulture);
                var games = new List<RetroAchievementsGame>();
                foreach (var game in entry.GetProperty("games").EnumerateArray())
                {
                    games.Add(new RetroAchievementsGame(
                        game.GetProperty("id").GetInt32(),
                        game.TryGetProperty("title", out var title) ? title.GetString() ?? string.Empty : string.Empty,
                        game.TryGetProperty("achievements", out var achievements) ? achievements.GetInt32() : 0,
                        game.TryGetProperty("points", out var points) ? points.GetInt32() : 0,
                        game.TryGetProperty("hashes", out var hashes) ? NormalizeHashes(hashes.EnumerateArray().Select(h => h.GetString())) : []));
                }

                systems[id] = new RetroAchievementsSystemData(id, downloadedAt, games);
            }
        }

        DateTimeOffset? retryAfter = root.TryGetProperty("retry_after", out var retry) && retry.ValueKind == JsonValueKind.String
            ? DateTimeOffset.Parse(retry.GetString() ?? string.Empty, CultureInfo.InvariantCulture)
            : null;
        return new RetroAchievementsData(systems, retryAfter);
    }

    private async Task SaveAsync(RetroAchievementsData data, CancellationToken cancellationToken)
    {
        var dir = Path.GetDirectoryName(CachePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        await AtomicFile.WriteAsync(CachePath, async (stream, ct) =>
        {
            await using var writer = new Utf8JsonWriter(stream);
            writer.WriteStartObject();
            writer.WriteNumber("version", CacheFormatVersion);
            if (data.RetryAfter is { } retryAfter)
            {
                writer.WriteString("retry_after", retryAfter.ToString("O", CultureInfo.InvariantCulture));
            }

            writer.WriteStartArray("systems");
            foreach (var system in data.Systems.Values.OrderBy(s => s.Id))
            {
                writer.WriteStartObject();
                writer.WriteNumber("id", system.Id);
                writer.WriteString("downloaded_at", system.DownloadedAt.ToString("O", CultureInfo.InvariantCulture));
                writer.WriteStartArray("games");
                foreach (var game in system.Games)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("id", game.Id);
                    writer.WriteString("title", game.Title);
                    writer.WriteNumber("achievements", game.Achievements);
                    writer.WriteNumber("points", game.Points);
                    writer.WriteStartArray("hashes");
                    foreach (var hash in game.Hashes)
                    {
                        writer.WriteStringValue(hash);
                    }

                    writer.WriteEndArray();
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
            await writer.FlushAsync(ct).ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);
    }

    // =========================================================================
    // Key
    // =========================================================================

    public string? LoadApiKey()
    {
        lock (_keyLock)
        {
            if (!File.Exists(KeyPath))
            {
                return null;
            }

            try
            {
                using var stream = File.OpenRead(KeyPath);
                using var document = JsonDocument.Parse(stream);
                var key = document.RootElement.TryGetProperty("api_key", out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()?.Trim()
                    : null;
                return string.IsNullOrEmpty(key) ? null : key;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
            {
                return null;
            }
        }
    }

    public void SaveApiKey(string? apiKey)
    {
        var key = apiKey?.Trim();
        lock (_keyLock)
        {
            if (string.IsNullOrEmpty(key))
            {
                if (File.Exists(KeyPath))
                {
                    File.Delete(KeyPath);
                }

                return;
            }

            var dir = Path.GetDirectoryName(KeyPath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            AtomicFile.Write(KeyPath, stream =>
            {
                using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
                writer.WriteStartObject();
                writer.WriteNumber("version", KeyFormatVersion);
                writer.WriteString("api_key", key);
                writer.WriteEndObject();
            });

            // A key is kept like a password: readable by the user alone where the system has such rights
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(KeyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
    }

    // =========================================================================
    // Update
    // =========================================================================

    public async Task<RetroAchievementsUpdateResult> UpdateAsync(
        string apiKey,
        IReadOnlyCollection<int> systemIds,
        IProgress<RetroAchievementsUpdateProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(apiKey);
        ArgumentNullException.ThrowIfNull(systemIds);
        var requested = systemIds.Distinct().ToList();

        try
        {
            await _updateLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            var current = Load().Data;
            return new RetroAchievementsUpdateResult(current, [.. requested.Select(id => Outcome(current, id, RetroAchievementsSystemStatus.NotRequested))], RetroAchievementsUpdateStop.Cancelled);
        }

        try
        {
            return await UpdateLockedAsync(apiKey.Trim(), requested, progress, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _updateLock.Release();
        }
    }

    private async Task<RetroAchievementsUpdateResult> UpdateLockedAsync(
        string apiKey,
        List<int> requested,
        IProgress<RetroAchievementsUpdateProgress>? progress,
        CancellationToken cancellationToken)
    {
        var data = Load().Data;
        var statuses = new Dictionary<int, (RetroAchievementsSystemStatus Status, int? HttpStatus)>();
        var now = _clock.GetUtcNow();

        if (data.RetryAfter is { } waitUntil && now < waitUntil)
        {
            return Result(data, requested, statuses, RetroAchievementsUpdateStop.RetryLater, null);
        }

        var pending = new List<int>();
        foreach (var id in requested)
        {
            if (!_supported.Contains(id))
            {
                statuses[id] = (RetroAchievementsSystemStatus.Unsupported, null);
            }
            else if (data.Systems.TryGetValue(id, out var cached) && now - cached.DownloadedAt < MinimumInterval && cached.DownloadedAt <= now)
            {
                statuses[id] = (RetroAchievementsSystemStatus.UpToDate, null);
            }
            else
            {
                pending.Add(id);
            }
        }

        for (var index = 0; index < pending.Count; index++)
        {
            var id = pending[index];
            progress?.Report(new RetroAchievementsUpdateProgress(index, pending.Count, id));
            try
            {
                if (index > 0)
                {
                    await Pause(PauseBetweenRequests, cancellationToken).ConfigureAwait(false);
                }

                cancellationToken.ThrowIfCancellationRequested();
                var answer = await RequestAsync(apiKey, id, cancellationToken).ConfigureAwait(false);
                switch (answer.Kind)
                {
                    case AnswerKind.Games:
                        data = With(data, new RetroAchievementsSystemData(id, _clock.GetUtcNow(), answer.Games!), retryAfter: null);
                        statuses[id] = (RetroAchievementsSystemStatus.Downloaded, null);
                        if (!await TrySaveAsync(data).ConfigureAwait(false))
                        {
                            statuses[id] = (RetroAchievementsSystemStatus.Failed, null);
                            return Result(Load().Data, requested, statuses, RetroAchievementsUpdateStop.CacheNotWritten, null);
                        }

                        break;
                    case AnswerKind.SystemFailed:
                        statuses[id] = (RetroAchievementsSystemStatus.Failed, answer.HttpStatus);
                        break;
                    case AnswerKind.TooManyRequests:
                        data = With(data, null, _clock.GetUtcNow() + (answer.RetryAfter ?? DefaultRetryAfter));
                        statuses[id] = (RetroAchievementsSystemStatus.Failed, answer.HttpStatus);
                        await TrySaveAsync(data).ConfigureAwait(false);
                        return Result(data, requested, statuses, RetroAchievementsUpdateStop.TooManyRequests, answer.HttpStatus);
                    case AnswerKind.KeyRefused:
                        statuses[id] = (RetroAchievementsSystemStatus.Failed, answer.HttpStatus);
                        return Result(data, requested, statuses, RetroAchievementsUpdateStop.KeyRefused, answer.HttpStatus);
                    case AnswerKind.ServerError:
                        statuses[id] = (RetroAchievementsSystemStatus.Failed, answer.HttpStatus);
                        return Result(data, requested, statuses, RetroAchievementsUpdateStop.ServerError, answer.HttpStatus);
                    default:
                        statuses[id] = (RetroAchievementsSystemStatus.Failed, null);
                        return Result(data, requested, statuses, RetroAchievementsUpdateStop.NetworkError, null);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return Result(data, requested, statuses, RetroAchievementsUpdateStop.Cancelled, null);
            }
        }

        progress?.Report(new RetroAchievementsUpdateProgress(pending.Count, pending.Count, 0));
        return Result(data, requested, statuses, RetroAchievementsUpdateStop.None, null);
    }

    private enum AnswerKind
    {
        Games,
        SystemFailed,
        TooManyRequests,
        KeyRefused,
        ServerError,
        NoAnswer
    }

    private sealed record Answer(AnswerKind Kind, List<RetroAchievementsGame>? Games = null, int? HttpStatus = null, TimeSpan? RetryAfter = null);

    /// <summary>
    /// Asks the games of a system. Nothing of the exceptions is kept: their messages may name the request, and so the key.
    /// </summary>
    private async Task<Answer> RequestAsync(string apiKey, int systemId, CancellationToken cancellationToken)
    {
        try
        {
            using var request = new HttpRequestMessage(
                HttpMethod.Get,
                $"{ApiBase}API_GetGameList.php?i={systemId.ToString(CultureInfo.InvariantCulture)}&f=1&h=1&y={Uri.EscapeDataString(apiKey)}");
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("RomSieve", ProductVersion.Current));
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue($"({OperatingSystemName()})"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

            using var response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            switch (response.StatusCode)
            {
                case HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden:
                    return new Answer(AnswerKind.KeyRefused, HttpStatus: status);
                case HttpStatusCode.TooManyRequests:
                    return new Answer(AnswerKind.TooManyRequests, HttpStatus: status, RetryAfter: RetryAfterOf(response));
            }

            if (status >= 500)
            {
                return new Answer(AnswerKind.ServerError, HttpStatus: status);
            }

            if (!response.IsSuccessStatusCode)
            {
                return new Answer(AnswerKind.SystemFailed, HttpStatus: status);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var games = await ReadGamesAsync(stream, cancellationToken).ConfigureAwait(false);
            return games is null ? new Answer(AnswerKind.SystemFailed) : new Answer(AnswerKind.Games, games);
        }
        catch (HttpRequestException)
        {
            return new Answer(AnswerKind.NoAnswer);
        }
        catch (IOException)
        {
            return new Answer(AnswerKind.NoAnswer);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The time out of the client
            return new Answer(AnswerKind.NoAnswer);
        }
    }

    /// <summary>The games of an answer, read as they arrive; <c>null</c> for an answer that is not a list of games.</summary>
    private static async Task<List<RetroAchievementsGame>?> ReadGamesAsync(Stream stream, CancellationToken cancellationToken)
    {
        try
        {
            var games = new List<RetroAchievementsGame>();
            await foreach (var game in JsonSerializer.DeserializeAsyncEnumerable<GameAnswer>(stream, AnswerOptions, cancellationToken).ConfigureAwait(false))
            {
                if (game is null || game.Id <= 0)
                {
                    continue;
                }

                games.Add(new RetroAchievementsGame(game.Id, game.Title ?? string.Empty, game.NumAchievements, game.Points, NormalizeHashes(game.Hashes ?? [])));
            }

            return games;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed class GameAnswer
    {
        [JsonPropertyName("ID")]
        public int Id { get; set; }

        public string? Title { get; set; }

        public int NumAchievements { get; set; }

        public int Points { get; set; }

        public List<string?>? Hashes { get; set; }
    }

    /// <summary>The MD5 hashes of a list, in lower case: some are given in upper case. Anything else is left out.</summary>
    private static List<string> NormalizeHashes(IEnumerable<string?> hashes)
    {
        var result = new List<string>();
        foreach (var hash in hashes)
        {
            if (hash is { Length: 32 } && hash.All(char.IsAsciiHexDigit))
            {
                var lower = hash.ToLowerInvariant();
                if (!result.Contains(lower))
                {
                    result.Add(lower);
                }
            }
        }

        return result;
    }

    private TimeSpan? RetryAfterOf(HttpResponseMessage response)
    {
        if (response.Headers.RetryAfter is not { } retryAfter)
        {
            return null;
        }

        if (retryAfter.Delta is { } delta)
        {
            return delta > TimeSpan.Zero ? delta : null;
        }

        return retryAfter.Date is { } date && date > _clock.GetUtcNow() ? date - _clock.GetUtcNow() : null;
    }

    private async Task<bool> TrySaveAsync(RetroAchievementsData data)
    {
        try
        {
            // Never cancelled: a system received is written whole
            await SaveAsync(data, CancellationToken.None).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static RetroAchievementsData With(RetroAchievementsData data, RetroAchievementsSystemData? system, DateTimeOffset? retryAfter)
    {
        var systems = new Dictionary<int, RetroAchievementsSystemData>(data.Systems);
        if (system is not null)
        {
            systems[system.Id] = system;
        }

        return new RetroAchievementsData(systems, retryAfter);
    }

    private static RetroAchievementsUpdateResult Result(
        RetroAchievementsData data,
        List<int> requested,
        Dictionary<int, (RetroAchievementsSystemStatus Status, int? HttpStatus)> statuses,
        RetroAchievementsUpdateStop stop,
        int? httpStatus)
    {
        var outcomes = requested
            .Select(id => statuses.TryGetValue(id, out var s)
                ? Outcome(data, id, s.Status, s.HttpStatus)
                : Outcome(data, id, RetroAchievementsSystemStatus.NotRequested))
            .ToList();
        return new RetroAchievementsUpdateResult(data, outcomes, stop, httpStatus);
    }

    private static RetroAchievementsSystemOutcome Outcome(RetroAchievementsData data, int id, RetroAchievementsSystemStatus status, int? httpStatus = null) =>
        new(id, status, data.Systems.TryGetValue(id, out var system) ? system.Games.Count : 0, httpStatus);

    private static string OperatingSystemName() =>
        OperatingSystem.IsWindows() ? "Windows"
        : OperatingSystem.IsLinux() ? "Linux"
        : OperatingSystem.IsMacOS() ? "macOS"
        : "Unix";
}
