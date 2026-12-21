using RomSieve.Core.Abstractions;
using RomSieve.Core.Services;

namespace RomSieve.Core.Models;

/// <summary>Why qBittorrent did not do what was asked.</summary>
public enum QbittorrentProblem
{
    /// <summary>The address typed is not the one of a Web UI.</summary>
    InvalidAddress,

    /// <summary>The API key holds a character none has.</summary>
    InvalidApiKey,

    /// <summary>No program listens at the address.</summary>
    NothingListens,

    /// <summary>The name of the computer is unknown.</summary>
    UnknownHost,

    /// <summary>A program accepts the connection and does not answer in time.</summary>
    NoAnswer,

    /// <summary>The connection was lost once qBittorrent had answered.</summary>
    ConnectionLost,

    /// <summary>No secure connection: a certificate this computer does not trust, or no HTTPS at the address.</summary>
    NotSecure,

    /// <summary>The address leads to another one, which is not followed.</summary>
    Redirected,

    /// <summary>The program that answers is not qBittorrent.</summary>
    OtherProgram,

    /// <summary>qBittorrent is older than 5.0.</summary>
    TooOld,

    /// <summary>qBittorrent asks for an identification (403 without a key).</summary>
    AccessRefused,

    /// <summary>qBittorrent refuses the API key (403 with a key), even from an address it would let in without one.</summary>
    ApiKeyRefused,

    /// <summary>qBittorrent refuses to be called by this address (401): its server domains, or a proxy on the way.</summary>
    AddressRefused,

    /// <summary>Another refusal or an error, with its status.</summary>
    ServerError,

    /// <summary>An answer that cannot be read.</summary>
    BadAnswer,

    /// <summary>The <c>.torrent</c> is larger than what qBittorrent accepts.</summary>
    TorrentTooLarge,

    /// <summary>The <c>.torrent</c> cannot be read any more, or is another one than when its files were chosen.</summary>
    TorrentChanged,

    /// <summary>The folder to download to cannot be used.</summary>
    InvalidSavePath,

    /// <summary>qBittorrent refuses to add the torrent, or did not add it in time.</summary>
    NotAdded,

    /// <summary>qBittorrent has the torrent without its list of files (a magnet link still resolving).</summary>
    NoFileList,

    /// <summary>The torrent or its selection changed since the preview: nothing is done, another preview is needed.</summary>
    ChangedSincePreview,

    /// <summary>qBittorrent has none of the files chosen.</summary>
    NoFileFound,

    /// <summary>qBittorrent did not take the whole selection.</summary>
    NotApplied,

    /// <summary>Stopped by the user once something was done.</summary>
    Cancelled
}

/// <summary>What a choice that could not be sent whole leaves in qBittorrent.</summary>
public enum QbittorrentOutcome
{
    Unchanged,

    /// <summary>The torrent was sent, and nothing tells whether it was added.</summary>
    MaybeAdded,

    /// <summary>The torrent was added, stopped, with every file selected.</summary>
    Added,

    /// <summary>The torrent is stopped, or was asked to be, and its selection may be changed in part.</summary>
    PartlyApplied
}

/// <summary>
/// qBittorrent could not be reached, refused, or did not finish. <see cref="Reason"/> says why and
/// <see cref="Consequence"/> what is left in qBittorrent, translated where they are shown; neither ever holds the API key.
/// </summary>
public sealed class QbittorrentException(
    QbittorrentProblem problem,
    LocalizedMessage reason,
    QbittorrentOutcome outcome = QbittorrentOutcome.Unchanged) : Exception(reason.Key)
{
    public QbittorrentProblem Problem { get; } = problem;

    public LocalizedMessage Reason { get; } = reason;

    public QbittorrentOutcome Outcome { get; } = outcome;

    public LocalizedMessage Consequence => Outcome switch
    {
        QbittorrentOutcome.MaybeAdded => LocalizedMessage.Create("qbittorrent.outcome_maybe_added"),
        QbittorrentOutcome.Added => LocalizedMessage.Create("qbittorrent.outcome_added"),
        QbittorrentOutcome.PartlyApplied => LocalizedMessage.Create("qbittorrent.outcome_partly_applied"),
        _ => LocalizedMessage.Create("qbittorrent.outcome_unchanged")
    };
}

