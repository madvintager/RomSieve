using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>
/// The versions forced in the tables of the torrents, in <c>torrent_choices.json</c> next to the configuration file in use
/// (<see cref="ITorrentChoiceService"/>). The file is small and read again at each use: nothing is kept in memory but
/// whether an unreadable file had to be left as it is.
/// </summary>
/// <remarks>
/// Format (<see cref="FormatVersion"/>), the last torrent sent at the end:
/// <code>
/// { "version": 1, "torrents": [
///   { "info_hash": "…", "name": "Roms", "dat_files": ["D:\\Dats\\snes.dat"],
///     "forced": [ { "dat": "Nintendo - …", "game": "Game (Japan)", "game_key": "…" } ],
///     "declined_sources": [ ["D:\\Downloads"] ] } ] }
/// </code>
/// A newer version is a format this build does not know: the file is neither read nor written.
/// </remarks>
public sealed class TorrentChoiceService : ITorrentChoiceService
{
    public const string FileName = "torrent_choices.json";

    /// <summary>Written in the file; to raise only for a change an older build would misread.</summary>
    internal const int FormatVersion = 1;

    /// <summary>Torrents kept: nothing says when one is of no use any more, so the oldest ones leave.</summary>
    internal const int MaxTorrents = 50;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,

        // A file of the user, never served: the names of the games stay readable
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly JsonDocumentOptions ReadOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly IGameKeyService _gameKeys;
    private readonly object _lock = new();

    // An unreadable file that could not be set aside: left as it is, neither read nor written again in this session
    private bool _keptUnreadable;

    public TorrentChoiceService(string filePath, IGameKeyService gameKeys)
    {
        FilePath = filePath;
        _gameKeys = gameKeys;
    }

    public string FilePath { get; }

