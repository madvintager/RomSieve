using System.Net;
using System.Text;
using System.Text.Json;

namespace RomSieve.Core.Tests.Fixtures;

/// <summary>
/// A qBittorrent that answers as its sources do (5.0 to 5.3), in place of the network: what it lets in, its torrents, and
/// what each request changes. It starts and removes nothing: a request it does not know is a 404, and is in
/// <see cref="Requests"/> like the others.
/// </summary>
public sealed class FakeQbittorrent : HttpMessageHandler
{
    private const string ApiPath = "/api/v2/";

    public sealed record Request(string Method, string Path, string Query, IReadOnlyDictionary<string, string> Form, string? Authorization, string? Cookie, string? Referer)
    {
        public override string ToString() => $"{Method} {Path}";
    }

    public sealed class FileState(string name, long size, int priority = 1)
    {
        public string Name { get; } = name;

        public long Size { get; } = size;

        public int Priority { get; set; } = priority;
    }

    public sealed class TorrentState(string infoHashV1, string name, params FileState[] files)
    {
        /// <summary>The identifier of the Web API; another one than the version 1 one for a hybrid torrent.</summary>
        public string Hash { get; init; } = infoHashV1;

        public string InfoHashV1 { get; } = infoHashV1;

        public string Name { get; } = name;

        public string SavePath { get; set; } = "/downloads";

        public string DownloadPath { get; set; } = string.Empty;

        public string State { get; set; } = "downloading";

        public FileState[] Files { get; } = files;

        public IEnumerable<string> Checked => Files.Where(f => f.Priority != 0).Select(f => f.Name);
    }

    public string Version { get; init; } = "v5.1.0";

    public string ApiVersion { get; init; } = "2.11.4";

    /// <summary>The folder of a torrent added without one.</summary>
    public string DefaultSavePath { get; init; } = "/downloads";

    /// <summary>The folder of the incomplete torrents; <c>null</c> when they are written straight to their folder.</summary>
    public string? IncompletePath { get; init; }

    /// <summary>The folders it sees (with their parents); <c>null</c> for a version that cannot list them.</summary>
    public HashSet<string>? Folders { get; init; } = ["/downloads", "/data/torrents/incomplete", @"C:\Downloads"];

    /// <summary>The API key, from 5.2; a request with another one is refused, even where none is needed.</summary>
    public string? ApiKey { get; init; }

    /// <summary>Whether a request without identification is let in (this computer, or a whitelisted one).</summary>
    public bool LetsIn { get; init; } = true;

    public List<TorrentState> Torrents { get; } = [];

    /// <summary>The torrent a <c>.torrent</c> received becomes; <c>null</c> refuses it.</summary>
    public Func<byte[], TorrentState?> Add { get; set; } = _ => null;

    /// <summary>How many times the torrents are listed before one that was added appears.</summary>
    public int ListsBeforeAdded { get; init; }

    /// <summary>How many times the files are listed before the priorities asked are applied.</summary>
    public int ListsBeforePriorities { get; init; }

    /// <summary>Answers in place of qBittorrent, when not <c>null</c>; may throw as the network does.</summary>
    public Func<Request, CancellationToken, Task<HttpResponseMessage?>>? Intercept { get; set; }

    public List<Request> Requests { get; } = [];

    /// <summary>The requests that may change something.</summary>
    public IEnumerable<string> Changes => Requests.Where(r => r.Method == "POST").Select(r => r.Path);

    // Those of 5.2 also answer in JSON to a torrent added
    private bool IsFrom52 => System.Version.Parse(ApiVersion) >= new Version(2, 14);

