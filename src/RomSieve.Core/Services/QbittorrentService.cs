using System.Net;
using System.Text.Json;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>The choice of the files of a torrent given to qBittorrent (<see cref="IQbittorrentService"/>).</summary>
/// <remarks>Format of the file of the connection: <c>{ "version": 1, "address": "http://…", "api_key": "…" }</c>.</remarks>
public sealed class QbittorrentService : IQbittorrentService
{
    public const string SettingsFileName = "qbittorrent.json";

    /// <summary>Written in the file of the connection.</summary>
    internal const int SettingsFormatVersion = 1;

    /// <summary>
    /// Largest <c>.torrent</c> sent: qBittorrent refuses a request of more than 64 MB, which also holds the options.
    /// </summary>
    internal const int MaxTorrentBytes = (64 * 1024 * 1024) - (64 * 1024);

    /// <summary>How often qBittorrent is read again for a change it makes a moment later.</summary>
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    // 15 seconds for a torrent to appear, 5 for one to be loaded and for a selection to be taken
    private const int AddPolls = 60;
    private const int LoadPolls = 20;
    private const int SelectionPolls = 20;

    private readonly HttpClient _httpClient;
    private readonly ITorrentReader _torrentReader;
    private readonly object _settingsLock = new();

    public QbittorrentService(string settingsPath, HttpClient httpClient, ITorrentReader torrentReader)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(settingsPath);
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(torrentReader);
        SettingsPath = settingsPath;
        _httpClient = httpClient;
        _torrentReader = torrentReader;
    }

    public string SettingsPath { get; }

    /// <summary>The wait between two readings (tests: none).</summary>
    internal Func<TimeSpan, CancellationToken, Task> Pause { get; set; } = Task.Delay;

    /// <summary>Time given to the first answer: another program may hold the port and never answer.</summary>
    internal TimeSpan FirstAnswerTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Time given to the next ones, the sending of a large torrent included.</summary>
    internal TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(100);

    /// <summary>The file of the connection next to a configuration file, as the journals and the profiles are placed.</summary>
    public static string SettingsPathNextTo(string configFilePath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(configFilePath)) ?? string.Empty, SettingsFileName);

    /// <summary>
    /// The HTTP client of the service: straight to the address shown (no proxy, no redirection), with the cookies handled
    /// by each operation and a time limit by request.
    /// </summary>
    public static HttpClient CreateHttpClient() => new(new SocketsHttpHandler
    {
        UseProxy = false,
        AllowAutoRedirect = false,
        UseCookies = false,
        // qBittorrent closes an idle connection after a few seconds: one it is about to close is not used again
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(2)
    })
    {
        Timeout = Timeout.InfiniteTimeSpan
    };

    // =========================================================================
    // Connection kept
    // =========================================================================

    public QbittorrentConnection? LoadConnection()
    {
        lock (_settingsLock)
        {
            if (!File.Exists(SettingsPath))
            {
                return null;
            }

            try
            {
                using var stream = File.OpenRead(SettingsPath);
                using var document = JsonDocument.Parse(stream);
                string? Read(string name) =>
                    document.RootElement.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
                return QbittorrentConnection.Create(Read("address"), Read("api_key"));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException or QbittorrentException)
            {
                return null;
            }
        }
    }

    public void SaveConnection(QbittorrentConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        lock (_settingsLock)
        {
            if (Path.GetDirectoryName(SettingsPath) is { Length: > 0 } directory)
            {
                Directory.CreateDirectory(directory);
            }

            AtomicFile.Write(SettingsPath, stream =>
            {
                using var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true });
                writer.WriteStartObject();
                writer.WriteNumber("version", SettingsFormatVersion);
                writer.WriteString("address", connection.Address.AbsoluteUri);
                if (connection.ApiKey is { } key)
                {
                    writer.WriteString("api_key", key);
                }

                writer.WriteEndObject();
            });

            // The key is kept like a password: readable by the user alone where the system has such rights
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(SettingsPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
    }

    // =========================================================================
    // Test and preview
    // =========================================================================

    private QbittorrentClient CreateClient(QbittorrentConnection connection) => new(_httpClient, connection, FirstAnswerTimeout, RequestTimeout);

    public async Task<QbittorrentServer> TestAsync(QbittorrentConnection connection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        return await CreateClient(connection).ConnectAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<QbittorrentPreview> PrepareAsync(QbittorrentConnection connection, TorrentSelectionResult selection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(selection);
        if (selection.ChosenCount == 0)
        {
            throw new ArgumentException("No file is chosen", nameof(selection));
        }

        var client = CreateClient(connection);
        var server = await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
        var preview = new QbittorrentPreview { Server = server, Connection = connection, Selection = selection };
        if (await FindLoadedAsync(client, selection.Torrent.InfoHashV1, cancellationToken).ConfigureAwait(false) is not { } torrent)
        {
            var folderOfNew = await FindFolderAsync(client, server.DefaultSavePath, cancellationToken).ConfigureAwait(false);
            return preview with
            {
                ToCheck = new QbittorrentFiles(selection.ChosenCount, selection.ChosenSize),
                Folder = folderOfNew,

                // On this computer, a folder it sees and RomSieve does not is one of a container
                HasOwnFolders = !connection.IsThisComputer || (folderOfNew.IsSeen == true && !Directory.Exists(folderOfNew.Path))
            };
        }

        var files = await ReadFilesAsync(client, torrent, cancellationToken).ConfigureAwait(false);
        var match = new QbittorrentFileMatcher(files, selection);
        var folder = new QbittorrentFolder(
            torrent.SavePath,
            await client.SeesFolderAsync(torrent.SavePath, cancellationToken).ConfigureAwait(false),
            IncompletePathOf(torrent.DownloadPath, torrent.SavePath));
        return match.Chosen.Any()
            ? preview with
            {
                Torrent = torrent,
                Folder = folder,
                ToCheck = SizesOf(match.Chosen.Where(f => !f.IsChecked)),
                AlreadyChecked = SizesOf(match.Chosen.Where(f => f.IsChecked)),
                OthersChecked = SizesOf(match.OthersChecked),
                UnknownChecked = SizesOf(match.UnknownChecked),
                OwnedChecked = SizesOf(match.OwnedChecked),
                NotFound = match.NotFound,
                IsAllChecked = files.All(f => f.IsChecked),
                CheckedByIndex = files.ToDictionary(f => f.Index, f => f.IsChecked)
            }
            : throw NoFileFound();
    }

    public LocalizedMessage? CheckSavePath(QbittorrentPreview preview, string? savePath, string? destinationDir)
    {
        ArgumentNullException.ThrowIfNull(preview);
        if (!preview.IsNew)
        {
            return null;
        }

        var isThisComputer = preview.Connection.IsThisComputer;
        if (savePath is not null && !IsWholePath(savePath, isThisComputer))
        {
            return LocalizedMessage.Create("qbittorrent.invalid_save_path", ("path", savePath));
        }

        // The folder of a container on this computer ("/downloads") is none of its folders
        var folder = savePath ?? preview.Server.DefaultSavePath;
        return isThisComputer
            && Path.IsPathFullyQualified(folder)
            && !string.IsNullOrWhiteSpace(destinationDir)
            && SortConfigValidator.GetPathOverlap(folder, destinationDir, recursive: true) != PathOverlap.None
                ? LocalizedMessage.Create("qbittorrent.save_path_overlaps_destination", ("path", folder), ("destination", destinationDir))
                : null;
    }

    public async Task<QbittorrentFolder> FindFolderAsync(QbittorrentPreview preview, string savePath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentException.ThrowIfNullOrWhiteSpace(savePath);
        var client = CreateClient(preview.Connection);
        await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
        return await FindFolderAsync(client, savePath, cancellationToken).ConfigureAwait(false);
    }

    public async Task<QbittorrentSubfolders?> ListFoldersAsync(QbittorrentPreview preview, string? path, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preview);
        var client = CreateClient(preview.Connection);
        await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
        foreach (var start in new[] { path, preview.Server.DefaultSavePath })
        {
            var folder = start is not null && IsWholePath(start, preview.Connection.IsThisComputer) ? start : null;
            for (; folder is not null; folder = QbittorrentPath.ParentOf(folder))
            {
                if (await client.GetSubfoldersAsync(folder, cancellationToken).ConfigureAwait(false) is { } names)
                {
                    return new QbittorrentSubfolders(folder, QbittorrentPath.ParentOf(folder), names);
                }
            }
        }

        return null;
    }

    // A torrent added keeps its files apart until it is complete when qBittorrent keeps the incomplete ones apart
    private static async Task<QbittorrentFolder> FindFolderAsync(QbittorrentClient client, string path, CancellationToken cancellationToken) => new(
        path,
        await client.SeesFolderAsync(path, cancellationToken).ConfigureAwait(false),
        IncompletePathOf(await client.GetIncompletePathAsync(cancellationToken).ConfigureAwait(false), path));

    private static string? IncompletePathOf(string? incompletePath, string path) =>
        string.IsNullOrEmpty(incompletePath) || SamePath(incompletePath, path) ? null : incompletePath;

    private static bool SamePath(string a, string b) =>
        string.Equals(a.TrimEnd('/', '\\'), b.TrimEnd('/', '\\'), StringComparison.Ordinal);

    /// <summary>
    /// Whether a path is whole for the computer qBittorrent runs on, which may have another system: it would put a
    /// relative one in its own folder.
    /// </summary>
    private static bool IsWholePath(string path, bool isThisComputer) =>
        !path.Any(char.IsControl)
        && ((isThisComputer && Path.IsPathFullyQualified(path))
            || path.StartsWith('/')
            || (!isThisComputer && path.StartsWith(@"\\", StringComparison.Ordinal))
            || (!isThisComputer && path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '/' or '\\'));

    // =========================================================================
    // Sending
    // =========================================================================

    public async Task<QbittorrentResult> ApplyAsync(QbittorrentPreview preview, QbittorrentSendOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preview);
        ArgumentNullException.ThrowIfNull(options);
        var outcome = QbittorrentOutcome.Unchanged;
        try
        {
            return await SendAsync(preview, options, reached => outcome = reached, cancellationToken).ConfigureAwait(false);
        }
        catch (QbittorrentException ex) when (outcome != QbittorrentOutcome.Unchanged)
        {
            throw new QbittorrentException(ex.Problem, ex.Reason, outcome);
        }
        catch (OperationCanceledException) when (outcome != QbittorrentOutcome.Unchanged)
        {
            throw new QbittorrentException(QbittorrentProblem.Cancelled, LocalizedMessage.Create("qbittorrent.cancelled"), outcome);
        }
    }

    // The outcome is told before each step that changes something: a request whose answer never comes may have been done
    private async Task<QbittorrentResult> SendAsync(QbittorrentPreview preview, QbittorrentSendOptions options, Action<QbittorrentOutcome> reach, CancellationToken cancellationToken)
    {
        if (CheckSavePath(preview, options.SavePath, options.DestinationDir) is { } savePathProblem)
        {
            throw new QbittorrentException(QbittorrentProblem.InvalidSavePath, savePathProblem);
        }

        var client = CreateClient(preview.Connection);
        await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
        var selection = preview.Selection;
        var torrent = await FindLoadedAsync(client, selection.Torrent.InfoHashV1, cancellationToken).ConfigureAwait(false);
        if (torrent?.Hash != preview.Torrent?.Hash)
        {
            throw ChangedSincePreview();
        }

        IReadOnlyList<QbittorrentFile> files;
        if (torrent is null)
        {
            (torrent, files) = await AddAsync(client, selection.Torrent.InfoHashV1, options, reach, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            files = await ReadFilesAsync(client, torrent, cancellationToken).ConfigureAwait(false);
            if (files.Count != preview.CheckedByIndex.Count || files.Any(f => preview.CheckedByIndex[f.Index] != f.IsChecked))
            {
                throw ChangedSincePreview();
            }
        }

        var match = new QbittorrentFileMatcher(files, selection);
        if (!match.Chosen.Any())
        {
            throw NoFileFound();
        }

        // The others of a torrent just added are only checked because nothing was chosen yet
        var keepChecked = options.KeepChecked && !preview.IsNew;
        var toCheck = match.Chosen.Where(f => !f.IsChecked).ToList();
        var toUncheck = keepChecked ? [] : match.OthersChecked.ToList();
        var wanted = files.Where(f => f.IsChecked).Except(toUncheck).Concat(toCheck).ToList();
        var hasChanges = toCheck.Count > 0 || toUncheck.Count > 0;
        if (hasChanges)
        {
            reach(QbittorrentOutcome.PartlyApplied);
            if (!preview.IsNew)
            {
                // Whatever its state was: it may have started since
                await client.StopAsync(torrent, cancellationToken).ConfigureAwait(false);
            }

            // Checked first: the torrent never has nothing to download
            await client.SetPriorityAsync(torrent, [.. toCheck.Select(f => f.Index)], QbittorrentClient.NormalPriority, cancellationToken).ConfigureAwait(false);
            await client.SetPriorityAsync(torrent, [.. toUncheck.Select(f => f.Index)], QbittorrentClient.DoNotDownload, cancellationToken).ConfigureAwait(false);
            await WaitForSelectionAsync(client, torrent, [.. wanted.Select(f => f.Index)], cancellationToken).ConfigureAwait(false);
        }

        return new QbittorrentResult(
            torrent with { IsRunning = torrent.IsRunning && !hasChanges && !preview.IsNew },
            preview.IsNew,
            hasChanges || preview.IsNew,
            WasStopped: torrent.IsRunning && hasChanges && !preview.IsNew,
            SizesOf(wanted),
            SizesOf(toCheck),
            SizesOf(toUncheck),
            match.NotFound);
    }

    /// <summary>Adds the torrent and waits until qBittorrent has it with its files.</summary>
    private async Task<(QbittorrentTorrent Torrent, IReadOnlyList<QbittorrentFile> Files)> AddAsync(
        QbittorrentClient client,
        string infoHashV1,
        QbittorrentSendOptions options,
        Action<QbittorrentOutcome> reach,
        CancellationToken cancellationToken)
    {
        var content = ReadTorrent(options.TorrentPath, infoHashV1, cancellationToken);
        reach(QbittorrentOutcome.MaybeAdded);
        try
        {
            await client.AddAsync(content, options.SavePath, cancellationToken).ConfigureAwait(false);
        }
        catch (QbittorrentException ex) when (ex.Problem is not (QbittorrentProblem.NoAnswer or QbittorrentProblem.ConnectionLost or QbittorrentProblem.BadAnswer))
        {
            // qBittorrent answered, and refuses the torrent, whatever the reason
            reach(QbittorrentOutcome.Unchanged);
            throw ex.Problem is QbittorrentProblem.ServerError ? QbittorrentClient.NotAdded() : ex;
        }

        for (var poll = 0; poll < AddPolls; poll++)
        {
            if (await client.FindTorrentAsync(infoHashV1, cancellationToken).ConfigureAwait(false) is { } torrent)
            {
                reach(QbittorrentOutcome.Added);
                var files = await client.GetFilesAsync(torrent, cancellationToken).ConfigureAwait(false);
                if (files.Count > 0)
                {
                    return (torrent, files);
                }
            }

            await Pause(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        throw QbittorrentClient.NotAdded();
    }

    /// <summary>The <c>.torrent</c> to send, checked to be the one whose files were chosen.</summary>
    private byte[] ReadTorrent(string path, string infoHashV1, CancellationToken cancellationToken)
    {
        try
        {
            if (new FileInfo(path).Length > MaxTorrentBytes)
            {
                throw new QbittorrentException(
                    QbittorrentProblem.TorrentTooLarge,
                    LocalizedMessage.Create("qbittorrent.torrent_too_large", ("path", path), ("max", MaxTorrentBytes / (1024 * 1024))));
            }

            if (_torrentReader.Read(path, cancellationToken).InfoHashV1 == infoHashV1)
            {
                return File.ReadAllBytes(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // Said as a torrent that changed: it was read a moment ago
        }

        throw new QbittorrentException(QbittorrentProblem.TorrentChanged, LocalizedMessage.Create("qbittorrent.torrent_changed", ("path", path)));
    }

    /// <summary>
    /// The torrent once qBittorrent has loaded it: until then, it says neither that it is stopped nor that it runs. One that
    /// takes longer is said to run, and stopped if its selection changes.
    /// </summary>
    private async Task<QbittorrentTorrent?> FindLoadedAsync(QbittorrentClient client, string infoHashV1, CancellationToken cancellationToken)
    {
        var torrent = await client.FindTorrentAsync(infoHashV1, cancellationToken).ConfigureAwait(false);
        for (var poll = 0; poll < LoadPolls && torrent is { IsLoading: true }; poll++)
        {
            await Pause(PollInterval, cancellationToken).ConfigureAwait(false);
            torrent = await client.FindTorrentAsync(infoHashV1, cancellationToken).ConfigureAwait(false);
        }

        return torrent;
    }

    private static async Task<IReadOnlyList<QbittorrentFile>> ReadFilesAsync(QbittorrentClient client, QbittorrentTorrent torrent, CancellationToken cancellationToken) =>
        await client.GetFilesAsync(torrent, cancellationToken).ConfigureAwait(false) is { Count: > 0 } files
            ? files
            : throw new QbittorrentException(QbittorrentProblem.NoFileList, LocalizedMessage.Create("qbittorrent.no_file_list", ("name", torrent.Name)));

    private async Task WaitForSelectionAsync(QbittorrentClient client, QbittorrentTorrent torrent, HashSet<int> wanted, CancellationToken cancellationToken)
    {
        var wrong = 0;
        for (var poll = 0; poll < SelectionPolls; poll++)
        {
            var files = await client.GetFilesAsync(torrent, cancellationToken).ConfigureAwait(false);
            wrong = files.Count(f => f.IsChecked != wanted.Contains(f.Index));
            if (wrong == 0)
            {
                return;
            }

            await Pause(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        throw new QbittorrentException(QbittorrentProblem.NotApplied, LocalizedMessage.Create("qbittorrent.not_applied", ("count", wrong)));
    }

    private static QbittorrentFiles SizesOf(IEnumerable<QbittorrentFile> files) => QbittorrentFiles.Of(files.Select(f => f.Size));

    private static QbittorrentException NoFileFound() =>
        new(QbittorrentProblem.NoFileFound, LocalizedMessage.Create("qbittorrent.no_file_found"));

    private static QbittorrentException ChangedSincePreview() =>
        new(QbittorrentProblem.ChangedSincePreview, LocalizedMessage.Create("qbittorrent.changed_since_preview"));
}
