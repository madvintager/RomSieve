using System.Diagnostics.CodeAnalysis;
using CommunityToolkit.Mvvm.Input;
using RomSieve.App.Abstractions;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.App.ViewModels;

/// <summary>
/// The torrent shown in the table in place of the source: opened from the Collection step, simulated with the options of
/// the moment, until it is closed. It is never an option: neither <c>config.json</c> nor a profile keeps it. Its files are
/// not on the disk, so nothing of it is ever sorted (<see cref="ExecutionViewModel.CanStartSort"/>).
/// </summary>
public sealed partial class TorrentSessionViewModel : ViewModelBase
{
    private readonly ITorrentReader _reader;
    private readonly IDialogService _dialogService;
    private readonly ILocalizationService _localization;
    private readonly Func<bool> _canChooseFiles;
    private readonly Func<bool> _isRunning;
    private readonly Func<Task> _simulate;

    /// <param name="canChooseFiles">Whether a DAT is chosen that the names of a torrent can be compared with.</param>
    /// <param name="isRunning">Whether a run goes on: the torrent it reads is neither closed nor replaced.</param>
    /// <param name="simulate">Simulates the torrent just opened.</param>
    public TorrentSessionViewModel(
        ITorrentReader reader,
        IDialogService dialogService,
        ILocalizationService localization,
        Func<bool> canChooseFiles,
        Func<bool> isRunning,
        Func<Task> simulate)
    {
        _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _canChooseFiles = canChooseFiles ?? throw new ArgumentNullException(nameof(canChooseFiles));
        _isRunning = isRunning ?? throw new ArgumentNullException(nameof(isRunning));
        _simulate = simulate ?? throw new ArgumentNullException(nameof(simulate));
    }

    /// <summary>Raised when a torrent is opened, replaced by another one or closed: the results shown are no longer its own.</summary>
    public event EventHandler? Changed;

    /// <summary>The torrent open; <c>null</c> while the source is what is simulated and sorted.</summary>
    public TorrentFileList? Torrent { get; private set; }

    /// <summary>Path of the <c>.torrent</c> file read.</summary>
    public string? FilePath { get; private set; }

    [MemberNotNullWhen(true, nameof(Torrent), nameof(FilePath))]
    public bool IsOpen => Torrent is not null && FilePath is not null;

    /// <summary>The torrent, named above the table.</summary>
    public string Title => Torrent is { } torrent ? _localization.Tr("torrent.banner_title", ("name", torrent.Name)) : string.Empty;

    /// <summary>A torrent is only opened with a DAT chosen, which its names are compared with.</summary>
    public bool CanOpen => !_isRunning() && _canChooseFiles();

    public bool CanClose => IsOpen && !_isRunning();

    /// <summary>
    /// Asks for a <c>.torrent</c> file, then shows its games in the table: only its names and sizes are read, and nothing is
    /// downloaded. A file that cannot be read leaves what is shown as it is.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanOpen))]
    public async Task OpenAsync()
    {
        var path = await _dialogService.PickOpenFileAsync(
            _localization.Tr("dialog.torrent_pick_title"),
            [new(_localization.Tr("dialog.torrent_filter"), ["torrent"])]);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        TorrentFileList torrent;
        try
        {
            torrent = await Task.Run(() => _reader.Read(path, CancellationToken.None));
        }
        catch (TorrentReadException ex)
        {
            await _dialogService.ShowErrorAsync(
                _localization.Tr("dialog.torrent_unreadable_title"),
                _localization.Tr("dialog.torrent_unreadable", ("path", path), ("error", _localization.Format(ex.Reason))));
            return;
        }

        // A run may have started while the torrent was read
        if (!CanOpen)
        {
            return;
        }

        Show(torrent, path);
        await _simulate();
    }

    /// <summary>Goes back to the source: the table is emptied, for its next simulation.</summary>
    [RelayCommand(CanExecute = nameof(CanClose))]
    public void Close()
    {
        if (CanClose)
        {
            Show(null, null);
        }
    }

    private void Show(TorrentFileList? torrent, string? path)
    {
        Torrent = torrent;
        FilePath = path;
        OnPropertyChanged(nameof(Torrent));
        OnPropertyChanged(nameof(FilePath));
        OnPropertyChanged(nameof(IsOpen));
        OnPropertyChanged(nameof(Title));
        NotifyCommandsCanExecuteChanged();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void NotifyCommandsCanExecuteChanged()
    {
        OnPropertyChanged(nameof(CanOpen));
        OnPropertyChanged(nameof(CanClose));
        OpenCommand.NotifyCanExecuteChanged();
        CloseCommand.NotifyCanExecuteChanged();
    }

    public void RefreshTranslations() => OnPropertyChanged(nameof(Title));
}
