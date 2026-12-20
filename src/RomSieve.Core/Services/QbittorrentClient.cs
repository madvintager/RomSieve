using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using RomSieve.Core.Models;

namespace RomSieve.Core.Services;

/// <summary>A file as the Web API of qBittorrent describes it.</summary>
/// <param name="Index">Its number from 0, padding files not counted.</param>
/// <param name="Name">Its path, with <c>/</c> on every system, from the folder the torrent is downloaded to.</param>
/// <param name="Priority">0 when it is not to be downloaded; 1, 6 or 7 otherwise.</param>
internal sealed record QbittorrentFile(int Index, string Name, long Size, int Priority)
{
    public bool IsChecked => Priority != QbittorrentClient.DoNotDownload;
}

/// <summary>
/// The requests of one operation to the Web API of qBittorrent. Its answers are untrusted: limited in size, read by the
/// fields expected, and their texts cut short before they are shown. Every failure is a
/// <see cref="QbittorrentException"/>, which keeps nothing of the exceptions of the network.
/// </summary>
internal sealed class QbittorrentClient(HttpClient httpClient, QbittorrentConnection connection, TimeSpan firstAnswerTimeout, TimeSpan requestTimeout)
{
    public const int DoNotDownload = 0;
    public const int NormalPriority = 1;

    /// <summary>The Web API of qBittorrent 5.0: the torrents are "stopped" and no longer "paused".</summary>
    private static readonly Version OldestApi = new(2, 11);

    // Far above the list of the files of the largest torrents, and a text
    private const int MaxListBytes = 128 * 1024 * 1024;
    private const int MaxTextBytes = 64 * 1024;

    private const int MaxTextShown = 200;

    private static readonly JsonSerializerOptions AnswerOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    // Until then, what answers may be another program, which may also accept the connection and never answer
    private bool _isQbittorrent;

    // Let in without identification, each request without the cookie of the first would open a session in qBittorrent
    private string? _sessionCookie;

    /// <summary>Checks that qBittorrent answers, in a version that is known.</summary>
    public async Task<QbittorrentServer> ConnectAsync(CancellationToken cancellationToken)
    {
        var version = await GetTextAsync("app/version", cancellationToken).ConfigureAwait(false);
        if (version.Length < 2 || version[0] != 'v' || !char.IsAsciiDigit(version[1]))
        {
            throw OtherProgram();
        }

        version = Shorten(version);
        _isQbittorrent = true;
        var api = await GetTextAsync("app/webapiVersion", cancellationToken).ConfigureAwait(false);
        if (!Version.TryParse(api, out var apiVersion))
        {
            throw BadAnswer();
        }

        if (apiVersion < OldestApi)
        {
            throw new QbittorrentException(QbittorrentProblem.TooOld, LocalizedMessage.Create("qbittorrent.too_old", ("version", version)));
        }

        var savePath = await GetTextAsync("app/defaultSavePath", cancellationToken).ConfigureAwait(false);
        return new QbittorrentServer(version, api, Shorten(savePath, int.MaxValue));
    }

    /// <summary>
    /// The torrent of this version 1 identifier, or <c>null</c>. A hybrid one is known to qBittorrent by another
    /// identifier: it is searched among all the torrents.
    /// </summary>
    public async Task<QbittorrentTorrent?> FindTorrentAsync(string infoHashV1, CancellationToken cancellationToken) =>
        await FindTorrentAsync($"torrents/info?hashes={infoHashV1}", infoHashV1, cancellationToken).ConfigureAwait(false)
        ?? await FindTorrentAsync("torrents/info", infoHashV1, cancellationToken).ConfigureAwait(false);

    private async Task<QbittorrentTorrent?> FindTorrentAsync(string path, string infoHashV1, CancellationToken cancellationToken)
    {
        var torrents = await GetListAsync<TorrentAnswer>(path, cancellationToken).ConfigureAwait(false);
        if (torrents.Find(t => string.Equals(t.InfohashV1, infoHashV1, StringComparison.OrdinalIgnoreCase)) is not { } found)
        {
            return null;
        }

        // Put in the next requests
        if (found.Hash is not { Length: 40 or 64 } hash || !hash.All(char.IsAsciiHexDigit))
        {
            throw BadAnswer();
        }

        // "pausedUP" and "pausedDL" before 5.0. A torrent in error or whose files are missing is not running either.
        var isRunning = found.State is not ("stoppedUP" or "stoppedDL" or "error" or "missingFiles");
        return new QbittorrentTorrent(hash, Shorten(found.Name), Shorten(found.SavePath, int.MaxValue), isRunning)
        {
            IsLoading = found.State is "checkingResumeData",
            DownloadPath = Shorten(found.DownloadPath, int.MaxValue)
        };
    }

