using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;

namespace RomSieve.App.ViewModels;

/// <summary>A block of the notes of a release, as the window draws it.</summary>
public sealed class ReleaseNoteBlockViewModel(ReleaseNoteBlock block)
{
    private const double IndentPerLevel = 16;

    public IReadOnlyList<ReleaseNoteSpan> Spans { get; } = block.Spans;

    public bool IsTitle { get; } = block.Kind == ReleaseNoteBlockKind.Title;

    public bool IsSubtitle { get; } = block.Kind == ReleaseNoteBlockKind.Subtitle;

    public bool IsBullet { get; } = block.Kind == ReleaseNoteBlockKind.Bullet;

    /// <summary>Room left before the bullet of an inner list.</summary>
    public double Indent { get; } = block.Level * IndentPerLevel;
}

/// <summary>The notes of one release: its version, its date and its blocks.</summary>
public sealed class ReleaseNotesViewModel(UpdateInfo release)
{
    public string Version { get; } = release.Version;

    /// <summary>Day of the publication in local time, written the same way in every language.</summary>
    public string DateText { get; } = release.PublishedAt is { } date
        ? date.ToLocalTime().ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
        : string.Empty;

    public IReadOnlyList<ReleaseNoteBlockViewModel> Blocks { get; } =
        ReleaseNotesParser.Parse(release.Body).Select(block => new ReleaseNoteBlockViewModel(block)).ToList();
}

/// <summary>
/// Window of a new version: what changed in each release published since the running version, the newest first. The notes
/// are asked from GitHub once the window is open; those of the release the check has just read are shown at once, and stay
/// when GitHub no longer answers. Nothing is downloaded: the page of the release opens in the browser.
/// </summary>
public sealed partial class UpdateWindowViewModel : ViewModelBase
{
    private readonly IUpdateCheckService _updateService;
    private readonly ILocalizationService _localization;
    private readonly string _currentVersion;
    private readonly Action<UpdateInfo> _newerReleaseFound;
    private readonly Func<Task> _openReleasePage;
    private readonly Func<Task> _ignoreVersion;
    private readonly CancellationTokenSource _closed = new();

    /// <param name="release">Release the banner announces; without its notes when it was kept by an earlier check.</param>
    /// <param name="newerReleaseFound">Receives a release published since that check, which the window then announces.</param>
    /// <param name="openReleasePage">Opens the page of the release announced.</param>
    /// <param name="ignoreVersion">Ignores the release announced.</param>
    public UpdateWindowViewModel(
        IUpdateCheckService updateService,
        ILocalizationService localization,
        UpdateInfo release,
        string currentVersion,
        Action<UpdateInfo> newerReleaseFound,
        Func<Task> openReleasePage,
        Func<Task> ignoreVersion)
    {
        _updateService = updateService ?? throw new ArgumentNullException(nameof(updateService));
        _localization = localization ?? throw new ArgumentNullException(nameof(localization));
        _release = release ?? throw new ArgumentNullException(nameof(release));
        _currentVersion = currentVersion;
        _newerReleaseFound = newerReleaseFound ?? throw new ArgumentNullException(nameof(newerReleaseFound));
        _openReleasePage = openReleasePage ?? throw new ArgumentNullException(nameof(openReleasePage));
        _ignoreVersion = ignoreVersion ?? throw new ArgumentNullException(nameof(ignoreVersion));
        I18n = new UiStringsIndexer(localization);
        _notes = NotesOf([release]);
    }

    /// <summary>Raised when the window has nothing left to do (the version is ignored).</summary>
    public event EventHandler? CloseRequested;

    /// <summary>Texts of the window; modal, it never sees the language change.</summary>
    public UiStringsIndexer I18n { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HeadingText))]
    private UpdateInfo _release;

    /// <summary>Notes to read, the newest release first; a release without notes is left out.</summary>
    [ObservableProperty]
    private IReadOnlyList<ReleaseNotesViewModel> _notes;

    [ObservableProperty]
    private bool _isLoading;

    /// <summary>Why notes are missing; empty when they are all there.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string _messageText = string.Empty;

    public bool HasMessage => MessageText.Length > 0;

    public string HeadingText => _localization.Tr(
        "update.available", ("version", Release.Version), ("current", _currentVersion));

    /// <summary>Reads the notes of every release since the running version; called once the window is open.</summary>
    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var result = await _updateService.GetReleasesSinceAsync(_currentVersion, _closed.Token);
            if (result.Error is not null)
            {
                MessageText = _localization.Tr(
                    Notes.Count > 0 ? "update.earlier_notes_error" : "update.notes_error",
                    ("error", _localization.Format(result.Error)));
                return;
            }

            if (result.Releases.Count > 0)
            {
                Notes = NotesOf(result.Releases);

                // The release announced may come from a check of several hours ago
                if (SemanticVersion.IsNewer(result.Releases[0].Version, Release.Version))
                {
                    Release = result.Releases[0];
                    _newerReleaseFound(Release);
                }
            }

            if (Notes.Count == 0)
            {
                MessageText = _localization.Tr("update.notes_empty");
            }
        }
        catch (OperationCanceledException)
        {
            // The window was closed
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>The window closes: the notes are no longer waited for.</summary>
    public void Stop() => _closed.Cancel();

    [RelayCommand]
    private Task OpenReleasePageAsync() => _openReleasePage();

    [RelayCommand]
    private async Task IgnoreVersionAsync()
    {
        await _ignoreVersion();
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private static List<ReleaseNotesViewModel> NotesOf(IEnumerable<UpdateInfo> releases) =>
        releases.Select(release => new ReleaseNotesViewModel(release)).Where(notes => notes.Blocks.Count > 0).ToList();
}