/// <summary>
/// Where the Web UI of qBittorrent is, and the API key it asks for, if any. Not a record: its text would show the key.
/// </summary>
public sealed class QbittorrentConnection
{
    /// <summary>The address of the Web UI as qBittorrent sets it, on this computer.</summary>
    public const string DefaultAddress = "http://127.0.0.1:8080";

    private QbittorrentConnection(Uri address, string? apiKey)
    {
        Address = address;
        ApiKey = apiKey;
    }

    /// <summary>The address, which ends with <c>/</c>: the Web UI may be under a path of a server.</summary>
    public Uri Address { get; }

    /// <summary>The API key (qBittorrent 5.2 and later); <c>null</c> for none. Never shown nor logged.</summary>
    public string? ApiKey { get; }

    /// <summary>Whether the address is of this computer: the folders of qBittorrent are then those of RomSieve.</summary>
    public bool IsThisComputer => Address.IsLoopback;

    /// <summary>Whether the key travels on the network where it can be read.</summary>
    public bool SendsApiKeyInClear => ApiKey is not null && !IsThisComputer && Address.Scheme == Uri.UriSchemeHttp;

    /// <summary>
    /// Reads an address as the user types it (<c>nas:8080</c> is <c>http://nas:8080/</c>), without reaching it. Throws a
    /// <see cref="QbittorrentException"/> for anything but the address of a Web UI, an address with a user name or a
    /// password included, or for a key that cannot be one.
    /// </summary>
    public static QbittorrentConnection Create(string? address, string? apiKey = null)
    {
        var text = address?.Trim() ?? string.Empty;
        if (text.Contains('@', StringComparison.Ordinal))
        {
            // Not repeated: it may hold a password
            throw new QbittorrentException(QbittorrentProblem.InvalidAddress, LocalizedMessage.Create("qbittorrent.address_with_credentials"));
        }

        var withScheme = text.Contains("://", StringComparison.Ordinal) ? text : "http://" + text;
        if (!Uri.TryCreate(withScheme, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || uri.Host.Length == 0)
        {
            throw new QbittorrentException(QbittorrentProblem.InvalidAddress, LocalizedMessage.Create("qbittorrent.invalid_address", ("address", text), ("example", DefaultAddress)));
        }

        // Pasted from a browser, the address of the Web UI may end with "#/"
        var root = uri.GetLeftPart(UriPartial.Path);
        var key = apiKey?.Trim();
        if (key is not null && key.Any(c => c is <= ' ' or > '~'))
        {
            throw new QbittorrentException(QbittorrentProblem.InvalidApiKey, LocalizedMessage.Create("qbittorrent.invalid_api_key"));
        }

        return new QbittorrentConnection(new Uri(root.EndsWith('/') ? root : root + "/"), string.IsNullOrEmpty(key) ? null : key);
    }

    public override string ToString() => Address.AbsoluteUri;
}

/// <summary>The qBittorrent that answers.</summary>
/// <param name="Version">Its version, as it gives it (<c>v5.1.0</c>).</param>
/// <param name="ApiVersion">The version of its Web API.</param>
/// <param name="DefaultSavePath">The folder it downloads to, as the computer it runs on, or its container, names it.</param>
public sealed record QbittorrentServer(string Version, string ApiVersion, string DefaultSavePath);

/// <summary>A torrent qBittorrent has.</summary>
/// <param name="Hash">The identifier qBittorrent gives it, which is not the version 1 one for a hybrid torrent.</param>
/// <param name="SavePath">The folder it is downloaded to.</param>
/// <param name="IsRunning">Whether it downloads, shares, or waits to.</param>
public sealed record QbittorrentTorrent(string Hash, string Name, string SavePath, bool IsRunning)
{
    /// <summary>Whether qBittorrent is still loading it, just added or just after it starts: its state is not known yet.</summary>
    internal bool IsLoading { get; init; }