    /// <summary>The file next to a configuration file, as the journals, the profiles and the choices for the patches are placed.</summary>
    public static string PathNextTo(string configFilePath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(configFilePath)) ?? string.Empty, FileName);

    // The content of the file. A list may be null in a file written by hand: Read leaves such an entry out
    private sealed record ChoiceFile(int Version, List<Entry> Torrents);

    private sealed record Entry(
        string InfoHash,
        string Name,
        List<string> DatFiles,
        List<TorrentForcedVersion> Forced,
        List<List<string>>? DeclinedSources)
    {
        public bool IsOf(string infoHash, List<string> datFiles) =>
            string.Equals(InfoHash, infoHash, StringComparison.OrdinalIgnoreCase) && DatFiles.SequenceEqual(datFiles, PathComparer);

        public bool IsDeclinedFor(IReadOnlyList<string> sources) =>
            DeclinedSources?.Exists(declined => SortConfigValidator.AreSameSources(declined, sources)) == true;
    }

    public bool Save(TorrentSelectionResult sent, SortConfig config, Action<LogLevel, LocalizedMessage> log)
    {
        ArgumentNullException.ThrowIfNull(sent);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(log);
        var dats = DatsOf(config);
        lock (_lock)
        {
            if (Read(LogLevel.Error, log) is not { } entries)
            {
                return false;
            }

            var index = entries.FindIndex(e => e.IsOf(sent.Torrent.InfoHashV1, dats));
            var previous = index < 0 ? null : entries[index];
            List<TorrentForcedVersion> forced =
                [.. previous?.Forced.Where(v => !sent.ChosenGameKeys.Contains(v.GameKey)) ?? [], .. sent.ForcedVersions];
            if (previous is null ? forced.Count == 0 : forced.SequenceEqual(previous.Forced) && sent.ForcedVersions.Count == 0)
            {
                // Nothing forced now nor before: the file is not touched
                return true;
            }

            if (index >= 0)
            {
                entries.RemoveAt(index);
            }

            if (forced.Count > 0)
            {
                // Versions forced again are proposed again, even where the previous ones were declined
                entries.Add(new Entry(
                    sent.Torrent.InfoHashV1, sent.Torrent.Name, dats, forced, sent.ForcedVersions.Count > 0 ? null : previous?.DeclinedSources));
            }

            return TryWrite(entries.TakeLast(MaxTorrents), log);
        }
    }

    public TorrentChoiceProposal? Propose(
        SortConfig config,
        IReadOnlyCollection<ProcessItem> items,
        IReadOnlySet<(string InfoHash, string Game)> answered,
        Action<LogLevel, LocalizedMessage> log)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(answered);
        ArgumentNullException.ThrowIfNull(log);
        var dats = DatsOf(config);
        List<Entry>? entries;
        lock (_lock)
        {
            entries = Read(LogLevel.Warn, log);
        }

        return entries?
            .AsEnumerable()
            .Reverse()
            .Where(e => e.DatFiles.SequenceEqual(dats, PathComparer) && !e.IsDeclinedFor(config.SourceDirs))
            .Select(e => Find(e, config.Filters.Manual1G1RWinners, items, answered))
            .FirstOrDefault(proposal => proposal is not null);
    }

    public bool Decline(TorrentChoiceProposal proposal, SortConfig config, Action<LogLevel, LocalizedMessage> log)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(log);
        var dats = DatsOf(config);
        lock (_lock)
        {
            if (Read(LogLevel.Error, log) is not { } entries)
            {
                return false;
            }

            var index = entries.FindIndex(e => e.IsOf(proposal.InfoHash, dats));
            if (index < 0 || entries[index].IsDeclinedFor(config.SourceDirs))
            {
                return true;
            }

            entries[index] = entries[index] with { DeclinedSources = [.. entries[index].DeclinedSources ?? [], [.. config.SourceDirs]] };
            return TryWrite(entries, log);
        }
    }

    /// <summary>What a source holds of the versions of a torrent; <c>null</c> when its sort would leave none of them out.</summary>
    private TorrentChoiceProposal? Find(
        Entry entry,
        Dictionary<string, string> alreadyForced,
        IReadOnlyCollection<ProcessItem> items,
        IReadOnlySet<(string InfoHash, string Game)> answered)
    {
        var forced = entry.Forced.ToLookup(v => v.Game, StringComparer.OrdinalIgnoreCase);
        var found = items
            .Where(it => it is { DatGameName: not null, Parsed.IsConform: true, IsPatchedVersion: false, IdentificationFailure: IdentificationFailure.None }
                && it.Status is not (FileStatus.Unmatched or FileStatus.Error)
                && !answered.Contains((entry.InfoHash, it.DatGameName))
                && forced[it.DatGameName].Any(v => v.Dat is null || it.DatName is null || v.Dat.Equals(it.DatName, StringComparison.OrdinalIgnoreCase)))
            .Select(it => (Item: it, Key: _gameKeys.SerializeCanonicalGameKey(it.Parsed)))
            .Where(it => !alreadyForced.ContainsKey(it.Key))
            .GroupBy(it => it.Key, it => it.Item, StringComparer.Ordinal)
            .Select(game => (
                game.Key,
                Items: game.ToList(),

                // Another copy of a version kept is left out too, without any loss
                LeftOut: game
                    .GroupBy(it => it.DatGameName!, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault(version => version.All(it => it.Status != FileStatus.Valid))?.First()))
            .ToList();
        return found.Exists(game => game.LeftOut is not null)
            ? new TorrentChoiceProposal(
                entry.InfoHash,
                entry.Name,
                found.ToDictionary(game => game.Key, game => (game.LeftOut ?? game.Items[0]).DisplayName, StringComparer.Ordinal),
                [.. found.SelectMany(game => game.Items).Select(it => it.DatGameName!).Distinct(StringComparer.OrdinalIgnoreCase)],
                [.. found.Select(game => game.LeftOut?.DatGameName).OfType<string>()])
            : null;
    }

    /// <summary>The DAT entries as the file keeps them: full paths, none without a DAT.</summary>
    private static List<string> DatsOf(SortConfig config)
    {
        if (string.IsNullOrWhiteSpace(config.DatFile))
        {
            return [];
        }

        try
        {
            return [Path.TrimEndingDirectorySeparator(Path.GetFullPath(config.DatFile.Trim()))];
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            // A path the system refuses keeps its text: it still designates the same DAT
            return [config.DatFile.Trim()];
        }
    }

    /// <summary>The torrents of the file; <c>null</c> when it may neither be read nor written, whose reason is logged.</summary>
    private List<Entry>? Read(LogLevel level, Action<LogLevel, LocalizedMessage> log)
    {
        List<Entry>? Refuse(LocalizedMessage reason)
        {
            log(level, reason);
            return null;
        }

        if (_keptUnreadable)
        {
            return Refuse(About("log.torrent_choices_unreadable_kept"));
        }

        string json;
        try
        {
            if (!File.Exists(FilePath))
            {
                return [];
            }

            json = File.ReadAllText(FilePath, Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Locked or denied: perhaps for a moment only, so the file is not set aside
            return Refuse(About("log.torrent_choices_read_failed", ("error", LocalizedMessage.Verbatim(ex.Message))));
        }

        try
        {
            return Parse(json) ?? Refuse(About("log.torrent_choices_newer"));
        }
        catch (JsonException)
        {
            // Copied aside, then emptied so that the copy is made once
            if (ConfigurationService.PreserveUnreadableFile(FilePath) is { } copy && TryWrite([], (_, _) => { }))
            {
                log(LogLevel.Warn, About("log.torrent_choices_unreadable_preserved", ("copy", copy)));
                return [];
            }

            _keptUnreadable = true;
            return Refuse(About("log.torrent_choices_unreadable_kept"));
        }
    }

    /// <summary>The torrents of a file, <c>null</c> for a newer format.</summary>
    /// <exception cref="JsonException">The file is not one of this service.</exception>
    private static List<Entry>? Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        using var doc = JsonDocument.Parse(json, ReadOptions);
        if (doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("version", out var versionElement)
            || versionElement.ValueKind != JsonValueKind.Number
            || !versionElement.TryGetInt32(out var version))
        {
            throw new JsonException("Not a file of choices.");
        }

        if (version > FormatVersion)
        {
            return null;
        }

        // Written by hand, the file may lack anything
        static bool IsComplete(Entry? entry) =>
            entry is { InfoHash: not null, Name: not null, DatFiles: not null, Forced: not null }
            && entry.DatFiles.TrueForAll(dat => dat is not null)
            && entry.Forced.TrueForAll(v => v is { Game: not null, GameKey: not null })
            && entry.DeclinedSources?.TrueForAll(sources => sources is not null) != false;
        return [.. (doc.RootElement.Deserialize<ChoiceFile>(Options)?.Torrents ?? []).Where(IsComplete)];
    }

    private bool TryWrite(IEnumerable<Entry> entries, Action<LogLevel, LocalizedMessage> log)
    {
        try
        {
            if (Path.GetDirectoryName(FilePath) is { Length: > 0 } dir)
            {
                Directory.CreateDirectory(dir);
            }

            AtomicFile.Write(FilePath, stream => JsonSerializer.Serialize(stream, new ChoiceFile(FormatVersion, [.. entries]), Options));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log(LogLevel.Error, About("log.torrent_choices_write_failed", ("error", LocalizedMessage.Verbatim(ex.Message))));
            return false;
        }
    }

    private LocalizedMessage About(string key, params (string Name, object? Value)[] args) =>
        LocalizedMessage.Create(key, [("path", FilePath), .. args]);
}