    private readonly List<(Action Change, int Lists)> _pending = [];
    private TorrentState? _appearing;
    private int _listsBeforeAppearing;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken cancellationToken)
    {
        var uri = message.RequestUri!;
        var form = new Dictionary<string, string>(StringComparer.Ordinal);
        byte[] sent = [];
        if (message.Content is MultipartFormDataContent parts)
        {
            foreach (var part in parts)
            {
                var name = part.Headers.ContentDisposition!.Name!.Trim('"');
                if (name == "torrents")
                {
                    sent = await part.ReadAsByteArrayAsync(cancellationToken);
                }
                else
                {
                    form[name] = await part.ReadAsStringAsync(cancellationToken);
                }
            }
        }
        else if (message.Content is not null)
        {
            form = Parse(await message.Content.ReadAsStringAsync(cancellationToken));
        }

        var request = new Request(
            message.Method.Method,
            uri.AbsolutePath[(uri.AbsolutePath.IndexOf(ApiPath, StringComparison.Ordinal) + ApiPath.Length)..],
            uri.Query.TrimStart('?'),
            form,
            message.Headers.Authorization?.ToString(),
            message.Headers.TryGetValues("Cookie", out var cookies) ? cookies.Single() : null,
            message.Headers.Referrer?.ToString());
        Requests.Add(request);
        if (Intercept is not null && await Intercept(request, cancellationToken) is { } answer)
        {
            return answer;
        }

        if (IsFrom52 && request.Authorization is not null ? request.Authorization != $"Bearer {ApiKey}" : !LetsIn)
        {
            return Text("Forbidden", HttpStatusCode.Forbidden);
        }

        var response = Answer(request, sent);
        if (request.Cookie is null && request.Authorization is null)
        {
            response.Headers.Add("Set-Cookie", "SID=session==; HttpOnly; path=/");
        }

        return response;
    }

    private HttpResponseMessage Answer(Request request, byte[] sent)
    {
        var query = Parse(request.Query);
        switch (request.Method, request.Path)
        {
            case ("GET", "app/version"):
                return Text(Version);
            case ("GET", "app/webapiVersion"):
                return Text(ApiVersion);
            case ("GET", "app/defaultSavePath"):
                return Text(DefaultSavePath);
            case ("GET", "app/preferences"):
                return Json(new { save_path = DefaultSavePath, temp_path_enabled = IncompletePath is not null, temp_path = IncompletePath ?? "/temp", web_ui_port = 8080 });
            case ("GET", "app/getDirectoryContent") when Folders is not null:
                return Sees(query["dirPath"]) ? Json(In(query["dirPath"])) : Text("Directory does not exist", HttpStatusCode.NotFound);
            case ("GET", "torrents/info"):
                if (_appearing is not null && _listsBeforeAppearing-- <= 0)
                {
                    Torrents.Add(_appearing);
                    _appearing = null;
                }

                return Json(Torrents
                    .Where(t => !query.TryGetValue("hashes", out var hash) || t.Hash == hash)
                    .Select(t => new { hash = t.Hash, infohash_v1 = t.InfoHashV1, infohash_v2 = "", name = t.Name, save_path = t.SavePath, download_path = t.DownloadPath, state = t.State, progress = 0.5 }));
            case ("GET", "torrents/files"):
                if (Find(query["hash"]) is not { } listed)
                {
                    return Text("Not Found", HttpStatusCode.NotFound);
                }

                Settle();
                return Json(listed.Files.Select((f, index) => new { index, name = f.Name, size = f.Size, priority = f.Priority, progress = 0.0, availability = -1, piece_range = new[] { 0, 1 } }));
            case ("POST", "torrents/add"):
                return AddTorrent(request, sent);
            case ("POST", "torrents/stop"):
                if (Find(request.Form["hashes"]) is { } stopped)
                {
                    stopped.State = "stoppedDL";
                }

                return Text(string.Empty);
            case ("POST", "torrents/filePrio"):
                return SetPriority(request);
            default:
                return Text("Not Found", HttpStatusCode.NotFound);
        }
    }

    private HttpResponseMessage AddTorrent(Request request, byte[] sent)
    {
        if (Add(sent) is not { } added)
        {
            return IsFrom52 ? Text("Conflict", HttpStatusCode.Conflict) : Text("Fails.");
        }

        added.State = request.Form.GetValueOrDefault("stopped") == "true" ? "stoppedDL" : "downloading";
        added.SavePath = request.Form.GetValueOrDefault("savepath") ?? DefaultSavePath;
        added.DownloadPath = IncompletePath ?? string.Empty;
        (_appearing, _listsBeforeAppearing) = (added, ListsBeforeAdded);
        return IsFrom52
            ? Json(new { success_count = 1, failure_count = 0, pending_count = 0, added_torrent_ids = new[] { added.Hash } })
            : Text("Ok.");
    }

    private HttpResponseMessage SetPriority(Request request)
    {
        if (Find(request.Form["hash"]) is not { } torrent)
        {
            return Text("Not Found", HttpStatusCode.NotFound);
        }

        var indexes = request.Form["id"].Split('|').Select(int.Parse).ToList();
        if (indexes.Exists(i => i < 0 || i >= torrent.Files.Length))
        {
            return Text("File ID is not valid", HttpStatusCode.Conflict);
        }

        var priority = int.Parse(request.Form["priority"]);
        _pending.Add((() => indexes.ForEach(i => torrent.Files[i].Priority = priority), ListsBeforePriorities));
        return Text(string.Empty);
    }

    // One more list of the files: the priorities whose turn has come are applied
    private void Settle()
    {
        for (var i = 0; i < _pending.Count; i++)
        {
            _pending[i] = (_pending[i].Change, _pending[i].Lists - 1);
        }

        foreach (var (change, _) in _pending.Where(p => p.Lists < 0).ToList())
        {
            change();
        }

        _pending.RemoveAll(p => p.Lists < 0);
    }

    // A folder, a parent of one, or a root
    private bool Sees(string path) =>
        path is "/" || (path.Length == 3 && path[1] == ':')
        || Folders!.Any(f => f == path || f.StartsWith(path.TrimEnd('/', '\\') + (path.Contains('\\') ? "\\" : "/"), StringComparison.Ordinal));

    // The folders of one, whole and with "/" on every system, in the order of the disk: none
    private IEnumerable<string> In(string path)
    {
        var separator = path.Contains('\\') ? '\\' : '/';
        var start = path.TrimEnd(separator) + separator;
        return Folders!
            .Where(f => f.StartsWith(start, StringComparison.Ordinal))
            .Select(f => start.Replace('\\', '/') + f[start.Length..].Split(separator)[0])
            .Distinct()
            .OrderDescending(StringComparer.Ordinal);
    }

    private TorrentState? Find(string hash) => Torrents.Find(t => t.Hash == hash);

    public static Dictionary<string, string> Parse(string form) => form
        .Split('&', StringSplitOptions.RemoveEmptyEntries)
        .Select(pair => pair.Split('=', 2))
        .ToDictionary(pair => pair[0], pair => WebUtility.UrlDecode(pair[1]), StringComparer.Ordinal);

    public static HttpResponseMessage Text(string text, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(text, Encoding.UTF8, "text/plain") };

    public static HttpResponseMessage Json(object value) =>
        new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json") };
}
