using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RomSieve.App.Abstractions;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;

namespace RomSieve.App.ViewModels;

/// <summary>
/// The collection the torrent open is compared with, to download only what it lacks: chosen in the banner of the torrent,
/// read once, then kept in memory until RomSieve is closed. It is never an option: neither <c>config.json</c> nor a
/// profile keeps it, and its folders are only read.
/// </summary>
public sealed partial class TorrentCollectionViewModel : ViewModelBase
{
    private readonly IDialogService _dialogService;
    private readonly ILocalizationService _localization;
    private readonly DirectoriesViewModel _directories;
    private readonly Func<SortConfig> _buildConfig;
    private readonly Func<bool> _canCompare;
    private readonly Func<IReadOnlyList<string>, Task<OwnedCollection?>> _read;
    private readonly Func<Task> _simulate;

    // The last collection read, compared or not; null once a sort or an undo may have changed its folders
    private OwnedCollection? _kept;
    private DateTime _readAt;

    /// <param name="directories">The Collection and Output steps, whose folders are proposed.</param>
    /// <param name="buildConfig">The options of the moment, which a collection is read with.</param>
    /// <param name="canCompare">Whether a torrent is open and nothing runs.</param>
    /// <param name="read">Reads the folders given; <c>null</c> when it was stopped or failed, which has then been told.</param>
    /// <param name="simulate">Simulates the torrent open.</param>
    public TorrentCollectionViewModel(
        IDialogService dialogService,
        ILocalizationService localization,
        DirectoriesViewModel directories,
        Func<SortConfig> buildConfig,
        Func<bool> canCompare,
        Func<IReadOnlyList<string>, Task<OwnedCollection?>> read,
        Func<Task> simulate)
    {
        _dialogService = dialogService ?? throw new ArgumentNullException(nameof(dialogService));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _directories = directories ?? throw new ArgumentNullException(nameof(directories));
        _buildConfig = buildConfig ?? throw new ArgumentNullException(nameof(buildConfig));
        _canCompare = canCompare ?? throw new ArgumentNullException(nameof(canCompare));
        _read = read ?? throw new ArgumentNullException(nameof(read));
        _simulate = simulate ?? throw new ArgumentNullException(nameof(simulate));
        _directories.PropertyChanged += (_, _) => NotifyCommandsCanExecuteChanged();
    }

    /// <summary>The collection the torrent is compared with; <c>null</c> without a comparison.</summary>
    public OwnedCollection? Collection { get; private set; }

    [MemberNotNullWhen(true, nameof(Collection))]
    public bool IsCompared => Collection is not null;

    /// <summary>
    /// Whether the versions the options prefer to those of the collection are downloaded too: the choice is made again at
    /// once.
    /// </summary>
    [ObservableProperty]
    private bool _downloadsBetterVersions;

    /// <summary>Test hook: folders the banner names instead of the temporary ones of the test, in the screenshots of the guide.</summary>
    internal IReadOnlyList<string>? SampleFoldersForTests { get; set; }

    /// <summary>The simulation started by the last change of <see cref="DownloadsBetterVersions"/>, for those who wait for it.</summary>
    public Task ChoosingAgain { get; private set; } = Task.CompletedTask;

    /// <summary>The games found, then the folders, which the banner may cut.</summary>
    public string SummaryText => Collection is { } collection
        ? _localization.Tr(
            "torrent.collection_banner",
            ("whole", collection.WholeCount),
            ("incomplete", collection.IncompleteCount),
            ("folders", string.Join(" ; ", SampleFoldersForTests ?? collection.Folders)))
        : string.Empty;

    /// <summary>Every folder on its line, when they were read, and what is only known by its name.</summary>
    public string SummaryTooltip
    {
        get
        {
            if (Collection is not { } collection)
            {
                return string.Empty;
            }

            List<string> lines =
            [
                .. collection.Folders,
                _localization.Tr("torrent.collection_read_at", ("time", _readAt.ToString("t", CultureInfo.CurrentCulture)), ("files", collection.FileCount), ("unknown", collection.UnknownCount))
            ];
            if (collection.KnownByNameCount > 0)
            {
                lines.Add(_localization.Tr("log.collection_known_by_name", ("count", collection.KnownByNameCount)));
            }

            lines.Add(_localization.Tr("torrent.tooltip_collection"));
            return string.Join(Environment.NewLine, lines);
        }
    }

    /// <summary>The sources of the Collection step, named under their entry of the menu.</summary>
    public string SourcesText => DescribeFolders(Sources);

    /// <summary>The destination of the Output step, named under its entry of the menu.</summary>
    public string DestinationText => DescribeFolders(Destination);

    public bool CanCompare => _canCompare();

    public bool CanCompareWithSources => CanCompare && Sources.Count > 0;

    public bool CanCompareWithDestination => CanCompare && Destination.Count > 0;

    public bool CanCompareWithBoth => CanCompareWithSources && CanCompareWithDestination;

    /// <summary>Whether the comparison can be changed or stopped.</summary>
    public bool CanChange => CanCompare && IsCompared;

    private IReadOnlyList<string> Sources => _directories.Sources;

    private IReadOnlyList<string> Destination => _directories.DestinationDir?.Trim() is { Length: > 0 } destination ? [destination] : [];

    [RelayCommand(CanExecute = nameof(CanCompareWithSources))]
    public Task CompareWithSourcesAsync() => CompareAsync(Sources);

