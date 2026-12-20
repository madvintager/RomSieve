using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.App.ViewModels;

/// <summary>
/// The folders qBittorrent sees (window <c>QbittorrentFoldersWindow</c>), to choose the one a torrent is downloaded to when
/// they are not those of this computer. They are only read, one folder at a time, from the qBittorrent of the preview.
/// </summary>
public sealed partial class QbittorrentFoldersViewModel : ViewModelBase
{
    private readonly IQbittorrentService _qbittorrent;
    private readonly ILocalizationService _localization;
    private readonly QbittorrentPreview _preview;
    private readonly string? _start;
    private readonly CancellationTokenSource _closing = new();
    private QbittorrentSubfolders? _current;

    /// <param name="start">The folder to open first; the one of qBittorrent without any.</param>
    public QbittorrentFoldersViewModel(IQbittorrentService qbittorrent, ILocalizationService localization, QbittorrentPreview preview, string? start)
    {
        _qbittorrent = qbittorrent;
        _localization = localization;
        _preview = preview;
        _start = start;
        I18n = new UiStringsIndexer(localization);
    }

    /// <summary>The translations of the window, which has no other context.</summary>
    public UiStringsIndexer I18n { get; }

    /// <summary>The folder open; empty until one is.</summary>
    [ObservableProperty]
    private string _path = string.Empty;

    /// <summary>The names of the folders in it.</summary>
    [ObservableProperty]
    private IReadOnlyList<string> _folders = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ChosenPath), nameof(ChosenText))]
    [NotifyCanExecuteChangedFor(nameof(OpenSelectedCommand))]
    private string? _selectedFolder;

    /// <summary>What is being read, why nothing is shown, or that another folder is; empty otherwise.</summary>
    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private bool _isError;

    /// <summary>A folder is being read: the one shown stays until then.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChoose))]
    [NotifyCanExecuteChangedFor(nameof(OpenSelectedCommand), nameof(OpenParentCommand))]
    private bool _isBusy;

    /// <summary>The folder selected, or the one open without a selection; empty until one is open.</summary>
    public string ChosenPath => _current is not { } current ? string.Empty
        : SelectedFolder is { } name ? current.PathOf(name)
        : current.Path;

    public string ChosenText => _current is null ? string.Empty : _localization.Tr("qbittorrent_folders.chosen", ("path", ChosenPath));

    public bool CanChoose => !IsBusy && _current is not null;

    private bool CanOpenSelected => !IsBusy && SelectedFolder is not null;

    private bool CanOpenParent => !IsBusy && _current?.Parent is not null;

    /// <summary>Opens the first folder, once the window is shown.</summary>
    public Task OpenAsync() => ReadAsync(_start);

    [RelayCommand(CanExecute = nameof(CanOpenSelected))]
    public Task OpenSelectedAsync() => ReadAsync(ChosenPath);

    [RelayCommand(CanExecute = nameof(CanOpenParent))]
    public Task OpenParentAsync() => ReadAsync(_current?.Parent);

    /// <summary>Stops the reading under way: the window closes.</summary>
    public void Stop() => _closing.Cancel();

    private async Task ReadAsync(string? path)
    {
        IsBusy = true;
        IsError = false;
        StatusText = _localization.Tr("qbittorrent_folders.reading");
        try
        {
            if (await _qbittorrent.ListFoldersAsync(_preview, path, _closing.Token) is not { } read)
            {
                ShowError(_localization.Tr("qbittorrent_folders.none_listed"));
                return;
            }

            _current = read;
            SelectedFolder = null;
            Path = read.Path;
            Folders = read.Names;
            OnPropertyChanged(nameof(ChosenPath));
            OnPropertyChanged(nameof(ChosenText));
            StatusText = path is not null && path != read.Path
                ? _localization.Tr("qbittorrent_folders.not_opened", ("path", path), ("seen", read.Path))
                : read.Names.Count == 0 ? _localization.Tr("qbittorrent_folders.empty") : string.Empty;
        }
        catch (QbittorrentException ex)
        {
            ShowError(_localization.Format(ex.Reason));
        }
        catch (OperationCanceledException)
        {
            StatusText = string.Empty;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void ShowError(string text)
    {
        StatusText = text;
        IsError = true;
    }
}
