using RomSieve.App.Abstractions;
using RomSieve.App.ViewModels;

namespace RomSieve.App.Tests;

/// <summary>
/// Dialog service of the tests: it shows nothing, keeps what would have been shown, and answers the confirmations
/// (yes by default). It stays out of the application, where it would accept a purge in the user's place.
/// </summary>
public sealed class HeadlessDialogService : IDialogService
{
    public string? NextPickedFolder { get; set; }
    public string? NextPickedOpenFile { get; set; }
    public string? NextPickedSaveFile { get; set; }
    public bool NextConfirmationResult { get; set; } = true;

    /// <summary>Answers of the next confirmations, in order; once empty, <see cref="NextConfirmationResult"/> answers.</summary>
    public Queue<bool> NextConfirmationResults { get; } = new();

    /// <summary>Answer of the next choices: the index of the choice, or null for Cancel (the first choice by default).</summary>
    public int? NextChoiceResult { get; set; } = 0;

    /// <summary>Answers of the next choices, in order; once empty, <see cref="NextChoiceResult"/> answers.</summary>
    public Queue<int?> NextChoiceResults { get; } = new();

    /// <summary>Called when a message (information, warning, error) is shown.</summary>
    public Action? OnMessageShown { get; set; }

    /// <summary>Called when a choice is asked.</summary>
    public Action? OnChoiceShown { get; set; }

    public List<(string Level, string Title, string Message)> ShownMessages { get; } = [];

    public List<string> OpenedUrls { get; } = [];

    /// <summary>Local files opened, in order.</summary>
    public List<string> OpenedFiles { get; } = [];

    /// <summary>Whether the system finds an application to open the next files.</summary>
    public bool NextOpenFileResult { get; set; } = true;

    /// <summary>Preferences windows shown, in order.</summary>
    public List<PreferencesViewModel> ShownPreferences { get; } = [];

    /// <summary>What the user does in the next preferences windows, before closing them.</summary>
    public Func<PreferencesViewModel, Task>? OnShowPreferences { get; set; }

    /// <summary>Windows of the DATs of a lot shown, in order.</summary>
    public List<DatLotViewModel> ShownDatLots { get; } = [];

    /// <summary>What the user does in the next windows of the DATs of a lot: true for OK, false for Cancel (OK by default).</summary>
    public Func<DatLotViewModel, Task<bool>>? OnShowDatLot { get; set; }

    /// <summary>Windows of the patches shown, in order.</summary>
    public List<PatchesViewModel> ShownPatches { get; } = [];

    /// <summary>What the user does in the next windows of the patches, before closing them.</summary>
    public Func<PatchesViewModel, Task>? OnShowPatches { get; set; }

    /// <summary>Windows that send a choice to qBittorrent shown, in order.</summary>
    public List<QbittorrentViewModel> ShownQbittorrents { get; } = [];

    /// <summary>What the user does in the next windows that send a choice to qBittorrent, before closing them.</summary>
    public Func<QbittorrentViewModel, Task>? OnShowQbittorrent { get; set; }

    /// <summary>Acts in the window of the folders qBittorrent sees, then chooses one or none; none without it.</summary>
    public Func<QbittorrentFoldersViewModel, Task<bool>>? OnShowQbittorrentFolders { get; set; }

    /// <summary>Windows of the audit of the catalog shown, in order.</summary>
    public List<CatalogAuditViewModel> ShownCatalogAudits { get; } = [];

    /// <summary>What the user does in the next windows of the audit of the catalog, before closing them.</summary>
    public Func<CatalogAuditViewModel, Task>? OnShowCatalogAudit { get; set; }

    /// <summary>Windows of the files of a torrent unknown to the DAT shown, in order.</summary>
    public List<TorrentUnknownViewModel> ShownTorrentUnknowns { get; } = [];

    /// <summary>
    /// What the user does in the next windows of the unknown files: true to write the list, false for Cancel (the list by
    /// default).
    /// </summary>
    public Func<TorrentUnknownViewModel, Task<bool>>? OnShowTorrentUnknown { get; set; }

    /// <summary>Windows of a new version shown, in order.</summary>
    public List<UpdateWindowViewModel> ShownUpdates { get; } = [];

    /// <summary>What the user does in the next windows of a new version, before closing them.</summary>
    public Func<UpdateWindowViewModel, Task>? OnShowUpdate { get; set; }