    [RelayCommand(CanExecute = nameof(CanCompareWithDestination))]
    public Task CompareWithDestinationAsync() => CompareAsync(Destination);

    [RelayCommand(CanExecute = nameof(CanCompareWithBoth))]
    public Task CompareWithBothAsync() => CompareAsync([.. Sources, .. Destination]);

    /// <summary>Compares with folders of the user's choice, several of them at once if they want.</summary>
    [RelayCommand(CanExecute = nameof(CanCompare))]
    public async Task CompareWithFoldersAsync()
    {
        var folders = await _dialogService.PickFoldersAsync(_localization.Tr("dialog.torrent_collection_pick_title"), Collection?.Folders[0]);
        if (folders.Count > 0)
        {
            await CompareAsync(folders);
        }
    }

    /// <summary>Reads the folders compared again, for the files received or removed since.</summary>
    [RelayCommand(CanExecute = nameof(CanChange))]
    public async Task ReadAgainAsync()
    {
        if (Collection is { } collection)
        {
            await CompareAsync(collection.Folders, readAgain: true);
        }
    }

    /// <summary>Goes back to the whole choice of the torrent. The collection read is kept: comparing again is immediate.</summary>
    [RelayCommand(CanExecute = nameof(CanChange))]
    public async Task StopAsync()
    {
        if (!CanChange)
        {
            return;
        }

        SetCollection(null);
        await _simulate();
    }

    /// <summary>
    /// Compares the torrent with the collection in <paramref name="folders"/>, read first unless it already is with the
    /// options of the moment (<paramref name="readAgain"/> reads it whatever is kept). A reading stopped or failed leaves
    /// the table and the comparison as they were.
    /// </summary>
    private async Task CompareAsync(IReadOnlyList<string> folders, bool readAgain = false)
    {
        if (!CanCompare || folders.Count == 0)
        {
            return;
        }

        var collection = !readAgain && _kept is { } kept && kept.IsReadFor(_buildConfig(), folders) ? kept : await ReadAsync(folders);
        if (collection is null)
        {
            return;
        }

        SetCollection(collection);
        await _simulate();
    }

    /// <summary>
    /// Before a simulation of <paramref name="config"/>: reads the collection compared again when it was read with another
    /// DAT or other options of identification, or when a sort may have changed its folders. <c>false</c> when it was
    /// stopped or failed: nothing is simulated then.
    /// </summary>
    public async Task<bool> PrepareAsync(SortConfig config)
    {
        if (Collection is not { } collection || (ReferenceEquals(collection, _kept) && collection.IsReadFor(config, collection.Folders)))
        {
            return true;
        }

        if (await ReadAsync(collection.Folders) is not { } read)
        {
            return false;
        }

        SetCollection(read);
        return true;
    }

    /// <summary>
    /// Another torrent was opened: it is compared with the same collection, unless that would ask to read it again, which
    /// opening a torrent never does.
    /// </summary>
    public void OnTorrentOpened()
    {
        if (Collection is { } collection && !(ReferenceEquals(collection, _kept) && collection.IsReadFor(_buildConfig(), collection.Folders)))
        {
            SetCollection(null);
        }
        else
        {
            Refresh();
        }
    }

    /// <summary>A real sort or an undo is changing files: what was read of the folders is no longer sure.</summary>
    public void ForgetReading() => _kept = null;

    private async Task<OwnedCollection?> ReadAsync(IReadOnlyList<string> folders)
    {
        if (await _read(folders) is not { } collection)
        {
            return null;
        }

        _kept = collection;
        _readAt = DateTime.Now;
        return collection;
    }

    private void SetCollection(OwnedCollection? collection)
    {
        Collection = collection;
        if (collection is null)
        {
            // Before the change of the box is heard: nothing is left to compare
            DownloadsBetterVersions = false;
        }

        Refresh();
    }

    partial void OnDownloadsBetterVersionsChanged(bool value)
    {
        if (CanChange)
        {
            ChoosingAgain = _simulate();
        }
    }

    private void Refresh()
    {
        OnPropertyChanged(nameof(Collection));
        OnPropertyChanged(nameof(IsCompared));
        RefreshTranslations();
        NotifyCommandsCanExecuteChanged();
    }

    public void RefreshTranslations()
    {
        OnPropertyChanged(nameof(SummaryText));
        OnPropertyChanged(nameof(SummaryTooltip));
        OnPropertyChanged(nameof(SourcesText));
        OnPropertyChanged(nameof(DestinationText));
    }

    public void NotifyCommandsCanExecuteChanged()
    {
        OnPropertyChanged(nameof(CanCompare));
        OnPropertyChanged(nameof(CanChange));
        OnPropertyChanged(nameof(SourcesText));
        OnPropertyChanged(nameof(DestinationText));
        CompareWithSourcesCommand.NotifyCanExecuteChanged();
        CompareWithDestinationCommand.NotifyCanExecuteChanged();
        CompareWithBothCommand.NotifyCanExecuteChanged();
        CompareWithFoldersCommand.NotifyCanExecuteChanged();
        ReadAgainCommand.NotifyCanExecuteChanged();
        StopCommand.NotifyCanExecuteChanged();
    }

    private string DescribeFolders(IReadOnlyList<string> folders) =>
        folders.Count == 0 ? _localization.Tr("torrent.menu_no_folder") : string.Join(Environment.NewLine, folders);
}
