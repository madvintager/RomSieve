using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RomSieve.App.Abstractions;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;

namespace RomSieve.App.ViewModels;

/// <summary>What the window that sends a choice to qBittorrent is about.</summary>
/// <param name="TorrentPath">The <c>.torrent</c> the files were chosen in.</param>
/// <param name="Selection">The files chosen.</param>
/// <param name="OneGameOneRom">Whether the 1G1R chose between the versions, for the summary.</param>
/// <param name="DestinationDir">The destination of the sorts, which the downloads stay out of.</param>
/// <param name="ChangedBoxes">Boxes changed by the user among the files unknown to the DAT, kept nowhere.</param>
public sealed record QbittorrentSendRequest(string TorrentPath, TorrentSelectionResult Selection, OneGameOneRomState OneGameOneRom, string? DestinationDir, int ChangedBoxes = 0);

/// <summary>
/// The choice of the files of a torrent to give to qBittorrent (window <c>QbittorrentWindow</c>): the connection, the
/// folder, what would change, then the sending. Nothing is changed in qBittorrent before <see cref="SendAsync"/>, and
/// nothing is reached before the user tests the connection, but for an address where it succeeded before.
/// The texts are those of the language at the opening: the window is modal, and the language cannot change under it.
/// </summary>
public sealed partial class QbittorrentViewModel : ViewModelBase
{
    private readonly IQbittorrentService _qbittorrent;
    private readonly IDialogService _dialogService;
    private readonly ILocalizationService _localization;
    private readonly QbittorrentSendRequest _request;
    private readonly Action<LogLevel, LocalizedMessage> _log;
    private QbittorrentConnection? _kept;
    private QbittorrentPreview? _preview;
    private bool _hasSent;
    private bool _hasSentInPart;
    private CancellationTokenSource? _cancellation;

    public QbittorrentViewModel(
        IQbittorrentService qbittorrent,
        IDialogService dialogService,
        ILocalizationService localization,
        QbittorrentSendRequest request,
        Action<LogLevel, LocalizedMessage> log)
    {
        _qbittorrent = qbittorrent;
        _dialogService = dialogService;
        _localization = localization;
        _request = request;
        _log = log;
        I18n = new UiStringsIndexer(localization);
        var summary = request.Selection.DescribeSummary(request.OneGameOneRom).Select(localization.Format).ToList();
        if (request.Selection.HasManyUnknownFiles)
        {
            summary.Add(localization.Tr("log.torrent_many_unknown", ("unknown", request.Selection.UnknownCount), ("total", request.Selection.Files.Count)));
        }

        SummaryText = string.Join("\n", summary);
        ApiKeyTooltip = localization.Tr("qbittorrent_window.tooltip_api_key", ("path", qbittorrent.SettingsPath));
        _kept = qbittorrent.LoadConnection();
        _address = _kept?.ToString() ?? QbittorrentConnection.DefaultAddress;
        _apiKey = _kept?.ApiKey ?? string.Empty;
        UpdateKeyWarning();
        Refresh();
    }

    /// <summary>The translations of the window, which has no other context.</summary>
    public UiStringsIndexer I18n { get; }

    /// <summary>The numbers of the choice, one per line.</summary>
    public string SummaryText { get; }

