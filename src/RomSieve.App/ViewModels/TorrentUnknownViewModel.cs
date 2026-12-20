using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RomSieve.Core.Abstractions;
using RomSieve.Core.Models;
using RomSieve.Core.Services;

namespace RomSieve.App.ViewModels;

/// <summary>Which releases the window of the unknown files shows, besides the search.</summary>
public enum TorrentUnknownShown
{
    /// <summary>Those the options would keep from their name.</summary>
    Proposed,

    /// <summary>The others, with the reason they are not proposed.</summary>
    Others,

    Checked,
    All
}

/// <summary>A release unknown to the DAT, a line to check: the files of a disc are taken or left together.</summary>
public sealed partial class TorrentUnknownRowViewModel : ObservableObject
{
    private const int NamedFiles = 2;

    private readonly Action _changed;

    public TorrentUnknownRowViewModel(TorrentUnknownRelease release, ILocalizationService localization, Action changed)
    {
        Release = release;
        _isChecked = release.IsProposed;
        _changed = changed;
        Name = release.Files.Count == 1
            ? release.Name
            : localization.Tr("torrent_unknown.files_of", ("name", release.Name), ("count", release.Files.Count));
        PathsText = string.Join("\n", release.Files.Select(f => f.FullPath));
        SizeText = SizeFormatting.Format(localization, release.Size);
        ReasonText = release switch
        {
            { IsProposed: true } => localization.Tr("torrent_unknown.reason_proposed"),
            { Reason: { } reason } => localization.Format(reason),
            _ => string.Empty
        };

        // Those of a disc in several files have the same name but for their extension or their track
        var names = release.ChosenOfTitle.Select(f => f.Path[^1]).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
        SameTitleText = string.Join(", ", names.Take(NamedFiles));
        if (names.Count > NamedFiles)
        {
            SameTitleText = localization.Tr("torrent_unknown.and_others", ("names", SameTitleText), ("count", names.Count - NamedFiles));
        }

        SameTitleTooltip = names.Count == 0 ? null : string.Join("\n", names);
        SearchFields = [SearchQuery.Normalize(PathsText), SearchQuery.Normalize(SameTitleTooltip), SearchQuery.Normalize(ReasonText)];
    }

    public TorrentUnknownRelease Release { get; }

    /// <summary>Name of its file, or of the release with the number of its files.</summary>
    public string Name { get; }

    /// <summary>Paths of its files in the torrent, one per line.</summary>
    public string PathsText { get; }

    public string SizeText { get; }

    /// <summary>Files already chosen of the same title, of which this one may be another version; empty without any.</summary>
    public string SameTitleText { get; }

    /// <summary>All of <see cref="SameTitleText"/>, one per line.</summary>
    public string? SameTitleTooltip { get; }

    /// <summary>Why it is proposed or not.</summary>
    public string ReasonText { get; }

    internal string[] SearchFields { get; }

    /// <summary>Whether its files are to download.</summary>
    [ObservableProperty]
    private bool _isChecked;

    partial void OnIsCheckedChanged(bool value) => _changed();
}

/// <summary>
/// The files of a torrent that no game of the DAT is named as (window <c>TorrentUnknownWindow</c>), shown once the others
/// are chosen and before the list is written, or sent to qBittorrent: those the options would keep from their name are checked, the others can be,
/// and the total to download follows. The files of the games recognised are not here: the options decide of them.
/// The texts are those of the language at the opening: the window is modal, and the language cannot change under it.
/// </summary>
public sealed partial class TorrentUnknownViewModel : ViewModelBase
{
    private readonly ILocalizationService _localization;
    private readonly TorrentSelectionResult _found;
    private readonly List<TorrentUnknownRowViewModel> _rows;
    private bool _checkingRows;

    /// <param name="writesList">Whether the files chosen are then written into a list; otherwise qBittorrent receives them.</param>
    public TorrentUnknownViewModel(TorrentSelectionResult found, ILocalizationService localization, bool writesList = true)
    {
        GoOnText = localization.Tr(writesList ? "torrent_unknown.btn_write" : "torrent_unknown.btn_continue");
        GoOnTooltip = localization.Tr(writesList ? "torrent_unknown.tooltip_write" : "torrent_unknown.tooltip_continue");
        CancelTooltip = localization.Tr(writesList ? "torrent_unknown.tooltip_cancel" : "torrent_unknown.tooltip_cancel_send");
        _found = found;
        _localization = localization;
        I18n = new UiStringsIndexer(localization);
        ShownOptions = new LocalizedOptionList<TorrentUnknownShown>(
            localization,
            (TorrentUnknownShown.Proposed, "torrent_unknown.shown_proposed"),
            (TorrentUnknownShown.Others, "torrent_unknown.shown_others"),
            (TorrentUnknownShown.Checked, "torrent_unknown.shown_checked"),
            (TorrentUnknownShown.All, "torrent_unknown.shown_all"));
        _rows = found.UnknownReleases
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(r => new TorrentUnknownRowViewModel(r, localization, OnRowChecked))
            .ToList();
        Refilter();
        UpdateTotal();
    }