    public Task<string?> PickFolderAsync(string title, string? initialDirectory = null) =>
        Task.FromResult(NextPickedFolder);

    /// <summary>Folders the next picker of several folders returns; without them, <see cref="NextPickedFolder"/> alone.</summary>
    public IReadOnlyList<string>? NextPickedFolders { get; set; }

    public Task<IReadOnlyList<string>> PickFoldersAsync(string title, string? initialDirectory = null) =>
        Task.FromResult(NextPickedFolders ?? (NextPickedFolder is { Length: > 0 } folder ? [folder] : []));

    public Task<string?> PickOpenFileAsync(
        string title,
        IReadOnlyList<FileDialogFilter>? filters = null,
        string? initialDirectory = null) =>
        Task.FromResult(NextPickedOpenFile);

    public Task<string?> PickSaveFileAsync(
        string title,
        string defaultFileName,
        IReadOnlyList<FileDialogFilter>? filters = null,
        string? initialDirectory = null) =>
        Task.FromResult(NextPickedSaveFile);

    public Task ShowInfoAsync(string title, string message)
    {
        ShownMessages.Add(("INFO", title, message));
        OnMessageShown?.Invoke();
        return Task.CompletedTask;
    }

    public Task ShowWarningAsync(string title, string message)
    {
        ShownMessages.Add(("WARN", title, message));
        OnMessageShown?.Invoke();
        return Task.CompletedTask;
    }

    public Task ShowErrorAsync(string title, string message)
    {
        ShownMessages.Add(("ERROR", title, message));
        OnMessageShown?.Invoke();
        return Task.CompletedTask;
    }

    public Task<bool> ShowConfirmationAsync(string title, string message)
    {
        ShownMessages.Add(("CONFIRM", title, message));
        return Task.FromResult(NextConfirmationResults.TryDequeue(out var answer) ? answer : NextConfirmationResult);
    }

    public Task<int?> ShowChoiceAsync(string title, string message, IReadOnlyList<string> choices)
    {
        ShownMessages.Add(("CHOICE", title, message));
        OnChoiceShown?.Invoke();
        return Task.FromResult(NextChoiceResults.TryDequeue(out var answer) ? answer : NextChoiceResult);
    }

    public Task OpenUrlAsync(string url)
    {
        OpenedUrls.Add(url);
        return Task.CompletedTask;
    }

    public Task<bool> OpenFileAsync(string path)
    {
        OpenedFiles.Add(path);
        return Task.FromResult(NextOpenFileResult);
    }

    public async Task ShowPreferencesAsync(PreferencesViewModel preferences)
    {
        ShownPreferences.Add(preferences);
        if (OnShowPreferences is not null)
        {
            await OnShowPreferences(preferences);
        }
    }

    public async Task<bool> ShowDatLotAsync(DatLotViewModel lot)
    {
        ShownDatLots.Add(lot);
        return OnShowDatLot is null || await OnShowDatLot(lot);
    }

    public async Task ShowPatchesAsync(PatchesViewModel patches)
    {
        ShownPatches.Add(patches);
        if (OnShowPatches is not null)
        {
            await OnShowPatches(patches);
        }
    }

    public async Task ShowCatalogAuditAsync(CatalogAuditViewModel audit)
    {
        ShownCatalogAudits.Add(audit);
        if (OnShowCatalogAudit is not null)
        {
            await OnShowCatalogAudit(audit);
        }
    }

    public async Task<bool> ShowTorrentUnknownAsync(TorrentUnknownViewModel unknown)
    {
        ShownTorrentUnknowns.Add(unknown);
        return OnShowTorrentUnknown is null || await OnShowTorrentUnknown(unknown);
    }

    public async Task ShowQbittorrentAsync(QbittorrentViewModel qbittorrent)
    {
        ShownQbittorrents.Add(qbittorrent);
        if (OnShowQbittorrent is not null)
        {
            await OnShowQbittorrent(qbittorrent);
        }
    }

    public async Task<bool> ShowQbittorrentFoldersAsync(QbittorrentFoldersViewModel folders) =>
        OnShowQbittorrentFolders is not null && await OnShowQbittorrentFolders(folders);

    public async Task ShowUpdateAsync(UpdateWindowViewModel update)
    {
        ShownUpdates.Add(update);
        if (OnShowUpdate is not null)
        {
            await OnShowUpdate(update);
        }
    }
}