    /// <summary>
    /// The folder its files stay in until it is complete, when qBittorrent keeps the incomplete torrents apart; empty
    /// otherwise.
    /// </summary>
    public string DownloadPath { get; init; } = string.Empty;
}

/// <summary>Where qBittorrent puts the files of a torrent.</summary>
/// <param name="Path">The folder of the torrent, as the computer qBittorrent runs on, or its container, names it.</param>
/// <param name="IsSeen">
/// Whether qBittorrent sees it; <c>null</c> when it cannot say. One it does not see is created, which in a container may be
/// out of every folder shared with it.
/// </param>
/// <param name="IncompletePath">
/// The folder the files stay in until every file checked is there, before qBittorrent moves them to <paramref name="Path"/>;
/// <c>null</c> when they are written there straight away.
/// </param>
public sealed record QbittorrentFolder(string Path, bool? IsSeen, string? IncompletePath)
{
    /// <summary>Whether qBittorrent does not see the folder.</summary>
    public bool IsMissing => IsSeen == false;
}

/// <summary>The folders qBittorrent sees in one.</summary>
/// <param name="Path">The folder, as the computer qBittorrent runs on, or its container, names it.</param>
/// <param name="Parent">The folder that holds it; <c>null</c> for a root.</param>
/// <param name="Names">The names of the folders in it, sorted.</param>
public sealed record QbittorrentSubfolders(string Path, string? Parent, IReadOnlyList<string> Names)
{
    /// <summary>The whole path of one of <see cref="Names"/>.</summary>
    public string PathOf(string name) => QbittorrentPath.Combine(Path, name);
}

/// <summary>A number of files and their size in bytes.</summary>
public readonly record struct QbittorrentFiles(int Count, long Size)
{
    internal static QbittorrentFiles Of(IEnumerable<long> sizes)
    {
        var (count, size) = (0, 0L);
        foreach (var bytes in sizes)
        {
            count++;
            size += bytes;
        }

        return new QbittorrentFiles(count, size);
    }
}

/// <summary>
/// What sending the choice of the files of a torrent to qBittorrent would change. Nothing is changed yet. For a torrent
/// qBittorrent does not have, the files it would rename are only known once it is added.
/// </summary>
public sealed record QbittorrentPreview
{
    public required QbittorrentServer Server { get; init; }

    /// <summary>The torrent, when qBittorrent already has it.</summary>
    public QbittorrentTorrent? Torrent { get; init; }

    /// <summary>Whether the torrent is to be added.</summary>
    public bool IsNew => Torrent is null;

    /// <summary>
    /// Where its files go: the folder of the torrent qBittorrent has, or its default folder for one to add, which another
    /// folder chosen replaces (<see cref="IQbittorrentService.FindFolderAsync"/>).
    /// </summary>
    public QbittorrentFolder? Folder { get; init; }

    /// <summary>
    /// For a torrent to add, whether qBittorrent names other folders than this computer does: it runs on another one, or in
    /// a container of this one.
    /// </summary>
    public bool HasOwnFolders { get; init; }

    /// <summary>Whether qBittorrent can list its folders (<see cref="IQbittorrentService.ListFoldersAsync"/>).</summary>
    public bool CanListFolders => Folder is { IsSeen: not null };

    /// <summary>Files chosen that qBittorrent would not download yet; all of them for a torrent to add.</summary>
    public QbittorrentFiles ToCheck { get; init; }

    /// <summary>Files chosen that qBittorrent already downloads.</summary>
    public QbittorrentFiles AlreadyChecked { get; init; }

    /// <summary>
    /// Files that qBittorrent downloads and that are not chosen: the user keeps them, or leaves only the files chosen.
    /// None for a torrent to add, whose other files are never downloaded.
    /// </summary>
    public QbittorrentFiles OthersChecked { get; init; }