    /// <summary>Where the key is kept, and for which address.</summary>
    public string ApiKeyTooltip { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    private string _address;

    /// <summary>The API key typed or kept; shown masked, and never in a message nor a log.</summary>
    [ObservableProperty]
    private string _apiKey;

    /// <summary>Warns that the key would travel where it can be read; empty otherwise.</summary>
    [ObservableProperty]
    private string _keyWarningText = string.Empty;

    /// <summary>What qBittorrent needs to answer: not once a connection succeeded at this address.</summary>
    [ObservableProperty]
    private bool _showsConnectionHint;

    /// <summary>Which qBittorrent answers, or why none does; empty before a test.</summary>
    [ObservableProperty]
    private string _connectionText = string.Empty;

    [ObservableProperty]
    private bool _isConnectionError;

    /// <summary>A connection or a sending is under way: the window only lets it be stopped.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditConnection))]
    [NotifyCanExecuteChangedFor(nameof(ConnectCommand))]
    private bool _isBusy;

    public bool CanEditConnection => !IsBusy;

    /// <summary>The folder to download a new torrent to; empty for the one of qBittorrent (<see cref="DefaultSavePath"/>).</summary>
    [ObservableProperty]
    private string _savePath = string.Empty;

    /// <summary>The folder qBittorrent uses without another one, or the one the torrent already has there.</summary>
    [ObservableProperty]
    private string _defaultSavePath = string.Empty;

    /// <summary>How to fill the folder, or why it cannot be changed.</summary>
    [ObservableProperty]
    private string _savePathHint = string.Empty;

    /// <summary>Why the folder cannot be used; empty when it can.</summary>
    [ObservableProperty]
    private string _savePathError = string.Empty;

    [ObservableProperty]
    private bool _canEditSavePath;

    [ObservableProperty]
    private string _browseTooltip = string.Empty;

    /// <summary>What sending would change, one line per number, or that the connection has to be tested first.</summary>
    [ObservableProperty]
    private string _changesText = string.Empty;

    /// <summary>Whether the folder and <see cref="ChangesText"/> still say something: not once the choice is sent.</summary>
    [ObservableProperty]
    private bool _showsChanges;

    /// <summary>The files checked there that are not chosen: the user says what becomes of them.</summary>
    [ObservableProperty]
    private bool _needsChoice;

    [ObservableProperty]
    private string _othersText = string.Empty;

    /// <summary>The part of <see cref="OthersText"/> unknown to the DAT, perhaps checked by hand; empty without any.</summary>
    [ObservableProperty]
    private string _unknownOthersText = string.Empty;

    /// <summary>
    /// The part of <see cref="OthersText"/> whose game the collection already has, which unchecking would stop sharing; empty
    /// without any.
    /// </summary>
    [ObservableProperty]
    private string _ownedOthersText = string.Empty;

    /// <summary>Whether the other files checked stay so.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ReplacesChecked))]
    private bool _keepsChecked;

    /// <summary>The opposite of <see cref="KeepsChecked"/>, for the other button.</summary>
    public bool ReplacesChecked
    {
        get => !KeepsChecked;
        set => KeepsChecked = !value;
    }

    /// <summary>What qBittorrent would download after the sending; empty before a test.</summary>
    [ObservableProperty]
    private string _totalText = string.Empty;

    /// <summary>How many of the files chosen qBittorrent does not have under their name; empty when it has them all.</summary>
    [ObservableProperty]
    private string _notFoundText = string.Empty;

    /// <summary>Their paths, one per line, to copy.</summary>
    [ObservableProperty]
    private string _notFoundPaths = string.Empty;

    /// <summary>What the sending did, or why it did not and what is left; empty before it.</summary>
    [ObservableProperty]
    private string _outcomeText = string.Empty;

    [ObservableProperty]
    private bool _isOutcomeError;

    /// <summary>What the sending does, or why it is not possible yet.</summary>
    [ObservableProperty]
    private string _sendTooltip = string.Empty;

    /// <summary>« Close », or « Cancel » while something is under way: it is stopped, and the window stays.</summary>
    [ObservableProperty]
    private string _closeText = string.Empty;

    /// <summary>Whether qBittorrent has the choice, all of it or a part: it was sent, or was there already.</summary>
    public bool HasChoiceThere => _hasSent || _hasSentInPart || _preview?.HasChanges(KeepsChecked) == false;

    /// <summary>
    /// Whether closing loses boxes the user changed among the files unknown to the DAT: they are kept nowhere, and
    /// qBittorrent does not have the choice.
    /// </summary>
    public bool NeedsCloseConfirmation =>
        _request.ChangedBoxes > 0 && !_hasSent && _preview?.HasChanges(KeepsChecked) != false;

    private bool CanConnect => !IsBusy && !string.IsNullOrWhiteSpace(Address);

    private bool CanSend => GetSendProblem() is null && !IsBusy;

    private bool CanBrowse => CanEditSavePath && _preview is { } preview && (preview.CanListFolders || !preview.HasOwnFolders);

    /// <summary>Connects at the opening of the window, only where a connection already succeeded.</summary>
    public Task OpenAsync() => _kept is null ? Task.CompletedTask : ConnectAsync();

    /// <summary>Stops the connection or the sending under way: the window says what is left of it.</summary>
    public void Stop() => _cancellation?.Cancel();

    /// <summary>Asks whether to lose the boxes changed, when there are some.</summary>
    public async Task<bool> ConfirmCloseAsync() =>
        !NeedsCloseConfirmation || await _dialogService.ShowConfirmationAsync(
            _localization.Tr("qbittorrent_window.close_title"),
            _localization.Tr("qbittorrent_window.close_confirm", ("count", _request.ChangedBoxes)));

    partial void OnAddressChanged(string value)
    {
        // The key kept is only for the address kept with it: another server never receives it
        if (_kept is { ApiKey: { } key } kept)
        {
            if (IsAddressOf(kept, value))
            {
                ApiKey = ApiKey.Length == 0 ? key : ApiKey;
            }
            else if (ApiKey.Trim() == key)
            {
                ApiKey = string.Empty;
            }
        }

        ForgetConnection();
        UpdateKeyWarning();
    }

    partial void OnApiKeyChanged(string value)
    {
        ForgetConnection();
        UpdateKeyWarning();
    }

    partial void OnSavePathChanged(string value) => Refresh();

    partial void OnKeepsCheckedChanged(bool value) => Refresh();

    partial void OnIsBusyChanged(bool value) => Refresh();

    private static bool IsAddressOf(QbittorrentConnection connection, string address)
    {
        try
        {
            return QbittorrentConnection.Create(address).Address == connection.Address;
        }
        catch (QbittorrentException)
        {
            return false;
        }
    }

    private void UpdateKeyWarning()
    {
        try
        {
            var connection = QbittorrentConnection.Create(Address, ApiKey);
            KeyWarningText = connection.SendsApiKeyInClear
                ? _localization.Tr("qbittorrent.key_in_clear")
                : string.Empty;
        }
        catch (QbittorrentException)
        {
            // Not an address yet: the test says it
            KeyWarningText = string.Empty;
        }
    }

    // What was read is about another address or another key
    private void ForgetConnection()
    {
        _preview = null;
        ConnectionText = string.Empty;
        IsConnectionError = false;
        ShowNotFound([]);
        Refresh();
    }

    /// <summary>
    /// Tests the connection, keeps it when it succeeds, then reads what sending the choice would change. Nothing is
    /// changed in qBittorrent.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanConnect))]
    public async Task ConnectAsync()
    {
        ForgetConnection();
        OutcomeText = string.Empty;
        IsOutcomeError = false;
        QbittorrentConnection connection;
        try
        {
            connection = QbittorrentConnection.Create(Address, ApiKey);
        }
        catch (QbittorrentException ex)
        {
            ShowConnectionError(_localization.Format(ex.Reason));
            return;
        }

        ConnectionText = _localization.Tr("qbittorrent_window.connecting");
        await RunAsync(async cancellationToken =>
        {
            try
            {
                await _qbittorrent.TestAsync(connection, cancellationToken);
                var keepingError = Keep(connection);

                // Aside: the files of a large torrent are compared one by one
                var preview = await Task.Run(() => _qbittorrent.PrepareAsync(connection, _request.Selection, cancellationToken), cancellationToken);
                ShowPreview(preview);
                ConnectionText = _localization.Tr("qbittorrent_window.connected", ("version", preview.Server.Version));
                if (keepingError is not null)
                {
                    ConnectionText += "\n" + _localization.Tr("qbittorrent_window.not_kept", ("error", keepingError));
                }
            }
            catch (QbittorrentException ex)
            {
                ShowConnectionError(_localization.Format(ex.Reason));
            }
            catch (OperationCanceledException)
            {
                ConnectionText = string.Empty;
            }
        });
    }

    /// <summary>Chooses a folder of this computer when qBittorrent names the same ones, or else one of those it sees.</summary>
    [RelayCommand(CanExecute = nameof(CanBrowse))]
    public async Task BrowseSavePathAsync()
    {
        if (_preview is { HasOwnFolders: true } preview)
        {
            var folders = new QbittorrentFoldersViewModel(_qbittorrent, _localization, preview, ChosenSavePath);
            if (await _dialogService.ShowQbittorrentFoldersAsync(folders) && folders.ChosenPath.Length > 0)
            {
                SavePath = folders.ChosenPath;
            }

            return;
        }

        var folder = await _dialogService.PickFolderAsync(
            _localization.Tr("qbittorrent_window.browse_title"),
            string.IsNullOrWhiteSpace(SavePath) ? DefaultSavePath : SavePath.Trim());
        if (!string.IsNullOrWhiteSpace(folder))
        {
            SavePath = folder;
        }
    }

    /// <summary>
    /// Sends the choice as it was previewed. Whatever happens, another sending needs another reading of what qBittorrent
    /// has.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSend))]
    public async Task SendAsync()
    {
        if (_preview is not { } preview)
        {
            return;
        }

        var options = new QbittorrentSendOptions(_request.TorrentPath, KeepsChecked && preview.NeedsChoice, ChosenSavePath, _request.DestinationDir);
        if (!await ConfirmFolderAsync(preview, options.SavePath))
        {
            return;
        }

        OutcomeText = _localization.Tr("qbittorrent_window.sending");
        IsOutcomeError = false;
        await RunAsync(async cancellationToken =>
        {
            try
            {
                var result = await Task.Run(() => _qbittorrent.ApplyAsync(preview, options, cancellationToken), cancellationToken);
                _hasSent = true;
                ShowResult(result);
            }
            catch (QbittorrentException ex)
            {
                OutcomeText = _localization.Format(ex.Reason) + "\n" + _localization.Format(ex.Consequence);
                IsOutcomeError = true;
                if (ex.Outcome != QbittorrentOutcome.Unchanged)
                {
                    _hasSentInPart = true;
                    _log(LogLevel.Warn, ex.Consequence);
                }
            }
            catch (OperationCanceledException)
            {
                // Before the first request that changes something
                OutcomeText = _localization.Tr("qbittorrent.cancelled") + " " + _localization.Tr("qbittorrent.outcome_unchanged");
                IsOutcomeError = true;
            }

            _preview = null;
        });
    }

    /// <summary>
    /// Whether to send to a folder typed: one qBittorrent does not see is asked about first, as it may be out of the
    /// folders its container shares. The folder of the preview was told in it.
    /// </summary>
    private async Task<bool> ConfirmFolderAsync(QbittorrentPreview preview, string? savePath)
    {
        if (savePath is null || FolderOf(preview) is { IsSeen: not null })
        {
            return true;
        }

        QbittorrentFolder? folder = null;
        OutcomeText = string.Empty;
        await RunAsync(async cancellationToken =>
        {
            try
            {
                folder = await Task.Run(() => _qbittorrent.FindFolderAsync(preview, savePath, cancellationToken), cancellationToken);
            }
            catch (QbittorrentException ex)
            {
                OutcomeText = _localization.Format(ex.Reason) + "\n" + _localization.Tr("qbittorrent.outcome_unchanged");
                IsOutcomeError = true;
            }
            catch (OperationCanceledException)
            {
                OutcomeText = _localization.Tr("qbittorrent.cancelled") + " " + _localization.Tr("qbittorrent.outcome_unchanged");
                IsOutcomeError = true;
            }
        });
        return folder is { IsMissing: false }
            || (folder is not null && await _dialogService.ShowConfirmationAsync(
                _localization.Tr("qbittorrent_window.folder_missing_title"),
                _localization.Tr("qbittorrent.preview_folder_missing", ("path", savePath)) + "\n\n" + _localization.Tr("qbittorrent_window.folder_missing_question")));
    }

    /// <summary>
    /// Where the files go: the folder of the preview, or a folder typed, of which only the folder of the incomplete files is
    /// known before the sending.
    /// </summary>
    private QbittorrentFolder? FolderOf(QbittorrentPreview preview) =>
        ChosenSavePath is { } typed && preview.Folder is { } folder && !string.Equals(typed.TrimEnd('/', '\\'), folder.Path.TrimEnd('/', '\\'), StringComparison.Ordinal)
            ? new QbittorrentFolder(typed, null, folder.IncompletePath)
            : preview.Folder;

    private string? ChosenSavePath => _preview is { IsNew: true } && !string.IsNullOrWhiteSpace(SavePath) ? SavePath.Trim() : null;

    private async Task RunAsync(Func<CancellationToken, Task> action)
    {
        using var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        IsBusy = true;
        try
        {
            await action(cancellation.Token);
        }
        finally
        {
            _cancellation = null;
            IsBusy = false;
        }
    }

    // Only a connection that succeeded is kept; the message of the error when its file cannot be written
    private string? Keep(QbittorrentConnection connection)
    {
        if (_kept is { } kept && kept.Address == connection.Address && kept.ApiKey == connection.ApiKey)
        {
            return null;
        }

        _kept = connection;
        try
        {
            _qbittorrent.SaveConnection(connection);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return ex.Message;
        }
    }

    private void ShowConnectionError(string text)
    {
        ConnectionText = text;
        IsConnectionError = true;
    }

    private void ShowPreview(QbittorrentPreview preview)
    {
        _preview = preview;
        KeepsChecked = preview.SuggestsKeeping;
        DefaultSavePath = preview.Torrent?.SavePath ?? preview.Server.DefaultSavePath;
        if (!preview.IsNew)
        {
            // A folder typed before would not be used
            SavePath = string.Empty;
        }

        ShowNotFound(preview.NotFound);
        Refresh();
    }

    private void ShowResult(QbittorrentResult result)
    {
        if (result.HasChanged)
        {
            var sent = Describe("qbittorrent.sent", result.ToDownload);
            OutcomeText = _localization.Format(sent) + "\n" + _localization.Tr(result.WasStopped ? "qbittorrent.sent_was_stopped" : "qbittorrent.sent_stopped");
            _log(LogLevel.Ok, sent);
        }
        else
        {
            OutcomeText = _localization.Tr("qbittorrent.nothing_to_change");
        }

        ShowNotFound(result.NotFound);
        if (result.NotFound.Count > 0)
        {
            NotFoundText += "\n" + _localization.Tr("qbittorrent.check_by_hand");
        }
    }

    private void ShowNotFound(IReadOnlyList<string> paths)
    {
        NotFoundText = paths.Count == 0 ? string.Empty : _localization.Tr("qbittorrent.not_found", ("count", paths.Count));
        NotFoundPaths = string.Join("\n", paths);
    }

    /// <summary>Why the choice cannot be sent now, or null.</summary>
    private string? GetSendProblem()
    {
        if (_preview is null)
        {
            return _localization.Tr(_hasSent ? "qbittorrent_window.already_sent" : "qbittorrent_window.test_first");
        }

        if (SavePathError.Length > 0)
        {
            return SavePathError;
        }

        return _preview.HasChanges(KeepsChecked) ? null : _localization.Tr("qbittorrent_window.nothing_to_send");
    }

    // Everything that follows from what qBittorrent has, the folder typed and the choice about the other files
    private void Refresh()
    {
        var preview = _preview;
        CanEditSavePath = !IsBusy && preview is { IsNew: true };
        SavePathHint = _localization.Tr(preview switch
        {
            null => "qbittorrent_window.test_first",
            { IsNew: false } => "qbittorrent_window.folder_present",
            { HasOwnFolders: true } => "qbittorrent_window.folder_remote",
            _ => "qbittorrent_window.folder_local"
        });
        SavePathError = preview is not null && _qbittorrent.CheckSavePath(preview, ChosenSavePath, _request.DestinationDir) is { } problem
            ? _localization.Format(problem)
            : string.Empty;
        BrowseTooltip = preview switch
        {
            null or { IsNew: false } => SavePathHint,
            { HasOwnFolders: false } => _localization.Tr("qbittorrent_window.tooltip_browse"),
            { CanListFolders: true } => _localization.Tr("qbittorrent_window.tooltip_browse_remote"),
            _ => _localization.Tr("qbittorrent_window.tooltip_browse_unknown")
        };
        if (preview is null)
        {
            DefaultSavePath = string.Empty;
        }

        ShowsConnectionHint = IsConnectionError || _kept is not { } kept || !IsAddressOf(kept, Address);
        ShowsChanges = preview is not null || !_hasSent;
        ChangesText = preview is null ? _localization.Tr("qbittorrent_window.changes_after_test") : DescribeChanges(preview);
        NeedsChoice = preview is { NeedsChoice: true };
        OthersText = NeedsChoice ? Text("qbittorrent.preview_others", preview!.OthersChecked) : string.Empty;
        UnknownOthersText = preview is { UnknownChecked.Count: > 0 } ? Text("qbittorrent.preview_others_unknown", preview.UnknownChecked) : string.Empty;
        OwnedOthersText = preview is { OwnedChecked.Count: > 0 } ? Text("qbittorrent.preview_others_owned", preview.OwnedChecked) : string.Empty;
        TotalText = preview is not null ? Text("qbittorrent.preview_total", preview.Total(KeepsChecked)) : string.Empty;
        SendTooltip = GetSendProblem() ?? _localization.Tr("qbittorrent_window.tooltip_send");
        CloseText = _localization.Tr(IsBusy ? "dialog.btn_cancel" : "qbittorrent_window.btn_close");
        SendCommand.NotifyCanExecuteChanged();
        BrowseSavePathCommand.NotifyCanExecuteChanged();
    }

    private string DescribeChanges(QbittorrentPreview preview)
    {
        List<string> lines = [];
        if (preview.Torrent is { } torrent)
        {
            var state = !torrent.IsRunning ? "qbittorrent.preview_stopped"
                : preview.HasChanges(KeepsChecked) ? "qbittorrent.preview_running_to_stop"
                : "qbittorrent.preview_running";
            lines.Add(_localization.Tr(state, ("path", torrent.SavePath)));
            if (!preview.HasChanges(KeepsChecked))
            {
                lines.Add(_localization.Tr("qbittorrent_window.nothing_to_send"));
                AddFolder(lines, preview);
                return string.Join("\n", lines);
            }

            AddFolder(lines, preview);
            foreach (var (key, files) in new[] { ("qbittorrent.preview_to_check", preview.ToCheck), ("qbittorrent.preview_already_checked", preview.AlreadyChecked) })
            {
                if (files.Count > 0)
                {
                    lines.Add(Text(key, files));
                }
            }
        }
        else
        {
            lines.Add(_localization.Tr("qbittorrent.preview_new", ("path", ChosenSavePath ?? preview.Server.DefaultSavePath)));
            AddFolder(lines, preview);
            lines.Add(Text("qbittorrent.preview_to_check", preview.ToCheck));
        }

        return string.Join("\n", lines);
    }

    // The folder the files wait in, and a folder qBittorrent does not see, which a container may keep to itself
    private void AddFolder(List<string> lines, QbittorrentPreview preview)
    {
        var folder = FolderOf(preview);
        if (folder?.IncompletePath is { } incomplete)
        {
            lines.Add(_localization.Tr("qbittorrent.preview_incomplete", ("incomplete", incomplete), ("path", folder.Path)));
        }

        if (folder is { IsMissing: true })
        {
            lines.Add(_localization.Tr("qbittorrent.preview_folder_missing", ("path", folder.Path)));
        }
    }

    private string Text(string key, QbittorrentFiles files) => _localization.Format(Describe(key, files));

    private static LocalizedMessage Describe(string key, QbittorrentFiles files) =>
        LocalizedMessage.Create(key, ("count", files.Count), ("size", SizeFormatting.ToMessage(files.Size)));
}
