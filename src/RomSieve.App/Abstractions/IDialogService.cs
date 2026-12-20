using RomSieve.App.ViewModels;
using RomSieve.Core.Abstractions;

namespace RomSieve.App.Abstractions;

/// <summary>
/// File selection filter for open or save dialog boxes: one entry of the list of file types, so its name describes
/// that entry alone (the pickers do not split a Qt-style "A (*.a);;B (*.b)" name into several entries).
/// </summary>
public sealed record FileDialogFilter(string Name, IReadOnlyList<string> Extensions)
{
    /// <summary>Extension that matches every file, with or without an extension.</summary>
    public const string AnyExtension = "*";

    /// <summary>Filter that shows every file, offered after the specific ones of an open dialog.</summary>
    public static FileDialogFilter AllFiles(ILocalizationService localization) =>
        new(localization.Tr("dialog.all_files_filter"), [AnyExtension]);
}

/// <summary>
/// Abstraction for dialog boxes and file/folder pickers to decouple
/// <c>MainViewModel</c> from the graphical framework (Avalonia, WPF, headless unit tests).
/// </summary>
public interface IDialogService
{
    Task<string?> PickFolderAsync(string title, string? initialDirectory = null);

    /// <summary>
    /// Folders chosen in a picker that takes several (the sources of a sort); empty when none is chosen. By default, the
    /// single folder of <see cref="PickFolderAsync"/>.
    /// </summary>
    async Task<IReadOnlyList<string>> PickFoldersAsync(string title, string? initialDirectory = null) =>
        await PickFolderAsync(title, initialDirectory).ConfigureAwait(true) is { Length: > 0 } folder ? [folder] : [];

    Task<string?> PickOpenFileAsync(
        string title,
        IReadOnlyList<FileDialogFilter>? filters = null,
        string? initialDirectory = null);

    Task<string?> PickSaveFileAsync(
        string title,
        string defaultFileName,
        IReadOnlyList<FileDialogFilter>? filters = null,
        string? initialDirectory = null);

    Task ShowInfoAsync(string title, string message);

    Task ShowWarningAsync(string title, string message);

    Task ShowErrorAsync(string title, string message);

    Task<bool> ShowConfirmationAsync(string title, string message);

    /// <summary>
    /// Asks the user to choose one of <paramref name="choices"/> (a button each, then Cancel): the index of the choice,
    /// or null when cancelled or when nobody can answer.
    /// </summary>
    Task<int?> ShowChoiceAsync(string title, string message, IReadOnlyList<string> choices);

    Task OpenUrlAsync(string url);

    /// <summary>Opens a local file with the application the system associates with it; false if none was launched.</summary>
    Task<bool> OpenFileAsync(string path);

    /// <summary>Shows the preferences window and returns once it is closed; its changes apply at once.</summary>
    Task ShowPreferencesAsync(PreferencesViewModel preferences);

    /// <summary>
    /// Shows the DATs of a lot to check, and returns once the window is closed: true for OK, false for Cancel (or a window
    /// that could not be shown). The boxes change the lot at once; the caller puts them back on Cancel.
    /// </summary>
    Task<bool> ShowDatLotAsync(DatLotViewModel lot);

    /// <summary>
    /// Shows the patches of the last run, and returns once the window is closed (at once for a window that could not be
    /// shown). The choices, and the simulations they call for, happen in the window.
    /// </summary>
    Task ShowPatchesAsync(PatchesViewModel patches);

    /// <summary>
    /// Shows the audit of the catalog, which starts once the window is open and stops when it is closed; returns once the
    /// window is closed (at once for a window that could not be shown).
    /// </summary>
    Task ShowCatalogAuditAsync(CatalogAuditViewModel audit);

    /// <summary>
    /// Shows the files of a torrent unknown to the DAT, to check, and returns once the window is closed: true to go on with
    /// those checked, false to stop the whole choice (Cancel, or a window that could not be shown).
    /// </summary>
    Task<bool> ShowTorrentUnknownAsync(TorrentUnknownViewModel unknown);

    /// <summary>
    /// Shows the files chosen in a torrent to give to qBittorrent, and returns once the window is closed (at once for a
    /// window that could not be shown). The connection and the sending happen in the window.
    /// </summary>
    Task ShowQbittorrentAsync(QbittorrentViewModel qbittorrent);

    /// <summary>
    /// Shows the folders qBittorrent sees, above the window that sends to it. True when the user chooses one
    /// (<see cref="QbittorrentFoldersViewModel.ChosenPath"/>), false otherwise, as for a window that could not be shown.
    /// </summary>
    Task<bool> ShowQbittorrentFoldersAsync(QbittorrentFoldersViewModel folders);

    /// <summary>
    /// Shows what changed in a new version, above the preferences when they are open, and returns once the window is closed
    /// (at once for a window that could not be shown).
    /// </summary>
    Task ShowUpdateAsync(UpdateWindowViewModel update);
}