    /// <summary>The translations of the window, which has no other context.</summary>
    public UiStringsIndexer I18n { get; }

    /// <summary>What follows: the list is written, or the choice goes on to the window of qBittorrent.</summary>
    public string GoOnText { get; }

    public string GoOnTooltip { get; }

    public string CancelTooltip { get; }

    public LocalizedOptionList<TorrentUnknownShown> ShownOptions { get; }

    /// <summary>The releases that the choice of what to show and the search keep, by name.</summary>
    public BulkObservableCollection<TorrentUnknownRowViewModel> Rows { get; } = [];

    /// <summary>
    /// Releases shown besides the search. Those checked are read when the list is filtered: a box changed keeps its line
    /// until the next change of the search or of this choice, to be changed back.
    /// </summary>
    [ObservableProperty]
    private TorrentUnknownShown _shown = TorrentUnknownShown.Proposed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSearchText))]
    private string _searchText = string.Empty;

    /// <summary>How many releases the table shows, out of all of them.</summary>
    [ObservableProperty]
    private string _shownCountText = string.Empty;

    /// <summary>The files to download with the boxes of the moment: their number and their size.</summary>
    [ObservableProperty]
    private string _totalText = string.Empty;

    /// <summary>The part of <see cref="TotalText"/> that is unknown to the DAT.</summary>
    [ObservableProperty]
    private string _checkedText = string.Empty;

    public bool HasSearchText => SearchText.Length > 0;

    /// <summary>The releases to choose besides the games recognised.</summary>
    public IReadOnlyList<TorrentUnknownRelease> CheckedReleases => [.. _rows.Where(r => r.IsChecked).Select(r => r.Release)];

    /// <summary>How many boxes are not as they were proposed: the work of the user, kept nowhere.</summary>
    public int ChangedCount => _rows.Count(r => r.IsChecked != r.Release.IsProposed);

    partial void OnShownChanged(TorrentUnknownShown value) => Refilter();

    partial void OnSearchTextChanged(string value) => Refilter();

    [RelayCommand]
    public void ClearSearch() => SearchText = string.Empty;

    /// <summary>Checks every line shown.</summary>
    [RelayCommand]
    public void CheckShown() => SetShown(true);

    /// <summary>Unchecks every line shown.</summary>
    [RelayCommand]
    public void UncheckShown() => SetShown(false);

    private void SetShown(bool isChecked)
    {
        _checkingRows = true;
        try
        {
            foreach (var row in Rows)
            {
                row.IsChecked = isChecked;
            }
        }
        finally
        {
            _checkingRows = false;
        }

        UpdateTotal();
    }

    private void OnRowChecked()
    {
        if (!_checkingRows)
        {
            UpdateTotal();
        }
    }

    private void Refilter()
    {
        var query = SearchQuery.Parse(SearchText);
        Rows.ReplaceAll(_rows.Where(row => IsShown(row) && query.Matches(row.SearchFields)).ToList());
        ShownCountText = _localization.Tr("torrent_unknown.shown_count", ("shown", Rows.Count), ("total", _rows.Count));
    }

    private bool IsShown(TorrentUnknownRowViewModel row) => Shown switch
    {
        TorrentUnknownShown.Proposed => row.Release.IsProposed,
        TorrentUnknownShown.Others => !row.Release.IsProposed,
        TorrentUnknownShown.Checked => row.IsChecked,
        _ => true
    };

    private void UpdateTotal()
    {
        // A file that goes with two releases counts once
        var files = _rows.Where(r => r.IsChecked).SelectMany(r => r.Release.Files).DistinctBy(f => f.Number).ToList();
        var size = files.Sum(f => f.Size);
        TotalText = _localization.Tr(
            "torrent_unknown.total",
            ("count", _found.ChosenCount + files.Count),
            ("size", SizeFormatting.Format(_localization, _found.ChosenSize + size)));
        CheckedText = _localization.Tr(
            "torrent_unknown.total_checked",
            ("count", files.Count),
            ("size", SizeFormatting.Format(_localization, size)));
    }
}