    /// <summary>
    /// Those of <see cref="OthersChecked"/> that the DAT does not know: the user may have chosen them by hand at another
    /// time, which RomSieve does not remember.
    /// </summary>
    public QbittorrentFiles UnknownChecked { get; init; }

    /// <summary>
    /// Those of <see cref="OthersChecked"/> whose game the collection the torrent was compared with already has: most often
    /// downloaded from this torrent another time, and shared since.
    /// </summary>
    public QbittorrentFiles OwnedChecked { get; init; }

    /// <summary>Paths of the files chosen that qBittorrent does not have under their name: it renamed them.</summary>
    public IReadOnlyList<string> NotFound { get; init; } = [];

    /// <summary>Whether qBittorrent downloads every file of the torrent, as when it was added there without a choice.</summary>
    public bool IsAllChecked { get; init; }

    /// <summary>Whether the user has to say what becomes of <see cref="OthersChecked"/>.</summary>
    public bool NeedsChoice => OthersChecked.Count > 0;

    /// <summary>
    /// The choice to offer first: to keep the files already checked, but for a torrent whose files are all checked, where
    /// it would leave everything to download.
    /// </summary>
    public bool SuggestsKeeping => !IsAllChecked;

    /// <summary>Whether sending would change something: a torrent left as it is is not stopped.</summary>
    public bool HasChanges(bool keepChecked) => IsNew || ToCheck.Count > 0 || (!keepChecked && OthersChecked.Count > 0);

    /// <summary>The files qBittorrent would download after it.</summary>
    public QbittorrentFiles Total(bool keepChecked)
    {
        var total = new QbittorrentFiles(ToCheck.Count + AlreadyChecked.Count, ToCheck.Size + AlreadyChecked.Size);
        return keepChecked ? new QbittorrentFiles(total.Count + OthersChecked.Count, total.Size + OthersChecked.Size) : total;
    }

    // Null only in a preview the service did not make, which it cannot apply: "required" is refused on an internal member
    internal QbittorrentConnection Connection { get; init; } = null!;

    internal TorrentSelectionResult Selection { get; init; } = null!;

    /// <summary>Whether each file was checked, by its number in qBittorrent, to see a change made since.</summary>
    internal IReadOnlyDictionary<int, bool> CheckedByIndex { get; init; } = new Dictionary<int, bool>();
}

/// <summary>How to send a choice that was previewed.</summary>
/// <param name="TorrentPath">The <c>.torrent</c> the files were chosen in, sent when qBittorrent does not have it.</param>
/// <param name="KeepChecked">Whether the other files checked stay so (<see cref="QbittorrentPreview.OthersChecked"/>).</param>
/// <param name="SavePath">
/// The folder to download a new torrent to; <c>null</c> for the one of qBittorrent. The folder of a torrent it already
/// has never changes.
/// </param>
/// <param name="DestinationDir">The destination of the sorts, which the downloads stay out of.</param>
public sealed record QbittorrentSendOptions(string TorrentPath, bool KeepChecked = false, string? SavePath = null, string? DestinationDir = null);

/// <summary>What was done: the torrent is stopped, but when nothing had to change, and the user starts it.</summary>
/// <param name="IsNew">Whether the torrent was added.</param>
/// <param name="HasChanged">Whether something was changed; otherwise the selection was already the one asked.</param>
/// <param name="WasStopped">Whether a running torrent was stopped.</param>
/// <param name="ToDownload">The files qBittorrent downloads once started.</param>
/// <param name="Checked">Files checked by the operation, for a torrent it already had.</param>
/// <param name="Unchecked">Files unchecked by it, likewise; none is deleted from the disk.</param>
/// <param name="NotFound">Paths of the files chosen that qBittorrent renamed, to check by hand.</param>
public sealed record QbittorrentResult(
    QbittorrentTorrent Torrent,
    bool IsNew,
    bool HasChanged,
    bool WasStopped,
    QbittorrentFiles ToDownload,
    QbittorrentFiles Checked,
    QbittorrentFiles Unchecked,
    IReadOnlyList<string> NotFound);