    /// <summary>
    /// The folder qBittorrent keeps the torrents it adds in until they are complete, or <c>null</c> when it writes them
    /// straight to their folder, or cannot say.
    /// </summary>
    public async Task<string?> GetIncompletePathAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Only these two of its options are read: the others, some of them secret, are never kept
            var answer = await SendAsync("app/preferences", null, MaxListBytes, cancellationToken).ConfigureAwait(false);
            var preferences = JsonSerializer.Deserialize<PreferencesAnswer>(answer.Span, AnswerOptions);
            return preferences is { TempPathEnabled: true, TempPath: { Length: > 0 } path } ? Shorten(path, int.MaxValue) : null;
        }
        catch (Exception ex) when (ex is JsonException || ex is QbittorrentException { Problem: QbittorrentProblem.ServerError or QbittorrentProblem.BadAnswer })
        {
            return null;
        }
    }

    /// <summary>
    /// Whether qBittorrent sees a folder, as the computer it runs on, or its container, names it; <c>null</c> when it
    /// cannot say. A folder it does not list is said missing only when it lists the root of its path, so that a version
    /// without this request says nothing.
    /// </summary>
    public async Task<bool?> SeesFolderAsync(string path, CancellationToken cancellationToken)
    {
        if (await ListsAsync(path, cancellationToken).ConfigureAwait(false))
        {
            return true;
        }

        return QbittorrentPath.RootOf(path) is { } root && await ListsAsync(root, cancellationToken).ConfigureAwait(false) ? false : null;
    }

    /// <summary>
    /// The names of the folders a folder holds, sorted; <c>null</c> when qBittorrent does not list it. Until 5.3,
    /// one it may not read is empty: it says nothing more of it.
    /// </summary>
    public async Task<IReadOnlyList<string>?> GetSubfoldersAsync(string path, CancellationToken cancellationToken)
    {
        List<string> folders;
        try
        {
            folders = await GetListAsync<string>(DirectoryContent(path), cancellationToken).ConfigureAwait(false);
        }
        catch (QbittorrentException ex) when (ex.Problem is QbittorrentProblem.ServerError || IsUnreadable(ex))
        {
            return null;
        }

        // Whole paths, with "/" on every system: only the name is taken. One with a control character could not be sent back.
        return [.. folders
            .Select(folder => folder[(folder.LastIndexOf('/') + 1)..])
            .Where(name => name.Length > 0 && name is not ("." or "..") && !name.Any(char.IsControl))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ThenBy(name => name, StringComparer.Ordinal)];
    }

    // After 5.3, a folder it may not read is refused as a request that is not let in: this one was, to connect
    private bool IsUnreadable(QbittorrentException ex) =>
        _isQbittorrent && ex.Problem is QbittorrentProblem.ApiKeyRefused or QbittorrentProblem.AccessRefused;

    // The folders only: a folder of many files does not make the answer too long
    private static string DirectoryContent(string path) => $"app/getDirectoryContent?mode=dirs&dirPath={Uri.EscapeDataString(path)}";

    private async Task<bool> ListsAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            // The answer is not read
            await SendAsync(DirectoryContent(path), null, MaxListBytes, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (QbittorrentException ex) when (IsUnreadable(ex))
        {
            // It is there
            return true;
        }
        catch (QbittorrentException ex) when (ex.Problem is QbittorrentProblem.ServerError)
        {
            return false;
        }
    }

    /// <summary>The files of a torrent, in the order of their numbers; none when qBittorrent does not have their list.</summary>
    public async Task<IReadOnlyList<QbittorrentFile>> GetFilesAsync(QbittorrentTorrent torrent, CancellationToken cancellationToken)
    {
        var answers = await GetListAsync<FileAnswer>($"torrents/files?hash={torrent.Hash}", cancellationToken).ConfigureAwait(false);
        var files = new List<QbittorrentFile>(answers.Count);
        foreach (var answer in answers)
        {
            // Every number is given once, in order: a list with a hole would send a priority to another file
            if (answer.Index != files.Count || answer.Name is null || answer.Size < 0)
            {
                throw BadAnswer();
            }

            files.Add(new QbittorrentFile(answer.Index, answer.Name, answer.Size, answer.Priority));
        }

        return files;
    }

    /// <summary>Adds a torrent, stopped, with its own folder layout.</summary>
    public async Task AddAsync(byte[] torrent, string? savePath, CancellationToken cancellationToken)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(torrent);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/x-bittorrent");
        form.Add(file, "torrents", "file.torrent");
        form.Add(new StringContent("true"), "stopped");
        form.Add(new StringContent("Original"), "contentLayout");
        if (savePath is not null)
        {
            form.Add(new StringContent(savePath), "savepath");
            form.Add(new StringContent("false"), "autoTMM");
        }

        // Before 5.2, a refusal is a success that says "Fails."; from 5.2, a 409. The rest of the answer is not needed:
        // the torrent is searched then, as it may be added a moment later.
        var answer = await SendAsync("torrents/add", form, MaxTextBytes, cancellationToken).ConfigureAwait(false);
        if (Text(answer).StartsWith("Fails", StringComparison.OrdinalIgnoreCase))
        {
            throw NotAdded();
        }
    }

    public Task StopAsync(QbittorrentTorrent torrent, CancellationToken cancellationToken) =>
        PostAsync("torrents/stop", $"hashes={torrent.Hash}", cancellationToken);

    /// <summary>Gives a priority to files; nothing is sent for none.</summary>
    public Task SetPriorityAsync(QbittorrentTorrent torrent, IReadOnlyCollection<int> indexes, int priority, CancellationToken cancellationToken) =>
        indexes.Count == 0
            ? Task.CompletedTask
            : PostAsync("torrents/filePrio", $"hash={torrent.Hash}&priority={priority}&id={string.Join("%7C", indexes)}", cancellationToken);

    private async Task PostAsync(string path, string form, CancellationToken cancellationToken)
    {
        using var content = new StringContent(form, Encoding.ASCII, "application/x-www-form-urlencoded");
        await SendAsync(path, content, MaxTextBytes, cancellationToken).ConfigureAwait(false);
    }

    private async Task<string> GetTextAsync(string path, CancellationToken cancellationToken) =>
        Text(await SendAsync(path, null, MaxTextBytes, cancellationToken).ConfigureAwait(false));

    private async Task<List<T>> GetListAsync<T>(string path, CancellationToken cancellationToken)
        where T : class
    {
        var answer = await SendAsync(path, null, MaxListBytes, cancellationToken).ConfigureAwait(false);
        try
        {
            var items = JsonSerializer.Deserialize<List<T>>(answer.Span, AnswerOptions);
            return items is null || items.Any(item => item is null) ? throw BadAnswer() : items;
        }
        catch (JsonException)
        {
            throw BadAnswer();
        }
    }

    /// <summary>Sends a request, a POST when it has a content, and gives the body of a successful answer.</summary>
    private async Task<ReadOnlyMemory<byte>> SendAsync(string path, HttpContent? content, int maxBytes, CancellationToken cancellationToken)
    {
        var limit = _isQbittorrent ? requestTimeout : firstAnswerTimeout;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limit);
        try
        {
            using var request = new HttpRequestMessage(content is null ? HttpMethod.Get : HttpMethod.Post, new Uri(connection.Address, "api/v2/" + path));
            request.Content = content;
            request.Headers.UserAgent.Add(new ProductInfoHeaderValue("RomSieve", ProductVersion.Current));
            // The address itself: qBittorrent refuses the requests that come from the page of another site
            request.Headers.Referrer = connection.Address;
            if (connection.ApiKey is { } key)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            }

            if (_sessionCookie is not null)
            {
                request.Headers.TryAddWithoutValidation("Cookie", _sessionCookie);
            }

            using var response = await httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            var body = await ReadAsync(response, response.IsSuccessStatusCode ? maxBytes : MaxTextBytes, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw Refused(response, body);
            }

            if (response.Headers.TryGetValues("Set-Cookie", out var cookies))
            {
                _sessionCookie = cookies.First().Split(';')[0];
            }

            return body;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new QbittorrentException(
                QbittorrentProblem.NoAnswer,
                LocalizedMessage.Create("qbittorrent.no_answer", ("address", connection.ToString()), ("seconds", (int)limit.TotalSeconds)));
        }
        catch (HttpRequestException ex)
        {
            throw Unreachable(ex.HttpRequestError);
        }
        catch (IOException)
        {
            throw Unreachable(HttpRequestError.ResponseEnded);
        }
    }

    private async Task<ReadOnlyMemory<byte>> ReadAsync(HttpResponseMessage response, int maxBytes, CancellationToken cancellationToken)
    {
        var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        await using (stream.ConfigureAwait(false))
        {
            using var body = new MemoryStream();
            var buffer = new byte[1 << 16];
            int read;
            while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
            {
                if (body.Length + read > maxBytes)
                {
                    throw _isQbittorrent ? BadAnswer() : OtherProgram();
                }

                body.Write(buffer, 0, read);
            }

            return body.GetBuffer().AsMemory(0, (int)body.Length);
        }
    }

    private QbittorrentException Unreachable(HttpRequestError error) => error switch
    {
        // Once it has answered, whatever the network says of it
        _ when _isQbittorrent => new(QbittorrentProblem.ConnectionLost, LocalizedMessage.Create("qbittorrent.connection_lost", ("address", connection.ToString()))),
        HttpRequestError.NameResolutionError => new(QbittorrentProblem.UnknownHost, LocalizedMessage.Create("qbittorrent.unknown_host", ("host", connection.Address.Host))),
        HttpRequestError.SecureConnectionError => new(QbittorrentProblem.NotSecure, LocalizedMessage.Create("qbittorrent.not_secure", ("address", connection.ToString()))),
        HttpRequestError.ConnectionError => new(QbittorrentProblem.NothingListens, LocalizedMessage.Create("qbittorrent.nothing_listens", ("address", connection.ToString()))),
        _ => OtherProgram()
    };

    private QbittorrentException Refused(HttpResponseMessage response, ReadOnlyMemory<byte> body)
    {
        var status = (int)response.StatusCode;
        switch (response.StatusCode)
        {
            case HttpStatusCode.Forbidden when connection.ApiKey is not null:
                return new(QbittorrentProblem.ApiKeyRefused, LocalizedMessage.Create("qbittorrent.api_key_refused"));
            case HttpStatusCode.Forbidden:
                return new(
                    QbittorrentProblem.AccessRefused,
                    connection.IsThisComputer ? LocalizedMessage.Create("qbittorrent.access_refused_local") : LocalizedMessage.Create("qbittorrent.access_refused_remote"));
            case HttpStatusCode.Unauthorized:
                return new(QbittorrentProblem.AddressRefused, LocalizedMessage.Create("qbittorrent.address_refused", ("host", connection.Address.Host)));
        }

        if (status is >= 300 and < 400)
        {
            return new(
                QbittorrentProblem.Redirected,
                LocalizedMessage.Create("qbittorrent.redirected", ("address", connection.ToString()), ("target", Shorten(response.Headers.Location?.ToString()))));
        }

        // A proxy whose qBittorrent is off answers 502: worth its status even before anything is known of what answers
        return _isQbittorrent || status >= 500
            ? new(
                QbittorrentProblem.ServerError,
                LocalizedMessage.Create("qbittorrent.server_error", ("address", connection.ToString()), ("status", status), ("text", Shorten(Text(body)))))
            : OtherProgram();
    }

    private QbittorrentException OtherProgram() =>
        new(QbittorrentProblem.OtherProgram, LocalizedMessage.Create("qbittorrent.other_program", ("address", connection.ToString())));

    private QbittorrentException BadAnswer() =>
        new(QbittorrentProblem.BadAnswer, LocalizedMessage.Create("qbittorrent.bad_answer", ("address", connection.ToString())));

    internal static QbittorrentException NotAdded() =>
        new(QbittorrentProblem.NotAdded, LocalizedMessage.Create("qbittorrent.not_added"));

    private static string Text(ReadOnlyMemory<byte> body) => Encoding.UTF8.GetString(body.Span).Trim();

    /// <summary>A text of the server as it may be shown: on one line, without control characters, and not too long.</summary>
    private static string Shorten(string? text, int length = MaxTextShown)
    {
        var line = new string([.. (text ?? string.Empty).Where(c => !char.IsControl(c))]);
        return line.Length <= length ? line : line[..length] + "…";
    }

    private sealed class TorrentAnswer
    {
        public string? Hash { get; set; }

        public string? InfohashV1 { get; set; }

        public string? Name { get; set; }

        public string? SavePath { get; set; }

        public string? DownloadPath { get; set; }

        public string? State { get; set; }
    }

    private sealed class PreferencesAnswer
    {
        public bool TempPathEnabled { get; set; }

        public string? TempPath { get; set; }
    }

    private sealed class FileAnswer
    {
        [JsonRequired]
        public int Index { get; set; } = -1;

        public string? Name { get; set; }

        [JsonRequired]
        public long Size { get; set; }

        [JsonRequired]
        public int Priority { get; set; }
    }
}
